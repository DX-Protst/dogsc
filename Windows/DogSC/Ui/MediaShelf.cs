using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using Microsoft.Win32;

namespace DogSC.Windows;

internal sealed class MediaGrid:Panel
{
    public double PreferredWidth {get;set;}
    public bool List {get;set;}
    private (int Count,double Width,double Height) SizeFor(double width)
    {
        width=Math.Max(30,width);
        int count=List?1:Math.Max(1,(int)Math.Floor((width+16)/((PreferredWidth>0?PreferredWidth:80)+16)));
        double w=List||PreferredWidth<=0?(width+16)/count-16:Math.Min(width,PreferredWidth);
        return (count,w,List?58:w/1.6+28);
    }
    protected override Size MeasureOverride(Size availableSize)
    {
        double width=double.IsFinite(availableSize.Width)?availableSize.Width:294;
        var (count,w,h)=SizeFor(width);
        foreach(UIElement child in InternalChildren)child.Measure(new(w,h));
        int rows=(InternalChildren.Count+count-1)/count;
        return new(width,rows*h+Math.Max(0,rows-1)*(List?14:18));
    }
    protected override Size ArrangeOverride(Size finalSize)
    {
        var (count,w,h)=SizeFor(finalSize.Width);
        for(int i=0;i<InternalChildren.Count;i++)
            InternalChildren[i].Arrange(new((i%count)*(w+16),(i/count)*(h+(List?14:18)),w,h));
        return finalSize;
    }
}

