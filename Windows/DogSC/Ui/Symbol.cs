using System.Windows;
using System.Windows.Documents;
using System.Windows.Media;

namespace DogSC.Windows;

public sealed class Symbol : FrameworkElement
{
    public static readonly DependencyProperty KindProperty = DependencyProperty.Register(nameof(Kind), typeof(string),
        typeof(Symbol), new FrameworkPropertyMetadata("", FrameworkPropertyMetadataOptions.AffectsRender));
    public string Kind { get => (string)GetValue(KindProperty); set => SetValue(KindProperty,value); }
    public static readonly DependencyProperty ForegroundProperty = TextElement.ForegroundProperty.AddOwner(typeof(Symbol),
        new FrameworkPropertyMetadata(Brushes.Black,FrameworkPropertyMetadataOptions.Inherits|FrameworkPropertyMetadataOptions.AffectsRender));
    public Brush Foreground { get => (Brush)GetValue(ForegroundProperty); set => SetValue(ForegroundProperty,value); }

    public Symbol()
    {
        Width=Height=18;
        VerticalAlignment=VerticalAlignment.Center;
        HorizontalAlignment=HorizontalAlignment.Center;
        IsHitTestVisible=false;
    }
    public Symbol(string kind,double size=18,string? color=null) : this()
    {
        Kind=kind;
        Width=Height=size;
        if(color!=null)SetResourceReference(ForegroundProperty,color);
    }

    private static readonly Dictionary<string,Geometry> Shapes=new();
    private static Geometry Shape(string path)
    {
        if(!Shapes.TryGetValue(path,out var g))
        {
            g=Geometry.Parse(path);
            g.Freeze();
            Shapes[path]=g;
        }
        return g;
    }
    protected override void OnRender(DrawingContext g)
    {
        if(Kind is "dog" or "dogSmall") { DrawDog(g);return; }
        if (!InkPaths.Icons.TryGetValue(Kind,out var ink)) return;
        Draw(g,Kind,ink,Foreground,new(0,0,ActualWidth,ActualHeight));
    }
    internal static void Draw(DrawingContext g,string kind,Brush color,Rect area)
    {
        if (InkPaths.Icons.TryGetValue(kind,out var ink))Draw(g,kind,ink,color,area);
    }
    private static void Draw(DrawingContext g,string kind,(string Outline,string Face,string Accent) ink,Brush color,Rect area)
    {
        double size=Math.Min(area.Width,area.Height),unit=size/20;
        if(unit<=0)return;
        g.PushTransform(new TranslateTransform(area.X+(area.Width-size)/2,area.Y+(area.Height-size)/2));
        g.PushTransform(new ScaleTransform(unit,unit));
        if(kind is "previousFrame" or "deleteRight")g.PushTransform(new ScaleTransform(-1,1,10,10));
        else if(kind is "layerDown" or "layerBottom")g.PushTransform(new ScaleTransform(1,-1,10,10));
        double thickness=kind switch
        {
            "sun" or "moon" => 1.76,
            "arrowUpRight" => 2,
            "settings" or "sliders" => Math.Max(1.25/unit,1.82),
            "projects" or "record" => Math.Max(Math.Min(1.18/unit,2.38),1.72),
            "grip" => 2,
            _ => size>=28 ? 1.5 : Math.Clamp(size*1.5/20,1.25,1.6)/unit
        };
        bool solid=kind is "play" or "pause" or "previousFrame" or "nextFrame" or "stop" or "starFilled" or "lightning" or "lightningOff";
        if(ink.Face.Length!=0 && !solid)
        {
            g.PushOpacity(kind is "settings" or "sliders" or "projects"?.155:.18);
            g.DrawGeometry(color,null,Shape(ink.Face));
            g.Pop();
        }
        if(ink.Accent.Length!=0)g.DrawGeometry(color,null,Shape(ink.Accent));
        var pen=new Pen(color,thickness){StartLineCap=PenLineCap.Round,EndLineCap=PenLineCap.Round,LineJoin=PenLineJoin.Round};
        if(ink.Outline.Length!=0)g.DrawGeometry(solid?color:null,solid?null:pen,Shape(ink.Outline));
        if(kind=="lightningOff")g.DrawLine(pen,new Point(2,2),new Point(18,18));
        if(kind is "previousFrame" or "deleteRight" or "layerDown" or "layerBottom")g.Pop();
        g.Pop();g.Pop();
    }

    private void DrawDog(DrawingContext g)
    {
        // The original DogArtwork uses screen-space gradients clipped to the portrait.
        if(Kind=="dogSmall")
        {
            g.PushTransform(new ScaleTransform(ActualWidth/912,ActualHeight/912));
            g.PushTransform(new TranslateTransform(-56,-44));
            g.DrawGeometry(Foreground,null,Shape("F0"+InkPaths.Outer+InkPaths.Profile));
            g.DrawEllipse((Brush)FindResource("FocusInk"),null,new Point(550,463),42,42);
            g.Pop();g.Pop();
            return;
        }
        static Color C(uint c)=>Color.FromRgb((byte)(c>>16),(byte)(c>>8),(byte)c);
        void Gradient(string path,int x1,int y1,int x2,int y2,params uint[] stops)
        {
            var brush=new LinearGradientBrush{MappingMode=BrushMappingMode.Absolute,StartPoint=new(x1,y1),EndPoint=new(x2,y2)};
            for(int i=0;i<stops.Length;i++)brush.GradientStops.Add(new(C(stops[i]),i/(stops.Length-1d)));
            g.DrawGeometry(brush,null,Shape(path));
        }
        g.PushTransform(new ScaleTransform(ActualWidth/1000,ActualHeight/1000));
        Gradient(InkPaths.Outer,328,121,647,825,0x263B56,0x0D1930,0x050E20);
        g.PushClip(Shape(InkPaths.Outer));
        Gradient(InkPaths.FarEar,376,257,529,461,0x9BCFFF,0x3187F5);
        Gradient(InkPaths.Profile,374,225,587,687,0xFFFFFF,0xE1F0FF);
        Gradient(InkPaths.Ear,334,298,451,409,0xE1F0FF,0x9BCFFF);
        Gradient(InkPaths.Nose,328,121,647,825,0x263B56,0x0D1930,0x050E20);
        g.PushClip(Shape(InkPaths.Profile));
        Gradient(InkPaths.Collar,261,625,596,814,0x9BCFFF,0x3187F5,0x2158AA);
        g.Pop();
        g.DrawEllipse(new SolidColorBrush(C(0x0D1930)),null,new Point(550,463),26.5,26.5);
        g.Pop();g.Pop();
    }
}
