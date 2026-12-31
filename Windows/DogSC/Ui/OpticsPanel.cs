using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using SkiaSharp;
using static DogSC.Windows.StudioKit;

namespace DogSC.Windows;

public partial class MainWindow
{
    private static readonly string[] glassNames=["原画","CRT 显像管","VHS 录像带","鱼眼","胶片","RGB 微距","棱镜折射"];
    private bool compareScreen;
    private Optics? previewEffects;
    private Button? hoverTexture;
    private string EffectSummary(Optics effects)
    {
        int ranges=movie?.Items.Count(e=>e.Kind==ElementKind.ScreenEffect)??0;
        if(!effects.Any)return ranges>0?$"选区 {ranges} 处":"未启用";
        var name=effects.Surface.Style!=Texture.None?glassNames[(int)effects.Surface.Style]:effects.Depth>0?"景深虚化":"暗角";
        return (effects.ShotsOnly?"仅运镜 · ":"")+name;
    }
    internal void MonitorOptics(Optics? temporary)
    {
        previewEffects=temporary??(compareScreen?Optics.Off:null);
        if(movie!=null&&ready)
        {
            if(!ShowPrepared())PaintComposition();
            QueuePausedPreview();
        }
    }
    internal void SelectEffectRange()
    {
        if(movie==null)return;
        Pause();
        int index=Array.FindLastIndex(movie.Items,e=>e.Kind==ElementKind.ScreenEffect&&e.Active(position));
        if(index>=0){PickObject(new(SelectKind.Element,index));return;}
        double from=Math.Min(position,Math.Max(0,movie.Length-.3)),to=Math.Min(movie.Length,from+3);
        if(Rail.Range is {} selection&&selection.Length>.01){from=selection.Start;to=selection.End;}
        double at=from;
        foreach(var e in movie.Items.Where(i=>i.Kind==ElementKind.ScreenEffect))
        {
            if(e.Start>at)to=Math.Min(to,e.Start);
            else from=Math.Max(from,e.End);
        }
        if(to-from<=.01){Notify("已有画面效果覆盖此处。");return;}
        AddItem(new(ElementKind.ScreenEffect,from,to,UnitRect.Full){Effects=ViewAtHead.Effects with{ShotsOnly=false}});
    }
    internal void ApplyAllTextures(Glass glass)
    {
        if(movie==null||!Idle)return;
        if(!movie.Tracks.CanEdit(Lane.Zoom)||!movie.Tracks.CanEdit(Lane.Tilt))
        {Notify("请先解锁运镜和 3D 轨道。");return;}
        var next=movie.SpreadGlass(glass);
        if(picked.Kind==SelectKind.Automatic)
        {
            int offset=Enumerable.Range(0,picked.Scene).Sum(i=>Motions(movie,i).Length);
            picked=new(SelectKind.Element,movie.Items.Length+offset+picked.Index);
        }
        Apply(next,position,"已将镜头质感应用到全部运镜。");
    }
    private void EffectsPage(Element? element)
    {
        if(movie==null)return;
        bool local=element?.IsLens==true,range=element?.Kind==ElementKind.ScreenEffect;
        bool segment=Current.Edit.Style!=null;
        var baseStyle=ViewAtHead.Effects;
        var value=local?baseStyle.OverriddenBy(element!.Lens):range?element!.Effects??new():baseStyle;
        void Change(EffectComponent component,Func<Optics,Optics> transform,string? merge=null)
        {
            if(movie==null)return;
            hoverTexture=null;compareScreen=false;previewEffects=null;
            if(local)
            {
                if(Selected is not {} shot||!CanChange())return;
                var film=DetachAutomatic(movie,ref picked);
                var next=transform(ViewAtHead.Effects.OverriddenBy(shot.Lens));
                Refine(film.SetOptic(picked.Index,next,component),merge);
            }
            else if(range)AdjustElement(e=>e with{Effects=transform(e.Effects??new())},merge);
            else Look(v=>v with{Effects=transform(v.Effects)},merge);
        }
        if(local)
        {
            bool custom=Optics.Customized(element!.Lens);
            Append(Sky.Pair(Sky.Label("当前运镜",13,"Ink",true),Sky.Label(custom?"单独设置":"沿用默认效果",11,"Muted"),28));
            if(custom||movie.LastEffects!=new ShotMemory())ActionButton("undo","沿用默认效果",()=>
            {
                if(movie==null||Selected is not {} item||!CanChange())return;
                var film=DetachAutomatic(movie,ref picked);
                Refine(film.Set(picked.Index,item with{Lens=Optics.Reset(item.Lens)}) with{LastEffects=new()},null);
            });
        }
        else
        {
            if(!range)Scope();
            Append(Sky.Segments([segment?"本段":"全片","选区","仅运镜"],range?1:value.ShotsOnly?2:0,i=>
            {
                if(i==1){SelectEffectRange();return;}
                if(range){picked=default;Rail.Choose(default);Inspect(Pane.Effects);}
                Look(v=>v with{Effects=v.Effects with{ShotsOnly=i==2}});
            },30));
            if(range)
            {
                Append(Sky.Pair(IconText("play",Stamp(element!.Start)+" – "+Stamp(element.End),
                    ()=>{Pause();Seek((element.Start+element.End)/2);}),
                    Sky.Icon("trash","删除画面效果",()=>DeleteObject(this,new()),15,28),33));
                Help("在时间线上拖动选区或修剪两端。");
                TimingControls();
            }
            else if(value.ShotsOnly)Help("只在屏幕缩放和 3D 运镜期间显示。");
        }
        var bypass=IconText("eye",compareScreen?"返回效果":"对比原画",()=>
        {
            compareScreen=!compareScreen;MonitorOptics(null);RebuildInspector();
        },"仅在监视器隐藏景深、暗角和质感，保留构图和运镜。");
        bypass.Tone(compareScreen?"Accent":"Body");
        Append(Sky.Pair(Sky.Label("镜头质感",13,"Ink",true),bypass,32).Space(0,8,0,3));
        var glass=value.Surface;var thumbs=new List<Image>();
        var shelf=new UniformGrid{Columns=3};
        foreach(var style in Enum.GetValues<Texture>().Skip(1))
        {
            bool selected=style==glass.Style;
            var small=new Image{Height=43,Stretch=Stretch.UniformToFill};
            small.SizeChanged+=(_,_)=>small.Clip=new RectangleGeometry(new(small.RenderSize),6,6);
            thumbs.Add(small);
            var name=Sky.Label(glassNames[(int)style],11,selected?"Accent":"Body",true);
            name.HorizontalAlignment=HorizontalAlignment.Center;
            var option=Sky.Button(name.Text,()=>
                Change(EffectComponent.Texture,v=>v with{Texture=v.Surface with{Style=selected?Texture.None:style}}),"Bare");
            option.Margin=new(1.5);option.Height=75;option.Padding=new(0);option.HorizontalContentAlignment=HorizontalAlignment.Stretch;
            option.Content=new Border{CornerRadius=new(10),Padding=new(4),BorderThickness=new(1.6),BorderBrush=selected?Sky.Ink("Accent"):Brushes.Transparent,
                Child=Sky.Column(small,name.Space(0,4)),Background=Sky.Ink(selected?"Wash":"Well")};
            option.MouseEnter+=(_,_)=>
            {
                if(playing||compareScreen)return;
                hoverTexture=option;
                MonitorOptics(value with{Texture=glass with{Style=style}});
            };
            void Leave()
            {
                if(hoverTexture!=option)return;
                hoverTexture=null;MonitorOptics(null);
            }
            option.MouseLeave+=(_,_)=>Leave();
            option.Unloaded+=(_,_)=>Leave();
            shelf.Children.Add(option);
        }
        shelf.Loaded+=async (_,_)=>await EffectCards(shelf,thumbs);
        Append(shelf);
        if(glass.Style!=Texture.None)
        {
            Percent("质感强度",glass.Power,.55,x=>Change(EffectComponent.Texture,v=>v with{Texture=v.Surface with{Power=x}},"glassPower"));
            if(glass.Style==Texture.Crt)
                Percent("扫描线",glass.Lines,.5,x=>Change(EffectComponent.Texture,v=>v with{Texture=v.Surface with{Lines=x}},"glassLines"));
            ActionButton("clear","移除质感",()=>Change(EffectComponent.Texture,v=>v with{Texture=v.Surface with{Style=Texture.None}}));
        }
        if(movie.Items.Any(e=>e.IsLens)||CameraPlan.For(movie).Zooms.Length>0)
            ActionButton("layers","应用到全部运镜",()=>ApplyAllTextures(glass));
        Rule();
        Check("景深虚化",value.Depth>0,b=>Change(EffectComponent.Depth,v=>v with{Depth=b?.55:0}));
        if(value.Depth>0)
        {
            Append(Sky.Segments(["自动","手动"],value.Automatic?0:1,i=>Change(EffectComponent.Depth,v=>v with{Automatic=i==0}),29));
            if(!value.Automatic)Value("景深角度",value.Angle,-90,90,-18,x=>Change(EffectComponent.Depth,v=>v with{Angle=x},"glassAngle"),"°");
            Percent("清晰范围",value.Clear,.38,x=>Change(EffectComponent.Depth,v=>v with{Clear=x},"glassClear"));
            Percent("虚化强度",value.Depth,.55,x=>Change(EffectComponent.Depth,v=>v with{Depth=x},"glassDepth"));
        }
        Check("暗角",value.Vignette>0,b=>Change(EffectComponent.Vignette,v=>v with{Vignette=b?.3:0}));
        if(value.Vignette>0)Percent("暗角强度",value.Vignette,.3,x=>Change(EffectComponent.Vignette,v=>v with{Vignette=x},"glassShade"));
    }
    private async Task EffectCards(FrameworkElement shelf,List<Image> cells)
    {
        if(movie==null)return;
        using var stop=CancellationTokenSource.CreateLinkedTokenSource(lifetime.Token);
        void Unloaded(object sender,RoutedEventArgs e)=>stop.Cancel();
        shelf.Unloaded+=Unloaded;
        try
        {
            var film=movie;var pos=cursor;var token=stop.Token;
            await Task.Delay(60,token);
            const int w=190,h=110;
            var raw=await Task.Run(()=>Tools.ExactAsync(film,pos,w,h,token,Optics.Off),token);
            using var frame=new PixelFrame(w,h);raw.CopyTo(frame.Bytes,0);
            using var source=frame.Image();
            for(int i=0;i<cells.Count;i++)
            {
                token.ThrowIfCancellationRequested();
                cells[i].Source=Thumbnail(w,h,c=>ScreenGlass.Render(c,source,w,h,new((Texture)(i+1),.94),
                    new(w/2f,h/2f),new(),new(1,0),pos.Offset+pos.Local,1));
            }
        }
        catch(OperationCanceledException){}
        catch(Exception ex){System.Diagnostics.Debug.WriteLine(ex.Message);}
        finally{shelf.Unloaded-=Unloaded;}
    }
}
