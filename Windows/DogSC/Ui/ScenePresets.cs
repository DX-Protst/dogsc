using System.Windows;
using System.Windows.Controls;

namespace DogSC.Windows;

internal sealed record ScenePreset(string Name,Layout View,Mix Sound)
{
    public Guid Id {get;init;}=Guid.NewGuid();
    public bool HasCrop=>View.Decor.Crop is {} crop&&crop!=UnitRect.Full;

    // The programme has one output ratio. Clip style, including the crop, belongs
    // only to the selected occurrences even when they refer to the same recording.
    internal Movie Apply(Movie film,int[] indices,string? background)
    {
        if(indices.Length==0||indices.Any(i=>i<0||i>=film.Scenes.Length))return film;
        var slots=indices.Distinct().ToArray();
        var all=slots.Length==film.Scenes.Length;
        var scenes=film.Scenes.ToArray();
        foreach(int index in slots)
        {
            var scene=scenes[index];var current=film.StyleAt(index);
            var look=View;
            if(look.Decor.Picture!=null)
            {
                var decor=look.Decor;var prior=current.Decor;
                if(background!=null)look=look with{Decor=decor with{Picture=background}};
                else look=look with{Background=current.Background,Decor=decor with{Picture=prior.Picture,
                    Kind=prior.Kind,Angle=prior.Angle,Blur=prior.Blur,End=prior.End,Third=prior.Third,
                    PatternSize=prior.PatternSize,Intensity=prior.Intensity}};
            }
            if(scene.Source.Video.IsPicture||scene.Edit.Motion!=null)
                look=look with{Decor=look.Decor with{Crop=current.Decor.Crop}};
            scenes[index]=scene with{Edit=scene.Edit with{Style=SceneStyle.From(look),PresetId=Id}};
        }
        return film with
        {
            Scenes=scenes,View=film.View with{Aspect=View.Aspect,Hints=all?View.Hints:film.View.Hints,
                Opening=all?View.Opening:film.View.Opening},
            Sound=all?film.Sound with{Fx=Sound.Fx}:film.Sound
        };
    }
}
internal static class Looks
{
    public static Layout Default()=>new(Inset:100d/1080,Background:"0F0F0F",CaptionSize:.03,ClickRings:true)
    {
        Decor=new(Backdrop.Grid,"555555",Angle:0,Intensity:.67,Radius:24,Shadow:.28),ContinuousMotion=true,
        Caption=new(Margin:.05,Alpha:1),Pip=new(Shape.Circle,Shadow:.27,Border:3)
    };
}

