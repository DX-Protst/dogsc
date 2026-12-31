using System.Runtime.CompilerServices;

namespace DogSC.Windows;

/// <summary>Per-picture controls inherit the channel settings until the user overrides them.</summary>
internal sealed record PictureMix(double? SystemGain=null,double? MicGain=null,bool? SystemMute=null,bool? MicMute=null)
{
    internal double Level(Mix mix,bool mic)=>mic?
        (MicMute??mix.MicMute)?0:MicGain??mix.MicVolume:
        (SystemMute??mix.SystemMute)?0:SystemGain??mix.SystemVolume;
    internal bool Valid=>SystemGain is not (<0 or >2)&&MicGain is not (<0 or >2);
    internal static readonly PictureMix Unity=new(1,1,false,false);
}

/// <summary>Maps this sound's file clock to the source video, independently of its timeline placement.</summary>
internal sealed record AudioOrigin(Guid Group,bool Microphone,bool Recording,double VideoZero,double VideoPerAudio,double Rate)
{
    internal bool Valid=>Group!=Guid.Empty&&Math.Abs(VideoZero)<=86400*32d&&VideoPerAudio is >=.015625 and <=64&&Rate is >=.25 and <=4;
}

internal sealed record LocalSound(string Path,double Start,double Length,double SourceIn,double Speed,ElementKind Kind,
    string Name,AudioStyle Audio,bool Muted,AudioOrigin Origin)
{
    // A free move changes only the output clock. Trimming changes the source and is retained.
    internal static LocalSound From(Element e)
    {
        var o=e.Origin!;
        return new(e.File!,o.VideoZero+e.SourceIn*o.VideoPerAudio,e.Length*o.Rate,e.SourceIn,e.Speed/o.Rate,e.Kind,e.Name,
            e.Audio with{FadeIn=e.Audio.FadeIn*o.Rate,FadeOut=e.Audio.FadeOut*o.Rate},e.Muted,o);
    }
    internal Element? At(double time,double source,double length,double rate,double volume)
    {
        double first=Math.Max(source,Start),last=Math.Min(source+length*rate,Start+Length);
        if(last<=first+1e-8)return null;
        var style=Audio with{Gain=volume*Audio.Gain,FadeIn=Math.Max(0,Audio.FadeIn-(first-Start))/rate,
            FadeOut=Math.Max(0,Audio.FadeOut-(Start+Length-last))/rate};
        return new(Kind,time+(first-source)/rate,time+(last-source)/rate,UnitRect.Full)
        {
            Name=Name,File=Path,SourceIn=SourceIn+(first-Start)*Speed,Speed=Speed*rate,Audio=style,Muted=Muted,Origin=Origin
        };
    }
}

/// <summary>A detached owner is silent. Native parts allow an unedited group to return to
/// the recording's normal mixer. A linked owner carries surviving edits in video-local time.</summary>
internal sealed record VideoSound(Guid? Detached,LocalSound[] Parts)
{
    public bool Equals(VideoSound? other)=>ReferenceEquals(this,other)||
        other!=null&&other.Detached==Detached&&Parts!=null&&other.Parts!=null&&Parts.SequenceEqual(other.Parts);
    public override int GetHashCode()=>HashCode.Combine(Detached,Parts?.Length);
    internal VideoSound Paths(Func<string,string> translate)
    {
        if(Parts==null||Parts.Length>10000||Parts.Any(p=>p==null||string.IsNullOrWhiteSpace(p.Path)))
            throw new InvalidDataException("视频声音片段无效。");
        return this with{Parts=Parts.Select(p=>p with{Path=translate(p.Path)}).ToArray()};
    }
    internal IEnumerable<Element> Project(double time,double source,double length,double rate,Func<bool,double> volume)
    {
        if(Detached!=null)yield break;
        foreach(var part in Parts)
            if(part.At(time,source,length,rate,volume(part.Origin.Microphone)) is {} audio)yield return audio;
    }
}

/// <summary>Copies share a new group only with siblings in the same paste operation.</summary>
internal sealed class AudioCopies
{
    private readonly Dictionary<Guid,Guid> groups=[];
    private Guid Group(Guid old)
    {
        if(!groups.TryGetValue(old,out Guid id))groups.Add(old,id=Guid.NewGuid());
        return id;
    }
    private VideoSound? Copy(VideoSound? sound)=>sound?.Detached is {} group?new(Group(group),[]):sound;
    internal Scene Copy(Scene item)=>item with{Edit=item.Edit with{VideoSound=Copy(item.Edit.VideoSound)}};
    internal Element Copy(Element item)=>item with{VideoSound=Copy(item.VideoSound),
        Origin=item.Origin is {} o?o with{Group=Group(o.Group)}:null};
}

