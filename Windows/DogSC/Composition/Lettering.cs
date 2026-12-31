using System.Globalization;
using SkiaSharp;

namespace DogSC.Windows;

internal sealed partial class FrameComposer
{
    private SKFont Font(string family,float size,bool bold,bool italic=false)
    {
        var key=(family,bold,italic);
        if(!faces.TryGetValue(key,out var face))
        {
            var style=bold?(italic?SKFontStyle.BoldItalic:SKFontStyle.Bold):(italic?SKFontStyle.Italic:SKFontStyle.Normal);
            faces[key]=face=SKTypeface.FromFamilyName(family,style)??SKTypeface.FromFamilyName("Microsoft YaHei UI",style);
        }
        return new SKFont(face,Math.Clamp(size,1,2048)){Subpixel=true,Edging=SKFontEdging.Antialias};
    }

    private static string PartialText(string text,double q)
    {
        if(q>=1)return text;
        if(q<=0||text.Length==0)return "";
        var clusters=StringInfo.ParseCombiningCharacters(text);
        int count=(int)Math.Ceiling(clusters.Length*q);
        return count>=clusters.Length?text:text[..clusters[count]];
    }
    private static IEnumerable<string> Wrap(string paragraph,SKFont font,float width)
    {
        if(paragraph.Length==0){yield return "";yield break;}
        int[] starts=StringInfo.ParseCombiningCharacters(paragraph);
        int Index(int n)=>n<starts.Length?starts[n]:paragraph.Length;
        for(int i=0;i<starts.Length;)
        {
            int min=i+1,max=starts.Length+1;
            while(max>min+1)
            {
                int mid=(min+max)/2;
                if(Glyphs.Measure(paragraph[starts[i]..Index(mid)],font)<=width)min=mid;else max=mid;
            }
            if(min<starts.Length)
            {
                for(int j=min;j>i+(min-i)*.65;j--)
                    if(char.IsWhiteSpace(paragraph[starts[j]])){min=j;break;}
            }
            yield return paragraph[starts[i]..Index(min)].Trim();
            i=min;
            while(i<starts.Length&&char.IsWhiteSpace(paragraph[starts[i]]))i++;
        }
    }
    private float Animated(SKCanvas c,Animation animation,double amount,SKRect rect,bool exiting=false,bool sticker=false)
    {
        float p=(float)Math.Clamp(amount,0,1),v=1-p;
        float x=rect.MidX,y=rect.MidY,direction=exiting?-1:1;
        float off=Math.Max(.85f,rect.Width/Width/2+.06f);
        switch(animation)
        {
            case Animation.SlideLeft:c.Translate((-off*Width-x)*v,0);break;
            case Animation.SlideRight:c.Translate(((1+off)*Width-x)*v,0);break;
            case Animation.SlideUp:c.Translate(0,(-off*Height-y)*v);break;
            case Animation.SlideDown:c.Translate(0,((1+off)*Height-y)*v);break;
            case Animation.Rise:c.Translate(0,v*rect.Height*.6f*direction);break;
            case Animation.Drop:c.Translate(0,-v*rect.Height*.6f*direction);break;
            case Animation.Push:c.Translate(-v*rect.Width*.7f*direction,0);break;
            case Animation.Pop:
                float scale=sticker?.72f+p*.28f:1+v*v*(1.45f-1.95f*v);
                c.Scale(scale,scale,x,y);break;
            case Animation.Spin:c.RotateDegrees(-30*v*direction,x,y);c.Scale(1-v*.7f,1-v*.7f,x,y);break;
            case Animation.None:return 1;
            case Animation.Type:return 1;
        }
        return p;
    }

    private void Line(SKCanvas c,string text,SKFont font,float x,float baseY,TextAlign alignment,SKColor color,
        double shadow=0,float stroke=0,string outline="000000",float spacing=0,bool underline=false)
    {
        using var glyphs=new Glyphs(text,font,spacing);
        float width=glyphs.Width;
        x-=alignment switch {TextAlign.Center=>width/2,TextAlign.Right=>width,_=>0};
        using var pen=Paint(color);
        void Draw()=>glyphs.Draw(c,x,baseY,pen);
        if(shadow>0)
        {
            using var blur=SKMaskFilter.CreateBlur(SKBlurStyle.Normal,Math.Max(.45f,font.Size*.085f));
            pen.Color=Color("000000",shadow);pen.MaskFilter=blur;
            c.Save();c.Translate(0,font.Size*.047f);Draw();c.Restore();pen.MaskFilter=null;
        }
        if(stroke>.001)
        {
            pen.Style=SKPaintStyle.Stroke;pen.StrokeWidth=stroke*2;pen.Color=Color(outline);Draw();
        }
        pen.Style=SKPaintStyle.Fill;pen.Color=color;Draw();
        if(underline){pen.StrokeWidth=font.Size*.055f;c.DrawLine(x,baseY+.16f*font.Size,x+width,baseY+.16f*font.Size,pen);}
    }

