using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Forms = System.Windows.Forms;
using Drawing = System.Drawing;
using static DogSC.Windows.Fixtures;

namespace DogSC.Windows;

internal static class UiChecks
{
    internal static async Task<MainWindow> OpenEditor()
    {
        var editor=new MainWindow
        {
            ShowInTaskbar=false,ShowActivated=false,Left=-20000,Top=-20000,
            WindowStartupLocation=WindowStartupLocation.Manual
        };
        editor.Show();
        await WaitFor(()=>editor.DevicesReady, "device enumeration");
        return editor;
    }

    internal static IEnumerable<T> Children<T>(DependencyObject root) where T:DependencyObject
    {
        for(int i=0;i<VisualTreeHelper.GetChildrenCount(root);i++)
        {
            var item=VisualTreeHelper.GetChild(root,i);
            if(item is T typed)yield return typed;
            foreach(var child in Children<T>(item))yield return child;
        }
    }
    internal static T Named<T>(FrameworkElement root,string name) where T:FrameworkElement
    {
        root.UpdateLayout();
        return Children<T>(root).FirstOrDefault(b=>System.Windows.Automation.AutomationProperties.GetName(b)==name)
            ??throw new Exception($"Missing {typeof(T).Name} · {name}");
    }
    internal static void Click(ButtonBase target)
    {
        if (!target.IsEnabled) throw new Exception("Disabled control: "+target.Name);
        target.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
    }

    internal static async Task WaitFor(Func<bool> test,string message)
    {
        for(int i=0;i<400;i++)
        {
            if(test())return;
            await Task.Delay(50);
        }
        throw new TimeoutException("UI timeout: "+message);
    }

    public static async Task RecordingAsync(string folder)
    {
        var editor=await OpenEditor();
        if(!editor.RegisterShortcut())
        {
            editor.ReleaseShortcut();
            editor.Close();
            Console.WriteLine("SKIP interactive recording: hotkey in use");
            return;
        }
        using var target=new Forms.Form
        {
            Text="DogSC · synthetic recording",ClientSize=new Drawing.Size(640,360),
            BackColor=Drawing.Color.RoyalBlue,ShowInTaskbar=false,FormBorderStyle=Forms.FormBorderStyle.FixedToolWindow
        };
        target.Show();
        target.Refresh();
        editor.SetRecordingFolder(folder);
        editor.UseWindow(new CaptureTarget(new Drawing.Rectangle(Drawing.Point.Empty,target.ClientSize),target.Handle),
            "Synthetic");
        editor.Prefs.SystemSound=editor.Prefs.Mic=editor.Prefs.Cam=false;
        editor.Prefs.ShowPointer=editor.Prefs.CollectPointer=false;
        editor.Prefs.Codec=FormatKind.H264;editor.Prefs.Countdown=0;
        editor.Prefs.Mode=SourceMode.Window;
        editor.TestReview=true;
        var request=editor.ReadInputs();
        Check(request.Target.Window==target.Handle && request.Target.IsWindow && !request.Target.Cursor &&
            !request.TrackClicks && request is {SystemId:null,MicrophoneId:null,CameraName:null},
            "UNSAFE test target: no capture started");
        editor.RecordSelected();
        await WaitFor(()=>editor.IsCapturing || editor.IsIdle,"start");
        Check(editor.IsCapturing,editor.Status.Text);
        await Task.Delay(500);
        Click(editor.MarkMain);
        await Task.Delay(360);
        Click(editor.PauseMain);
        await WaitFor(()=>editor.IsPaused||editor.IsIdle,"pause");
        Check(editor.IsPaused,editor.Status.Text);
        target.BackColor=Drawing.Color.Red;
        target.Refresh();
        await Task.Delay(700);
        target.BackColor=Drawing.Color.ForestGreen;
        target.Refresh();
        Click(editor.PauseMain);
        await WaitFor(()=>editor.IsCapturing||editor.IsIdle,"resume");
        Check(editor.IsCapturing,editor.Status.Text);
        await Task.Delay(850);
        Click(editor.StopMain);
        await WaitFor(()=>editor.IsIdle,"stop");
        target.Close();
        var review=editor.LastReview??throw new Exception("no review");
        review.SeekTo(.45);
        Check(Math.Abs(review.Position-.45)<.01 && editor.Document==null,"review position");
        Click(review.Edit);
        await WaitFor(()=>editor.Document!=null,"enter editor");
        Check(editor.Document?.Scenes.Length==2 && editor.Document.Markers().Count()==1 &&
            File.Exists(editor.ActiveProjectPath),editor.Status.Text);
        var movie=await ProjectFile.OpenAsync(editor.ActiveProjectPath!,MediaTools.Find());
        Check(movie.Scenes.Length==2 && movie.Markers().Count()==1,"automatic session project");
        string manifest=editor.ActiveProjectPath!,directory=Path.GetDirectoryName(manifest)!;
        Check(RecordingTrash.Target(manifest,movie,editor.Prefs)==directory,"own recording folder");
        Check(RecordingTrash.Target(manifest,movie,new Preferences())==manifest,"foreign project never owns folder");
        await File.WriteAllTextAsync(Path.Combine(directory,"unrelated.txt"),"belongs to user");
        Check(RecordingTrash.Target(manifest,movie,editor.Prefs)==manifest,"do not remove unrelated files");
        for(int i=0;i<2;i++)
        {
            var frames=await FF("-i",movie.Scenes[i].Source.Video.Path,"-vf","scale=1:1","-pix_fmt","rgb24","-f","rawvideo","pipe:1");
            Check(frames.Length>30 && Enumerable.Range(0,frames.Length/3).All(n=>frames[3*n+(i==0 ? 2 : 1)]>frames[3*n]+40),
                "wrong window captured or paused frames leaked into the take");
        }
        editor.Close();
        Console.WriteLine("PASS live recorder controls on dedicated HWND only: start, mark, pause, resume, stop, reopen. No pause frames.");
    }

