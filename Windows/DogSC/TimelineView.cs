using System.Globalization;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;

namespace DogSC.Windows;

/// <summary>One time scale for all lanes. Geometry used for drawing is also the source of hit tests,
/// trim handles, snapping and insert indicators. No edit is committed before the drag ends.</summary>
public sealed partial class TimelineView:FrameworkElement
{
    private const double MarkHeight=18,Ruler=45,Overview=24;
    private sealed record Segment(Pick Pick,double Start,double End,string Label,Element? Element=null,string? Path=null,double SampleShift=0);
    private sealed record Row(Lane Lane,string Name,string Icon,double Height,List<Segment> Parts,int Layer=0,bool Folded=false)
    {
        internal bool Audio=>Lane is Lane.Audio or Lane.Music or Lane.Narration;
    }
    private readonly List<Row> rows=[];
    private readonly Dictionary<string,float[]> samples=new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string,double> waveDuration=new(StringComparer.OrdinalIgnoreCase);
    private const string RecordingWave=":voice:";
    private double? recordingStart;
    private readonly Dictionary<string,SortedDictionary<double,ImageSource>> posters=new(StringComparer.OrdinalIgnoreCase);
    private Movie? film;
    private double length,position,vertical;
    private Pick selection;
    private bool headers=true;
    private double Left=>headers?105:43;
    private double Pixels=>Math.Max(1,ActualWidth-Left-24);
    private double Pps=>Pixels/Math.Max(.0001,ViewDuration);
    private double X(double t)=>Left+12+(t-ViewStart)*Pps;
    private double Time(double x)=>Math.Clamp(ViewStart+(x-Left-12)/Pps,0,length);
    private double Bottom=>Math.Max(Ruler,ActualHeight-Overview);
    private double MaxVertical=>Math.Max(0,rows.Sum(r=>r.Height)-(Bottom-Ruler));
    internal double Zoom {get;private set;}=1;
    internal double ViewStart {get;private set;}
    internal double ViewDuration=>length/Zoom;
    internal double MaximumZoom=>Math.Max(1,length/.5);
    internal SpanTime? Range {get;private set;}
    internal TimelineTool Tool {get;set;}
    internal bool WaveMode,Magnet,ShowKeys=true,Skim=true;
    internal readonly HashSet<Lane> Collapsed=[];
    internal readonly HashSet<Lane> Folded=[];
    internal readonly HashSet<Lane> Forced=[];
    internal event Action<double>? SeekRequested,BookmarkRequested,CaptionRequested,Hover;
    internal event Action? RangeChanged,ScrollChanged;
    internal event Action<Pick,double>? Picked,Split;
    internal event Action<Pick,SpanTime,TrimMode>? Moved;
    internal event Action<Lane,SpanTime>? Created;
    internal event Action<Lane>? LockRequested;
    internal event Action? LaneMenu;
    internal event Action<Lane,int>? RowMenu;
    internal event Action? FlipWave;
    internal event Action<Pick,double>? ContextRequested;
    internal event Action<Asset,double,Lane>? AssetDropped;
    internal event Action<string[],double,Lane>? FilesDropped;
    internal event Action<int>? Merge;
    internal event Action<double>? SkimRequested;

