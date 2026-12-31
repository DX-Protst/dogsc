using System.Collections.Concurrent;
using System.Text.Json;
using System.Text.RegularExpressions;
using NAudio.Wave;

namespace DogSC.Windows;

/// <summary>A template's embedded score is rendered once on its own clock. Only the original HTML
/// and explicitly attached media are project inputs. Derived WAVs can be rebuilt after a move.</summary>
internal sealed record MotionSoundScore(string File,double Length)
{
    private const int Rate=MotionFoley.Rate;
    private sealed record Cue(int Start,int End,double Speed,float Gain,short[] Pcm);
    private static readonly ConcurrentDictionary<string,short[]> BuiltIn=new();
    private static readonly ConcurrentDictionary<string,(long stamp,long size,MotionSoundScore? sound)> Files=new(StringComparer.OrdinalIgnoreCase);
    internal static string Folder=>Path.Combine(MotionDocument.DataFolder,"TemplateSounds");

    private static string? Section(string html,string id)
    {
        if(!html.Contains(id,StringComparison.OrdinalIgnoreCase))return null;
        var match=Regex.Match(html,@"<script\b[^>]*\bid\s*=\s*['""]"+id+@"['""][^>]*>([\s\S]*?)</script\s*>",
            RegexOptions.IgnoreCase|RegexOptions.CultureInvariant|RegexOptions.NonBacktracking,TimeSpan.FromSeconds(2));
        return match.Success?match.Groups[1].Value:null;
    }

    internal static MotionSoundScore? Resolve(string path)
    {
        var info=new FileInfo(path);
        if(!info.Exists)return null;
        if(Files.TryGetValue(path,out var hit)&&hit.stamp==info.LastWriteTimeUtc.Ticks&&hit.size==info.Length&&
            (hit.sound==null||System.IO.File.Exists(hit.sound.File)))return hit.sound;
        // Imported templates are prepared asynchronously. This also handles project reopen and a cleared cache.
        return MotionDocument.ReadAsync(path,default).GetAwaiter().GetResult().Sound;
    }

    internal static MotionSoundScore? Prepare(string path,long stamp,long size,string html,string hash,CancellationToken ct)
    {
        if(Files.Count>=4096)Files.Clear();
        var score=Read(html,hash,ct);
        Files[path]=(stamp,size,score);
        return score;
    }

    private static MotionSoundScore? Read(string html,string hash,CancellationToken ct)
    {
        var raw=Section(html,"dogsc-sound");
        if(raw==null)return null;
        try
        {
            using var doc=JsonDocument.Parse(raw);
            var events=doc.RootElement;
            if(events.ValueKind!=JsonValueKind.Array||events.GetArrayLength()>1024)
                throw new InvalidDataException("动效声音需要最多 1024 个事件。");
            if(events.GetArrayLength()==0)return null;
            var samples=Section(html,"dogsc-samples");
            var bank=samples==null?[]:JsonSerializer.Deserialize<Dictionary<string,string>>(samples)
                ??throw new InvalidDataException("动效采样需要 WAV 数据表。");
            var sounds=new Dictionary<string,short[]>(StringComparer.Ordinal);
            List<Cue> cues=[];
            foreach(var item in events.EnumerateArray())
            {
                ct.ThrowIfCancellationRequested();
                string type=item.Text("type",max:128);
                double at=item.Number("at",max:3600),gain=item.Number("volume",max:1.5),speed=item.Number("rate",1,.75,1.25);
                if(!sounds.TryGetValue(type,out var pcm))
                {
                    pcm=bank.TryGetValue(type,out var uri)?Wave(uri):
                        MotionFoley.Known(type)?MotionFoley.Get(type).Samples:BuiltIn.GetOrAdd(type,Voice);
                    sounds[type]=pcm;
                }
                int start=(int)Math.Round(at*Rate,MidpointRounding.AwayFromZero);
                cues.Add(new(start,start+(int)Math.Ceiling(pcm.Length/2d/speed),speed,(float)gain,pcm));
            }
            int end=cues.Max(c=>c.End);
            string output=Path.Combine(Folder,"v1-"+hash+".wav");
            bool Present()=>System.IO.File.Exists(output)&&new FileInfo(output).Length>=44L+end*4L;
            if(!Present())
            {
                Directory.CreateDirectory(Folder);
                string temp=output+"."+Guid.NewGuid().ToString("N");
                try
                {
                    Write(cues.OrderBy(c=>c.Start).ToArray(),end,temp,ct);
                    System.IO.File.Move(temp,output,true);
                }
                catch(IOException)when(Present()){}
                finally{TakeFiles.TryDelete(temp);}
            }
            return new(output,end/(double)Rate);
        }
        catch(JsonException e){throw new InvalidDataException("请检查 dogsc-sound 和 dogsc-samples 的 JSON 格式。",e);}
    }

