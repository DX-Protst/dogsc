using System.Globalization;
using System.Runtime.CompilerServices;
using SkiaSharp;

namespace DogSC.Windows;

/// <summary>Program times survive edits inside a cue. Each visible line enters once across all of its source cuts.</summary>
internal sealed class CaptionTrack
{
    private static readonly ConditionalWeakTable<Movie,CaptionTrack> Cache=new();
    private readonly Subtitle[] lines;
    private readonly double[] until;
    private CaptionTrack(Movie film)
    {
        lines=film.Subtitles();
        until=new double[lines.Length];
        for(int i=0;i<lines.Length;i++)until[i]=Math.Max(i>0?until[i-1]:0,lines[i].End);
    }
    internal static CaptionTrack For(Movie movie)=>Cache.GetValue(movie,m=>new(m));
    public IEnumerable<(int index,Subtitle cue)> Active(double time)
    {
        int lo=0,hi=lines.Length;
        while(lo<hi)
        {
            int m=(lo+hi)/2;
            if(until[m]<=time)lo=m+1;else hi=m;
        }
        for(int i=lo;i<lines.Length&&lines[i].Start<=time;i++)
            if(lines[i].End>time)yield return (i,lines[i]);
    }
}

internal sealed partial class FrameComposer
{
    private readonly CaptionTrack? captionTrack;
    private readonly List<(int Index,SKRect Box)> captionBoxes=[];
    internal IReadOnlyList<(int Index,SKRect Box)> CaptionBoxes=>captionBoxes;
    internal (int Index,SKRect Box)? HintBox {get;private set;}
    private sealed record CueImage(int Index,Subtitle Line,int Glyphs,SKImage Image);
    private CueImage? lastCaption;
    private readonly List<(SKRect box,SKImage image,Animation mode,float ease,float opacity,bool temporary)> drawnCues=[];