    public TimelineView()
    {
        IsManipulationEnabled=true;ClipToBounds=true;SnapsToDevicePixels=true;Focusable=true;AllowDrop=true;
        SizeChanged+=(_,_)=>{vertical=Math.Min(vertical,MaxVertical);InvalidateVisual();};
    }
    internal Pick FocusedPick=>selection;
    internal void Choose(Pick value)
    {
        bool changed=selection!=value;selection=value;
        if(changed&&value.Kind!=SelectKind.None)
        {
            double y=0;
            foreach(var row in rows)
            {
                if(row.Parts.Any(p=>p.Pick==value))
                {
                    if(y<vertical)vertical=y;
                    else if(y+row.Height>vertical+Bottom-Ruler)vertical=Math.Min(MaxVertical,y+row.Height-(Bottom-Ruler));
                    break;
                }
                y+=row.Height;
            }
        }
        InvalidateVisual();
    }
    internal void Update(Movie movie,bool reset)
    {
        seam=-1;EndMarkName(false);markItems=movie.Markers().Select(x=>x.Marker).ToArray();
        film=movie;length=movie.Length;
        if(reset){group.Clear();ViewStart=vertical=0;Zoom=1;samples.Clear();waveDuration.Clear();posters.Clear();Collapsed.Clear();Folded.Clear();Forced.Clear();selection=default;}
        Zoom=Math.Clamp(Zoom,1,MaximumZoom);
        ViewStart=Math.Clamp(ViewStart,0,Math.Max(0,length-ViewDuration));
        BuildTracks();
        ClearSelection();ScrollChanged?.Invoke();InvalidateVisual();
    }
    internal bool Includes(Lane lane)=>rows.Any(r=>r.Lane==lane);
    internal int RowCount(Lane lane)=>rows.Count(r=>r.Lane==lane);
    internal void Fold(Lane lane)
    {
        if(lane==Lane.Picture)return;
        if(!Folded.Remove(lane))Folded.Add(lane);
        BuildTracks();
    }
    internal void BuildTracks()
    {
        rows.Clear();
        if(film==null)return;
        var picture=new List<Segment>();var camera=new List<Segment>();var keys=new List<Segment>();
        var zoom=new List<Segment>();var captions=new List<Segment>();
        double t=0;
        for(int i=0;i<film.Scenes.Length;i++)
        {
            var scene=film.Scenes[i];var cut=scene.Edit;var source=scene.Source;
            double end=t+scene.Length;
            string title=cut.Motion?.Label??film.MediaLabel(source.Video.Path)??(SolidFrame.IsBlack(source.Video.Path)?"黑场":cut.FreezeAt!=null?"定格":$"第 {i+1} 段");
            picture.Add(new(new(SelectKind.Scene,i),t,end,title,cut.Motion,source.Video.Path));
            if(source.Camera!=null||film.View.Overlay!=null)
                camera.Add(new(new(SelectKind.Camera,i),t,end,"摄像头",Path:film.View.Overlay??source.Camera));
            if(ShowKeys)for(int j=0;j<cut.HintBlocks.Length;j++)
            {
                var k=cut.HintBlocks[j];keys.Add(new(new(SelectKind.Key,j,i),t+cut.ToLocal(k.Start),t+cut.ToLocal(k.End),k.Label));
            }
            int n=0;
            foreach(var e in MainWindow.Motions(film,i))zoom.Add(new(new(SelectKind.Automatic,n++,i),e.Start,e.End,e.Label,e));
            t=end;
        }
        int ci=0;
        foreach(var cue in film.Subtitles())captions.Add(new(new(SelectKind.Caption,ci++),cue.Start,cue.End,cue.Text.Split('\n')[0]));
        var items=film.Items.Select((item,i)=>new Segment(new(SelectKind.Element,i),item.Start,item.End,item.File==null?item.Label:film.MediaLabel(item.File)??item.Label,item,item.File)).ToList();
        List<Segment> Layer(Lane lane)=>items.Where(s=>s.Element!.Lane==lane).OrderBy(p=>p.Start).ToList();
        void Add(Lane lane,string name,string icon,double height,List<Segment> entries,bool permanent=false,int depth=0)
        {
            if((lane!=Lane.Picture&&Collapsed.Contains(lane))||(!permanent&&!Forced.Contains(lane)&&entries.Count==0))return;
            if(lane==Lane.Overlay&&entries.Count>0)
            {
                var kinds=entries.Select(p=>p.Element?.Kind).Distinct().ToArray();
                icon=kinds.Length!=1?"layers":kinds[0] switch{ElementKind.Html=>"code",ElementKind.Image=>"image",_=>"film"};
            }
            if(Folded.Contains(lane))
            {
                var stripe=rows.FirstOrDefault(r=>r.Lane==lane);
                if(stripe==null)rows.Add(new(lane,name,icon,24,entries,depth,true));
                else stripe.Parts.AddRange(entries);
                return;
            }
            if(entries.Count<2||lane==Lane.Picture){rows.Add(new(lane,name,icon,height,entries,depth));return;}
            var stack=new List<List<Segment>>();
            foreach(var part in entries.OrderBy(e=>e.Start).ThenBy(e=>e.End))
            {
                var line=stack.FirstOrDefault(parts=>parts[^1].End<=part.Start+.000001);
                if(line==null){line=[];stack.Add(line);}
                line.Add(part);
            }
            foreach(var line in stack)rows.Add(new(lane,name,icon,height,line,depth));
        }
        var artwork=items.Where(p=>p.Element!.Lane is Lane.Title or Lane.Overlay).GroupBy(p=>p.Element!.Layer)
            .OrderByDescending(g=>g.Key).ToArray();
        foreach(var group in artwork)
        {
            if(group.Any(p=>p.Element!.Lane==Lane.Title))
                Add(Lane.Title,"标题","text",36,group.Where(x=>x.Element!.Lane==Lane.Title).ToList(),depth:group.Key);
            if(group.Any(p=>p.Element!.Lane==Lane.Overlay))
                Add(Lane.Overlay,"叠加","layers",46,group.Where(x=>x.Element!.Lane==Lane.Overlay).ToList(),depth:group.Key);
        }
        if(!Includes(Lane.Title))Add(Lane.Title,"标题","text",36,[]);
        if(!Includes(Lane.Overlay))Add(Lane.Overlay,"叠加","layers",46,[]);
        Add(Lane.Keys,"按键","keyboard",34,keys);
        Add(Lane.Caption,"字幕","subtitle",41,captions);
        Add(Lane.Picture,"画面","film",ActualHeight<225&&ActualHeight>0?73:98,picture,true);
        zoom.AddRange(Layer(Lane.Zoom));Add(Lane.Zoom,"运镜","target",38,zoom,true);
        Add(Lane.Tilt,"3D","cube",38,Layer(Lane.Tilt),true);
        Add(Lane.Camera,"摄像","camera",46,camera);
        Add(Lane.Effect,"效果","spotlight",36,Layer(Lane.Effect));
        Add(Lane.Audio,"声音","waveform",54,Layer(Lane.Audio));
        Add(Lane.Narration,"旁白","microphone",54,Layer(Lane.Narration),recordingStart!=null);
        Add(Lane.Music,"配乐","note",54,Layer(Lane.Music));
        vertical=Math.Min(vertical,MaxVertical);
        InvalidateVisual();
    }
    internal ImageSource? Poster(string path,double at)=>posters.TryGetValue(path,out var entries)?
        entries.MinBy(pair=>Math.Abs(pair.Key-at)).Value:null;
    internal void SetPoster(string path,double at,ImageSource image)
    {
        if(!posters.TryGetValue(path,out var group))posters[path]=group=[];
        group[at]=image;InvalidateVisual();
    }
    internal void SetWave(string path,float[] levels,double duration=0)
    {
        samples[path]=levels;if(duration>0)waveDuration[path]=duration;InvalidateVisual();
    }
    internal void VoiceStart(double? start)
    {
        recordingStart=start;samples.Remove(RecordingWave);waveDuration.Remove(RecordingWave);
        if(start!=null)Collapsed.Remove(Lane.Narration);
        BuildTracks();
        if(start!=null)vertical=MaxVertical;
    }
    internal void VoiceLevel(double end,NarrationMeter meter,double trim)
    {
        if(recordingStart is not {} start||rows.FirstOrDefault(r=>r.Lane==Lane.Narration) is not {} row)return;
        row.Parts.RemoveAll(p=>p.Path==RecordingWave);
        double first=Math.Max(0,ViewStart-start),last=Math.Min(end-start,ViewStart+ViewDuration-start);
        if(last<=first){InvalidateVisual();return;}
        row.Parts.Add(new(new(SelectKind.Element,-1),start,end,"旁白",new(ElementKind.Narration,start,end,UnitRect.Full),RecordingWave,-first));
        SetWave(RecordingWave,meter.Read(trim+first,trim+last),last-first);
    }
    internal void SetHead(double time,int index,bool follow)
    {
        position=Math.Clamp(time,0,length);
        if(follow&&(position<ViewStart||position>ViewStart+ViewDuration))ScrollTo(position-ViewDuration*.12);
        InvalidateVisual();
    }
    internal void SetZoom(double zoom,double focus)
    {
        double local=(focus-ViewStart)/Math.Max(.00001,ViewDuration);
        Zoom=Math.Clamp(zoom,1,MaximumZoom);ScrollTo(focus-ViewDuration*local);
    }
    internal void ScrollTo(double time)
    {
        ViewStart=Math.Clamp(time,0,Math.Max(0,length-ViewDuration));ScrollChanged?.Invoke();InvalidateVisual();
    }
    internal void SetSelection(SpanTime range)
    {
        Range=range;RangeChanged?.Invoke();InvalidateVisual();
    }
    internal void ClearSelection()
    {
        if(Range==null)return;
        Range=null;RangeChanged?.Invoke();InvalidateVisual();
    }
    private static readonly Typeface Normal=new(Sky.Family,FontStyles.Normal,FontWeights.Medium,FontStretches.Normal);
    private static readonly Typeface Mono=new("Consolas");
    private static readonly Brush Wash=new SolidColorBrush(Color.FromArgb(44,33,106,226));
    private static readonly Brush Badge=new SolidColorBrush(Color.FromArgb(164,17,24,38));
    private static Brush B(string name)=>Sky.Ink(name);
    private static void Icon(DrawingContext g,string name,double x,double y,double size=14,string ink="Muted")
        =>Symbol.Draw(g,name,B(ink),new Rect(x-size/2,y-size/2,size,size));
    private static void Line(DrawingContext g,double x,double y,double x2,double y2,string ink="Rule",double w=1)
        =>g.DrawLine(new Pen(B(ink),w),new(x,y),new(x2,y2));
    private double Text(DrawingContext g,string text,double x,double y,string ink="Body",double size=11,double max=380,
        bool mono=false,bool badge=false)
    {
        if(max<7||text.Length==0)return 0;
        var run=new FormattedText(text,CultureInfo.CurrentCulture,FlowDirection.LeftToRight,mono?Mono:Normal,size,
            badge?Brushes.White:B(ink),VisualTreeHelper.GetDpi(this).PixelsPerDip)
            {MaxTextWidth=Math.Max(1,max),MaxLineCount=1,Trimming=TextTrimming.CharacterEllipsis};
        if(badge)g.DrawRoundedRectangle(Badge,null,new(x-5,y-2,run.Width+10,run.Height+4),4,4);
        g.DrawText(run,new(x,y));return run.Width;
    }
    private void Lock(DrawingContext g,double x,double y,bool locked)
    {
        var pen=new Pen(B(locked?"Accent":"Mark"),1.08);
        g.DrawRoundedRectangle(locked?B("Accent"):null,pen,new(x-4.4,y-.4,8.8,6.3),1.2,1.2);
        var arch=new StreamGeometry();
        using(var path=arch.Open())
        {
            path.BeginFigure(new(x-2.7,y-.5),false,false);
            path.LineTo(new(x-2.7,y-3),true,false);
            path.ArcTo(new(x+2.7,y-3),new(2.7,3),0,false,SweepDirection.Clockwise,true,false);
            if(locked)path.LineTo(new(x+2.7,y-.5),true,false);
        }
        g.DrawGeometry(null,pen,arch);
    }
    protected override void OnRender(DrawingContext g)
    {
        g.DrawRectangle(B("Sheet"),null,new(RenderSize));
        if(film==null||length<=0||Pixels<1||ActualHeight<55)return;
        DrawRuler(g);
        g.PushClip(new RectangleGeometry(new(0,Ruler,ActualWidth,Bottom-Ruler)));
        double y=Ruler-vertical;
        foreach(var row in rows)
        {
            double h=row.Height,cy=y+h/2;
            if(y+h>=Ruler&&y<Bottom)
            {
                Line(g,0,y,ActualWidth,y,"Rule",.55);
                if(headers)
                {
                    if(row.Folded||row.Lane==Lane.Zoom||row.Lane!=Lane.Picture&&RowCount(row.Lane)>1)
                        Icon(g,row.Folded?"chevron":"chevronDown",6,cy,9);
                    Icon(g,row.Icon,18,cy,15,"Body");Text(g,row.Name,30,cy-8,"Ink",11,35);
                    Lock(g,70,cy,!film.Tracks.CanEdit(row.Lane));
                    Icon(g,row.Audio?(row.Parts.Count>0&&row.Parts.All(p=>p.Element?.Muted==true)?"speakerOff":"speaker"):"eye",90,cy,16);
                }
                else Icon(g,row.Icon,22,cy,18,"Body");
                g.PushClip(new RectangleGeometry(new(Left,y,ActualWidth-Left,h)));
                DrawRow(g,row,y);
                g.Pop();
            }
            y+=h;
        }
        Line(g,Left,Ruler,Left,Bottom);
        if(MaxVertical>0)
        {
            double height=Math.Max(15,Math.Pow(Bottom-Ruler,2)/(Bottom-Ruler+MaxVertical));
            g.DrawRoundedRectangle(B("Rail"),null,new(ActualWidth-5,Ruler+(Bottom-Ruler-height)*vertical/MaxVertical,3,height),2,2);
        }
        g.Pop();
        g.PushClip(new RectangleGeometry(new(Left,0,ActualWidth-Left,Bottom)));
        DrawMarkers(g);DrawSpanBars(g);DrawPreviewStrip(g);
        if(Range is {} range)
        {
            double x=X(range.Start),w=X(range.End)-x;
            g.DrawRectangle(Wash,new Pen(B("Accent"),1),new(x,1,Math.Max(0,w),Bottom-2));
        }
        if(drag==Drag.Trim)DrawTrim(g);
        else if(proposal is {} next&&originRow!=null)
        {
            double x=X(next.Start),w=Math.Max(1,next.Length*Pps);
            double top=RowY(originRow);
            g.DrawRoundedRectangle(Wash,new Pen(B("Accent"),1.5),new(x,top+3,w,originRow.Height-6),5,5);
            string tip=$"{next.Length:0.00}s";
            Text(g,tip,x+6,top+6,"Accent",11,120,true,true);
        }
        if(lasso is {} rectangle)g.DrawRoundedRectangle(Wash,new Pen(B("Accent"),1),rectangle,3,3);
        if(insertion is double at)Line(g,X(at),0,X(at),Bottom,"Accent",3);
        if(hover is double v&&Skim)Line(g,X(v),Ruler,X(v),Bottom,"Mark",.85);
        double head=X(position);Line(g,head,MarkHeight+11,head,Bottom,"FocusInk",1.6);
        g.DrawRoundedRectangle(B("FocusInk"),null,new(head-6,MarkHeight+3,12,11),2,2);
        var marker=new StreamGeometry();
        using(var shape=marker.Open()){shape.BeginFigure(new(head-6,MarkHeight+12),true,true);shape.LineTo(new(head+6,MarkHeight+12),true,false);shape.LineTo(new(head,MarkHeight+19),true,false);}
        g.DrawGeometry(B("FocusInk"),null,marker);
        g.DrawEllipse(B("Sheet"),null,new(head,MarkHeight+9),2.1,2.1);
        g.Pop();
        DrawSeam(g);DrawOverview(g);DrawAssistant(g);
    }