    private static short[] Wave(string? uri)
    {
        const string prefix="data:audio/wav;base64,";
        static InvalidDataException Invalid()=>new("动效采样须为 24 kHz、16 位 PCM WAV，支持单声道或立体声。");
        if(uri==null||!uri.StartsWith(prefix,StringComparison.Ordinal))throw Invalid();
        byte[] bytes;
        try{bytes=Convert.FromBase64String(uri[prefix.Length..]);}
        catch(FormatException){throw Invalid();}
        if(bytes.Length<44||!bytes.AsSpan(0,4).SequenceEqual("RIFF"u8)||!bytes.AsSpan(8,4).SequenceEqual("WAVE"u8))throw Invalid();
        int channels=0,begin=0,size=0;
        for(int i=12;i+8<=bytes.Length;)
        {
            int n=BitConverter.ToInt32(bytes,i+4),a=i+8;
            if(n<0||n>bytes.Length-a)throw Invalid();
            if(bytes.AsSpan(i,4).SequenceEqual("fmt "u8))
            {
                if(n<16||BitConverter.ToUInt16(bytes,a)!=1||BitConverter.ToInt32(bytes,a+4)!=Rate||
                    BitConverter.ToUInt16(bytes,a+14)!=16)throw Invalid();
                channels=BitConverter.ToUInt16(bytes,a+2);
            }
            else if(bytes.AsSpan(i,4).SequenceEqual("data"u8)){begin=a;size=n;}
            i=a+n+(n&1);
        }
        if(channels is not (1 or 2)||size==0||size%(2*channels)!=0)throw Invalid();
        short[] stereo=new short[size/channels];
        if(channels==2)Buffer.BlockCopy(bytes,begin,stereo,0,size);
        else for(int i=0;i<size;i+=2)stereo[i]=stereo[i+1]=BitConverter.ToInt16(bytes,begin+i);
        return stereo;
    }
    private static short[] Voice(string key)
    {
        var (length,hz,glide,air,peak)=key switch
        {
            "air"=>(.23,235,80,1.1,.145),"tap"=>(.095,425,90,.24,.16),"step"=>(.105,550,65,.12,.14),
            "settle"=>(.18,220,155,.16,.175),"mark"=>(.20,590,-34,.06,.15),
            _=>throw new InvalidDataException("未知动效音色 "+key+"，请在 dogsc-samples 中提供本地采样。")
        };
        var mono=new double[(int)(length*Rate)];
        uint seed=1977;
        double phase=0,noise=0,max=.001;
        for(int i=0;i<mono.Length;i++)
        {
            double t=i/(double)Rate,u=t/length;
            seed=unchecked(seed*1664525u+1013904223u);
            noise+=.13*(seed/(double)uint.MaxValue*2-1-noise);
            phase+=Math.Tau*(hz+glide*Math.Exp(-t/.025))/Rate;
            double attack=Math.Min(t/(key=="air" ? .055 : .006),1);
            double env=Math.Sin(attack*Math.PI/2)*Math.Min((length-t)/.015,1)*Math.Exp(-u*(key=="air"?2.4:5.5));
            double body=Math.Sin(phase)+.21*Math.Sin(phase*1.51)+.07*Math.Sin(phase*2.03);
            mono[i]=env*(body*(key=="air" ? .14 : .78)+noise*air);
            max=Math.Max(max,Math.Abs(mono[i]));
        }
        double scale=peak/MotionFoley.Gain*short.MaxValue/max;
        short[] stereo=new short[mono.Length*2];
        for(int i=0;i<mono.Length;i++)stereo[i*2]=stereo[i*2+1]=(short)Math.Round(mono[i]*scale,MidpointRounding.AwayFromZero);
        return stereo;
    }
    private static void Write(Cue[] events,int frames,string output,CancellationToken ct)
    {
        using var audio=new WaveFileWriter(output,new WaveFormat(Rate,16,2));
        float[] block=new float[16384];short[] outputPcm=new short[block.Length];
        int first=0;
        for(int start=0;start<frames;start+=block.Length/2)
        {
            ct.ThrowIfCancellationRequested();
            int end=Math.Min(frames,start+block.Length/2);
            Array.Clear(block);
            while(first<events.Length&&events[first].End<=start)first++;
            for(int i=first;i<events.Length&&events[i].Start<end;i++)
            {
                var cue=events[i];
                for(int j=Math.Max(cue.Start,start);j<Math.Min(cue.End,end);j++)
                {
                    var (l,r)=MotionFoley.Frame(cue.Pcm,(j-cue.Start)*cue.Speed);
                    block[(j-start)*2]+=l*cue.Gain;block[(j-start)*2+1]+=r*cue.Gain;
                }
            }
            for(int i=0;i<2*(end-start);i++)
                outputPcm[i]=(short)Math.Clamp(Math.Round(block[i],MidpointRounding.AwayFromZero),short.MinValue,short.MaxValue);
            audio.WriteSamples(outputPcm,0,2*(end-start));
        }
    }
}
