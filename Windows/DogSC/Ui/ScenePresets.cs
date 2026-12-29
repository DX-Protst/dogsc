using System.Windows;
using System.Windows.Controls;
using static DogSC.Windows.StudioKit;

namespace DogSC.Windows;

internal sealed record ScenePreset(string Name,Layout View,Mix Sound);
internal static class Looks
{
    public static Layout Default()=>new(Inset:100d/1080,Background:"0F0F0F",CaptionSize:.03,ClickRings:true)
    {
        Decor=new(Backdrop.Grid,"555555",Angle:0,Intensity:.67,Radius:24,Shadow:.28),
        Caption=new(Margin:.05,Alpha:1),Pip=new(Shape.Circle,Shadow:.27,Border:3)
    };
    public static readonly ScenePreset[] Factory=[
        new("默认场景",Default(),new()),
        new("简洁白",Default() with {Background="F6F6F6",Decor=Default().Decor with {End="C0C2C6",Intensity=.88}},new()),
        new("流体渐变",Default() with {Background="061633",Aspect=16d/9,Decor=new(Backdrop.Fluid,"146BF5","14D4F5",-29,1,
            Radius:16,Shadow:.56,Frame:Mockup.Mac)},new()),
        new("竖屏演示",Default() with {Aspect=9d/16,Background="EDF2FF",Decor=new(Backdrop.Gradient,"BECDF4",Frame:Mockup.Phone)},new()),
        new("无边框",new(ClickRings:true,CaptionSize:.03),new())];
}

public partial class MainWindow
{
    private string activePreset="";
    private IEnumerable<ScenePreset> AllPresets=>Prefs.Presets.Concat(Looks.Factory);
    private Movie NewFilm(Movie film)
    {
        var preset=AllPresets.FirstOrDefault(p=>p.Name==Prefs.Starred)??Looks.Factory[0];
        try
        {
            ProjectFile.ValidateOptions(preset.View,preset.Sound);
            if(preset.View.Decor.Picture!=null&&!File.Exists(preset.View.Decor.Picture))preset=Looks.Factory[0];
        }
        catch(InvalidDataException){preset=Looks.Factory[0];}
        var view=preset.View;
        if(film.Scenes.All(s=>s.Source.Input==null&&s.Source.Clicks.Length==0))view=view with{ClickRings=false};
        return film with {View=view,Sound=preset.Sound with {Adaptive=Prefs.Adaptive||preset.Sound.Adaptive},Output=Prefs.DefaultExport};
    }
    private void SceneMenu(object sender,RoutedEventArgs e)
    {
        if(movie==null)return;
        var panel=MenuAt(ScenesButton,316);
        void Render()=>panel.Page("场景预设",s=>
        {
            var personal=Prefs.Presets;
            void Save(bool replace)
            {
                panel.Close();
                void Commit(string name)
                {
                    if(movie==null||string.IsNullOrWhiteSpace(name))return;
                    bool exists=AllPresets.Any(item=>item.Name==name);
                    if(!replace&&exists){Notify("名称已使用，请换一个名称。");return;}
                    var view=ViewAtHead with {Overlay=null};
                    var sound=movie.Sound with {ExtraAudio=null,ExtraStart=0};
                    var saved=new ScenePreset(name,view,sound);
                    personal.RemoveAll(p=>p.Name==name);personal.Insert(0,saved);
                    activePreset=SceneName.Text=name;Prefs.Save();
                    Notify("场景预设已保存。");
                }
                if(replace)Commit(activePreset);
                else Prompt(ScenesButton,"存为场景预设","我的场景 "+(personal.Count+1),Commit,limit:32);
            }
            void Section(string name,IEnumerable<ScenePreset> items,bool mine)
            {
                if(!items.Any())return;
                s.Children.Add(Sky.Label(name,11,"Muted",true).Space(0,6,0,4));
                foreach(var p in items)
                {
                    var row=Sky.Button(p.Name,()=>
                    {
                        panel.Close();ApplyPreset(p);
                    },"Bare");
                    row.HorizontalContentAlignment=HorizontalAlignment.Left;
                    var swatch=new Border{Background=Hex(p.View.Background),Width=32,Height=22,CornerRadius=new CornerRadius(5),
                        Child=new Symbol("layout",15,"Inverse")};
                    var label=Sky.Label(p.Name,13,p.Name==activePreset?"Accent":"Ink",true).Space(8);label.MaxWidth=149;
                    row.Content=Sky.Row(swatch,label);row.Height=36;
                    bool star=Prefs.Starred==p.Name;
                    var controls=Sky.Row();
                    if(mine)controls.Children.Add(Sky.Icon("trash","删除预设",()=>
                    {
                        if(MessageBox.Show(panel,"删除预设“"+p.Name+"”？已应用的项目不受影响。","DogSC",
                            MessageBoxButton.OKCancel)!=MessageBoxResult.OK)return;
                        personal.Remove(p);
                        if(star)Prefs.Starred="";
                        if(activePreset==p.Name){activePreset="";SceneName.Text="场景预设";}
                        Prefs.Save();Render();
                    },14,27).Tone("Mark"));
                    controls.Children.Add(Sky.Icon(star?"starFilled":"star",star?"取消默认场景":"设为下次录制的默认场景",()=>
                    {
                        Prefs.Starred=star?"":p.Name;Prefs.Save();Render();
                    },16,28).Tone(star?"Accent":"Mark"));
                    s.Children.Add(Sky.Pair(row,controls,36));
                }
            }
            Section("个人场景",personal,true);Section("内置场景",Looks.Factory,false);
            s.Children.Add(Sky.Rule());
            bool known=personal.Any(p=>p.Name==activePreset);
            if(known)s.Children.Add(Wide("refresh","更新当前预设",()=>Save(true)));
            s.Children.Add(Wide("plus",known?"另存为新预设…":"存为场景预设…",()=>Save(false)));
        });
        Render();panel.Present();
    }
    private void ApplyPreset(ScenePreset preset)
    {
        if(movie==null)return;
        if(movie.Scenes.Any(s=>s.Edit.Style!=null)&&MessageBox.Show(this,"应用预设将替换各片段的独立外观，是否继续？",
            "DogSC",MessageBoxButton.OKCancel)!=MessageBoxResult.OK)return;
        if(preset.View.Decor.Picture!=null&&!File.Exists(preset.View.Decor.Picture))
        {Notify("预设中的背景图片已移动，请先恢复原图。");return;}
        activePreset=SceneName.Text=preset.Name;
        var next=movie with {View=preset.View with {Overlay=movie.View.Overlay},
            Sound=preset.Sound with {ExtraAudio=movie.Sound.ExtraAudio,ExtraStart=movie.Sound.ExtraStart},
            Scenes=movie.Scenes.Select(s=>s with {Edit=s.Edit with{Style=null}}).ToArray()};
        Apply(next,position,"已应用“"+preset.Name+"”。");
    }
}
