using System.Globalization;
using System.Text;
using SkiaSharp;

namespace DogSC.Windows;

/// Measure the same grapheme clusters and fallback typefaces that will be drawn. In particular
/// the chapter face is monospaced Latin next to full-width Chinese, never missing-glyph boxes.
internal sealed class Glyphs:IDisposable
{
    private readonly List<(SKFont Font,string Text,float X)> runs=[];
    private readonly List<SKFont> owned=[];
    internal SKRect Bounds {get;}
    internal float Width {get;}

    internal static SKFont Font(string family,float size,bool bold,bool italic=false)
    {
        var style=bold?(italic?SKFontStyle.BoldItalic:SKFontStyle.Bold):(italic?SKFontStyle.Italic:SKFontStyle.Normal);
        using var face=SKTypeface.FromFamilyName(family,style)??SKTypeface.FromFamilyName("Microsoft YaHei UI",style);
        return new SKFont(face,size){Subpixel=true,Edging=SKFontEdging.Antialias,Embolden=bold&&!face.IsBold};
    }

    private SKFont Match(string cluster,SKFont basis)
    {
        if(basis.ContainsGlyphs(cluster))return basis;
        foreach(var font in owned)if(font.ContainsGlyphs(cluster))return font;
        Rune.DecodeFromUtf16(cluster,out var scalar,out _);
        if(owned.Count>=20)return basis;
        if(owned.Count==0)
        {
            var cjk=Font("Microsoft YaHei UI",basis.Size,basis.Typeface.IsBold||basis.Embolden,basis.Typeface.IsItalic);
            owned.Add(cjk);
            if(cjk.ContainsGlyphs(cluster))return cjk;
        }
        using var found=SKFontManager.Default.MatchCharacter(scalar.Value);
        if(found==null)return basis;
        var next=new SKFont(found,basis.Size){Subpixel=true,Edging=SKFontEdging.Antialias};
        owned.Add(next);
        return next;
    }

    internal Glyphs(string text,SKFont font,float spacing=0)
    {
        float x=0;
        SKRect bounds=default;
        void Add(SKFont current,string chunk)
        {
            float advance=current.MeasureText(chunk,out var rect);
            rect.Offset(x,0);
            if(rect.Width>0&&rect.Height>0)bounds=bounds.IsEmpty?rect:SKRect.Union(bounds,rect);
            runs.Add((current,chunk,x));
            x+=advance+spacing;
        }
        if(Math.Abs(spacing)<.01&&font.ContainsGlyphs(text))Add(font,text);
        else
        {
            var positions=StringInfo.ParseCombiningCharacters(text);
            SKFont? previous=null;
            int from=0;
            for(int i=0;i<positions.Length;i++)
            {
                int first=positions[i],last=i+1<positions.Length?positions[i+1]:text.Length;
                var next=Match(text[first..last],font);
                if(previous!=null&&(!ReferenceEquals(previous,next)||Math.Abs(spacing)>=.01))
                {
                    Add(previous,text[from..first]);
                    from=first;
                }
                previous=next;
            }
            if(previous!=null)Add(previous,text[from..]);
        }
        Width=runs.Count==0?0:x-spacing;
        Bounds=bounds;
    }
    internal static float Measure(string text,SKFont font,float spacing=0)
    {
        if(spacing==0&&font.ContainsGlyphs(text))return font.MeasureText(text);
        using var layout=new Glyphs(text,font,spacing);
        return layout.Width;
    }
    internal void Draw(SKCanvas canvas,float x,float baseline,SKPaint paint)
    {
        foreach(var run in runs)canvas.DrawText(run.Text,x+run.X,baseline,SKTextAlign.Left,run.Font,paint);
    }
    public void Dispose(){foreach(var font in owned)font.Dispose();}
}
