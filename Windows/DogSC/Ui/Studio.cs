using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using static DogSC.Windows.StudioKit;

namespace DogSC.Windows;

internal enum DrawerPage { None,Media,Titles,Subtitles,Music,Assistant }
internal enum Pane { Canvas,Clip,Background,Layout,Frame,Cursor,Camera,Motion,Keys,Sound,Opening,Caption,Element,Hint,Zoom,Tilt,Audio,Crop,Effects }
internal enum SelectKind { None,Scene,Element,Caption,Key,Automatic,Camera,Mark }
internal readonly record struct Pick(SelectKind Kind,int Index=0,int Scene=0);

public partial class MainWindow
{
    private DrawerPage drawer;
    private Pane pane;
    private Pick picked;
    private bool inspectorVisible=true;
    private readonly Dictionary<DrawerPage,Button> navigation=[];
    private readonly DispatcherTimer toastDelay=new(){Interval=TimeSpan.FromSeconds(3.6)};
    private static readonly string[] ShelfNames=["","素材","标题","字幕","配乐","助手"];
    private static readonly string[] ShelfSymbols=["","mediaLibrary","text","subtitle","waveform","sparkle"];
    private FlyCard? floating;
    private bool previewOnly;
    internal int ZoomCount=>plan.Count;
    private string ProjectName=>movie is {Name.Length:>0}?movie.Name:Path.GetFileNameWithoutExtension(projectPath??movie?.Scenes[0].Source.Video.Path??"DogSC");

    private void SetupStudio()
    {
        toastDelay.Tick+=(_,_)=>{toastDelay.Stop();Toast.Visibility=Visibility.Collapsed;};
        foreach(var page in Enum.GetValues<DrawerPage>().Skip(1))
        {
            int n=(int)page;
            var label=Sky.Label(ShelfNames[n],10,null,true);label.HorizontalAlignment=HorizontalAlignment.Center;
            var icon=new Symbol(ShelfSymbols[n],21).Space(0,0,0,3);
            var b=Sky.Button(ShelfNames[n],()=>TogglePage(page),"Bare");
            b.Content=Sky.Column(icon,label);b.Width=46;b.Height=54;b.Margin=new Thickness(0,0,0,7);
            b.ToolTip=ShelfNames[n]+(page==DrawerPage.Assistant?"    Ctrl + K":"");
            var tick=new Border{Width=3,Height=19,CornerRadius=new(2),HorizontalAlignment=HorizontalAlignment.Left,
                VerticalAlignment=VerticalAlignment.Center,Margin=new Thickness(3,0,0,7),Visibility=Visibility.Collapsed}.Paint("Accent");
            b.Tag=tick;
            Tabs.Children.Add(new Grid{Children={b,tick}});
            navigation.Add(page,b);
        }
        StateChanged+=(_,_)=>AdaptChrome();
        SizeChanged+=(_,_)=>AdaptChrome();
        Bench.SizeChanged+=(_,_)=>ArrangeTabs();
        Loaded+=(_,_)=>{AdaptChrome();ArrangeTabs();};
        SetupMonitor();SetupSourceViewer();SetupCanvasInput();
        SetupTrackButtons();RefreshShortcutHints();SetupShelf();
        UpdateTabs();
        UpdatePlayButton();
    }

