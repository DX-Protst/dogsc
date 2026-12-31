using System.Runtime.InteropServices;
using System.Runtime.Intrinsics.X86;
using System.Text;
using Whisper.net;
using Whisper.net.LibraryLoader;

namespace DogSC.Windows;

internal readonly record struct WordSpan(int From,int To);
internal sealed record Transcript(Subtitle[] Words,WordSpan[] Sentences,float[] Levels,SpanTime[] Quiet,bool WordTiming)
{
    internal static bool Separate(string before,string after)=>before.Length>0&&after.Length>0&&
        (char.IsAsciiLetterOrDigit(after[0])||"\"“(".Contains(after[0]))&&
        (char.IsAsciiLetterOrDigit(before[^1])||",.!?:;\"”)".Contains(before[^1]));
    internal static string Join(IEnumerable<Subtitle> words)
    {
        var text=new StringBuilder();
        foreach(var w in words)
        {
            string token=w.Text.Trim();
            if(token.Length==0)continue;
            if(text.Length>0&&Separate(text[^1].ToString(),token))text.Append(' ');
            text.Append(token);
        }
        return text.ToString();
    }

    internal static Transcript FromCues(Subtitle[] cues,float[] levels,CancellationToken ct)=>
        new(cues,cues.Select((_,i)=>new WordSpan(i,i)).ToArray(),levels,CaptionSpeech.Groups(levels,ct),false);
}

/// <summary>Package the matching x64 CPU backend inside the app. Never load DLLs from a project.</summary>
internal static class SpeechNative
{
    internal static string Root {get;set;}=Path.Combine(Preferences.Root,"Tools","Whisper.net-1.9.1");
    private static readonly SemaphoreSlim Gate=new(1);
    private const int Rate=16000;

    private static void Initialize()
    {
        if(RuntimeOptions.LoadedLibrary!=null)return;
        bool simd=Avx.IsSupported&&Avx2.IsSupported&&Fma.IsSupported;
        string flavor=simd?"cpu":"noavx";
        string folder=Path.Combine(Root,"runtimes",simd?"":"noavx","win-x64");
        Directory.CreateDirectory(folder);
        foreach(var file in new[]{"ggml-base-whisper.dll","ggml-cpu-whisper.dll","ggml-whisper.dll","whisper.dll"})
        {
            string path=Path.Combine(folder,file);
            using var resource=typeof(SpeechNative).Assembly.GetManifestResourceStream($"DogSC.Whisper.{flavor}.{file}")
                ??throw new DllNotFoundException(file);
            var bytes=new byte[resource.Length];
            resource.ReadExactly(bytes);
            bool Current()=>File.Exists(path)&&new FileInfo(path).Length==bytes.Length&&
                bytes.AsSpan().SequenceEqual(File.ReadAllBytes(path));
            if(Current())continue;
            string temp=path+"."+Guid.NewGuid().ToString("N");
            try
            {
                File.WriteAllBytes(temp,bytes);
                File.Move(temp,path,true);
            }
            catch(IOException) when(Current()){}
            finally{File.Delete(temp);}
        }
        RuntimeOptions.RuntimeLibraryOrder=[simd?RuntimeLibrary.Cpu:RuntimeLibrary.CpuNoAvx];
        RuntimeOptions.LibraryPath=Path.Combine(Root,"Whisper.net.dll");
    }

    // Whisper tokens can end mid-codepoint. Pass the raw bytes losslessly through IStringPool.
    private sealed class TokenBytes:IStringPool
    {
        public string GetStringUtf8(nint value)
        {
            if(value==0)return "";
            int count=0;
            while(Marshal.ReadByte(value,count)!=0)count++;
            var bytes=new byte[count];
            Marshal.Copy(value,bytes,0,count);
            return Encoding.Latin1.GetString(bytes);
        }
        public void ReturnString(string? value){}
    }
    private static string Decode(string bytes)=>Encoding.UTF8.GetString(Encoding.Latin1.GetBytes(bytes));

    internal static Subtitle[] DecodeTokens(string original,IEnumerable<(string bytes,long start,long end)> tokens,
        double offset,double length,double segmentStart,double segmentEnd)
    {
        var words=new List<Subtitle>();
        var pending=new StringBuilder();
        long first=0;
        string prefix="";
        foreach(var (bytes,start,end) in tokens)
        {
            if(string.IsNullOrEmpty(bytes)||bytes.StartsWith("[_",StringComparison.Ordinal)&&bytes.EndsWith(']'))continue;
            if(pending.Length==0)first=start;
            pending.Append(bytes);
            string literal=Decode(pending.ToString());
            if(literal.EndsWith('\uFFFD'))continue;
            pending.Clear();
            string word=literal.Trim();
            if(word.Length==0)continue;
            if(word.All(c=>char.IsPunctuation(c)))
            {
                if(words.Count==0||"“‘（(《".Contains(word[0])||char.IsWhiteSpace(literal[0])&&word[0]=='"')prefix+=word;
                else words[^1]=words[^1] with{Text=words[^1].Text+word};
                continue;
            }
            double a=Math.Max(words.LastOrDefault().Start,offset+first*.01);
            double b=Math.Min(offset+length,Math.Max(a+.02,offset+end*.01));
            bool subword=prefix.Length==0&&words.Count!=0&&!char.IsWhiteSpace(literal[0])&&
                char.IsAsciiLetterOrDigit(word[0])&&(char.IsAsciiLetterOrDigit(words[^1].Text[^1])||
                    "'’-".Contains(words[^1].Text[^1])||char.IsAsciiDigit(word[0])&&".,".Contains(words[^1].Text[^1]));
            word=prefix+word;prefix="";
            if(subword||a>=b&&words.Count!=0)
            {
                var previous=words[^1];
                words[^1]=previous with{Text=previous.Text+word,End=Math.Max(previous.End,b)};
            }
            else if(a<b)words.Add(new(a,b,word));
        }
        // The complete UTF-8 string is authoritative if the recognizer omitted word metadata.
        static string Compact(string s)=>string.Concat(s.Where(c=>!char.IsWhiteSpace(c)));
        if(words.Count!=0&&Compact(string.Concat(words.Select(x=>x.Text)))==Compact(original))return words.ToArray();
        double left=Math.Clamp(segmentStart,0,length),right=Math.Clamp(segmentEnd,0,length);
        return right>left&&!string.IsNullOrWhiteSpace(original)?[new(offset+left,offset+right,original.Trim())]:[];
    }

