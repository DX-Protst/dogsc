using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using static DogSC.Windows.StudioKit;

namespace DogSC.Windows;

public partial class MainWindow
{
    internal TimelinePreview Previews {get;}=new();
    internal bool IsPlaying=>playing;
    internal int ShownPrepared {get;private set;}
    private void SetupPreviews()
    {
        Rail.Cache=Previews;
        Previews.Changed+=Rail.InvalidateVisual;
        Previews.Failed+=message=>Notify(message);
    }
    private void HoldPreviews()=>Previews.Hold(playing||phase!=Phase.Idle||delivery?.Running==true);
    private void HidePrepared()
    {
        CachedPanel.Visibility=Visibility.Collapsed;
        CachedPanel.Source=null;
    }
    private bool ShowPrepared()
    {
        if(playing&&ready&&previewEffects==null&&Previews.Frame(position) is BitmapSource frame)
        {
            if(layered!=null)ClearComposite();
            CachedPanel.Source=frame;CachedPanel.Visibility=Visibility.Visible;
            ShownPrepared++;return true;
        }
        HidePrepared();return false;
    }
    internal SpanTime[] SelectedTimes(Pick target,double time)
    {
        if(movie==null)return [];
        if(Rail.Range is {} range&&time>=range.Start&&time<=range.End)return [range];
        Pick[] picks=batch.Contains(target)?batch:[target];
        return picks.Select(p=>TimingOf(movie,p)).OfType<SpanTime>().Where(r=>r.Length>0).ToArray();
    }
    internal OptionRow[] PreviewActions(SpanTime[] spans,string name)
    {
        if(movie==null||spans.Length==0)return [];
        if(Previews.Busy)return [new("取消预渲染",Previews.Cancel,"stop")];
        if(delivery?.Running==true||phase!=Phase.Idle)return [];
        Previews.Validate();
        var target=movie;
        var requested=PreviewBand.Frames(spans,movie.Length);
        var remaining=PreviewBand.Minus(requested,Previews.Ready);
        List<OptionRow> result=[];
        if(remaining.Length!=0)result.Add(new(name,()=>
        {
            if(movie!=target||delivery?.Running==true||phase!=Phase.Idle)return;
            preparation.Interrupt();HoldPreviews();
            try{_=Previews.Begin(Tools,spans);}
            catch(Exception ex){Problem(ex);}
        },"play"));
        if(!remaining.SequenceEqual(requested))
            result.Add(new("清除预渲染",()=>{if(movie==target)Previews.Clear(requested);},"trash"));
        return result.ToArray();
    }
}

public sealed partial class TimelineView
{
    internal TimelinePreview? Cache {get;set;}
    private static readonly Brush CompletedStrip=new SolidColorBrush(Color.FromRgb(47,195,88));
    private void DrawPreviewStrip(DrawingContext g)
    {
        if(Cache==null)return;
        void Band(PreviewBand band,Brush color)
        {
            double x=Math.Max(Left,X(band.First/(double)PreviewBand.Rate));
            double end=Math.Min(ActualWidth,X(band.End/(double)PreviewBand.Rate));
            if(end>x)g.DrawRoundedRectangle(color,null,new(x,Ruler-5,end-x,2),1,1);
        }
        foreach(var band in Cache.Ready)Band(band,CompletedStrip);
        if(Cache.Pending.Length!=0)
        {
            g.PushOpacity(.4);
            foreach(var band in Cache.Pending)Band(band,B("Accent"));
            g.Pop();
            if(Cache.Writing is {} writing)Band(writing,B("Accent"));
        }
    }
}