    private void ArrangeTabs()
    {
        double step=Math.Clamp((Bench.ActualHeight-93)/5,32,61);
        foreach(var b in navigation.Values)
        {
            b.Height=step-Math.Min(7,step*.075);
            b.Margin=new(0,0,0,step-b.Height);
            var content=(StackPanel)b.Content;
            content.Children[1].Visibility=Visible(step>=42);
            ((Symbol)content.Children[0]).Margin=new Thickness(0,0,0,step>=42?3:0);
        }
    }
    private void AdaptChrome()
    {
        if(!IsLoaded)return;
        bool max=WindowState==WindowState.Maximized;
        MaximizeSymbol.Kind=max?"duplicate":"shape";
        FrameRoot.Margin=new Thickness(max&&!previewOnly?7:0);
        Filename.MaxWidth=Math.Clamp(ActualWidth-770,86,385);
        if(ProjectRename.IsVisible)ResizeProjectField();
        ExportHint.Visibility=Visible(ActualWidth>985);
        SceneName.Visibility=Visible(ActualWidth>915);
        FolderButton.Visibility=Visible(ActualWidth>878);
        Drawer.Width=ActualWidth>=1250?328:ActualWidth>=1040?303:278;
        Details.Width=ActualWidth>=1170?316:289;
        TrackSpace.MaxHeight=Math.Max(164,ActualHeight-340);
        if(!previewOnly&&TrackSpace.Height.Value>TrackSpace.MaxHeight)
            TrackSpace.Height=new(Math.Max(158,ActualHeight*.32));
        RefreshMonitorLayout();
        UpdateToolSpacing();
    }
    private void WindowCommand(object sender,RoutedEventArgs e)
    {
        switch((string)((Button)sender).Tag)
        {
            case "min":WindowState=WindowState.Minimized;break;
            case "max":WindowState=WindowState==WindowState.Maximized?WindowState.Normal:WindowState.Maximized;break;
            default:Close();break;
        }
    }
    private void EditorTheme(object sender,RoutedEventArgs e)
    {
        ChangeTheme();ApplyTheme();
    }
    private void ApplyTheme()
    {
        Sun.Kind=Prefs.Dark?"moon":"sun";
        Scrub.InvalidateVisual();Rail.InvalidateVisual();
        UpdateTabs();UpdatePlayButton();UpdateToolSpacing();RebuildInspector();
    }
    private void EditorSettings(object sender,RoutedEventArgs e)=>Settings(this);
    private void ToggleInspector(object sender,RoutedEventArgs e)=>SetInspector(!inspectorVisible);
    private void SetInspector(bool show)
    {
        inspectorVisible=show;
        Details.Visibility=Visible(show&&!previewOnly);
        ShowInspector.Visibility=Visible(!show&&!previewOnly);
        if(show&&!previewOnly)
        {
            if(ActualWidth<965&&drawer!=DrawerPage.None)ShowPage(DrawerPage.None);
            Sky.Reveal(Details,0);
        }
    }
    private void TogglePage(DrawerPage page)=>ShowPage(drawer==page?DrawerPage.None:page);
    private void CloseDrawer(object sender,RoutedEventArgs e)=>ShowPage(DrawerPage.None);
    internal void ShowPage(DrawerPage page)
    {
        if(page!=DrawerPage.None&&movie==null)return;
        if(page!=drawer){CloseAssetPreview();LeaveShelf();}
        bool previous=drawer!=DrawerPage.None;
        drawer=page;
        Drawer.Visibility=Visible(page!=DrawerPage.None&&!previewOnly);
        if(page!=DrawerPage.None&&ActualWidth<965&&inspectorVisible)SetInspector(false);
        UpdateTabs();
        if(page==DrawerPage.None)return;
        RebuildShelf();ShelfScroll.ScrollToTop();
        Sky.Reveal(previous?ShelfScroll:Drawer,previous?3:0);
        if(page==DrawerPage.Subtitles)Inspect(Pane.Caption,false);
    }
    private void UpdateTabs()
    {
        foreach(var (page,b) in navigation)
        {
            bool chosen=drawer==page;
            b.Tone(chosen?"FocusInk":"Body");
            if(chosen)b.Paint("Wash");else b.Background=Brushes.Transparent;
            ((Border)b.Tag).Visibility=Visible(chosen);
        }
    }
    private void RebuildShelf()
    {
        if(movie==null||drawer==DrawerPage.None)return;
        ShelfTitle.Text=ShelfNames[(int)drawer];
        Shelf.Children.Clear();ShelfTools.Children.Clear();
        ShelfBar.Child=null;ShelfFilter.Children.Clear();
        ShelfBar.Visibility=ShelfFilter.Visibility=Visible(drawer==DrawerPage.Media);
        ShelfScroll.Padding=drawer==DrawerPage.Media?new Thickness(0,5,0,12):new Thickness(13,12,13,12);
        TextPanel.Visibility=Visible(drawer==DrawerPage.Subtitles);
        AssistPanel.Visibility=Visible(drawer==DrawerPage.Assistant&&Prefs.Assistant==AssistantKind.Local&&offlinePanel);
        switch(drawer)
        {
            case DrawerPage.Media:MediaShelf();break;
            case DrawerPage.Titles:TitleShelf();break;
            case DrawerPage.Subtitles:
                ShelfTools.Children.Add(Sky.Icon("sliders","全部字幕的样式",AllCaptionStyles,16,28));
                break;
            case DrawerPage.Music:MusicShelf();break;
            case DrawerPage.Assistant:AssistantShelf();break;
        }
    }

    private void ResetStudio()
    {
        ResetAssistant();
        ForgetMany();
        picked=default;pane=Pane.Canvas;
        assets.Clear();inProgress.Clear();ResetShelf();
        SpeechOptions.Visibility=Visibility.Collapsed;
        ShowPage(DrawerPage.None);
        SetInspector(true);
        toastDelay.Stop();Toast.Visibility=Visibility.Collapsed;
        viewRate=listenVolume=1;loop=false;
        UpdateMonitor();
    }

    private void NotifyStudio(string message,string? file)
    {
        Status.Text=message.ReplaceLineEndings("  ");Status.ToolTip=message;
        resultPath=file;Reveal.Visibility=Visible(file!=null);
        if(!Interactive||!IsVisible||string.IsNullOrEmpty(message)||message.StartsWith("已打开"))return;
        toastDelay.Stop();
        toastDelay.Interval=TimeSpan.FromSeconds(file!=null?7:Math.Clamp(message.Length/14d,2.2,6));
        Toast.Visibility=Visibility.Visible;Sky.Reveal(Toast,5);
        toastDelay.Start();
    }

