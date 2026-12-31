using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Threading;
using SkiaSharp;

namespace DogSC.Windows;

public partial class MainWindow
{
    private sealed record CaptionMove(Movie Source,Pick Target,Pick[] Selections,Point Origin,double Margin);
    private CaptionMove? movingLine;
    private Point? pendingCuePosition;
    private bool captionFrameQueued;
    private Pick? hoverText;
    internal IEnumerable<(Pick Target,Rect Bounds)> VisibleTextLayers()
    {
        if(movie==null||layered==null||pane==Pane.Crop||previewOnly||previewWidth<1||previewHeight<1)yield break;
        double x=previewWidth/layered.Width,y=previewHeight/layered.Height;
        Rect Pixels(SKRect r)=>new(x*r.Left,y*r.Top,x*r.Width,y*r.Height);
        foreach(var (index,r) in layered.CaptionBoxes)
            if(index<captions.Length)yield return (new(SelectKind.Caption,index),Pixels(r));
        if(layered.HintBox is {} hint)yield return (new(SelectKind.Key,hint.Index,cursor.Index),Pixels(hint.Box));
    }
    private Pick? TextLayer(Point pixel)
    {
        if(movie==null||pane==Pane.Crop)return null;
        foreach(var (target,rect) in VisibleTextLayers())
            if(rect.Contains(pixel)&&movie.Tracks.CanEdit(TrackOf(movie,target)))return target;
        return null;
    }
    private void TextOutlines()
    {
        foreach(var (target,r) in VisibleTextLayers())
        {
            bool selected=target==picked||batch.Contains(target);
            if(!selected&&hoverText!=target)continue;
            var outline=new Border{Width=r.Width+2,Height=r.Height+2,BorderBrush=Sky.Ink("Accent"),
                BorderThickness=new Thickness(selected?1.7:1),CornerRadius=new CornerRadius(5),
                IsHitTestVisible=false,Opacity=selected?1:.7};
            Canvas.SetLeft(outline,r.Left-1);Canvas.SetTop(outline,r.Top-1);
            Adorners.Children.Add(outline);
        }
    }
    private void HoverTextLayer(Pick? target)
    {
        if(hoverText==target)return;
        hoverText=target;DrawSelection();
    }

    internal bool SelectTextLayer(Point pixel)
    {
        if(movie==null||TextLayer(pixel) is not {} target)return false;
        if(target.Kind==SelectKind.Key)
        {
            if(!Prefs.ShowKeys){Prefs.ShowKeys=true;Prefs.Save();ConfigureTracks();}
            Rail.Reveal(Lane.Keys);
            PickObject(target);
            return true;
        }
        if(!batch.Contains(target))PickObject(target);
        var style=captions[target.Index].Appearance?.Caption??movie.View.Caption;
        movingLine=new(movie,target,Targets,pixel,style.Margin);
        return true;
    }
    private void QueueCaptionPosition(Point pixel)
    {
        pendingCuePosition=pixel;
        if(captionFrameQueued)return;
        captionFrameQueued=true;
        Dispatcher.InvokeAsync(()=>
        {
            captionFrameQueued=false;
            if(pendingCuePosition is {} latest)PreviewCaptionPosition(latest);
        },DispatcherPriority.Render);
    }
    private void PreviewCaptionPosition(Point pixel)
    {
        pendingCuePosition=null;
        if(movingLine is not {} move||!ReferenceEquals(movie,move.Source)||movie==null)return;
        double delta=(pixel.Y-move.Origin.Y)/Math.Max(1,previewHeight);
        double margin=Math.Clamp(move.Margin-delta,.01,.9);
        if(Math.Abs(pixel.Y-move.Origin.Y)<3||Math.Abs(margin-move.Margin)<1e-6)captionPreview=null;
        else
        {
            var lines=captions.ToArray();
            foreach(var target in move.Selections.Where(t=>t.Kind==SelectKind.Caption))
            {
                var line=lines[target.Index];
                var look=line.Appearance??SubtitleAppearance.From(movie.View);
                lines[target.Index]=line with {Appearance=look with{Caption=look.Caption with{Margin=margin}}};
            }
            captionPreview=movie.WithSubtitles(lines);
        }
        PaintComposition();DrawSelection();
    }
    internal void FinishCaptionPosition(Point? pixel=null,bool cancel=false)
    {
        if(movingLine is not {} move)return;
        if(!cancel&&(pixel??pendingCuePosition) is {} final)PreviewCaptionPosition(final);
        pendingCuePosition=null;movingLine=null;
        var next=captionPreview;
        captionPreview=null;
        if(!cancel&&next!=null&&ReferenceEquals(move.Source,movie))
            ApplyBatch(next,move.Selections,null,"已移动字幕。");
        else {PaintComposition();DrawSelection();QueuePausedPreview();}
    }
}
