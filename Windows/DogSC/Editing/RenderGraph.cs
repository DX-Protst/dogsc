using System.Globalization;
using static DogSC.Windows.MediaTools;

namespace DogSC.Windows;

/// <summary>Build a graph from typed numeric settings. Only FFmpeg arguments carry user file paths.
/// Filter filenames in the scratch directory are generated and have no user-controlled characters.</summary>
internal sealed class RenderGraph
{
    private readonly List<string> inputs = [];
    private readonly List<string> filters = [];
    private readonly Movie movie;
    private readonly RenderPlan plan;
    private readonly RenderPart part;
    private readonly Scene scene;
    private readonly Cut cut;
    private readonly string folder;
    private readonly CancellationToken token;
    internal bool Composed {get;private set;}
    private readonly AudioPreparation? preparation;
    private bool measuring;
    private int inputCount;
    private int sourceInput = -1;
    private string Id => part.Index.ToString("D4",CultureInfo.InvariantCulture);

    public RenderGraph(Movie movie,RenderPlan plan, RenderPart part, string folder, CancellationToken token, AudioPreparation? preparation=null)
    {
        this.movie = movie;
        this.preparation = preparation;
        this.plan = plan;
        this.part = part;
        this.folder = folder;
        this.token = token;
        scene = part.Scene;
        cut = scene.Edit;
    }

    public string[] Build(ExportOptions options, VideoEncoding codec, bool intermediate, string destination,
        bool speechSamples=false,bool measureMix=false)
    {
        measuring=measureMix;
        bool video = options.Format != FormatKind.Audio;
        bool audio = movie.HasAudio && !movie.Sound.Mute;
        if (!audio && !video) throw new InvalidOperationException("当前工程没有可导出的声音，或已打开全片静音。");
        Composed=video&&FrameComposer.Required(movie,part.Index);
        if(Composed)
        {
            inputs.AddRange(["-f","rawvideo","-pixel_format","bgra","-video_size",$"{plan.Width}x{plan.Height}",
                "-framerate",Number(plan.Fps),"-i","pipe:0"]);
            filters.Add("[0:v:0]format=yuv420p[video]");
            inputCount++;
        }
        if ((video&&!Composed) || (cut.VideoSound==null&&!scene.Source.HasSeparateAudio && scene.Source.Video.HasAudio && audio&&cut.FreezeAt==null
            &&(preparation==null||preparation.For(scene.Source.Video.Path)==scene.Source.Video.Path)))
            sourceInput = Input(scene.Source.Video.Path,cut.In,cut.Out-cut.In);
        if (video&&!Composed) BuildVideo();
        if (audio) BuildAudio();
        // A silent part of an audio-only timeline still needs the same exact number of samples.
        var args = new List<string> { "-nostdin", "-hide_banner", "-v", "error", "-n", "-stats_period", "0.2" };
        args.AddRange(inputs);
        args.AddRange(["-filter_complex",string.Join(';',filters)]);
        if(speechSamples||measureMix)
        {
            // The output clock and mix must match playback, including freezes, fades, and speed changes.
            if(video||!audio)throw new InvalidOperationException("语音分析需要独立的声音轨道。");
            args.AddRange(["-map","[sound]","-ar","48000","-ac","2","-c:a",measureMix?"pcm_f32le":"pcm_s16le","-f",measureMix?"f32le":"s16le","pipe:1"]);
            return args.ToArray();
        }
        if (video)
        {
            args.AddRange(["-map","[video]"]);
            args.AddRange(codec.Arguments(false,options.Quality));
            args.AddRange(["-g", (plan.Fps*2).ToString(CultureInfo.InvariantCulture), "-fps_mode","cfr"]);
            if (!intermediate && options.Format == FormatKind.Hevc) args.AddRange(["-tag:v","hvc1"]);
        }
        if (audio)
        {
            args.AddRange(["-map","[sound]","-ar","48000","-ac","2"]);
            args.AddRange(intermediate ? ["-c:a","pcm_s16le"] : ["-c:a","aac","-b:a","192k"]);
        }
        if (!intermediate) args.AddRange(["-movflags","+faststart"]);
        args.AddRange(["-t",Number(part.Length),"-map_metadata","-1","-map_chapters","-1","-progress","pipe:1",destination]);
        return args.ToArray();
    }

    private int Input(string file, double start, double duration)
    {
        inputs.AddRange(["-protocol_whitelist","file"]);
        inputs.AddRange(WaveInput(file));
        if (start > 0) inputs.AddRange(["-ss",Number(start)]);
        inputs.AddRange(["-t", Number(duration+.15), "-i",file]);
        return inputCount++;
    }

