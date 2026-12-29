using SkiaSharp;

namespace DogSC.Windows;

// Direct vector translation of MediaEngine/CursorIllustrations.swift.
// One optical grid is shared by palette, playback and export.
internal static partial class PointerArt
{
    public static (string Name,float X,float Y,uint Ink) Spec(PointerStyle style)=>style switch
    {
        PointerStyle.Orbit=>("纸飞机",17,17,0x3273FF),
        PointerStyle.Glove=>("手套",33,14,0x4368EB),
        PointerStyle.Puppy=>("小狗",22,15,0x287DF4),
        PointerStyle.Rabbit=>("棉兔",27,14,0xF0648D),
        PointerStyle.Lantern=>("迎春",23,16,0xF03D36),
        PointerStyle.Fir=>("圣诞",47,14,0x18A67A),
        PointerStyle.Pencil=>("铅笔",15,15,0xF19520),
        PointerStyle.Arcade=>("像素",20,14,0x8554F7),

        PointerStyle.Automatic=>("系统光标",0,0,0x1560CF),
        _=>("圆润箭头",0,0,0x1560CF)
    };

    private static void Illustration(SKCanvas canvas,PointerStyle style)
    {
        var spec=Spec(style);
        const uint navy=0x142444,milk=0xFFFFFF,gold=0xFFCF55;
        uint ink=spec.Ink;
        canvas.Translate(-spec.X,-spec.Y);
        using var paint=new SKPaint {IsAntialias=true,StrokeCap=SKStrokeCap.Round,
            StrokeJoin=style==PointerStyle.Arcade?SKStrokeJoin.Miter:SKStrokeJoin.Round};
        void Draw(SKPath path,uint? fill,uint? stroke,float width)
        {
            if(fill!=null)
            {
                paint.Color=new SKColor(0xff000000|fill.Value);
                paint.Style=SKPaintStyle.Fill;
                canvas.DrawPath(path,paint);
            }
            if(stroke!=null)
            {
                paint.Color=new SKColor(0xff000000|stroke.Value);
                paint.Style=SKPaintStyle.Stroke;
                paint.StrokeWidth=width;
                canvas.DrawPath(path,paint);
            }
        }
        void Shape(uint? fill,uint? stroke,float width,string nodes)
        {
            using var path=SKPath.ParseSvgPathData(nodes);
            Draw(path,fill,stroke,width);
        }
        void Oval(float x,float y,float rx,float ry,uint fill,uint? edge=null)
        {
            using var path=new SKPath();
            path.AddOval(new(x-rx,y-ry,x+rx,y+ry));
            Draw(path,fill,edge,4);
        }
        switch(style)
        {
            case PointerStyle.Orbit:
                Shape(ink,milk,7,"M16 20Q13 13 21 16L94 44Q100 48 92 51L59 59L49 91Q45 99 41 90Z");
                Shape(0x76D7FF,null,0,"M17 17L92 47L55 53Z");
                Shape(0x1741B1,null,0,"M55 53L45 92L59 59L92 48Z");
                Shape(null,milk,3,"M22 21L55 53");
                break;
            case PointerStyle.Glove:
                Shape(milk,navy,4.5f,"M41 82Q16 60 22 53Q26 47 39 55L26 25Q22 13 33 13Q38 13 42 23L50 41Q53 29 65 37Q73 30 80 42Q89 38 93 56Q96 71 81 85L49 89Z");
                Shape(null,navy,3.5f,"M50 40L54 49");
                Shape(null,navy,3.5f,"M65 37L68 46");
                Shape(null,navy,3.5f,"M80 42L81 47");
                Shape(ink,navy,4,"M44 80L82 76Q88 76 88 88Q88 93 80 93L46 96Q39 96 39 86Q39 81 44 80Z");
                Oval(77,85,3,3,milk);
                break;
            case PointerStyle.Puppy:
                Shape(0x72B4FF,navy,4,"M45 38Q75 17 74 29L73 54Z");
                Shape(milk,navy,4.5f,"M23 48Q14 10 24 15Q46 22 52 33Q72 33 78 51Q98 53 94 61Q89 78 68 78Q59 94 35 94Q10 90 15 80Q24 69 23 48Z");
                Shape(ink,null,0,"M17 82Q46 85 68 72Q56 95 31 91Q20 89 17 82Z");
                Shape(0xA1D5FF,null,0,"M27 26Q38 31 41 37L30 43Z");
                Oval(62,51,5,5,navy);
                Oval(89,59,6,5,navy);
                Oval(49,61,7,4,0xFFC2B4);
                break;
            case PointerStyle.Rabbit:
                Shape(0xFFFAF2,navy,4,"M32 47Q11 15 27 14Q39 12 49 43Q53 5 70 17Q79 24 67 45Q97 53 91 76Q86 96 54 95Q17 97 15 74Q12 56 32 47Z");
                Shape(null,0xFFADC3,6,"M28 26L35 38");
                Shape(null,0xFFADC3,6,"M64 26L60 38");
                Oval(37,65,4.4f,5.5f,navy);
                Oval(68,65,4.4f,5.5f,navy);
                Oval(27,75,7,4,0xFFB3BF);
                Oval(79,75,7,4,0xFFB3BF);
                Oval(52,69,4,3,ink);
                Shape(null,navy,3,"M45 75Q48 79 52 73Q56 79 60 75");
                break;
            case PointerStyle.Lantern:
                canvas.Translate(spec.X,spec.Y);
                canvas.RotateRadians(-.65f);
                Shape(null,milk,10,"M0 1L0 87");
                Shape(null,0xB81625,6,"M0 1L0 87");
                Shape(gold,0xB32827,3,"M-13 11L13 11L13 71L-13 71Z");
                Oval(0,41,36,27,0xD61D29,milk);
                Oval(0,41,25,27,ink,gold);
                Oval(0,41,11,26,ink);
                Shape(gold,null,0,"M0 24L5 36L17 41L5 46L0 58L-5 46L-17 41L-5 36Z");
                Oval(0,79,6,6,gold);
                Oval(0,1,5,5,0xBC1E29);
                break;
            case PointerStyle.Fir:
                canvas.Translate(spec.X,spec.Y);
                canvas.RotateRadians(-.19f);
                Shape(0x086854,milk,5,"M0 2L26 34L15 34L33 55L22 55L39 74L8 74L8 83L-8 83L-8 74L-39 74L-22 55L-33 55L-15 34L-26 34Z");
                Shape(ink,null,0,"M0 4L26 34L14 34L29 52L0 57L-28 51L-14 34L-26 34Z");
                Shape(0x65D6A6,null,0,"M0 3L24 33L0 37L-24 33Z");
                Shape(0xFFD24C,milk,2,"M0 -5L5 4L15 6L8 13L9 23L0 18L-9 23L-8 13L-15 6L-5 4Z");
                Oval(-11,42,5,5,milk);
                Oval(10,54,6,6,0xFF554E);
                Oval(-14,66,5,5,0xFFCF55);
                break;
            case PointerStyle.Pencil:
                Shape(0xFFCE4A,navy,4,"M15 15L43 22L94 73Q94 81 80 93Q74 96 69 91L22 43Z");
                Shape(0xFFE5B9,navy,3,"M15 15L43 22L22 43Z");
                Shape(navy,null,0,"M14 14L29 17L18 29Z");
                Shape(null,0xFFF4AD,6,"M44 32L75 63");
                Shape(0xFF887B,navy,3,"M56 78L78 56L93 71Q97 76 86 87Q76 98 70 92Z");
                Shape(milk,navy,3,"M54 76L76 54L83 61L61 83Z");
                break;
            case PointerStyle.Arcade:
                Shape(0xD3C7FF,navy,5,"M20 14L32 14L32 24L44 24L44 34L56 34L56 44L68 44L68 54L80 54L80 64L60 64L60 76L70 76L70 94L50 94L50 83L42 83L42 69L33 69L33 80L20 80Z");
                Shape(ink,null,0,"M25 53L74 57L74 61L57 61L57 79L67 79L67 91L53 91L53 80L45 80L45 66L30 66L30 77L25 77Z");
                Shape(milk,null,0,"M24 18L29 18L29 28L39 28L39 34L24 34Z");
                break;
        }
    }
}
