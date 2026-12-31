using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace DogSC.Windows;

public partial class MainWindow
{
    internal static string MarkClock(Marker mark)=>Stamp(mark.Time)+(mark.Duration>0?"–"+Stamp(mark.End):"");
    private void ToggleMarker()
    {
        if(movie==null||!Idle)return;
        int n=movie.MarkAt(position);
        if(n<0)AddMarker(this,new());
        else RemoveMarker(n);
    }
    private void RemoveMarker(int n)
    {
        if(movie==null||!Idle)return;
        var m=movie.Markers().ElementAtOrDefault(n).Marker;
        if(m.Id==Guid.Empty)return;
        ForgetMany();picked=default;pane=Pane.Canvas;
        Apply(movie.RemoveMarks(m.Id),position,"已删除录制标记。");
    }
    internal void ClearMarkers()
    {
        if(movie==null||movie.AllBookmarks().Length==0||!Idle)return;
        ForgetMany();picked=default;pane=Pane.Canvas;
        Apply(movie.RemoveMarks(),position,"已清除所有标记。Ctrl + Z 可恢复。");
    }
    internal void ChangeMark(int index,SpanTime span)
    {
        if(movie==null||!Idle)return;
        var m=movie.Markers().ElementAtOrDefault(index).Marker;
        if(m.Id==Guid.Empty)return;
        var next=movie.PlaceMark(span.Start,span.Length,m.Id);
        var at=next.Locate(span.Start);
        int i=Array.FindIndex(next.Markers().ToArray(),x=>x.Index==at.Index&&x.Marker.Id==m.Id);
        ForgetMany();pane=Pane.Canvas;picked=i<0?default:new(SelectKind.Mark,i);
        Apply(next,span.Start,"已更新录制标记。");
    }
    private void JumpMark(int index)
    {
        if(movie==null||movie.Markers().ElementAtOrDefault(index).Marker is not {Label:not null} mark)return;
        PickObject(new(SelectKind.Mark,index),mark.Time);
        if(mark.Time<Rail.ViewStart||mark.Time>Rail.ViewStart+Rail.ViewDuration)
            Rail.ScrollTo(mark.Time-Rail.ViewDuration*.35);
        Rail.Focus();
    }
    private void MarkerMenu(FrameworkElement anchor,int index,double time,FlyCard? list=null,Action? refresh=null)
    {
        if(movie==null)return;
        if(list!=null)list.Hold=true;
        var menu=new ContextMenu{PlacementTarget=anchor,FontSize=13,FontFamily=Sky.Family,Foreground=Sky.Ink("Ink"),Background=Sky.Ink("Sheet")};
        menu.Closed+=(_,_)=>{if(list!=null&&list.IsVisible)list.Hold=false;};
        void Entry(string title,string icon,Action action)
        {
            var item=new MenuItem{Header=title,Icon=new Symbol(icon,15,"Body")};
            item.Click+=(_,_)=>action();menu.Items.Add(item);
        }
        if(index>=0)
        {
            var mark=movie.Markers().ElementAt(index).Marker;
            Entry("跳转到标记","bookmark",()=>{list?.Close();JumpMark(index);});
            if(mark.Duration>0)
            {
                var actions=PreviewActions([new(mark.Time,mark.End)],"预渲染标记范围");
                if(actions.Length>0)menu.Items.Add(new Separator());
                foreach(var action in actions)Entry(action.Title,action.Icon,()=>{list?.Close();action.Handler();});
                if(actions.Length>0)menu.Items.Add(new Separator());
            }
            if(list==null)
            {
                if(mark.Duration==0)Entry("展开为范围","expand",()=>ChangeMark(index,Rail.ExpandedMark(mark.Time)));
                else
                {
                    Entry("重命名","pencil",()=>{JumpMark(index);Rail.BeginMarkName(index);});
                    Entry("收起为点标记","converge",()=>ChangeMark(index,new(mark.Time,mark.Time)));
                }
            }
            Entry("删除录制标记","trash",()=>{RemoveMarker(index);refresh?.Invoke();});
        }
        else Entry("添加录制标记","plus",()=>{Pause();Seek(time);AddMarker(this,new());});
        if(movie.AllBookmarks().Length!=0)
        {
            menu.Items.Add(new Separator());
            Entry("清除所有标记","trash",()=>{list?.Close();ClearMarkers();});
        }
        menu.IsOpen=true;
    }
    internal void MarkerList()
    {
        if(movie==null||bookmarkTool==null)return;
        Pause();
        var panel=MenuAt(bookmarkTool,274,true);
        void Render()
        {
            var list=movie.Markers().Select(o=>o.Marker).ToArray();
            bool marked=movie.MarkAt(position)>=0;
            panel.Width=list.Any(m=>m.Duration>0)?338:274;
            panel.Page($"录制标记   {list.Length}",s=>
            {
                var add=Sky.Button(marked?"删除录制标记":"添加录制标记",()=>{ToggleMarker();Render();},"Tool",marked?"trash":"plus",14);
                add.Height=32;add.HorizontalContentAlignment=HorizontalAlignment.Stretch;
                var caption=(UIElement)add.Content;add.Content=null;
                add.Content=Sky.Pair(caption,Sky.Label(BindingText(EditCommand.Marker),11,"Muted"),28);
                s.Children.Add(add.Space(0,0,0,6));
                if(list.Length==0)
                {
                    bool hidden=movie.AllBookmarks().Length>0;
                    s.Children.Add(Sky.Hint(hidden?"标记所在素材已被剪掉，恢复剪辑后可重新定位":"双击时间尺添加标记").Space(4,5));
                    if(hidden)s.Children.Add(Sky.Button("清除所有标记",()=>{panel.Close();ClearMarkers();},"Bare","trash"));
                    return;
                }
                var entries=new StackPanel();
                var scroll=new ScrollViewer{Content=entries,VerticalScrollBarVisibility=ScrollBarVisibility.Auto,
                    HorizontalScrollBarVisibility=ScrollBarVisibility.Disabled,MaxHeight=261};
                foreach(var (mark,i) in list.Select((m,i)=>(m,i)))
                {
                    var button=Sky.Button(mark.Label,()=>{panel.Close();JumpMark(i);},"Bare");
                    button.HorizontalContentAlignment=HorizontalAlignment.Stretch;
                    var name=Sky.Label(mark.Label,12,"Ink",true);name.TextTrimming=TextTrimming.CharacterEllipsis;
                    var center=new DockPanel();
                    center.Children.Add(new Symbol("bookmark",15,"Accent").Space(0,0,6));center.Children.Add(name);
                    var clock=Sky.Label(MarkClock(mark),11,"Body");clock.FontFamily=new FontFamily("Consolas");
                    button.Content=Sky.Pair(center,Sky.Row(clock,new Symbol("chevron",11,"Muted").Space(4)),35);
                    button.ToolTip=mark.Label+"    "+MarkClock(mark);button.Height=41;button.Padding=new Thickness(4,0,1,0);
                    var remove=Sky.Icon("trash","删除录制标记",()=>{RemoveMarker(i);Render();},13,24).Tone("Mark");
                    var line=Sky.Pair(button,remove,41);
                    line.PreviewMouseRightButtonDown+=(_,e)=>{e.Handled=true;MarkerMenu(line,i,mark.Time,panel,Render);};
                    entries.Children.Add(line.Space(0,0,0,3));
                }
                s.Children.Add(scroll);
            });
        }
        Render();panel.Present();
    }
}
