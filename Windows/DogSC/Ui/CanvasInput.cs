using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;
using SkiaSharp;

namespace DogSC.Windows;

public partial class MainWindow
{
    private UnitRect dragBounds;
    private int grip=-1;
    private Point dragOrigin;
    private bool framingCamera;
    private double cameraFocusX,cameraFocusY;
    private bool verticalGuide,horizontalGuide;
    private CancellationTokenSource? skimming;
    private Image? skimView;
    private double lastSkim=-1;
    private enum BoxTarget { None,Item,Camera,Crop,Frame,HtmlNode,Spatial,Turn,Caption }
    private BoxTarget dragging;
    private Rect previewCrop;
    private void SetupCanvasInput()
    {
        Adorners.MouseLeftButtonDown+=BeginCanvas;
        Adorners.MouseMove+=MoveCanvas;
        Adorners.MouseLeftButtonUp+=(_,e)=>
        {
            if(dragging==BoxTarget.Caption)FinishCaptionPosition(e.GetPosition(Adorners));
            FinishCanvas();
        };
        Adorners.MouseLeave+=(_,_)=>HoverTextLayer(null);
        Adorners.LostMouseCapture+=(_,_)=>FinishCanvas();
        Adorners.AllowDrop=true;
        Adorners.DragOver+=(_,e)=>
        {
            if(e.Data.GetDataPresent(typeof(Asset))||e.Data.GetDataPresent(DataFormats.FileDrop)||e.Data.GetDataPresent(typeof(Element)))
            {e.Effects=DragDropEffects.Copy;e.Handled=true;}
        };
        Adorners.Drop+=async (_,e)=>
        {
            if(movie==null)return;
            if(e.Data.GetData(typeof(Asset)) is Asset asset)PlaceAsset(asset,position,Lane.Overlay);
            else if(e.Data.GetData(typeof(Element)) is Element title)
            {
                var p=Normalized(e.GetPosition(Adorners));var t=Math.Min(position,Math.Max(0,movie.Length-.1));
                AddItem(title with{Bounds=title.Bounds.CenterAt(p.X,p.Y),Start=t,End=Math.Min(movie.Length,t+title.Length)});
            }
            else if(e.Data.GetData(DataFormats.FileDrop) is string[] files&&!files.Any(p=>p.EndsWith(ProjectFile.Extension)||p.EndsWith(".srt")))
            {e.Handled=true;await ImportIntoLibrary(files,true);return;}
            else return;
            e.Handled=true;
        };
    }
    private Point Normalized(Point p)
    {
        if(pane==Pane.Crop&&previewCrop.Width>0&&previewCrop.Height>0)
            return new((p.X-previewCrop.X)/previewCrop.Width,(p.Y-previewCrop.Y)/previewCrop.Height);
        return new(p.X/Math.Max(1,previewWidth),p.Y/Math.Max(1,previewHeight));
    }
    private UnitRect? CameraBounds()
    {
        if(movie==null||PipBorder.Visibility!=Visibility.Visible||!pipReady)return null;
        var view=ViewAtHead;var p=view.Pip;
        double w=view.CameraWidth;
        var zoom=layered?.Motion.At(cursor.Local,(float)previewWidth,(float)previewHeight).Zoom??plan.At(cursor.Local);
        w*=1+(p.ScaleOnZoom-1)*Math.Clamp(zoom.Scale-1,0,1);
        double h=w*previewWidth/previewHeight*(p.Shape is Shape.Circle or Shape.Squircle?1:Pip.NaturalVideoHeight/(double)Math.Max(1,Pip.NaturalVideoWidth));
        if(h>.88){w*=.88/h;h=.88;}
        double gap=Math.Min(previewWidth,previewHeight)*.04;
        bool left=view.CameraCorner is Corner.TopLeft or Corner.BottomLeft,top=view.CameraCorner is Corner.TopLeft or Corner.TopRight;
        if(p.Follow&&zoom.Scale>1){left=zoom.X>.5;top=zoom.Y>.5;}
        return new(p.X!=null?p.X.Value-w/2:left?gap/previewWidth:1-w-gap/previewWidth,
            p.Y!=null?p.Y.Value-h/2:top?gap/previewHeight:1-h-gap/previewHeight,w,h);
    }
    private UnitRect? ActiveBounds()=>pane switch
    {
        Pane.Crop=>ViewAtHead.Decor.Crop??UnitRect.Full,
        Pane.Camera=>CameraBounds(),
        _=>Selected is {EditableBox:true} item&&item.Active(position)?VideoFraming.Bounds(item,previewWidth/Math.Max(1d,previewHeight)):null
    };
    private Rect PixelBounds(UnitRect b)
    {
        var r=pane==Pane.Crop?previewCrop:new Rect(0,0,previewWidth,previewHeight);
        return new(r.X+b.X*r.Width,r.Y+b.Y*r.Height,b.W*r.Width,b.H*r.Height);
    }
    private int HitGrip(Point p)
    {
        if(ActiveBounds() is not {} b)return -1;
        var frame=FrameAt(b);
        if(IsArtwork&&(p-frame.Turn).Length<10)return 4;
        var handles=frame.Corners();
        for(int i=0;i<4;i++)if((p-handles[i]).Length<10)return i;
        return -1;
    }
    private void DrawSelection()
    {
        if(Adorners==null||quickTools?.IsMouseCaptureWithin==true)return;
        quickTools=null;
        Adorners.Children.Clear();
        if(movie==null||previewWidth<1||previewHeight<1||playing||previewOnly)return;
        double w=previewWidth,h=previewHeight;
        void Place(FrameworkElement el,double left,double top)
        {
            el.IsHitTestVisible=false;
            Canvas.SetLeft(el,left);Canvas.SetTop(el,top);Adorners.Children.Add(el);
        }
        void Guide(bool vertical,double pos,Brush color)=>Place(new Rectangle
            {Width=vertical?1:w,Height=vertical?h:1,Fill=color},vertical?pos*w:0,vertical?0:pos*h);
        if(pane==Pane.Crop)
        {
            var src=Current.Source.Video;
            double scale=Math.Min(w/src.Width,h/src.Height)*.95;
            double cw=src.Width*scale,ch=src.Height*scale;
            previewCrop=new((w-cw)/2,(h-ch)/2,cw,ch);
            Place(new Border{Width=w,Height=h,Background=Sky.Ink("Page")},0,0);
            var frame=new Border{Width=cw,Height=ch,Background=new VisualBrush(Player){Stretch=Stretch.Fill}};
            if(src.IsPicture)frame.Background=new ImageBrush(new BitmapImage(new Uri(src.Path))){Stretch=Stretch.Fill};
            Place(frame,previewCrop.X,previewCrop.Y);
            var mask=Geometry.Combine(new RectangleGeometry(previewCrop),new RectangleGeometry(PixelBounds(ViewAtHead.Decor.Crop??UnitRect.Full)),
                GeometryCombineMode.Exclude,null);
            Place(new System.Windows.Shapes.Path{Data=mask,Fill=new SolidColorBrush(Color.FromArgb(151,0,0,0))},0,0);
        }
        if(gridLines)
        {
            var white=new SolidColorBrush(Color.FromArgb(156,255,255,255));
            foreach(double n in new[]{1d/3,2d/3}){Guide(true,n,white);Guide(false,n,white);}
        }
        if(verticalGuide)Guide(true,.5,Sky.Ink("Accent"));
        if(horizontalGuide)Guide(false,.5,Sky.Ink("Accent"));
        DrawSpatial();
        TextOutlines();
        if(ActiveBounds() is not {} box)return;
        var r=PixelBounds(box);
        DrawArtwork(r);
        if(Selected?.Kind==ElementKind.Html)DrawHtmlNode(r);
        if(framingCamera&&pane==Pane.Camera)
            Place(new Border{Background=Sky.Ink("Accent"),Padding=new Thickness(7,3,7,3),CornerRadius=new(4),
                Child=Sky.Label("拖动构图 · 双击完成",11,"Inverse",true)},r.Left,Math.Max(0,r.Top-27));
    }

