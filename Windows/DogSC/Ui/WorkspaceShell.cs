using Microsoft.Win32;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Threading;

namespace DogSC.Windows;

public partial class MainWindow
{
    private HomeWindow? home;
    private ReviewWindow? review;
    private CameraStudio? studio;
    private bool returnToRecorder, exiting, selecting;
    private bool Interactive=>Application.Current is App;
    internal Window ActiveOwner=>Application.Current.Windows.OfType<Window>().FirstOrDefault(w=>w.IsActive)??this;
    internal bool EditorVisible=>IsVisible && movie!=null;
    internal string? LatestProject=>projectPath??Prefs.Recents.FirstOrDefault(File.Exists);
    internal RecorderIsland Island=>bar??=new RecorderIsland(this);

    internal async void StartShell(string[] args)
    {
        new WindowInteropHelper(this).EnsureHandle();
        _=RefreshDevicesAsync();
        if(args is [string file] && File.Exists(file))
        {
            await LoadVideoAsync(file);
            if(movie!=null)return;
        }
        if(Prefs.SeenIntro && !HasDrafts && !Keyboard.Modifiers.HasFlag(ModifierKeys.Shift))ShowRecorder();
        else Home();
    }
    internal void Home(bool replay=false)
    {
        EndLesson(false);
        bar?.Retreat();
        if(home==null)
        {
            home=new HomeWindow(this);
            home.Closed+=(_,_)=>home=null;
        }
        home.RefreshPage();
        home.Show();
        home.Activate();
        if(replay || !Prefs.SeenIntro)
        {
            Prefs.SeenIntro=true;Prefs.Save();
            if(Sky.Motion)new Introduction(home).Show();
        }
    }
    internal void ShowRecorder()
    {
        EndLesson(false);
        if(selecting)return;
        if(review!=null){review.Activate();return;}
        if(studio!=null){studio.Activate();return;}
        if(!Idle){if(bar!=null){bar.Show();bar.Activate();}return;}
        home?.Hide();
        Island.ShowStandby();
    }
    internal void ToggleRecorder()
    {
        if(bar?.IsVisible==true && Idle)LeaveBar();else ShowRecorder();
    }
    internal void LeaveBar()
    {
        if(!Idle)return;
        bar?.Retreat();
        if(!EditorVisible)Home();else Activate();
    }

    internal void ResumeOrOpen()
    {
        if(EditorVisible){LeaveBar();return;}
        if(movie!=null){EnterEditor();return;}
        if(LatestProject is {} file)OpenFromShell(file);else PickFromShell();
    }

    internal void PickFromShell()
    {
        if(!Idle)return;
        var picker=new OpenFileDialog{Title="打开项目或视频",Filter=OpenFiles};
        if(picker.ShowDialog(ActiveOwner)==true)OpenFromShell(picker.FileName);
    }
    internal async void OpenFromShell(string file)
    {
        if(!Idle)return;
        if(projectPath!=null && file.Equals(projectPath,StringComparison.OrdinalIgnoreCase)){EnterEditor();return;}
        Pause();
        home?.Opening(true);
        try{await LoadVideoAsync(file);}
        finally{home?.Opening(false);}
    }
    private void EnterEditor()
    {
        if(!Interactive)return;
        if(!IsVisible)
        {
            returnToRecorder=bar?.IsVisible==true||home?.IsVisible!=true;
            home?.Hide();
            bar?.Retreat();
            if(!IsLoaded)WindowState=WindowState.Maximized;
            Show();
            Sky.Reveal((FrameworkElement)Content,0);
        }
        if(WindowState==WindowState.Minimized)WindowState=WindowState.Normal;
        Activate();
        OfferLesson();
    }
    private async Task LeaveEditorAsync()
    {
        if(!Idle)return;
        Pause();
        if(Dirty && !await ConfirmReplaceAsync())return;
        if(Dirty)
        {
            ClearDraft();movie=saved;undo.Clear();redo.Clear();
            if(movie!=null)RefreshMovie(position,true);
            else {ClosePlayers();projectPath=null;ResetStudio();RefreshState();}
        }
        EndLesson(false);Hide();
        if(returnToRecorder)ShowRecorder();else Home();
    }
    internal void Quit()
    {
        exiting=true;
        Close();
    }
    private void ShutdownShell()
    {
        EndLesson(false);
        exiting=true;
        bar?.Finish();bar=null;
        home?.Finish();home=null;
        review?.Finish();review=null;
        studio?.Close();studio=null;
        Prefs.Save();
    }
    internal void ChangeTheme()
    {
        Prefs.Dark=!Prefs.Dark;
        Sky.SetTheme(Prefs.Dark);
        Prefs.Save();
        bar?.RefreshFace();
        home?.RefreshPage();
        Rail.InvalidateVisual();
    }
    internal void Settings(Window owner,int page=0)
    {
        if(!Idle)return;
        EndLesson(false);
        Pause();
        var prefs=new SettingsWindow(this,page){Owner=owner};
        if(owner==this && IsVisible)Workspace.Opacity=.64;
        try{prefs.ShowDialog();}
        finally{Workspace.Opacity=1;Prefs.Save();bar?.RefreshFace();}
        LoadModel();ApplyTheme();RefreshShortcutHints();
        if(drawer==DrawerPage.Assistant)RebuildShelf();
        if(prefs.Replay)Home(true);
    }
    internal void SelectAndRecord()
    {
        if(!Idle||selecting)return;
        Pause();
        if(Prefs.Mode==SourceMode.Camera){OpenCamera();return;}
        if(Prefs.Mode==SourceMode.Device)
        {
            Island.ChooseDevice(name=>
            {
                Prefs.Mobile=name;Prefs.Save();
                target=new(default,Camera:name);
                StartCapture(this,new());
            });
            return;
        }
        selecting=true;
        var mode=Prefs.Mode;
        Island.Retreat();
        try
        {
            var selector=new TargetPicker(mode);
            if(selector.ShowDialog()==true && selector.Selection is {} selected)
            {
                target=selected;
                StartCapture(this,new());
            }
            else Island.ShowStandby();
        }
        catch(Exception ex){Island.ShowStandby();Problem(ex);}
        finally{selecting=false;}
    }
    internal async void OpenCamera()
    {
        if(!Idle)return;
        if(studio!=null){studio.Activate();return;}
        Prefs.Mode=SourceMode.Camera;
        home?.Hide();
        Island.Retreat();
        if(Cameras.Length==0)await RefreshDevicesAsync();
        studio=new CameraStudio(this);
        studio.Closed+=(_,_)=>{studio=null;if(Idle&&!exiting)ShowRecorder();};
        studio.Show();
    }
    internal void RecordCamera()
    {
        target=new(default,Camera:Prefs.Camera);
        StartCapture(this,new());
    }
    internal void ShowAbout(Window owner)
    {
        About(owner,new());
    }
}
