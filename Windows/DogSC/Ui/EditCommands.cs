using System.Windows;
using System.Windows.Controls;

namespace DogSC.Windows;

public partial class MainWindow
{
    private Button? fitTool,focusTool,bookmarkTool;
    private string BindingText(EditCommand cmd)=>ShortcutMap.Get(Prefs,cmd) is {Key:System.Windows.Input.Key.None}?"":ShortcutMap.Display(Prefs,cmd);
    private void RefreshShortcutHints()
    {
        if(modes.Count<3)return;
        void Hint(FrameworkElement? button,EditCommand action)
        {
            if(button==null)return;
            button.ToolTip=(ShortcutMap.Commands[(int)action].Label+"    "+BindingText(action)).Trim();
        }
        Hint(modes[0],EditCommand.Select);Hint(modes[1],EditCommand.Blade);Hint(modes[2],EditCommand.Hand);
        Hint(splitButton,EditCommand.Split);Hint(duplicateTool,EditCommand.Duplicate);Hint(deleteTool,EditCommand.Remove);
        Hint(magnetButton,EditCommand.Snap);Hint(fitTool,EditCommand.Fit);Hint(focusTool,EditCommand.Focus);
        Hint(StepNext,EditCommand.NextFrame);Hint(StepPrevious,EditCommand.PreviousFrame);
        Hint(PlayButton,EditCommand.Play);Hint(bookmarkTool,EditCommand.Marker);
    }
    internal void ExecuteEditor(EditCommand action)
    {
        if(movie==null||!Idle)return;
        try
        {
            switch(action)
            {
                case EditCommand.Play:if(ready)Play(this,new());break;
                case EditCommand.Focus:FullPreview();break;
                case EditCommand.PreviousFrame:Step(-1);break;
                case EditCommand.NextFrame:Step(1);break;
                case EditCommand.BackFive:Step(-5);break;
                case EditCommand.ForwardFive:Step(5);break;
                case EditCommand.PreviousCut:
                    Pause();Seek(cursor.Local>.001?cursor.Offset:movie.Start(Math.Max(0,cursor.Index-1)));break;
                case EditCommand.NextCut:Pause();Seek(cursor.Offset+Current.Length);break;
                case EditCommand.Select:SetTool(TimelineTool.Select);break;
                case EditCommand.Blade:SetTool(TimelineTool.Blade);break;
                case EditCommand.Hand:SetTool(TimelineTool.Hand);break;
                case EditCommand.Snap:Prefs.Snap=!Prefs.Snap;ConfigureTracks();break;
                case EditCommand.Fit:Rail.SetZoom(1,position);break;
                case EditCommand.Copy:CopyObject();break;
                case EditCommand.Duplicate:DuplicateObject();break;
                case EditCommand.Cut:CutObject();break;
                case EditCommand.Paste:PasteObject();break;
                case EditCommand.PasteAttributes:PasteObject(true);break;
                case EditCommand.Remove:
                    if(Selected?.Kind==ElementKind.Html&&CurrentNode is {Hidden:false} node&&node.Key!="background")
                        ChangeNode(p=>p with{Hidden=true});
                    else DeleteObject(this,new());
                    break;
                case EditCommand.Split:SplitSelected();break;
                case EditCommand.Marker:
                    int n=Array.FindIndex(movie.Markers().ToArray(),m=>Math.Abs(m.Marker.Time-position)<.5/Current.Source.Video.Fps);
                    if(n<0)AddMarker(this,new());
                    else {PickObject(new(SelectKind.Mark,n));DeleteObject(this,new());}
                    break;
                case EditCommand.ExportSelection:ExportSelection();break;
                case EditCommand.TrimBefore:
                case EditCommand.TrimAfter:
                    bool left=action==EditCommand.TrimBefore;
                    if(picked.Kind is SelectKind.Scene or SelectKind.None)
                    {if(left)TrimStart(this,new());else TrimEnd(this,new());}
                    else if(TimingOf(movie,picked) is {} s&&position>s.Start&&position<s.End)
                        EditTiming(picked,left?s with{Start=position}:s with{End=position},left?TrimMode.Left:TrimMode.Right);
                    break;
            }
        }
        catch(InvalidOperationException ex){Notify(ex.Message);}
    }
}