    public static async Task EditorAsync(string output,string folder)
    {
        Directory.CreateDirectory(output);
        var editor=await OpenEditor();
        if(editor.RegisterShortcut())
        {
            editor.ReleaseShortcut();
            Check(editor.RegisterShortcut(),"stop shortcut was not released");
            editor.ReleaseShortcut();
            Console.WriteLine("PASS Ctrl+Shift+F9 registration and release");
        }
        else editor.ReleaseShortcut();
        await CheckShell(editor,output);
        var file=Path.Combine(folder,"试录.mp4");
        await FF("-f","lavfi","-i","testsrc2=d=5:r=30:s=640x360","-c:v","libx264",file);
        await Clip.SaveClicksAsync(file,[new(.5,.15,.14),new(2,.6,.5),new(4,.83,.78)]);
        await editor.LoadVideoAsync(file);
        await WaitFor(()=>editor.Transport.IsEnabled,"video ready");
        Check(editor.ExportButton.IsEnabled && editor.ZoomCount==3,editor.Status.Text);
        Click(editor.PlayButton);
        await Task.Delay(600);
        Check(editor.Player.Position.TotalSeconds>.05,"video did not advance");
        Click(editor.PlayButton);
        editor.Seek(1.5);
        editor.SplitClip(editor,new());
        Check(editor.Document!.Scenes.Length==2,"S split");
        editor.DeleteClip(editor,new());
        Check(editor.Document.Scenes.Length==1 && editor.Document.Length==1.5,"D delete");
        Click(editor.UndoButton);
        Click(editor.UndoButton);
        Check(editor.Document.Scenes.Length==1 && editor.Document.Length==5,"undo split/delete");
        Click(editor.RedoButton);
        Check(editor.Document.Scenes.Length==2,"redo");
        Click(editor.UndoButton);
        Check(ShortcutMap.Match(editor.Prefs,new(Key.F))==EditCommand.Fit&&
            ShortcutMap.Match(editor.Prefs,new(Key.F,ModifierKeys.Control|ModifierKeys.Shift))==EditCommand.Focus&&
            ShortcutMap.Match(editor.Prefs,new(Key.X,ModifierKeys.Alt))==EditCommand.ExportSelection,"editor map");
        Check(ShortcutMap.Assign(editor.Prefs,EditCommand.Split,new(Key.A))?.Contains("选择")==true&&
            ShortcutMap.Assign(editor.Prefs,EditCommand.Split,new(Key.O,ModifierKeys.Control))!=null&&
            ShortcutMap.Get(editor.Prefs,EditCommand.Split)==new Shortcut(Key.S),"hotkey conflicts");
        Check(ShortcutMap.Assign(editor.Prefs,EditCommand.Split,new(Key.J))==null&&ShortcutMap.Match(editor.Prefs,new(Key.J))==EditCommand.Split&&
            ShortcutMap.Match(editor.Prefs,new(Key.S))==null,"custom hotkey");
        editor.Prefs.KeysForEdit.Clear();
        var keys=new SettingsWindow(editor,3){Left=-20000,Top=-20000,ShowActivated=false,WindowStartupLocation=WindowStartupLocation.Manual};
        keys.Show();await Task.Delay(240);SaveLayout(keys,Path.Combine(output,"shortcuts.png"),2);keys.Close();
        var both=editor.Document.Split(1.5).Add(new(ElementKind.Title,2,3,UnitRect.Full));
        editor.Apply(both,.1,"test");
        editor.PickObject(new(SelectKind.Scene,1),2);
        editor.ExecuteEditor(EditCommand.Copy);
        editor.PickObject(new(SelectKind.Scene,0),.4);
        editor.ToggleTrackLock(Lane.Title);
        editor.ExecuteEditor(EditCommand.Cut);
        Check(editor.Document.Scenes.Length==2&&editor.Rail.FocusedPick==new Pick(SelectKind.Scene,0)&&
            editor.Status.Text.Contains("锁定"),"reject linked edit without changing selection");
        editor.ToggleTrackLock(Lane.Title);
        editor.Seek(0);
        editor.ExecuteEditor(EditCommand.Paste);
        Check(editor.Document.Length==8.5&&editor.Document.Scenes[0].Edit.In==1.5,"rejected cut keeps prior clipboard");
        Click(editor.UndoButton);Click(editor.UndoButton);
        Check(editor.Document.Scenes.Length==1&&editor.Document.Length==5&&editor.Document.Items.Length==0,"undo ignores locks");
        Console.WriteLine("PASS key overrides, collision checks, protected ripple, clipboard and undo");
        editor.Seek(2.1);
        await Task.Delay(250);
        SaveLayout(editor,Path.Combine(output,"edit.png"));
        string project=Path.Combine(folder,"示例.dogscwin");
        var projectSource=await CaptureTests.CheckMux(Directory.CreateDirectory(Path.Combine(folder,"editor-fixture")).FullName);
        var demo=Movie.From(projectSource.Media).WithSubtitles([new(.12,1.4,"录制并剪辑教程"),new(1.5,2.95,"校对字幕，再导出")]);
        var film=demo.Append(Scene.Full(new Footage(await MediaTools.Find().ProbeAsync(file),[])));
        await ProjectFile.SaveAsync(film,project);
        await editor.LoadVideoAsync(project);
        await WaitFor(()=>editor.Transport.IsEnabled,"project ready");
        editor.Seek(.75);
        await Task.Delay(300);
        SaveLayout(editor,Path.Combine(output,"Canvas.png"));
        foreach (var tab in Enum.GetValues<DrawerPage>().Skip(1))
        {
            editor.ShowPage(tab);
            await Task.Delay(120);
            SaveLayout(editor,Path.Combine(output,tab+".png"));
        }
        editor.ShowPage(DrawerPage.None);
        var export=new OutputDialog(film,new ExportOptions()) { Left=-20000, Top=-20000,
            WindowStartupLocation=WindowStartupLocation.Manual,ShowActivated=false };
        export.Show();
        await Task.Delay(550);
        SaveLayout(export,Path.Combine(output,"export.png"));
        export.Close();
        var composite=CompositionTests.Decorate(await MediaTools.Find().ProbeAsync(file),projectSource.Media.Camera).Freeze(2.65,.42);
        string composedPath=Path.Combine(folder,"画面.dogscwin");
        await ProjectFile.SaveAsync(composite,composedPath);
        await editor.LoadVideoAsync(composedPath);
        await WaitFor(()=>editor.Transport.IsEnabled,"composite ready");
        int exact=editor.ExactFrameCount;
        editor.Seek(25/30d);
        await WaitFor(()=>editor.ExactFrameCount>exact,"paused frame exact");
        Check(editor.Composed.Visibility==Visibility.Visible&&editor.Composed.Source!=null,"composite preview missing");
        SaveLayout(editor,Path.Combine(output,"composite.png"));
        var rendered=(BitmapSource)editor.Composed.Source!;
        var pixels=new byte[rendered.PixelWidth*rendered.PixelHeight*4];
        rendered.CopyPixels(pixels,rendered.PixelWidth*4,0);
        int colorful=0;
        for(int i=0;i<pixels.Length;i+=4)if(pixels[i+1]>165&&pixels[i+2]<100)colorful++;
        Check(colorful>pixels.Length/150,"missing content in preview");
        editor.Seek(2.5);
        Click(editor.PlayButton);
        await WaitFor(()=>editor.VirtualFrame,"enter freeze");
        await WaitFor(()=>!editor.VirtualFrame&&editor.Player.Position.TotalSeconds>2.7,"resume after freeze");
        Click(editor.PlayButton);
        Check(!editor.VirtualFrame&&editor.Player.Position.TotalSeconds>2.7,"play through freeze");
        await editor.LoadVideoAsync(project);
        await WaitFor(()=>editor.Transport.IsEnabled,"editor reload");
        editor.Width=920;
        editor.Height=630;
        await Task.Delay(120);
        SaveLayout(editor,Path.Combine(output,"compact.png"));
        editor.Seek(2.65);
        Click(editor.PlayButton);
        await WaitFor(()=>editor.Transport.IsEnabled&&editor.Player.Source?.LocalPath==file&&editor.Player.Position.TotalSeconds>.1,
            "resume after changing media");
        Click(editor.PlayButton);
        Check(editor.Player.Source.LocalPath==file && editor.Player.Position.TotalSeconds>.1,
            "preview did not cross a source boundary");
        editor.Width=1460;editor.Height=946;
        await BatchTests.RunAsync(editor,folder,output);
        editor.Close();
        Console.WriteLine("PASS WPF editing: startup, multi-source playback, split/delete, undo/redo, project reopen, inspectors and export settings");
    }

