using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using SkiaSharp;
using static DogSC.Windows.StudioKit;

namespace DogSC.Windows;

public partial class MainWindow
{
    private void OpeningPage()
    {
        if(movie==null)return;
        var o=movie.View.Opening;
        void Intro(Func<Opening,Opening> f,string? key=null)=>Global(v=>v with{Opening=f(v.Opening)},key);
        var art=new Image{Stretch=Stretch.Uniform};
        var stage=new Grid{Children={art},Height=146,ClipToBounds=true};
        var face=new Border{CornerRadius=new(10),Child=stage,ClipToBounds=true}.Paint("Well");
        face.SizeChanged+=(_,_)=>face.Clip=new RectangleGeometry(new Rect(face.RenderSize),10,10);
        if(!o.Enabled)
        {
            var disabled=Sky.Label("未启用",11,null,true);disabled.Foreground=Brushes.White;
            stage.Children.Add(new Border{CornerRadius=new(10),Background=new SolidColorBrush(Color.FromArgb(128,0,0,0)),
                Padding=new(9,1,9,1),Height=20,HorizontalAlignment=HorizontalAlignment.Left,VerticalAlignment=VerticalAlignment.Bottom,
                Child=disabled,Margin=new(10)});
        }
        CancellationTokenSource? sample=null;
        void Play()
        {
            if(movie==null)return;
            sample?.Cancel();
            sample=CancellationTokenSource.CreateLinkedTokenSource(lifetime.Token);
            var run=sample;
            _=RenderSample();
            async Task RenderSample()
            {
                try{await OpeningFrames(movie,art,run.Token);}
                catch(OperationCanceledException){}
                catch(Exception err){System.Diagnostics.Debug.WriteLine(err.Message);}
                finally{if(sample==run)sample=null;run.Dispose();}
            }
        }
        art.Loaded+=(_,_)=>Play();art.Unloaded+=(_,_)=>sample?.Cancel();
        stage.MouseLeftButtonDown+=(_,e)=>{e.Handled=true;Play();};
        Append(face.Space(0,0,0,6));
        Check("启用开场",o.Enabled,b=>Intro(a=>a with{Enabled=b}));
        if(!o.Enabled)return;
        TitleLine("方式");
        var cards=new UniformGrid{Columns=3};
        void Choice(OpeningKind kind,string title)
        {
            var icon=OpeningChoice(kind);
            bool on=kind==o.Kind;
            var name=Sky.Label(title,11,on?"Accent":"Ink",true);name.HorizontalAlignment=HorizontalAlignment.Center;
            var tile=Sky.Button(title,()=>Intro(a=>a with{Kind=kind,Duration=Math.Clamp(a.Duration,.4,8)}),"Bare");
            tile.Padding=new(0);tile.Height=78;tile.Margin=new(1,0,1,0);
            tile.HorizontalContentAlignment=HorizontalAlignment.Stretch;
            tile.Content=new Border{CornerRadius=new(10),Padding=new(4),BorderThickness=new(1.5),
                Background=on?Sky.Ink("Wash"):Brushes.Transparent,BorderBrush=on?Sky.Ink("Accent"):Brushes.Transparent,
                Child=Sky.Column(icon,name.Space(0,4))};
            cards.Children.Add(tile);
        }
        Choice(OpeningKind.Spotlight,"聚光");Choice(OpeningKind.Triptych,"三联");Choice(OpeningKind.Headline,"大字");
        Append(cards);
        if(o.Kind==OpeningKind.Headline)
        {
            var text=Input(o.Title,t=>Intro(a=>a with{Title=t}),limit:32);
            text.ToolTip="写一句开场标题";
            var placeholder=Sky.Label("写一句开场标题",12,"Mark").Space(9);
            placeholder.IsHitTestVisible=false;placeholder.Visibility=Visible(text.Text.Length==0);
            text.TextChanged+=(_,_)=>placeholder.Visibility=Visible(text.Text.Length==0);
            Append(new Grid{Children={text,placeholder}}.Space(0,8));
            if(string.IsNullOrWhiteSpace(o.Title))Help("标题留空时使用聚光效果");
        }
        else if(o.Kind==OpeningKind.Classic)
        {
            TitleLine("标题");Append(Input(o.Title,t=>Intro(a=>a with{Title=t})));
            TitleLine("副标题");Append(Input(o.Subtitle,t=>Intro(a=>a with{Subtitle=t})));
            Check("显示 DogSC 图标",o.ShowLogo,b=>Intro(a=>a with{ShowLogo=b}));
            EnumChoice("入场",AnimationNames,(int)o.Animation,i=>Intro(a=>a with{Animation=(Animation)i}));
            Append(Swatch("文字颜色",o.Color,x=>Intro(a=>a with{Color=x})));
            Append(Swatch("背景",o.Background,x=>Intro(a=>a with{Background=x})));
            Percent("不透明度",o.Opacity,.88,x=>Intro(a=>a with{Opacity=x},"introAlpha"));
        }
        bool legacy=o.Kind==OpeningKind.Classic;
        var duration=Adjust("总时长",o.Duration,legacy?.25:.4,legacy?15:8,legacy?2:1.5,x=>
            Intro(a=>a with{Duration=x},"introLength"),"s",2,.05,49);
        var play=Sky.Icon("play","预览开场",()=>
        {
            if(movie==null)return;
            Pause();Seek(0);auditionEnd=Math.Min(movie.Length,movie.View.Opening.Duration);StartPlayback();
        },14,27);
        Append(Sky.Pair(duration,play.Space(8),38).Space(0,9));
    }
    private static Border OpeningChoice(OpeningKind kind)
    {
        var icon=new Grid{ClipToBounds=true,Background=new LinearGradientBrush(Color.FromRgb(10,26,66),Color.FromRgb(31,112,245),45)};
        if(kind==OpeningKind.Headline)
        {
            var title=Sky.Label("Aa",24,null,true);title.Foreground=Brushes.White;
            var body=Sky.Column(title,new Border{Height=2,CornerRadius=new(1),Background=Brushes.Cyan});
            body.HorizontalAlignment=HorizontalAlignment.Center;body.VerticalAlignment=VerticalAlignment.Center;icon.Children.Add(body);
        }
        else if(kind==OpeningKind.Triptych)
        {
            var grid=new UniformGrid{Columns=3,Margin=new(-6),RenderTransformOrigin=new(.5,.5),RenderTransform=new RotateTransform(-12)};
            foreach(double dy in new[]{9d,0,-8})
            {
                var g=new LinearGradientBrush(Color.FromArgb(217,255,255,255),Colors.Transparent,45);
                g.GradientStops.Add(new(Color.FromArgb(68,0,255,255),.5));
                grid.Children.Add(new Border{Margin=new(1,0,1,0),Background=g,RenderTransform=new TranslateTransform(0,dy)});
            }
            icon.Children.Add(grid);
        }
        else
        {
            icon.Children.Add(new System.Windows.Shapes.Ellipse{Width=52,Height=52,Fill=new RadialGradientBrush(Colors.Cyan,Colors.Transparent)});
            icon.Children.Add(new System.Windows.Shapes.Ellipse{Width=33,Height=33,Stroke=Brushes.White,Opacity=.7});
            icon.Children.Add(new Symbol("cursor",16){Foreground=Brushes.White});
        }
        var frame=new Border{Child=icon,Height=46,CornerRadius=new(7)};
        frame.SizeChanged+=(_,_)=>frame.Clip=new RectangleGeometry(new Rect(frame.RenderSize),7,7);
        return frame;
    }
    private async Task OpeningFrames(Movie film,Image art,CancellationToken ct)
    {
        await Task.Delay(40,ct);
        var size=RenderPlan.Canvas(film);
        double factor=Math.Min(532d/size.Width,292d/size.Height);
        int w=Math.Max(2,(int)(size.Width*factor/2)*2),h=Math.Max(2,(int)(size.Height*factor/2)*2);
        var clean=film with {View=film.View with {Opening=Opening.Default,ShowCaptions=false}};
        byte[] raw=await Tools.ExactAsync(clean,clean.Locate(0),w,h,ct);
        ct.ThrowIfCancellationRequested();
        using var input=new PixelFrame(w,h);
        raw.AsSpan(0,input.Bytes.Length).CopyTo(input.Bytes);
        using var source=input.Image();
        using var result=new PixelFrame(w,h);
        using var surface=result.Surface();
        using var composer=new FrameComposer(film,0,w,h);
        using var tint=FrameComposer.Tint(.35f);
        using var gray=new SKPaint{ColorFilter=tint};
        var image=new WriteableBitmap(w,h,96,96,PixelFormats.Pbgra32,null);art.Source=image;
        var o=film.View.Opening;
        var clock=System.Diagnostics.Stopwatch.StartNew();
        double length=Math.Min(2.4,o.Duration);
        while(!ct.IsCancellationRequested)
        {
            bool run=Sky.Motion&&o.Enabled&&!playing&&!adjusting&&clock.Elapsed.TotalSeconds<length;
            double time=o.Duration*(run?clock.Elapsed.TotalSeconds/length:.18);
            surface.Canvas.DrawImage(source,0,0,o.Enabled?null:gray);
            if(o.Kind==OpeningKind.Classic&&o.Enabled)composer.Intro(surface.Canvas,time);
            else composer.DrawOpening(surface,time);
            surface.Canvas.Flush();image.WritePixels(new(0,0,w,h),result.Bytes,w*4,0);
            if(!run)break;
            await Task.Delay(16,ct);
        }
    }
}
