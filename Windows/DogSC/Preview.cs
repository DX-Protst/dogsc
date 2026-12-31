using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace DogSC.Windows;

public partial class MainWindow
{
    private readonly AuxAudio sysPreview=new(), micPreview=new(), extraPreview=new();
    private readonly Dictionary<string,string> proxies=new(StringComparer.OrdinalIgnoreCase);
    private readonly HashSet<string> peaksStarted=new(StringComparer.OrdinalIgnoreCase);
    private readonly SemaphoreSlim peakLimit=new(1);
    private DirectoryInfo? previewFolder;
    private string? activePath,pipPath;
    private bool ready,playing,pipReady,pipPlaying;
    private double? auditionEnd;
    private double ignorePlayerUntil;
    private ZoomPlan plan=ZoomPlan.Create([],0);
    private ClickPoint[] points=[];
    private string? lastCaption;
    private double previewWidth,previewHeight;

    private void StartPeaks()
    {
        if(movie==null)return;
        foreach(var clip in movie.Scenes.Select(s=>s.Source.Video).Distinct())
            if (clip.HasAudio && peaksStarted.Add(clip.Path)) _=ReadPeakAsync(clip,lifetime.Token);
    }

    private async Task ReadPeakAsync(Clip clip,CancellationToken token)
    {
        try
        {
            await peakLimit.WaitAsync(token);
            try
            {
                var wave=await Tools.WaveformAsync(clip,token);
                if(!token.IsCancellationRequested && peaksStarted.Contains(clip.Path)) Rail.SetWave(clip.Path,wave);
            }
            finally {peakLimit.Release();}
        }
        catch (OperationCanceledException) {}
        catch (Exception) {peaksStarted.Remove(clip.Path);}
    }

    private void ClosePlayers()
    {
        Previews.Reset();HidePrepared();
        StopSkim();CloseAssetPreview();ClearComposite();CloseSound();
        ready=pipReady=pipPlaying=playing=false;
        activePath=pipPath=null;
        Player.Close();Player.Source=null;
        Pip.Close();Pip.Source=null;
        sysPreview.Close();micPreview.Close();extraPreview.Close();
        peaksStarted.Clear();
    }

    private void ShutdownPlayback()
    {
        ClosePlayers();
        if(previewFolder!=null)MediaTools.ClearScratch(previewFolder);
    }

    private void VideoReady(object sender,RoutedEventArgs e)
    {
        if (movie==null || Player.Source==null) return;
        ready=true;
        LoadingFrame.Visibility=Visibility.Collapsed;
        Transport.IsEnabled=true;
        Seek(position,true);
    }

    private void VideoEnded(object sender,RoutedEventArgs e)
    {
        if (movie==null || !playing || !ready||VirtualFrame) return;
        if (MediaClock.Now<ignorePlayerUntil && Player.Position.TotalSeconds+0.05<movie.Scenes[cursor.Index].Edit.Out) return;
        AdvanceScene();
    }

    private async void VideoFailed(object sender,ExceptionRoutedEventArgs e)
    {
        if (movie==null || activePath==null || lifetime.IsCancellationRequested) return;
        string failed=activePath;
        Pause();
        ready=false; Transport.IsEnabled=false;
        LoadingFrame.Visibility=Visibility.Visible;
        if(proxies.ContainsKey(failed))
        {
            LoadingMessage.Text="此视频无法预览。可尝试重新编码为标准 H.264 MP4。";
            Notify(LoadingMessage.Text);
            return;
        }
        LoadingMessage.Text="Windows 无法直接解码，正在建立兼容预览…";
        try
        {
            previewFolder??=Directory.CreateTempSubdirectory("dogsc-preview-");
            string file=Path.Combine(previewFolder.FullName,Guid.NewGuid().ToString("N")+".mp4");
            proxies[failed]=file;
            await Tools.ProxyAsync(failed,file,lifetime.Token);
            if (activePath==failed && !lifetime.IsCancellationRequested)
            {
                activePath=null;
                Seek(position,true);
                Notify("已建立兼容预览，导出仍使用原始文件。");
            }
        }
        catch (Exception ex)
        {
            if (activePath!=failed) return;
            LoadingMessage.Text="预览转码失败。请检查原始视频格式。";
            Notify(ex.Message);
        }
    }

    private void PipOpened(object sender,RoutedEventArgs e)
    {
        if (movie==null || Pip.Source==null)return;
        pipReady=true;
        FitPreview();
        SyncAux(true);QueuePausedPreview();
    }

    private void PipFailed(object sender, ExceptionRoutedEventArgs e)
    {
        pipReady=false;
        PipBorder.Visibility=Visibility.Collapsed;
        Notify("无法预览画中画文件，请检查视频格式。");
    }

