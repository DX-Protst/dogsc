using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;

namespace DogSC.Windows;

public partial class MainWindow
{
    private sealed class CaptionItem(int index,Subtitle cue):INotifyPropertyChanged
    {
        public int Index=>index;
        public string Time {get;private set;}=Stamp(cue.Start);
        public string Text {get;private set;}=CaptionText.Lines(cue.Text).primary;
        public event PropertyChangedEventHandler? PropertyChanged;
        public void Set(string text,double? time=null)
        {
            if(Text!=text){Text=text;PropertyChanged?.Invoke(this,new(nameof(Text)));}
            if(time!=null&&Time!=Stamp(time.Value))
            {Time=Stamp(time.Value);PropertyChanged?.Invoke(this,new(nameof(Time)));}
        }
    }
    private readonly ObservableCollection<CaptionItem> captionRows=[];
    private Movie? captionPreview;
    private TextBox? cueFocus;
    private bool updatingLines;
    private sealed record LineDraft(Movie Source,int Index,Subtitle Original,Subtitle Updated);
    private LineDraft? typing;
    internal Movie? CaptionPreview=>captionPreview;

    private void SyncCaptions()
    {
        if(movie==null)return;
        updatingLines=true;
        try
        {
            if(typing!=null&&typing.Source!=movie){typing=null;captionPreview=null;}
            var lines=movie.Subtitles();
            while(captionRows.Count>lines.Length)captionRows.RemoveAt(captionRows.Count-1);
            for(int i=0;i<lines.Length;i++)
            {
                if(i>=captionRows.Count)captionRows.Add(new(i,lines[i]));
                else if(i>=captions.Length||captions[i]!=lines[i])
                    captionRows[i].Set(CaptionText.Lines(lines[i].Text).primary,lines[i].Start);
            }
            captions=lines;
            NoCaptions.Visibility=Visible(captions.Length==0);
            bool locked=!movie.Tracks.CanEdit(Lane.Caption);
            CueAdd.IsEnabled=!locked;
            CaptionList.IsEnabled=!locked;
            CaptionEdit.IsEnabled=!locked;
            SyncCueFields();
        }
        finally{updatingLines=false;}
    }
    private void SyncCueFields()
    {
        if(movie==null)return;
        bool previous=updatingLines;
        updatingLines=true;
        try
        {
            bool valid=picked.Kind==SelectKind.Caption&&picked.Index>=0&&picked.Index<captions.Length&&batch.Length<=1;
            int index=valid?picked.Index:-1;
            if(index!=editingCue)CueTimes.Visibility=Visibility.Collapsed;
            editingCue=index;
            CaptionList.SelectedIndex=index;
            CaptionEdit.Visibility=Visible(valid&&pane==Pane.Caption);
            if(!valid)return;
            var cue=typing is {} draft&&draft.Index==index?draft.Updated:captions[index];
            var (main,second)=CaptionText.Lines(cue.Text);
            PutText(CueText,main);
            PutText(SecondText,second);
            CueSecondary.Visibility=Visible((cue.Appearance?.Apply(movie.View)??movie.View).Caption.Secondary);
            CueStamp.Content=$"{Stamp(cue.Start)} – {Stamp(cue.End)}";
            PutText(CueStart,Subtitles.Stamp(cue.Start));
            PutText(CueEnd,Subtitles.Stamp(cue.End));
        }
        finally{updatingLines=previous;}
    }
    private static void PutText(TextBox box,string value)
    {
        if(box.Text==value)return;
        box.SetCurrentValue(TextBox.TextProperty,value);
        if(!box.IsKeyboardFocused){box.IsUndoEnabled=false;box.IsUndoEnabled=true;}
    }
    private void EditCue(int index,Subtitle cue)
    {
        ForgetMany();
        picked=new(SelectKind.Caption,index);
        Inspect(Pane.Caption);
        SyncCueFields();
        if(drawer==DrawerPage.Subtitles&&index>=0&&index<captionRows.Count)
            CaptionList.ScrollIntoView(captionRows[index]);
    }
    private void SelectCaption(object sender,SelectionChangedEventArgs e)
    {
        if(!Idle||updatingLines||CaptionList.SelectedIndex<0)return;
        FocusCue(CaptionList.SelectedIndex);
    }
    private void FocusCue(int index)
    {
        if(!Idle||index<0||index>=captions.Length)return;
        var cue=captions[index];
        double? seek=cue.Covers(position)?null:Math.Min(cue.Start+.01,(cue.Start+cue.End)/2);
        if(picked.Kind!=SelectKind.Caption||picked.Index!=index||pane!=Pane.Caption)PickObject(new(SelectKind.Caption,index),seek);
        else {Pause();if(seek!=null)Seek(seek.Value);}
    }
    private void CaptionFocus(object sender,KeyboardFocusChangedEventArgs e)
    {
        if(!Idle||updatingLines||sender is not TextBox box)return;
        if(box.DataContext is CaptionItem line)FocusCue(line.Index);
        else if(editingCue>=0)FocusCue(editingCue);
        cueFocus=box;
    }

