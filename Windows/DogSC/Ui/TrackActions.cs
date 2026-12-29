using System.Windows;
using System.Windows.Controls;

namespace DogSC.Windows;

public partial class MainWindow
{
    internal void MuteLane(Lane lane,bool mute)
    {
        if(movie==null||!movie.Tracks.CanEdit(lane)||lane is not (Lane.Narration or Lane.Music or Lane.Audio))return;
        var items=movie.Items.Select(e=>e.Lane==lane?e with{Muted=mute}:e).ToArray();
        Apply(movie with{Items=items},position,mute?"已静音整条轨道。":"已取消整轨静音。");
    }
    internal void ChangeLayer(int layer,int step)
    {
        if(movie==null)return;
        var order=movie.Items.Where(e=>e.Lane is Lane.Title or Lane.Overlay).Select(e=>e.Layer).Distinct().Order().ToList();
        int i=order.IndexOf(layer);
        if(i<0)return;
        int to=step switch{2=>order.Count-1,-2=>0,_=>Math.Clamp(i+step,0,order.Count-1)};
        if(i==to)return;
        var sorted=order.ToArray();
        order.RemoveAt(i);order.Insert(to,layer);
        var map=order.Zip(sorted).ToDictionary(pair=>pair.First,pair=>pair.Second);
        var items=movie.Items.Select(e=>e.Lane is Lane.Title or Lane.Overlay?e with{Layer=map[e.Layer]}:e).ToArray();
        Apply(movie with{Items=items},position,"已移动图层。");
    }
    private void ClearLane(Lane lane)
    {
        if(movie==null||!movie.Tracks.CanEdit(lane)||lane==Lane.Picture)return;
        Movie result=movie with{Items=movie.Items.Where(e=>e.Lane!=lane).ToArray()};
        if(lane==Lane.Caption)result=result.WithSubtitles([]);
        else if(lane is Lane.Zoom or Lane.Keys or Lane.Camera)
        {
            var clips=result.Scenes.Select((s,i)=>s with {Edit=lane switch
            {
                Lane.Zoom=>s.Edit with {DisableAutomatic=true},
                Lane.Camera=>s.Edit with{Style=SceneStyle.From(result.StyleAt(i) with{Camera=false})},
                _=>s.Edit with {HintBlocks=[]}
            }}).ToArray();
            result=result with{Scenes=clips};
        }
        if(TrackProtection.Conflict(movie,result) is {} locked){Notify($"请先解锁「{laneNames[(int)locked]}」。");return;}
        Deselect();Apply(result,position,"已清空"+laneNames[(int)lane]+"。Ctrl + Z 可撤销。");
    }
    private void TrackActions(Lane lane,int layer)
    {
        if(movie==null)return;
        bool locked=!movie.Tracks.CanEdit(lane);
        var menu=new ContextMenu{PlacementTarget=Rail,FontFamily=Sky.Family,FontSize=13,Foreground=Sky.Ink("Ink"),Background=Sky.Ink("Sheet")};
        void Entry(string title,string icon,Action handler,bool enabled=true)
        {
            var button=new MenuItem{Header=title,Icon=new Symbol(icon,16,"Body"),IsEnabled=enabled};
            button.Click+=(_,_)=>handler();menu.Items.Add(button);
        }
        string name=laneNames[(int)lane];
        Entry(locked?"解锁"+name:"锁定"+name,"shield",()=>ToggleTrackLock(lane));
        if(lane==Lane.Picture)
        {
            Entry(Prefs.WaveMode?"显示缩略图":"显示波形",Prefs.WaveMode?"image":"waveform",()=>{Prefs.WaveMode=!Prefs.WaveMode;ConfigureTracks();});
            Entry("在播放头插入黑场","noFrame",()=>InsertBlank(position),!locked);
        }
        else
        {
            Entry(Rail.Folded.Contains(lane)?"展开":"折叠",Rail.Folded.Contains(lane)?"chevron":"chevronDown",()=>Rail.Fold(lane));
            Entry("隐藏"+name+"轨道","eyeOff",()=>{Rail.Collapsed.Add(lane);Rail.BuildTracks();});
            if(lane is Lane.Audio or Lane.Narration or Lane.Music)
            {
                var parts=movie.Items.Where(e=>e.Lane==lane).ToArray();
                bool muted=parts.Length>0&&parts.All(e=>e.Muted);
                Entry(muted?"取消整轨静音":"整轨静音",muted?"speaker":"speakerOff",()=>MuteLane(lane,!muted),!locked&&parts.Length!=0);
            }
            if(lane is Lane.Title or Lane.Overlay)
            {
                var levels=movie.Items.Where(e=>e.Lane is Lane.Title or Lane.Overlay).Select(e=>e.Layer).ToArray();
                bool up=levels.Any(v=>v>layer),down=levels.Any(v=>v<layer);
                menu.Items.Add(new Separator());
                Entry("置于顶层","layerTop",()=>ChangeLayer(layer,2),!locked&&up);
                Entry("上移一层","layerUp",()=>ChangeLayer(layer,1),!locked&&up);
                Entry("下移一层","layerDown",()=>ChangeLayer(layer,-1),!locked&&down);
                Entry("置于底层","layerBottom",()=>ChangeLayer(layer,-2),!locked&&down);
            }
            menu.Items.Add(new Separator());
            Entry("清空"+name+"轨道","trash",()=>ClearLane(lane),!locked);
        }
        menu.Items.Add(new Separator());
        Entry("所有轨道…","layers",TracksMenu);
        menu.IsOpen=true;
    }
}
