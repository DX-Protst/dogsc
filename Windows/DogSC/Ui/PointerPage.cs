using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using SkiaSharp;
using static DogSC.Windows.StudioKit;

namespace DogSC.Windows;

public partial class MainWindow
{
    private static readonly string[] AnimationNames=["无","淡入","上浮","下落","推进","弹出","打字","模糊","旋转","从左","从上","从右","从下"];
    private static readonly Lazy<string[]> LetterFamilies=new(()=>new[]{"Microsoft YaHei UI","Segoe UI","SimSun","KaiTi","Consolas"}
        .Concat(Fonts.SystemFontFamilies.Select(f=>f.Source).OrderBy(f=>f)).Distinct().ToArray());
    private static string FamilyLabel(string name)=>name switch
    {
        "Microsoft YaHei UI"=>"系统默认","SimSun"=>"宋体","SimHei"=>"黑体","KaiTi"=>"楷体","Microsoft YaHei"=>"微软雅黑",_=>name
    };
    private void FontControl(string family,bool bold,Action<string> setFamily,Action<bool> setBold)
    {
        var button=Sky.Icon("bold","粗体",()=>setBold(!bold),18,30);
        if(bold)button.Paint("Wash").Tone("Accent");
        var control=new ComboBox{ItemsSource=LetterFamilies.Value.Select(FamilyLabel).ToArray(),
            SelectedIndex=Math.Max(0,Array.IndexOf(LetterFamilies.Value,family)),MaxDropDownHeight=320};
        control.SelectionChanged+=(_,_)=>{if(control.SelectedIndex>=0&&control.IsLoaded)setFamily(LetterFamilies.Value[control.SelectedIndex]);};
        Append(Sky.Pair(control,button.Space(7),35).Space(0,5,0,5));
    }
    private void PointerPage()
    {
        Scope();
        var v=ViewAtHead;var p=v.Pointer;
        Check("显示光标",p.Visible,on=>Pointer(a=>a with{Visible=on}));
        if(Current.Source.Input?.Pointer.Length is not >0)
            Help("这段素材没有可编辑的鼠标轨迹。录制时开启「记录光标轨迹」后可更改光标样式。");
        if(p.Visible)
        {
            PointerDemo(p);
            TitleLine("光标样式");
            PointerStyle[] styles=[PointerStyle.Automatic,PointerStyle.Rounded,PointerStyle.Orbit,PointerStyle.Glove,PointerStyle.Puppy,
                PointerStyle.Rabbit,PointerStyle.Lantern,PointerStyle.Fir,PointerStyle.Pencil,PointerStyle.Arcade];
            Button Card(PointerStyle style)
            {
                string name=style==PointerStyle.Automatic?"系统":PointerArt.Spec(style).Name;
                using var sprite=PointerArt.Sprite(style,p.White,PointerRole.Arrow);
                var bitmap=Thumbnail(120,104,c=>PointerArt.Draw(c,sprite,new(31,13),91,0));
                var art=new Image{Source=bitmap,Width=36,Height=34,Stretch=Stretch.Uniform};
                var label=Sky.Label(name,10,style==p.Style?"Accent":"Muted",true);
                label.HorizontalAlignment=HorizontalAlignment.Center;
                var stack=Sky.Column(art,label.Space(0,2));stack.VerticalAlignment=VerticalAlignment.Center;
                return Tile(stack,p.Style==style,()=>Pointer(a=>a with {Style=style,Tint=PointerArt.Spec(style).Ink.ToString("X6")}),name,62);
            }
            Append(Tiles(5,styles.Select(Card)).Space(-2,0,-2,8));
            if(p.Style==PointerStyle.Rounded)
                Append(Sky.Segments(["深色","白色"],p.White?1:0,i=>Pointer(a=>a with {White=i==1}),29).Space(0,3,0,6));
            Value("大小",p.Size,.25,6,1.3,x=>Pointer(a=>a with {Size=x},"pointerSize"),"×",2,.05);
            Check("静止后隐藏",p.HideIdle,b=>Pointer(a=>a with {HideIdle=b}));
            if(p.HideIdle)Value("静止时长",p.Idle,.2,8,1.2,x=>Pointer(a=>a with {Idle=x},"idle"),"s",1);
            Rule();
            TitleLine("移动");
            Append(Sky.Segments(["平滑","适中","快速","原始"],(int)p.Motion,i=>Pointer(a=>a with {Motion=(PointerMotion)i}),29));
            Value("摆动",p.Swing,0,4,2,x=>Pointer(a=>a with {Swing=x},"swing"),"×",1);
            Percent("运动模糊",p.Blur,0,x=>Pointer(a=>a with {Blur=x},"pointerBlur"));
            Check("按下时缩小",p.Press,b=>Pointer(a=>a with {Press=b}));
        }
        Rule();
        Check("点击效果",v.ClickRings,b=>Look(a=>a with {ClickRings=b}));
        if(v.ClickRings)
        {
            Append(Sky.Segments(["涟漪","发光","脉冲","迸发","无"],(int)p.Effect,i=>Pointer(a=>a with {Effect=(ClickEffect)i}),30));
            Append(Swatch("颜色",p.Tint,x=>Pointer(a=>a with{Tint=x},"clickColor")));
            Percent("不透明度",p.ClickOpacity,.8,x=>Pointer(a=>a with{ClickOpacity=x},"clickAlpha"),.05);
            Value("缩放",p.ClickScale,.4,3,1,x=>Pointer(a=>a with{ClickScale=x},"clickSize"),"×",1);
        }
    }
    private void PointerDemo(PointerLook look)
    {
        var preview=new Image{Height=96,Stretch=Stretch.Uniform};
        double start=MediaClock.Now;
        var clock=new DispatcherTimer {Interval=TimeSpan.FromMilliseconds(33)};
        SKImage? sprite=null;
        void Draw()
        {
            double t=MediaClock.Now-start;
            if(t>1.65){clock.Stop();t=1.65;}
            var current=movie==null?look:ViewAtHead.Pointer;
            sprite??=PointerArt.Sprite(look.Style,look.White,PointerRole.Arrow);
            preview.Source=Thumbnail(562,192,c=>
            {
                double q=PointerTrajectory.Ease(Math.Min(1,t/.76),.595,0,.003,1);
                SKPoint point=new((float)(85+160*q),95-(float)(22*q));
                double size=Math.Min(124,current.Size*44);
                if(movie!=null&&ViewAtHead.ClickRings)PointerArt.Click(c,point,size,t-.78,current);
                PointerArt.Draw(c,sprite,point,size*(current.Press?PointerTrajectory.PressScale(t-.78):1),0);
            });
        }
        void Replay(){start=MediaClock.Now;clock.Start();}
        clock.Tick+=(_,_)=>Draw();
        preview.Loaded+=(_,_)=>{start=MediaClock.Now-(Sky.Motion?0:.92);Draw();if(Sky.Motion)clock.Start();};
        preview.Unloaded+=(_,_)=>{clock.Stop();sprite?.Dispose();sprite=null;};
        var replay=Sky.Icon("replay","重播预览",Replay,15,28).Paint("Raised").Tone("Accent").Space(8);
        replay.HorizontalAlignment=HorizontalAlignment.Right;replay.VerticalAlignment=VerticalAlignment.Bottom;
        Append(new Border{CornerRadius=new(12),Child=new Grid{Children={preview,replay}}}.Paint("Wash").Space(0,6,0,10));
    }
    private void KeysPage()
    {
        var s=movie!.View.Hints;
        void Change(Func<HintLook,HintLook> f,string? merge=null)=>Global(v=>v with {Hints=f(v.Hints)},merge);
        Check("显示键盘提示（全片）",s.Visible,b=>Change(a=>a with{Visible=b}));
        if(s.Visible)
        {
            Percent("提示大小",s.Size,1,x=>Change(a=>a with{Size=x},"hintSize"),.5,1.6,96);
            Percent("背景不透明度",s.Background,.81,x=>Change(a=>a with{Background=x},"hintBackground"),width:96);
            Percent("整体不透明度",s.Opacity,1,x=>Change(a=>a with{Opacity=x},"hintAlpha"),width:96);
        }
        Check("展开按键轨道",Prefs.ShowKeys,b=>{Prefs.ShowKeys=b;Prefs.Save();ConfigureTracks();});
        Rule();
        Check("下次录制时记录按键",Prefs.Keys,b=>{Prefs.Keys=b;Prefs.Save();});
        Help("仅保留支持的快捷操作和输入活动时间。遇到密码或无法确认的输入区域时暂停提示。");
        if(!movie.Scenes.Any(s=>s.Edit.HintBlocks.Length>0))Help("没有按键记录。当前项目无法添加真实敲击提示或打字声。");
    }
    private bool captionStylesClosed,captionExtras;
    private void OpenCaptionStyles(object sender,RoutedEventArgs e)
    {
        Prefs.SubtitleStylesExpanded=!Prefs.SubtitleStylesExpanded;
        Prefs.Save();RefreshInlineCaptions();
    }
    private void RefreshInlineCaptions()
    {
        AllCueControls.Children.Clear();
        bool show=Prefs.SubtitleStylesExpanded;
        CueChevron.Kind=show?"chevronDown":"chevron";
        AllCueControls.Visibility=Visible(show);
        if(!show)return;
        inlineControls=AllCueControls;
        try{CaptionStyles([]);}
        finally{inlineControls=null;}
    }
    private void CaptionStylePage()
    {
        if(movie==null)return;
        SyncCueFields();
        bool one=editingCue>=0;
        string title=one?"本条字幕的样式":"全部字幕的样式";
        var header=Sky.Button(title,()=>{captionStylesClosed=!captionStylesClosed;RebuildInspector();},"Bare");
        header.HorizontalContentAlignment=HorizontalAlignment.Stretch;
        header.Content=Sky.Pair(Sky.Row(new Symbol("subtitle",16),Sky.Label(title,13,"Ink",true).Space(7)),
            new Symbol(captionStylesClosed?"chevron":"chevronDown",14,"Muted"),32);
        header.Height=34;Append(header.Space(0,0,0,4));
        if(!captionStylesClosed)CaptionStyles(one?[editingCue]:[]);
        if(one)
        {
            var remove=Sky.Button("删除字幕",DeleteCaption,"Tool").Tone("Signal").Space(0,14);
            remove.IsEnabled=movie.Tracks.CanEdit(Lane.Caption);
            Append(remove);
        }
    }
    private void CaptionStyles(int[] indices)
    {
        if(movie==null)return;
        var all=indices.Length==0;
        var cues=movie.Subtitles();
        var v=all?movie.View:cues[indices[0]].Appearance?.Apply(movie.View)??movie.View;
        var s=v.Caption;
        void Change(Func<Layout,Layout> f,string? merge=null)
        {
            if(all){Global(f,merge);return;}
            var lines=movie.Subtitles();
            foreach(int n in indices)if(n<lines.Length)
            {
                var value=lines[n].Appearance?.Apply(movie.View)??movie.View;
                lines[n]=lines[n] with{Appearance=SubtitleAppearance.From(f(value))};
            }
            captions=lines;
            ApplyBatch(movie.WithSubtitles(lines),Targets,merge,"已更新所选字幕样式。");
        }
        void Style(Func<CaptionStyle,CaptionStyle> f,string? merge=null)=>Change(v=>v with{Caption=f(v.Caption)},merge);
        FontControl(s.Family,s.Bold,f=>Style(a=>a with{Family=f}),b=>Style(a=>a with{Bold=b}));
        Append(Swatch("文字颜色",v.CaptionColor,x=>Change(a=>a with{CaptionColor=x},"captionColor")));
        Value("字号",v.CaptionSize*100,Math.Min(2,v.CaptionSize*100),Math.Max(9,v.CaptionSize*100),3,x=>Change(a=>a with {CaptionSize=x/100},"captionSize"),"%",1);
        Percent("底框",v.CaptionBox?s.Alpha:0,1,x=>Change(a=>a with {CaptionBox=x>0,Caption=a.Caption with {Alpha=x}},"captionAlpha"));
        Percent("离底部",s.Margin,.05,x=>Style(a=>a with {Margin=x},"captionMargin"),Math.Min(.02,s.Margin),Math.Max(.6,s.Margin));
        Animation[] modes=[Animation.None,Animation.Fade,Animation.Rise,Animation.Pop,Animation.Type];
        Append(Sky.Segments(["无","淡入","上浮","弹出","打字"],Array.IndexOf(modes,s.Entrance),i=>Style(a=>a with{Entrance=modes[i]}),30).Space(0,4,0,5));
        Check("显示第二语言",s.Secondary,b=>Style(a=>a with{Secondary=b}));
        if(!all&&indices.Any(n=>cues[n].Appearance!=null))
            Append(Sky.Button("恢复全片字幕样式",()=>
            {
                var lines=movie.Subtitles();
                foreach(int n in indices)lines[n]=lines[n] with{Appearance=null};
                ApplyBatch(movie.WithSubtitles(lines),Targets,null,"字幕已恢复跟随全片。");
            },"Bare"));
        if(inlineControls!=null)return;
        Append(Sky.LinkRow("更多样式设置",captionExtras?"收起":"展开","sliders",()=>{captionExtras=!captionExtras;RebuildInspector();},30));
        if(!captionExtras)return;
        if(all)Check("显示字幕",movie.View.ShowCaptions,b=>Global(a=>a with{ShowCaptions=b}));
        if(s.Secondary)
        {
            Check("译文在上",s.TranslationFirst,b=>Style(a=>a with{TranslationFirst=b}));
            Percent("译文字号",s.TranslationSize,.72,x=>Style(a=>a with{TranslationSize=x},"translation"),.4,1.5);
            Append(Swatch("译文颜色",s.SecondColor,x=>Style(a=>a with{SecondColor=x})));
        }
        Rule();
        Append(Swatch("底框颜色",s.Fill,x=>Style(a=>a with{Fill=x})));
        Value("圆角",s.Radius,0,60,10,x=>Style(a=>a with{Radius=x},"cueRadius"));
        Value("描边",s.Stroke,0,10,0,x=>Style(a=>a with{Stroke=x},"cueStroke"),"",1);
        Check("文字阴影",s.Shadow,b=>Style(a=>a with{Shadow=b}));
        Percent("最大宽度",s.Width,.9,x=>Style(a=>a with{Width=x},"cueWidth"),.2);
        Append(Sky.Segments(["左对齐","居中","右对齐"],(int)s.Alignment,i=>Style(a=>a with{Alignment=(TextAlign)i})));
    }
}