public partial class MainWindow
{
    private TextBlock? foundCount;
    private Grid? resultSurface;
    private Point? binDown;
    private bool navigatingBack;
    private string[] priorMedia=[];
    private System.Windows.Shapes.Rectangle? selectionRect;
    private TranslateTransform? backArrow;
    private readonly Dictionary<int,Button> filters=[];
    private Border? filterHighlight;
    private void SetupShelf()
    {
        ShelfScroll.PreviewMouseDown+=(_,e)=>
        {
            if(drawer!=DrawerPage.Media||currentGroup==null||e.ChangedButton!=MouseButton.XButton1)return;
            EnterGroup(null);e.Handled=true;
        };
        Drawer.PreviewKeyDown+=(_,e)=>
        {
            if(drawer!=DrawerPage.Media||Keyboard.FocusedElement is TextBoxBase)return;
            if(e.Key==Key.Left&&Keyboard.Modifiers==ModifierKeys.Alt&&currentGroup!=null){EnterGroup(null);e.Handled=true;}
        };
        ShelfScroll.PreviewMouseWheel+=(_,e)=>
        {
            if(drawer==DrawerPage.Media&&currentGroup!=null&&e.Delta>0&&Keyboard.Modifiers.HasFlag(ModifierKeys.Shift))
            {EnterGroup(null);e.Handled=true;}
        };
    }
    private void ResetShelf()
    {
        currentGroup=editGroup=null;editFile=null;search="";globalShelf=false;
        mediaFilter=0;mediaAnchor=null;showSearch=false;markedMedia.Clear();
        shownMedia=[];strips.Clear();cards.Clear();
    }
    private void LeaveShelf()
    {
        if(drawer!=DrawerPage.Media)return;
        if(ShelfFilter.IsKeyboardFocusWithin||Shelf.IsKeyboardFocusWithin)Rail.Focus();
        hoverAsset=null;editFile=null;editGroup=null;filterHighlight=null;
        cards.Clear();strips.Clear();tileGrid=null;resultSurface=null;
        binDown=null;selectionRect=null;navigatingBack=false;
    }
    private bool ShelfKeys(KeyEventArgs e)
    {
        if(drawer!=DrawerPage.Media||Keyboard.FocusedElement is TextBoxBase)return false;
        if(e.Key==Key.Escape&&binDown!=null)
        {
            markedMedia.Clear();markedMedia.UnionWith(priorMedia);HighlightMedia();EndShelfDrag(false);return true;
        }
        if(!Drawer.IsKeyboardFocusWithin&&!Drawer.IsMouseOver)return false;
        var keys=Keyboard.Modifiers;
        if(keys==ModifierKeys.Control&&e.Key==Key.A)
        {markedMedia.UnionWith(shownMedia.Select(a=>a.File));HighlightMedia();return true;}
        if(keys==ModifierKeys.Control&&e.Key==Key.Z&&globalShelf&&libraryUndo.Count>0){LibraryHistory(false);return true;}
        if(keys==ModifierKeys.Control&&e.Key==Key.Y&&globalShelf&&libraryRedo.Count>0){LibraryHistory(true);return true;}
        if(e.Key==Key.Escape&&markedMedia.Count!=0){markedMedia.Clear();HighlightMedia();return true;}
        if(e.Key==Key.Escape&&currentGroup!=null){EnterGroup(null);return true;}
        if(e.Key==Key.F2&&markedMedia.Count==1){editFile=markedMedia.First();RebuildShelf();return true;}
        if(e.Key==Key.Delete&&markedMedia.Count>0)
        {RemoveMedia(shownMedia.Where(a=>markedMedia.Contains(a.File)).ToArray());return true;}
        return false;
    }
    private void EditSearch()
    {
        showSearch=!showSearch;search="";focusQuery=showSearch;RebuildShelf();
    }
    private void MediaShelf()
    {
        if(movie==null)return;
        var a=ProjectAssets();var b=FavoriteAssets();
        if(currentGroup!=null&&!ActiveIndex.Folders.Any(f=>f.Id==currentGroup))currentGroup=null;
        var searchButton=Sky.Icon("search","搜索素材    Ctrl + F",EditSearch,17,29);
        if(showSearch)searchButton.Tone("Accent");
        ShelfTools.Children.Add(searchButton);
        var import=Sky.Button("导入",ImportMediaMenu,"Soft","plus",14).Space(4);
        import.Padding=new(8,1,8,1);import.Height=28;
        ShelfTools.Children.Add(import);
        foundCount=null;
        if(showSearch)
        {
            var field=new TextBox{Text=search,ToolTip="搜索素材",Background=Brushes.Transparent,
                BorderThickness=new Thickness(0),MinHeight=27,Height=27,Padding=new(4,0,4,0)};
            field.TextChanged+=(_,_)=>{search=field.Text;markedMedia.Clear();RefreshResults(false);};
            field.PreviewKeyDown+=(_,e)=>
            {
                if(e.Key!=Key.Escape)return;
                e.Handled=true;if(field.Text.Length!=0)field.Clear();else{Rail.Focus();EditSearch();}
            };
            var count=foundCount=Sky.Label("",11,"Muted");
            var right=Sky.Row(count);
            if(globalShelf)right.Children.Add(Sky.Icon("folder","打开素材库文件夹",RevealLibrary,14,25));
            right.Children.Add(Sky.Icon("close","清空",()=>{field.Clear();field.Focus();},13,24));
            ShelfFilter.Children.Add(Sky.Pair(field,right,28).Space(0,0,0,9));
            if(focusQuery)field.Loaded+=(_,_)=>{field.Focus();field.SelectAll();};
            focusQuery=false;
        }
        var source=Sky.Segments([$"本项目  {a.Count}",$"素材库  {b.Count}"],globalShelf?1:0,i=>MediaScope(i==1),29);
        var addGroup=Sky.Icon("folderAdd","新建文件夹",()=>_=NewGroup([]),16,28).Space(6);
        ShelfFilter.Children.Add(Sky.Pair(source,addGroup,30));
        Filters();
        MediaBar();
        RefreshResults(false);
    }
    private void ImportMediaMenu()
    {
        if(ShelfTools.Children[1] is not FrameworkElement button)return;
        Options(button,[
            new(globalShelf?"导入到素材库…":"导入到本项目…",ImportAssets,"folderAdd","Ctrl + I"),
            new("导入录屏项目…",ImportProject,"projects","Ctrl + Alt + I"),
            new("新建文件夹",()=>_=NewGroup([]),"folder"),
            new("在资源管理器中打开素材库",RevealLibrary,"external")
        ],259);
    }
    private void Filters()
    {
        filters.Clear();
        var ids=Enumerable.Range(0,TypeNames.Length).Where(i=>!globalShelf||i!=1).ToArray();
        var choices=new UniformGrid{Columns=ids.Length};
        var plate=filterHighlight=new Border{CornerRadius=new(7),IsHitTestVisible=false,HorizontalAlignment=HorizontalAlignment.Left,
            VerticalAlignment=VerticalAlignment.Top,RenderTransform=new TranslateTransform()}.Paint("Wash");
        var holder=new Grid{Children={plate,choices}};
        foreach(int id in ids)
        {
            var b=Sky.Button(TypeNames[id],()=>
            {
                mediaFilter=id;
                foreach(var item in filters)item.Value.Tone(item.Key==mediaFilter?"Accent":"Muted");
                PositionFilter(true);markedMedia.Clear();RefreshResults(true);
            },"Bare").Tone(id==mediaFilter?"Accent":"Muted");
            b.Height=26;b.FontSize=12;b.Padding=new(1,0,1,0);b.FontWeight=FontWeights.Medium;
            filters[id]=b;choices.Children.Add(b);
        }
        holder.SizeChanged+=(_,_)=>
        {
            int cols=holder.ActualWidth<ids.Length*42?(int)Math.Ceiling(ids.Length/2d):ids.Length;
            if(cols!=choices.Columns)choices.Columns=cols;
            Dispatcher.InvokeAsync(()=>PositionFilter(false));
        };
        ShelfFilter.Children.Add(holder.Space(0,8,0,8));
    }
    private void PositionFilter(bool animate)
    {
        if(!filters.TryGetValue(mediaFilter,out var b)||filterHighlight?.Parent is not Grid frame||!b.IsLoaded)return;
        var origin=b.TranslatePoint(new(),frame);filterHighlight.Width=b.ActualWidth;filterHighlight.Height=b.ActualHeight;
        var transform=(TranslateTransform)filterHighlight.RenderTransform;
        void Shift(DependencyProperty prop,double target)
        {
            double old=(double)transform.GetValue(prop);
            transform.BeginAnimation(prop,null);transform.SetValue(prop,target);
            if(animate&&Sky.Motion)transform.BeginAnimation(prop,new DoubleAnimation(old,target,TimeSpan.FromMilliseconds(220))
                {EasingFunction=new CubicEase{EasingMode=EasingMode.EaseOut},FillBehavior=FillBehavior.Stop});
        }
        Shift(TranslateTransform.XProperty,origin.X);Shift(TranslateTransform.YProperty,origin.Y);
    }
    private void MediaBar()
    {
        var left=Sky.Row();
        foreach(bool list in new[]{false,true})
        {
            var b=Sky.Icon(list?"list":"grid",list?"列表":"网格",()=>
            {
                Prefs.MediaList=list;Prefs.Save();MediaBar();RefreshResults(true);
            },15,27).Tone(Prefs.MediaList==list?"Accent":"Muted");
            if(Prefs.MediaList==list)b.Paint("Wash");
            left.Children.Add(b);
        }
        var right=Sky.Row();
        if(!Prefs.MediaList)
        {
            double width=Prefs.TileWidth==0?Math.Max(64,(Drawer.Width-64)/3):Prefs.TileWidth;
            var slider=StudioKit.Slider(64,Math.Max(90,Drawer.Width-32),width,v=>
            {
                Prefs.TileWidth=v;
                if(tileGrid!=null){tileGrid.PreferredWidth=v;tileGrid.InvalidateMeasure();}
            });
            slider.Width=Drawer.Width<295?90:102;
            slider.MouseDoubleClick+=(_,e)=>{e.Handled=true;Prefs.TileWidth=0;Prefs.Save();MediaBar();RefreshResults(false);};
            slider.LostMouseCapture+=(_,_)=>Prefs.Save();
            right.Children.Add(Sky.Icon("minus","缩小 12 点",()=>{slider.Value-=12;Prefs.Save();},13,24));
            right.Children.Add(slider);
            right.Children.Add(Sky.Icon("plus","放大 12 点",()=>{slider.Value+=12;Prefs.Save();},13,24));
        }
        right.Children.Add(Sky.Icon("ellipsis","素材操作",()=>
        {
            if(globalShelf)RevealLibrary();else ImportMediaMenu();
        },16,25));
        ShelfBar.Child=Sky.Pair(left,right,28);
    }
    internal void FilterMedia(int type,string query)
    {
        mediaFilter=type;search=query;markedMedia.Clear();RefreshResults(false);
    }
    private void RefreshResults(bool animate)
    {
        if(drawer!=DrawerPage.Media||movie==null)return;
        var index=ActiveIndex;
        var files=globalShelf?FavoriteAssets():ProjectAssets();
        string term=search.Trim();
        var locations=index.Items.GroupBy(a=>a.Path,MediaIndex.Paths).ToDictionary(g=>g.Key,g=>g.First().Folder,MediaIndex.Paths);
        bool allFolders=currentGroup==null&&(term.Length!=0||mediaFilter!=0);
        shownMedia=files.Where(a=>(mediaFilter==0||a.Type==mediaFilter)&&
            a.Title.Contains(term,StringComparison.CurrentCultureIgnoreCase)&&
            (allFolders||locations.GetValueOrDefault(a.File)==currentGroup)).ToArray();
        if(foundCount!=null)foundCount.Text=allFolders||currentGroup!=null?shownMedia.Length.ToString():"";
        markedMedia.IntersectWith(shownMedia.Select(a=>a.File));
        cards.Clear();strips.Clear();Shelf.Children.Clear();hoverAsset=null;
        var stack=new StackPanel();
        backArrow=null;
        if(index.Folders.FirstOrDefault(g=>g.Id==currentGroup) is {} parent)
            stack.Children.Add(FolderTile(parent,true,0).Space(11,0,11,12));
        if(currentGroup==null&&!allFolders)
        {
            var counts=locations.Values.Where(g=>g.HasValue).GroupBy(g=>g!.Value).ToDictionary(g=>g.Key,g=>g.Count());
            foreach(var group in index.Folders)
                stack.Children.Add(FolderTile(group,false,counts.GetValueOrDefault(group.Id)).Space(15,0,15,8));
        }
        var grid=tileGrid=new MediaGrid{List=Prefs.MediaList,PreferredWidth=Prefs.TileWidth,Margin=new(16,1,16,4)};
        foreach(var f in shownMedia)grid.Children.Add(MediaCard(f));
        stack.Children.Add(grid);
        if(shownMedia.Length==0&&!(currentGroup==null&&!allFolders&&index.Folders.Length!=0))
        {
            var hint=Sky.Hint(term.Length!=0?"没有找到相关素材":currentGroup!=null?"文件夹为空，可从素材右键菜单移入":
                globalShelf&&files.Count==0?"点素材上的星标收藏，所有项目都能在这里找到它":"这一类还没有素材",13);
            hint.TextAlignment=TextAlignment.Center;stack.Children.Add(hint.Space(22,24,22,24));
        }
        if(!globalShelf&&(mediaFilter==1||files.Count==0)&&term.Length==0&&currentGroup==null)
            stack.Children.Add(Sky.Button("导入录屏项目",ImportProject,"Tool","projects").Space(16,8,16,8));
        var overlay=new Canvas{IsHitTestVisible=false};
        var box=selectionRect=new System.Windows.Shapes.Rectangle{Visibility=Visibility.Hidden,Stroke=Sky.Ink("Accent"),
            Fill=new SolidColorBrush(Color.FromArgb(35,40,112,229)),RadiusX=4,RadiusY=4};
        overlay.Children.Add(box);
        var main=resultSurface=new Grid{Children={stack,overlay},Background=Brushes.Transparent,Focusable=true,FocusVisualStyle=null};
        main.MouseLeftButtonDown+=StartShelfDrag;main.MouseMove+=MoveShelfDrag;
        main.MouseLeftButtonUp+=(_,_)=>EndShelfDrag(true);
        main.LostMouseCapture+=(_,_)=>{if(binDown!=null)EndShelfDrag(false);};
        Shelf.Children.Add(main);HighlightMedia();
        if(animate){ShelfScroll.ScrollToTop();Sky.Reveal(Shelf,7,190);}
    }
    private FrameworkElement FolderTile(MediaFolder group,bool head,int count)
    {
        var back=Sky.Icon("chevronLeft","返回上一级",()=>EnterGroup(null),14,25);back.Visibility=Visible(head);
        if(head)back.RenderTransform=backArrow=new TranslateTransform();
        var left=Sky.Row(back,new Symbol("folder",17,"Accent").Space(4,0,8));
        var row=new DockPanel();DockPanel.SetDock(left,Dock.Left);row.Children.Add(left);
        var extra=Sky.Icon("ellipsis","文件夹选项",()=>FolderCommands(row,group),16,24);
        var right=Sky.Row(Sky.Label(head?"":count.ToString(),11,"Muted").Space(3,0,5),extra);
        DockPanel.SetDock(right,Dock.Right);row.Children.Add(right);
        if(editGroup==group.Id)row.Children.Add(RenameMediaField(group.Name,s=>_=RenameGroup(group.Id,s)));
        else row.Children.Add(Sky.Label(group.Name,13,"Ink",true));
        var tile=new Border{CornerRadius=new(9),Padding=new(5,2,5,2),BorderThickness=new(1),BorderBrush=Brushes.Transparent,
            Child=row,MinHeight=head?32:39,AllowDrop=!head,Cursor=Cursors.Hand,Tag=group};
        if(!head)tile.Paint("Well");else tile.Background=Brushes.Transparent;
        tile.PreviewMouseRightButtonDown+=(_,e)=>{e.Handled=true;FolderCommands(tile,group);};
        tile.MouseLeftButtonDown+=(_,e)=>
        {
            if(editGroup==group.Id||head)return;
            e.Handled=true;EnterGroup(group.Id);
        };
        tile.DragOver+=(_,e)=>
        {
            if(e.Data.GetData(typeof(Asset)) is not Asset)return;
            tile.BorderBrush=Sky.Ink("Accent");e.Effects=DragDropEffects.Copy;e.Handled=true;
        };
        tile.DragLeave+=(_,_)=>tile.BorderBrush=Brushes.Transparent;
        tile.Drop+=(_,e)=>
        {
            tile.BorderBrush=Brushes.Transparent;
            if(e.Data.GetData(typeof(Asset)) is not Asset a)return;
            e.Handled=true;_=MoveInto(Chosen(a),group.Id);
        };
        return tile;
    }

