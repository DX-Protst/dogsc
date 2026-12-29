using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Microsoft.Win32;
using SkiaSharp;
using static DogSC.Windows.StudioKit;

namespace DogSC.Windows;

public partial class MainWindow
{
    private static readonly string[] BackdropNames=["纯色","渐变","流体渐变","网格","点阵","线条","壁纸","自定图片","模糊","波浪","棋盘"];
    private static readonly string[] FrameNames=["无边框","macOS 窗口","Windows 窗口","浏览器","手机","平板","显示器"];
    private static readonly string[] ShapeNames=["原始","圆角","圆形","方圆"];
    private sealed record Pattern(string Name,int Category,Backdrop Kind,string A,string B,string C="2158AA",double Angle=0,double Intensity=.55,double Spacing=40);
    private static readonly Pattern[] Patterns=[
        new("午夜蓝",0,Backdrop.Wallpaper,"040C25","427FEF","5098FE",120),
        new("白昼",0,Backdrop.Wallpaper,"C1E7FF","F8F9FA","6BC6FF",65),
        new("霞光",0,Backdrop.Wallpaper,"F9CF8F","F78992","B13EBA",120),
        new("青山",0,Backdrop.Wallpaper,"076E70","BAF0D0","288678",-35),
        new("石墨",0,Backdrop.Gradient,"12131B","484957",Angle:75),
        new("雾紫",0,Backdrop.Gradient,"D6BBFB","6C72CF",Angle:30),
        new("深色网格",1,Backdrop.Grid,"0F0F0F","535353",Intensity:.72),
        new("浅色网格",1,Backdrop.Grid,"F6F6F6","BDBDBD",Intensity:.84),
        new("深色点阵",1,Backdrop.Dots,"0F0F10","F5D893",Intensity:.82),
        new("浅色点阵",1,Backdrop.Dots,"F8F8F8","7D7D7D",Intensity:.82),
        new("等角网格",1,Backdrop.Grid,"101010","9D988D",Angle:45,Intensity:.46),
        new("斜线",1,Backdrop.Lines,"F7F8FA","687590",Angle:45,Intensity:.32,Spacing:24),
        new("棋盘",1,Backdrop.Checker,"F9F9F9","D8D8DC"),
        new("流体渐变",2,Backdrop.Fluid,"061633","146BF5","14D4F5",-29,1),
        new("暖霞",2,Backdrop.Fluid,"A63B42","E89743","FFF7AB",100,.76),
        new("水波",2,Backdrop.Waves,"345CB8","111B37","209EDD",45,.8),
        new("紫罗兰",2,Backdrop.Fluid,"34235A","5D43B8","F983CA",0,.91),
        new("晨曦",2,Backdrop.Waves,"FFA558","DE8196","FFBF8B",40,.78),
        new("深海",2,Backdrop.Waves,"052F3C","003451","0F9BBF",40,.93)];
    private int? patternPage;
    private static ImageSource Thumbnail(int w,int h,Action<SKCanvas> render)
    {
        using var frame=new PixelFrame(w,h,false);
        using var s=frame.Surface();s.Canvas.Clear(SKColors.Transparent);render(s.Canvas);
        s.Canvas.Flush();
        var result=BitmapSource.Create(w,h,96,96,PixelFormats.Pbgra32,null,frame.Bytes,w*4);
        result.Freeze();return result;
    }
    private static Button Tile(object content,bool selected,Action click,string label,double height=67)
    {
        var b=Sky.Button(label,click,"Bare");
        b.ToolTip=label;b.Height=height;b.Margin=new Thickness(2);
        b.HorizontalContentAlignment=HorizontalAlignment.Stretch;
        var face=new Border{CornerRadius=new(10),BorderThickness=new Thickness(selected?1.7:0),
            BorderBrush=Sky.Ink("Accent"),Height=height,ClipToBounds=true}.Paint(selected?"Wash":"Well");
        if(content is UIElement child)face.Child=child;
        else if(content is ImageBrush brush)face.Background=brush;
        b.Content=face;
        return b;
    }
    private void Miniature()
    {
        var preview=new Image{Stretch=Stretch.Uniform};
        preview.SetBinding(Image.SourceProperty,new Binding("Source"){Source=Composed});
        var live=new Border{Background=new VisualBrush(Player){Stretch=Stretch.Uniform}};
        var frame=new Border{Height=141,CornerRadius=new CornerRadius(10),ClipToBounds=true,
            Child=new Grid{Children={live,preview}}}.Paint("Well");
        Append(frame.Space(0,2,0,12));
    }
    private void BackdropPage()
    {
        var v=ViewAtHead;var d=v.Decor;
        Scope();Miniature();
        int page=patternPage??d.Kind switch {Backdrop.Picture or Backdrop.Blur or Backdrop.Solid=>3,Backdrop.Fluid or Backdrop.Waves=>2,
            Backdrop.Grid or Backdrop.Lines or Backdrop.Dots or Backdrop.Checker=>1,_=>0};
        Append(Sky.Segments(["壁纸","网格","动效","自定"],page,i=>{patternPage=i;RebuildInspector();},30));
        if(page!=3)
        {
            Button Preset(Pattern p)
            {
                var look=v with {Background=p.A,Inset=.15,Decor=DecorFor(p)};
                using var composer=new FrameComposer(new Movie([Current],look,new()){Tracks=new([],[Lane.Picture,Lane.Keys,Lane.Caption])},0,172,172);
                using var surface=SKSurface.Create(new SKImageInfo(172,172));
                composer.Draw(surface,0,null);using var snapshot=surface.Snapshot();
                var image=Thumbnail(172,172,c=>c.DrawImage(snapshot,0,0));
                bool selected=d.Kind==p.Kind&&v.Background==p.A&&d.End==p.B;
                var label=new Border{CornerRadius=new(4),Padding=new Thickness(5,2,5,2),HorizontalAlignment=HorizontalAlignment.Left,
                    VerticalAlignment=VerticalAlignment.Bottom,Margin=new Thickness(6),Background=new SolidColorBrush(Color.FromArgb(145,0,0,0)),
                    Child=new TextBlock{Text=p.Name,Foreground=Brushes.White,FontSize=10,FontWeight=FontWeights.SemiBold}};
                var button=Tile(label,selected,()=>Look(a=>a with{Decor=DecorFor(p),Background=p.A,Inset=a.Inset==0?100d/1080:a.Inset}),p.Name,83);
                var tile=(Border)button.Content;
                tile.Background=new ImageBrush(image){Stretch=Stretch.UniformToFill};
                return button;
            }
            Decoration DecorFor(Pattern p)=>d with {Kind=p.Kind,End=p.B,Third=p.C,Intensity=p.Intensity,PatternSize=p.Spacing,Angle=p.Angle,Picture=null};
            Append(Tiles(3,Patterns.Where(p=>p.Category==page).Select(Preset)).Space(-2,7,-2,5));
        }
        else
        {
            Append(Sky.Segments(["纯色","渐变","图片","模糊"],d.Kind switch{Backdrop.Solid=>0,Backdrop.Gradient=>1,Backdrop.Picture=>2,Backdrop.Blur=>3,_=>-1},
                i=>{if(i==2)ChooseBackdrop();else Look(a=>a with {Inset=a.Inset==0?.0926:a.Inset,
                    Decor=a.Decor with{Kind=i==0?Backdrop.Solid:i==1?Backdrop.Gradient:Backdrop.Blur,Picture=null}});},29).Space(0,8,0,5));
            if(d.Kind==Backdrop.Picture)ActionButton("photoAdd","替换背景图片…",ChooseBackdrop);
        }
        if(d.Kind is not(Backdrop.Picture or Backdrop.Blur))
        {
            Append(Swatch("底色",v.Background,hex=>Look(a=>a with{Background=hex},"base")));
            if(d.Kind!=Backdrop.Solid)
            {
                Append(Swatch("颜色",d.End,hex=>Decor(a=>a with{End=hex},"end")));
                Value("角度",d.Angle,-180,180,0,x=>Decor(a=>a with{Angle=x},"angle"),"°");
            }
            if(d.Kind is Backdrop.Fluid or Backdrop.Wallpaper or Backdrop.Waves)
                Append(Swatch("点缀色",d.Third,hex=>Decor(a=>a with{Third=hex},"third")));
            if(page==1)Value("间距",d.PatternSize,16,240,40,x=>Decor(a=>a with{PatternSize=x},"spacing"));
            if(d.Kind==Backdrop.Fluid)Percent("范围",d.PatternSize/40,1,x=>Decor(a=>a with{PatternSize=x*40},"auroraSize"),.1,4);
            if(d.Kind is not(Backdrop.Solid or Backdrop.Gradient))
                Percent("强度",d.Intensity,1,x=>Decor(a=>a with{Intensity=x},"strength"));
        }
        else Percent("模糊",d.Blur,0,x=>Decor(a=>a with{Blur=x},"blur"));
        if(v.Inset==0)Help("把布局边距调大，就能看到背景。");
        Value("边距",v.Inset*1080,0,250,100,x=>Look(a=>a with{Inset=x/1080},"inset"));
    }
    private async void ChooseBackdrop()
    {
        var picker=new OpenFileDialog{Title="选择背景图片",Filter="图片|*.jpg;*.jpeg;*.png;*.webp;*.bmp"};
        if(picker.ShowDialog(this)!=true)return;
        await WorkAsync("读取背景图片",async token=>
        {
            await Tools.ProbeAsync(picker.FileName);token.ThrowIfCancellationRequested();
            Look(v=>v with {Inset=v.Inset==0?.0926:v.Inset,Decor=v.Decor with{Kind=Backdrop.Picture,Picture=picker.FileName}});
        });
    }

