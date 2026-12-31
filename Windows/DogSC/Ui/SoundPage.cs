using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using static DogSC.Windows.StudioKit;

namespace DogSC.Windows;

public partial class MainWindow
{
    private bool favoriteMusic;
    private void MusicShelf()
    {
        if(movie==null)return;
        var favorites=FavoriteAssets();
        ShelfTools.Children.Add(Sky.Icon(favoriteMusic?"starFilled":"star","只看收藏",()=>{favoriteMusic=!favoriteMusic;RebuildShelf();},16,29)
            .Tone(favoriteMusic?"Accent":"Muted"));
        ShelfTools.Children.Add(Sky.Button("导入",()=>ChooseAssets(true),"Soft","plus"));
        int count=0;
        void Group(string heading,IEnumerable<Asset> items,Lane lane)
        {
            var group=items.Where(a=>!favoriteMusic||Starred(a.File)).ToList();
            if(group.Count==0)return;
            Shelf.Children.Add(Sky.Label(heading,12,"Muted",true).Space(2,3,0,9));
            foreach(var a in group)Shelf.Children.Add(MusicCard(a,lane));
            count+=group.Count;
        }
        try
        {
            var builtin=Soundtrack.Library.Select(s=>
            {
                var a=GetAsset(Soundtrack.Get(s.Key),s.Label);
                a.Duration=s.Seconds;if(a.End<=a.Start)a.End=s.Seconds;
                return a;
            }).ToArray();
            Group("原创配乐",builtin.Take(2),Lane.Music);Group("短音效",builtin.Skip(2),Lane.Audio);
        }
        catch(Exception ex){Shelf.Children.Add(Sky.Hint("内置音频无法读取。"+ex.Message));}
        var local=ProjectAssets().Where(a=>a.Sound).Concat(favorites.Where(a=>a.Sound))
            .Where(a=>Soundtrack.Reference(AssetOrigin(a.File))==null).DistinctBy(a=>AssetOrigin(a.File),MediaIndex.Paths);
        Group("本地音频",local,Lane.Music);
        if(count==0)Shelf.Children.Add(Sky.Hint("移到音频上方，用星标收藏。"));
        var list=movie.Items.Select((item,i)=>(item,i)).Where(p=>p.item.AudioOnly).OrderBy(p=>p.item.Start).ToArray();
        if(list.Length==0)return;
        Shelf.Children.Add(Sky.Rule());
        foreach(var (item,i) in list)
        {
            var b=Sky.LinkRow(item.Label,Stamp(item.Start),item.Kind==ElementKind.Narration?"microphone":"note",
                ()=>PickObject(new(SelectKind.Element,i),item.Start));
            b.ToolTip=item.Label;Shelf.Children.Add(b);
        }
    }

    private FrameworkElement MusicCard(Asset a,Lane lane)
    {
        var area=new AssetStrip(a){InMusicShelf=true,Height=25};
        var timer=Sky.Label("",12,"Muted",true);
        void Label()=>timer.Text=a.Duration>0?TimeSpan.FromSeconds(a.Length).ToString(@"mm\:ss"):"···";
        Label();
        bool star=Starred(a.File);
        var favorite=Sky.Icon(star?"starFilled":"star",star?"取消收藏":"收藏",()=>Favorite(a),13,20).Tone(star?"Accent":"Muted");
        favorite.Content=new Border{Width=18,Height=18,CornerRadius=new(9),Child=new Symbol(star?"starFilled":"star",12,star?"Inverse":"Body")}
            .Paint(star?"Accent":"Raised");
        favorite.Padding=new(0);favorite.Visibility=Visible(star);
        var play=Sky.Icon("play","试听",()=>AuditionAsset(a,area,false),12,26).Tone("Accent").Paint("Wash");
        var add=Sky.Icon("plus",lane==Lane.Music?"在播放头添加配乐":"在播放头添加音效",()=>PlaceAsset(a,position,lane),15,24).Tone("Mark");
        area.PlayChanged=on=>play.Content=new Symbol(on?"pause":"play",12,"Accent");
        var name=Sky.Button(a.Title,()=>AuditionAsset(a,area,true),"Bare");
        name.Content=Sky.Label(a.Title,13,"Ink",true);name.HorizontalContentAlignment=HorizontalAlignment.Left;
        name.ToolTip="在监视器试听和选段";DragSourceName(name,a);
        var head=new DockPanel();
        var right=Sky.Row(favorite,timer.Space(5,0,6),add);
        DockPanel.SetDock(right,Dock.Right);head.Children.Add(right);head.Children.Add(play);head.Children.Add(name.Space(5));
        var card=new Border{CornerRadius=new(12),Padding=new(10,6,9,8),Child=Sky.Column(head,area.Space(5,1,6))}.Paint("Well").Space(0,0,0,10);
        card.MouseEnter+=(_,_)=>{favorite.Visibility=Visibility.Visible;hoverAsset=a;};
        card.MouseLeave+=(_,_)=>{favorite.Visibility=Visible(star);hoverAsset=null;};
        area.Play+=()=>AuditionAsset(a,area,false,a.Playhead);
        area.Changed+=()=>{SyncAsset(a);Label();};
        area.Loaded+=async (_,_)=>{await LoadAsset(a);Label();area.InvalidateVisual();Rail.SetWave(a.File,a.Wave,a.Duration);};
        return card;
    }

