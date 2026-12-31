using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using static DogSC.Windows.StudioKit;

namespace DogSC.Windows;

public partial class MainWindow
{
    private Slider? timeZoom;
    private Button? toolPlus,aiTool,voiceTool,magnetButton,skimButton,trackMenu,splitButton,freezeTool,duplicateTool,deleteTool;
    private readonly List<Button> modes=[],visuals=[];
    private readonly string[] laneNames=["按键","标题","叠加","字幕","效果","画面","运镜","3D","摄像头","声音","配乐","旁白"];
    private static Border Palette(params UIElement[] items)=>new Border{Child=Sky.Row(items),CornerRadius=new(9),
        Padding=new Thickness(2),VerticalAlignment=VerticalAlignment.Center}.Paint("InsetFill");
    private void SetupTrackButtons()
    {
        foreach(var (symbol,label) in new[]{("select","选择    A"),("scissors","刀片    B"),("move","平移    H")})
        {
            int i=modes.Count;modes.Add(Sky.Icon(symbol,label,()=>SetTool((TimelineTool)i),17,32));
            modes[i].Height=25;
        }
        ToolsChoice.Children.Add(Palette(modes.ToArray()).Space(0,0,9));
        void Left(UIElement element)=>TrimTools.Children.Add(element);
        Left(Divider());Left(splitButton=Sky.Icon("scissors","在播放头分割    S",SplitSelected,16,31));
        Left(freezeTool=Sky.Icon("freezeFrame","在播放头定格    默认 2 秒",FreezeFrame,17,31));
        Left(duplicateTool=Sky.Icon("duplicate","复制所选片段   Ctrl + D",DuplicateObject,16,31));
        Left(deleteTool=Sky.Icon("trash","删除   D",()=>DeleteObject(this,new()),16,31));
        Left(bookmarkTool=Sky.Icon("bookmark","录制标记",MarkerList,16,31));
        void Insert(UIElement e)=>AddTools.Children.Add(e);
        Insert(toolPlus=Sky.Icon("plus","添加",()=>AddMenu(toolPlus!),17,31));
        Insert(voiceTool=Sky.Icon("microphone","录制旁白",()=>VoiceMenu(voiceTool!),16,31));
        Insert(Divider());
        Insert(aiTool=Sky.Button("AI 剪辑",QuickAsk,"Bare","sparkle",18));
        aiTool.Width=80;aiTool.ToolTip="AI 剪辑   Ctrl + K";
        ((Symbol)((StackPanel)aiTool.Content).Children[0]).Tone("Accent");
        void Right(UIElement e)=>RailRight.Children.Add(e);
        visuals.Add(Sky.Icon("image","缩略图",()=>{Prefs.WaveMode=false;ConfigureTracks();},17,32));
        visuals.Add(Sky.Icon("waveform","波形",()=>{Prefs.WaveMode=true;ConfigureTracks();},17,32));
        foreach(var b in visuals)b.Height=25;
        Right(Palette(visuals.ToArray()).Space(0,0,4));
        Right(magnetButton=Sky.Icon("magnet","吸附    N",()=>{Prefs.Snap=!Prefs.Snap;ConfigureTracks();},16,31));
        Right(skimButton=Sky.Icon("eye","悬停预览",()=>{Prefs.Skim=!Prefs.Skim;ConfigureTracks();},17,30));
        Right(Divider());
        Right(fitTool=Sky.Icon("fit","显示全片",()=>Rail.SetZoom(1,position),16,29));
        Right(Sky.Icon("minus","缩小时间线",()=>Rail.SetZoom(Rail.Zoom/1.5,position),15,25));
        timeZoom=StudioKit.Slider(0,1,0,v=>
        {
            if(!scrollUpdating)Rail.SetZoom(Math.Pow(Rail.MaximumZoom,v),position);
        });
        timeZoom.Width=102;Right(timeZoom);
        Right(Sky.Icon("plus","放大时间线",()=>Rail.SetZoom(Rail.Zoom*1.5,position),15,25));
        Right(trackMenu=Sky.Icon("keyboard","快捷键",()=>Settings(this,3),16,30));
        SetTool(TimelineTool.Select);ConfigureTracks();
        Rail.Picked+=PickObjectAt;
        Rail.Many+=PickMany;
        Rail.Split+=(target,time)=>{PickObject(target,time);SplitSelected();};
        Rail.Moved+=EditTiming;
        Rail.Created+=CreateRange;
        Rail.ContextRequested+=TrackContext;
        Rail.AssetDropped+=(item,t,lane)=>_ = PlaceGroupAsync(drawer==DrawerPage.Media?Chosen(item):[item],t,lane);
        Rail.ElementDropped+=(item,t)=>{if(movie!=null&&t<movie.Length-.015)AddItem(item.Shift(t-item.Start) with {End=Math.Min(movie.Length,t+item.Length)});};
        Rail.FilesDropped+=async (files,t,lane)=>
        {
            if(files.All(f=>f.EndsWith(ProjectFile.Extension,StringComparison.OrdinalIgnoreCase)))
            {await ImportProjectsAsync(files);return;}
            foreach(var path in files)
            {
                if(path.EndsWith(ProjectFile.Extension,StringComparison.OrdinalIgnoreCase)){await ImportProjectAsync(path);continue;}
                if(path.EndsWith(".srt",StringComparison.OrdinalIgnoreCase)){await LoadSrtAsync(path);continue;}
                try
                {
                    var item=GetAsset(path);await ProbeAsset(item,lifetime.Token);
                      await PlaceAssetAsync(item,t,lane);t+=item.Length;
                }
                catch(Exception ex){Problem(ex);return;}
            }
        };
        Rail.Hover+=t=>pasteAt=t;
        Rail.SkimRequested+=SkimAt;
        Rail.LockRequested+=ToggleTrackLock;
        Rail.LaneMenu+=TracksMenu;
        Rail.RowMenu+=TrackActions;
        Rail.FlipWave+=()=>{Prefs.WaveMode=!Prefs.WaveMode;ConfigureTracks();};
        timeZoom.MouseDoubleClick+=(_,e)=>{e.Handled=true;Rail.SetZoom(1,position);};
        Rail.Merge+=MergeAt;
        Rail.Lifted+=(index,t,layer)=>LiftScene(index,t,false,layer);
        Rail.Lowered+=(index,t)=>_ = LowerLayerAsync(index,t);
        Deactivated+=(_,_)=>Rail.CancelDrag();
    }
    private void PickObjectAt(Pick target,double time)=>PickObject(target,time);
    private void SetTool(TimelineTool t)
    {
        Rail.Tool=t;
        for(int i=0;i<modes.Count;i++)
        {
            if(i==(int)t)modes[i].Paint("Raised").Tone("Ink");
            else {modes[i].Background=Brushes.Transparent;modes[i].Tone("Muted");}
        }
    }
    private void ConfigureTracks()
    {
        Rail.WaveMode=Prefs.WaveMode;Rail.Magnet=Prefs.Snap;Rail.ShowKeys=Prefs.ShowKeys;Rail.Skim=Prefs.Skim;
        Rail.BuildTracks();
        for(int i=0;i<visuals.Count;i++)
        {
            var b=visuals[i];
            if(i==(Prefs.WaveMode?1:0))b.Paint("Raised").Tone("Ink");
            else {b.Background=Brushes.Transparent;b.Tone("Muted");}
        }
        void Accent(Button? b,bool selected)
        {
            if(b==null)return;
            b.Tone(selected?"Accent":"Muted");if(selected)b.Paint("Wash");else b.Background=Brushes.Transparent;
        }
        Accent(magnetButton,Prefs.Snap);Accent(skimButton,Prefs.Skim);
        if(IsLoaded)Prefs.Save();
    }
    private void SyncTimeZoom()
    {
        if(timeZoom==null)return;
        timeZoom.Value=Rail.MaximumZoom>1?Math.Log(Rail.Zoom)/Math.Log(Rail.MaximumZoom):0;
        timeZoom.IsEnabled=Rail.MaximumZoom>1;
    }
    private void UpdateToolSpacing()
    {
        if(timeZoom==null)return;
        timeZoom.Width=ActualWidth>1170?105:64;
        trackMenu!.Visibility=Visible(ActualWidth>1000);
        duplicateTool!.Visibility=freezeTool!.Visibility=Visible(ActualWidth>955);
        splitButton!.Visibility=deleteTool!.Visibility=Visible(ActualWidth>898);
        if(assistantRunning)
        {
            aiTool!.Width=ActualWidth<980?27:80;
            if(aiTool.Width<50&&aiTool.Content is not ActivityBars||aiTool.Width>50&&aiTool.Content is not StackPanel)ShowAssistantControl(true);
            return;
        }
        if(ActualWidth<980)
        {
            aiTool!.Content=new Symbol("sparkle",18,"Accent");aiTool.Width=27;
        }
        else if(aiTool!.Content is Symbol)
        {
            aiTool.Content=Sky.Row(new Symbol("sparkle",18,"Accent").Space(0,0,7),Sky.Label("AI 剪辑",13,"Ink",true));aiTool.Width=80;
        }
    }
    private void CreateRange(Lane lane,SpanTime range)
    {
        if(movie==null)return;
        if(lane==Lane.Caption)
        {
            Seek(range.Start);InsertCaption(range.End);return;
        }
        if(lane is Lane.Zoom or Lane.Tilt)AddMotion(lane==Lane.Tilt,span:range);
        else if(lane==Lane.Title)AddItem(TitleItem(0,range.Start,range.End));
        else if(lane==Lane.Effect)AddItem(new(ElementKind.Spotlight,range.Start,range.End,new(.3,.3,.4,.4)));
    }
    private void FreezeFrame()
    {
        if(movie==null||!movie.Tracks.CanEdit(Lane.Picture))return;
        int n=cursor.Index+(cursor.Local<1d/Current.Source.Video.Fps?0:1);
        var f=movie.Freeze(position);
        picked=new(SelectKind.Scene,n);pane=Pane.Clip;
        Apply(f,f.Start(n),"已定格 2 秒。拖动右边缘调整时长。");
    }
    internal void MergeAt(int i)
    {
        if(movie==null)return;
        if(movie.MissingAt(i) is not double gap){Notify("请先解锁，确认原素材、速度及外观一致。");return;}
        var next=movie.JoinAt(i);
        if(TrackProtection.Conflict(movie,next) is {} locked)
        {Notify($"请先解锁「{laneNames[(int)locked]}」。");return;}
        picked=new(SelectKind.Scene,i-1);
        Apply(next,position,gap>.0001?$"已恢复 {gap:0.##} 秒原始画面。":"已合并切口。");
    }
    internal void ToggleTrackLock(Lane lane)
    {
        if(movie==null)return;
        var state=movie.Tracks.Toggle(lane,true);
        SetLocks(state.Locked);
        Notify(state.CanEdit(lane)?"轨道已解锁。":"轨道已锁定。");
    }
    private void SetLocks(Lane[] locked)
    {
        if(movie==null)return;
        movie=movie with {Tracks=movie.Tracks with{Locked=locked}};
        if(saved!=null)saved=saved with {Tracks=saved.Tracks with{Locked=locked}};
        Rail.Update(movie,false);RefreshState();RebuildInspector();
    }
    private void TracksMenu()
    {
        if(movie==null)return;
        var panel=MenuAt(ToolsChoice,268,true);
        void Render()=>panel.Page("轨道",s=>
        {
            var unlock=Sky.Button("全部解锁",()=>{SetLocks([]);Render();},"Tool","shield");
            unlock.IsEnabled=movie.Tracks.Locked.Length!=0;
            s.Children.Add(unlock);
            foreach(var lane in Enum.GetValues<Lane>())
            {
                bool shown=!Rail.Collapsed.Contains(lane)&&Rail.Includes(lane);
                var toggle=Sky.Toggle(shown,b=>
                {
                    if(lane==Lane.Picture)return;
                    if(b){if(lane==Lane.Keys){Prefs.ShowKeys=true;ConfigureTracks();}Rail.Reveal(lane);}
                    else {Rail.Collapsed.Add(lane);Rail.BuildTracks();}
                });
                toggle.IsEnabled=lane!=Lane.Picture;
                var lockButton=Sky.Icon(movie.Tracks.CanEdit(lane)?"shield":"pin","切换锁定",()=>{ToggleTrackLock(lane);Render();},16);
                var more=Sky.Icon("ellipsis","轨道操作",()=>{panel.Close();TrackActions(lane,0);},16);
                s.Children.Add(Sky.Pair(Sky.Label(laneNames[(int)lane],13,"Ink",true),Sky.Row(more,lockButton,toggle.Space(8)),35));
            }
        });
        Render();panel.Present();
    }
    private void AddMenu(FrameworkElement anchor)=>Options(anchor,[
        new("导入素材…",ImportAssets,"folderAdd","Ctrl + I"),
        new("在播放头定格",FreezeFrame,"freezeFrame"),
        new("在播放头插入黑场",()=>InsertBlank(position),"noFrame"),
        new("添加缩放",()=>AddMotion(false),"target"),
        new("添加屏幕 3D",()=>AddMotion(true),"cube"),
        new("标题",()=>ShowPage(DrawerPage.Titles),"text"),
        new("添加贴图",()=>ChooseAssets(false,true),"photoAdd"),
        new("柔化或突出",()=>EffectsMenu(toolPlus!),"spotlight"),
        new("添加字幕",()=>NewCaption(this,new()),"subtitle"),
        new("录制旁白",()=>VoiceMenu(voiceTool!),"microphone"),
        new("添加摄像头视频…",()=>AddOverlay(this,new()),"camera"),
        new("添加标记",()=>AddMarker(this,new()),"bookmark",BindingText(EditCommand.Marker))],266,true);
    private void TrackContext(Pick target,double time)
    {
        if(movie==null)return;
        var spans=SelectedTimes(target,time);
        bool hasRange=Rail.Range is {} range&&time>=range.Start&&time<=range.End;
        bool deferred=!batch.Contains(target)&&(playing||hasRange);
        if(!deferred&&!batch.Contains(target))PickObject(target,time);
        var rows=new List<OptionRow>();
        if(target.Kind==SelectKind.Scene)
        {
            rows.Add(new("片段速度",()=>Options(toolPlus!,Speeds.Select(n=>new OptionRow($"{n:0.##}×",()=>SetSpeed(n),Selected:Math.Abs(Current.Edit.Speed-n)<.001)),160,true),"speed"));
            rows.Add(new("在播放头定格",FreezeFrame,"freezeFrame"));
            if(movie.MissingAt(target.Index) is double gap)rows.Add(new(gap>.0001?$"恢复 {gap:0.##} 秒":"与上一段合并",()=>MergeAt(target.Index),"converge"));
            rows.Add(new("在此插入素材",()=>ShowPage(DrawerPage.Media),"mediaLibrary"));
            rows.Add(new("复制到画面叠加",()=>LiftScene(target.Index,time,true),"overlayStack",Enabled:movie.Tracks.CanEdit(Lane.Overlay)));
            if(movie.Scenes.Length>1)rows.Add(new("移到画面叠加",()=>LiftScene(target.Index,movie.Start(target.Index),false),"layers",
                Enabled:movie.Tracks.CanEdit(Lane.Overlay)&&movie.Tracks.CanEdit(Lane.Picture)));
        }
        if(target.Kind==SelectKind.Element&&movie.Items[target.Index].Lane==Lane.Overlay)
            rows.Add(new("移到主轨",()=>_ = LowerLayerAsync(target.Index,movie.Items[target.Index].Start),"film",
                Enabled:movie.Tracks.CanEdit(Lane.Overlay)&&movie.Tracks.CanEdit(Lane.Picture)));
        if(SoundAction(target) is {} association)rows.Add(association);
        if(target.Kind!=SelectKind.None)
        {
            rows.AddRange([new("分割",SplitSelected,"scissors",BindingText(EditCommand.Split)),new("复制",CopyObject,"duplicate",BindingText(EditCommand.Copy)),
                new("剪切",CutObject,"scissors",BindingText(EditCommand.Cut)),new("创建副本",DuplicateObject,"duplicate",BindingText(EditCommand.Duplicate)),
                new("删除",()=>DeleteObject(this,new()),"trash",BindingText(EditCommand.Remove))]);
        }
        rows.Add(new("粘贴",()=>PasteObject(targetTime:time),"paste",BindingText(EditCommand.Paste),Enabled:copiedBatch!=null||copiedItem!=null||copiedScene!=null||copiedCaption!=null||copiedHint!=null));
        int count=Applicable().Length;
        rows.Add(new("粘贴属性…",()=>PasteAttributes(),"sliders",BindingText(EditCommand.PasteAttributes),Enabled:count>0));
        if(target.Kind==SelectKind.Scene&&copiedScene!=null)
            rows.Add(new("仅粘贴…",()=>Options(toolPlus!,sceneGroups.Select(g=>new OptionRow(g.Title,()=>PasteAttributes(g.Value),"sliders",$"{count} 段")),274,true),
                "paste",count>0?$"{count} 段":"没有可用目标",Enabled:count>0));
        rows.Add(new("在此添加",()=>AddMenu(toolPlus!),"plus"));
        var context=new ContextMenu{FontFamily=Sky.Family,FontSize=13,Background=Sky.Ink("Sheet"),Foreground=Sky.Ink("Ink")};
        foreach(var row in rows)
        {
            var button=new MenuItem{Header=row.Title,InputGestureText=row.Hint,Icon=new Symbol(row.Icon,16,"Body"),IsEnabled=row.Enabled};
            button.Click+=(_,_)=>
            {
                if(deferred)PickObject(target,time);
                row.Handler();
            };
            context.Items.Add(button);
        }
        var preview=PreviewActions(spans,hasRange||spans.Length>1?"预渲染所选范围":"预渲染此片段");
        if(preview.Length>0)context.Items.Add(new Separator());
        foreach(var row in preview)
        {
            var button=new MenuItem{Header=row.Title,Icon=new Symbol(row.Icon,16,"Body")};
            button.Click+=(_,_)=>row.Handler();context.Items.Add(button);
        }
        context.PlacementTarget=Rail;context.IsOpen=true;
    }
}