    private void BeginCanvas(object sender,MouseButtonEventArgs e)
    {
        if(movie==null||!ready||!Idle)return;
        if(previewOnly){if(e.ClickCount==2)FullPreview();else Play(this,new());return;}
        Pause();
        if(cueFocus!=null){FinishLine(true);Keyboard.ClearFocus();}
        var pixel=e.GetPosition(Adorners);
        if(SelectTextLayer(pixel))
        {
            if(movingLine!=null){dragging=BoxTarget.Caption;Adorners.CaptureMouse();}
            e.Handled=true;return;
        }
        int handle=HitGrip(pixel);
        var p=Normalized(pixel);
        var item=movie.Items.Select((it,i)=>(it,i)).Where(pair=>pair.it.EditableBox&&pair.it.Active(position)
            &&movie.Tracks.Visible(pair.it.Lane)&&HitsArtwork(pair.it,pixel))
            .OrderBy(pair=>pair.it.Layer).LastOrDefault();
        BoxTarget target;
        if(pane==Pane.Tilt&&StartSpatial(pixel,e.ClickCount)){e.Handled=true;return;}
        if(handle==4&&IsArtwork)
        {
            if(!CanChange())return;
            if(e.ClickCount==2){AdjustElement(a=>a with{Rotation=0});e.Handled=true;return;}
            target=BoxTarget.Turn;
        }
        else if(pane==Pane.Crop)
        {
            target=BoxTarget.Crop;
            if(handle<0&&ActiveBounds()?.Contains(p.X,p.Y)!=true)return;
        }
        else if((handle>=0&&pane==Pane.Camera)||handle<0&&CameraBounds()?.Contains(p.X,p.Y)==true&&
            !VideoInFront(item.it))
        {
            if(!movie.Tracks.CanEdit(Lane.Camera))return;
            if(pane!=Pane.Camera)PickObject(new(SelectKind.Camera,cursor.Index));
            if(e.ClickCount==2){framingCamera=!framingCamera;DrawSelection();return;}
            cameraFocusX=ViewAtHead.Pip.FocusX;cameraFocusY=ViewAtHead.Pip.FocusY;
            target=BoxTarget.Camera;
        }
        else if(item.it==null&&Current.Edit.Motion!=null&&handle<0&&movie.Tracks.CanEdit(Lane.Picture))
        {
            if(picked!=new Pick(SelectKind.Scene,cursor.Index)||Selected==null)PickObject(new(SelectKind.Scene,cursor.Index));
            if(BeginHtmlDrag(p,e.ClickCount)){e.Handled=true;return;}
            nodeTargeted=false;DrawSelection();
            if(Selected?.Bounds.Contains(p.X,p.Y)!=true)return;
            target=BoxTarget.Item;
        }
        else if(handle>=0&&Selected!=null||item.it!=null)
        {
            framingCamera=false;
            if(handle<0&&item.it!=null)
            {
                if(!movie.Tracks.CanEdit(item.it.Lane))return;
                if(item.it.Kind==ElementKind.Html&&Selected==item.it&&BeginHtmlDrag(p,e.ClickCount)) {e.Handled=true;return;}
                PickObject(new(SelectKind.Element,item.i));
                if(e.ClickCount==2&&item.it.Kind==ElementKind.Title)
                {
                    if(!inspectorVisible)SetInspector(true);
                    BeginTitleEdit();e.Handled=true;return;
                }
            }
            target=BoxTarget.Item;
        }
        else
        {
            framingCamera=false;
            if(pane==Pane.Motion){AddFocus(this,e);return;}
            if(pane==Pane.Zoom)
            {
                LensEdit(a=>a with{X=Math.Clamp(p.X,0,1),Y=Math.Clamp(p.Y,0,1),Mode=LensMode.Fixed});
                return;
            }
            Deselect();
            if(!movie.Tracks.CanEdit(Lane.Picture))return;
            target=BoxTarget.Frame;
        }
        dragging=target;grip=handle;
        dragBounds=ActiveBounds()??new UnitRect(ViewAtHead.Decor.X-.5,ViewAtHead.Decor.Y-.5,1,1);
        originalFrame=FrameAt(dragBounds);
        dragOrigin=p;
        Adorners.CaptureMouse();e.Handled=true;
    }
    private void MoveCanvas(object sender,MouseEventArgs e)
    {
        if(movie==null||playing||previewOnly)return;
        var pixel=e.GetPosition(Adorners);
        var p=Normalized(pixel);
        if(!Adorners.IsMouseCaptured||dragging==BoxTarget.None)
        {
            var hit=TextLayer(pixel);HoverTextLayer(hit);
            if(hit!=null){Adorners.Cursor=hit.Value.Kind==SelectKind.Caption?Cursors.SizeNS:Cursors.Hand;return;}
            if(pane==Pane.Tilt&&spatialGuide!=null)
            {
                Adorners.Cursor=spatialGuide.Hit(pixel) switch
                {
                    SpatialPart.Rotate=>Cursors.Hand,SpatialPart.Resize=>Cursors.SizeNWSE,SpatialPart.Anchor=>Cursors.SizeAll,
                    SpatialPart.Plane=>Cursors.ScrollAll,_=>Cursors.Arrow
                };
                return;
            }
            int corner=HitGrip(pixel);
            Adorners.Cursor=corner==4?Cursors.Hand:corner>=0?corner%2==0?Cursors.SizeNWSE:Cursors.SizeNESW:
                ActiveBounds() is {} area&&FrameAt(area).Contains(pixel)?Cursors.SizeAll:pane==Pane.Motion?Cursors.Cross:Cursors.Arrow;
            return;
        }
        if(dragging==BoxTarget.Caption){QueueCaptionPosition(pixel);return;}
        if(dragging==BoxTarget.Spatial)
        {
            var next=spatialDrag.Update(pixel,previewWidth,previewHeight,Keyboard.Modifiers.HasFlag(ModifierKeys.Alt));
            if(Selected?.Lens!=next)LensEdit(_=>next,"spatial");
            return;
        }
        var d=p-dragOrigin;
        if(dragging==BoxTarget.Turn)
        {
            double angle=originalFrame.Angle(new(dragOrigin.X*previewWidth,dragOrigin.Y*previewHeight),pixel,
                Keyboard.Modifiers.HasFlag(ModifierKeys.Shift),Keyboard.Modifiers.HasFlag(ModifierKeys.Alt));
            AdjustElement(a=>a with{Rotation=angle},"rotateArtwork");
            return;
        }
        if(dragging==BoxTarget.Camera&&Math.Sqrt(Math.Pow(d.X*previewWidth,2)+Math.Pow(d.Y*previewHeight,2))<3)return;
        var box=dragBounds;
        if(dragging==BoxTarget.HtmlNode){DragHtmlNode(d);return;}
        if(dragging==BoxTarget.Camera&&framingCamera)
        {
            CameraLook(a=>a with{FocusX=Math.Clamp(cameraFocusX-d.X/box.W,0,1),FocusY=Math.Clamp(cameraFocusY-d.Y/box.H,0,1)},"cameraframe");
            return;
        }
        if(grip<0)
        {
            double x=box.X+d.X,y=box.Y+d.Y;
            verticalGuide=horizontalGuide=false;
            if(!Keyboard.Modifiers.HasFlag(ModifierKeys.Alt))
            {
                if(Math.Abs(x+box.W/2-.5)*previewWidth<6){x=(1-box.W)/2;verticalGuide=true;}
                else if(Math.Abs(x)*previewWidth<6)x=0;
                else if(Math.Abs(x+box.W-1)*previewWidth<6)x=1-box.W;
                if(Math.Abs(y+box.H/2-.5)*previewHeight<6){y=(1-box.H)/2;horizontalGuide=true;}
                else if(Math.Abs(y)*previewHeight<6)y=0;
                else if(Math.Abs(y+box.H-1)*previewHeight<6)y=1-box.H;
            }
            bool crop=dragging==BoxTarget.Crop;
            box=box with {X=crop?Math.Clamp(x,0,Math.Max(0,1-box.W)):Math.Clamp(x,-box.W+.02,.98),
                Y=crop?Math.Clamp(y,0,Math.Max(0,1-box.H)):Math.Clamp(y,-box.H+.02,.98)};
        }
        else if(dragging==BoxTarget.Item&&IsArtwork)
        {
            var r=originalFrame.Resize(grip,new(d.X*previewWidth,d.Y*previewHeight),Selected!.LockAspect,new(previewWidth,previewHeight));
            box=new(r.Left/previewWidth,r.Top/previewHeight,r.Width/previewWidth,r.Height/previewHeight);
        }
        else
        {
            bool left=grip is 0 or 3,top=grip is 0 or 1;
            double w=Math.Clamp(box.W+d.X*(left?-1:1),.015,3),h=Math.Clamp(box.H+d.Y*(top?-1:1),.015,3);
            if(dragging==BoxTarget.Camera||dragging==BoxTarget.Item&&Selected?.LockAspect==true)
            {
                double scale=Math.Abs(d.X)>Math.Abs(d.Y)?w/box.W:h/box.H;
                scale=Math.Clamp(scale,Math.Max(.01,.001/Math.Min(box.W,box.H)),Math.Max(1,4/Math.Max(box.W,box.H)));
                w=box.W*scale;h=box.H*scale;
            }
            if(dragging==BoxTarget.Crop)
            {
                w=Math.Min(w,left?box.X+box.W:1-box.X);
                h=Math.Min(h,top?box.Y+box.H:1-box.Y);
            }
            box=new(left?box.X+box.W-w:box.X,top?box.Y+box.H-h:box.Y,w,h);
        }
        switch(dragging)
        {
            case BoxTarget.Frame:Decor(a=>a with {X=box.CenterX,Y=box.CenterY},"frameMove");break;
            case BoxTarget.Item:AdjustElement(a=>a with{Bounds=box},"itemDrag");break;
            case BoxTarget.Camera:Look(a=>a with {CameraWidth=Math.Clamp(box.W,.1,.8),
                Pip=a.Pip with{X=Math.Clamp(box.CenterX,0,1),Y=Math.Clamp(box.CenterY,0,1),Follow=false}},"pipDrag");break;
            case BoxTarget.Crop:Decor(a=>a with {Crop=box},"cropDrag");break;
        }
    }
    private void FinishCanvas()
    {
        if(dragging==BoxTarget.None)return;
        if(dragging==BoxTarget.Caption)FinishCaptionPosition();
        dragging=BoxTarget.None;verticalGuide=horizontalGuide=false;
        Adorners.ReleaseMouseCapture();mergeKey=null;RebuildInspector();DrawSelection();
    }
    private void StopSkim()
    {
        skimming?.Cancel();
        if(skimView!=null)StageGrid.Children.Remove(skimView);
        skimView=null;lastSkim=-1;
    }
    private async void SkimAt(double t)
    {
        if(t<0||movie==null||playing||!Idle||!ready||!Prefs.Skim||audition!=null||Rail.IsMouseCaptured)
        {StopSkim();return;}
        if(Math.Abs(t-lastSkim)<1d/60)return;
        lastSkim=t;
        skimming?.Cancel();
        using var request=CancellationTokenSource.CreateLinkedTokenSource(lifetime.Token);
        skimming=request;
        var film=movie;
        var loc=film.Locate(t);
        try
        {
            await Task.Delay(120,request.Token);
            int w=RenderPlan.Even(Math.Min(848,previewWidth)),h=RenderPlan.Even(w*previewHeight/Math.Max(1,previewWidth));
            var frame=await Task.Run(()=>Tools.ExactAsync(film,loc,w,h,request.Token),request.Token);
            if(request.IsCancellationRequested||playing||movie!=film||!Rail.IsMouseOver)return;
            if(skimView==null)
            {
                skimView=new Image{IsHitTestVisible=false,Stretch=Stretch.Uniform};
                StageGrid.Children.Add(skimView);
            }
            skimView.Source=BitmapSource.Create(w,h,96,96,PixelFormats.Bgra32,null,frame,w*4);
        }
        catch(OperationCanceledException){}
        catch(Exception ex){System.Diagnostics.Debug.WriteLine(ex);}
        finally{if(skimming==request)skimming=null;}
    }
}