    private void DrawRuler(DrawingContext g)
    {
        Icon(g,"layers",19,30,15);
        if(headers){Text(g,"轨道",32,23,"Muted");Icon(g,"chevronLeft",88,30,12);}
        Line(g,Left,MarkHeight,Left,Ruler);Line(g,0,Ruler,ActualWidth,Ruler);
        double[] steps=[1d/60,1d/30,.05,.1,.2,.5,1,2,5,10,15,30,60,120,300,600,1200,1800,3600,7200,14400,86400];
        double step=steps.FirstOrDefault(s=>s*Pps>=96);
        if(step==0)step=Math.Max(1,ViewDuration/8);
        double small=step/5;
        for(double t=Math.Floor(ViewStart/small)*small;t<=ViewStart+ViewDuration+small/20;t+=small)
        {
            double x=X(t);if(x<Left+1)continue;
            bool large=Math.Abs(t/step-Math.Round(t/step))<.001;
            Line(g,x,Ruler-(large?10:5),x,Ruler-1,large?"Rail":"Rule");
            if(large)
            {
                string format=length>=3600?@"hh\:mm\:ss":step>=1?@"mm\:ss":@"mm\:ss\.ff";
                string label=TimeSpan.FromSeconds(Math.Max(0,t+.00001)).ToString(format);
                Text(g,label,Math.Min(x+3,ActualWidth-label.Length*6.5-9),22,"Muted",10.7,88,true);
            }
        }
    }

