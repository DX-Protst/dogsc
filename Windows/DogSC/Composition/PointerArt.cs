using SkiaSharp;

namespace DogSC.Windows;

internal static partial class PointerArt
{
    private const string Rounded="M-5 3Q0 -4 5 3L29 56Q35 70 22 66L6 58Q0 55 -6 58L-22 66Q-35 70 -29 56Z";
    private const int Origin=120,Grid=240,Factor=2;

    public static SKImage Sprite(PointerStyle style,bool white,PointerRole role)
    {
        using var surface=SKSurface.Create(new SKImageInfo(Grid*Factor,Grid*Factor));
        var c=surface.Canvas;
        c.Clear(SKColors.Transparent);
        c.Scale(Factor);c.Translate(Origin,Origin);
        using var shadow=SKImageFilter.CreateDropShadow(0,4,4,4,new SKColor(0x42000000));
        using var shade=new SKPaint{ImageFilter=shadow};
        c.SaveLayer(shade);
        bool theme=style>=PointerStyle.Orbit;
        bool system=style==PointerStyle.Automatic;
        var navy=new SKColor(0xff0b1424);
        var tint=new SKColor(0xff000000|Spec(style).Ink);
        var ink=system||white&&!theme?SKColors.White:theme?tint:navy;
        var edge=system||white&&!theme?navy:SKColors.White;
        using var pen=new SKPaint{IsAntialias=true,StrokeCap=style==PointerStyle.Arcade?SKStrokeCap.Square:SKStrokeCap.Round,
            StrokeJoin=style==PointerStyle.Arcade?SKStrokeJoin.Miter:SKStrokeJoin.Round};
        void Path(string svg,SKColor color,float width=0)
        {
            using var path=SKPath.ParseSvgPathData(svg);
            pen.Color=color;pen.StrokeWidth=width;pen.Style=width>0?SKPaintStyle.Stroke:SKPaintStyle.Fill;
            c.DrawPath(path,pen);
        }
        void Accent(string svg,float width){Path(svg,edge,width+7);Path(svg,ink,width);}
        if(role==PointerRole.Arrow)
        {
            if(theme)Illustration(c,style);
            else if(system)
            {
                const string arrow="M0 0V79L20 60L35 92L50 85L35 54H64Z";
                pen.StrokeJoin=SKStrokeJoin.Miter;Path(arrow,edge,5);Path(arrow,ink);
            }
            else
            {
                c.RotateDegrees(-34);
                Path(Rounded,edge,7);Path(Rounded,ink);
            }
        }
        else if(role==PointerRole.Hand)
        {
            c.Translate(-42,-15);
            const string hand="M41 82Q33 76 18 59Q14 53 19 49Q23 46 29 51L35 56L35 22Q35 15 42 15Q49 15 49 22L49 39Q57 32 64 40Q73 35 79 45Q92 42 92 56Q92 70 80 82Q82 84 82 88Q82 94 76 94L45 94Q39 94 39 88Q39 84 41 82Z";
            var contour=theme?navy:edge;
            Path(hand,contour,7);Path(hand,theme?SKColors.White:ink);
            if(theme)
            {
                using var path=SKPath.ParseSvgPathData(hand);
                c.Save();c.ClipPath(path,SKClipOperation.Intersect,true);
                pen.Color=ink;c.DrawRect(39,82,43,12,pen);
                c.Restore();
            }
            Path("M41 82H80M49 39L49.5 48M64 40L64.5 49M79 45L79.5 54",contour,3.5f);
            if(style is PointerStyle.Puppy or PointerStyle.Rabbit)
            {
                pen.Color=tint;pen.Style=SKPaintStyle.Fill;
                c.DrawCircle(61,68,6,pen);c.DrawCircle(53,60,3,pen);c.DrawCircle(61,56,3,pen);c.DrawCircle(69,60,3,pen);
            }
        }
        else
        {
            c.Translate(-56,-56);
            switch(role)
            {
                case PointerRole.IBeam:Accent("M56 25V87M40 19Q52 19 56 25Q60 19 72 19M40 93Q52 93 56 87Q60 93 72 93",7);break;
                case PointerRole.Cross:Accent("M56 18V40M56 72V94M18 56H40M72 56H94M52 56a4 4 0 1 1 8 0a4 4 0 1 1 -8 0",6);break;
                case PointerRole.No:Accent("M24 56a32 32 0 1 1 64 0a32 32 0 1 1 -64 0M34 34L78 78",9);break;
                case PointerRole.Move:Accent("M56 18V94M18 56H94M43 31L56 18L69 31M43 81L56 94L69 81M31 43L18 56L31 69M81 43L94 56L81 69",6);break;
            }
        }
        c.Restore();
        return surface.Snapshot();
    }