    private void Play(object sender,RoutedEventArgs e)
    {
        if(!ready || movie==null || !Idle)return;
        if(playing){Pause();return;}
        if(position>=movie.Length-.01)Seek(0);
        if(Rail.Range is { } selected)
        {
            if(position<selected.Start || position>=selected.End-.01)Seek(selected.Start);
            auditionEnd=selected.End;
        }
        StartPlayback();
    }

    private void StartPlayback()
    {
        frameRequest?.Cancel();StopEffect();StopSkim();CloseAssetPreview();
        preparation.Interrupt();
        playing=true;
        HoldPreviews();Previews.Validate();
        if(Previews.Ready.Length>0)
        {
            timer.Interval=TimeSpan.FromMilliseconds(15);
            Previews.Frame(position);
        }
        UpdatePlayButton();
        virtualStart=MediaClock.Now-cursor.Local/viewRate;
        if(ready){if(!VirtualFrame)Player.Play();SyncAux(true);}
    }

    private void Pause()
    {
        auditionEnd=null;
        playing=false;
        HoldPreviews();Previews.DropFrames();
        timer.Interval=TimeSpan.FromMilliseconds(25);
        if(CachedPanel.Source!=null){HidePrepared();PaintComposition();DrawSelection();}
        if(ready)Player.Pause();
        if(pipPlaying)Pip.Pause();
        pipPlaying=false;
        sysPreview.Pause();micPreview.Pause();extraPreview.Pause();
        finalMonitor.Pause();foreach(var aux in trackPlayers.Values)aux.Pause();
        UpdatePlayButton();
        if(ready)QueuePausedPreview();
    }

    private void AdvanceScene()
    {
        if(movie==null)return;
        if(cursor.Index+1>=movie.Scenes.Length)
        {
            EndPlayback(movie.Length);return;
        }
        double next=cursor.Offset+movie.Scenes[cursor.Index].Length;
        if (auditionEnd is double end && end<=next+.001) {EndPlayback(end);return;}
        Seek(next,true);
    }

    internal void Seek(double time,bool refresh=false)
    {
        if(movie==null)return;
        StopEffect();StopSkim();
        if(audition!=null)CloseAssetPreview();
        position=Math.Clamp(time,0,movie.Length);
        var old=cursor.Index;
        cursor=movie.Locate(position);
        if(refresh||old!=cursor.Index)UpdatePresetLabel();
        Scene scene=movie.Scenes[cursor.Index];
        var file=scene.Source.Video;
        bool loading=activePath!=file.Path;
        if(loading)
        {
            ready=false;
            Transport.IsEnabled=false;
            activePath=file.Path;
            LoadingMessage.Text="正在加载画面…";
            LoadingFrame.Visibility=Visibility.Visible;
            Player.Close();
            Player.IsMuted=true;
            if(file.IsPicture)
            {
                Player.Source=null;ready=true;Transport.IsEnabled=true;LoadingFrame.Visibility=Visibility.Collapsed;
            }
            else
            {
                Player.Source=new Uri(proxies.GetValueOrDefault(file.Path,file.Path));
                Player.Play();Player.Pause();
            }
        }
        if(old!=cursor.Index || refresh || loading)
        {
            points=scene.Clicks();
            plan=scene.Plan(movie.DisplayAt(cursor.Index).Zoom);
            lastCaption=null;
            SyncSelectedScene();
            FitPreview();
        }
        if(ready)
        {
            virtualStart=MediaClock.Now-cursor.Local/viewRate;
            Player.SpeedRatio=scene.Edit.Speed*viewRate;
            double end=Math.Max(scene.Edit.In,scene.Edit.Out-.5/file.Fps);
            if(!file.IsPicture)
            {
                if(VirtualFrame)Player.Pause();
                Player.Position=TimeSpan.FromSeconds(scene.Edit.FreezeAt??Math.Min(cursor.Source,end));
            }
            ignorePlayerUntil=MediaClock.Now+.055;
            if(playing&&!VirtualFrame)Player.Play();
        }
        SyncAux(true);
        UpdateHead();QueuePausedPreview();
    }