    private void LayoutPage()
    {
        var v=ViewAtHead;var d=v.Decor;
        Percent("水平",d.X,.5,x=>Decor(a=>a with{X=x},"X"));
        Percent("垂直",d.Y,.5,x=>Decor(a=>a with{Y=x},"Y"));
        Value("素材缩放",d.Scale,.25,4,1,x=>Decor(a=>a with {Scale=x},"scale"),"×",2,.01);
        Rule();
        Value("边距",v.Inset*1080,0,250,100,x=>Look(a=>a with {Inset=x/1080},"inset"));
        Value("圆角",d.Radius,0,120,24,x=>Decor(a=>a with{Radius=x},"radius"));
        Value("描边",d.Border,0,36,0,x=>Decor(a=>a with{Border=x},"line"));
        Append(Swatch("描边颜色",d.Edge,x=>Decor(a=>a with{Edge=x},"edge")));
        Percent("不透明度",d.BorderAlpha,1,x=>Decor(a=>a with{BorderAlpha=x},"edgeAlpha"));
        Percent("阴影",d.Shadow,.28,x=>Decor(a=>a with{Shadow=x},"shadow"));
        Value("旋转",d.Tilt,-180,180,0,x=>Decor(a=>a with {Tilt=x},"rotate"),"°");
        EnumChoice("适配",["适应","填充","拉伸"],(int)d.Fit,i=>Decor(a=>a with {Fit=(FrameFit)i}));
        Append(IconText("undo","恢复位置与大小",()=>Decor(a=>a with{X=.5,Y=.5,Scale=1})).Space(0,4));
    }
    private void CropPage()
    {
        Scope();
        var d=ViewAtHead.Decor;
        var box=d.Crop??UnitRect.Full;
        TitleLine("裁剪范围");
        Help("在监视器中拖动选框或四角。也可输入精确的百分比。");
        void Edge(string name,double current,Func<UnitRect,double,UnitRect> f)=>
            Percent(name,current,0,v=>Decor(a=>a with {Crop=f(a.Crop??UnitRect.Full,v)},"crop"+name),0,.98);
        Edge("左",box.X,(b,v)=>b with {X=Math.Min(v,b.X+b.W-.01),W=Math.Max(.01,b.X+b.W-v)});
        Edge("上",box.Y,(b,v)=>b with {Y=Math.Min(v,b.Y+b.H-.01),H=Math.Max(.01,b.Y+b.H-v)});
        Edge("右",1-box.X-box.W,(b,v)=>b with {W=Math.Max(.01,1-b.X-v)});
        Edge("下",1-box.Y-box.H,(b,v)=>b with {H=Math.Max(.01,1-b.Y-v)});
        Rule();
        Append(Sky.Pair(Sky.Button("还原",()=>Decor(a=>a with{Crop=null}),"Tool"),
            Sky.Button("完成",()=>Inspect(Pane.Canvas),"Primary")));
    }