    private void CaptionInput(object sender,TextChangedEventArgs e)
    {
        if(!Idle||updatingLines||sender is not TextBox box||cueFocus!=box||movie==null||
            editingCue<0||editingCue>=captions.Length||!movie.Tracks.CanEdit(Lane.Caption))return;
        if(box.DataContext is CaptionItem row&&row.Index!=editingCue)return;
        var original=captions[editingCue];
        string first=(box==SecondText?CueText.Text:box.Text).ReplaceLineEndings(" ");
        string second=box==SecondText?box.Text:SecondText.Text;
        var updated=original with{Text=CaptionText.Join(first,second)};
        typing=new(movie,editingCue,original,updated);
        updatingLines=true;
        try
        {
            if(box!=CueText)PutText(CueText,first);
            if(box.DataContext is not CaptionItem)captionRows[editingCue].Set(first);
        }
        finally{updatingLines=false;}
        // Keep the draft out of the history, autosave and render caches. Only the monitor needs it.
        var lines=captions.ToArray();
        lines[editingCue]=updated;
        captionPreview=movie.WithSubtitles(lines);
        PaintComposition();DrawSelection();QueuePausedPreview();
    }
    private void CommitLine(object sender,KeyboardFocusChangedEventArgs e)
    {
        if(sender!=cueFocus)return;
        cueFocus=null;
        if(updatingLines)return;
        FinishLine(true);
    }
    private void FinishLine(bool commit)
    {
        var draft=typing;
        typing=null;captionPreview=null;
        if(movie==null||draft==null||!ReferenceEquals(draft.Source,movie)||draft.Index>=captions.Length)return;
        var (first,second)=CaptionText.Lines(draft.Updated.Text);
        var cue=draft.Updated with{Text=CaptionText.Join(first.Trim(),second.Trim())};
        if(commit&&cue.Text!=draft.Original.Text&&cue.Text.Length<=8192&&!string.IsNullOrWhiteSpace(first)&&movie.Tracks.CanEdit(Lane.Caption))
        {
            var lines=captions.ToArray();lines[draft.Index]=cue;
            Apply(movie.WithSubtitles(lines),position,"");
        }
        else
        {
            if(commit&&(string.IsNullOrWhiteSpace(first)||cue.Text.Length>8192))Notify("请保留字幕文字。如需删除，请点“删除字幕”。");
            ResetFields(draft.Index);
            PaintComposition();QueuePausedPreview();
        }
    }
    private void ResetFields(int index)
    {
        if(index<0||index>=captions.Length)return;
        updatingLines=true;
        try
        {
            var text=CaptionText.Lines(captions[index].Text).primary;
            captionRows[index].Set(text);
            if(LineField(index) is {} box)PutText(box,text);
            SyncCueFields();
        }
        finally{updatingLines=false;}
    }
    private void CaptionKeys(object sender,KeyEventArgs e)
    {
        if(sender is not TextBox box||movie==null||editingCue<0||editingCue>=captions.Length)return;
        if(e.Key is not (Key.Escape or Key.Enter))return;
        e.Handled=true;
        if(e.Key==Key.Enter&&box.DataContext is CaptionItem item&&item.Index==editingCue)
        {
            if(!movie.Tracks.CanEdit(Lane.Caption))return;
            var line=typing?.Updated??captions[editingCue];
            if(CaptionText.Split(line,box.CaretIndex) is not {} pair)return;
            int n=editingCue;
            typing=null;captionPreview=null;cueFocus=null;
            var next=movie.WithSubtitles(captions.Take(n).Concat([pair.first,pair.second]).Concat(captions.Skip(n+1)));
            Apply(next,pair.second.Start,"已拆分字幕。");
            FocusCue(n+1);FocusLine(n+1,false);
            return;
        }
        cueFocus=null;
        FinishLine(e.Key!=Key.Escape);
        Keyboard.ClearFocus();
    }
    private TextBox? LineField(int index)
    {
        static TextBox? Find(DependencyObject parent)
        {
            if(parent is TextBox field)return field;
            for(int i=0;i<VisualTreeHelper.GetChildrenCount(parent);i++)
                if(Find(VisualTreeHelper.GetChild(parent,i)) is {} box)return box;
            return null;
        }
        return CaptionList.ItemContainerGenerator.ContainerFromIndex(index) is {} item?Find(item):null;
    }
    private void FocusLine(int index,bool all)
    {
        Dispatcher.InvokeAsync(()=>
        {
            if(index!=editingCue||index>=captions.Length||!IsLoaded)return;
            CaptionList.UpdateLayout();
            var field=TextPanel.IsVisible?LineField(index):CueText;
            if(field==null)return;
            field.BringIntoView();field.Focus();
            if(all)field.SelectAll();else field.CaretIndex=0;
        },DispatcherPriority.Loaded);
    }