    private void Captions(SKCanvas c,double instant)
    {
        var cues=scene.Edit.Captions.Where(a=>a.Covers(instant)).ToArray();
        if(cues.Length==0)return;
        var style=cues[0].Appearance?.Apply(view)??view;
        var s=style.Caption;
        float size=(float)(Height*style.CaptionSize);
        using var main=Font(s.Family,size,s.Bold);
        using var second=Font(s.Family,size*(float)s.TranslationSize,s.Bold);
        var lines=new List<(string Text,SKFont Font,SKColor Color)>();
        foreach(var cue in cues)
        {
            var parts=cue.Text.ReplaceLineEndings("\n").Split('\n');
            IEnumerable<int> order=Enumerable.Range(0,parts.Length);
            if(!s.Secondary)order=order.Take(1);
            else if(s.TranslationFirst)order=order.Reverse();
            foreach(int i in order)
            {
                var font=i==0?main:second;
                foreach(string text in Wrap(parts[i],font,(float)(Width*s.Width)-size*.7f).Take(15))
                    lines.Add((text,font,Color(i==0?style.CaptionColor:s.SecondColor)));
            }
        }
        if(lines.Count==0)return;
        float width=lines.Max(l=>Glyphs.Measure(l.Text,l.Font))+size*.7f;
        float h=lines.Sum(l=>l.Font.Size)*(float)s.LineHeight+size*.34f;
        var box=SKRect.Create((Width-width)/2,Height*(float)(1-s.Margin)-h,width,h);
        if(box.Top<0)box.Offset(0,-box.Top);
        double time=instant-cues[0].Start;
        double k=Math.Clamp(time/(s.Entrance==Animation.Type?Math.Min(1.5,(cues[0].End-cues[0].Start)*.75):.32),0,1);
        c.Save();
        float a=Animated(c,s.Entrance,SceneCamera.Ease(k,Timing.Ease),box);
        using var layer=Paint(SKColors.White.WithAlpha(Alpha(a)));
        if(a<1)c.SaveLayer(layer);
        if(style.CaptionBox&&s.Alpha>0)
        {
            using var fill=Paint(Color(s.Fill,s.Alpha));float r=(float)s.Radius*unit;c.DrawRoundRect(box,r,r,fill);
        }
        float y=box.Top+size*.17f;
        float x=s.Alignment switch{TextAlign.Left=>box.Left+size*.35f,TextAlign.Right=>box.Right-size*.35f,_=>box.MidX};
        foreach(var l in lines)
        {
            float lineHeight=l.Font.Size*(float)s.LineHeight;
            string text=s.Entrance==Animation.Type?PartialText(l.Text,k):l.Text;
            Line(c,text,l.Font,x,y+lineHeight/2+l.Font.Size*.36f,s.Alignment,l.Color,s.Shadow?.74:0,(float)s.Stroke*unit,s.Outline);
            y+=lineHeight;
        }
        if(a<1)c.Restore();
        c.Restore();
    }

    private void HeadingCard(SKCanvas c,TitleStyle s,SKRect rect,double reveal)
    {
        if(s.Fitted&&s.Plate is {} plate&&reveal>=1)
        {
            string key="title:"+plate.Id;
            if(!pictures.TryGetValue(key,out var image))pictures[key]=image=SKImage.FromEncodedData(plate.Bytes)
                ??throw new InvalidDataException("标题图片已损坏。");
            if(s.Shadow>0)
            {
                using var filter=SKImageFilter.CreateDropShadowOnly(0,3*unit,9*unit,9*unit,Color("000000",s.Shadow));
                using var pen=new SKPaint{ImageFilter=filter};
                c.DrawImage(image,rect,Linear,pen);
            }
            c.DrawImage(image,rect,Linear);
            return;
        }
        float size=(float)s.Size*unit;
        using var font=Font(s.Family,size,s.Bold,s.Italic);
        using var second=Font(s.Family,size*.55f,false);
        var lines=s.Text.ReplaceLineEndings("\n").Split('\n');
        float lineHeight=(float)s.LineHeight*size;
        float height=lines.Length*lineHeight+(s.Secondary.Length>0?.78f*size:0);
        float pad=(float)s.Padding*unit;
        float space=(float)s.Spacing*unit;
        float width=Math.Max(Glyphs.Measure(s.Secondary,second),lines.Max(l=>Glyphs.Measure(l,font,space)));
        float scale=Math.Min(1,Math.Min(rect.Width/Math.Max(1,width+2*pad),rect.Height/Math.Max(1,height+2*pad)));
        c.Save();c.Translate(rect.MidX,rect.MidY);c.Scale(scale);
        if(s.BoxOpacity>0)
        {
            using var box=Paint(Color(s.Box,s.BoxOpacity));float r=(float)s.Radius*unit;
            c.DrawRoundRect(SKRect.Create(-width*.5f-pad,-height*.5f-pad,width+pad*2,height+pad*2),r,r,box);
        }
        float x=s.Alignment switch{TextAlign.Left=>-width/2,TextAlign.Right=>width/2,_=>0};
        float y=-height/2;
        foreach(var text in lines)
        {
            Line(c,PartialText(text,reveal),font,x,y+lineHeight/2+size*.36f,s.Alignment,Color(s.Color),s.Shadow,
                unit*(float)s.Stroke,s.Outline,space,s.Underline);y+=lineHeight;
        }
        if(s.Secondary.Length>0)
            Line(c,s.Secondary,second,x,y+size*.58f,s.Alignment,Color(s.Accent),s.Shadow);
        c.Restore();
    }

