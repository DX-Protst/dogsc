using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using Microsoft.Win32;

namespace DogSC.Windows;

public partial class MainWindow
{
    private FavoriteStore? archive;
    private Guid? currentGroup,editGroup;
    private string? editFile;
    private bool focusQuery;
    private Asset[] shownMedia=[];
    private readonly HashSet<string> markedMedia=new(MediaIndex.Paths);
    private string? mediaAnchor;
    private readonly Dictionary<string,Border> cards=new(MediaIndex.Paths);
    private readonly List<AssetStrip> strips=[];
    private MediaGrid? tileGrid;
    private readonly Stack<MediaIndex> libraryUndo=[],libraryRedo=[];
    internal string LibraryPath=>Prefs.LibraryLocation.Length!=0?Prefs.LibraryLocation:Path.Combine(
        Interactive?Environment.GetFolderPath(Environment.SpecialFolder.MyVideos):Soundtrack.Root,"DogSC","素材库");
    internal FavoriteStore Archive
    {
        get
        {
            if(archive==null||!MediaIndex.Paths.Equals(archive.DirectoryName,Path.TrimEndingDirectorySeparator(LibraryPath)))
                archive=new(LibraryPath);
            return archive;
        }
    }
    private string AssetOrigin(string path)=>archive?.Origin(path)??path;
    private bool Starred(string path)=>archive?.Contains(path)==true||Prefs.Favorites.Contains(path,MediaIndex.Paths);
    internal void ChooseLibrary(Window parent)
    {
        var chooser=new OpenFolderDialog{Title="选择素材库文件夹",InitialDirectory=Directory.Exists(LibraryPath)?LibraryPath:Folder};
        if(chooser.ShowDialog(parent)!=true)return;
        try
        {
            archive=new(chooser.FolderName);
            Prefs.LibraryLocation=archive.DirectoryName;Prefs.Save();
            libraryUndo.Clear();libraryRedo.Clear();
            currentGroup=null;markedMedia.Clear();
            RebuildShelf();
        }
        catch(Exception ex){Problem(ex);}
    }
    private void RevealLibrary()
    {
        try{Directory.CreateDirectory(LibraryPath);Process.Start(new ProcessStartInfo(LibraryPath){UseShellExecute=true});}
        catch(Exception ex){Problem(ex);}
    }
    private List<Asset> FavoriteAssets()
    {
        var list=new List<Asset>();
        try
        {
            foreach(var stored in Archive.Media.Items)
                if(File.Exists(stored.Path))list.Add(GetAsset(stored.Path,stored.Label));
            // Keep favorites from early Windows builds visible until they are migrated.
            foreach(var old in Prefs.Favorites.Where(File.Exists))
                if(!Archive.Contains(old))list.Add(GetAsset(old));
        }
        catch(Exception ex){Notify("无法读取素材库。"+ex.Message);}
        return list;
    }
    private async void Favorite(Asset a)=>await FavoriteAsync(a);
    internal async Task FavoriteAsync(Asset a)
    {
        if(!Idle)return;
        await WorkAsync(Starred(a.File)?"取消收藏":"保存素材副本",async token=>
        {
            var lib=Archive;
            MediaIndex prior=lib.Media;
            bool old=Prefs.Favorites.Contains(a.File,MediaIndex.Paths);
            if(lib.Contains(a.File))
                await lib.EditAsync(index=>index.Remove(index.Items.Where(e=>MediaIndex.Paths.Equals(e.Path,a.File)||
                    MediaIndex.Paths.Equals(lib.Origin(e.Path)??"",a.File)).Select(e=>e.Path)),token);
            else if(!old)await lib.KeepAsync(a.File,a.Title,null,token);
            if(old){Prefs.Favorites.RemoveAll(p=>MediaIndex.Paths.Equals(a.File,p));Prefs.Save();}
            if(prior!=lib.Media){libraryUndo.Push(prior);libraryRedo.Clear();}
            Notify(Starred(a.File)?"已收藏。其他项目现在可使用这份副本。":"已取消收藏，保留工程可能引用的文件。");
        });
        RebuildShelf();
    }
    private MediaIndex ActiveIndex=>globalShelf?archive?.Media??MediaIndex.Empty:movie?.Media??MediaIndex.Empty;
    private async Task Organize(Func<MediaIndex,MediaIndex> edit,string status)
    {
        if(movie==null||!Idle)return;
        try
        {
            if(globalShelf)
            {
                var lib=Archive;var before=lib.Media;
                await lib.EditAsync(edit,lifetime.Token);
                libraryUndo.Push(before);libraryRedo.Clear();
                RebuildShelf();Notify(status);
            }
            else
            {
                var update=edit(movie.Media);
                update.Validate();
                Apply(movie.Organize(update),position,status);
            }
        }
        catch(OperationCanceledException){}
        catch(Exception ex){Problem(ex);}
    }
    private async void LibraryHistory(bool forward)
    {
        var from=forward?libraryRedo:libraryUndo;
        if(from.Count==0)return;
        try
        {
            var lib=Archive;var prior=lib.Media;var state=from.Peek();
            await lib.EditAsync(_=>state,lifetime.Token);
            from.Pop();(forward?libraryUndo:libraryRedo).Push(prior);RebuildShelf();
            Notify(forward?"已重做素材库操作。":"已撤销素材库操作。");
        }
        catch(OperationCanceledException){}
        catch(Exception ex){Problem(ex);}
    }
    private static LibraryAsset Entry(Asset asset)=>new(asset.File,asset.Title);
    internal async Task<Guid> NewGroup(Asset[] members,bool rename=true)
    {
        Guid group=Guid.NewGuid();string name="未命名文件夹";
        for(int i=2;ActiveIndex.Folders.Any(f=>f.Name==name);i++)name="未命名文件夹 "+i;
        currentGroup=null;search="";mediaFilter=0;editGroup=rename?group:null;markedMedia.Clear();
        await Organize(index=>(index with {Folders=[new(group,name),..index.Folders]}).File(members.Select(Entry),group),"已新建文件夹。");
        ShelfScroll.ScrollToTop();
        return group;
    }
    internal Task MoveInto(Asset[] items,Guid? group)
    {
        markedMedia.Clear();
        return Organize(m=>m.File(items.Select(Entry),group),"已移动所选素材。");
    }
    internal Task DissolveGroup(Guid group)
    {
        if(currentGroup==group)currentGroup=null;
        return Organize(i=>i.Dissolve(group),"已解散文件夹，保留其中所有素材。");
    }
    internal Task RenameGroup(Guid group,string text)=>Organize(i=>i.Rename(group,text),"已更新文件夹名称。");
    internal Task RenameAsset(Asset item,string text)=>Organize(i=>i.Label(Entry(item),text),"已更新素材名称。");
    internal void EnterGroup(Guid? group)
    {
        currentGroup=group;markedMedia.Clear();mediaAnchor=null;editFile=null;editGroup=null;
        CloseAssetPreview();RebuildShelf();ShelfScroll.ScrollToTop();
        Sky.Reveal(Shelf,7,190);
    }
    internal void MediaScope(bool shared)
    {
        if(globalShelf==shared)return;
        globalShelf=shared;
        if(shared&&mediaFilter==1)mediaFilter=0;
        EnterGroup(null);
    }
    private Asset[] Chosen(Asset clicked)=>markedMedia.Contains(clicked.File)?
        shownMedia.Where(a=>markedMedia.Contains(a.File)).ToArray():[clicked];
    private void HighlightMedia()
    {
        foreach(var (path,border) in cards)
        {
            bool chosen=markedMedia.Contains(path);
            border.Background=chosen?Sky.Ink("Wash"):Brushes.Transparent;
            border.BorderBrush=chosen?Sky.Ink("Accent"):Brushes.Transparent;
        }
    }
    internal void MarkAsset(Asset a,ModifierKeys mods)
    {
        bool add=mods.HasFlag(ModifierKeys.Control),shift=mods.HasFlag(ModifierKeys.Shift);
        int i=Array.IndexOf(shownMedia,a),anchor=Array.FindIndex(shownMedia,f=>f.File==mediaAnchor);
        if(!add)markedMedia.Clear();
        if(shift&&anchor>=0&&i>=0)
            foreach(var item in shownMedia[Math.Min(i,anchor)..(Math.Max(i,anchor)+1)])markedMedia.Add(item.File);
        else
        {
            if(!markedMedia.Add(a.File)&&add)markedMedia.Remove(a.File);
            mediaAnchor=a.File;
        }
        HighlightMedia();
    }
    internal IReadOnlyCollection<string> MarkedMedia=>markedMedia;
    internal Asset[] VisibleMedia=>shownMedia;
    internal void RemoveMedia(Asset[] selected)
    {
        if(movie==null||selected.Length==0)return;
        if(!globalShelf)
        {
            var files=selected.Select(a=>a.File).ToHashSet(MediaIndex.Paths);
            var removing=movie.Sources.Where(s=>s.Imported&&files.Contains(s.Source.Video.Path)).Select(s=>s.Id).ToHashSet();
            var kept=movie.Sources.Where(s=>!removing.Contains(s.Id)).ToArray();
            var active=(movie with{Library=[],Sources=kept}).Files.ToHashSet(MediaIndex.Paths);
            if(selected.Any(a=>active.Contains(a.File)))
            {Notify("选中的素材仍在时间线或画布中使用。请先移除这些引用。");return;}
            markedMedia.Clear();CloseAssetPreview();
            Apply(movie.Organize(movie.Media.Remove(files)) with{Sources=kept,
                Bookmarks=movie.Bookmarks.Where(b=>!removing.Contains(b.Source)).ToArray()},position,
                "已从项目移除，保留原件。");
            return;
        }
        markedMedia.Clear();CloseAssetPreview();
        _=Organize(index=>index.Remove(selected.Select(clip=>clip.File)),"已取消收藏。");
    }
    private static MenuItem CommandItem(string text,string icon,Action run)
    {
        var item=new MenuItem{Header=text,Icon=new Symbol(icon,15,"Body")};item.Click+=(_,_)=>run();return item;
    }
    private static ContextMenu CardCommands()=>new(){FontFamily=Sky.Family,FontSize=13,Foreground=Sky.Ink("Ink"),Background=Sky.Ink("Sheet")};
    private void AssetCommands(FrameworkElement at,Asset a)
    {
        if(!markedMedia.Contains(a.File))MarkAsset(a,ModifierKeys.None);
        var files=Chosen(a);
        var menu=CardCommands();var actions=menu.Items;
        actions.Add(CommandItem(files.Length==1?"新建文件夹并移入":$"将 {files.Length} 项成组","folderAdd",()=>_=NewGroup(files)));
        if(ActiveIndex.Folders.Length!=0)
        {
            var move=new MenuItem{Header="移到文件夹",Icon=new Symbol("folder",15,"Body")};
            move.Items.Add(CommandItem("根目录","chevronLeft",()=>_=MoveInto(files,null)));
            foreach(var group in ActiveIndex.Folders)
                move.Items.Add(CommandItem(group.Name,"folder",()=>_=MoveInto(files,group.Id)));
            actions.Add(move);
        }
        actions.Add(new Separator());
        if(files.Length==1)
        {
            actions.Add(CommandItem(a.Type==1?"重命名录制":"重命名素材","pencil",()=>{editFile=a.File;RebuildShelf();}));
            actions.Add(CommandItem(Starred(a.File)?"取消收藏":"收藏到素材库","star",()=>Favorite(a)));
            if(globalShelf)actions.Add(CommandItem("保留副本到本项目","duplicate",()=>_=CopyToProject(files)));
            actions.Add(CommandItem("在资源管理器中显示","folder",()=>{resultPath=a.File;ShowResult(this,new());}));
        }
        if(files.All(item=>!item.Sound))
        {
            actions.Add(CommandItem("插入到主轨","film",()=>_=PlaceGroupAsync(files,position,Lane.Picture)));
            actions.Add(CommandItem("添加到叠加","layers",()=>_=PlaceGroupAsync(files,position,Lane.Overlay)));
        }
        else actions.Add(CommandItem("添加到时间线","plus",()=>_=PlaceGroupAsync(files,position,Lane.Audio)));
        if(!globalShelf||files.Length>1)
        {
            actions.Add(new Separator());
            actions.Add(CommandItem(globalShelf?"取消所选收藏":"从项目移除","trash",()=>RemoveMedia(files)));
        }
        menu.PlacementTarget=at;menu.IsOpen=true;
    }
    private void FolderCommands(FrameworkElement at,MediaFolder group)
    {
        var menu=CardCommands();
        if(currentGroup!=group.Id)menu.Items.Add(CommandItem("打开文件夹","folder",()=>EnterGroup(group.Id)));
        if(markedMedia.Count>0)menu.Items.Add(CommandItem("将所选素材移到这里","folderAdd",
            ()=>_=MoveInto(shownMedia.Where(a=>markedMedia.Contains(a.File)).ToArray(),group.Id)));
        menu.Items.Add(CommandItem("重命名文件夹","pencil",()=>{editGroup=group.Id;RebuildShelf();}));
        menu.Items.Add(new Separator());
        menu.Items.Add(CommandItem("解散文件夹","clear",()=>_=DissolveGroup(group.Id)));
        menu.PlacementTarget=at;menu.IsOpen=true;
    }
    private TextBox RenameMediaField(string original,Action<string> save)
    {
        var edit=new TextBox{Text=original,MaxLength=128,FontSize=12,Padding=new Thickness(4,0,4,0),MinHeight=22,Height=24};
        bool done=false;
        void End(bool commit)
        {
            if(done)return;
            done=true;editFile=null;editGroup=null;
            string name=edit.Text.Trim();
            if(commit&&name.Length!=0&&name!=original)save(name);else RebuildShelf();
        }
        edit.PreviewKeyDown+=(_,e)=>{if(e.Key is Key.Enter or Key.Escape){e.Handled=true;End(e.Key==Key.Enter);}};
        edit.LostKeyboardFocus+=(_,_)=>{if(edit.IsLoaded)End(true);};
        edit.Loaded+=(_,_)=>{edit.BringIntoView();edit.Focus();edit.SelectAll();};
        return edit;
    }
}
