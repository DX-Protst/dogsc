using System.Windows;
using System.Windows.Controls;

namespace DogSC.Windows;

public partial class MainWindow
{
    private Pick[] batch=[];
    private bool retainingPicks;
    private Pick[] Targets=>batch.Length>1?batch:picked.Kind==SelectKind.None?[]:[picked];
    private void ForgetMany()
    {
        batch=[];Rail.MarkMany([],default);
    }
    internal void PickMany(Pick[] values,Pick anchor)
    {
        if(movie==null||!Idle)return;
        var valid=values.Distinct().Where(p=>p.Kind!=SelectKind.Mark&&TimingOf(movie,p)!=null).ToArray();
        if(valid.Length<2){PickObject(valid.FirstOrDefault());return;}
        Pause();Rail.ClearSelection();
        picked=valid.Contains(anchor)?anchor:valid[0];batch=valid;
        Rail.MarkMany(batch,picked);Inspect(Pane.Canvas);
    }
    private static Lane TrackOf(Movie film,Pick target)=>target.Kind switch
    {
        SelectKind.Camera=>Lane.Camera,SelectKind.Key=>Lane.Keys,SelectKind.Caption=>Lane.Caption,
        SelectKind.Automatic=>Lane.Zoom,SelectKind.Element=>film.Items[target.Index].Lane,_=>Lane.Picture
    };
    private static Movie ResolveAutomatic(Movie film,Pick[] targets)
    {
        foreach(var scene in targets.Where(p=>p.Kind==SelectKind.Automatic).Select(p=>p.Scene).Distinct().ToArray())
        {
            var slot=Array.FindIndex(targets,p=>p.Kind==SelectKind.Automatic&&p.Scene==scene);
            var pick=targets[slot];
            int offset=film.Items.Length;
            film=DetachAutomatic(film,ref pick);
            for(int j=0;j<targets.Length;j++)
                if(targets[j].Kind==SelectKind.Automatic&&targets[j].Scene==scene)
                    targets[j]=new(SelectKind.Element,offset+targets[j].Index);
        }
        return film;
    }
    private void ApplyBatch(Movie next,Pick[] selections,string? key,string message)
    {
        if(movie==null||next==movie)return;
        if(TrackProtection.Conflict(movie,next) is {} locked)
        {Notify("已锁定「"+laneNames[(int)locked]+"」，请先解锁。");return;}
        retainingPicks=true;
        try
        {
            if(selections.Length>1)
            {
                batch=selections;
                if(!batch.Contains(picked))picked=batch[0];
                Rail.MarkMany(batch,picked);
            }
            else if(selections.Length==1)picked=selections[0];
            Refine(next,key==null?null:"group-"+key,message);
        }
        finally{retainingPicks=false;}
    }
    private void BatchInspect()
    {
        if(movie==null)return;
        InspectorBack.Visibility=Visibility.Collapsed;CaptionEdit.Visibility=Visibility.Collapsed;
        InspectorTitle.Text=$"已选择 {batch.Length} 项";
        var ordered=batch.GroupBy(p=>TrackOf(movie,p)).OrderBy(g=>(int)g.Key);
        foreach(var cluster in ordered)
        {
            var lane=cluster.Key;
            var group=cluster.ToArray();
            bool blocked=!movie.Tracks.CanEdit(lane);
            TitleLine($"{laneNames[(int)lane]}   ·   {cluster.Count()} 项"+(blocked?"   已锁定":""));
            if(blocked){Help("解锁后可编辑这一组。");Rule();continue;}
            void Numeric(string label,double[] numbers,double min,double max,double reset,string unit,Action<double> action,int digits=0)
            {
                bool different=numbers.Any(n=>Math.Abs(n-numbers[0])>1e-6);
                var row=StudioKit.Adjust(label,numbers[0],min,max,reset,action,unit,digits);
                if(different&&row.Children.OfType<TextBox>().FirstOrDefault() is {} box)box.Text="—";
                Append(row);
            }
            void EachScene(Func<Scene,Scene> update,string? key)
            {
                var list=movie.Scenes.ToArray();
                foreach(var p in group)list[p.Index]=update(list[p.Index]);
                var result=movie;
                foreach(var p in group.OrderByDescending(p=>p.Index))result=result.Update(p.Index,list[p.Index].Edit);
                ApplyBatch(result,batch,key,"已更新所选片段。");
            }
            void EachItem(Func<Element,Element> update,string? key)
            {
                var values=batch.ToArray();
                var result=ResolveAutomatic(movie,values);
                var items=result.Items.ToArray();
                foreach(var p in values.Where(p=>p.Kind==SelectKind.Element&&TrackOf(result,p)==lane))items[p.Index]=update(items[p.Index]);
                ApplyBatch(result with{Items=items},values,key,"已更新所选图层。");
            }
            if(lane==Lane.Picture)
            {
                var edits=group.Select(p=>movie.Scenes[p.Index].Edit).ToArray();
                Numeric("速度",edits.Select(e=>e.Speed).ToArray(),.25,4,1,"×",
                    v=>EachScene(s=>s with {Edit=s.Edit with {Speed=v}},"speed"),2);
                Numeric("音量",edits.Select(e=>e.Volume*100).ToArray(),0,200,100,"%",
                    v=>EachScene(s=>s with{Edit=s.Edit with {Volume=v/100}},"volume"));
                ActionButton("layers","恢复继承全片外观",()=>EachScene(s=>s with{Edit=s.Edit with{Style=null}},null));
            }
            else if(lane==Lane.Camera)
            {
                void SetCamera(bool show)
                {
                    var film=movie;
                    foreach(var p in group)
                    {
                        var cut=film.Scenes[p.Index].Edit;
                        film=film.Update(p.Index,cut with {Style=SceneStyle.From(film.StyleAt(p.Index) with {Camera=show})});
                    }
                    ApplyBatch(film,batch,null,"已更新摄像头。");
                }
                Append(StudioKit.Tiles(2,[Sky.Button("显示",()=>SetCamera(true),"Tool"),Sky.Button("隐藏",()=>SetCamera(false),"Tool")]));
            }
            else if(lane==Lane.Keys)
            {
                void EditHints(Func<HintBlock,HintBlock> f)
                {
                    var result=movie;
                    foreach(var events in group.GroupBy(p=>p.Scene))
                    {
                        var cut=result.Scenes[events.Key].Edit;var hints=cut.HintBlocks.ToArray();
                        foreach(var p in events)hints[p.Index]=f(hints[p.Index]);
                        result=result.Update(events.Key,cut with{HintBlocks=hints});
                    }
                    ApplyBatch(result,batch,null,"已更新按键提示。");
                }
                Check("隐藏",group.All(p=>movie.Scenes[p.Scene].Edit.HintBlocks[p.Index].Hidden),v=>EditHints(h=>h with{Hidden=v}));
                Check("输入静音",group.All(p=>movie.Scenes[p.Scene].Edit.HintBlocks[p.Index].Muted),v=>EditHints(h=>h.Kind==HintKind.Typing?h with{Muted=v}:h));
            }
            else if(lane==Lane.Caption)
            {
                BatchCaption(group);
            }
            else
            {
                var items=group.Select(p=>SelectionItem(movie,p)!).ToArray();
                if(lane==Lane.Zoom)
                {
                    Numeric("倍率",items.Select(e=>e.Lens.Amount).ToArray(),1,5,1.6,"×",v=>EachItem(e=>e with {Lens=e.Lens with {Amount=v}},"zoom"),2);
                    Numeric("横向焦点",items.Select(e=>e.Lens.X*100).ToArray(),0,100,50,"%",v=>EachItem(e=>e with {Lens=e.Lens with {X=v/100,Mode=LensMode.Fixed}},"x"));
                    Numeric("纵向焦点",items.Select(e=>e.Lens.Y*100).ToArray(),0,100,50,"%",v=>EachItem(e=>e with {Lens=e.Lens with {Y=v/100,Mode=LensMode.Fixed}},"y"));
                }
                else if(lane==Lane.Tilt)
                {
                    Numeric("俯仰",items.Select(e=>e.Lens.Pitch).ToArray(),-75,75,0,"°",v=>EachItem(e=>e with {Lens=e.Lens with {Pitch=v}},"pitch"));
                    Numeric("偏航",items.Select(e=>e.Lens.Yaw).ToArray(),-75,75,0,"°",v=>EachItem(e=>e with {Lens=e.Lens with {Yaw=v}},"yaw"));
                    Numeric("旋转",items.Select(e=>e.Lens.Roll).ToArray(),-180,180,0,"°",v=>EachItem(e=>e with {Lens=e.Lens with {Roll=v}},"roll"));
                }
                else if(items[0].AudioOnly)
                {
                    Numeric("音量",items.Select(e=>e.Audio.Gain*100).ToArray(),0,200,100,"%",v=>EachItem(e=>e with{Audio=e.Audio with{Gain=v/100}},"gain"));
                    Check("静音",items.All(e=>e.Muted),v=>EachItem(e=>e with{Muted=v},null));
                    if(items.All(e=>e.Kind!=ElementKind.Narration))Check("人声出现时降低音量",items.All(SpeechDips.Ducks),
                        v=>EachItem(e=>e with{Audio=e.Audio with{Duck=v?.7:0}},null));
                }
                else
                {
                    Numeric("不透明度",items.Select(e=>e.Opacity*100).ToArray(),0,100,100,"%",v=>EachItem(e=>e with{Opacity=v/100},"opacity"));
                    Numeric("旋转",items.Select(e=>e.Rotation).ToArray(),-180,180,0,"°",v=>EachItem(e=>e with{Rotation=v},"rotation"));
                    if(lane==Lane.Title)Numeric("字号",items.Select(e=>e.Title.Size).ToArray(),8,300,66,"",v=>EachItem(e=>e with{Title=e.Title with{Size=v}},"size"));
                }
                if(!items[0].AudioOnly)Check("隐藏",items.All(e=>e.Hidden),v=>EachItem(e=>e with{Hidden=v},null));
            }
            Rule();
        }
        if(SelectionScope!=null)ActionButton("arrowUpRight","导出选区",ExportSelection);
        if(copiedScene!=null||copiedItem!=null||copiedCaption!=null)ActionButton("paste","粘贴属性…",()=>PasteObject(true));
        ActionButton("trash","删除选择",()=>DeleteObject(this,new()));
        ActionButton("close","取消选择",Deselect);
        RefreshSelection();
    }
    private void BatchCaption(Pick[] group)
    {
        var lines=group.Select(p=>captions[p.Index]).ToArray();
        Help(string.Join("   ·   ",lines.Take(3).Select(c=>c.Text.Split('\n')[0])));
        CaptionStyles(group.Select(p=>p.Index).ToArray());
    }
    private void RemoveMany()
    {
        if(movie==null)return;
        try
        {
            var values=batch.ToArray();var film=ResolveAutomatic(movie,values);
            var cues=values.Where(p=>p.Kind==SelectKind.Caption).Select(p=>p.Index).ToHashSet();
            if(cues.Count>0)film=film.WithSubtitles(captions.Where((_,i)=>!cues.Contains(i)));
            foreach(var keys in values.Where(p=>p.Kind==SelectKind.Key).GroupBy(p=>p.Scene))
            {
                var blocked=keys.Select(p=>p.Index).ToHashSet();var e=film.Scenes[keys.Key].Edit;
                film=film.Update(keys.Key,e with{HintBlocks=e.HintBlocks.Where((_,i)=>!blocked.Contains(i)).ToArray()});
            }
            foreach(var p in values.Where(p=>p.Kind==SelectKind.Camera))
                film=film.Update(p.Index,film.Scenes[p.Index].Edit with{Style=SceneStyle.From(film.StyleAt(p.Index) with{Camera=false})});
            var items=values.Where(p=>p.Kind==SelectKind.Element).Select(p=>p.Index).ToHashSet();
            film=film with{Items=film.Items.Where((_,i)=>!items.Contains(i)).ToArray()};
            var parts=values.Where(p=>p.Kind==SelectKind.Scene).Select(p=>TimingOf(film,p)!.Value).ToArray();
            if(parts.Length>0)film=film.Remove(parts);
            if(TrackProtection.Conflict(movie,film) is {} locked)
            {Notify("该操作会改变已锁定的「"+laneNames[(int)locked]+"」轨道。");return;}
            double at=values.Select(p=>TimingOf(movie,p)!.Value.Start).Min();
            ForgetMany();picked=default;pane=Pane.Canvas;
            Apply(film,at,$"已删除 {values.Length} 项。");
        }
        catch(InvalidOperationException ex){Notify(ex.Message);}
    }
}