    private readonly HashSet<string> foldedAudio=["播放设置"];
    private void AudioSection(string label,string icon,Action controls)
    {
        bool folded=foldedAudio.Contains(label);
        var header=Sky.Button(label,()=>
        {
            if(!foldedAudio.Remove(label))foldedAudio.Add(label);
            RebuildInspector();
        },"Bare");
        header.HorizontalContentAlignment=HorizontalAlignment.Stretch;header.Padding=new(0);
        header.Content=Sky.Pair(Sky.Row(new Symbol(icon,16,"Ink"),Sky.Label(label,13,"Ink",true).Space(8)),
            new Symbol(folded?"chevron":"chevronDown",12,"Muted"),32);
        header.Height=34;
        Append(header.Space(0,3,0,4));
        if(!folded)controls();
    }
    private void AudioElementPage(Element item)
    {
        InspectorTitle.Text="音乐与音效";
        var description=Sky.Label(movie?.MediaLabel(item.File!)??item.Label,12,"Muted",true);
        description.ToolTip=item.File;
        Append(description.Space(0,0,0,9));
        void Edit(Func<AudioStyle,AudioStyle> change,string? merge=null)=>AdjustElement(e=>e with {Audio=change(e.Audio)},merge);
        var defaults=AudioStyle.Defaults(item.Kind,item.Length);
        AudioSection("类型","list",()=>
        {
            ElementKind[] kinds=[ElementKind.Music,ElementKind.Narration,ElementKind.Audio];
            Append(Sky.Segments(["音乐","旁白","音效"],Array.IndexOf(kinds,item.Kind),i=>
            {
                var next=item with {Kind=kinds[i],Audio=item.Audio with{Voice=kinds[i]==ElementKind.Narration||
                    item.Origin?.Microphone==true,Duck=kinds[i]==ElementKind.Narration?0:item.Audio.Duck}};
                if(movie!.Tracks.CanEdit(next.Lane)){Rail.Collapsed.Remove(next.Lane);AdjustElement(_=>next);}
                else {Notify("目标轨道已锁定。");RebuildInspector();}
            },30));
        });
        Rule();
        AudioSection("音量","speaker",()=>
        {
            Percent("音量",item.Audio.Gain,defaults.Gain,v=>Edit(a=>a with {Gain=v},"soundLevel"),0,Math.Max(1,item.Audio.Gain));
            Check("静音",item.Muted,b=>AdjustElement(e=>e with {Muted=b}));
            if(item.Kind!=ElementKind.Narration)
            {
                var dip=Sky.Option("有人说话时自动压低",item.Audio.Duck>0,b=>Edit(a=>a with{Duck=b?.7:0}));
                dip.ToolTip="根据字幕和未静音的旁白片段压低音量";Append(dip);
            }
        });
        Rule();
        AudioSection("进入与退出","swap",()=>
        {
            Value("淡入",item.Audio.FadeIn,0,Math.Max(5,item.Audio.FadeIn),defaults.FadeIn,v=>Edit(a=>a with {FadeIn=v},"fadeIn")," s",2);
            Value("淡出",item.Audio.FadeOut,0,Math.Max(5,item.Audio.FadeOut),defaults.FadeOut,v=>Edit(a=>a with {FadeOut=v},"fadeOut")," s",2);
        });
        Rule();
        AudioSection("播放设置","speed",()=>
        {
            Percent("声像",item.Audio.Pan,0,v=>Edit(a=>a with {Pan=v},"pan"),-1,1);
            Check("循环播放",item.Audio.Loop,b=>Edit(a=>a with {Loop=b}),"延长音频片段后，自动从头播放。");
            Value("速度",item.Speed,.25,4,1,x=>AdjustElement(e=>e with{Speed=x},"soundRate"),"×",2,.05);
            TimingControls();
        });
        if(item.Origin!=null)AudioLink(picked);
        Append(Wide("trash","删除音频",()=>DeleteObject(this,new())).Tone("Signal").Space(0,7));
    }
    private void SoundPage()
    {
        if(movie==null)return;
        var mix=movie.Sound;var fx=mix.Fx;
        void Change(Func<SoundFx,SoundFx> f,string? key=null)=>AdjustSound(a=>a with {Fx=f(a.Fx)},key);
        void Channel(int channel,string label,bool on,int value,double gain,double reset,Action<bool> enabled,Action<int> choice,Action<double> level)
        {
            var picker=EffectChoice(channel,label,value,choice);
            var play=Sky.Icon("play","试听"+label,()=>SampleEffect(channel,value),12,22).Tone("Accent").Paint("Wash");
            Append(Sky.Pair(Sky.Label(label,13,"Body",true),Sky.Row(picker,play.Space(5,0,9),Sky.Toggle(on,enabled,label)),34));
            if(on)Percent("音量",gain,reset,level);
            if(on&&channel==2&&!movie.Scenes.Any(s=>s.Edit.HintBlocks.Any(k=>k.Kind==HintKind.Typing)))
                Help("当前剪辑没有打字记录。下次录制前可打开「记录键盘提示」。");
        }
        var hasSystem=movie.Scenes.Any(s=>s.Source.SystemAudio!=null||s.Source.Video.HasAudio&&!s.Source.HasSeparateAudio);
        var hasMic=movie.Scenes.Any(s=>s.Source.Microphone!=null);
        if(hasSystem)
        {
            Percent(hasMic?"系统声音":"原声",mix.SystemVolume,1,v=>AdjustSound(a=>a with {SystemVolume=v},"sysVolume"),0,2);
            Check(hasMic?"系统声音静音":"原声静音",mix.SystemMute,v=>AdjustSound(a=>a with{SystemMute=v}));
        }
        if(hasMic)
        {
            Percent("麦克风",mix.MicVolume,1,v=>AdjustSound(a=>a with {MicVolume=v},"micVolume"),0,2);
            Check("麦克风静音",mix.MicMute,v=>AdjustSound(a=>a with{MicMute=v}));
            Value("麦克风延时",mix.MicDelay*1000,-5000,5000,0,v=>AdjustSound(a=>a with {MicDelay=v/1000},"delay"),"ms",0,10,80);
        }
        if(hasSystem||hasMic)Rule();
        Channel(0,"运镜音效",fx.Motion,fx.MoveStyle,fx.MoveLevel,.55,
            v=>Change(f=>f with{Motion=v}),i=>Change(f=>f with{MoveStyle=i}),v=>Change(f=>f with{MoveLevel=v},"fxMotion"));
        Channel(1,"鼠标点击声",fx.Click,fx.ClickStyle,fx.ClickLevel,.4,
            v=>Change(f=>f with{Click=v}),i=>Change(f=>f with{ClickStyle=i}),v=>Change(f=>f with{ClickLevel=v},"fxClick"));
        Channel(2,"打字声",fx.Typing,fx.KeyStyle,fx.KeyLevel,.45,
            v=>Change(f=>f with{Typing=v}),i=>Change(f=>f with{KeyStyle=i}),v=>Change(f=>f with{KeyLevel=v},"fxKey"));
        Rule();
        Check("声音响度自适应",mix.Adaptive,SetAdaptive,"提升偏轻的录音并保护混音峰值。");
        Check("统一导出响度",mix.MatchLoudness,b=>AdjustSound(s=>s with{MatchLoudness=b}),"按导出范围的最终混音统一调整，目标约 −16 LUFS。");
        Check("全片静音",mix.Mute,v=>AdjustSound(a=>a with {Mute=v}));
        if(mix.ExtraAudio!=null)
        {
            Percent("附加音轨",mix.ExtraVolume,.4,v=>AdjustSound(a=>a with {ExtraVolume=v},"extraGain"),0,2);
            ActionButton("trash","移除附加音轨",()=>AdjustSound(a=>a with {ExtraAudio=null,ExtraStart=0}));
        }
        ActionButton("note","配乐和音效",()=>ShowPage(DrawerPage.Music));
    }
    internal void SetAdaptive(bool value)
    {
        Prefs.Adaptive=value;Prefs.Save();AdjustSound(a=>a with{Adaptive=value});
    }
}