    private void FramePage()
    {
        Scope();Miniature();
        var d=ViewAtHead.Decor;
        string[] icons=["noFrame","window","window","globe","recPhone","portrait","display"];
        Append(Tiles(3,FrameNames.Select((name,i)=>
        {
            var text=Sky.Label(name,11,d.Frame==(Mockup)i?"Accent":"Body",true);
            text.HorizontalAlignment=HorizontalAlignment.Center;
            return Tile(Sky.Column(new Symbol(icons[i],29,d.Frame==(Mockup)i?"Accent":"Body").Space(0,8,0,6),text),
                d.Frame==(Mockup)i,()=>Decor(a=>a with{Frame=(Mockup)i}),name,67);
        })));
        if(d.Frame==Mockup.None)return;
        Rule();
        if(d.Frame is Mockup.Tablet or Mockup.Phone)
            Append(Sky.Segments(["跟随","竖屏","横屏"],d.Orientation,i=>Decor(a=>a with{Orientation=i})).Space(0,0,0,8));
        if(d.Frame is Mockup.Mac or Mockup.Browser or Mockup.Windows)
        {
            Append(Sky.Segments(["浅色","深色"],d.Dark?1:0,i=>Decor(a=>a with{Dark=i==1})));
            TitleLine("窗口标题");
            Append(Input(d.Title,t=>Decor(a=>a with{Title=t}),limit:120));
            if(d.Frame==Mockup.Browser)
            {
                TitleLine("浏览器地址");Append(Input(d.Url,t=>Decor(a=>a with{Url=t}),limit:240));
            }
            Percent("工具栏",d.Toolbar,1,v=>Decor(a=>a with{Toolbar=v},"toolbar"),.65,1.6);
        }
        else Percent("边框",d.Bezel,1,v=>Decor(a=>a with{Bezel=v},"bezel"),.6,1.6);
        Value("外圆角",d.Outside??24,0,160,24,v=>Decor(a=>a with{Outside=v},"outside"));
        Value("内圆角",d.Inside??12,0,160,12,v=>Decor(a=>a with{Inside=v},"inside"));
        ActionButton("undo","还原样机参数",()=>Decor(a=>a with {Outside=null,Inside=null,Toolbar=1,Bezel=1}));
    }

