using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Microsoft.Win32;
using static DogSC.Windows.StudioKit;

namespace DogSC.Windows;

internal sealed partial class MediaTools
{
    internal async Task<BitmapSource> PosterAsync(string path,double at,int width,CancellationToken ct)
    {
        var info=new ProcessStartInfo(FFmpeg){CreateNoWindow=true,UseShellExecute=false,RedirectStandardOutput=true,RedirectStandardError=true};
        foreach(var arg in new[]{"-v","error","-nostdin","-protocol_whitelist","file","-ss",Number(Math.Max(0,at)),"-threads","2",
            "-i",path,"-map","0:v:0","-an","-frames:v","1","-vf",$"scale={width}:384:force_original_aspect_ratio=decrease",
            "-threads","1","-c:v","png","-f","image2pipe","pipe:1"})info.ArgumentList.Add(arg);
        ct.ThrowIfCancellationRequested();
        using var process=Process.Start(info)!;
        using var stop=ct.Register(()=>{try{process.Kill(true);}catch(InvalidOperationException){}catch(System.ComponentModel.Win32Exception){}});
        var error=process.StandardError.ReadToEndAsync(ct);
        using var ms=new MemoryStream();
        await process.StandardOutput.BaseStream.CopyToAsync(ms,ct).ConfigureAwait(false);
        await process.WaitForExitAsync(ct).ConfigureAwait(false);
        if(ms.Length==0||process.ExitCode!=0)throw new InvalidDataException("缩略图读取失败。"+await error.ConfigureAwait(false));
        ms.Position=0;
        var image=new BitmapImage();
        image.BeginInit();image.CacheOption=BitmapCacheOption.OnLoad;image.StreamSource=ms;image.EndInit();image.Freeze();
        return image;
    }
}

internal sealed class Asset(string path,string title,int type)
{
    public string File {get;}=path;
    public int Type {get;set;}=type;
    public string Title {get;set;}=title;
    public Clip? Video {get;set;}
    public Footage? Original {get;set;}
    public double Duration {get;set;}
    public double Start,End,Playhead;
    public bool Loading,Unavailable;
    public int? SourceIndex;
    public TaskCompletionSource Ready=new(TaskCreationOptions.RunContinuationsAsynchronously);
    public ImageSource? Poster;
    public float[] Wave=[];
    public double Length=>Math.Max(.001,End-Start);
    public bool Sound=>Type==4;
    public bool Stills=>Type is 3 or 5;
    public override string ToString()=>Title;
}
public partial class MainWindow
{
    private const string AssetFilter="支持的素材|*.mp4;*.mov;*.m4v;*.mkv;*.webm;*.avi;*.jpg;*.jpeg;*.png;*.webp;*.gif;*.tif;*.tiff;*.heic;*.avif;*.bmp;*.wav;*.mp3;*.aac;*.m4a;*.flac;*.ogg;*.wma;*.opus;*.aif;*.aiff;*.caf;*.html;*.htm;*.dmhtml";
    private const string AudioFilter="音频|*.wav;*.mp3;*.aac;*.m4a;*.flac;*.ogg;*.wma;*.opus;*.aif;*.aiff;*.caf";
    private static readonly string[] TypeNames=["全部","录制","视频","图片","音频","动效"];
    private readonly Dictionary<string,Asset> assets=new(StringComparer.OrdinalIgnoreCase);
    private readonly SemaphoreSlim thumbs=new(2);
    private bool globalShelf,showSearch;
    private int mediaFilter;
    private string search="";
    private readonly HashSet<Asset> inProgress=[];
    private static int MediaType(string path)=>DogSC.Windows.Clip.Picture(path)?3:DogSC.Windows.Clip.Audio(path)?4:DogSC.Windows.Clip.Html(path)?5:2;
    private Asset GetAsset(string path,string? name=null)
    {
        if(!assets.TryGetValue(path,out var value))
        {
            value=new(path,string.IsNullOrWhiteSpace(name)?Path.GetFileNameWithoutExtension(path):name,MediaType(path));
            assets[path]=value;
        }
        if(!string.IsNullOrWhiteSpace(name))value.Title=name;
        return value;
    }
    private List<Asset> ProjectAssets()
    {
        var list=new List<Asset>();
        if(movie==null)return list;
        void Add(Asset a){if(!list.Contains(a))list.Add(a);}
        int recorded=0,external=0;
        var recordings=movie.RecordingSources();
        bool single=recordings.Count(s=>!s.Imported)==1;
        foreach(var slot in recordings)
        {
            var clip=slot.Source.Video;
            string label=slot.Imported?slot.Label:single?"本项目录制":$"本项目录制 {++recorded}";
            var asset=GetAsset(clip.Path,movie.MediaLabel(clip.Path)??label);
            asset.SourceIndex=slot.Imported?external++:null;
            asset.Type=1;asset.Video=clip;asset.Original=slot.Source;asset.Duration=clip.Duration;
            if(asset.End<=asset.Start)asset.End=asset.Duration;
            Add(asset);
        }
        foreach(var scene in movie.Scenes)
        {
            var f=scene.Source;var video=f.Video;
            if(scene.Edit.Motion is {File:{ } motion}){Add(GetAsset(motion));continue;}
            if(SolidFrame.IsBlack(video.Path))continue;
            if(list.Any(a=>a.File==video.Path))continue;
            var item=GetAsset(video.Path,movie.MediaLabel(video.Path)??Path.GetFileNameWithoutExtension(video.Path));
            if(f.Input!=null||f.HasSeparateAudio||f.Clicks.Length>0||f.Camera!=null)item.Type=1;
            item.Original=f;item.Video=video;item.Duration=video.Duration;
            if(item.End<=item.Start)item.End=item.Duration;
            Add(item);
        }
        foreach(var saved in movie.Library)Add(GetAsset(saved.Path,saved.Label));
        foreach(var item in movie.Items)if(item.File!=null)Add(GetAsset(item.File));
        foreach(var path in new[]{movie.View.Overlay,movie.Sound.ExtraAudio}.OfType<string>())Add(GetAsset(path));
        return list;
    }

