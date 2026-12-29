using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;

namespace DogSC.Windows;

/// <summary>One trim surface in the media shelf, expanded source monitor and soundtrack list.</summary>
internal sealed class AssetStrip:FrameworkElement
{
    private readonly Asset data;
    private TrimMode? trim;
    private Point down;
    private double edge;
    public event Action? Play;
    public event Action? Changed;
    public bool InMusicShelf;
    public Action<bool>? PlayChanged;
    internal bool Playing;
    public AssetStrip(Asset item)
    {
        data=item;Cursor=Cursors.Hand;ToolTip=item.Stills?"拖到时间线，点按预览":"拖动两端选段，点按定位，拖入时间线。I / O 设置入点与出点。";
    }
    protected override void OnRender(DrawingContext g)
    {
        double w=ActualWidth,h=ActualHeight;
        if(w<=1||h<=1)return;
        var bounds=new Rect(0,0,w,h);
        g.DrawRoundedRectangle(InMusicShelf?Brushes.Transparent:Sky.Ink("Hot"),null,bounds,9,9);
        g.PushClip(new RectangleGeometry(bounds,9,9));
        var face=new Typeface(Sky.Family,FontStyles.Normal,FontWeights.SemiBold,FontStretches.Normal);
        void Label(string text)
        {
            var run=new FormattedText(text,CultureInfo.CurrentCulture,FlowDirection.LeftToRight,face,10,Brushes.White,
                VisualTreeHelper.GetDpi(this).PixelsPerDip);
            g.DrawRoundedRectangle(new SolidColorBrush(Color.FromArgb(154,8,12,16)),null,new(3,3,run.Width+9,16),4,4);
            g.DrawText(run,new(7,4));
        }
        if(data.Poster is {} img)
        {
            double k=Math.Max(w/img.Width,h/img.Height);
            g.DrawImage(img,new((w-img.Width*k)/2,(h-img.Height*k)/2,img.Width*k,img.Height*k));
        }
        else if(data.Wave.Length>0)
        {
            double progress=data.Playhead/Math.Max(.001,data.Duration);
            var rest=new Pen(Sky.Ink("Mark"),1.9){StartLineCap=PenLineCap.Round,EndLineCap=PenLineCap.Round};
            var played=new Pen(Sky.Ink("Accent"),1.9){StartLineCap=PenLineCap.Round,EndLineCap=PenLineCap.Round};
            for(int i=3;i<w-2;i+=3)
            {
                int a=(int)(i/w*data.Wave.Length),b=Math.Min(data.Wave.Length,(int)((i+3)/w*data.Wave.Length)+1);
                double amp=InMusicShelf?.002:.05;
                for(int j=a;j<b;j++)amp=Math.Max(amp,data.Wave[j]);
                double peak=Math.Sqrt(amp)*(InMusicShelf?.44:.32)*h;
                g.DrawLine(i<=progress*w?played:rest,new(i,h*.58-peak),new(i,h*.58+peak));
            }
        }
        if(data.Unavailable)Label("不可用");
        else if(!data.Stills&&data.Duration>0)
        {
            double total=data.Duration,x=w*data.Start/total,y=w*data.End/total;
            bool sliced=data.Start>.001||data.End<total-.001;
            if(!InMusicShelf)Label(total>=60?TimeSpan.FromSeconds(total).ToString(@"mm\:ss"):$"{total:0.00} s");
            if(sliced)
            {
                var veil=new SolidColorBrush(Color.FromArgb(137,0,0,0));
                g.DrawRectangle(veil,null,new(0,0,x,h));g.DrawRectangle(veil,null,new(y,0,Math.Max(0,w-y),h));
                g.DrawRectangle(null,new Pen(Sky.Ink("Accent"),2),new(x,1,Math.Max(0,y-x),h-2));
            }
            if(IsMouseOver||sliced||IsMouseCaptured)
            {
                foreach(double px in new[]{Math.Max(0,x-3),Math.Min(w-6,y-3)})
                {
                    g.DrawRoundedRectangle(Sky.Ink("Accent"),null,new(px,h*.23,6,h*.54),3,3);
                    for(int j=-1;j<=1;j++)g.DrawEllipse(Brushes.White,null,new(px+3,h/2+4*j),.8,.8);
                }
            }
            if(data.Playhead>0)
            {
                double mark=w*data.Playhead/total;
                g.DrawLine(new Pen(Sky.Ink("Accent"),2),new(mark,0),new(mark,h));
            }
            if(IsMouseOver&&!IsMouseCaptured)
            {
                g.DrawEllipse(new SolidColorBrush(Color.FromArgb(150,0,0,0)),null,new(w/2,h/2),12,12);
                Symbol.Draw(g,Playing?"pause":"play",Brushes.White,new(w/2-7,h/2-7,14,14));
            }
        }
        g.Pop();
    }
    private TrimMode Hit(double x)
    {
        if(data.Duration>0&&!data.Stills)
        {
            if(Math.Abs(x-ActualWidth*data.Start/data.Duration)<7)return TrimMode.Left;
            if(Math.Abs(x-ActualWidth*data.End/data.Duration)<7)return TrimMode.Right;
        }
        return TrimMode.Move;
    }
    protected override void OnMouseEnter(MouseEventArgs e)=>InvalidateVisual();
    protected override void OnMouseLeave(MouseEventArgs e)=>InvalidateVisual();
    protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e)
    {
        if(data.Duration<=0||data.Unavailable)return;
        down=e.GetPosition(this);trim=Hit(down.X);
        edge=trim==TrimMode.Left?data.Start:data.End;
        if(e.ClickCount==2&&trim!=TrimMode.Move)
        {data.Start=0;data.End=data.Duration;trim=null;Changed?.Invoke();InvalidateVisual();return;}
        CaptureMouse();e.Handled=true;
    }
    protected override void OnMouseMove(MouseEventArgs e)
    {
        var p=e.GetPosition(this);
        Cursor=Hit(p.X)==TrimMode.Move?Cursors.Hand:Cursors.SizeWE;
        if(!IsMouseCaptured||trim==null)return;
        if(trim==TrimMode.Move)
        {
            if((down-p).Length>=5)
            {
                trim=null;ReleaseMouseCapture();
                DragDrop.DoDragDrop(this,new DataObject(typeof(Asset),data),DragDropEffects.Copy);
            }
            return;
        }
        double d=(p.X-down.X)/ActualWidth*data.Duration*(Keyboard.Modifiers.HasFlag(ModifierKeys.Alt)?.1:1);
        double min=Math.Min(data.Duration,1d/30);
        if(trim==TrimMode.Left)data.Start=Math.Clamp(edge+d,0,Math.Max(0,data.End-min));
        else data.End=Math.Clamp(edge+d,Math.Min(data.Duration,data.Start+min),data.Duration);
        data.Playhead=trim==TrimMode.Left?data.Start:data.End;
        Changed?.Invoke();InvalidateVisual();
    }
    protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e)
    {
        if(!IsMouseCaptured)return;
        ReleaseMouseCapture();
        if(trim==TrimMode.Move)
        {
            if(!Playing)data.Playhead=Math.Clamp(down.X/ActualWidth,0,1)*data.Duration;
            Play?.Invoke();
        }
        trim=null;e.Handled=true;InvalidateVisual();
    }
}

