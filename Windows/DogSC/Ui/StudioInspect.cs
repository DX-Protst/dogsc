using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using static DogSC.Windows.StudioKit;

namespace DogSC.Windows;

public partial class MainWindow
{
    private bool adjusting;
    private readonly HashSet<Pane> openSections=[];
    private static readonly string[] PageTitles=["画布","片段","背景","布局","样机","光标","摄像头","运镜","按键","声音","开场","字幕","叠加","按键提示","缩放","屏幕 3D","声音片段","裁剪","画面效果"];
    private Layout ViewAtHead=>movie!.StyleAt(cursor.Index);
    private Scene Current=>movie!.Scenes[cursor.Index];
    private Element? Selected=>movie==null?null:pane==Pane.Element&&picked.Kind==SelectKind.Scene?
        movie.PrimaryMotion(picked.Index):SelectionItem(movie,picked);
    private StackPanel? inlineControls;
    private void Append(FrameworkElement child)=>(inlineControls??InspectorBody).Children.Add(child);
    private void TitleLine(string text)=>Append(Sky.Label(text,13,"Ink",true).Space(0,10,0,6));
    private void Rule()=>Append(Sky.Rule(10));
    private void Help(string text)=>Append(Sky.Hint(text,12).Space(0,6,0,6));
    private void Check(string title,bool on,Action<bool> set,string? hint=null)=>Append(Sky.Option(title,on,set,hint));
    private void Value(string label,double value,double min,double max,double reset,Action<double> action,
        string unit="",int digits=0,double step=0,int width=68)=>Append(Adjust(label,value,min,max,reset,action,unit,digits,step,width));
    private void Percent(string title,double fraction,double reset,Action<double> action,double min=0,double max=1,int width=68)=>
        Value(title,fraction*100,min*100,max*100,reset*100,v=>action(v/100),"%",0,1,width);
    private void EnumChoice(string label,string[] options,int current,Action<int> action)=>Append(Selector(label,options,current,action));
    private void ActionButton(string icon,string text,Action act)=>Append(Wide(icon,text,act).Paint("Well").Space(0,5,0,4));
    private void Nav(string label,string value,string icon,Pane page)
        =>Append(Sky.LinkRow(label,value,icon,()=>Inspect(page),34));