    private void BuildVideo()
    {
        var view = movie.DisplayAt(part.Index);
        var clip = scene.Source.Video;
        string stream = $"[{sourceInput}:v:0]crop={clip.Width}:{clip.Height}:0:0,setpts=(PTS-STARTPTS)/{Number(cut.Speed)}," +
            $"tpad=stop_mode=clone:stop_duration=0.25,fps={part.Fps}:start_time=0,trim=end_frame={part.Frames},setsar=1";
        var zoom = scene.Plan(view.Zoom);
        if (zoom.Count > 0)
        {
            string commands = $"view{Id}.txt";
            if (WriteCommands(Path.Combine(folder,commands),clip with { Fps = part.Fps },
                new EditRange(0,part.Length), zoom,token))
                stream += $",sendcmd=f={commands},crop@view={clip.Width}:{clip.Height}:0:0";
        }

        int w = plan.Width, h = plan.Height;
        // Set a constant scale target before padding, even while the upstream crop dimensions change.
        double fit = Math.Min(w/(double)clip.Width,h/(double)clip.Height)*(1-2*view.Inset);
        int imageW = RenderPlan.Even(clip.Width*fit), imageH = RenderPlan.Even(clip.Height*fit);
        stream += $",scale={imageW}:{imageH}:flags=bicubic,setsar=1,format=yuv420p";
        if (imageW != w || imageH != h)
            stream += $",pad={w}:{h}:(ow-iw)/2:(oh-ih)/2:color=0x{view.Background}";

        string? camera = view.Overlay ?? scene.Source.Camera;
        if (view.Camera && camera != null)
        {
            filters.Add(stream+"[canvas]");
            double speed = view.Overlay == null ? cut.Speed : 1;
            double time = view.Overlay == null ? cut.In - scene.Source.CameraOffset : part.Offset;
            int index = Input(camera,Math.Max(0,time),part.Length*speed);
            int border = Math.Max(2,RenderPlan.Even(Math.Min(w,h)*.002));
            int pipW = RenderPlan.Even(w*view.CameraWidth), pipH = RenderPlan.Even(h*.72);
            string mirror = view.Mirror ? ",hflip" : "";
            double start = Math.Max(0,-time)/speed;
            filters.Add($"[{index}:v:0]setpts=(PTS-STARTPTS)/{Number(speed)}+{Number(start)}/TB," +
                $"scale={pipW}:{pipH}:force_original_aspect_ratio=decrease:force_divisible_by=2,setsar=1{mirror}," +
                $"pad=iw+{2*border}:ih+{2*border}:{border}:{border}:color=white[pip]");
            string margin = RenderPlan.Even(Math.Min(w,h)*.04).ToString(CultureInfo.InvariantCulture);
            string x = view.CameraCorner is Corner.TopLeft or Corner.BottomLeft ? margin : "W-w-"+margin;
            string y = view.CameraCorner is Corner.TopLeft or Corner.TopRight ? margin : "H-h-"+margin;
            stream = $"[canvas][pip]overlay=x={x}:y={y}:eof_action=pass:repeatlast=0";
        }

        filters.Add(stream+",format=yuv420p[video]");
    }

