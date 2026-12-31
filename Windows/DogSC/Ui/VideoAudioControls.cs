using System.Windows.Controls;

namespace DogSC.Windows;

public partial class MainWindow
{
    private OptionRow? SoundAction(Pick target)
    {
        if(movie==null)return null;
        if(movie.SoundGroup(target) is {} group)
            return new("重新关联到原视频",()=>ChangeAssociation(target),"link",Enabled:movie.CanLink(group));
        if(target.Kind==SelectKind.Scene||target.Kind==SelectKind.Element&&movie.Items[target.Index].Kind==ElementKind.Video)
            return new("分离音频",()=>ChangeAssociation(target),"waveform",Enabled:movie.CanSeparate(target));
        return null;
    }

    internal void ChangeAssociation(Pick target)
    {
        if(movie==null||!Idle)return;
        try
        {
            var group=movie.SoundGroup(target);
            var (next,selection)=group is {} g?movie.Reconnect(g):movie.Separate(target);
            var at=TimingOf(next,selection)!.Value;
            var lane=TrackOf(next,selection);
            Rail.Folded.Remove(lane);Rail.Collapsed.Remove(lane);
            ForgetMany();picked=selection;
            pane=selection.Kind==SelectKind.Scene?Pane.Clip:lane==Lane.Overlay?Pane.Element:Pane.Audio;
            Apply(next,position>=at.Start&&position<at.End?position:at.Start,
                group==null?"声音已分离到音频轨。":"已按原视频的源时间重新关联。");
            Rail.Reveal(lane);
            if(!inspectorVisible&&ActualWidth>=965)SetInspector(true);
        }
        catch(InvalidOperationException error){Notify(error.Message);}
    }

    private void AudioLink(Pick target)
    {
        if(SoundAction(target) is not {} operation)return;
        var button=StudioKit.Wide(operation.Icon,operation.Title,operation.Handler).Paint("Well").Space(0,5,0,4);
        button.IsEnabled=operation.Enabled;
        if(!operation.Enabled)button.ToolTip=operation.Icon=="link"?"原视频或对应声音已被删除。":"当前片段没有可分离的声音。";
        Append(button);
    }

    private void PictureSound()
    {
        if(movie==null)return;
        var cut=Current.Edit;var mix=movie.Sound;
        var target=new Pick(SelectKind.Scene,cursor.Index);
        if(cut.VideoSound?.Detached!=null){Help("声音已分离到音频轨");AudioLink(target);return;}
        var media=Current.Source;
        bool mic=cut.VideoSound?.Parts.Any(p=>p.Origin.Microphone)??(media.Microphone!=null);
        bool system=cut.VideoSound?.Parts.Any(p=>!p.Origin.Microphone)??
            (media.SystemAudio!=null||!media.HasSeparateAudio&&media.Video.HasAudio);
        if(!mic&&!system)return;
        TitleLine("声音");
        var settings=cut.Channels;
        void Edit(Func<PictureMix,PictureMix> update,string? key=null)=>AdjustCut(c=>c with{Channels=update(c.Channels)},key);
        if(system)
        {
            Percent(mic?"系统声音":"音量",settings.SystemGain??mix.SystemVolume,mix.SystemVolume,
                v=>Edit(s=>s with{SystemGain=v},"pictureSystem"),0,2);
            Check(mic?"系统声音静音":"静音",settings.SystemMute??mix.SystemMute,b=>Edit(s=>s with{SystemMute=b}));
        }
        if(mic)
        {
            Percent("麦克风",settings.MicGain??mix.MicVolume,mix.MicVolume,v=>Edit(s=>s with{MicGain=v},"pictureMic"),0,2);
            Check("麦克风静音",settings.MicMute??mix.MicMute,b=>Edit(s=>s with{MicMute=b}));
        }
        if(cut.Volume!=1)Percent("片段总音量",cut.Volume,1,v=>AdjustCut(c=>c with{Volume=v},"volume"),0,2);
        if(settings!=new PictureMix()||cut.Volume!=1)
            ActionButton("refresh","跟随全片声音设置",()=>AdjustCut(c=>c with{Channels=new(),Volume=1}));
        AudioLink(target);
    }
}
