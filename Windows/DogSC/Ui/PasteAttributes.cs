using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;

namespace DogSC.Windows;

[Flags] internal enum AttributeSet
{
    None=0,Canvas=1,Pointer=2,Camera=4,Motion=8,Level=16,Geometry=32,Appearance=64,Animation=128,
    Lens=256,Focus=512,Text=1024,Fade=2048,Ducking=4096
}
internal sealed class AttributeDialog:FloatingCard
{
    public AttributeSet Choice {get;private set;}
    private AttributeSet selected;
    private readonly Button apply;
    internal AttributeDialog(int count,IReadOnlyList<(AttributeSet Value,string Title)> options):base(336)
    {
        Title="粘贴属性";WindowStartupLocation=WindowStartupLocation.CenterOwner;Topmost=false;
        var panel=Sky.Column();
        var all=new List<CheckBox>();
        var toggle=Sky.Button("清空",()=>{},"Tool");
        var head=Sky.Pair(Sky.Label("粘贴属性",16,"Ink",true),toggle);
        panel.Children.Add(head);panel.Children.Add(Sky.Hint($"将勾选的属性应用到 {count} 个同类片段，保留素材、文字和时间。",12).Space(0,5,0,8));
        apply=Sky.Button("粘贴",Accept,"Primary");apply.Width=70;
        void Refresh()
        {
            selected=AttributeSet.None;
            for(int i=0;i<all.Count;i++)if(all[i].IsChecked==true)selected|=options[i].Value;
            apply.IsEnabled=selected!=AttributeSet.None;toggle.Content=all.All(b=>b.IsChecked==true)?"清空":"全选";
        }
        foreach(var option in options)
        {
            var item=Sky.Toggle(true,_=>Refresh(),option.Title);
            all.Add(item);
            var label=Sky.Button(option.Title,()=>{item.IsChecked=item.IsChecked!=true;Refresh();},"Bare");
            label.HorizontalContentAlignment=HorizontalAlignment.Left;
            panel.Children.Add(Sky.Pair(label,item));
        }
        toggle.Click+=(_,_)=>{bool state=!all.All(b=>b.IsChecked==true);foreach(var item in all)item.IsChecked=state;Refresh();};
        Refresh();
        var bottom=Sky.Row(Sky.Button("取消",Close,"Tool"),apply.Space(9));bottom.HorizontalAlignment=HorizontalAlignment.Right;
        panel.Children.Add(Sky.Rule());panel.Children.Add(bottom);
        Face.Child=panel.Space(18,15,18,16);
        PreviewKeyDown+=(_,e)=>{if(e.Key==Key.Escape){e.Handled=true;Close();}else if(e.Key==Key.Enter){e.Handled=true;Accept();}};
    }
    private void Accept(){if(apply.IsEnabled){Choice=selected;Close();}}
}

