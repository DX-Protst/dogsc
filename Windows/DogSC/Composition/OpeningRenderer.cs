using System.Globalization;
using SkiaSharp;

namespace DogSC.Windows;

/// Pull-backs are sampled in output time. The same unmodified composite supplies
/// all panels, with the caption pass still to come. Skia's origin is top left.
internal sealed partial class FrameComposer
{
    private readonly SKPoint openingFocus;
    internal static SKPoint FocusAtStart(Movie movie,int width,int height)
    {
        var center=new SKPoint(width/2f,height/2f);
        var first=movie.Scenes[0];
        var clicks=first.Clicks();
        if(first.Edit.FreezeAt.HasValue||clicks.Length==0||clicks[0].Time>5||clicks[0].Time>=first.Length)return center;
        var click=clicks[0];
        var pose=new SceneCamera(movie,0).At(0,width,height);
        if(!pose.Crop.Contains(click.X,click.Y))return center;
        return new(pose.Screen.Left+(float)((click.X-pose.Crop.X)/pose.Crop.W)*pose.Screen.Width,
            pose.Screen.Top+(float)((click.Y-pose.Crop.Y)/pose.Crop.H)*pose.Screen.Height);
    }
    internal static SKColorFilter Tint(float saturation,float brightness=0)
    {
        float r=.2126f*(1-saturation),g=.7152f*(1-saturation),b=.0722f*(1-saturation);
        return SKColorFilter.CreateColorMatrix([r+saturation,g,b,0,brightness,
            r,g+saturation,b,0,brightness,r,g,b+saturation,0,brightness,0,0,0,1,0]);
    }
    internal void DrawOpening(SKSurface surface,double time)
    {
        var o=view.Opening;
        if(!o.Enabled||time<0||time>=o.Duration)return;
        double phase=time/o.Duration;
        float Ramp(double start,double end)=>(float)PointerTrajectory.Ease((phase-start)/(end-start),.48,0,.21,1);
        var c=surface.Canvas;
        using var live=surface.Snapshot();
        float shortSide=Math.Min(Width,Height);
        var center=new SKPoint(full.MidX,full.MidY);
        void Detail(float scale,SKPoint about,SKPaint? treatment=null)
        {
            var bounds=SKRect.Create((1-scale)*about.X,(1-scale)*about.Y,Width*scale,Height*scale);
            c.DrawImage(live,bounds,Linear,treatment);
        }
        switch(o.Effective)
        {
            case OpeningKind.Spotlight:
            {
                float shade=1-Ramp(.20,.84),scale=1+.66f*(1-Ramp(.05,1));
                var point=openingFocus;
                var anchor=new SKPoint(Math.Clamp(1.55f*point.X-.55f*center.X,0,Width),
                    Math.Clamp(1.55f*point.Y-.55f*center.Y,0,Height));
                Detail(scale,anchor);
                if(shade<=.001f)break;
                var spot=new SKPoint(anchor.X+scale*(point.X-anchor.X),anchor.Y+scale*(point.Y-anchor.Y));
                float inner=shortSide*(.14f+.38f*(1-shade)),outer=shortSide*(.58f+.66f*(1-shade));
                using var shot=surface.Snapshot();
                float sigma=shortSide*.009f*shade;
                using var blur=SKImageFilter.CreateBlur(sigma,sigma,SKShaderTileMode.Clamp);
                using var tint=Tint(1-.42f*shade,-.15f*shade);
                using var field=new SKPaint{ImageFilter=blur,ColorFilter=tint};
                using var mask=SKShader.CreateRadialGradient(spot,outer,[SKColors.Transparent,SKColors.Black],
                    [inner/outer,1f],SKShaderTileMode.Clamp);
                using var cutout=new SKPaint{Shader=mask,BlendMode=SKBlendMode.DstIn};
                c.SaveLayer();c.DrawImage(shot,0,0,field);c.DrawRect(full,cutout);c.Restore();
                break;
            }
            case OpeningKind.Triptych:
            {
                bool horizontal=Width>=Height;
                float side=(horizontal?Width:Height)*(.31f-.14f*Ramp(.08,.92));
                float seam=Math.Max(1,shortSide*.005f)*(1-Ramp(.52,.97));
                Detail(1+.43f*(1-Ramp(.16,1)),center);
                for(int i=0;i<2;i++)
                {
                    bool first=i==0;
                    float pull=1-(first?Ramp(0,.74):Ramp(.09,.88));
                    var anchor=new SKPoint(Width*(first?.26f:.76f),Height*(first?.26f:.72f));
                    var panel=horizontal?SKRect.Create(first?0:Width-side,0,side,Height):
                        SKRect.Create(0,first?0:Height-side,Width,side);
                    using var color=Tint(1-.54f*pull);
                    using var desaturate=new SKPaint{ColorFilter=color};
                    c.Save();c.ClipRect(panel);
                    Detail(1+(first?1.12f:.87f)*pull,anchor,desaturate);c.Restore();
                    if(seam<=0)continue;
                    var divider=horizontal?SKRect.Create(first?side:Width-side-seam,0,seam,Height):
                        SKRect.Create(0,first?side:Height-side-seam,Width,seam);
                    using var ink=Paint(new(10,15,28,Alpha(Math.Min(1,seam))));c.DrawRect(divider,ink);
                }
                break;
            }
            case OpeningKind.Headline:
            {
                float ink=1-Ramp(.48,.98);
                if(ink<=.001f)break;
                float sigma=shortSide*.014f*ink;
                using var blur=SKImageFilter.CreateBlur(sigma,sigma,SKShaderTileMode.Clamp);
                using var soften=new SKPaint{ImageFilter=blur};
                Detail(1+.14f*ink,center,soften);
                using var navy=Paint(new(4,13,41,Alpha(.74*ink)));c.DrawRect(full,navy);
                string text=o.Title.Trim().ReplaceLineEndings(" ");
                int[] characters=StringInfo.ParseCombiningCharacters(text);
                if(characters.Length>32)text=text[..characters[32]];
                using var font=Font("Microsoft YaHei UI",128,true);
                font.MeasureText(text,out var bounds);
                if(bounds.Width<=0||bounds.Height<=0)break;
                float fit=Math.Min(Math.Min(Width*.73f/bounds.Width,Height*.23f/bounds.Height),Width/370f);
                float margin=Math.Max(2,MathF.Ceiling(7*fit));
                float w=MathF.Ceiling(bounds.Width*fit+2*margin),h=MathF.Ceiling(bounds.Height*fit+2*margin);
                float enter=1-Ramp(0,.48),exit=Ramp(.48,.87),scale=1+enter*.09f;
                float lineY=center.Y+h/2-shortSide*.015f;
                using var white=Paint(SKColors.White);
                c.Save();c.ClipRect(SKRect.Create(0,lineY-1.4f*h,Width,1.4f*h));
                c.Translate(center.X-w*scale/2,lineY-(enter*.23f-exit*1.2f)*h-h*scale);
                c.Scale(scale);
                c.Translate(margin,margin);c.Scale(fit);
                c.DrawText(text,-bounds.Left,-bounds.Top,SKTextAlign.Left,font,white);c.Restore();
                float length=w*(.12f+.88f*Ramp(0,.42))*(1-exit);
                if(length>0)
                {
                    using var blue=Paint(new(26,135,255));
                    c.DrawRect(center.X-w/2+w*exit,lineY+.003f*shortSide,length,.011f*shortSide,blue);
                }
                break;
            }
        }
    }
}