internal sealed partial record Movie
{
    private static readonly ConditionalWeakTable<Movie,Element[]> SoundCache=new();
    internal Element[] SoundItems=>SoundCache.GetValue(this,m=>m.ProgramSounds().ToArray());
    internal IEnumerable<string> LinkedFiles=>Scenes.Select(s=>s.Edit.VideoSound).Concat(Items.Select(e=>e.VideoSound))
        .OfType<VideoSound>().SelectMany(a=>a.Parts).Select(p=>p.Path);

    internal static Element? TemplateSound(Element item)
    {
        if(item.Kind!=ElementKind.Html||item.File==null||item.Muted||item.Hidden||item.StillAt!=null||item.MotionGain==0)return null;
        var score=item.AttachedSound==null?MotionSoundScore.Resolve(item.File):null;
        if((item.AttachedSound??score?.File) is not string file)return null;
        double end=score==null?item.End:Math.Min(item.End,item.Start+(score.Length-item.SourceIn)/item.Speed);
        if(end<=item.Start+.00001)return null;
        return new(ElementKind.Audio,item.Start,end,UnitRect.Full){File=file,Name=item.Name,
            Audio=new(item.MotionGain??MotionFoley.Gain),SourceIn=item.SourceIn,Speed=item.Speed};
    }
    private IEnumerable<Element> ProgramSounds()
    {
        double length=Length;
        foreach(var item in Items)
        {
            if(item.Muted||item.Hidden||item.File==null||item.Start>=length||!Tracks.Visible(item.Lane))continue;
            if(item.Kind==ElementKind.Html)
            {
                if(TemplateSound(item) is {} score)yield return score;
            }
            else if(item.Kind==ElementKind.Video&&item.VideoSound!=null)
            {
                if(item.Sound)foreach(var e in item.VideoSound.Project(item.Start,item.SourceIn,item.Length,item.Speed,_=>item.Audio.Gain))
                    if(!e.Muted)yield return e;
            }
            else if(item.AudioOnly||item.Sound)yield return item;
        }
        double offset=0;
        foreach(var scene in Scenes)
        {
            var cut=scene.Edit;
            if(cut.FreezeAt==null&&cut.Motion is {} motion&&Tracks.Visible(Lane.Picture)&&
                TemplateSound(motion with{Start=offset,End=offset+cut.Length,SourceIn=cut.In,Speed=cut.Speed}) is {} score)
                yield return score;
            if(cut.FreezeAt==null&&cut.VideoSound is {} audio)
                foreach(var e in audio.Project(offset,cut.In,cut.Length,cut.Speed,mic=>cut.Channels.Level(Sound,mic)*cut.Volume))
                    if(!e.Muted)yield return e;
            offset+=scene.Length;
        }
    }

    internal Guid? SoundGroup(Pick target)=>target.Kind switch
    {
        SelectKind.Scene=>Scenes[target.Index].Edit.VideoSound?.Detached,
        SelectKind.Element=>Items[target.Index].VideoSound?.Detached??Items[target.Index].Origin?.Group,
        _=>null
    };
    internal bool CanLink(Guid group)=>Items.Any(e=>e.Origin?.Group==group)&&
        (Items.Any(e=>e.VideoSound?.Detached==group)||Scenes.Any(s=>s.Edit.VideoSound?.Detached==group));
    internal bool CanSeparate(Pick target)
    {
        if(target.Kind==SelectKind.Scene)
        {
            var s=Scenes[target.Index];var cut=s.Edit;
            return cut.FreezeAt==null&&cut.Motion==null&&cut.VideoSound?.Detached==null&&
                (s.Source.HasSound||cut.VideoSound!=null);
        }
        return target.Kind==SelectKind.Element&&Items[target.Index] is {Kind:ElementKind.Video,StillAt:null} e
            &&e.VideoSound?.Detached==null&&(e.Sound||e.VideoSound!=null||e.HasSourceAudio);
    }