    internal static readonly SKSamplingOptions Smooth=new(SKFilterMode.Linear,SKMipmapMode.None);
    public static void Draw(SKCanvas c,SKImage sprite,SKPoint tip,double height,double roll,float opacity=1)
    {
        c.Save();
        c.Translate(tip.X,tip.Y);
        if(roll!=0)c.RotateRadians((float)roll);
        float r=(float)(Origin*height/94);
        using var pen=opacity>=1?null:new SKPaint{Color=SKColors.White.WithAlpha((byte)(Math.Clamp(opacity,0,1)*255))};
        c.DrawImage(sprite,new SKRect(-r,-r,r,r),Smooth,pen);
        c.Restore();
    }

    internal static void Click(SKCanvas c,SKPoint tip,double height,double elapsed,PointerLook settings)
    {
        double p=elapsed/(settings.Effect switch{ClickEffect.Ripple=>.36,ClickEffect.Glow=>.32,ClickEffect.Pulse=>.38,_=>.22});
        if(p<0||p>=1||settings.Effect==ClickEffect.None)return;
        double h=height*Math.Clamp(settings.ClickScale,.4,3),alpha=Math.Clamp(settings.ClickOpacity,.05,1);
        var color=SKColor.TryParse(settings.Tint,out var tint)?tint:new SKColor(0xff000000|Spec(settings.Style).Ink);
        using var brush=new SKPaint{IsAntialias=true};
        void Ring(double size,double width,double a,double glow=0,SKPoint? point=null)
        {
            if(a<=0||size<=0)return;
            brush.Style=width>0?SKPaintStyle.Stroke:SKPaintStyle.Fill;
            brush.StrokeWidth=(float)width;
            var center=point??tip;
            float radius=(float)(h*size/2);
            if(glow>.5)
            {
                using var blur=SKMaskFilter.CreateBlur(SKBlurStyle.Normal,(float)(glow*.5));
                brush.MaskFilter=blur;
                brush.Color=color.WithAlpha((byte)(a*alpha*185));
                c.DrawCircle(center,radius,brush);
                brush.MaskFilter=null;
            }
            brush.Color=color.WithAlpha((byte)(a*alpha*255));
            c.DrawCircle(center,radius,brush);
        }
        switch(settings.Effect)
        {
            case ClickEffect.Ripple:
                Ring(.45+1.45*(1-Math.Pow(1-p,3)),Math.Max(h*(.075-.04*p),1.2),.95*(1-Math.Pow(p,1.3)),h*.1*(1-p));
                if(p<.35)Ring(.28*(1-p/.35),0,.85*(1-p/.35),h*.08*(1-p/.35));
                break;
            case ClickEffect.Glow:
                double d=p<.18?.75+.5*(1-Math.Pow(1-p/.18,2)):1.25+.55*(p-.18)/.82;
                double a=.78*(p<.18?p/.18:1-Math.Pow((p-.18)/.82,1.4));
                Ring(d,0,a,h*.30);Ring(d*.5,0,a*.75,h*.18);break;
            case ClickEffect.Pulse:
                Ring(.50+1.25*(1-Math.Pow(1-p,2.5)),Math.Max(h*.065,1.2),.9*(1-p),h*.1*(1-p));
                if(p<=.55)Ring(.25+.45*Math.Sin(p/.55*Math.PI),0,.55*(1-p/.55),h*.12*(1-p/.55));
                break;
            case ClickEffect.Burst:
                Ring(Math.Max(.35-.18*p,1/h),0,.95*(1-p*p),h*.14*(1-p));
                Ring(.45+.55*p,Math.Max(h*.035,1),.55*(1-p),h*.08*(1-p));
                double radius=h*(.28+.38*(1-(1-p)*(1-p)));
                for(int i=0;i<8;i++)
                    Ring(Math.Max(.075*(1-p),1.2/h),0,.85*(1-p),0,new(tip.X+(float)(Math.Sin(i*Math.PI/4)*radius),tip.Y+(float)(Math.Cos(i*Math.PI/4)*radius)));
                break;
        }
    }
}