    internal static int WindowEnd(int start,int count,float[] levels)
    {
        if(count-start<=Rate*28)return count;
        int best=(start/160)+2450;
        double cost=double.MaxValue;
        for(int i=start/160+1800;i<=start/160+2600&&i+6<levels.Length;i++)
        {
            double score=0;
            for(int j=i-6;j<i+6;j++)score+=Math.Max(-70,levels[j])/12.0;
            score+=.008*Math.Abs(i-(start/160+2450));
            if(score<cost){best=i;cost=score;}
        }
        return best*160;
    }
    private static float[] Samples(byte[] data,int length)
    {
        var pcm=MemoryMarshal.Cast<byte,short>(data.AsSpan(0,length));
        var result=new float[pcm.Length+Rate*4/10];
        for(int i=0;i<pcm.Length;i++)result[i]=pcm[i]/32768f;
        return result;
    }

    internal static async Task<(Transcript text,Subtitle[] translation)> RunAsync(string pcm,string model,string language,
        double duration,bool dual,float[] levels,IProgress<RenderProgress>? progress,CancellationToken ct)
    {
        await Gate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            ct.ThrowIfCancellationRequested();
            Initialize();
            using var factory=WhisperFactory.FromPath(Path.GetFullPath(model),new WhisperFactoryOptions{UseGpu=false});
            var quiet=CaptionSpeech.Groups(levels,ct);
            async Task<Transcript> Pass(bool translate)
            {
                var builder=factory.CreateBuilder().WithTokenTimestamps().WithStringPool(new TokenBytes())
                    .WithNoContext().WithThreads(Math.Clamp(Environment.ProcessorCount/2,1,8));
                if(language=="auto")builder.WithLanguageDetection();else builder.WithLanguage(language);
                if(translate)builder.WithTranslate();
                await using var processor=builder.Build();
                using var file=File.OpenRead(pcm);
                int count=checked((int)Math.Min(file.Length/2,Math.Ceiling(duration*Rate)));
                var buffer=new byte[Rate*28*2];
                var words=new List<Subtitle>();
                var sentences=new List<WordSpan>();
                for(int pos=0;pos<count;)
                {
                    ct.ThrowIfCancellationRequested();
                    int end=WindowEnd(pos,count,levels);
                    int size=(end-pos)*2;
                    await file.ReadExactlyAsync(buffer.AsMemory(0,size),ct).ConfigureAwait(false);
                    double offset=pos/(double)Rate,length=Math.Min(duration,end/(double)Rate)-offset;
                    progress?.Report(new((translate ? .55 : .1)+(dual ? .44 : .89)*offset/duration,
                        translate?"生成英文翻译":"本机逐词识别"));
                    pos=end;
                    if(length<.01||quiet.Any(q=>q.Start<=offset+.01&&q.End>=offset+length-.01))continue;
                    await foreach(var line in processor.ProcessAsync(Samples(buffer,size),ct).ConfigureAwait(false))
                    {
                        ct.ThrowIfCancellationRequested();
                        string text=Decode(line.Text).Trim();
                        if(text.Length==0)continue;
                        var tokens=DecodeTokens(text,line.Tokens.Select(t=>(t.Text??"",t.Start,t.End)),
                            offset,length,line.Start.TotalSeconds,line.End.TotalSeconds);
                        int index=words.Count;
                        foreach(var token in tokens)
                        {
                            if(token.End<=token.Start||token.End<=offset)continue;
                            if(words.Count!=0&&token.Start<words[^1].Start)continue;
                            words.Add(token);
                        }
                        if(words.Count>index)sentences.Add(new(index,words.Count-1));
                    }
                }
                return new(words.ToArray(),sentences.ToArray(),levels,quiet,true);
            }
            Transcript result=await Pass(false).ConfigureAwait(false);
            Subtitle[] translations=dual&&result.Words.Length>0?(await Pass(true).ConfigureAwait(false)).Words:[];
            return (result,translations);
        }
        finally{Gate.Release();}
    }
}