    internal void Inspect(Pane next,bool open=true)
    {
        if(movie==null)return;
        pane=next;
        if(open&&!inspectorVisible)SetInspector(true);
        if(next is not Pane.Caption)CaptionEdit.Visibility=Visibility.Collapsed;
        RebuildInspector();Inspector.ScrollToTop();
        Sky.Reveal(InspectorBody,3);
        DrawSelection();
    }
    private void InspectBack(object sender,RoutedEventArgs e)
    {
        if(pane is Pane.Clip or Pane.Caption or Pane.Hint or Pane.Element or Pane.Zoom or Pane.Tilt or Pane.Audio)
        {
            picked=default;Rail.Choose(default);
        }
        Inspect(picked.Kind==SelectKind.Scene?Pane.Clip:Pane.Canvas);
    }
    private void Refine(Movie next,string? merge,string message="已更新设置。",double? time=null)
    {
        if(movie==null||next==movie)return;
        adjusting=merge!=null;
        try {Apply(next,time??position,merge==null?message:"",merge);}
        finally{adjusting=false;}
    }
    private void Look(Func<Layout,Layout> f,string? key=null)
    {
        if(movie==null)return;
        Refine(movie.WithStyle(cursor.Index,f(ViewAtHead)),key);
    }
    private void Global(Func<Layout,Layout> f,string? key=null)
    {
        if(movie!=null)Refine(movie with {View=f(movie.View)},key);
    }
    private void Decor(Func<Decoration,Decoration> f,string? key=null)=>Look(v=>v with{Decor=f(v.Decor)},key);
    private void Pointer(Func<PointerLook,PointerLook> f,string? key=null)=>Look(v=>v with{Pointer=f(v.Pointer)},key);
    private void CameraLook(Func<CameraStyle,CameraStyle> f,string? key=null)=>Look(v=>v with{Pip=f(v.Pip)},key);
    private void AdjustSound(Func<Mix,Mix> f,string? key=null)
    {
        if(movie!=null)Refine(movie with {Sound=f(movie.Sound)},key);
    }
    private void AdjustCut(Func<Cut,Cut> f,string? key=null)
    {
        if(movie!=null)Refine(movie.Update(cursor.Index,f(Current.Edit)),key);
    }
    private void AdjustElement(Func<Element,Element> f,string? key=null)
    {
        if(movie!=null&&picked.Kind==SelectKind.Scene&&Selected is {Kind:ElementKind.Html} primary)
        {
            if(!movie.Tracks.CanEdit(Lane.Picture))return;
            var edit=movie.Scenes[picked.Index].Edit;
            var next=f(primary);
            Refine(movie.Update(picked.Index,edit with{Motion=next,Speed=next.Speed,In=next.SourceIn,
                Out=Math.Min(86400,next.SourceIn+next.Length*next.Speed)}),key);
            return;
        }
        if(movie!=null&&Selected is {} item&&movie.Tracks.CanEdit(item.Lane))
        {
            var film=DetachAutomatic(movie,ref picked);
            Refine(film.Set(picked.Index,f(item)),key);
        }
    }
    private void RebuildInspector()
    {
        if(movie==null||adjusting)return;
        if((pane is Pane.Element or Pane.Audio or Pane.Tilt or Pane.Zoom)&&Selected==null&&picked.Kind!=SelectKind.Automatic)
            pane=Pane.Canvas;
        if(pane==Pane.Hint&&(picked.Kind!=SelectKind.Key||picked.Scene>=movie.Scenes.Length||
            picked.Index>=movie.Scenes[picked.Scene].Edit.HintBlocks.Length))pane=Pane.Canvas;
        if(pane!=Pane.Effects&&!(pane is Pane.Zoom or Pane.Tilt&&motionTab==2)&&Selected?.Kind!=ElementKind.ScreenEffect)
        {previewEffects=null;compareScreen=false;hoverTexture=null;}
        editCurrentTitle=null;
        InspectorBody.Children.Clear();InspectorTools.Children.Clear();
        if(batch.Length>1){BatchInspect();return;}
        InspectorBack.Visibility=Visible(pane!=Pane.Canvas);
        InspectorTitle.Text=PageTitles[(int)pane];
        if(pane!=Pane.Caption)CaptionEdit.Visibility=Visibility.Collapsed;
        switch(pane)
        {
            case Pane.Canvas:case Pane.Clip:CanvasPage();break;
            case Pane.Background:BackdropPage();break;
            case Pane.Frame:FramePage();break;
            case Pane.Layout:LayoutPage();break;
            case Pane.Crop:CropPage();break;
            case Pane.Effects:EffectsPage(null);break;
            case Pane.Camera:CameraPage();break;
            case Pane.Cursor:PointerPage();break;
            case Pane.Motion:MotionPage();break;
            case Pane.Keys:KeysPage();break;
            case Pane.Sound:SoundPage();break;
            case Pane.Opening:OpeningPage();break;
            case Pane.Caption:CaptionStylePage();break;
            case Pane.Hint:HintPage();break;
            case Pane.Zoom:case Pane.Tilt:LensPage();break;
            case Pane.Element:case Pane.Audio:ElementPage();break;
        }
        RefreshSelection();
    }
    private void Scope()
    {
        var badge=new Border{CornerRadius=new CornerRadius(6),Padding=new Thickness(7,4,7,4),
            Child=Sky.Label($"第 {cursor.Index+1} 段",11,"FocusInk",true)}.Paint("Wash");
        var duration=Sky.Label($"{Stamp(cursor.Offset)} – {Stamp(cursor.Offset+Current.Length)}",11,"Muted",true).Space(7);
        var choice=Sky.Button(Current.Edit.Style==null?"继承全片":"独立外观",()=>{},"Bare");
        choice.Content=Sky.Row(Sky.Label((string)choice.Content,11,"Body",true),new Symbol("chevronDown",11,"Muted").Space(6));
        choice.Click+=(_,_)=>Options(choice,[
            new("继承全片",()=>AdjustCut(c=>c with {Style=null,PresetId=null}),"layers",Selected:Current.Edit.Style==null),
            new("独立外观",()=>AdjustCut(c=>c with {Style=SceneStyle.From(ViewAtHead)}),"scene",Selected:Current.Edit.Style!=null),
            new("应用到全片…",ApplyToAll,"refresh")],236);
        Append(Sky.Pair(Sky.Row(badge,duration),choice,30).Space(0,1,0,9));
    }
    private void ApplyToAll()
    {
        if(movie==null)return;
        if(MessageBox.Show(this,"把当前段的画面样式应用到全片？其他段的独立外观将被覆盖，可撤销。","DogSC",
            MessageBoxButton.OKCancel,MessageBoxImage.Question)!=MessageBoxResult.OK)return;
        Apply(movie with {View=ViewAtHead,Scenes=movie.Scenes.Select(s=>s with {Edit=s.Edit with {Style=null,PresetId=null}}).ToArray()},position,"已应用到全片。");
    }
    private void Expand(string label,string value,string icon,Pane section,Action controls)
    {
        bool expanded=openSections.Contains(section);
        var button=Sky.LinkRow(label,value,icon,()=>
        {
            if(!openSections.Remove(section))openSections.Add(section);
            RebuildInspector();
        },34);
        if(expanded)
        {
            var line=(DockPanel)button.Content;
            var end=(StackPanel)line.Children[0];
            ((Symbol)end.Children[1]).Kind="chevronDown";
            ((TextBlock)((StackPanel)line.Children[1]).Children[1]).Tone("Accent");
        }
        Append(button);
        if(expanded)controls();
    }
    private void CanvasPage()
    {
        var v=ViewAtHead;
        Scope();
        if(pane==Pane.Clip)
        {
            ClipControls();Rule();
        }
        Nav("背景",BackdropNames[(int)v.Decor.Kind],"layers",Pane.Background);
        Expand("布局",$"边距 {v.Inset*1080:0} · 圆角 {v.Decor.Radius:0}","layout",Pane.Layout,LayoutPage);
        Nav("样机",FrameNames[(int)v.Decor.Frame],"display",Pane.Frame);
        Rule();
        Nav("光标",!v.Pointer.Visible?"已隐藏":$"{PointerArt.Spec(v.Pointer.Style).Name} · {v.Pointer.Size:0.##} 倍","cursor",Pane.Cursor);
        if(movie!.HasCamera)Nav("摄像头",v.Camera?$"{v.CameraWidth:P0}":"已隐藏","camera",Pane.Camera);
        int zoom=movie.Items.Count(i=>i.Kind==ElementKind.Zoom)+movie.Scenes.Select((s,i)=>Motions(movie,i).Length).Sum();
        int tilt=movie.Items.Count(i=>i.Kind==ElementKind.Tilt);
        Nav("运镜",$"缩放 {zoom} 处"+(tilt>0?$" · 3D {tilt} 处":""),"zoom",Pane.Motion);
        Rule();
        Append(Sky.Label("全片",12,"Muted",true).Space(0,0,0,5));
        Nav("画面效果",EffectSummary(v.Effects),"sliders",Pane.Effects);
        Expand("按键",movie.View.Hints.Visible?"已显示":"已隐藏","keyboard",Pane.Keys,KeysPage);
        Expand("声音",movie.Sound.Mute?"静音":"音效与响度","speaker",Pane.Sound,SoundPage);
        Expand("开场",movie.View.Opening.Enabled?$"{movie.View.Opening.Duration:0.##} 秒":"未启用","opening",Pane.Opening,OpeningPage);
    }
    private void ClipControls()
    {
        var source=Current.Source.Video;
        var title=Sky.Label(Path.GetFileName(source.Path),13,"Ink",true);title.ToolTip=source.Path;
        Append(title);Help($"{source.Width} × {source.Height}    {source.Fps} fps    {Current.Length:0.00} 秒");
        if(Current.Edit.FreezeAt.HasValue||source.IsPicture)
            Value("停留",Current.Length,.05,60,Current.Edit.FreezeAt==null?5:2,v=>
                AdjustCut(c=>c with {Out=c.In+c.Speed*v},"still"),"s",2);
        else
        {
            Value("片段速度",Current.Edit.Speed,.25,4,1,v=>SetSpeed(v,"speed"),"×",2,.05);
            if(Current.Source.HasSound)Percent("片段音量",Current.Edit.Volume,1,v=>AdjustCut(c=>c with{Volume=v},"volume"),0,2);
        }
        Append(Tiles(4,[
            Sky.Button("前移",()=>MoveScene(new Button{Tag="-1"},new()),"Tool"),
            Sky.Button("后移",()=>MoveScene(new Button{Tag="1"},new()),"Tool"),
            Sky.Button("复制",()=>Duplicate(this,new()),"Tool"),
            Sky.Button("删除",()=>DeleteClip(this,new()),"Tool").Tone("Signal")]));
        Nav("裁剪",ViewAtHead.Decor.Crop==null?"完整画面":"自定义","crop",Pane.Crop);
    }
}