    private FlyCard MenuAt(FrameworkElement anchor,double width=268,bool above=false)
    {
        floating?.Close();
        var panel=new FlyCard(anchor,width,above);
        panel.Closed+=(_,_)=>{if(floating==panel)floating=null;};
        floating=panel;
        return panel;
    }
    private static void Choices(StackPanel stack,FlyCard panel,IEnumerable<OptionRow> options)
    {
        foreach(var row in options)
        {
            if(row.Title==""){stack.Children.Add(Sky.Rule(5));continue;}
            var button=Sky.Button(row.Title,()=>{panel.Close();row.Handler();},"Bare");
            button.IsEnabled=row.Enabled;
            button.Height=32;button.HorizontalContentAlignment=HorizontalAlignment.Stretch;
            var name=Sky.Label(row.Title,13,row.Selected?"Accent":"Ink",true);name.Margin=new Thickness(5,0,6,0);
            var icon=new Symbol(row.Selected?"check":row.Icon,16,row.Selected?"Accent":"Muted");
            var text=new DockPanel();
            text.Children.Add(icon);text.Children.Add(name);
            button.Content=Sky.Pair(text,Sky.Label(row.Hint,11,"Muted"),30);
            stack.Children.Add(button);
        }
    }
    private void Options(FrameworkElement anchor,IEnumerable<OptionRow> items,double width=268,bool above=false,string title="")
    {
        var panel=MenuAt(anchor,width,above);
        panel.Page(title,s=>Choices(s,panel,items));
        panel.Present();
    }
    private void Prompt(FrameworkElement anchor,string title,string content,Action<string> apply,string button="保存",int limit=120)
    {
        var panel=MenuAt(anchor,316);
        var field=new TextBox{Text=content,MaxLength=limit};
        void Confirm()
        {
            if(string.IsNullOrWhiteSpace(field.Text))return;
            panel.Close();apply(field.Text.Trim());
        }
        panel.Page(title,s=>
        {
            s.Children.Add(field);
            s.Children.Add(Sky.Pair(Sky.Button("取消",panel.Close,"Bare"),Sky.Button(button,Confirm,"Primary")).Space(0,10));
        });
        panel.PreviewKeyDown+=(_,e)=>{if(e.Key==Key.Enter){e.Handled=true;Confirm();}};
        panel.Present();
        field.Focus();field.SelectAll();
    }
    private void RenameMovie(object sender,RoutedEventArgs e)
    {
        if(movie==null)return;
        ProjectPicker.Visibility=RenameButton.Visibility=Visibility.Collapsed;
        ProjectRename.Visibility=Visibility.Visible;
        ProjectRename.Text=ProjectName;ResizeProjectField();
        ProjectRename.Focus();ProjectRename.SelectAll();
    }
    private void RevealMovie(object sender,RoutedEventArgs e)
    {
        if(movie==null)return;
        var restore=resultPath;
        resultPath=projectPath??movie.Scenes[0].Source.Video.Path;
        ShowResult(this,e);
        resultPath=restore;
    }
    private void ProjectsMenu(object sender,RoutedEventArgs e)
    {
        var rows=new List<OptionRow>
        {
            new("打开项目…",()=>OpenVideo(this,new()),"folder","Ctrl + O"),
            new("保存",()=>SaveProject(this,new()),"download","Ctrl + S",Enabled:movie!=null),
            new("另存为…",()=>SaveProjectAs(this,new()),"duplicate","Ctrl + Shift + S",Enabled:movie!=null),
            new("导入录屏项目…",ImportProject,"folderAdd","Ctrl + Alt + I",Enabled:movie!=null),
            new("打开导出文件夹",OpenExportFolder,"folder",Enabled:movie!=null),
            new("导出选区",ExportSelection,"arrowUpRight",BindingText(EditCommand.ExportSelection),Enabled:SelectionScope!=null),
            new("删除当前项目…",()=>TrashProject(this,new()),"trash",Enabled:projectPath!=null),
            new("打开示例项目",OpenExample,"film"),
            new("返回欢迎页",()=>{Pause();Home();},"dogSmall"),
        };
        if(HasDrafts)rows.Add(new("恢复未保存的剪辑…",()=>RecoveryMenu(ProjectPicker),"clock"));
        if(Prefs.Recents.Any(File.Exists))
        {
            rows.Add(new("",()=>{}));
            foreach(string path in Prefs.Recents.Where(File.Exists).Take(12))
                rows.Add(new(Path.GetFileNameWithoutExtension(path),()=>OpenFromShell(path),"projects",Selected:path==projectPath));
        }
        Options((FrameworkElement)sender,rows,304,title:"项目");
    }
    private void CaptionMenu(object sender,RoutedEventArgs e)
    {
        Options((FrameworkElement)sender,[
            new("用 AI 生成字幕",()=>{SpeechOptions.Visibility=Visible(SpeechOptions.Visibility!=Visibility.Visible);},"sparkle"),
            new("导入 SRT…",()=>ImportCaptions(this,new()),"folder"),
            new("导出 SRT…",()=>SaveCaptions(this,new()),"download",Enabled:captions.Length>0),
            new("全部字幕的样式",AllCaptionStyles,"sliders"),
            new("清空字幕",()=>{if(movie!=null&&MayReplaceCaptions())ReplaceCues([],"已清空字幕。");},"trash",Enabled:captions.Length>0)
        ],244);
    }
}
