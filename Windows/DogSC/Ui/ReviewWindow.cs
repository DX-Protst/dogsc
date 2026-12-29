using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;

namespace DogSC.Windows;

internal enum ReviewAction { Save, Again, Edit, Append, Trash }

internal sealed class ReviewWindow : FloatingCard
{
    private readonly Movie movie;
    private readonly Action<ReviewAction,double> accept;
    private readonly MediaElement player=new(){LoadedBehavior=MediaState.Manual,UnloadedBehavior=MediaState.Close,Stretch=Stretch.Uniform,ScrubbingEnabled=true};
    private readonly Slider seek=new(){Minimum=0,Maximum=1,IsSnapToTickEnabled=false,Height=14,Margin=new Thickness(0)};
    private readonly Button play;
    private readonly TextBlock label=Sky.Label("00:00",12,"Ink",true);
    private readonly TextBlock error=Sky.Hint("",12);
    private readonly DispatcherTimer clock=new(){Interval=TimeSpan.FromMilliseconds(40)};
    private readonly Dictionary<string,string> proxies=new();
    private readonly CancellationTokenSource lifetime=new();
    private readonly StackPanel actions;
    private readonly Grid footer=new();
    private readonly Grid picture=new(){Background=Brushes.Black,Height=201.375,ClipToBounds=true};
    private bool finished,playing,sync,ready;
    private int scene=-1;
    private double at;
    internal Button Edit {get;}
    internal double Position=>at;
    internal ReviewWindow(Movie result,string file,Action<ReviewAction,double> callback,bool canAppend) : base(358)
    {
        movie=result;accept=callback;
        ShowInTaskbar=true;
        Title="DogSC · 回看录制";
        WindowStartupLocation=WindowStartupLocation.CenterScreen;
        var stack=new StackPanel();
        Face.Child=stack;
        var name=Sky.Label(Path.GetFileNameWithoutExtension(file),13,"Ink",true);
        name.MaxWidth=208;
        var title=Sky.Pair(Sky.Row(new Symbol("dogSmall",21,"Ink").Space(0,0,6),name),
            Sky.Row(Sky.Icon("folder","在文件资源管理器中显示",()=>Process.Start(new ProcessStartInfo(Path.GetDirectoryName(file)!){UseShellExecute=true})),
                Sky.Icon("trash","移到回收站",Remove),Sky.Icon("close","保存并关闭",()=>Commit(ReviewAction.Save))),38).Space(11,1,5,0);
        title.MouseLeftButtonDown+=(_,e)=>Sky.Drag(this,e);
        title.Background=Brushes.Transparent;
        stack.Children.Add(title);
        picture.Children.Add(player);
        error.Foreground=Brushes.White;error.Margin=new Thickness(20);error.TextAlignment=TextAlignment.Center;
        picture.Children.Add(error);
        picture.MouseLeftButtonUp+=(_,_)=>TogglePlayback();
        stack.Children.Add(picture);
        seek.Maximum=movie.Length;
        seek.ValueChanged+=(_,_)=>{if(!sync)SeekTo(seek.Value);};
        stack.Children.Add(seek.Space(8,1,8));
        play=Sky.Icon("play","播放或暂停   空格",TogglePlayback,16);
        var clip=movie.Scenes[0].Source.Video;
        var meta=Sky.Label($"{clip.Width} × {clip.Height}   {clip.Fps:0} fps",11,"Muted");
        var right=Sky.Row(meta,Sky.Icon("speaker","静音或恢复声音",ToggleSound,16,27).Space(3));
        stack.Children.Add(Sky.Pair(Sky.Row(play,label.Space(2),Sky.Label(" / "+Time(movie.Length),12,"Muted")),right,34).Space(5,0,7,4));
        actions=Sky.Row();
        var again=Sky.Button("再录一段",()=>Commit(ReviewAction.Again),"Tool");
        again.Padding=new Thickness(8,0,8,0);
        var save=Sky.Button("保存项目",()=>Commit(ReviewAction.Save),"ButtonBaseStyle");
        save.Padding=new Thickness(9,0,9,0);
        save.ToolTip="保存项目    Esc";
        Edit=Sky.Button("进入剪辑台",()=>Commit(ReviewAction.Edit),"Primary","editorLayout");
        Edit.Padding=new Thickness(10,0,10,0);
        Edit.ToolTip="从当前时间继续剪辑    回车";
        actions.Children.Add(again);
        actions.Children.Add(save.Space(3,0,7));
        if(canAppend)actions.Children.Add(Sky.Icon("plus","追加到当前项目",()=>Commit(ReviewAction.Append),16,24).Space(0,0,4));
        actions.Children.Add(Edit);
        actions.HorizontalAlignment=HorizontalAlignment.Center;
        footer.Children.Add(actions);
        stack.Children.Add(footer.Space(5,0,5,12));
        player.MediaOpened+=(_,_)=>{if(scene<0)return;ready=true;error.Text="";SeekTo(at);if(playing)player.Play();};
        player.MediaEnded+=(_,_)=>{if(scene+1<movie.Scenes.Length)SeekTo(movie.Start(scene+1));else{Pause();SeekTo(0);}};
        player.MediaFailed+=async (_,e)=>
        {
            if(finished||scene<0)return;
            string path=movie.Scenes[scene].Source.Video.Path;
            if(proxies.ContainsKey(path)){error.Text="回看解码失败，原片已保留。";return;}
            var local=Path.Combine(Path.GetTempPath(),"dogsc-review-"+Guid.NewGuid().ToString("N")+".mp4");
            proxies[path]=local;
            error.Text="准备兼容预览…";
            try
            {
                await MediaTools.Find().ProxyAsync(path,local,lifetime.Token);
                if(!finished&&movie.Scenes[scene].Source.Video.Path==path){scene=-1;SeekTo(at);}
            }
            catch(Exception ex){if(!finished)error.Text="无法生成预览。"+ex.Message;}
            finally{if(finished)TakeFiles.TryDelete(local);}
        };
        clock.Tick+=(_,_)=>{if(ready&&playing&&scene>=0)Display(movie.Start(scene)+player.Position.TotalSeconds);};
        Loaded+=(_,_)=>{SeekTo(0);clock.Start();};
        PreviewKeyDown+=(_,e)=>
        {
            if(!actions.IsVisible){if(e.Key==Key.Escape)UndoRemove();else return;}
            else if(e.Key==Key.Enter)Commit(ReviewAction.Edit);
            else if(e.Key==Key.Escape)Commit(ReviewAction.Save);
            else if(e.Key==Key.Space)TogglePlayback();
            else if(e.Key==Key.Left||e.Key==Key.Right){Pause();SeekTo(at+(e.Key==Key.Right?1d:-1d)/clip.Fps);}
            else return;
            e.Handled=true;
        };
        Closing+=(_,e)=>{if(!finished){e.Cancel=true;Dispatcher.InvokeAsync(()=>Commit(ReviewAction.Save));}};
    }

