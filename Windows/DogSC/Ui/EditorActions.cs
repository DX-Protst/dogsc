using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;

namespace DogSC.Windows;

public partial class MainWindow
{
    private string? mergeKey;
    private long lastEdit;
    private bool scrollUpdating;
    private static string Stamp(double seconds) => TimeSpan.FromSeconds(Math.Max(0,seconds))
        .ToString(seconds>=3600 ? @"hh\:mm\:ss\.ff" : @"mm\:ss\.ff");

    private void SetupTimeline()
    {
        Rail.SeekRequested+=t=>{ if (!Idle || movie==null) return; Pause(); Seek(t); };
        Rail.RangeChanged+=()=>
        {
            RangeTools.Visibility=Visible(Rail.Range!=null);
            TrimTools.Visibility=Visible(Rail.Range==null);
            if(Rail.Range is { } r) Notify($"选区   {Stamp(r.Start)}  –  {Stamp(r.End)}    ·    {r.Length:0.00} 秒    ·    D 删除，Esc 取消");
        };
        Rail.ScrollChanged+=()=>
        {
            scrollUpdating=true;
            TimelineScroll.Visibility=Visibility.Collapsed;
            TimelineScroll.Maximum=Math.Max(0,(movie?.Length??0)-Rail.ViewDuration);
            TimelineScroll.ViewportSize=Rail.ViewDuration;
            TimelineScroll.SmallChange=Rail.ViewDuration*.07;
            TimelineScroll.LargeChange=Rail.ViewDuration*.8;
            TimelineScroll.Value=Rail.ViewStart;
            SyncTimeZoom();
            scrollUpdating=false;
        };
        Rail.BookmarkRequested+=t=>{Pause();Seek(t);AddMarker(this,new());};
        Rail.CaptionRequested+=t=>{Pause();Seek(t);ShowPage(DrawerPage.Subtitles);NewCaption(this,new());};
    }

    private void TimelineScrollChanged(object sender,RoutedPropertyChangedEventArgs<double> e)
    {
        if(!scrollUpdating && Idle) Rail.ScrollTo(e.NewValue);
    }

    private void ZoomTimeline(object sender,RoutedEventArgs e)
    {
        var tag=(string)((Button)sender).Tag;
        Rail.SetZoom(tag=="reset" ? 1 : Rail.Zoom*(tag=="in" ? 2 : .5),position);
    }

    private void RefreshMovie(double at,bool reset)
    {
        if(movie==null)return;
        updating=true;
        try
        {
            Runtime.Text=Stamp(movie.Length);
            position=Math.Clamp(at,0,movie.Length);
            cursor=movie.Locate(position);
            ClearSuggestions();
            Rail.Update(movie,reset);
            RefreshState();
            SyncPanels();
            ScheduleMixPreview();
            Seek(position,true);
            StartPeaks();
            if(!adjusting)PrimeClips();
        }
        finally {updating=false;}
    }

    internal void Apply(Movie next,double at,string message,string? merge=null)
    {
        if(movie==null || movie==next)return;
        Pause();
        if (merge==null || mergeKey!=merge || Environment.TickCount64-lastEdit>700)
        {
            undo.Add((movie,position));
            if(undo.Count>80)undo.RemoveAt(0);
        }
        mergeKey=merge;lastEdit=Environment.TickCount64;
        redo.Clear();
        movie=next;
        RefreshMovie(at,false);
        if(message.Length>0)Notify(message);
    }

    private void Change(Func<Movie,Movie> modify,double at,string message)
    {
        if(!Idle || movie==null) return;
        try {Apply(modify(movie),at,message);}
        catch(InvalidOperationException ex){Notify(ex.Message);}
    }

    private void Undo(object sender,RoutedEventArgs e) => History(undo,redo,"已撤销上一步");
    private void Redo(object sender,RoutedEventArgs e) => History(redo,undo,"已重做上一步");
    private void History(List<(Movie Film,double At)> from, List<(Movie Film,double At)> to,string text)
    {
        if(!Idle || movie==null || from.Count==0)return;
        Pause();
        mergeKey=null;
        to.Add((movie,position));
        (movie,double at)=from[^1];
        picked=default;pane=Pane.Canvas;Rail.Choose(default);
        from.RemoveAt(from.Count-1);
        RefreshMovie(at,false);
        Notify(text);
    }

    internal void SplitClip(object sender,RoutedEventArgs e) =>
        Change(m=>m.Split(position),position,"已在播放头分割。现在可以删除、移动或变速。");

    internal void DeleteClip(object sender,RoutedEventArgs e)
    {
        if(Rail.Range is { } r) Change(m=>m.Remove([r]),r.Start,"已剪掉选区");
        else Change(m=>m.Delete(cursor.Index),cursor.Offset,"已删除片段");
    }

    private void CancelSelection(object sender,RoutedEventArgs e){Rail.ClearSelection();Notify("已取消选择");}
    private void KeepSelection(object sender,RoutedEventArgs e)
    {
        if (Rail.Range is { } r) Change(m=>m.Keep([r]),0,"已保留所选范围。Ctrl + Z 可恢复。");
    }

    private void TrimStart(object sender,RoutedEventArgs e)
        => Change(m=>m.Remove([new(cursor.Offset,position)]),cursor.Offset,"已修剪当前片段左侧");

