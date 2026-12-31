using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;
using static DogSC.Windows.StudioKit;

namespace DogSC.Windows;

public partial class MainWindow
{
    private int motionTab;
    private bool tiltPresets;
    private void MotionPage()
    {
        Scope();
        Append(Sky.Segments(["缩放","屏幕 3D"],tiltPresets?1:0,i=>{tiltPresets=i==1;RebuildInspector();},30));
        TitleLine("运镜预设");
        string[] names=tiltPresets?["向左旋转","向右旋转","俯瞰"]:["缓推","拉远","定格放大"];
        var choices=Tiles(3,names.Select((text,index)=>
        {
            var sample=new Border{Width=62,Height=37,CornerRadius=new CornerRadius(4),Background=new VisualBrush(Player){Stretch=Stretch.UniformToFill},
                RenderTransformOrigin=new Point(.5,.5)};
            var grid=new Grid{Height=42,Children={sample},ClipToBounds=true};
            var title=Sky.Label(text,11,"Body",true);title.HorizontalAlignment=HorizontalAlignment.Center;
            var card=Tile(Sky.Column(grid,title),false,()=>AddMotion(tiltPresets,index),text,65);
            card.MouseEnter+=(_,_)=>
            {
                if(!Sky.Motion)return;
                var seconds=TimeSpan.FromMilliseconds(750);
                var anim=new System.Windows.Media.Animation.DoubleAnimation(index==1&&!tiltPresets?1.65:1,index==1&&!tiltPresets?1:1.65,seconds)
                    {AutoReverse=true};
                if(tiltPresets)
                {
                    var rotate=new SkewTransform();sample.RenderTransform=rotate;
                    rotate.BeginAnimation(index==2?SkewTransform.AngleXProperty:SkewTransform.AngleYProperty,
                        new System.Windows.Media.Animation.DoubleAnimation(0,index==1?12:-12,seconds){AutoReverse=true});
                }
                else
                {
                    var scale=new ScaleTransform();sample.RenderTransform=scale;
                    scale.BeginAnimation(ScaleTransform.ScaleXProperty,anim);scale.BeginAnimation(ScaleTransform.ScaleYProperty,anim);
                }
            };
            card.MouseLeave+=(_,_)=>sample.RenderTransform=Transform.Identity;
            return card;
        }));
        Append(choices);
        ActionButton("plus",tiltPresets?"添加屏幕 3D":"添加缩放",()=>AddMotion(tiltPresets));
        if(!tiltPresets)
        {
            Rule();TitleLine("自动运镜");
            Check("根据点击生成",!Current.Edit.DisableAutomatic&&ViewAtHead.Zoom>1,b=>
            {
                if(movie==null)return;
                var updated=movie.Update(cursor.Index,Current.Edit with {DisableAutomatic=!b});
                if(b&&ViewAtHead.Zoom<=1)updated=updated.WithStyle(cursor.Index,ViewAtHead with {Zoom=1.6});
                Apply(updated,position,b?"已启用自动运镜。":"已关闭自动运镜。");
            });
            Value("放大",ViewAtHead.Zoom,1,4,1.6,x=>Look(v=>v with{Zoom=x},"zoom"),"×",2);
            TitleLine("运镜风格");
            Append(Sky.Segments(["经典","连续"],ViewAtHead.ContinuousMotion?1:0,i=>Look(v=>v with{ContinuousMotion=i==1}),30));
            if(ViewAtHead.ContinuousMotion)
                Percent("跟随阈值",ViewAtHead.FollowThreshold,.22,v=>Look(a=>a with{FollowThreshold=v},"defaultFollow"),.08,.38);
            Check("仅用手动焦点",Current.Edit.SuppressClicks,b=>AdjustCut(c=>c with{SuppressClicks=b}));
            if(Current.Edit.Added.Length>0)ActionButton("trash","清除手动焦点",()=>AdjustCut(c=>c with{Added=[]}));
            Help("在监视器上点击可添加焦点。在运镜轨空白处拖出一段，可单独设定构图和过渡。");
        }
        Rule();TitleLine("当前段");
        if(movie==null)return;
        IEnumerable<(Element Item,Pick Target)> spots=movie.Items.Select((e,i)=>(e,new Pick(SelectKind.Element,i)))
            .Where(p=>p.e.IsLens&&p.e.End>cursor.Offset&&p.e.Start<cursor.Offset+Current.Length);
        int first=CameraPlan.For(movie).Group(cursor.Index).First;
        spots=spots.Concat(Motions(movie,first).Select((e,i)=>(e,new Pick(SelectKind.Automatic,i,first)))
            .Where(p=>p.e.End>cursor.Offset&&p.e.Start<cursor.Offset+Current.Length));
        foreach(var (item,target) in spots.OrderBy(pair=>pair.Item.Start))
            Append(Sky.LinkRow(item.Label,Stamp(item.Start)+" – "+Stamp(item.End),item.Kind==ElementKind.Tilt?"cube":"target",
                ()=>PickObject(target,(item.Start+item.End)/2)));
    }
    private static Element MotionCue(bool tilt,double at,double end,int preset=-1)
    {
        var lens=tilt?new Lens(Amount:1.22,Pitch:preset==2?28:preset<0?6:13,Yaw:preset==1?28:preset==2?0:preset<0?-12:-28,
            Roll:preset==1?5:preset==2?0:preset<0?-2:-5,Perspective:.74,EaseIn:1.12,EaseOut:.88,Curve:Timing.Ease,InheritMotion:true):
            new Lens(preset switch {0=>LensMode.Push,1=>LensMode.Pull,2=>LensMode.Hold,_=>LensMode.Fixed},1.66,Curve:Timing.Ease,InheritMotion:true);
        return new(tilt?ElementKind.Tilt:ElementKind.Zoom,at,end,UnitRect.Full){Lens=lens};
    }
    private void AddMotion(bool tilt,int preset=-1,SpanTime? span=null)
    {
        if(movie==null)return;
        double at=span?.Start??Math.Min(position,Math.Max(0,movie.Length-.25));
        double end=span?.End??Math.Min(movie.Length,at+(tilt?3.8:2.5));
        var next=MotionCue(tilt,at,end,preset);
        if(preset<0&&movie.Scenes[movie.Locate(at).Index].Source.Input?.Pointer.Length>0)
            next=next with{Lens=next.Lens with{Mode=LensMode.Follow}};
        if(span==null&&preset>=0)
        {
            var existing=movie.Items.Select((v,i)=>(v,i)).FirstOrDefault(pair=>pair.v.Kind==next.Kind&&pair.v.Active(position));
            if(existing.v!=null)
            {
                picked=new(SelectKind.Element,existing.i);
                var prev=existing.v.Lens;
                AdjustElement(e=>e with{Lens=tilt?prev with{Pitch=next.Lens.Pitch,Yaw=next.Lens.Yaw,Roll=next.Lens.Roll}:
                    prev with{Mode=next.Lens.Mode}});
                PickObject(picked);return;
            }
        }
        motionTab=0;AddItem(next);
    }
    private void LensEdit(Func<Lens,Lens> change,string? key=null)=>AdjustElement(e=>e with{Lens=change(e.Lens)},key);
    private void LensPage()
    {
        if(Selected is not {} item||movie==null)return;
        var l=CameraPlan.For(movie).Resolve(item).Lens;
        bool tilt=item.Kind==ElementKind.Tilt;
        int sequence=movie.Items.Count(e=>e.Kind==item.Kind&&e.Start<item.Start)+1;
        InspectorTitle.Text=(tilt?"屏幕 3D ":"缩放动画 ")+sequence;
        InspectorTools.Children.Add(IconText("zoom","运镜",()=>Inspect(Pane.Motion)));
        Append(Sky.Segments(["构图","过渡","画面效果"],motionTab,i=>{motionTab=i;RebuildInspector();},30).Space(0,1,0,10));
        if(motionTab==0)
        {
            if(tilt)Check("跟随鼠标",l.Mode==LensMode.Follow,enabled=>
            {
                if(enabled){LensEdit(a=>a with{Mode=LensMode.Follow});return;}
                var shot=CameraPlan.For(movie).Resolve(item);
                var aim=new SceneCamera(movie,cursor.Index).HoldPosition(shot,position);
                LensEdit(a=>a with{Mode=LensMode.Fixed,X=aim.X,Y=aim.Y});
            });
            else
            {
                Append(Sky.Segments(["自动跟随","手动定位"],l.Mode==LensMode.Follow?0:1,
                    i=>LensEdit(a=>a with{Mode=i==0?LensMode.Follow:LensMode.Fixed}),30));
            }
            if(l.Mode==LensMode.Follow)
            {
                TitleLine("运镜风格");
                Append(Sky.Segments(["经典","连续"],l.Continuous?1:0,i=>LensEdit(a=>a with{Continuous=i==1,Threshold=l.Threshold,InheritMotion=false}),30));
                Percent("跟随阈值",l.Threshold,.22,v=>LensEdit(a=>a with{Continuous=l.Continuous,Threshold=v,InheritMotion=false},"follow"),.08,.38);
                if(l.Continuous)Percent("平稳度",l.Stability,.5,v=>LensEdit(a=>a with{Stability=v},"steady"));
                if(!l.InheritMotion)ActionButton("undo","沿用场景的运镜风格",()=>LensEdit(a=>a with{InheritMotion=true}));
                if(Current.Source.Input?.Pointer.Length is not >0)Help("这段没有鼠标轨迹，将使用设定的焦点。");
            }
            else if(!tilt)EnumChoice("方式",["手动定位","缓推","拉远","定格放大"],(int)l.Mode-1,
                i=>LensEdit(a=>a with{Mode=(LensMode)(i+1)}));
            Value(tilt?"目标大小":"放大",l.Amount,tilt?.35:1,tilt?3:6,tilt?1.22:1.66,x=>LensEdit(a=>a with {Amount=x},"amount"),"×",2);
            FocusPicker(l,tilt);
            if(tilt)
            {
                Value("X 轴",l.Pitch,-75,75,0,x=>LensEdit(a=>a with{Pitch=x},"pitch"),"°");
                Value("Y 轴",l.Yaw,-75,75,0,x=>LensEdit(a=>a with{Yaw=x},"yaw"),"°");
                Value("Z 轴",l.Roll,-180,180,0,x=>LensEdit(a=>a with{Roll=x},"roll"),"°");
                Value("透视",l.Perspective,0,1.5,.74,x=>LensEdit(a=>a with{Perspective=x},"perspective"),"",2);
                if(l.Mode==LensMode.Follow)Check("动态倾斜",l.DynamicTilt,b=>LensEdit(a=>a with{DynamicTilt=b}));
            }
            Percent("中心 X",l.X,.5,x=>LensEdit(a=>a with{X=x},"focusX"));
            Percent("中心 Y",l.Y,.5,x=>LensEdit(a=>a with{Y=x},"focusY"));
            ActionButton("undo","恢复居中",()=>LensEdit(a=>a with {X=.5,Y=.5}));
        }
        if(motionTab==1)
        {
            TimingControls();
            Check("运动模糊",l.MotionBlur>0,b=>LensEdit(a=>a with{MotionBlur=b?.68:0}));
            if(l.MotionBlur>0)Percent("强度",l.MotionBlur,.68,x=>LensEdit(a=>a with{MotionBlur=x},"lensBlur"));
            if(tilt)EnumChoice("画外入场",["关闭","从上方","从下方","从左侧","从右侧"],(int)l.Flight,
                i=>LensEdit(a=>a with{Flight=(Flight)i}));
            double limit=Math.Max(.01,Math.Min(600,item.Length));
            if(l.Mode is LensMode.Follow or LensMode.Fixed)
            {
                Value("进入",l.EaseIn,0,limit,Math.Min(.7,limit),x=>LensEdit(a=>a with{EaseIn=x},"enter"),"s",2);
                Value("退出",l.EaseOut,0,limit,Math.Min(.7,limit),x=>LensEdit(a=>a with{EaseOut=x},"out"),"s",2);
                Help($"中间停留 {Math.Max(0,item.Length-l.EaseIn-l.EaseOut):0.00} 秒。进入和退出超出时长时会等比缩短。");
            }
            EnumChoice("曲线",["弹簧","缓动","线性","缓慢","迅速","自定贝塞尔"],(int)l.Curve,i=>LensEdit(a=>a with{Curve=(Timing)i}));
            if(l.Curve==Timing.Custom)
            {
                Value("X1",l.X1,0,1,.35,x=>LensEdit(a=>a with{X1=x},"x1"),"",2);
                Value("Y1",l.Y1,0,1,0,x=>LensEdit(a=>a with{Y1=x},"y1"),"",2);
                Value("X2",l.X2,0,1,.16,x=>LensEdit(a=>a with{X2=x},"x2"),"",2);
                Value("Y2",l.Y2,0,1,1,x=>LensEdit(a=>a with{Y2=x},"y2"),"",2);
            }
        }
        if(motionTab==2)
        {
            Check("景深虚化",l.Depth>0,b=>LensEdit(a=>a with{Depth=b?.88:0}));
            if(l.Depth>0)
            {
                Value("方向",l.Direction,-180,180,-26,x=>LensEdit(a=>a with{Direction=x},"direction"),"°");
                Percent("清晰位置",l.Focus,.5,x=>LensEdit(a=>a with{Focus=x},"clearCenter"));
                Percent("清晰范围",l.Clear,.38,x=>LensEdit(a=>a with{Clear=x},"clear"));
                Percent("虚化强度",l.Depth,.88,x=>LensEdit(a=>a with{Depth=x},"depth"));
                Percent("暗角",l.Vignette,.43,x=>LensEdit(a=>a with{Vignette=x},"vignette"));
            }
        }
        Rule();
        ActionButton("play","预览此段",()=>{Pause();Seek(item.Start);auditionEnd=Math.Min(movie.Length,item.End);StartPlayback();});
        ActionButton("trash","删除此段运镜",()=>DeleteObject(this,new()));
    }
    private void FocusPicker(Lens lens,bool tilt)
    {
        var dot=new Ellipse{Width=17,Height=17,Fill=Brushes.Black,Stroke=Brushes.White,StrokeThickness=5,Effect=Sky.Shadow(3,1)};
        var canvas=new Canvas{Children={dot},Background=new VisualBrush(Player){Stretch=Stretch.Fill},Cursor=Cursors.Cross,Height=135,ClipToBounds=true};
        void Move(double x,double y){Canvas.SetLeft(dot,x*canvas.ActualWidth-8);Canvas.SetTop(dot,y*canvas.ActualHeight-8);}
        canvas.Loaded+=(_,_)=>Move(lens.X,lens.Y);
        void Aim(MouseEventArgs e)
        {
            var p=e.GetPosition(canvas);
            double x=Math.Clamp(p.X/canvas.ActualWidth,0,1),y=Math.Clamp(p.Y/canvas.ActualHeight,0,1);
            Move(x,y);LensEdit(a=>a with {X=x,Y=y,Mode=!tilt&&a.Mode==LensMode.Follow?LensMode.Fixed:a.Mode},"focus");
        }
        canvas.MouseLeftButtonDown+=(_,e)=>{canvas.CaptureMouse();Aim(e);};
        canvas.MouseMove+=(_,e)=>{if(canvas.IsMouseCaptured)Aim(e);};
        canvas.MouseLeftButtonUp+=(_,_)=>{canvas.ReleaseMouseCapture();RebuildInspector();};
        Append(new Border{CornerRadius=new CornerRadius(10),Padding=new Thickness(10),Child=canvas}.Paint("Well").Space(0,6,0,6));
    }
}