public partial class MainWindow
{
    private readonly DispatcherTimer assetTimer=new(){Interval=TimeSpan.FromMilliseconds(42)};
    private Asset? hoverAsset,audition;
    private AssetStrip? auditionStrip;
    private bool assetPlaying;
    private readonly MediaPlayer sourcePlayer=new(){ScrubbingEnabled=true};
    private Border? assetMonitor;
    private Grid StageGrid=>(Grid)Stage.Child;
    private void SetupSourceViewer()
    {
        sourcePlayer.MediaOpened+=(_,_)=>{if(audition!=null){sourcePlayer.Position=TimeSpan.FromSeconds(audition.Playhead);
            if(assetPlaying)sourcePlayer.Play();else sourcePlayer.Pause();}};
        sourcePlayer.MediaFailed+=(_,_)=>{CloseAssetPreview();Notify("此素材无法直接试听。可以在时间线中使用。");};
        sourcePlayer.MediaEnded+=(_,_)=>StopAudition();
        assetTimer.Tick+=(_,_)=>
        {
            if(audition==null)return;
            audition.Playhead=sourcePlayer.Position.TotalSeconds;
            auditionStrip?.InvalidateVisual();
            if(audition.Playhead>=audition.End-.015&&audition.Playhead<=audition.End+.15)StopAudition();
        };
    }
    private void StopAudition()
    {
        sourcePlayer.Pause();assetTimer.Stop();assetPlaying=false;
        if(auditionStrip!=null){auditionStrip.Playing=false;auditionStrip.InvalidateVisual();auditionStrip.PlayChanged?.Invoke(false);}
    }
    private void CloseAssetPreview()
    {
        StopAudition();sourcePlayer.Close();audition=null;auditionStrip=null;
        if(assetMonitor!=null){StageGrid.Children.Remove(assetMonitor);assetMonitor=null;}
    }
    private void AuditionAsset(Asset a,AssetStrip area,bool large)
    {
        if(a.Unavailable||a.Duration<=0)return;
        Pause();
        if(audition==a&&assetPlaying&&!large){StopAudition();return;}
        bool newFile=audition!=a;
        if(newFile)CloseAssetPreview();
        audition=a;auditionStrip=area;
        if(a.Playhead>=a.End-.015||a.Playhead<a.Start)a.Playhead=a.Start;
        if(large||a.Stills||!a.Sound)
        {
            if(assetMonitor==null)
            {
                var box=new DockPanel{Margin=new(14)};
                var header=Sky.Pair(Sky.Label(a.Title,14,"Ink",true),Sky.Icon("close","关闭素材预览",CloseAssetPreview,16,29));
                DockPanel.SetDock(header,Dock.Top);box.Children.Add(header);
                var trim=new AssetStrip(a){Height=a.Sound?76:52};
                trim.Play+=()=>AuditionAsset(a,trim,false);
                trim.Changed+=()=>{if(!a.Stills)sourcePlayer.Position=TimeSpan.FromSeconds(a.Playhead);area.InvalidateVisual();};
                var play=Sky.Icon("play","播放 / 暂停",()=>AuditionAsset(a,trim,false));
                var bottom=Sky.Column(trim,Sky.Row(play,Sky.Button("入点  I",()=>SourceEdge(false),"Tool"),
                    Sky.Button("出点  O",()=>SourceEdge(true),"Tool"),Sky.Button("＋ 添加",()=>PlaceAsset(a,position,
                    a.Sound?Lane.Audio:Lane.Picture),"Soft")).Space(0,6));
                DockPanel.SetDock(bottom,Dock.Bottom);box.Children.Add(bottom);
                if(a.Stills)box.Children.Add(new Image{Source=a.Poster,Stretch=Stretch.Uniform});
                else if(a.Sound)
                {
                    var expanded=new AssetStrip(a){Margin=new Thickness(4,10,4,10)};
                    expanded.Play+=()=>AuditionAsset(a,expanded,false);box.Children.Add(expanded);
                }
                else
                {
                    var drawing=new VideoDrawing{Player=sourcePlayer,Rect=new(0,0,a.Video?.Width??640,a.Video?.Height??360)};
                    box.Children.Add(new Image{Source=new DrawingImage(drawing),Stretch=Stretch.Uniform,Margin=new(0,6,0,7)});
                }
                assetMonitor=new Border{Child=box,CornerRadius=new(10)}.Paint("Sheet");
                StageGrid.Children.Add(assetMonitor);
            }
        }
        if(!a.Stills)
        {
            if(newFile)sourcePlayer.Open(new Uri(a.File));
            sourcePlayer.Volume=listenVolume;sourcePlayer.Position=TimeSpan.FromSeconds(a.Playhead);
            assetPlaying=area.Playing=true;area.PlayChanged?.Invoke(true);
            sourcePlayer.Play();assetTimer.Start();
        }
    }
    private void SourceEdge(bool end)
    {
        var a=hoverAsset??audition;
        if(a==null||a.Stills||a.Duration<=0)return;
        if(end)a.End=Math.Clamp(a.Playhead,Math.Min(a.Duration,a.Start+.033),a.Duration);
        else a.Start=Math.Clamp(a.Playhead,0,Math.Max(0,a.End-.033));
        auditionStrip?.InvalidateVisual();
        if(hoverAsset!=null)RebuildShelf();
    }
}