    private void TrimEnd(object sender,RoutedEventArgs e)
        => Change(m=>m.Remove([new(position,cursor.Offset+m.Scenes[cursor.Index].Length)]),
            Math.Max(cursor.Offset,position-.02),"已修剪当前片段右侧");

    private void MoveScene(object sender,RoutedEventArgs e)
    {
        if(movie==null)return;
        int to=cursor.Index+int.Parse((string)((Button)sender).Tag);
        var changed=movie.Move(cursor.Index,to);
        if(changed!=movie) Apply(changed,changed.Start(to),"已调整顺序");
    }

    private void Duplicate(object sender,RoutedEventArgs e)
    {
        if (movie==null)return;
        Change(m=>m.Duplicate(cursor.Index),cursor.Offset+movie.Scenes[cursor.Index].Length,"已复制当前片段");
    }

    private void RecordMore(object sender,RoutedEventArgs e){Pause();ToggleRecorder();}
    private void AddMarker(object sender,RoutedEventArgs e)
    {
        if (movie==null)return;
        var edit=movie.Scenes[cursor.Index].Edit;
        var at=Math.Min(edit.Out-1e-6,cursor.Source);
        var marks=edit.Markers.Append(new Marker(at,$"标记 {movie.Markers().Count()+1}")).OrderBy(m=>m.Time).ToArray();
        Apply(movie.Update(cursor.Index,edit with {Markers=marks}),position,"已添加标记");
    }

    private void HandleKey(object sender,KeyEventArgs e)
    {
        if(voiceBusy)
        {
            if(e.Key is Key.Space or Key.Enter&&voiceRecording!=null)_=FinishVoiceAsync(true);
            e.Handled=true;return;
        }
        if (e.Key==Key.Escape && CancelButton.Visibility==Visibility.Visible) { CancelAction(sender,e); e.Handled=true; return; }
        if (!Idle || Keyboard.FocusedElement is TextBoxBase or ComboBox or ComboBoxItem) return;
        if(previewOnly&&e.Key is Key.Escape or Key.F){FullPreview();e.Handled=true;return;}
        if(e.Key==Key.Escape&&audition!=null){CloseAssetPreview();e.Handled=true;return;}
        if(Keyboard.Modifiers==ModifierKeys.None&&e.Key is Key.I or Key.O&&(hoverAsset??audition)!=null)
        {SourceEdge(e.Key==Key.O);e.Handled=true;return;}
        if(HtmlKey(e)||SelectionKey(e))return;
        switch(Keyboard.Modifiers,e.Key)
        {
            case (ModifierKeys.None,Key.F):FullPreview();break;
            case (ModifierKeys.None,Key.A):SetTool(TimelineTool.Select);break;
            case (ModifierKeys.None,Key.B):SetTool(TimelineTool.Blade);break;
            case (ModifierKeys.None,Key.H):SetTool(TimelineTool.Hand);break;
            case (ModifierKeys.None,Key.N):Prefs.Snap=!Prefs.Snap;ConfigureTracks();break;
            case (ModifierKeys.None,Key.Tab):ToggleWide();break;
            case (ModifierKeys.Control,Key.F):showSearch=true;ShowPage(DrawerPage.Media);break;
            case (ModifierKeys.Control,Key.K):QuickAsk();break;
            case (ModifierKeys.Control,Key.OemComma):Settings(this);break;
            case (ModifierKeys.Control|ModifierKeys.Alt,Key.I):ImportProject();break;
            case (ModifierKeys.Control,Key.O):OpenVideo(this,e);break;
            case (ModifierKeys.Control,Key.I):ImportAssets();break;
            case (ModifierKeys.Control,Key.S):SaveProject(this,e);break;
            case (ModifierKeys.Shift|ModifierKeys.Control,Key.S):SaveProjectAs(this,e);break;
            case (ModifierKeys.Control,Key.E):ExportVideo(this,e);break;
            case (ModifierKeys.Control,Key.Z):Undo(this,e);break;
            case (ModifierKeys.Control,Key.Y):Redo(this,e);break;
            case (ModifierKeys.None,Key.Escape):CancelSelection(this,e);break;
            case (ModifierKeys.None,Key.Space) when ready && !e.IsRepeat:Play(this,e);break;
            case (ModifierKeys.None,Key.Left):PreviousFrame(this,e);break;
            case (ModifierKeys.None,Key.Right):NextFrame(this,e);break;
            case (ModifierKeys.None,Key.Home):Pause();Seek(0);break;
            case (ModifierKeys.None,Key.End) when movie!=null:Pause();Seek(movie.Length);break;
            case (ModifierKeys.None,Key.S) when !e.IsRepeat:SplitClip(this,e);break;
            case (ModifierKeys.None,Key.Q) when !e.IsRepeat:TrimStart(this,e);break;
            case (ModifierKeys.None,Key.W) when !e.IsRepeat:TrimEnd(this,e);break;
            case (ModifierKeys.None,Key.M) when !e.IsRepeat:AddMarker(this,e);break;
            case (ModifierKeys.None,Key.D or Key.Delete) when !e.IsRepeat:DeleteObject(this,e);break;
            default:return;
        }
        e.Handled=true;
    }
}
