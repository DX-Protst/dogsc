using SkiaSharp;

namespace DogSC.Windows;

/// Black stills are generated locally. The project stores a bounded width/height token,
/// so these built-in frames can follow a Windows project to a different machine.
internal static class SolidFrame
{
    private const string Prefix="dogsc-black:";
    private static string DirectoryPath=>Path.Combine(Soundtrack.Root,"Stills");
    public static bool IsBlack(string path)=>Path.GetDirectoryName(path)?.Equals(DirectoryPath,StringComparison.OrdinalIgnoreCase)==true;
    public static string? Reference(string path)=>IsBlack(path)?Prefix+Path.GetFileNameWithoutExtension(path):null;
    public static string? Resolve(string value)
    {
        if(!value.StartsWith(Prefix,StringComparison.Ordinal))return null;
        var parts=value[Prefix.Length..].Split('x');
        if(parts.Length!=2||!int.TryParse(parts[0],out int w)||!int.TryParse(parts[1],out int h))
            throw new InvalidDataException("黑场尺寸无效。");
        return Make(w,h);
    }
    public static string Make(int width,int height)
    {
        if(width is <2 or >8192||height is <2 or >8192||(long)width*height>18000000)
            throw new InvalidDataException("黑场尺寸超限。");
        var output=Path.Combine(DirectoryPath,$"{width}x{height}.png");
        if(File.Exists(output))return output;
        Directory.CreateDirectory(DirectoryPath);
        using var image=new SKBitmap(width,height);
        image.Erase(SKColors.Black);
        using var data=image.Encode(SKEncodedImageFormat.Png,100);
        string temp=output+"."+Guid.NewGuid().ToString("N");
        try
        {
            using(var file=File.Open(temp,FileMode.CreateNew,FileAccess.Write,FileShare.None))data.SaveTo(file);
            File.Move(temp,output,true);
        }
        finally{TakeFiles.TryDelete(temp);}
        return output;
    }
}

