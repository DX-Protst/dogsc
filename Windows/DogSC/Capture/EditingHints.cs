using System.Runtime.InteropServices;
using System.Windows.Automation;

namespace DogSC.Windows;

internal enum HintState { Off,Ready,Active,Protected,Unknown }

/// Observe accessibility notifications for an editable control in the selected foreground window.
/// Neither text, selection, clipboard, ordinary key codes nor the identity of an app are recorded.
/// User opt-in is required. A missing focus or password classification always suppresses hints.
internal sealed class EditingHints
{
    private readonly CaptureTarget target;
    private readonly Func<double> clock;
    private readonly List<HintBeat> beats=[];
    private volatile bool active=true;
    private AutomationElement? edit;
    private nint foreground;
    private HintKind? pressed;
    private double lastGroup=-1,lastFocus=-1;
    private volatile HintState state=HintState.Unknown;
    public HintState State=>state;
    public EditingHints(CaptureTarget target,Func<double> clock){this.target=target;this.clock=clock;}
    public async Task ObserveAsync(CancellationToken ct)
    {
        try
        {
            while(!ct.IsCancellationRequested)
            {
                await Task.Delay(24,ct).ConfigureAwait(false);
                var hwnd=GetForegroundWindow();
                if(hwnd!=foreground || clock()-lastFocus>.18)
                {
                    lastFocus=clock();
                    UpdateFocus(hwnd);
                }
                if(state is HintState.Protected or HintState.Unknown){pressed=null;continue;}
                if(clock()-lastGroup>.42)state=HintState.Ready;
                var action=Shortcut();
                if(action!=null&&action!=pressed&&IsSameFocus(false))Append(action.Value);
                pressed=action;
            }
        }
        catch(OperationCanceledException) when(ct.IsCancellationRequested){}
        catch(Exception){state=HintState.Unknown;}
        finally{active=false;Detach();}
    }
    public HintBeat[] Finish()
    {
        active=false;
        lock(beats)return beats.OrderBy(b=>b.Time).ToArray();
    }
    private void UpdateFocus(nint hwnd)
    {
        try
        {
            if(hwnd==0 || !target.OwnsFocus(hwnd)){Block(false);return;}
            var focused=AutomationElement.FocusedElement;
            if(focused==null||!Scope(focused,hwnd)){Block(false);return;}
            if(focused.Current.IsPassword){Block(true);return;}
            if(foreground==hwnd && edit!=null && Automation.Compare(edit,focused))return;
            Detach();
            foreground=hwnd;
            state=HintState.Ready;
            var type=focused.Current.ControlType;
            if(type!=ControlType.Edit&&type!=ControlType.Document)return;
            if(!focused.TryGetCurrentPattern(ValuePattern.Pattern,out var pattern)||((ValuePattern)pattern).Current.IsReadOnly)return;
            edit=focused;
            Automation.AddAutomationEventHandler(TextPattern.TextChangedEvent,focused,TreeScope.Element,Changed);
        }
        catch(Exception){Block(false);}
    }
    private bool Scope(AutomationElement element,nint window)
    {
        GetWindowThreadProcessId(window,out uint pid);
        if(pid!=element.Current.ProcessId||pid==Environment.ProcessId)return false;
        var r=element.Current.BoundingRectangle;
        if(r.IsEmpty)return false;
        var bounds=target.CurrentBounds();
        if(!r.IntersectsWith(new System.Windows.Rect(bounds.Left,bounds.Top,bounds.Width,bounds.Height)))return false;
        if(!target.IsWindow)return true;
        var parent=element;
        for(int i=0;parent!=null&&i<24;i++)
        {
            int handle=parent.Current.NativeWindowHandle;
            if(handle!=0)return GetAncestor(handle,2)==window;
            parent=TreeWalker.ControlViewWalker.GetParent(parent);
        }
        return false;
    }
    private void Block(bool password){Detach();state=password?HintState.Protected:HintState.Unknown;foreground=0;}
    private void Detach()
    {
        if(edit==null)return;
        var old=edit;edit=null;
        try{Automation.RemoveAutomationEventHandler(TextPattern.TextChangedEvent,old,Changed);}
        catch(Exception){ }
    }
    private bool IsSameFocus(bool typing)
    {
        try
        {
            if(!active||foreground==0||GetForegroundWindow()!=foreground)return false;
            var current=AutomationElement.FocusedElement;
            if(current==null||current.Current.IsPassword||!Scope(current,foreground))return false;
            return !typing || (edit!=null&&Automation.Compare(edit,current));
        }
        catch(Exception){return false;}
    }
    private void Changed(object sender,AutomationEventArgs args)
    {
        if(!active||Down(0x11)||Down(0x12)||!IsSameFocus(true))return;
        Append(HintKind.Typing);
    }
    private void Append(HintKind kind)
    {
        lock(beats)
        {
            double t=clock();
            if(!active || beats.Count>=InputTrack.MaxHints || t-lastGroup<.018)return;
            lastGroup=t;beats.Add(new(t,kind));state=HintState.Active;
        }
    }
    private static bool Down(int control)=>GetAsyncKeyState(control)<0;
    private static HintKind? Shortcut()
    {
        if(!Down(0x11) || Down(0x12)||Down(0x5B)||Down(0x5C))return null;
        if(Down('Z'))return Down(0x10)?HintKind.Redo:HintKind.Undo;
        if(Down(0x10))return null;
        if(Down('C'))return HintKind.Copy;
        if(Down('V'))return HintKind.Paste;
        if(Down('X'))return HintKind.Cut;
        if(Down('A'))return HintKind.SelectAll;
        if(Down('F'))return HintKind.Find;
        if(Down('S'))return HintKind.Save;
        if(Down('Y'))return HintKind.Redo;
        return null;
    }
    [DllImport("user32.dll")] private static extern short GetAsyncKeyState(int key);
    [DllImport("user32.dll")] private static extern nint GetForegroundWindow();
    [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(nint hwnd,out uint pid);
    [DllImport("user32.dll")] private static extern nint GetAncestor(nint h,int flags);
}
