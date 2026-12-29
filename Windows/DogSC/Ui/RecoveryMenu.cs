using System.Windows;
using System.Windows.Controls;

namespace DogSC.Windows;

public partial class MainWindow
{
    private readonly RecoveryDraft? draft=Application.Current is App?new(Path.Combine(Preferences.Root,"Drafts")):null;
    private string? restoredFile;
    internal bool HasDrafts=>draft?.Pending().Any()==true;
    private void UpdateDraft()
    {
        if(draft==null)return;
        if(movie!=null&&Dirty)_=draft.WriteSoon(movie,ProjectName);
        else draft.Discard();
    }
    private void ClearDraft()
    {
        draft?.Discard();
        if(restoredFile!=null)draft?.Forget(restoredFile);
        restoredFile=null;
    }
    internal void RecoveryMenu(FrameworkElement anchor)
    {
        if(draft==null)return;
        var panel=MenuAt(anchor,332);
        void List()=>panel.Page("恢复未保存的剪辑",stack=>
        {
            stack.Children.Add(Sky.Hint("恢复的副本会在剪辑台打开。按 Ctrl + S 选择保存位置。",12).Space(0,0,0,10));
            foreach(var file in draft.Pending())
            {
                string name=Path.GetFileNameWithoutExtension(file.Name)[33..];
                var open=Sky.Button(name,async ()=>
                {
                    panel.Close();
                    if(!Idle||!await ConfirmReplaceAsync())return;
                    await WorkAsync("恢复剪辑",async ct=>
                    {
                        var film=await ProjectFile.OpenAsync(file.FullName,Tools,ct);
                        if(film.Name.Length==0)film=film with{Name=name};
                        LoadMovie(film);saved=null;restoredFile=file.FullName;
                        RefreshState();Notify("已打开恢复副本。请保存为新的 Windows 工程。");
                    });
                },"Bare");
                open.Height=45;open.ToolTip=name;
                open.HorizontalContentAlignment=HorizontalAlignment.Left;
                open.Content=Sky.Column(Sky.Label(name,13,"Ink",true),Sky.Label(file.LastWriteTime.ToString("yyyy-MM-dd  HH:mm"),11,"Muted"));
                var remove=Sky.Icon("trash","丢弃恢复副本",()=>
                {
                    panel.Hold=true;
                    var choice=MessageBox.Show(panel,"要丢弃这份恢复副本吗？原工程和素材将保留。","DogSC",
                        MessageBoxButton.YesNo,MessageBoxImage.Question,MessageBoxResult.No);
                    panel.Hold=false;
                    if(choice!=MessageBoxResult.Yes)return;
                    draft.Forget(file.FullName);home?.RefreshPage();
                    if(HasDrafts)List();else panel.Close();
                },15);
                stack.Children.Add(Sky.Pair(open,remove));
            }
        });
        List();panel.Present();
    }
}