    private void NewCaption(object sender,RoutedEventArgs e)=>InsertCaption(null);
    private void InsertCaption(double? end)
    {
        if(!Idle||movie==null)return;
        FinishLine(true);
        if(!movie.Tracks.CanEdit(Lane.Caption)){Notify("请先解锁字幕轨道。");return;}
        Pause();
        if(CaptionText.NewAt(captions,position,movie.Length,end) is not {} cue)
        {Notify("此处没有足够的空隙添加字幕。");return;}
        var next=movie.WithSubtitles(captions.Append(cue));
        int index=captions.Count(c=>c.Start<cue.Start);
        Apply(next with{View=next.View with{ShowCaptions=true}},cue.Start+.01,"");
        FocusCue(index);FocusLine(index,true);
    }
    private void ShowCueTime(object sender,RoutedEventArgs e)
    {
        CueTimes.Visibility=Visible(CueTimes.Visibility!=Visibility.Visible);
        if(CueTimes.IsVisible){CueStart.Focus();CueStart.SelectAll();}
    }
    private void ApplyCaption(object sender,RoutedEventArgs e)
    {
        if(movie==null||editingCue<0||editingCue>=captions.Length)return;
        if(!Subtitles.TryTime(CueStart.Text,out double start)||!Subtitles.TryTime(CueEnd.Text,out double end)||
            end<=start||end>movie.Length+.001||captions.Where((_,i)=>i!=editingCue).Any(c=>c.Start<end-.0005&&c.End>start+.0005))
        {Notify("起止时间可用秒数或 00:00:00,000。请检查时长和相邻字幕，避免重叠。");return;}
        var updated=captions[editingCue] with{Start=start,End=Math.Min(movie.Length,end)};
        var lines=captions.Where((_,i)=>i!=editingCue).Append(updated).OrderBy(x=>x.Start).ToArray();
        CueTimes.Visibility=Visibility.Collapsed;
        Apply(movie.WithSubtitles(lines),start+.001,"已修改字幕时间。");
        FocusCue(Array.IndexOf(lines,updated));
    }
    private void DeleteCaption()
    {
        if(movie==null||editingCue<0||!movie.Tracks.CanEdit(Lane.Caption))return;
        var lines=captions.Where((_,i)=>i!=editingCue).ToArray();
        picked=default;Rail.Choose(picked);
        Apply(movie.WithSubtitles(lines),position,"已删除字幕。");
    }
}