internal sealed partial record Movie
{
    internal bool HasHtml=>Scenes.Any(s=>s.Edit.Motion!=null)||Items.Any(e=>e.Kind==ElementKind.Html);
    internal Element? PrimaryMotion(int index)
    {
        if((uint)index>=Scenes.Length||Scenes[index].Edit is not {Motion:{ } item} cut)return null;
        double offset=Start(index);
        return item with{Start=offset,End=offset+cut.Length,SourceIn=cut.In,Speed=cut.Speed};
    }
    internal Movie InsertBlank(double at,double duration=2,Element? html=null)
    {
        var size=RenderPlan.Canvas(this);
        string path=SolidFrame.Make(size.Width,size.Height);
        var scene=Scene.Full(new(new(path,size.Width,size.Height,5,30,false),[]));
        double begin=html?.SourceIn??0,speed=html?.Speed??1;
        var plain=SceneStyle.From(View with{Camera=false,Inset=0,Decor=new(),Background="000000",Zoom=1});
        var edit=scene.Edit with{In=begin,Out=Math.Min(86400,begin+duration*speed),Speed=speed,
            Volume=0,Style=plain,SuppressClicks=true,DisableAutomatic=true,Motion=html};
        if(edit.Out<=begin||html is {Kind:not ElementKind.Html})throw new InvalidOperationException("时长或动效无效。");
        return Insert(at,scene with{Edit=edit});
    }
    internal Movie TransferToOverlay(int index,double at,bool copy,int? layer=null)
    {
        var scene=Scenes[index];var cut=scene.Edit;var clip=scene.Source.Video;
        if(!copy&&Scenes.Length==1)throw new InvalidOperationException("请至少保留一段主轨画面。");
        if(!Tracks.CanEdit(Lane.Overlay)||!copy&&!Tracks.CanEdit(Lane.Picture))
            throw new InvalidOperationException("请先解锁需要编辑的轨道。");
        var attached=cut.VideoSound;
        bool hasAudio=cut.FreezeAt==null&&cut.Motion==null&&(scene.Source.HasSound||attached!=null);
        if(hasAudio&&attached==null&&(scene.Source.HasSeparateAudio||cut.Channels!=new PictureMix()))
        {
            // Carry both recording channels over the track transfer. The source video may
            // contain a pre-mixed preview which cannot reproduce per-channel overrides.
            var detached=(this with{Tracks=new([],[])}).Separate(new(SelectKind.Scene,index)).Film;
            var parts=detached.Scenes[index].Edit.VideoSound!.Parts;
            if(parts.Length>0)attached=new(null,parts);
        }
        if(copy&&attached?.Detached!=null)attached=new(Guid.NewGuid(),[]);
        var result=copy?this:Delete(index);
        double start=Math.Clamp(copy?Start(index):at,0,Math.Max(0,result.Length-scene.Length));
        double end=Math.Min(start+scene.Length,result.Length);
        if(end-start<.001)throw new InvalidOperationException("主轨时长不足。");
        var size=RenderPlan.Canvas(result);
        double aspect=clip.Width/(double)clip.Height;
        double w=.42,h=w*size.Width/(size.Height*aspect);
        if(h>.8){w*=.8/h;h=.8;}
        var e=cut.Motion??new Element(clip.IsPicture?ElementKind.Image:ElementKind.Video,start,end,
            new(.5-w/2,.5-h/2,w,h)){File=clip.Path,Name=cut.FreezeAt!=null?"定格":SolidFrame.IsBlack(clip.Path)?"黑场":
                Path.GetFileNameWithoutExtension(clip.Path),Width=0,Shadow=0,Radius=0};
        return result.Add(e with
        {
            Layer=layer??result.NextArtworkLayer(start,end),Start=start,End=end,SourceIn=cut.FreezeAt??cut.In,
            Speed=cut.Speed,StillAt=cut.FreezeAt,Sound=!copy&&hasAudio,HasSourceAudio=hasAudio,VideoSound=attached,
            Audio=e.Audio with {Gain=attached!=null&&cut.VideoSound==null?1:cut.Volume}
        });
    }
    internal int NextArtworkLayer(double start,double end)
    {
        int layer=1;
        var inUse=Items.Where(e=>e.Lane is Lane.Title or Lane.Overlay&&e.Start<end-1e-7&&e.End>start+1e-7)
            .Select(e=>e.Layer).ToHashSet();
        while(inUse.Contains(layer))layer++;
        return layer;
    }
    internal Movie TransferToMain(int index,double at,Footage? source)
    {
        if(!Tracks.CanEdit(Lane.Picture)||!Tracks.CanEdit(Lane.Overlay))
            throw new InvalidOperationException("请先解锁画面和叠加轨道。");
        var item=Items[index];var result=Drop(index);
        if(item.Kind==ElementKind.Html)
            return result.InsertBlank(at,item.Length,item with{Bounds=UnitRect.Full,Layer=0});
        if(source==null||item.Kind is not (ElementKind.Video or ElementKind.Image))
            throw new InvalidOperationException("只可移动视频、图片或 HTML 动效。");
        var original=Scene.Full(source);
        var cut=original.Edit;
        double duration=item.Length*item.Speed;
        double start=item.StillAt==null?item.SourceIn:0;
        double end=Math.Min(start+duration,item.StillAt!=null||source.Video.IsPicture?86400:source.Video.Duration);
        if(end<=start+.0001)throw new InvalidOperationException("区间已到素材末尾。");
        if(!source.Video.IsPicture&&item.StillAt==null)cut=cut.Slice(start,end);
        cut=cut with {In=start,Out=end,Speed=item.Speed,FreezeAt=item.StillAt,
            Volume=item.Sound&&!item.Muted?Math.Min(2,item.Audio.Gain):0,VideoSound=item.VideoSound,
            Channels=item.VideoSound is {Detached:null}?PictureMix.Unity:new()};
        return result.Insert(at,original with {Edit=cut});
    }
    internal static IEnumerable<Element> InsertItems(IEnumerable<Element> items,double time,double delta)
    {
        foreach(var item in items)
        {
            if(item.Start>=time-.000001){yield return item.Shift(delta);continue;}
            if(item.End<=time+.000001){yield return item;continue;}
            if(item.Kind!=ElementKind.Video){yield return item with{End=item.End+delta};continue;}
            yield return item.Trim(item.Start,time);
            yield return item.Trim(time,item.End).Shift(delta);
        }
    }
}
