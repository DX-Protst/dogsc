using SkiaSharp;

namespace DogSC.Windows;

internal sealed partial class FrameComposer
{
    private void Layer(SKSurface surface,Element element,double time,Func<Element,SKImage?>? getFrame,StickerTrack.Frame? sticker=null)
    {
        var c=surface.Canvas;
        var box=Box(VideoFraming.Bounds(element,Width/(double)Height));
        if(box.Width<=0||box.Height<=0)return;
        if(curvature>0&&element.Kind==ElementKind.Spotlight)
        {
            var a=ScreenGlass.TubePoint(new(box.Left,box.Top),Width,Height,curvature);
            var b=ScreenGlass.TubePoint(new(box.Right,box.Bottom),Width,Height,curvature);
            box=new SKRect(a.X,a.Y,b.X,b.Y);
        }
        float r=element.Shape switch
        {
            Shape.Frame when element.Framing!=null=>0,
            Shape.Rounded when element.Framing is {} framing=>(float)framing.Radius*Math.Min(box.Width,box.Height),
            Shape.Circle=>Math.Max(box.Width,box.Height)/2,
            Shape.Squircle=>Math.Min(box.Width,box.Height)*.27f,
            _=>(float)element.Radius*unit
        };
        var tr=element.Transition;
        var enter=tr.Enter>0?Math.Clamp((time-element.Start)/tr.Enter,0,1):1;
        var exit=tr.Exit>0?Math.Clamp((element.End-time)/tr.Exit,0,1):1;
        var effect=sticker?.Preset??(enter<exit?tr.In:tr.Out);
        var q=sticker?.Progress??SceneCamera.Ease(Math.Min(enter,exit),tr.Curve);
        double sigma=element.Kind==ElementKind.Blur?element.Strength*45:0;
        using var original=sigma>0?surface.Snapshot():null;
        c.Save();
        var alpha=Animated(c,effect,q,box,sticker?.Exiting??exit<enter,sticker!=null);
        double opacity=element.Opacity*(effect==Animation.Type?1:sticker?.Visible??alpha);
        if(opacity<=0){c.Restore();return;}
        c.RotateDegrees((float)element.Rotation,box.MidX,box.MidY);
        using var layer=Paint(SKColors.White.WithAlpha(Alpha(opacity)));
        float enterBlur=effect==Animation.Blur?unit*(float)((1-q)*16):0;
        using var blur=enterBlur>.01?SKImageFilter.CreateBlur(enterBlur,enterBlur):null;
        if(blur!=null)layer.ImageFilter=blur;
        if(opacity<1||blur!=null)c.SaveLayer(layer);else c.Save();
        using var path=new SKRoundRect(box,r,r);
        if(original!=null)
        {
            c.Save();
            c.ClipRoundRect(path,SKClipOperation.Intersect,true);
            c.ResetMatrix();
            float b=Math.Max(.35f,(float)sigma*unit);
            using var soft=SKImageFilter.CreateBlur(b,b,SKShaderTileMode.Clamp);
            using var paint=new SKPaint{ImageFilter=soft};c.DrawImage(original,0,0,paint);
            c.Restore();
        }
        using var edge=Paint(Color(element.Color),Math.Max(.5f,(float)element.Width*unit));
        switch(element.Kind)
        {
            case ElementKind.Title:
                HeadingCard(c,element.Title,box,effect==Animation.Type?q:1);break;
            case ElementKind.Image:
            case ElementKind.Html:
            case ElementKind.Video:
                var frame=element.Kind==ElementKind.Image?Photo(element.File!):getFrame?.Invoke(element);
                if(frame!=null)
                {
                    if(element.Shadow>0)Shadow(c,box,r,element.Shadow);
                    c.Save();c.ClipRoundRect(path,SKClipOperation.Intersect,true);
                    if(element.Mirror){c.Translate(2*box.MidX,0);c.Scale(-1,1);}
                    var target=element.LockAspect?element.Framing?.Cover(box,frame.Width,frame.Height)??
                        Cover(box,frame.Width,frame.Height):box;
                    c.DrawImage(frame,target,Linear);
                    c.Restore();
                    if(element.Width>0)c.DrawRoundRect(path,edge);
                }
                break;
            case ElementKind.Spotlight:
                c.Save();c.ClipRoundRect(path,SKClipOperation.Difference,true);
                using(var dim=Paint(Color("030814",element.Strength)))c.DrawColor(dim.Color,SKBlendMode.SrcOver);
                c.Restore();
                if(element.Width>0)c.DrawRoundRect(path,edge);
                break;
            case ElementKind.Block:
                edge.Style=SKPaintStyle.Fill;c.DrawRoundRect(path,edge);break;
            case ElementKind.Box:c.DrawRoundRect(path,edge);break;
            case ElementKind.Arrow:
                float length=Math.Min(box.Height/2,box.Width*.3f);
                c.DrawLine(box.Left,box.MidY,box.Right,box.MidY,edge);
                c.DrawLine(box.Right-length,box.MidY-length,box.Right,box.MidY,edge);
                c.DrawLine(box.Right-length,box.MidY+length,box.Right,box.MidY,edge);break;
        }
        c.Restore();c.Restore();
    }
}