    internal static async Task ExampleAsync(string root,string preview)
    {
        Directory.CreateDirectory(preview);
        var path=await StudioExample.CreateAsync(Path.GetFullPath(root),MediaTools.Find(),default);
        var editor=await OpenEditor();
        await editor.LoadVideoAsync(path);
        await WaitFor(()=>editor.Transport.IsEnabled,"demo project");
        int exact=editor.ExactFrameCount;
        editor.Seek(.17);
        await WaitFor(()=>editor.ExactFrameCount>exact,"demo preview");
        await Task.Delay(950);
        SaveLayout(editor,Path.Combine(preview,"overview.png"));
        for(int index=0;index<7;index++)
        {
            var card=editor.ShowLesson(index)!;await Task.Delay(115);
            if(index==0||index==4)SaveLayout(card,Path.Combine(preview,$"lesson-{index}.png"));
            Check(editor.LessonLight.FocusBox.Width>8,"teaching anchor "+index);
        }
        editor.EndLesson(true);
        var remove=new TrashPrompt(StudioExample.Name,false,false){Left=-20000,Top=-20000,ShowActivated=false,WindowStartupLocation=WindowStartupLocation.Manual};
        remove.Show();SaveLayout(remove,Path.Combine(preview,"trash.png"));remove.Close();
        var preferences=editor.OutputPreferences()!;
        await Task.Delay(230);
        SaveLayout(preferences,Path.Combine(preview,"prepare.png"));
        preferences.Close();
        var film=editor.Document!;
        editor.PickObject(new(SelectKind.Scene,1));
        editor.Rail.SetSelection(new(1.8,7.2));
        Check(editor.SelectionScope==new ExportScope(1,2),"selection range");
        var dialog=new OutputDialog(film,new(),editor.SelectionScope,Path.GetFullPath(root),film.Name)
            {Left=-20000,Top=-20000,WindowStartupLocation=WindowStartupLocation.Manual,ShowActivated=false};
        dialog.Show();await Task.Delay(650);
        SaveLayout(dialog,Path.Combine(preview,"output.png"));
        dialog.Close();
        editor.PickObject(default);
        foreach(var pane in new[]{Pane.Background,Pane.Layout,Pane.Frame,Pane.Cursor,Pane.Camera,Pane.Motion,
            Pane.Keys,Pane.Sound,Pane.Opening,Pane.Crop,Pane.Canvas})
        {
            editor.Inspect(pane);
            await Task.Delay(150);
            SaveLayout(editor,Path.Combine(preview,"panel-"+pane+".png"));
        }
        foreach(var page in Enum.GetValues<DrawerPage>().Skip(1))
        {
            editor.ShowPage(page);
            await Task.Delay(200);
            SaveLayout(editor,Path.Combine(preview,"sample-"+page+".png"));
        }
        editor.Close();
        Console.WriteLine("PASS demo creation, editable project, preview and all inspector pages");
    }