    private SKImage DrawTextBox(Subtitle cue,Layout layout,int visible)
    {
        var style=layout.Caption;
        var (primary,secondary)=CaptionText.Lines(cue.Text);
        secondary=style.Secondary?secondary.ReplaceLineEndings(" "):"";
        float size=Math.Max(8,(float)(Height*layout.CaptionSize));
        float maxWidth=(float)(Width*style.Width);
        using var main=Font(style.Family,size,style.Bold);
        using var second=Font(style.Family,size*(float)style.TranslationSize,style.Bold);
        float Fit(string text,SKFont font)
        {
            if(text.Length==0)return 0;
            float span=Glyphs.Measure(text,font);
            if(span<=maxWidth)return span;
            font.Size*=maxWidth/span;
            return Glyphs.Measure(text,font);
        }
        float firstWidth=Fit(primary,main),secondWidth=Fit(secondary,second);
        float padding=size*.45f,gap=secondary.Length==0?0:size*.12f;
        float firstHeight=main.Size*1.25f*(float)(style.LineHeight/1.2);
        float secondHeight=secondary.Length==0?0:second.Size*1.3f*(float)(style.LineHeight/1.2);
        int w=(int)Math.Ceiling(Math.Max(firstWidth,secondWidth)+padding*2);
        int h=(int)Math.Ceiling(firstHeight+secondHeight+gap+padding*1.1f);
        using var layer=SKSurface.Create(new SKImageInfo(w,h,SKColorType.Bgra8888,SKAlphaType.Premul))
            ??throw new InvalidOperationException("无法创建字幕画面。");
        var c=layer.Canvas;
        c.Clear(SKColors.Transparent);
        if(layout.CaptionBox&&style.Alpha>.001)
        {
            using var fill=Paint(Color(style.Fill,style.Alpha));
            float radius=(float)style.Radius*size*.03f;
            c.DrawRoundRect(SKRect.Create(w,h),radius,radius,fill);
        }
        float Left(float width)=>style.Alignment switch {TextAlign.Left=>padding,TextAlign.Right=>w-padding-width,_=>(w-width)*.5f};
        float firstY=(h+main.Size*.72f)*.5f,secondY=h-padding*.55f-second.Size*.32f;
        if(secondary.Length>0)
        {
            if(style.TranslationFirst)
            {
                firstY=h-padding*.55f-main.Size*.32f;
                secondY=firstY-firstHeight-gap;
            }
            else firstY=secondY-secondHeight-gap-main.Size*.08f;
            Line(c,secondary,second,Left(secondWidth),secondY,TextAlign.Left,Color(style.SecondColor=="FFFFFF"?layout.CaptionColor:style.SecondColor),
                style.Shadow?.74:0,(float)style.Stroke*unit,style.Outline);
        }
        // Fix the full line's origin, even while only a prefix of it is visible.
        if(visible>=0)
        {
            int[] letters=StringInfo.ParseCombiningCharacters(primary);
            if(visible<letters.Length)primary=primary[..letters[visible]];
        }
        if(primary.Length>0)Line(c,primary,main,Left(firstWidth),firstY,TextAlign.Left,Color(layout.CaptionColor),
            style.Shadow?.74:0,(float)style.Stroke*unit,style.Outline);
        return layer.Snapshot();
    }
    private void PlanCaptions(double time)
    {
        foreach(var entry in drawnCues)if(entry.temporary)entry.image.Dispose();
        drawnCues.Clear();captionBoxes.Clear();HintBox=null;
        if(captionTrack==null)return;
        float floor=Height;
        foreach(var (index,cue) in captionTrack.Active(time))
        {
            var layout=cue.Appearance?.Apply(view)??view;
            var style=layout.Caption;
            double elapsed=time-cue.Start,remaining=cue.End-time;
            double enter=Math.Clamp(elapsed/.28,0,1),exit=Math.Clamp(remaining/.28,0,1);
            float ease=(float)(1-Math.Pow(1-Math.Min(enter,exit),3));
            float opacity=style.Entrance switch {Animation.None=>1,Animation.Type=>(float)exit,_=>ease};
            int visible=-1;
            if(style.Entrance==Animation.Type&&elapsed<1.2)
            {
                int count=StringInfo.ParseCombiningCharacters(CaptionText.Lines(cue.Text).primary).Length;
                double typed=Math.Min(elapsed/Math.Max(.01,Math.Min(count*.045,1.2)),1);
                if(typed<1)visible=(int)(count*typed);
            }
            SKImage raster;
            bool temporary=drawnCues.Count>0;
            if(!temporary&&lastCaption is {} last&&last.Index==index&&last.Line==cue&&last.Glyphs==visible)
                raster=last.Image;
            else
            {
                raster=DrawTextBox(cue,layout,visible);
                if(!temporary)
                {
                    lastCaption?.Image.Dispose();
                    lastCaption=new(index,cue,visible,raster);
                }
            }
            float bottom=Math.Min(floor,Height*(float)(1-style.Margin));
            var box=SKRect.Create((Width-raster.Width)*.5f,bottom-raster.Height,raster.Width,raster.Height);
            captionBoxes.Add((index,box));
            drawnCues.Add((box,raster,style.Entrance,ease,opacity,temporary));
            floor=box.Top-2*unit;
        }
    }
    private void Captions(SKCanvas c)
    {
        foreach(var (box,image,mode,ease,opacity,_) in drawnCues)
        {
            if(opacity<=0)continue;
            c.Save();
            if(mode==Animation.Rise)c.Translate(0,(1-ease)*box.Height*.35f);
            if(mode==Animation.Pop)c.Scale(.86f+.14f*ease,.86f+.14f*ease,box.MidX,box.MidY);
            using var paint=opacity<.999?Paint(SKColors.White.WithAlpha(Alpha(opacity))):null;
            c.DrawImage(image,box,Linear,paint);
            c.Restore();
        }
    }
}
