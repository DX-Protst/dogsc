using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using SkiaSharp;

namespace DogSC.Windows;

/// A committed title is editable text plus immutable transparent artwork. The project stores one
/// lossless PNG per unique plate so copies and splits retain their exact glyphs on another PC.
internal sealed class TitlePlate
{
    internal TitleStyle Source {get;}
    internal int Width {get;}
    internal int Height {get;}
    internal byte[] Bytes {get;}
    internal string Id {get;}
    private static readonly Dictionary<TitleStyle,WeakReference<TitlePlate>> generated=[];
    private const float Em=240;
    internal static readonly string[] Names=["醒目","疏排","章节","衬线"];
    internal static readonly string[] Samples=["STUDIO","片名","01  /  开场","尾声"];

    private TitlePlate(TitleStyle style,int width,int height,byte[] bytes)
    {
        Source=style;
        Width=width;Height=height;Bytes=bytes;
        Id=Convert.ToHexString(SHA256.HashData(bytes));
    }

    internal static string Normalize(string text)
    {
        var clean=text.ReplaceLineEndings(" ").Trim();
        if(clean.Length==0||Encoding.UTF8.GetByteCount(clean)>1024||new StringInfo(clean).LengthInTextElements>96)
            throw new InvalidDataException("请输入 1 到 96 个字符作为标题。");
        return clean;
    }

    internal static TitleStyle Template(Heading face,string text,string color="FFFFFF")
    {
        string family=face switch {Heading.Bold=>"Arial Black",Heading.Chapter=>"Consolas",Heading.Serif=>"SimSun",_=>"Microsoft YaHei UI"};
        double spacing=face switch {Heading.Bold=>-.025,Heading.Spaced=>.24,Heading.Chapter=>.02,_=>.08};
        return new(face,Normalize(text),Family:family,Size:90,Color:color,Spacing:spacing*90,Shadow:.34,Padding:0);
    }

    internal static TitleStyle Commit(TitleStyle style)
    {
        var clean=style.Editable with {Text=Normalize(style.Text)};
        TitlePlate? plate;
        lock(generated)
        {
            if(generated.TryGetValue(clean,out var weak)&&weak.TryGetTarget(out plate))
                return clean with {ArtworkId=plate.Id,Plate=plate};
        }
        plate=Draw(clean);
        lock(generated)
        {
            if(generated.Count>=256)generated.Clear();
            generated[clean]=new(plate);
        }
        return clean with {ArtworkId=plate.Id,Plate=plate};
    }

    internal static TitleStyle Restore(TitleStyle title,byte[] bytes)
    {
        if(bytes.Length is 0 or >12_000_000||!bytes.AsSpan().StartsWith(new byte[]{137,80,78,71,13,10,26,10}))
            throw new InvalidDataException("标题图片格式不正确。");
        using var data=SKData.CreateCopy(bytes);
        using var codec=SKCodec.Create(data);
        if(codec==null||codec.Info.Width is <1 or >2880||codec.Info.Height is <1 or >1024)
            throw new InvalidDataException("无效的标题图片。");
        var plate=new TitlePlate(title.Editable,codec.Info.Width,codec.Info.Height,bytes);
        if(plate.Id!=title.ArtworkId)throw new InvalidDataException("标题图片不完整。");
        return title with{Plate=plate};
    }

    internal static UnitRect Fit(TitleStyle title,UnitRect bounds,double aspect)
    {
        if(title.Plate==null)return bounds;
        double h=Math.Clamp(aspect*bounds.W*title.Plate.Height/title.Plate.Width,.001,4);
        return bounds with {Y=bounds.CenterY-h/2,H=h};
    }

    private static TitlePlate Draw(TitleStyle style)
    {
        using var font=Glyphs.Font(style.Family,Em,style.Bold);
        using var glyphs=new Glyphs(style.Text,font,(float)(style.Spacing/style.Size*Em));
        var b=glyphs.Bounds;
        if(b.Width<=0||b.Height<=0)throw new InvalidDataException("标题中需要至少一个可见字符。");
        float width=Math.Max(b.Width+Em*.32f,Em*3.2f),height=Math.Max(b.Height+Em*.32f,Em*1.18f);
        float scale=Math.Min(1,Math.Min(2880/width,1024/height));
        int w=Math.Min(2880,(int)Math.Ceiling(width*scale)),h=Math.Min(1024,(int)Math.Ceiling(height*scale));
        using var target=SKSurface.Create(new SKImageInfo(w,h,SKColorType.Bgra8888,SKAlphaType.Premul));
        var c=target.Canvas;c.Clear(SKColors.Transparent);
        c.Translate(w*.5f,h*.5f);c.Scale(scale);
        using var ink=new SKPaint{Color=FrameComposer.Color(style.Color),IsAntialias=true};
        glyphs.Draw(c,-b.MidX,-b.MidY,ink);
        using var picture=target.Snapshot();
        using var png=picture.Encode(SKEncodedImageFormat.Png,100);
        return new(style,w,h,png.ToArray());
    }
}