    private void StartShelfDrag(object sender,MouseButtonEventArgs e)
    {
        if(resultSurface==null||editGroup!=null||editFile!=null)return;
        resultSurface.Focus();priorMedia=markedMedia.ToArray();
        binDown=e.GetPosition(resultSurface);navigatingBack=false;
        resultSurface.CaptureMouse();e.Handled=true;
    }
    private void MoveShelfDrag(object sender,MouseEventArgs e)
    {
        if(resultSurface==null||selectionRect==null||binDown is not Point start||!resultSurface.IsMouseCaptured)return;
        var end=e.GetPosition(resultSurface);var delta=end-start;
        if(delta.Length<3)return;
        if(currentGroup!=null&&selectionRect.Visibility!=Visibility.Visible&&
            (navigatingBack||delta.X>7&&delta.X>Math.Abs(delta.Y)*2.5))
        {
            navigatingBack=true;double f=Math.Clamp(delta.X/91,0,1);
            if(backArrow!=null)backArrow.X=-8*f;
            if(tileGrid!=null)tileGrid.Opacity=1-f*.24;
            return;
        }
        var rect=new Rect(start,end);
        Canvas.SetTop(selectionRect,rect.Top);Canvas.SetLeft(selectionRect,rect.Left);
        selectionRect.Width=rect.Width;selectionRect.Height=rect.Height;
        selectionRect.Visibility=Visibility.Visible;
        markedMedia.Clear();
        if((Keyboard.Modifiers&(ModifierKeys.Shift|ModifierKeys.Control))!=0)markedMedia.UnionWith(priorMedia);
        foreach(var (path,card) in cards)
            if(rect.IntersectsWith(new Rect(card.TranslatePoint(new(),resultSurface),card.RenderSize)))markedMedia.Add(path);
        HighlightMedia();
    }
    private void EndShelfDrag(bool keep)
    {
        if(binDown==null||resultSurface==null||selectionRect==null)return;
        bool goBack=navigatingBack&&keep&&backArrow?.X< -5;
        if(!navigatingBack&&keep&&selectionRect.Visibility!=Visibility.Visible&&!Keyboard.Modifiers.HasFlag(ModifierKeys.Control))
        {markedMedia.Clear();HighlightMedia();}
        binDown=null;navigatingBack=false;
        selectionRect.Visibility=Visibility.Hidden;
        if(resultSurface.IsMouseCaptured)resultSurface.ReleaseMouseCapture();
        if(backArrow!=null)backArrow.X=0;
        if(tileGrid!=null)tileGrid.Opacity=1;
        if(goBack)EnterGroup(null);
    }
}