    private async Task ProbeAsset(Asset a,CancellationToken ct)
    {
        if(a.Duration>0)return;
        if(a.Sound)a.Duration=await Tools.AudioDurationAsync(a.File,ct);
        else if(a.Type==5)a.Duration=await MotionDocument.DurationAsync(a.File,ct);
        else
        {
            a.Video=await Tools.ProbeAsync(a.File);
            a.Duration=a.Video.Duration;
        }
        if(a.End<=a.Start)a.End=a.Duration;
    }
    private async Task LoadAsset(Asset a)
    {
        if(a.Loading){await a.Ready.Task;return;}
        if(a.Unavailable||a.Poster!=null||a.Wave.Length>0)return;
        a.Ready=new(TaskCreationOptions.RunContinuationsAsynchronously);
        a.Loading=true;
        var token=lifetime.Token;
        try
        {
            await thumbs.WaitAsync(token);
            try
            {
                await ProbeAsset(a,token);
                if(a.Sound)a.Wave=await Tools.WaveformAsync(new(a.File,0,0,a.Duration,30,true),token);
                else if(a.Type==5)
                {
                    var size=movie==null?(Width:640,Height:360):RenderPlan.Canvas(movie);
                    a.Poster=await MotionDocument.PosterAsync(a.File,token,size.Width,size.Height);
                }
                else a.Poster=await Tools.PosterAsync(a.File,a.Stills?0:Math.Min(.75,a.Duration*.15),282,token);
            }
            finally{thumbs.Release();}
        }
        catch(OperationCanceledException){}
        catch(Exception ex){a.Unavailable=true;Debug.WriteLine(ex);}
        finally{a.Loading=false;a.Ready.TrySetResult();}
    }