    private void DrawSegment(DrawingContext g,Row row,Segment part,double y,double h)
    {
        double natural=X(part.Start),right=X(part.End);
        double x=Math.Max(Left-8,natural),end=Math.Min(right,ActualWidth+8);
        double w=Math.Max(1.8,end-x-1.5);
        if(w<=0||end<Left)return;
        var rect=new Rect(x,y,w,h);
        var geometry=new RectangleGeometry(rect,6,6);
        bool selected=Highlighted(part.Pick);
        g.PushClip(geometry);
        if(row.Lane==Lane.Caption)
        {
            g.DrawRectangle(B(selected?"Accent":"Hot"),null,rect);
            if(w>20)Text(g,part.Label,x+9,y+h/2-8,selected?"Inverse":"Ink",12,w-17);
            g.Pop();return;
        }
        g.DrawRectangle(B(selected?"Wash":row.Lane is Lane.Zoom or Lane.Tilt or Lane.Title?"Well":"Hot"),null,rect);
        bool audio=row.Lane is Lane.Music or Lane.Audio or Lane.Narration;
        bool screen=row.Lane==Lane.Picture;
        if((screen&&!WaveMode||row.Lane is Lane.Camera or Lane.Overlay)&&part.Path!=null&&posters.TryGetValue(part.Path,out var shots))
        {
            double tw=Math.Max(20,h*shots.First().Value.Width/shots.First().Value.Height);
            double first=natural+Math.Max(0,Math.Floor((x-natural)/tw))*tw;
            var cut=screen?film!.Scenes[part.Pick.Index].Edit:null;
            for(double p=first;p<x+w;p+=tw)
            {
                double offset=part.SampleShift+Math.Min(part.End-part.Start,(p-natural+tw*.42)/Pps);
                double src=cut==null?part.Element?.StillAt??(part.Element?.SourceIn??0)+offset*(part.Element?.Speed??1):cut.FreezeAt??cut.ToSource(offset);
                var picture=shots.MinBy(k=>Math.Abs(k.Key-src)).Value;
                g.DrawImage(picture,new(p,y,tw+.6,h));
                if(p>first)g.DrawRectangle(Badge,null,new(p,y,.4,h));
            }
        }
        if(screen)
        {
            var cut=film!.Scenes[part.Pick.Index].Edit;
            if(cut.FreezeAt==null&&part.Path!=null&&samples.ContainsKey(part.Path))
            {
                var area=WaveMode?rect:new Rect(x,y+h*.68,w,h*.32);
                g.DrawRectangle(selected?B("Accent"):B("Well"),null,area);
                Wave(g,part,area,cut,!WaveMode);
            }
            SceneTag(g,part,cut,rect);
        }
        else if(row.Lane is Lane.Zoom or Lane.Tilt&&part.Element is {} cue)
        {
            var mid=y+h*.5;
            if(row.Lane==Lane.Tilt)
            {
                Icon(g,"cube",x+23,mid,14,"Body");
                string text=string.IsNullOrWhiteSpace(cue.Name)?"3D":cue.Name;
                Text(g,text,x+34,mid-7,max:Math.Min(72,Math.Max(0,w-41)));
                if(w>82)Line(g,x+Math.Min(105,40+text.Length*7),mid,end-10,mid,"Mark",.8);
                foreach(double cx in new[]{x+7,end-7})
                {
                    g.PushTransform(new RotateTransform(45,cx,mid));
                    g.DrawRectangle(B("Mark"),null,new(cx-2.5,mid-2.5,5,5));g.Pop();
                }
            }
            else
            {
                Icon(g,"target",x+16,mid,13,"Body");
                Text(g,cue.Label,x+26,mid-7,"Body",11,w-25);
                if(w>84)
                {
                    var curve=new StreamGeometry();
                    using(var pen=curve.Open())
                    {
                        for(int i=0;i<=64;i++)
                        {
                            double p=i/64d,t=cue.Start+Math.Min(cue.Length-.00001,cue.Length*p);
                            double value=cue.Lens.Mode switch{LensMode.Push=>p,LensMode.Pull=>1-p,LensMode.Hold=>1,_=>SceneCamera.Strength(cue,t)};
                            var point=new Point(x+72+p*(w-84),mid+5-10*value);
                            if(i==0)pen.BeginFigure(point,false,false);else pen.LineTo(point,true,false);
                        }
                    }
                    g.DrawGeometry(null,new Pen(B("Mark"),1.1),curve);
                }
            }
        }
        else
        {
            if(audio)
            {
                if(selected)g.DrawRectangle(B("Accent"),null,new(x,y+19,w,Math.Max(1,h-19)));
                Wave(g,part,rect,null);
            }
            bool overlay=part.Path!=null&&!audio;
            Icon(g,row.Icon,x+14,audio?y+10:y+h/2,13,"Body");
            Text(g,part.Label,x+24,audio?y+3:y+h/2-8,selected?"Accent":"Body",11,w-31,false,overlay);
        }
        if(part.Element is {Hidden:true} or {Muted:true})g.DrawRectangle(Badge,null,rect);
        g.Pop();
    }
    private void Wave(DrawingContext g,Segment part,Rect r,Cut? cut,bool compact=false)
    {
        if(part.Path==null||!samples.TryGetValue(part.Path,out var wave)||wave.Length==0)return;
        double h=r.Height-(compact?3:21);
        if(h<1)return;
        var pen=new Pen(Highlighted(part.Pick)?Brushes.White:B("Mark"),1.25);
        double center=r.Y+(compact?1.5:18)+h/2;
        for(double x=r.X+2;x<r.Right-1;x+=2)
        {
            double local=ViewStart+(x-Left-12)/Pps-part.Start+part.SampleShift;
            double p=local/(part.End-part.Start);
            if(cut!=null)p=(cut.In+cut.Speed*local)/film!.Scenes[part.Pick.Index].Source.Video.Duration;
            else if(part.Element is {} e&&waveDuration.TryGetValue(part.Path,out double duration))
            {
                p=(e.SourceIn+local*e.Speed)/duration;
                if(e.Audio.Loop)p%=1;else if(p>=1)continue;
            }
            int i=Math.Clamp((int)(p*wave.Length),0,wave.Length-1);
            double peak=Math.Max(.5,Math.Sqrt(wave[i])*h*.47);
            g.DrawLine(pen,new(x,center-peak),new(x,center+peak));
        }
    }
    private void DrawOverview(DrawingContext g)
    {
        double top=Bottom;
        g.DrawRectangle(B("Sheet"),null,new(0,top,ActualWidth,Overview));Line(g,0,top,ActualWidth,top);
        Text(g,Zoom<=1?"全宽":$"{Zoom:0.#}×",12,top+5,"Mark",10,Left-12);
        var bar=new Rect(Left+12,top+6,Pixels,13);
        g.DrawRoundedRectangle(B("Hot"),null,bar,3,3);
        foreach(var layer in rows.Take(6).Select((r,i)=>(r,i)))
        {
            foreach(var part in layer.r.Parts)
                g.DrawRectangle(B("Rail"),null,new(bar.X+Pixels*part.Start/length,bar.Y+1+layer.i*1.75,
                    Math.Max(1,Pixels*(part.End-part.Start)/length-1),1.3));
        }
        g.DrawRoundedRectangle(null,new Pen(B("Mark"),.9),new(bar.X+Pixels*ViewStart/length,bar.Y,Math.Max(3,Pixels/Zoom),bar.Height),3,3);
        if(Zoom>1)foreach(double t in new[]{ViewStart,ViewStart+ViewDuration})
            g.DrawRoundedRectangle(B("Mark"),null,new(bar.X+Pixels*t/length-1.6,bar.Y,3.2,bar.Height),1.6,1.6);
        double x=bar.X+Pixels*position/length;Line(g,x,bar.Top,x,bar.Bottom,"FocusInk",1.2);
    }
}