public partial class MainWindow
{
    private Guid? activePreset;
    private ScenePreset? snapshot;
    private ScenePreset? CurrentPreset
    {
        get
        {
            if(movie==null||cursor.Index>=movie.Scenes.Length)return null;
            var id=movie.Scenes[cursor.Index].Edit is {Style:not null,PresetId:{} slot}?slot:activePreset;
            return Prefs.Presets.Find(p=>p.Id==id);
        }
    }
    private ScenePreset? DefaultPreset=>Prefs.Presets.Find(p=>p.Name==Prefs.Starred);
    internal Movie NewFilm(Movie film)
    {
        var preset=DefaultPreset;
        if(preset!=null)
            try{ProjectFile.ValidateOptions(preset.View,preset.Sound);}
            catch(InvalidDataException){preset=null;}
        var view=preset?.View??Looks.Default();
        if(view.Decor.Picture!=null&&!File.Exists(view.Decor.Picture))
        {
            var fallback=Looks.Default();
            view=view with{Background=fallback.Background,Decor=view.Decor with{Kind=fallback.Decor.Kind,
                Picture=null,End=fallback.Decor.End,Intensity=fallback.Decor.Intensity}};
        }
        if(preset==null||Prefs.UsePresetCrop!=preset.Id)view=view with{Decor=view.Decor with{Crop=null}};
        if(film.Scenes.All(s=>s.Source.Input==null&&s.Source.Clicks.Length==0))view=view with{ClickRings=false};
        var sound=preset?.Sound??new();
        return film with{View=view,Sound=sound with{Adaptive=Prefs.Adaptive||sound.Adaptive},Output=Prefs.DefaultExport};
    }
    private ScenePreset SettingsOf(string name,Guid id)
    {
        var style=SceneStyle.From(ViewAtHead);
        var view=style.Apply(Looks.Default()) with{Aspect=ViewAtHead.Aspect,Opening=ViewAtHead.Opening,Hints=ViewAtHead.Hints};
        var sound=movie!.Sound with{ExtraAudio=null,ExtraStart=0,MicDelay=0};
        return new(name,view,sound){Id=id};
    }
    private void UpdatePresetLabel()
    {
        var p=CurrentPreset;
        bool changed=p!=null&&snapshot?.Id==p.Id&&snapshot!=SettingsOf(p.Name,p.Id);
        SceneName.Text=p==null?"场景预设":p.Name+(changed?"  •":"");
        ScenesButton.ToolTip=changed?"场景预设已修改":p?.Name??"场景预设";
    }
    internal async Task<ScenePreset> StorePreset(string name,ScenePreset? updating,CancellationToken ct)
    {
        name=name.Trim();
        if(movie==null||name.Length==0||name.Length>64)throw new InvalidOperationException("请输入预设名称。");
        if(Prefs.Presets.Any(p=>p.Id!=updating?.Id&&p.Name.Equals(name,StringComparison.CurrentCultureIgnoreCase)))
            throw new InvalidOperationException("这个名称已存在，请换一个名称。");
        var current=SettingsOf(name,updating?.Id??Guid.NewGuid());
        var stored=current;
        if(current.View.Decor.Picture is {} source)
        {
            string home=Directory.CreateDirectory(Path.Combine(Interactive?Preferences.Root:Soundtrack.Root,"场景背景")).FullName;
            var dest=Path.Combine(home,Guid.NewGuid().ToString("N")+Path.GetExtension(source));
            await MediaCopy.OneAsync(source,dest,ct);
            stored=current with{View=current.View with{Decor=current.View.Decor with{Picture=dest}}};
        }
        ct.ThrowIfCancellationRequested();
        if(updating!=null&&updating.Name==Prefs.Starred)Prefs.Starred=name;
        Prefs.Presets.RemoveAll(p=>p.Id==stored.Id);
        Prefs.Presets.Insert(0,stored);Prefs.Save();
        activePreset=stored.Id;snapshot=current;
        UpdatePresetLabel();Notify(updating==null?"场景预设已保存。":"场景预设已更新。");
        return stored;
    }
    private async void NamePreset(ScenePreset? updating)
    {
        if(movie==null)return;
        Pause();
        var naming=new PresetNameCard(ViewAtHead,Current.Source.Video,Prefs.Presets,updating){Owner=this};
        naming.ShowDialog();
        if(naming.Chosen is string name)
            await WorkAsync("保存背景与配置",async ct=>{await StorePreset(name,updating,ct);});
    }
    private void SceneMenu(object sender,RoutedEventArgs e)
    {
        if(movie==null||!Idle)return;
        var panel=MenuAt(ScenesButton,264);
        void Render()=>panel.Page("",s=>
        {
            s.Margin=new Thickness(7);
            var personal=Prefs.Presets;
            var active=CurrentPreset;
            if(personal.Count!=0)
            {
                var rows=new StackPanel();
                foreach(var preset in personal)
                {
                    bool selected=preset==active;
                    var row=Sky.Button(preset.Name,()=>{panel.Close();ChoosePreset(preset);},"Bare");
                    row.HorizontalContentAlignment=HorizontalAlignment.Stretch;
                    row.Padding=new(6,0,4,0);
                    var text=Sky.Label(preset.Name,13,selected?"Accent":"Ink",true);
                    row.Content=Sky.Pair(text,new Symbol("check",13,"Accent"){Visibility=selected?Visibility.Visible:Visibility.Hidden},25);
                    row.Height=28;
                    bool star=Prefs.Starred==preset.Name;
                    var trash=Sky.Icon("trash","删除预设",()=>
                    {
                        panel.Hold=true;
                        try
                        {
                            if(MessageBox.Show(panel,"删除预设“"+preset.Name+"”？已应用的项目不受影响。","DogSC",
                                MessageBoxButton.OKCancel,MessageBoxImage.Question)!=MessageBoxResult.OK)return;
                            personal.Remove(preset);
                            if(star){Prefs.Starred="";Prefs.UsePresetCrop=null;}
                            if(activePreset==preset.Id){activePreset=null;snapshot=null;}
                            Prefs.Save();UpdatePresetLabel();Render();
                        }
                        finally{panel.Hold=false;}
                    },14,25).Tone("Mark");
                    var mark=Sky.Icon(star?"starFilled":"star",star?"取消星标":"设为新录制的默认场景",()=>
                    {
                        Prefs.Starred=star?"":preset.Name;Prefs.UsePresetCrop=null;Prefs.Save();Render();
                    },15,25).Tone(star?"Accent":"Mark");
                    rows.Children.Add(Sky.Pair(row,Sky.Row(trash,mark),30));
                }
                s.Children.Add(new ScrollViewer{Content=rows,MaxHeight=268,VerticalScrollBarVisibility=ScrollBarVisibility.Auto,
                    HorizontalScrollBarVisibility=ScrollBarVisibility.Disabled});
                if(DefaultPreset is {HasCrop:true} p)
                    s.Children.Add(Sky.Option("新录制也使用星标预设的裁剪",Prefs.UsePresetCrop==p.Id,
                        b=>{Prefs.UsePresetCrop=b?p.Id:null;Prefs.Save();}).Space(7,0,7));
                s.Children.Add(Sky.Rule(4).Space(6,4,6,4));
            }
            void Action(string icon,string label,ScenePreset? target)
            {
                var b=Sky.Button(label,()=>{panel.Close();NamePreset(target);},"Bare");
                var grid=new DockPanel();grid.Children.Add(new Symbol(icon,14,"Muted").Space(0,0,8));
                grid.Children.Add(Sky.Label(label,13,"Ink",true));
                b.Content=grid;b.Height=30;b.HorizontalContentAlignment=HorizontalAlignment.Stretch;b.Padding=new(8,0,8,0);
                s.Children.Add(b);
            }
            if(active!=null)Action("refresh",$"更新“{active.Name}”…",active);
            Action("plus",active==null?"存为场景预设…":"另存为新预设…",null);
            if(personal.Count!=0)s.Children.Add(Sky.Hint("星标预设会用于新录制").Space(8,6,8,3));
        });
        Render();panel.Present();
    }
    private async void ChoosePreset(ScenePreset preset)
    {
        if(movie==null||!Idle)return;
        Pause();
        var indices=Targets.Where(p=>p.Kind==SelectKind.Scene).Select(p=>p.Index).ToArray();
        if(indices.Length==0)indices=[cursor.Index];
        if(movie.Scenes.Length>1)
        {
            var sheet=new PresetScopeCard(preset,movie,indices,Rail.PreviewChoice){Owner=this};
            try{sheet.ShowDialog();}
            finally{Rail.PreviewChoice(null);}
            if(!sheet.Confirmed)return;
            indices=sheet.Selected;
        }
        await WorkAsync("应用场景预设",ct=>ApplyPreset(preset,indices,ct));
    }
    internal async Task ApplyPreset(ScenePreset preset,int[] indices,CancellationToken ct)
    {
        if(movie==null||indices.Length==0)return;
        var previous=movie;
        string? background=null;
        if(preset.View.Decor.Picture is {} picture&&File.Exists(picture))
        {
            var root=Directory.CreateDirectory(CopyRoot("背景")).FullName;
            background=MediaCopy.Unique(root,picture);
            await MediaCopy.OneAsync(picture,background,ct);
        }
        ct.ThrowIfCancellationRequested();
        if(previous!=movie)throw new InvalidOperationException("工程已改变，请重新选择应用范围。");
        var next=preset.Apply(previous,indices,background);
        bool missing=background==null&&preset.View.Decor.Picture!=null;
        Apply(next,position,$"已将「{preset.Name}」应用到 {indices.Length} 个片段。"+(missing?"预设背景不可用，已保留当前背景。":""));
        if(movie!=next)return;
        activePreset=null;
        snapshot=SettingsOf(preset.Name,preset.Id);
        UpdatePresetLabel();
    }
}