    private async void PrimeClips()
    {
        if(movie==null)return;
        var token=lifetime.Token;
        foreach(var a in ProjectAssets().Where(e=>e.Type is 1 or 2 or 3))
        {
            if(!inProgress.Add(a))continue;
            if(token.IsCancellationRequested)return;
            await LoadAsset(a);
            if(a.Poster!=null)Rail.SetPoster(a.File,0,a.Poster);
            if(a.Stills||a.Unavailable||a.Duration<1)continue;
            int count=Math.Clamp((int)Math.Ceiling(a.Duration*1.8),5,24);
            for(int i=1;i<count;i++)
            {
                if(token.IsCancellationRequested||!inProgress.Contains(a))return;
                try
                {
                    await thumbs.WaitAsync(token);
                    try
                    {
                        double t=i*(a.Duration/count);
                        var image=await Tools.PosterAsync(a.File,t,192,token);
                        Rail.SetPoster(a.File,t,image);
                    }
                    finally{thumbs.Release();}
                }
                catch(OperationCanceledException){return;}
                catch(Exception){break;}
            }
        }
    }
    private void ImportAssets()=>ChooseAssets(false);
    private async void ChooseAssets(bool audio,bool sticker=false)
    {
        if(movie==null)return;
        var dialog=new OpenFileDialog{Title=audio?"导入音频":sticker?"添加贴图或视频":"导入到本项目",
            Multiselect=true,Filter=audio?AudioFilter:sticker?Videos:AssetFilter};
        if(dialog.ShowDialog(this)!=true)return;
        await ImportIntoLibrary(dialog.FileNames,sticker,audio);
    }
    internal async Task ImportIntoLibrary(string[] paths,bool overlay=false,bool audio=false)
    {
        if(movie==null||paths.Length==0)return;
        bool completed=false;
        await WorkAsync("导入素材",async ct=>
        {
            bool shared=globalShelf&&drawer==DrawerPage.Media&&!overlay&&!audio;
            var list=movie.Library.ToList();
            foreach(var path in paths)
            {
                var local=Path.GetFullPath(path);
                ProjectFile.ValidateMedia(local,DogSC.Windows.Clip.Audio(local),DogSC.Windows.Clip.Html(local));
                var asset=GetAsset(local);
                await ProbeAsset(asset,ct);
                if(shared)await Archive.KeepAsync(local,asset.Title,currentGroup,ct);
                else if(!list.Any(a=>a.Path.Equals(local,StringComparison.OrdinalIgnoreCase)))
                    list.Add(new(local,asset.Title,Folder:globalShelf?null:currentGroup));
            }
            ct.ThrowIfCancellationRequested();
            mediaFilter=0;search="";completed=true;
            if(shared){Notify($"已复制 {paths.Length} 项到素材库。");return;}
            if(globalShelf)currentGroup=null;
            globalShelf=false;
            Apply(movie with {Library=list.ToArray()},position,$"已导入 {paths.Length} 项素材。");
        });
        if(movie==null||!completed)return;
        if(overlay)
        {
            foreach(string path in paths)if(GetAsset(path).Duration>0)PlaceAsset(GetAsset(path),position,Lane.Overlay);
        }
        else ShowPage(audio?DrawerPage.Music:DrawerPage.Media);
    }
    private async void ImportProject()
    {
        if(movie==null)return;
        var dialog=new OpenFileDialog{Filter=ProjectFile.Picker,Multiselect=true,Title="导入 DogSC Windows 录屏项目"};
        if(dialog.ShowDialog(this)==true)await ImportProjectsAsync(dialog.FileNames);
    }
    private async void PlaceAsset(Asset a,double time,Lane lane)=>await PlaceAssetAsync(a,time,lane);
    internal async Task PlaceAssetAsync(Asset a,double time,Lane lane)
    {
        if(movie==null||!Idle)return;
        try
        {
            await ProbeAsset(a,lifetime.Token);
            if(a.Unavailable||!File.Exists(a.File))throw new FileNotFoundException("素材无法读取，请重新关联。");
            if(a.Sound)lane=lane is Lane.Music or Lane.Narration?lane:Lane.Audio;
            else if(lane!=Lane.Picture)lane=Lane.Overlay;
            if(!movie.Tracks.CanEdit(lane)){Notify("目标轨道已锁定。");return;}
            Pause();CloseAssetPreview();
            if(lane==Lane.Picture)
            {
                if(a.Type==5)
                {
                    var html=new Element(ElementKind.Html,0,a.Length,UnitRect.Full)
                        {File=a.File,SourceIn=a.Start,Name=a.Title,Radius=0,Shadow=0,Width=0};
                    InsertBlank(time,a.Length,html);return;
                }
                var source=a.Original??await LoadMediaAsync(a.File,lifetime.Token);
                var cut=Scene.Full(source).Slice(a.Start,a.End);
                if(a.Type==1&&movie.RecordingSources().FirstOrDefault(s=>s.Source==source) is {} recording)
                    cut=cut with{Edit=cut.Edit with{BookmarkSource=recording.Id}};
                picked=default;
                Apply(movie.Insert(Math.Clamp(time,0,movie.Length),cut),time,"已插入素材。");
                return;
            }
            time=Math.Clamp(time,0,Math.Max(0,movie.Length-.1));
            var kind=lane switch {Lane.Music=>ElementKind.Music,Lane.Audio=>ElementKind.Audio,Lane.Narration=>ElementKind.Narration,
                _=>a.Type switch {3=>ElementKind.Image,5=>ElementKind.Html,_=>ElementKind.Video}};
            var size=RenderPlan.Canvas(movie);
            double ratio=a.Video==null?16d/9:a.Video.Width/(double)a.Video.Height;
            double canvas=size.Width/(double)size.Height;
            double w=a.Type==5?1:.38,h=w*canvas/ratio;
            if(h>8){w*=8/h;h=8;}
            var framing=kind==ElementKind.Video?new VideoFraming(ratio,CameraAbove:Prefs.OverlayCameraAbove):null;
            var box=framing!=null?framing.Box(Shape.Frame,canvas,framing.Fit(canvas)):
                a.Type==5?UnitRect.Full:new UnitRect(.5-w/2,.5-h/2,w,h);
            var e=new Element(kind,time,Math.Min(movie.Length,time+a.Length),box){File=a.File,SourceIn=a.Start,Name=a.Title,
                Width=0,Radius=kind==ElementKind.Image?18:0,Shadow=kind==ElementKind.Image?.24:0,
                BackgroundBlur=kind==ElementKind.Image?1d/3:0,Framing=framing,Layer=lane==Lane.Overlay?movie.NextArtworkLayer(time,time+a.Length):0,
                Audio=AudioStyle.Defaults(kind,Math.Min(movie.Length-time,a.Length)),Sound=a.Video?.HasAudio==true,HasSourceAudio=a.Video?.HasAudio==true,Transition=kind==ElementKind.Image?
                    new(Animation.Pop,Animation.Pop,.45,.3,AutoExit:true):new()};
            AddItem(e);
        }
        catch(OperationCanceledException){}
        catch(Exception ex){Problem(ex);}
    }
}