    private void SyncAux(bool force)
    {
        if(movie==null)return;
        var scene=movie.Scenes[cursor.Index];
        var edit=scene.Edit;
        var source=scene.Source;
        var mix=movie.Sound;
        var view=movie.DisplayAt(cursor.Index);
        bool run=ready && playing;
        bool muted=SyncMonitor(run,force)||mix.Mute||voiceBusy;
        double volume=muted||VirtualFrame||edit.VideoSound!=null?0:edit.Volume*listenVolume;
        Player.IsMuted=!ready || edit.VideoSound!=null || source.HasSeparateAudio || muted || VirtualFrame;
        Player.Volume=Math.Clamp(volume*edit.Channels.Level(mix,false),0,1);
        sysPreview.Sync(source.SystemAudio,cursor.Source,edit.Speed*viewRate,volume*edit.Channels.Level(mix,false),run,force);
        micPreview.Sync(source.Microphone,cursor.Source-mix.MicDelay,edit.Speed*viewRate,volume*edit.Channels.Level(mix,true),run,force);
        extraPreview.Sync(mix.ExtraAudio,position-mix.ExtraStart,viewRate,muted?0:mix.ExtraVolume*listenVolume,run,force);
        string? file=view.Camera ? view.Overlay??source.Camera:null;
        if(file!=pipPath)
        {
            pipPath=file;pipReady=pipPlaying=false;
            Pip.Close(); Pip.Source=null;
            if (file!=null)
            {
                Pip.Source=new Uri(file);
                Pip.Play();Pip.Pause();
            }
        }
        double t=view.Overlay==null ? (edit.FreezeAt??cursor.Source)-source.CameraOffset : position;
        if(edit.FreezeAt!=null&&view.Overlay==null)run=false;
        bool show=pipReady && file!=null && t>=0 &&
            (!Pip.NaturalDuration.HasTimeSpan || t<Pip.NaturalDuration.TimeSpan.TotalSeconds);
        PipBorder.Visibility=Visible(show);
        if(!show){if(pipPlaying)Pip.Pause();pipPlaying=false;return;}
        if(force || (run && (!pipPlaying || Math.Abs(Pip.Position.TotalSeconds-t)>.12)))
            Pip.Position=TimeSpan.FromSeconds(t);
        Pip.SpeedRatio=viewRate*(movie.View.Overlay==null?edit.Speed:1);
        if(run && !pipPlaying)Pip.Play();
        else if(!run && pipPlaying)Pip.Pause();
        pipPlaying=run;
    }

    private void Tick(object? sender, EventArgs e)
    {
        if (phase is Phase.Recording or Phase.Paused) { RecordingTick();return; }
        if(voiceBusy)SampleVoice();
        if (!playing || !ready || movie==null || MediaClock.Now<ignorePlayerUntil) return;
        var edit=movie.Scenes[cursor.Index].Edit;
        double source=VirtualFrame?edit.In+(MediaClock.Now-virtualStart)*edit.Speed*viewRate:Player.Position.TotalSeconds;
        double local=Math.Clamp(edit.ToLocal(source),0,edit.Length);
        if(auditionEnd is double end && cursor.Offset+local>=end)
        {
            EndPlayback(end);return;
        }
        if(source>=edit.Out-1e-5){AdvanceScene();return;}
        position=cursor.Offset+local;
        cursor=cursor with {Source=source,Local=local};
        SyncAux(false);
        UpdateHead();
    }

    private void PreviousFrame(object sender,RoutedEventArgs e)=>Step(-1);
    private void NextFrame(object sender,RoutedEventArgs e)=>Step(1);
    private void Step(int direction)
    {
        if(movie==null)return;
        Pause();
        Seek(position+(double)direction/movie.Scenes[cursor.Index].Source.Video.Fps);
    }

    private void ResizeStage(object sender, SizeChangedEventArgs e) => FitPreview();
    private static SolidColorBrush Hex(string text) => new((Color)ColorConverter.ConvertFromString("#"+text));