    internal static async Task ShellAsync(string output)
    {
        await EngineTests.Dialog(Directory.CreateDirectory(output).FullName);
        Directory.CreateDirectory(output);
        var editor=await OpenEditor();
        await CheckShell(editor,output);
        editor.Close();
    }
    private static async Task CheckShell(MainWindow editor,string output)
    {
        Check(new Typeface(Sky.Family,FontStyles.Normal,FontWeights.Normal,FontStretches.Normal).TryGetGlyphTypeface(out var font)
            &&font.FamilyNames.Values.Any(s=>s.Contains("PuHuiTi")),"packaged UI font");
        foreach(var (name,ink) in InkPaths.Icons)
        {
            foreach(string path in new[]{ink.Face,ink.Accent,ink.Outline})
                if(path.Length>0)try{Geometry.Parse(path);}catch(Exception ex){throw new Exception("bad vector "+name,ex);}
        }
        Sky.Reduce=true;
        void Away(Window w)
        {
            w.Left=w.Top=-20000;
            w.WindowStartupLocation=WindowStartupLocation.Manual;
            w.ShowActivated=false;w.ShowInTaskbar=false;
            w.Show();w.UpdateLayout();
        }
        var home=new HomeWindow(editor);
        Away(home);
        SaveLayout(home,Path.Combine(output,"home.png"));
        home.Finish();
        var island=editor.Island;
        Away(island);
        void Dimensions(double w,double h,string label)
        {
            // A native top-level window occupies an integer number of physical pixels.
            var dpi=VisualTreeHelper.GetDpi(island);
            double x=island.Face.ActualWidth,y=island.Face.ActualHeight;
            Check(Math.Abs(x-w)*dpi.DpiScaleX<=.501&&Math.Abs(y-h)*dpi.DpiScaleY<=.501,
                $"{label} size {x}×{y} at {dpi.DpiScaleX}×");
        }
        for(int i=0;i<5;i++)
        {
            island.UpdateLayout();
            Dimensions(358,56,"setup");
            SaveLayout(island,Path.Combine(output,$"capture-{i}.png"),2);
            island.Roll(1);
        }
        Check(editor.Prefs.Mode==SourceMode.Display&&island.ModeName=="屏幕","source order");
        island.Roll(-1);
        Check(island.ModeName=="相机","previous wheel position");
        island.Roll(1);
        island.Options();
        SaveLayout(island.Panel!,Path.Combine(output,"capture-options.png"),2);
        island.Panel!.Close();
        island.Roll(1);
        island.Options();
        var card=island.Panel!;
        SaveLayout(card,Path.Combine(output,"window-options.png"),2);
        Click(Named<Button>(card,"文件与画质"));
        Click(Named<Button>(card,"画质"));
        SaveLayout(card,Path.Combine(output,"capture-quality.png"),2);
        var compact=Named<CheckBox>(card,"窗口录制节省空间");
        compact.IsChecked=true;Click(compact);
        Check(editor.Prefs.CaptureQuality(true)==23&&editor.Prefs.CaptureQuality(false)==18,"HEVC scope");
        Children<RadioButton>(card).First(x=>x.Content as string=="H.264").IsChecked=true;
        Check(!compact.IsVisible&&editor.Prefs.CaptureQuality(true)==18,"H.264 scope");
        Click(Named<Button>(card,"最高 1080p"));
        Check(editor.Prefs.MaxHeight==1080,"select resolution limit");
        editor.Prefs.Codec=FormatKind.Hevc;editor.Prefs.MaxHeight=0;editor.Prefs.CompactWindow=false;
        island.Panel!.Close();island.Roll(-1);
        island.ShowLive(false);
        island.Display(TimeSpan.FromSeconds(10),null,false,false);
        island.UpdateLayout();
        Dimensions(300,48,"live");
        SaveLayout(island,Path.Combine(output,"live.png"),2);
        Click(island.TimerButton);
        island.UpdateLayout();
        Dimensions(162,40,"mini");
        SaveLayout(island,Path.Combine(output,"mini.png"),2);
        Click(island.TimerButton);
        island.Hide();
        island.Standby();
        Sky.SetTheme(true);
        island.Show();
        SaveLayout(island,Path.Combine(output,"capture-night.png"),2);
        island.Retreat();
        Sky.SetTheme(false);
        var settings=new SettingsWindow(editor);
        Away(settings);
        SaveLayout(settings,Path.Combine(output,"defaults.png"),2);
        Click(Named<Button>(settings,"录制"));
        SaveLayout(settings,Path.Combine(output,"recording-settings.png"),2);
        settings.Close();
        var bounds=new Drawing.Rectangle(-1600,0,1600,900);
        var region=new Drawing.Rectangle(-1400,100,640,360);
        var next=AreaSelector.Drag(bounds,region,new(-760,280),new(-600,280),AreaSelector.Grip.Right,16d/9);
        Check(next.Top+next.Height/2==280 && next.Width==800 && next.Left==-1400,"ratio edge anchor");
        Check(AreaSelector.Move(next,bounds,3000,-1000).Right==0,"bounded movement");
        Console.WriteLine($"PASS {InkPaths.Icons.Count} vector symbols, home, five sources, 358/300/162 island, theme, preferences, constrained region");
        Sky.Reduce=false;
        await Task.Yield();
    }

