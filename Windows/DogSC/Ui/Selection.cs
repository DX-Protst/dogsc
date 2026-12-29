using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;

namespace DogSC.Windows;

internal enum TimelineTool { Select,Blade,Hand }
internal enum TrimMode { Move,Left,Right,Rate }

public partial class MainWindow
{
    private Element? copiedItem;
    private Scene? copiedScene;
    private Subtitle? copiedCaption;
    private HintBlock? copiedHint;
    private double pasteAt=-1;
    internal static Element[] Motions(Movie film,int i)
    {
        var scene=film.Scenes[i];
        var view=film.StyleAt(i);
        double at=film.Start(i);
        return scene.Plan(view.Zoom).Ranges().Select(shot=>new Element(ElementKind.Zoom,at+shot.Start,at+shot.End,UnitRect.Full)
        {
            Lens=new(scene.Source.Input?.Pointer.Length>0?LensMode.Follow:LensMode.Fixed,view.Zoom,shot.X,shot.Y,
                EaseIn:Math.Min(.7,shot.End-shot.Start-shot.Release),EaseOut:shot.Release)
        }).ToArray();
    }
    internal static Element? SelectionItem(Movie film,Pick sel)=>sel.Kind switch
    {
        SelectKind.Element=>film.Items.ElementAtOrDefault(sel.Index),
        SelectKind.Automatic when (uint)sel.Scene<film.Scenes.Length=>Motions(film,sel.Scene).ElementAtOrDefault(sel.Index),
        _=>null
    };
    private static Movie DetachAutomatic(Movie film,ref Pick selection)
    {
        if(selection.Kind!=SelectKind.Automatic)return film;
        int index=selection.Scene;
        var list=Motions(film,index);
        if((uint)selection.Index>=list.Length)throw new InvalidOperationException("自动运镜已改变，请再次选择。");
        selection=new(SelectKind.Element,selection.Index+film.Items.Length);
        return film.Update(index,film.Scenes[index].Edit with {DisableAutomatic=true}) with {Items=[..film.Items,..list]};
    }
    internal static SpanTime? TimingOf(Movie film,Pick selection)
    {
        int i=selection.Index;
        switch(selection.Kind)
        {
            case SelectKind.Element:
            case SelectKind.Automatic:
                var e=SelectionItem(film,selection);
                return e==null?null:new(e.Start,e.End);
            case SelectKind.Scene:
            case SelectKind.Camera:
                if((uint)i>=film.Scenes.Length)return null;
                return new(film.Start(i),film.Start(i)+film.Scenes[i].Length);
            case SelectKind.Caption:
                var marks=film.Subtitles();
                return (uint)i<marks.Length?new(marks[i].Start,marks[i].End):null;
            case SelectKind.Key:
                if((uint)selection.Scene>=film.Scenes.Length)return null;
                var edit=film.Scenes[selection.Scene].Edit;
                if((uint)i>=edit.HintBlocks.Length)return null;
                var block=edit.HintBlocks[i];
                return new(film.Start(selection.Scene)+edit.ToLocal(block.Start),film.Start(selection.Scene)+edit.ToLocal(block.End));
            case SelectKind.Mark:
                var marker=film.Markers().Select(m=>m.Marker).ElementAtOrDefault(i);
                return marker.Label==null?null:new(marker.Time,marker.Time+.001);
            default:return null;
        }
    }
    private Lane SelectionLane=>picked.Kind switch
    {
        SelectKind.Caption=>Lane.Caption,SelectKind.Key=>Lane.Keys,SelectKind.Camera=>Lane.Camera,
        SelectKind.Automatic=>Lane.Zoom,SelectKind.Element=>Selected?.Lane??Lane.Picture,_=>Lane.Picture
    };
    private bool CanChange()
    {
        if(movie==null)return false;
        if(movie.Tracks.CanEdit(SelectionLane))return true;
        Notify("该轨道已锁定。点按轨道左侧的锁可解锁。");return false;
    }
    private void RefreshSelection()
    {
        if(movie==null)return;
        if(picked.Kind!=SelectKind.None&&TimingOf(movie,picked)==null)picked=default;
        RemoveObject.IsEnabled=picked.Kind!=SelectKind.None&&movie.Tracks.CanEdit(SelectionLane);
        Rail.Choose(picked);
        DrawSelection();
    }
    private void Deselect()
    {
        picked=default;pane=Pane.Canvas;Rail.Choose(default);
        CaptionEdit.Visibility=Visibility.Collapsed;
        Rail.ClearSelection();
        RebuildInspector();DrawSelection();
    }
    internal void PickObject(Pick target,double? seek=null)
    {
        if(movie==null||!Idle)return;
        Pause();
        Rail.ClearSelection();picked=target;
        if(seek!=null)Seek(seek.Value);
        if(target.Kind==SelectKind.Caption&&target.Index<captions.Length)
        {
            EditCue(target.Index,captions[target.Index]);RefreshSelection();return;
        }
        var page=picked.Kind switch
        {
            SelectKind.Scene=>Pane.Clip,SelectKind.Key=>Pane.Hint,SelectKind.Camera=>Pane.Camera,
            SelectKind.Automatic=>Pane.Zoom,SelectKind.Element=>Selected?.Lane switch{Lane.Zoom=>Pane.Zoom,
                Lane.Tilt=>Pane.Tilt,Lane.Audio or Lane.Narration or Lane.Music=>Pane.Audio,_=>Pane.Element},
            _=>Pane.Canvas
        };
        Inspect(page,open:target.Kind!=SelectKind.None);
    }
    private void HintPage()
    {
        if(movie==null)return;
        var edit=movie.Scenes[picked.Scene].Edit;
        var hint=edit.HintBlocks[picked.Index];
        void Edit(Func<HintBlock,HintBlock> change)
        {
            var updated=edit.HintBlocks.ToArray();updated[picked.Index]=change(hint);
            Apply(movie.Update(picked.Scene,edit with {HintBlocks=updated}),position,"已更新按键提示。");
        }
        TitleLine(hint.Label);
        Check("显示提示",!hint.Hidden,b=>Edit(h=>h with {Hidden=!b}));
        Check("播放敲击声",!hint.Muted,b=>Edit(h=>h with {Muted=!b}));
        TimingControls();
        Rule();
        KeysPage();
    }
    private void TimingControls()
    {
        if(movie==null||TimingOf(movie,picked) is not {} span)return;
        Rule();
        Append(Sky.Label("起点与时长",12,"Muted",true).Space(0,3,0,5));
        var at=StudioKit.Input(Stamp(span.Start),text=>
        {
            if(Subtitles.TryTime(text,out double t))EditTiming(picked,new(t,t+span.Length),TrimMode.Move);
        });
        var duration=StudioKit.Input($"{span.Length:0.###}",text=>
        {
            if(Subtitles.TryTime(text,out double len)&&len>=.016)EditTiming(picked,new(span.Start,span.Start+len),TrimMode.Right);
        });
        at.ToolTip="起点";duration.ToolTip="持续时间（秒）";
        Append(StudioKit.Tiles(2,[at.Space(0,0,4),duration.Space(4)]));
    }
    private Movie UpdateHint(Movie film,Pick sel,IEnumerable<HintBlock> update)
    {
        var edit=film.Scenes[sel.Scene].Edit;
        var blocks=edit.HintBlocks.Where((_,i)=>i!=sel.Index).Concat(update).OrderBy(h=>h.Start).ToArray();
        if(update.FirstOrDefault() is var first&&first.End>0)picked=sel with {Index=Array.IndexOf(blocks,first)};
        return film.Update(sel.Scene,edit with {HintBlocks=blocks});
    }
    private Movie UpdateCaption(Movie film,Pick sel,IEnumerable<Subtitle> update)
    {
        var list=captions.Where((_,i)=>i!=sel.Index).Concat(update).OrderBy(h=>h.Start).ToArray();
        if(update.FirstOrDefault() is var first&&first.End>0)picked=sel with {Index=Array.IndexOf(list,first)};
        return film.WithSubtitles(list);
    }
    private void DeleteObject(object sender,RoutedEventArgs e)
    {
        if(movie==null||!Idle)return;
        if(Rail.Range!=null){DeleteClip(sender,e);return;}
        if(!CanChange())return;
        var sel=picked;
        if(sel.Kind is SelectKind.None or SelectKind.Scene)
        {
            if(sel.Kind==SelectKind.Scene&&sel.Index!=cursor.Index)Seek(movie.Start(sel.Index));
            picked=default;pane=Pane.Canvas;DeleteClip(sender,e);return;
        }
        Movie changed=movie;
        switch(sel.Kind)
        {
            case SelectKind.Element:case SelectKind.Automatic:
                changed=DetachAutomatic(movie,ref sel);changed=changed.Drop(sel.Index);break;
            case SelectKind.Caption:changed=UpdateCaption(movie,sel,[]);break;
            case SelectKind.Key:changed=UpdateHint(movie,sel,[]);break;
            case SelectKind.Camera:changed=movie.WithStyle(sel.Index,movie.StyleAt(sel.Index) with{Camera=false});break;
            case SelectKind.Mark:
                var m=movie.Markers().ElementAt(sel.Index);
                var cut=movie.Scenes[m.Index].Edit;
                var at=cut.ToSource(m.Marker.Time-movie.Start(m.Index));
                changed=movie.Update(m.Index,cut with {Markers=cut.Markers.Where(a=>Math.Abs(a.Time-at)>.001).ToArray()});break;
        }
        picked=default;pane=Pane.Canvas;
        Apply(changed,position,"已移除所选项目。");
    }
    internal void EditTiming(Pick sel,SpanTime span,TrimMode mode)
    {
        if(movie==null||!Idle||TimingOf(movie,sel) is not {} old)return;
        picked=sel;
        if(!CanChange())return;
        var film=movie;
        double start=span.Start,end=span.End,min=1d/60;
        if(sel.Kind==SelectKind.Scene)
        {
            int n=sel.Index;var scene=film.Scenes[n];var cut=scene.Edit;
            min=1d/scene.Source.Video.Fps;
            if(mode==TrimMode.Move)
            {
                int to=film.Locate(Math.Clamp(start+old.Length/2,0,film.Length)).Index;
                var moved=film.Move(n,to);picked=sel with {Index=to};
                Apply(moved,moved.Start(to),"已重新排序。");return;
            }
            if(mode==TrimMode.Rate)
                cut=cut with {Speed=Math.Clamp((cut.Out-cut.In)/Math.Max(min,end-old.Start),.25,4)};
            else if(mode==TrimMode.Right&&(cut.FreezeAt!=null||scene.Source.Video.IsPicture))
                cut=cut with {Out=cut.In+Math.Clamp(end-old.Start,min,86400-cut.In)};
            else if(mode==TrimMode.Left)
            {
                double local=Math.Clamp(start-old.Start,-cut.In/cut.Speed,Math.Max(0,scene.Length-min));
                cut=local<0?cut with {In=cut.In+local*cut.Speed}:cut.Slice(local,scene.Length);
            }
            else
            {
                double local=Math.Clamp(end-old.Start,Math.Min(min,scene.Length),Math.Max(scene.Length,(scene.Source.Video.Duration-cut.In)/cut.Speed));
                cut=local>scene.Length?cut with {Out=cut.In+local*cut.Speed}:cut.Slice(0,local);
            }
            var next=film.Update(n,cut);
            Apply(next,Math.Clamp(position,old.Start,Math.Max(old.Start,old.Start+cut.Length-.001)),"已更新片段。");return;
        }
        if(mode==TrimMode.Move)
        {
            start=Math.Clamp(start,0,Math.Max(0,film.Length-old.Length));end=start+old.Length;
        }
        start=Math.Max(0,start);end=Math.Min(end,film.Length);
        if(end-start<min)return;
        if(sel.Kind is SelectKind.Element or SelectKind.Automatic)
        {
            film=DetachAutomatic(film,ref picked);
            var item=film.Items[picked.Index];
            film=film.Set(picked.Index,mode==TrimMode.Move?item.Shift(start-old.Start):
                mode==TrimMode.Rate?item with {Speed=Math.Clamp(item.Speed*item.Length/(end-start),.25,4),End=end}:item.Trim(start,end));
        }
        else if(sel.Kind==SelectKind.Caption)film=UpdateCaption(film,sel,[captions[sel.Index] with {Start=start,End=end}]);
        else if(sel.Kind==SelectKind.Key)
        {
            var cut=film.Scenes[sel.Scene].Edit;double offset=film.Start(sel.Scene);
            start=cut.ToSource(start-offset);end=cut.ToSource(end-offset);
            if(end<=start)return;
            film=UpdateHint(film,sel,[cut.HintBlocks[sel.Index] with{Start=start,End=end}]);
            start=offset+cut.ToLocal(start);end=offset+cut.ToLocal(end);
        }
        else return;
        Apply(film,Math.Clamp(position,start,end-.001),"已调整时间。");
    }
    private void SplitSelected()
    {
        if(movie==null||!CanChange())return;
        if(picked.Kind is SelectKind.None or SelectKind.Scene){SplitClip(this,new());return;}
        if(TimingOf(movie,picked) is not {} span||position<=span.Start+.01||position>=span.End-.01)return;
        int i=picked.Index;
        if(Selected!=null)
        {
            var f=DetachAutomatic(movie,ref picked);
            var item=f.Items[picked.Index];
            var split=f.Set(picked.Index,item.Trim(span.Start,position)).Add(item.Trim(position,span.End));
            picked=new(SelectKind.Element,split.Items.Length-1);
            Apply(split,position,"已分割所选项目。");
        }
        else if(picked.Kind==SelectKind.Key)
        {
            var cut=movie.Scenes[picked.Scene].Edit;
            var hint=cut.HintBlocks[i];
            Apply(UpdateHint(movie,picked,[hint with{End=cursor.Source},hint with{Start=cursor.Source}]),position,"已分割按键提示。");
        }
        else if(picked.Kind==SelectKind.Caption)
        {
            var c=captions[i];
            int count=c.Text.Length;
            if(count<2){Notify("字幕至少保留两个字符再分割。");return;}
            int split=Math.Clamp((int)Math.Round(count*(position-span.Start)/span.Length),1,count-1);
            if(char.IsLowSurrogate(c.Text[split]))split--;
            if(split<=0||string.IsNullOrWhiteSpace(c.Text[..split])||string.IsNullOrWhiteSpace(c.Text[split..]))return;
            Apply(UpdateCaption(movie,picked,[new(c.Start,position,c.Text[..split]),new(position,c.End,c.Text[split..])]),position,"已分割字幕。");
        }
    }
    private void CopyObject()
    {
        if(movie==null)return;
        copiedItem=Selected;copiedScene=null;copiedCaption=null;copiedHint=null;
        if(picked.Kind is SelectKind.Scene or SelectKind.None)copiedScene=Current;
        else if(picked.Kind==SelectKind.Caption)copiedCaption=captions[picked.Index];
        else if(picked.Kind==SelectKind.Key)copiedHint=movie.Scenes[picked.Scene].Edit.HintBlocks[picked.Index];
        Notify("已复制。移到目标时间，按 Ctrl + V 粘贴。");
    }
    private void PasteObject(bool attributes=false,double? targetTime=null)
    {
        if(movie==null||!CanChange())return;
        var t=Math.Clamp(targetTime??(pasteAt>=0?pasteAt:position),0,movie.Length);
        if(attributes)
        {
            if(copiedItem!=null&&Selected?.Kind==copiedItem.Kind)
                AdjustElement(e=>copiedItem with {Start=e.Start,End=e.End,File=e.File,SourceIn=e.SourceIn,Layer=e.Layer,
                    Title=copiedItem.Title with {Text=e.Title.Text,Secondary=e.Title.Secondary}});
            else if(copiedScene!=null)
                AdjustCut(c=>c with {Style=copiedScene.Edit.Style??SceneStyle.From(movie.View),Volume=copiedScene.Edit.Volume});
            else Notify("请先复制同类片段。");
            return;
        }
        if(copiedScene!=null){picked=default;Apply(movie.Insert(t,copiedScene),t,"已粘贴画面片段。");return;}
        if(t>=movie.Length-.016){Notify("请在时间线内粘贴。");return;}
        if(copiedItem!=null)AddItem(copiedItem.Shift(t-copiedItem.Start) with {End=Math.Min(movie.Length,t+copiedItem.Length)});
        else if(copiedCaption is {} c)
            Apply(movie.WithSubtitles([..captions,new(t,Math.Min(movie.Length,t+c.End-c.Start),c.Text)]),t,"已粘贴字幕。");
        else if(copiedHint is {} h)
        {
            var loc=movie.Locate(t);var cut=movie.Scenes[loc.Index].Edit;
            Apply(UpdateHint(movie,new(SelectKind.Key,-1,loc.Index),[h with{Start=loc.Source,End=Math.Min(cut.Out,loc.Source+h.End-h.Start)}]),t,"已粘贴提示。");
        }
    }
    private void DuplicateObject()
    {
        if(movie==null||!CanChange())return;
        if(picked.Kind is SelectKind.Scene or SelectKind.None){Duplicate(this,new());return;}
        if(TimingOf(movie,picked) is not {} span)return;
        CopyObject();
        PasteObject(targetTime:span.End<movie.Length-.15?span.End:Math.Max(0,Math.Min(span.Start+.16,movie.Length-.15)));
    }
    private bool SelectionKey(KeyEventArgs e)
    {
        if(movie==null)return false;
        switch(Keyboard.Modifiers,e.Key)
        {
            case (ModifierKeys.Control|ModifierKeys.Shift,Key.Z):Redo(this,e);break;
            case (ModifierKeys.Control,Key.C):CopyObject();break;
            case (ModifierKeys.Control,Key.X):CopyObject();DeleteObject(this,e);break;
            case (ModifierKeys.Control,Key.V):PasteObject();break;
            case (ModifierKeys.Control|ModifierKeys.Shift,Key.V):PasteObject(true);break;
            case (ModifierKeys.Control,Key.D):DuplicateObject();break;
            case (ModifierKeys.None,Key.Escape):Deselect();break;
            case (ModifierKeys.None,Key.S) when !e.IsRepeat:SplitSelected();break;
            case (ModifierKeys.None,Key.Q or Key.W) when picked.Kind is not (SelectKind.None or SelectKind.Scene):
                if(TimingOf(movie,picked) is {} s&&position>s.Start&&position<s.End)
                    EditTiming(picked,e.Key==Key.Q?s with{Start=position}:s with{End=position},e.Key==Key.Q?TrimMode.Left:TrimMode.Right);
                break;
            default:return false;
        }
        e.Handled=true;return true;
    }
}