    private void CameraPage()
    {
        Scope();
        var v=ViewAtHead;var p=v.Pip;
        Check("显示摄像头",v.Camera,on=>Look(a=>a with{Camera=on}));
        if(!v.Camera)return;
        Miniature();
        Append(Sky.Segments(ShapeNames,(int)p.Shape,i=>CameraLook(a=>a with {Shape=(Shape)i}),30));
        Percent("大小",v.CameraWidth,.24,x=>Look(a=>a with{CameraWidth=x},"pipSize"),.1,.8);
        EnumChoice("位置",["右下角","左下角","右上角","左上角"],(int)v.CameraCorner,i=>
            Look(a=>a with {CameraCorner=(Corner)i,Pip=a.Pip with {X=null,Y=null}}));
        Check("水平镜像",v.Mirror,b=>Look(a=>a with{Mirror=b}));
        Check("避开焦点",p.Follow,b=>CameraLook(a=>a with{Follow=b}));
        if(p.Shape==Shape.Rounded)Value("圆角",p.Radius,0,240,24,x=>CameraLook(a=>a with{Radius=x},"pipRadius"));
        Value("描边",p.Border,0,32,2,x=>CameraLook(a=>a with{Border=x},"pipStroke"));
        Append(Swatch("描边颜色",p.Edge,x=>CameraLook(a=>a with{Edge=x})));
        Percent("阴影",p.Shadow,0,x=>CameraLook(a=>a with{Shadow=x},"pipShadow"));
        Percent("不透明度",p.Opacity,1,x=>CameraLook(a=>a with{Opacity=x},"pipOpacity"));
        Percent("放大时",p.ScaleOnZoom,1,x=>CameraLook(a=>a with{ScaleOnZoom=x},"pipScale"),.15,1.5);
        Rule();
        TitleLine("相机构图");
        Value("焦距",p.Zoom,1,5,1,x=>CameraLook(a=>a with{Zoom=x},"pipZoom"),"×",2);
        Percent("水平",p.FocusX,.5,x=>CameraLook(a=>a with{FocusX=x},"pipX"));
        Percent("垂直",p.FocusY,.5,x=>CameraLook(a=>a with{FocusY=x},"pipY"));
        Percent("亮度",p.Brightness,0,x=>CameraLook(a=>a with {Brightness=x},"bright"),-1,1);
        Percent("美颜",p.Beauty,0,x=>CameraLook(a=>a with{Beauty=x},"beauty"));
        Rule();
        ActionButton("camera","选择外部视频…",()=>AddOverlay(this,new()));
        if(v.Overlay!=null)ActionButton("trash","移除外部视频",()=>RemoveOverlay(this,new()));
    }
}