    private void Hints(SKCanvas c,double instant)
    {
        var blocks=scene.Edit.HintBlocks;
        int lo=0,hi=blocks.Length;
        while(lo<hi){int mid=(lo+hi)/2;if(blocks[mid].Start<=instant)lo=mid+1;else hi=mid;}
        if(lo==0)return;
        var h=blocks[lo-1];
        if(h.Hidden||!h.Covers(instant))return;
        var s=view.Hints;
        float u=unit*(float)s.Size;
        double k=SceneCamera.Ease(Math.Clamp(Math.Min(instant-h.Start,h.End-instant)/.18,0,1),Timing.Ease);
        using var font=Font("Microsoft YaHei UI",34*u,true);
        float w=font.MeasureText(h.Label)+u*115;
        float y=Height*.055f;
        if(view.Caption.Margin>.69 && view.ShowCaptions&&scene.Edit.Captions.Any(a=>a.Covers(instant)))y=Height*.4f;
        var box=SKRect.Create(Width-Width*.04f-w+(float)(1-k)*(w+Width*.045f),y,w,u*80);
        using var paint=Paint(Color("141922",s.Opacity*k*s.Background));
        c.DrawRoundRect(box,19*u,19*u,paint);
        paint.Color=SKColors.White.WithAlpha(Alpha(k*s.Opacity));
        c.DrawText(h.Label,box.Left+u*86,box.MidY+u*12,SKTextAlign.Left,font,paint);
        paint.Style=SKPaintStyle.Stroke;paint.StrokeWidth=u*3;
        var icon=SKRect.Create(box.Left+u*23,box.MidY-16*u,46*u,32*u);
        c.DrawRoundRect(icon,6*u,6*u,paint);
        int bright=h.Kind==HintKind.Typing?(int)((instant-h.Start)*9)%6:-1;
        for(int i=0;i<6;i++)
        {
            float x=icon.Left+(9+(i%3)*14)*u,yy=icon.Top+(8+(i/3)*8)*u;
            c.DrawLine(x-2*u,yy+(bright==i?2*u:0),x+2*u,yy+(bright==i?2*u:0),paint);
        }
        c.DrawLine(icon.Left+13*u,icon.Top+24*u,icon.Right-13*u,icon.Top+24*u,paint);
    }

    internal void Intro(SKCanvas c,double time)
    {
        var o=view.Opening;
        double k=SceneCamera.Ease(Math.Min(time/.58,(o.Duration-time)/.4),Timing.Ease);
        using var bg=Paint(Color(o.Background,o.Opacity*k));c.DrawRect(full,bg);
        c.Save();
        var box=SKRect.Create(Width*.055f,Height*(o.ShowLogo?.47f:.34f),Width*.89f,Height*.26f);
        float fade=Animated(c,o.Animation,k,box);
        using var layer=Paint(SKColors.White.WithAlpha(Alpha(fade)));
        c.SaveLayer(layer);
        if(o.ShowLogo)
        {
            c.Save();float side=unit*225;
            c.Translate(full.MidX-side/2,Height*.35f-side/2);c.Scale(side/1000);
            using var path=SKPath.ParseSvgPathData(InkPaths.Outer+InkPaths.Profile);
            path.FillType=SKPathFillType.EvenOdd;
            using var fill=Paint(Color(o.Color));c.DrawPath(path,fill);c.DrawCircle(550,463,42,fill);
            c.Restore();
        }
        HeadingCard(c,new(Text:o.Title,Secondary:o.Subtitle,Size:112,Color:o.Color,Accent:o.Color,Shadow:.2),box,o.Animation==Animation.Type?k:1);
        c.Restore();c.Restore();
    }
}
