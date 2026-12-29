using System.Windows;

namespace DogSC.Windows;

public partial class MainWindow
{
    private void CommitPrimary(Movie next,int index,string message)
    {
        if(movie==null)return;
        if(TrackProtection.Conflict(movie,next) is {} lane){Notify("请先解锁「"+laneNames[(int)lane]+"」。");return;}
        picked=new(SelectKind.Scene,index);
        nodeTargeted=false;
        pane=next.Scenes[index].Edit.Motion==null?Pane.Clip:Pane.Element;
        ForgetMany();
        Apply(next,next.Start(index),message);
        Rail.Choose(picked);
    }
    internal void InsertBlank(double at,double duration=2,Element? html=null)
    {
        if(movie==null||!Idle)return;
        if(!movie.Tracks.CanEdit(Lane.Picture)){Notify("画面轨已锁定。");return;}
        try
        {
            var next=movie.InsertBlank(at,duration,html);
            var ids=movie.Scenes.Select(s=>s.Edit.BookmarkSource).ToHashSet();
            int i=Array.FindIndex(next.Scenes,s=>!ids.Contains(s.Edit.BookmarkSource));
            CommitPrimary(next,i,html==null?"已插入黑场。拖动边缘调整时长。":"已插入主轨动效。");
        }
        catch(Exception ex){Problem(ex);}
    }
    internal void LiftScene(int index,double at,bool copy=false,int? layer=null)
    {
        if(movie==null||!Idle)return;
        try
        {
            var next=movie.TransferToOverlay(index,at,copy,layer);
            if(TrackProtection.Conflict(movie,next) is {} lane){Notify("请先解锁「"+laneNames[(int)lane]+"」。");return;}
            ForgetMany();nodeTargeted=false;
            picked=new(SelectKind.Element,next.Items.Length-1);pane=Pane.Element;
            Rail.Collapsed.Remove(Lane.Overlay);
            Apply(next,next.Items[^1].Start,copy?"已在原时间复制为静音叠加。":"已移到画面叠加。");
            Rail.Reveal(Lane.Overlay);
        }
        catch(InvalidOperationException ex){Notify(ex.Message);}
    }
    internal async Task LowerLayerAsync(int index,double at)
    {
        if(movie==null||!Idle)return;
        try
        {
            var original=movie;
            Pause();
            var item=original.Items[index];
            Footage? source=null;
            if(item.Kind!=ElementKind.Html)
                source=original.Scenes.FirstOrDefault(s=>s.Source.Video.Path==item.File)?.Source??await LoadMediaAsync(item.File!,lifetime.Token);
            if(original!=movie||!Idle)return;
            var next=movie.TransferToMain(index,at,source);
            var ids=movie.Scenes.Select(s=>s.Edit.BookmarkSource).ToHashSet();
            int i=Array.FindIndex(next.Scenes,s=>!ids.Contains(s.Edit.BookmarkSource));
            CommitPrimary(next,i,"已移到主轨。");
        }
        catch(OperationCanceledException){}
        catch(InvalidOperationException ex){Notify(ex.Message);}
        catch(Exception ex){Problem(ex);}
    }
}
