using System.Diagnostics;

namespace DogSC.Windows;

public partial class MainWindow
{
    private readonly Dictionary<int,AuxAudio> trackPlayers=[];
    private readonly AuxAudio finalMonitor=new();
    private Movie? mixFor;
    private string? monitorFile;
    private CancellationTokenSource? mixRender;
    private bool monitorActive;
    private readonly HashSet<Asset> wavesPending=[];
    private static bool SameMix(Movie a,Movie b)
    {
        if((a.Sound with{MatchLoudness=false})!=(b.Sound with{MatchLoudness=false})||a.Scenes.Length!=b.Scenes.Length||a.Tracks!=b.Tracks)return false;
        if(a.SoundItems.Any(SpeechDips.Ducks)&&!a.Subtitles().Select(c=>(c.Start,c.End))
            .SequenceEqual(b.Subtitles().Select(c=>(c.Start,c.End))))return false;
        bool fx=a.Sound.Fx.Enabled;
        if(fx&&(a.View.Zoom!=b.View.Zoom||a.View.ContinuousMotion!=b.View.ContinuousMotion||a.View.Decor.Crop!=b.View.Decor.Crop))return false;
        for(int i=0;i<a.Scenes.Length;i++)
        {
            var s=a.Scenes[i];var t=b.Scenes[i];
            if(s.Source!=t.Source)return false;
            var x=s.Edit;var y=t.Edit;
            if(x.In!=y.In||x.Out!=y.Out||x.Speed!=y.Speed||x.Volume!=y.Volume||x.FreezeAt!=y.FreezeAt||
                (fx&&(x.Added!=y.Added||x.HintBlocks!=y.HintBlocks||x.SuppressClicks!=y.SuppressClicks||
                x.Style?.Zoom!=y.Style?.Zoom||x.Style?.ContinuousMotion!=y.Style?.ContinuousMotion||x.Style?.Decor.Crop!=y.Style?.Decor.Crop||x.DisableAutomatic!=y.DisableAutomatic)))return false;
        }
        return a.SoundItems.SequenceEqual(b.SoundItems)&&(!fx||a.Items.Where(e=>e.IsLens).SequenceEqual(b.Items.Where(e=>e.IsLens)));
    }
    private void ClearMonitor()
    {
        mixRender?.Cancel();
        mixFor=null;finalMonitor.Close();monitorActive=false;
        if(monitorFile!=null){TakeFiles.TryDelete(monitorFile);monitorFile=null;}
    }
    private void CloseSound()
    {
        ClearMonitor();
        effectPlayer.Close();
        foreach(var item in trackPlayers.Values)item.Close();
        trackPlayers.Clear();wavesPending.Clear();
    }
    private async Task LoadWave(Asset a)
    {
        await LoadAsset(a);
        if(!lifetime.IsCancellationRequested&&a.Wave.Length>0)Rail.SetWave(a.File,a.Wave,a.Duration);
        if(a.Wave.Length==0)wavesPending.Remove(a);
    }
    // Keep the interactive mix live during drags. Once the controls settle the exact same
    // graph used for the final soundtrack takes over, including voice gain and limiting.
    private async void ScheduleMixPreview()
    {
        if(movie==null)return;
        var film=movie;
        foreach(var item in movie.Items.Where(e=>e.AudioOnly&&e.File!=null))
        {
            var a=GetAsset(item.File!);
            if(wavesPending.Add(a))_=LoadWave(a);
        }
        if(mixFor!=null&&SameMix(mixFor,film))return;
        ClearMonitor();
        if(film.Sound.Mute||!(film.Sound.Adaptive||film.Sound.Fx.Enabled||film.SoundItems.Any()||
            film.Sound.MicVolume>1||film.Sound.SystemVolume>1||film.Scenes.Any(s=>s.Edit.Volume>1||s.Edit.Speed!=1)))return;
        mixFor=film;
        using var cts=CancellationTokenSource.CreateLinkedTokenSource(lifetime.Token);mixRender=cts;
        string? temp=null;
        try
        {
            await Task.Delay(230,cts.Token);
            if(!await Task.Run(()=>film.HasAudio,cts.Token))return;
            previewFolder??=Directory.CreateTempSubdirectory("dogsc-preview-");
            temp=Path.Combine(previewFolder.FullName,$"monitor-{Guid.NewGuid():N}.m4a");
            await Tools.RenderAsync(film with{Sound=film.Sound with{MatchLoudness=false}},new(FormatKind.Audio),temp,null,cts.Token);
            cts.Token.ThrowIfCancellationRequested();
            monitorFile=temp;temp=null;
            SyncAux(true);
        }
        catch(OperationCanceledException){}
        catch(Exception ex){Debug.WriteLine(ex);if(Interactive)Notify("完整混音试听暂不可用。"+ex.Message);}
        finally
        {
            if(temp!=null)TakeFiles.TryDelete(temp);
            if(mixRender==cts)mixRender=null;
        }
    }
    private bool SyncMonitor(bool run,bool force)
    {
        if(movie==null)return false;
        double listen=movie.Sound.Mute||voiceBusy?0:listenVolume;
        bool use=monitorFile!=null&&finalMonitor.Ready;
        finalMonitor.Sync(monitorFile,position,viewRate,listen,run&&use,force||use!=monitorActive);
        monitorActive=use;
        if(!use)
        {
            for(int i=0;i<movie.Items.Length;i++)
            {
                var e=movie.Items[i];
                if(e.Muted||e.Hidden||e.File==null||(!e.AudioOnly&&!e.Sound)||!movie.Tracks.Visible(e.Lane)
                    ||e.Start>position+.3||e.End<=position)continue;
                if(!trackPlayers.TryGetValue(i,out var player))
                {
                    trackPlayers[i]=player=new AuxAudio();
                    player.Failed+=s=>Notify(s);
                }
                double t=position-e.Start;
                var audio=e.Audio;
                double gain=t>=0?listen*audio.Gain:0;
                if(audio.FadeIn>0)gain*=Math.Clamp(t/Math.Min(e.Length/2,audio.FadeIn),0,1);
                if(audio.FadeOut>0)gain*=Math.Clamp((e.Length-t)/Math.Min(e.Length/2,audio.FadeOut),0,1);
                if(SpeechDips.Ducks(e))gain*=SpeechDips.For(movie).At(e,position);
                player.Sync(e.File,e.SourceIn+Math.Max(0,t)*e.Speed,viewRate*e.Speed,gain,run&&t>=0,force,audio.Pan,audio.Loop);
            }
        }
        foreach(var i in trackPlayers.Keys.ToArray())
        {
            if(!use&&i<movie.Items.Length)
            {
                var e=movie.Items[i];
                if(!e.Muted&&!e.Hidden&&e.File!=null&&(e.AudioOnly||e.Sound)&&movie.Tracks.Visible(e.Lane)
                    &&e.Start<=position+.3&&e.End>position)continue;
            }
            trackPlayers[i].Close();trackPlayers.Remove(i);
        }
        return use;
    }
}