    public static void SaveLayout(FrameworkElement window,string path,int scale=1)
    {
        window.UpdateLayout();
        var root=window is Window w?(FrameworkElement)w.Content:window;
        var margin=window is FloatingCard ? new Thickness(0):root.Margin;
        var offset=VisualTreeHelper.GetOffset(root);
        var view=new Rect(offset.X,offset.Y,root.ActualWidth,root.ActualHeight);
        var box=new Rect(0,0,view.Width+margin.Left+margin.Right,view.Height+margin.Top+margin.Bottom);
        var target=new RenderTargetBitmap((int)Math.Ceiling(box.Width*scale),(int)Math.Ceiling(box.Height*scale),96*scale,96*scale,PixelFormats.Pbgra32);
        var drawing=new DrawingVisual();
        using(var dc=drawing.RenderOpen())
        {
            dc.DrawRectangle(window is Window frame&&window is not FloatingCard?frame.Background:Sky.Ink("Page"),null,box);
            var brush=new VisualBrush(root){ViewboxUnits=BrushMappingMode.Absolute,Viewbox=view,Stretch=Stretch.Fill};
            dc.DrawRectangle(brush,null,new Rect(margin.Left,margin.Top,view.Width,view.Height));
        }
        target.Render(drawing);
        var png=new PngBitmapEncoder();
        png.Frames.Add(BitmapFrame.Create(target));
        using var file=File.Create(path);
        png.Save(file);
    }
}