    internal (Movie Film,Pick Target) Separate(Pick target)
    {
        if(!CanSeparate(target))throw new InvalidOperationException("该片段没有可分离的声音。");
        Guid group=Guid.NewGuid();
        List<Element> audio=[];
        int index=target.Index;
        bool primary=target.Kind==SelectKind.Scene;
        var cut=primary?Scenes[index].Edit:null;
        var layer=primary?null:Items[index];
        var link=cut?.VideoSound??layer?.VideoSound;
        double time=primary?Start(index):layer!.Start;
        double source=cut?.In??layer!.SourceIn,rate=cut?.Speed??layer!.Speed,duration=cut?.Length??layer!.Length;
        double Volume(bool mic)=>primary?cut!.Channels.Level(Sound,mic)*cut.Volume:layer!.Audio.Gain;
        void Add(Element e,bool mic,bool recording)
        {
            if(e.Length<=.0001)return;
            if(e.Speed is <.25 or >4)throw new InvalidOperationException("声音速度已超出可编辑范围，请先调整视频速度。");
            double ratio=rate/e.Speed;
            var origin=new AudioOrigin(group,mic,recording,source+(e.Start-time)*rate-e.SourceIn*ratio,ratio,rate);
            audio.Add(e with{Origin=origin,Audio=e.Audio with{Gain=Math.Min(4,e.Audio.Gain)},Muted=e.Muted||layer is {Sound:false} or {Muted:true}});
        }
        if(link!=null)
        {
            foreach(var e in link.Project(time,source,duration,rate,Volume))
                Add(e,e.Origin!.Microphone,e.Origin.Recording);
        }
        else if(primary)
        {
            var media=Scenes[index].Source;
            void Channel(string path,bool mic)
            {
                double delay=mic?Sound.MicDelay:0;
                double start=time+Math.Max(0,(delay-source)/rate);
                bool muted=mic?cut!.Channels.MicMute??Sound.MicMute:cut!.Channels.SystemMute??Sound.SystemMute;
                double gain=mic?cut.Channels.MicGain??Sound.MicVolume:cut.Channels.SystemGain??Sound.SystemVolume;
                var name=mic?"麦克风":media.HasSeparateAudio?"系统声音":Path.GetFileNameWithoutExtension(path);
                Add(new(ElementKind.Audio,start,time+duration,UnitRect.Full){File=path,Name=name,SourceIn=Math.Max(0,source-delay),
                    Speed=rate,Muted=muted,Audio=new(gain*cut.Volume,Voice:mic||media.Microphone==null)},mic,true);
            }
            if(media.SystemAudio!=null)Channel(media.SystemAudio,false);
            if(media.Microphone!=null)Channel(media.Microphone,true);
            if(!media.HasSeparateAudio&&media.Video.HasAudio)Channel(media.Video.Path,false);
        }
        else
        {
            Add(new(ElementKind.Audio,time,time+duration,UnitRect.Full){File=layer!.File,Name=layer.Label,SourceIn=source,
                Speed=rate,Audio=layer.Audio},false,false);
        }
        if(audio.Count==0)throw new InvalidOperationException("该时段没有可分离的声音。");
        var detached=new VideoSound(group,link==null?audio.Select(LocalSound.From).ToArray():[]);
        var next=primary?Update(index,cut! with{VideoSound=detached}):Set(index,layer! with{VideoSound=detached});
        next=next with{Items=[..next.Items,..audio]};
        if(TrackProtection.Conflict(this,next)!=null)throw new InvalidOperationException("请先解锁视频和声音轨道。");
        return (next,new(SelectKind.Element,Items.Length));
    }

    internal (Movie Film,Pick Target) Reconnect(Guid group)
    {
        if(!CanLink(group))throw new InvalidOperationException("原视频或对应声音已被删除。");
        var parts=Items.Where(e=>e.Origin?.Group==group).Select(LocalSound.From).ToArray();
        var link=new VideoSound(null,parts);
        bool Unchanged(VideoSound sound)=>sound.Parts.Length==parts.Length&&sound.Parts.All(parts.Contains);
        var scenes=Scenes.ToArray();
        var items=Items.Where(e=>e.Origin?.Group!=group).ToArray();
        Pick? selection=null;
        for(int i=0;i<scenes.Length;i++)
        {
            var cut=scenes[i].Edit;
            if(cut.VideoSound is not {} sound||sound.Detached!=group)continue;
            selection??=new(SelectKind.Scene,i);
            cut=Unchanged(sound)?cut with{VideoSound=null}:
                cut with{VideoSound=link,Volume=1,Channels=PictureMix.Unity};
            scenes[i]=scenes[i] with{Edit=cut};
        }
        for(int i=0;i<items.Length;i++)
        {
            var item=items[i];
            if(item.VideoSound is not {} sound||sound.Detached!=group)continue;
            selection??=new(SelectKind.Element,i);
            items[i]=Unchanged(sound)?item with{VideoSound=null}:
                item with{VideoSound=link,Audio=new(),Sound=true,Muted=false};
        }
        var film=this with{Items=items,Scenes=scenes};
        if(TrackProtection.Conflict(this,film)!=null)throw new InvalidOperationException("请先解锁视频和声音轨道。");
        return (film,selection!.Value);
    }
}
