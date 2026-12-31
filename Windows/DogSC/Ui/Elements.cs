using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using static DogSC.Windows.StudioKit;

namespace DogSC.Windows;

public partial class MainWindow
{
    internal void AddItem(Element item)
    {
        if(movie==null||item.End<=item.Start)return;
        if(!movie.Tracks.CanEdit(item.Lane)){Notify("轨道已锁定。");return;}
        if(item.EditableBox&&item.Layer==0)
            item=item with {Layer=movie.NextArtworkLayer(item.Start,item.End)};
        var film=movie.Add(item);
        picked=new(SelectKind.Element,film.Items.Length-1);
        pane=item.Kind switch {ElementKind.Zoom=>Pane.Zoom,ElementKind.Tilt=>Pane.Tilt,_=>item.AudioOnly?Pane.Audio:Pane.Element};
        Rail.Collapsed.Remove(item.Lane);Rail.Folded.Remove(item.Lane);
        double at=item.Start+Math.Min(item.Length*.5,item.Transition.In==Animation.None?.01:item.Transition.Enter+.03);
        if(item.IsLens)at=(item.Start+item.End)*.5;
        Apply(film,at,"已添加"+item.Label+"。");
        if(!inspectorVisible&&ActualWidth>=965)SetInspector(true);
        Inspector.ScrollToTop();
    }
    private Element TitleItem(int index,double? start=null,double? end=null)
    {
        double length=movie?.Length??5;
        double a=start??Math.Min(position,Math.Max(0,length-.2));
        string[] examples=["STUDIO","片名","01   /   开场","尾声"];
        var title=new TitleStyle((Heading)index,examples[index],Size:index==0?110:84,
            Family:index==0?"Arial Black":index==3?"SimSun":"Microsoft YaHei UI",Spacing:index==1?20:0,Bold:index!=3);
        return new(ElementKind.Title,a,end??Math.Min(length,a+3),new(.19,.37,.62,.26))
            {Title=title,Transition=new(Animation.Pop,Animation.Fade,.45,.3),Width=0};
    }
    private void TitleShelf()
    {
        void RowButton(string text,string icon,Action act)=>Shelf.Children.Add(Wide(icon,text,act).Paint("Well").Space(0,3,0,8));
        RowButton("添加标题","text",()=>AddItem(TitleItem(0) with{Title=new(Text:"标题文字",Size:86)}));
        var cards=Enumerable.Range(0,4).Select(index=>
        {
            var item=TitleItem(index);var t=item.Title;
            var b=Sky.Button(t.Text,()=>AddItem(TitleItem(index)),"Bare");
            b.Height=55;b.Margin=new Thickness(3);
            var text=Sky.Label(index==1?"片 名":t.Text,index==2?16:19,null,t.Bold);
            text.FontFamily=new FontFamily(t.Family);text.Foreground=Brushes.White;
            text.HorizontalAlignment=HorizontalAlignment.Center;
            var back=new Border{Background=new SolidColorBrush(Color.FromRgb(33,33,33)),CornerRadius=new(11),Height=55,Child=text};
            b.HorizontalContentAlignment=HorizontalAlignment.Stretch;b.Content=back;
            Point down=default;
            b.PreviewMouseLeftButtonDown+=(_,e)=>down=e.GetPosition(b);
            b.PreviewMouseMove+=(_,e)=>
            {
                if(e.LeftButton!=MouseButtonState.Pressed||!b.IsMouseCaptured||(e.GetPosition(b)-down).Length<5)return;
                b.ReleaseMouseCapture();DragDrop.DoDragDrop(b,new DataObject(typeof(Element),item),DragDropEffects.Copy);
            };
            return b;
        });
        Shelf.Children.Add(Tiles(2,cards).Space(-3,3,-3,11));
        RowButton("添加贴图","photoAdd",()=>ChooseAssets(false,true));
        var effects=Wide("spotlight","柔化或突出",()=>{}).Paint("Well");
        effects.Click+=(_,_)=>EffectsMenu(effects);Shelf.Children.Add(effects.Space(0,3,0,6));
        Shelf.Children.Add(Sky.Rule());
        if(movie==null)return;
        var entries=movie.Items.Select((item,i)=>(item,i)).Where(p=>p.item.EditableBox).OrderBy(p=>p.item.Start);
        foreach(var (item,i) in entries)
        {
            var line=Sky.LinkRow(item.Label,Stamp(item.Start),item.Kind==ElementKind.Title?"text":"layers",
                ()=>PickObject(new(SelectKind.Element,i),(item.Start+item.End)/2));
            line.ToolTip=item.Label;Shelf.Children.Add(line);
        }
    }
    private void EffectsMenu(FrameworkElement anchor)
    {
        if(movie==null)return;
        var types=new[]{("柔化",ElementKind.Blur,"regionBlur"),("突出",ElementKind.Spotlight,"spotlight"),
            ("遮挡",ElementKind.Block,"shape"),("方框",ElementKind.Box,"shapeRounded"),("箭头",ElementKind.Arrow,"arrowUpRight")};
        Options(anchor,types.Select(type=>new OptionRow(type.Item1,()=>
        {
            double start=Math.Min(position,Math.Max(0,movie.Length-.25));
            AddItem(new(type.Item2,start,Math.Min(movie.Length,start+2),new(.32,.37,.36,.26))
                {Radius=18,Width=type.Item2 is ElementKind.Arrow or ElementKind.Box?6:0,Color=type.Item2==ElementKind.Block?"101010":"FFFFFF"});
        },type.Item3)),220);
    }
    private void ElementPage()
    {
        if(Selected is not {} item||movie==null)return;
        InspectorTitle.Text=item.Kind switch
        {
            ElementKind.Title=>"标题",ElementKind.Video=>"叠加视频",ElementKind.Image=>"贴图",ElementKind.Html=>"HTML 动效",
            _=>item.AudioOnly?"音频片段":item.Label
        };
        if(item.AudioOnly){AudioElementPage(item);return;}
        if(item.Kind==ElementKind.ScreenEffect){EffectsPage(item);return;}
        void Title(Func<TitleStyle,TitleStyle> update,string? key=null)=>AdjustElement(e=>e with{Title=update(e.Title)},key);
        if(item.Kind==ElementKind.Title)
        {
            var t=item.Title;
            TitleLine("文字");Append(Input(t.Text,text=>Title(a=>a with{Text=text}),true,4000));
            TitleLine("字形");
            FontControl(t.Family,t.Bold,f=>Title(a=>a with {Family=f}),b=>Title(a=>a with{Bold=b}));
            Append(Swatch("文字颜色",t.Color,x=>Title(a=>a with{Color=x})));
            Value("字号",t.Size,8,360,86,x=>Title(a=>a with{Size=x},"titleSize"));
            Value("字间距",t.Spacing,-12,64,0,x=>Title(a=>a with{Spacing=x},"spacing"));
            Value("行高",t.LineHeight,.5,3,1.15,x=>Title(a=>a with{LineHeight=x},"lineHeight"),"×",2);
            Append(Sky.Segments(["左对齐","居中","右对齐"],(int)t.Alignment,i=>Title(a=>a with{Alignment=(TextAlign)i})).Space(0,2,0,6));
            Check("斜体",t.Italic,b=>Title(a=>a with{Italic=b}));
            Check("下划线",t.Underline,b=>Title(a=>a with{Underline=b}));
            Percent("文字阴影",t.Shadow,.4,x=>Title(a=>a with{Shadow=x},"shadowText"));
            Value("描边",t.Stroke,0,24,0,x=>Title(a=>a with{Stroke=x},"strokeText"),"",1);
            Append(Swatch("描边颜色",t.Outline,x=>Title(a=>a with{Outline=x})));
            Percent("底框",t.BoxOpacity,0,x=>Title(a=>a with{BoxOpacity=x},"titleBox"));
            Append(Swatch("底框颜色",t.Box,x=>Title(a=>a with{Box=x})));
            Value("留白",t.Padding,0,100,20,x=>Title(a=>a with{Padding=x},"pad"));
            Value("圆角",t.Radius,0,150,12,x=>Title(a=>a with{Radius=x},"round"));
        }
        else if(item.Kind is ElementKind.Spotlight or ElementKind.Blur or ElementKind.Block)
        {
            Append(Sky.Segments(["柔化","突出","遮挡"],item.Kind==ElementKind.Blur?0:item.Kind==ElementKind.Spotlight?1:2,
                i=>AdjustElement(a=>a with{Kind=i==0?ElementKind.Blur:i==1?ElementKind.Spotlight:ElementKind.Block}),30));
            if(item.Kind!=ElementKind.Block)
                Percent(item.Kind==ElementKind.Blur?"柔化强度":"周围暗度",item.Strength,.65,x=>AdjustElement(a=>a with{Strength=x},"focusFX"));
            if(item.Kind==ElementKind.Blur)Help("模糊后内容仍可能辨认。遮住敏感内容时，请选不透明遮挡并逐帧检查。");
        }
        else if(item.Kind==ElementKind.Html){HtmlControls(item);return;}
        else if(item.Kind==ElementKind.Video)
        {
            Check("播放原声",item.Sound,v=>AdjustElement(a=>a with{Sound=v}));
            if(item.Sound)Percent("音量",item.Audio.Gain,1,x=>AdjustElement(e=>e with{Audio=e.Audio with{Gain=x}},"layerGain"),0,2);
            Value("片段速度",item.Speed,.25,4,1,x=>AdjustElement(e=>e with{Speed=x},"layerSpeed"),"×",2,.05);
        }
        Rule();TitleLine("位置与大小");
        var b=item.Bounds;
        Percent("水平",b.CenterX,.5,x=>AdjustElement(e=>e with{Bounds=e.Bounds.CenterAt(x,e.Bounds.CenterY)},"layerX"));
        Percent("垂直",b.CenterY,.5,x=>AdjustElement(e=>e with{Bounds=e.Bounds.CenterAt(e.Bounds.CenterX,x)},"layerY"));
        Percent("宽度",b.W,.38,x=>ResizeItem(x,true),.01,2);
        Percent("高度",b.H,.25,x=>ResizeItem(x,false),.01,2);
        Check("锁定宽高比",item.LockAspect,on=>AdjustElement(e=>e with{LockAspect=on}));
        Value("旋转",item.Rotation,-180,180,0,x=>AdjustElement(a=>a with{Rotation=x},"layerAngle"),"°");
        Percent("不透明度",item.Opacity,1,x=>AdjustElement(a=>a with{Opacity=x},"layerOpacity"));
        if(item.Kind!=ElementKind.Title)
        {
            Value("圆角",item.Radius,0,160,18,x=>AdjustElement(a=>a with{Radius=x},"layerRadius"));
            Value("描边",item.Width,0,50,0,x=>AdjustElement(a=>a with{Width=x},"layerLine"));
            Append(Swatch(item.Kind==ElementKind.Block?"填充":"颜色",item.Color,x=>AdjustElement(a=>a with{Color=x})));
            if(item.Lane==Lane.Overlay)
            {
                Check("水平镜像",item.Mirror,on=>AdjustElement(e=>e with{Mirror=on}));
                EnumChoice("形状",ShapeNames,(int)item.Shape,i=>AdjustElement(e=>e with {Shape=(Shape)i}));
                Percent("阴影",item.Shadow,.24,x=>AdjustElement(e=>e with {Shadow=x},"layerShadow"));
            }
        }
        if(item.Lane is Lane.Overlay or Lane.Title)
        {
            Check("隐藏主画面",item.HideScreen,on=>AdjustElement(e=>e with{HideScreen=on}));
            Check("隐藏摄像头",item.HideCamera,on=>AdjustElement(e=>e with{HideCamera=on}));
            Percent("背景模糊",item.BackgroundBlur,0,x=>AdjustElement(e=>e with{BackgroundBlur=x},"layerBlur"));
        }
        Rule();TitleLine("图层顺序");
        Append(Tiles(4,new[]{("layerTop","置顶",2),("layerUp","上移",1),("layerDown","下移",-1),("layerBottom","置底",-2)}
            .Select(v=>Sky.Icon(v.Item1,v.Item2,()=>ChangeOrder(v.Item3),18,36))));
        Rule();TitleLine("动画");
        var tr=item.Transition;
        EnumChoice("入场",AnimationNames,(int)tr.In,i=>AdjustElement(e=>e with {Transition=tr with {In=(Animation)i}}));
        Value("持续",tr.Enter,0,4,.45,x=>AdjustElement(e=>e with{Transition=e.Transition with{Enter=x}},"layerIn"),"s",2);
        EnumChoice("出场",AnimationNames,(int)tr.Out,i=>AdjustElement(e=>e with {Transition=tr with {Out=(Animation)i}}));
        Value("持续",tr.Exit,0,4,.3,x=>AdjustElement(e=>e with{Transition=e.Transition with{Exit=x}},"layerOut"),"s",2);
        EnumChoice("曲线",["弹簧","缓动","线性","缓慢","迅速"],(int)tr.Curve,i=>AdjustElement(e=>e with {Transition=tr with{Curve=(Timing)i}}));
        TimingControls();
        ActionButton("play","预览动画",()=>{Pause();Seek(item.Start);auditionEnd=item.End;StartPlayback();});
    }
    private void ResizeItem(double v,bool horizontal)
    {
        AdjustElement(e=>
        {
            var b=e.Bounds;double aspect=b.W/b.H;
            double w=horizontal?v:e.LockAspect?v*aspect:b.W,h=horizontal?e.LockAspect?v/aspect:b.H:v;
            if(w is <.001 or >8||h is <.001 or >8)return e;
            return e with {Bounds=new UnitRect(0,0,w,h).CenterAt(b.CenterX,b.CenterY)};
        },"resize");
    }
    private void ChangeOrder(int direction)
    {
        if(movie==null||Selected==null)return;
        var list=movie.Items.Select((e,i)=>(e,i)).Where(pair=>pair.e.EditableBox).OrderBy(pair=>pair.e.Layer).ToList();
        int index=list.FindIndex(pair=>pair.i==picked.Index);
        if(index<0)return;
        var item=list[index];list.RemoveAt(index);
        list.Insert(direction switch{2=>list.Count,-2=>0,_=>Math.Clamp(index+direction,0,list.Count)},item);
        var next=movie.Items.ToArray();
        for(int i=0;i<list.Count;i++)next[list[i].i]=list[i].e with {Layer=i+1};
        Apply(movie with {Items=next},position,"已调整图层顺序。");
    }
}
