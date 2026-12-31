using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace DogSC.Windows;

internal sealed class PresetNameCard:FloatingCard
{
    internal string? Chosen {get;private set;}
    internal PresetNameCard(Layout look,Clip input,List<ScenePreset> presets,ScenePreset? updating):base(460)
    {
        Title=updating==null?"保存场景预设":"更新场景预设";
        Topmost=false;WindowStartupLocation=WindowStartupLocation.CenterOwner;
        bool Used(string name)=>presets.Any(p=>p.Id!=updating?.Id&&p.Name.Equals(name,StringComparison.CurrentCultureIgnoreCase));
        int index=1;while(Used("场景 "+index))index++;
        var entry=new TextBox{Text=updating?.Name??"场景 "+index,FontSize=13,Height=34,Padding=new(10,1,10,1),MaxLength=64};
        var warning=Sky.Label("这个名称已存在，请换一个名称。",11,"Signal").Space(0,6);
        var steps=new StackPanel();
        void Row(string icon,string text,string tip,double pad=13)
        {
            var desc=Sky.Column(Sky.Label(text,12,"Ink",true),Sky.Label(tip,11,"Muted").Space(0,3));
            steps.Children.Add(Sky.Row(new Symbol(icon,15,"Muted"){VerticalAlignment=VerticalAlignment.Top}.Space(1,1,11),desc).Space(0,pad));
        }
        Row("layout","画布与屏幕","比例、大小、位置、裁切、样机、描边与阴影",0);
        string summary="完整画面";
        if(look.Decor.Crop is {} c&&c!=UnitRect.Full)
            summary=$"上 {c.Y*input.Height:0} · 下 {(1-c.Y-c.H)*input.Height:0} · 左 {c.X*input.Width:0} · 右 {(1-c.X-c.W)*input.Width:0} px";
        steps.Children.Add(Sky.Pair(Sky.Label("裁切",11,"Muted"),Sky.Label(summary,11,"Ink"),18).Space(0,12));
        Row("camera","摄像头","显隐、布局、形状、外观与蒙版取景");
        Row("cursor","光标与运镜","光标效果、开场与新动画默认值");
        Row("speaker","声音与背景","按键提示、打字声、点击声、运镜音效及音量");
        var cancel=Sky.Button("取消",Close,"Bare");
        var save=Sky.Button(updating==null?"保存预设":"更新预设",()=>{Chosen=entry.Text.Trim();Close();},"Primary");
        save.IsDefault=true;cancel.IsCancel=true;
        void Validate()
        {
            var text=entry.Text.Trim();bool clash=Used(text);
            warning.Visibility=clash?Visibility.Visible:Visibility.Collapsed;
            save.IsEnabled=!clash&&text.Length>0;
        }
        entry.TextChanged+=(_,_)=>Validate();Validate();
        var actions=Sky.Row(cancel,save.Space(10));actions.HorizontalAlignment=HorizontalAlignment.Right;
        Face.Child=Sky.Column(Sky.Label(Title,15,"Ink",true),Sky.Label("把这套配置留给下一次录制。",13,"Muted").Space(0,6),
            Sky.Label("预设名称",12,"Body",true).Space(0,16,0,7),entry,warning,
            new Border{Child=steps,CornerRadius=new(11),Padding=new(16)}.Paint("Well").Space(0,16,0,16),
            Sky.Hint("保留当前项目的素材、剪辑、分段声音和时间线动画。新录制默认场景可在预设菜单中单独选择。"),
            actions.Space(0,16)).Space(22,22,22,22);
        Loaded+=(_,_)=>{entry.Focus();entry.SelectAll();};
    }
}