    private void FitPreview()
    {
        if(movie==null || Stage.ActualWidth<1 || Stage.ActualHeight<1)return;
        var first=RenderPlan.Canvas(movie);
        var clip=movie.Scenes[cursor.Index].Source.Video;
        var view=movie.DisplayAt(cursor.Index);
        double fit=Math.Min(Stage.ActualWidth/first.Width,Stage.ActualHeight/first.Height);
        previewWidth=MovieCanvas.Width=first.Width*fit;
        previewHeight=MovieCanvas.Height=first.Height*fit;
        MovieCanvas.Clip=previewOnly?null:new System.Windows.Media.RectangleGeometry(new Rect(0,0,previewWidth,previewHeight),9,9);
        MovieCanvas.Background=Hex(view.Background);
        double imageFit=Math.Min(previewWidth/clip.Width,previewHeight/clip.Height)*(1-2*view.Inset);
        Viewport.Width=Player.Width=clip.Width*imageFit;
        Viewport.Height=Player.Height=clip.Height*imageFit;
        double font=previewHeight*view.CaptionSize;
        CaptionLine.FontSize=Math.Max(7,font);
        CaptionLine.Foreground=Hex(view.CaptionColor);
        CaptionBox.MaxWidth=previewWidth*.9;
        CaptionBox.Margin=new Thickness(0,0,0,previewHeight/16);
        CaptionBox.Background=view.CaptionBox?new SolidColorBrush(Color.FromArgb(147,10,10,10)):Brushes.Transparent;
        if(pipReady && Pip.NaturalVideoWidth>0 && Pip.NaturalVideoHeight>0)
        {
            double scale=Math.Min(previewWidth*view.CameraWidth/Pip.NaturalVideoWidth,
                previewHeight*.72/Pip.NaturalVideoHeight);
            double border=Math.Max(1,Math.Min(previewWidth,previewHeight)*.002);
            PipBorder.BorderThickness=new Thickness(border);
            PipBorder.Width=Pip.NaturalVideoWidth*scale+2*border;
            PipBorder.Height=Pip.NaturalVideoHeight*scale+2*border;
            PipBorder.Margin=new Thickness(Math.Min(previewWidth,previewHeight)*.04);
            PipBorder.HorizontalAlignment=view.CameraCorner is Corner.TopLeft or Corner.BottomLeft ? HorizontalAlignment.Left:HorizontalAlignment.Right;
            PipBorder.VerticalAlignment=view.CameraCorner is Corner.TopLeft or Corner.TopRight?VerticalAlignment.Top:VerticalAlignment.Bottom;
            Pip.RenderTransform=new ScaleTransform(view.Mirror&&!FrameComposer.Required(movie,cursor.Index)?-1:1,1);
        }
        UpdateHead();
    }

    private void UpdateHead()
    {
        if(movie==null)return;
        Playhead.Text=Stamp(position);
        Scrub.Set(position/movie.Length);
        Rail.SetHead(position,cursor.Index,playing);
        var view=plan.At(cursor.Local);
        double w=Viewport.Width, h=Viewport.Height;
        if(!double.IsFinite(w) || !double.IsFinite(h))return;
        bool compose=FrameComposer.Required(movie,cursor.Index);
        Camera.Matrix=compose?Matrix.Identity:new Matrix(view.Scale,0,0,view.Scale,(.5-view.X*view.Scale)*w,(.5-view.Y*view.Scale)*h);
        Ring.Visibility=Visibility.Collapsed;
        if(movie.View.ClickRings && points.Length>0)
        {
            int lo=0,hi=points.Length;
            while(lo<hi){int mid=lo+(hi-lo)/2;if(points[mid].Time<=cursor.Local)lo=mid+1;else hi=mid;}
            if(lo>0 && cursor.Local-points[lo-1].Time is >=0 and <.38)
            {
                var p=points[lo-1];
                double size=Math.Max(10,h*.048);
                Ring.Width=Ring.Height=size;
                Ring.Opacity=Math.Clamp((.38-(cursor.Local-p.Time))/.23,0,1);
                Canvas.SetLeft(Ring,w*p.X-size/2);Canvas.SetTop(Ring,h*p.Y-size/2);
                Ring.Visibility=Visibility.Visible;
            }
        }
        var cues=movie.Scenes[cursor.Index].Edit.Captions;
        string text=movie.View.ShowCaptions && cues.Length>0
            ? string.Join("\n",cues.Where(c=>c.Covers(cursor.Source)).Select(c=>c.Text)):"";
        if(text!=lastCaption)
        {
            lastCaption=text;
            CaptionLine.Text=text;
            CaptionBox.Visibility=Visible(text.Length>0&&!compose);
        }
        if(!ShowPrepared())PaintComposition();
        DrawSelection();
        if(!playing&&layered!=null)QueuePausedPreview();
    }

    private void AddFocus(object sender,MouseButtonEventArgs e)
    {
        if (!Idle || movie==null || !ready) return;
        Pause();
        var edit=movie.Scenes[cursor.Index].Edit;
        if(cursor.Source>=edit.Out){Notify("请先将播放头移到片段内。");return;}
        var p=e.GetPosition(Player);
        var click=new ClickPoint(cursor.Source,Math.Clamp(p.X/Player.ActualWidth,0,1),Math.Clamp(p.Y/Player.ActualHeight,0,1));
        if(layered!=null)
        {
            var mouse=e.GetPosition(Composed);
            var original=layered.Motion.At(cursor.Local,layered.Width,layered.Height).Unproject(
                (float)(mouse.X*layered.Width/previewWidth),(float)(mouse.Y*layered.Height/previewHeight));
            if(original==null)return;
            click=click with {X=original.Value.X,Y=original.Value.Y};
        }
        var next=movie.Update(cursor.Index,edit with {Added=[.. edit.Added,click]});
        Apply(next,position,movie.View.Zoom>1?"已添加运镜焦点。按空格预览，Ctrl + Z 撤销。":"已添加焦点。请在画面面板开启缩放。");
    }
}
