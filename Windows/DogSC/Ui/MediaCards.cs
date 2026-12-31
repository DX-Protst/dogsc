using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;

namespace DogSC.Windows;

public partial class MainWindow
{
    private Border MediaCard(Asset a)
    {
        bool list=Prefs.MediaList;
        var area=new AssetStrip(a){Focusable=true,FocusVisualStyle=null};
        strips.Add(area);
        var star=Starred(a.File);
        var favorite=Sky.Icon(star?"starFilled":"star",star?"取消收藏":"收藏到素材库",()=>Favorite(a),12,22);
        var badge=new Border{Width=17,Height=17,CornerRadius=new(8.5),Child=new Symbol(star?"starFilled":"star",12,star?"Inverse":"Body"),
            BorderThickness=new(1/VisualTreeHelper.GetDpi(this).DpiScaleX),BorderBrush=Sky.Ink("Rule")}.Paint(star?"Accent":"Raised");
        favorite.Content=badge;favorite.Padding=new Thickness(0);
        favorite.HorizontalAlignment=HorizontalAlignment.Right;favorite.VerticalAlignment=VerticalAlignment.Top;
        favorite.Margin=new Thickness(0,2,2,0);favorite.Visibility=Visible(star);
        var plate=new Grid{Children={area,favorite},RenderTransformOrigin=new(.5,.5)};
        var transform=new ScaleTransform(1,1);
        var offset=new TranslateTransform();
        plate.RenderTransform=new TransformGroup{Children={transform,offset}};
        area.SizeChanged+=(_,_)=>{double d=Math.Round(Math.Clamp(area.ActualWidth*.18,13,21));
            badge.Width=badge.Height=d;badge.CornerRadius=new(d/2);};
        var name=Sky.Label(a.Title,12,"Body",true);
        var label=Sky.Button(a.Title,()=>AuditionAsset(a,area,true),"Bare");
        label.HorizontalContentAlignment=HorizontalAlignment.Stretch;
        if(a.SourceIndex is int source)
        {
            var caption=new DockPanel();
            caption.Children.Add(new Border{Width=8,Height=8,CornerRadius=new(3)}.Paint(
                (source%3) switch{0=>"Accent",1=>"Muted",_=>"Ink"}).Space(0,0,5));
            caption.Children.Add(name);label.Content=caption;
        }
        else label.Content=name;
        DragSourceName(label,a);
        label.ToolTip=a.File;label.Padding=new(0);label.Height=25;
        var add=Sky.Icon("plus","添加到时间线",()=>_=PlaceGroupAsync(Chosen(a),a.Sound||a.Type==5?position:movie!.Length,
            a.Sound?Lane.Audio:a.Type==5?Lane.Overlay:Lane.Picture),15,21).Tone("Mark");
        FrameworkElement description=editFile==a.File?RenameMediaField(a.Title,v=>_=RenameAsset(a,v)):label;
        if(list)
        {
            var hint=Sky.Label(TypeNames[a.Type],11,"Muted");
            area.Loaded+=(_,_)=>hint.Text=a.Duration>0&&!a.Stills?$"{TypeNames[a.Type]}   {Stamp(a.Duration)}":TypeNames[a.Type];
            description=Sky.Column(description,hint).Space(10,4);
        }
        var line=Sky.Pair(description,add,list?56:25);
        var grid=new Grid();
        if(list)
        {
            grid.ColumnDefinitions.Add(new(){Width=new(88)});
            grid.ColumnDefinitions.Add(new());Grid.SetColumn(line,1);
        }
        else
        {
            grid.RowDefinitions.Add(new());grid.RowDefinitions.Add(new(){Height=new(27)});
            Grid.SetRow(line,1);
        }
        grid.Children.Add(plate);grid.Children.Add(line);
        var card=new Border{Child=grid,Margin=new(-4),CornerRadius=new(10),BorderThickness=new(1),
            Padding=new(3),Focusable=true,FocusVisualStyle=null,ToolTip=a.Title};
        cards[a.File]=card;
        void Animate(bool over)
        {
            if(!Sky.Motion)return;
            var timing=TimeSpan.FromMilliseconds(170);
            var curve=new CubicEase{EasingMode=EasingMode.EaseOut};
            transform.BeginAnimation(ScaleTransform.ScaleXProperty,new DoubleAnimation(over?1.036:1,timing){EasingFunction=curve});
            transform.BeginAnimation(ScaleTransform.ScaleYProperty,new DoubleAnimation(over?1.036:1,timing){EasingFunction=curve});
            offset.BeginAnimation(TranslateTransform.YProperty,new DoubleAnimation(over?-2:0,timing){EasingFunction=curve});
        }
        card.PreviewMouseLeftButtonDown+=(_,e)=>
        {
            if(favorite.IsMouseOver||add.IsMouseOver||editFile==a.File)return;
            card.Focus();
            var mods=Keyboard.Modifiers&(ModifierKeys.Control|ModifierKeys.Shift);
            bool multiple=markedMedia.Contains(a.File)&&markedMedia.Count>1&&mods==ModifierKeys.None;
            if(!multiple)MarkAsset(a,mods);
            if(mods!=ModifierKeys.None)e.Handled=true;
        };
        card.PreviewMouseRightButtonDown+=(_,e)=>{if(editFile!=null)return;e.Handled=true;AssetCommands(card,a);};
        card.MouseEnter+=(_,_)=>{favorite.Visibility=Visibility.Visible;hoverAsset=a;name.Tone("Accent");add.Tone("Accent");Animate(true);};
        card.MouseLeave+=(_,_)=>{favorite.Visibility=Visible(star);if(hoverAsset==a)hoverAsset=null;name.Tone("Body");add.Tone("Mark");Animate(false);};
        area.Play+=()=>{MarkAsset(a,ModifierKeys.None);AuditionAsset(a,area,false,a.Sound?a.Playhead:null);};
        area.Scrub+=(t,x)=>ScrubAsset(a,area,t,x);
        area.Changed+=()=>SyncAsset(a);
        area.Loaded+=async (_,_)=>{await LoadAsset(a);area.InvalidateVisual();if(a.Sound&&area.IsLoaded)Rail.SetWave(a.File,a.Wave,a.Duration);};
        return card;
    }
    private CancellationTokenSource? shelfScan;
    private async void ScrubAsset(Asset a,AssetStrip area,double t,bool active)
    {
        shelfScan?.Cancel();area.ScrubFrame=null;
        if(!active||!a.Stills&&a.Sound||a.Duration<=0||a.Unavailable||area.Playing)return;
        if(!a.Stills)a.Playhead=t;
        if(a.Type==3)return;
        area.ScrubFrame=Rail.Poster(a.File,t);
        using var scan=CancellationTokenSource.CreateLinkedTokenSource(lifetime.Token);
        shelfScan=scan;
        try
        {
            await Task.Delay(a.Type==5?75:65,scan.Token);
            if(a.Type==5)
            {
                var canvas=RenderPlan.Canvas(movie!);
                area.ScrubFrame=await MotionDocument.PosterAsync(a.File,scan.Token,canvas.Width,canvas.Height,t);
            }
            else area.ScrubFrame=await Tools.PosterAsync(a.File,Math.Clamp(t,0,Math.Max(0,a.Duration-.08)),320,scan.Token);
        }
        catch(OperationCanceledException){}
        catch(Exception){area.ScrubFrame=null;}
        finally{if(shelfScan==scan)shelfScan=null;}
    }
    private void SyncAsset(Asset asset)
    {
        foreach(var strip in strips)if(strip.Source==asset)strip.InvalidateVisual();
        if(audition!=asset)return;
        auditionStrip?.InvalidateVisual();sourceTrim?.InvalidateVisual();largeWave?.InvalidateVisual();
        if(assetPlaying)listenUntil=asset.Playhead<asset.Start||asset.Playhead>=asset.End?asset.Duration:asset.End;
        if(!asset.Stills)sourcePlayer.Position=TimeSpan.FromSeconds(asset.Playhead);
    }
    internal async Task PlaceGroupAsync(Asset[] group,double time,Lane lane)
    {
        if(movie==null||!Idle)return;
        var before=movie;var at=position;int count=undo.Count;
        foreach(var item in group)
        {
            if(!Idle)return;
            var previous=movie;
            await PlaceAssetAsync(item,time,lane);
            if(previous==movie)break;
            time+=item.Length;
        }
        if(group.Length>1&&undo.Count>count+1)
        {
            undo.RemoveRange(count,undo.Count-count);undo.Add((before,at));
            Notify($"已添加 {group.Length} 项素材。");
        }
    }
}