    private void BuildAudio()
    {
        List<string> channels = [];
        var mix = movie.Sound;

        void Add(string path, double time, double speed, double volume, int known = -1,bool normalize=false)
        {
            if (volume <= 0 || time <= -part.Length * speed) return;
            string source=normalize?preparation?.For(path)??path:path;
            int i = known < 0 || source!=path ? Input(source, Math.Max(0,time),part.Length*speed) : known;
            string label = $"a{channels.Count}";
            // Pad only after retiming. Every segment, including a muted one, gets an exact sample count.
            string chain = $"[{i}:a:0]aresample=48000,aformat=sample_fmts=fltp:channel_layouts=stereo,asetpts=N/SR/TB";
            if (speed != 1)
            {
                double factor = speed;
                if (factor > 2) { chain += ",atempo=2"; factor /= 2; }
                if (factor < .5) { chain += ",atempo=0.5"; factor *= 2; }
                chain += ",atempo="+Number(factor);
            }
            if (time < 0) chain += $",adelay={Math.Round(-time/speed*48000)}S:all=1";
            chain += $",volume={Number(volume)},apad,atrim=end_sample={part.Samples},asetpts=N/SR/TB[{label}]";
            filters.Add(chain);
            channels.Add($"[{label}]");
        }

        var src = scene.Source;
        if (cut.VideoSound==null&&cut.FreezeAt==null&&src.SystemAudio != null) Add(src.SystemAudio,cut.In,cut.Speed,cut.Channels.Level(mix,false)*cut.Volume,normalize:src.Microphone==null);
        if (cut.VideoSound==null&&cut.FreezeAt==null&&src.Microphone != null) Add(src.Microphone,cut.In-mix.MicDelay,cut.Speed,cut.Channels.Level(mix,true)*cut.Volume,normalize:true);
        if (cut.VideoSound==null&&cut.FreezeAt==null&&!src.HasSeparateAudio && src.Video.HasAudio)
            Add(src.Video.Path,cut.In,cut.Speed,cut.Channels.Level(mix,false)*cut.Volume,sourceInput,true);
        if (mix.ExtraAudio != null) Add(mix.ExtraAudio,part.Offset-mix.ExtraStart,1,mix.ExtraVolume);
        foreach(var item in movie.SoundItems)
        {
            double start=Math.Max(part.Offset,item.Start),end=Math.Min(part.Offset+part.Length,item.End);
            if(end-start<1d/48000||item.Audio.Gain==0)continue;
            double elapsed=start-item.Start,seek=item.SourceIn+elapsed*item.Speed;
            var style=item.Audio;
            // Input seeking before a stream loop would skip the intro again on every repetition.
            if(style.Loop)inputs.AddRange(["-stream_loop","-1"]);
            string file=(item.Kind==ElementKind.Narration||style.Voice)?preparation?.For(item.File!)??item.File!:item.File!;
            int i=Input(file,style.Loop?0:seek,(end-start)*item.Speed+(style.Loop?seek:0));
            string label=$"a{channels.Count}";
            string chain=$"[{i}:a:0]aresample=48000,aformat=sample_fmts=fltp:channel_layouts=stereo";
            if(style.Loop&&seek>0)chain+=$",atrim=start_sample={Math.Round(seek*48000)}";
            chain+=",asetpts=N/SR/TB";
            double speed=item.Speed;
            while(speed>2){chain+=",atempo=2";speed/=2;}
            while(speed<.5){chain+=",atempo=0.5";speed*=2;}
            if(speed!=1)chain+=",atempo="+Number(speed);
            chain+=$",atrim=end_sample={Math.Round((end-start)*48000)},asetpts=N/SR/TB";
            if(style.Pan!=0)chain+=$",pan=stereo|c0={Number(Math.Min(1,1-style.Pan))}*c0|c1={Number(Math.Min(1,1+style.Pan))}*c1";
            string level=Number(style.Gain);
            // Envelopes use project time. A picture cut in the middle of a fade must not restart it.
            if(style.FadeIn>0)level+=$"*clip((t+{Number(elapsed)})/{Number(Math.Min(style.FadeIn,item.Length/2))},0,1)";
            if(style.FadeOut>0)level+=$"*clip(({Number(item.Length-elapsed)}-t)/{Number(Math.Min(style.FadeOut,item.Length/2))},0,1)";
            if(level!=Number(style.Gain))chain+=",asetnsamples=n=240:p=0";
            chain+=$",volume='{level}':eval=frame";
            if(SpeechDips.Ducks(item))
            {
                string envelope=Path.Combine(folder,$"duck-{Id}-{label}.f32");
                if(SpeechDips.For(movie).Write(item,start,end,envelope,token))
                {
                    int n=inputCount++;
                    inputs.AddRange(["-f","f32le","-ar","1000","-ac","1","-protocol_whitelist","file","-i",envelope]);
                    filters.Add($"[{n}:a:0]aresample=48000:filter_size=8,pan=stereo|c0=c0|c1=c0,asetpts=N/SR/TB[env{label}]");
                    chain+=$"[base{label}];[base{label}][env{label}]amultiply";
                }
            }
            if(start>part.Offset)chain+=$",adelay={Math.Round((start-part.Offset)*48000)}S:all=1";
            filters.Add($"{chain},apad,atrim=end_sample={part.Samples},asetpts=N/SR/TB[{label}]");
            channels.Add($"[{label}]");
        }
        if(mix.Fx.Enabled)
        {
            string file=Path.Combine(folder,$"feedback-{(measuring?"measure-":"")}{Id}.wav");
            if(Feedback.Write(Feedback.Score(movie),(long)Math.Round(part.Offset*Feedback.Rate),part.Samples/2,file,token))
            {
                int i=Input(file,0,part.Length);
                string label=$"a{channels.Count}";
                filters.Add($"[{i}:a:0]aresample=48000,aformat=sample_fmts=fltp:channel_layouts=stereo,apad,atrim=end_sample={part.Samples},asetpts=N/SR/TB[{label}]");
                channels.Add($"[{label}]");
            }
        }

        string master = channels.Count switch
        {
            0 => "anullsrc=r=48000:cl=stereo,",
            1 => channels[0],
            _ => string.Concat(channels)+$"amix=inputs={channels.Count}:normalize=0:dropout_transition=0,"
        };
        string processing=measuring?"anull":preparation is {OutputGain:var gain}&&gain!=1?$"volume={Number(gain)},{Limiter}":Limiter;
        filters.Add($"{master}{processing},apad,atrim=end_sample={part.Samples},asetpts=N/SR/TB[sound]");
    }
}