internal static class Attributes
{
    internal static Scene Apply(Scene target,Layout prior,Scene source,Layout copied,AttributeSet groups)
    {
        var v=prior;
        // Cropping belongs to the target source; pasting decoration must not reframe it.
        if(groups.HasFlag(AttributeSet.Canvas))v=v with {Background=copied.Background,Inset=copied.Inset,Decor=copied.Decor with{Crop=v.Decor.Crop}};
        if(groups.HasFlag(AttributeSet.Pointer))v=v with {Pointer=copied.Pointer,ClickRings=copied.ClickRings};
        if(groups.HasFlag(AttributeSet.Camera))v=v with {Camera=copied.Camera,Pip=copied.Pip,Mirror=copied.Mirror,
            CameraCorner=copied.CameraCorner,CameraWidth=copied.CameraWidth};
        if(groups.HasFlag(AttributeSet.Motion))v=v with{Zoom=copied.Zoom};
        return target with {Edit=target.Edit with {Volume=groups.HasFlag(AttributeSet.Level)?source.Edit.Volume:target.Edit.Volume,
            Channels=groups.HasFlag(AttributeSet.Level)?source.Edit.Channels:target.Edit.Channels,
            Style=prior==v?target.Edit.Style:SceneStyle.From(v)}};
    }
    internal static Element Apply(Element dest,Element source,AttributeSet groups)
    {
        var result=dest;
        if(groups.HasFlag(AttributeSet.Geometry))result=result with{Bounds=source.Bounds,Rotation=source.Rotation,Mirror=source.Mirror,LockAspect=source.LockAspect};
        if(groups.HasFlag(AttributeSet.Appearance))result=result with{Shape=source.Shape,Shadow=source.Shadow,Color=source.Color,Width=source.Width,
            Radius=source.Radius,Opacity=source.Opacity,BackgroundBlur=source.BackgroundBlur,BlurCamera=source.BlurCamera,Strength=source.Strength};
        if(groups.HasFlag(AttributeSet.Animation))result=result with {Transition=source.Transition};
        if(groups.HasFlag(AttributeSet.Text))result=result with{Title=source.Title with{Text=dest.Title.Text,Secondary=dest.Title.Secondary}};
        if(groups.HasFlag(AttributeSet.Level))result=result with {Audio=result.Audio with{Gain=source.Audio.Gain,Pan=source.Audio.Pan},Muted=source.Muted};
        if(groups.HasFlag(AttributeSet.Fade))result=result with {Audio=result.Audio with{FadeIn=source.Audio.FadeIn,FadeOut=source.Audio.FadeOut}};
        if(groups.HasFlag(AttributeSet.Ducking)&&dest.Kind!=ElementKind.Narration)result=result with{Audio=result.Audio with{Duck=source.Audio.Duck}};
        if(groups.HasFlag(AttributeSet.Lens))result=result with{Lens=source.Lens with {Mode=dest.Lens.Mode,X=dest.Lens.X,Y=dest.Lens.Y,
            FromPrevious=dest.Lens.FromPrevious,Threshold=dest.Lens.Threshold,Continuous=dest.Lens.Continuous}};
        if(groups.HasFlag(AttributeSet.Focus))result=result with{Lens=result.Lens with{Mode=source.Lens.Mode,X=source.Lens.X,Y=source.Lens.Y}};
        return result;
    }
}
public partial class MainWindow
{
    private Layout? clipboardView;
    private static readonly (AttributeSet Value,string Title)[] sceneGroups=[
        (AttributeSet.Canvas,"背景、布局与样机"),(AttributeSet.Pointer,"光标"),(AttributeSet.Camera,"摄像头"),
        (AttributeSet.Motion,"运镜样式与镜头效果"),(AttributeSet.Level,"音量与静音")];
    private Pick[] Applicable()
    {
        if(movie==null)return [];
        var picks=Targets;
        if(picks.Length==0&&copiedScene!=null)picks=[new(SelectKind.Scene,cursor.Index)];
        return picks.Where(p=>movie.Tracks.CanEdit(TrackOf(movie,p))&&
            (p.Kind==SelectKind.Scene&&copiedScene!=null||p.Kind==SelectKind.Caption&&copiedCaption!=null||
                copiedItem!=null&&SelectionItem(movie,p)?.Kind==copiedItem.Kind)).ToArray();
    }
    internal void PasteAttributes(AttributeSet chosen=AttributeSet.None)
    {
        if(movie==null)return;
        var group=Applicable();
        if(group.Length==0){Notify("请先复制一段，再选择同类且未锁定的目标。");return;}
        List<(AttributeSet,string)> options=[];
        if(copiedScene!=null)options.AddRange(sceneGroups);
        else if(copiedCaption!=null)options.Add((AttributeSet.Text,"字幕样式"));
        else if(copiedItem is {} item)
        {
            if(item.IsLens)options.Add((AttributeSet.Lens,"运镜样式与镜头效果"));
            else if(!item.AudioOnly)
            {
                options.Add((AttributeSet.Geometry,"大小、位置与旋转"));
                options.Add((AttributeSet.Appearance,"外观与透明度"));
                if(item.Kind==ElementKind.Title)options.Add((AttributeSet.Text,"标题样式"));
                options.Add((AttributeSet.Animation,"入场与退场"));
            }
            if(item.AudioOnly||item.Kind==ElementKind.Video)
            {
                options.Add((AttributeSet.Level,"音量与静音"));
                options.Add((AttributeSet.Fade,"淡入与淡出"));
                if(item.AudioOnly&&item.Kind!=ElementKind.Narration)options.Add((AttributeSet.Ducking,"人声避让"));
            }
        }
        if(chosen==AttributeSet.None)
        {
            Pause();
            var dialog=new AttributeDialog(group.Length,options){Owner=this};
            dialog.ShowDialog();chosen=dialog.Choice;
            if(chosen==AttributeSet.None)return;
        }
        var all=Targets.Length==0?group:Targets.ToArray();
        int[] indices=group.Select(p=>Array.IndexOf(all,p)).ToArray();
        var film=ResolveAutomatic(movie,all);
        var cues=film.Subtitles();
        foreach(int index in indices)
        {
            var target=all[index];int i=target.Index;
            if(copiedScene!=null)
            {
                var scene=Attributes.Apply(film.Scenes[i],film.StyleAt(i),copiedScene,
                    clipboardView??copiedScene.Edit.Style?.Apply(movie.View)??movie.View,chosen);
                film=film.Update(i,scene.Edit);
            }
            else if(copiedItem!=null)film=film.Set(i,Attributes.Apply(film.Items[i],copiedItem,chosen));
            else if(copiedCaption is {} line)
                cues[i]=cues[i] with{Appearance=line.Appearance??SubtitleAppearance.From(clipboardView??movie.View)};
        }
        if(copiedCaption!=null)film=film.WithSubtitles(cues);
        ApplyBatch(film,all,null,$"已粘贴属性到 {group.Length} 个片段。");
    }
}