internal sealed class PresetScopeCard:FloatingCard
{
    private readonly HashSet<int> chosen;
    private readonly int[] indices;
    private readonly Action<int[]> preview;
    private readonly TextBlock note=Sky.Hint("",11);
    private readonly TextBlock total=Sky.Label("",11,"Muted");
    private readonly Border mode=new();
    private readonly Button ok;
    private readonly List<(Border Tile,Border Icon,Symbol Check)> rows=[];
    private bool all;
    internal int[] Selected=>all?indices:indices.Where(chosen.Contains).ToArray();
    internal bool Confirmed {get;private set;}
    internal PresetScopeCard(ScenePreset preset,Movie movie,int[] selection,Action<int[]> update):base(436)
    {
        Title="应用场景预设";Topmost=false;WindowStartupLocation=WindowStartupLocation.CenterOwner;
        chosen=selection.ToHashSet();indices=Enumerable.Range(0,movie.Scenes.Length).ToArray();preview=update;
        var heading=Sky.Row(new Border{Width=34,Height=34,CornerRadius=new(8),Child=new Symbol("layers",18,"Muted")}.Paint("Well"),
            Sky.Column(Sky.Label(Title,16,"Ink",true),Sky.Label(preset.Name,12,"Muted").Space(0,3)).Space(11));
        heading.MaxWidth=358;
        var body=Sky.Column(Sky.Pair(heading,Sky.Icon("close","关闭应用范围",Close,15,26)),Sky.Label("应用范围",12,"Muted")
            .Space(0,17,0,8),mode);
        double aspect=preset.View.Aspect;
        if(Math.Abs(movie.View.Aspect-aspect)>.00001)
        {
            string ratio=MainWindow.RatioText(aspect);
            if(ratio=="自定义")ratio=$"{aspect:0.####}∶1";
            string notice=aspect==0?"全片画布将适应素材":"全片画布将调整为 "+ratio;
            body.Children.Add(Sky.Row(new Symbol("aspect",13,"Muted"),Sky.Hint(notice,11).Space(6)).Space(0,9));
        }
        body.Children.Add(note.Space(0,8,0,15));
        var list=new StackPanel();
        var recordings=movie.RecordingSources().ToLookup(r=>r.Source.Video.Path,MediaIndex.Paths);
        double t=0;
        foreach(int index in indices)
        {
            var scene=movie.Scenes[index];var file=scene.Source.Video;
            var source=recordings[file.Path].FirstOrDefault();
            string name=movie.MediaLabel(file.Path)??(source==null?Path.GetFileNameWithoutExtension(file.Path):source.Imported?source.Label:"本项目录制");
            string icon=source!=null?"display":file.IsPicture?"image":"film";
            var check=new Symbol("check",11,"Inverse");
            var box=new Border{Child=check,CornerRadius=new(4),Width=15,Height=15,BorderThickness=new(1)};
            var kind=new Border{Child=new Symbol(icon,17,"Muted"),CornerRadius=new(5),Width=31,Height=29}.Paint("InsetFill");
            var desc=Sky.Column(Sky.Label($"第 {index+1} 段 · {name}",12,"Ink",true),
                Sky.Label($"{Timecode(t)} – {Timecode(t+scene.Length)}",10,"Muted").Space(0,4));
            t+=scene.Length;
            desc.Width=239;
            var tile=new Border{Child=Sky.Pair(Sky.Row(box,kind.Space(10,0,10),desc),
                Sky.Label(Timecode(scene.Length),11,"Muted"),52),CornerRadius=new(7),BorderThickness=new(1),Padding=new(10,0,10,0)};
            var row=Sky.Button(name,()=>Toggle(index),"Bare");
            row.Content=tile;row.Height=54;row.Padding=new(0);row.HorizontalContentAlignment=HorizontalAlignment.Stretch;
            list.Children.Add(row.Space(0,1,0,5));
            rows.Add((tile,box,check));
        }
        var scroll=new ScrollViewer{Content=list,MaxHeight=296,VerticalScrollBarVisibility=ScrollBarVisibility.Auto,
            HorizontalScrollBarVisibility=ScrollBarVisibility.Disabled};
        body.Children.Add(scroll);
        var cancel=Sky.Button("取消",Close,"Bare");cancel.IsCancel=true;
        ok=Sky.Button("应用",()=>{Confirmed=true;Close();},"Primary");ok.IsDefault=true;
        body.Children.Add(Sky.Pair(total,Sky.Row(cancel,ok.Space(8)),32).Space(0,16));
        Face.Child=body.Space(20,19,20,18);
        Mode(false);
        Loaded+=(_,_)=>{if(Selected.Length>0)((FrameworkElement)list.Children[Selected[0]]).BringIntoView();};
    }
    private static string Timecode(double t)
    {
        long units=(long)Math.Round(t*100);
        return $"{units/6000}:{units/100%60:00}.{units%100:00}";
    }
    internal void Mode(bool useAll)
    {
        all=useAll;
        mode.Child=Sky.Segments(["选中片段","全部片段"],all?1:0,n=>{all=n==1;Refresh();},30);
        Refresh();
    }
    internal void Toggle(int index)
    {
        if(all){chosen.UnionWith(indices);Mode(false);}
        if(!chosen.Add(index))chosen.Remove(index);
        Refresh();
    }
    private void Refresh()
    {
        foreach(int index in indices)
        {
            var row=rows[index];bool on=all||chosen.Contains(index);
            row.Tile.BorderBrush=on?Sky.Ink("Accent"):Sky.Ink("Rule");
            row.Tile.Background=on?Sky.Ink("Wash"):Brushes.Transparent;
            row.Icon.Paint(on?"Accent":"Raised");row.Icon.BorderBrush=Sky.Ink(on?"Accent":"Rail");
            row.Check.Visibility=on?Visibility.Visible:Visibility.Hidden;
        }
        var current=Selected;int count=current.Length;
        total.Text=count==0?"请选择片段":$"已选 {count} 个片段";
        ok.IsEnabled=count>0;ok.Content=all?"应用到全部片段":$"应用到 {count} 个片段";
        note.Text=count==rows.Count?"同时应用全片按键提示和交互音效":"只更新所选片段的外观，保留全片按键提示和音效";
        preview(current);
    }
}