    private void ToggleSound()
    {
        player.IsMuted=!player.IsMuted;
        if(Keyboard.FocusedElement is Button sound)sound.Content=new Symbol(player.IsMuted?"speakerOff":"speaker",16);
    }
    private void Commit(ReviewAction action){Pause();if(!finished)accept(action,at);}
    private static string Time(double t)=>TimeSpan.FromSeconds(t).ToString(t>=3600?@"h\:mm\:ss":@"mm\:ss");
    private int removal;
    private void UndoRemove()
    {
        removal++;actions.Visibility=Visibility.Visible;
        while(footer.Children.Count>1)footer.Children.RemoveAt(1);
    }
    private async void Remove()
    {
        if(!actions.IsVisible)return;
        Pause();
        var token=++removal;
        actions.Visibility=Visibility.Collapsed;
        footer.Children.Add(Sky.Pair(Sky.Label("录制项目将移到回收站",12,"Muted"),Sky.Button("撤销",UndoRemove,"Soft"),34).Space(10,0,10));
        await Task.Delay(6500);
        if(token==removal&&!finished)Commit(ReviewAction.Trash);
    }
    private void Pause()
    {
        playing=false;player.Pause();play.Content=new Symbol("play",16);
    }
    private void TogglePlayback()
    {
        if(playing){Pause();return;}
        if(at>=movie.Length-.015)SeekTo(0);
        playing=true;play.Content=new Symbol("pause",16);if(ready)player.Play();
    }
    private void Display(double time)
    {
        at=Math.Clamp(time,0,movie.Length);
        sync=true;seek.Value=at;sync=false;
        label.Text=Time(at);
    }
    internal void SeekTo(double time)
    {
        Display(time);
        var pos=movie.Locate(at);
        if(scene!=pos.Index)
        {
            scene=pos.Index;ready=false;
            var file=movie.Scenes[scene].Source.Video.Path;
            player.Close();
            var media=proxies.GetValueOrDefault(file,file);
            player.Source=new Uri(media);player.Play();player.Pause();
        }
        if(ready)player.Position=TimeSpan.FromSeconds(pos.Source);
    }
    internal void Finish()
    {
        if(finished)return;
        finished=true;
        lifetime.Cancel();clock.Stop();player.Close();Close();
        foreach(string file in proxies.Values)TakeFiles.TryDelete(file);
        lifetime.Dispose();
    }
}
