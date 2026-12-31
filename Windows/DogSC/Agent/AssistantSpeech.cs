using System.Text.Json;

namespace DogSC.Windows;

internal sealed partial class AssistantSession
{
    private sealed record SpeechAnalysis(Movie Film,string Id,string Language,bool Mic,Subtitle[] Words,Suggestion[] Pauses,
        Suggestion[] Repeats,bool Recognized);
    private SpeechAnalysis? analysis;
    private SpeechAnalysis Matching(Movie film,JsonElement args)
    {
        if(analysis==null||!ReferenceEquals(analysis.Film,film)||analysis.Id!=args.Text("analysisId"))
            throw new InvalidOperationException("口播分析和当前时间线不一致，请重新分析。");
        return analysis;
    }
    private static SpanTime Words(SpeechAnalysis current,JsonElement item)
    {
        int start=(int)item.Number("from",max:current.Words.Length-1);
        int end=(int)item.Number("to",min:start,max:current.Words.Length-1);
        return new(current.Words[start].Start,current.Words[end].End);
    }
    private SpanTime[] Cuts(Movie film,JsonElement args)
    {
        var ranges=args.List("ranges").Select(r=>r.Span(film.Length)).ToList();
        if(args.List("wordRanges").Length!=0||args.List("pauses").Length!=0||args.List("tightenPausesIn").Length!=0)
        {
            var current=Matching(film,args);
            foreach(var request in args.List("wordRanges"))
            {
                var span=Words(current,request);
                double start=request.Number("start",span.Start,0,film.Length);
                ranges.Add(new(start,request.Number("end",span.End,start+.001,film.Length)));
            }
            foreach(var req in args.List("pauses"))
            {
                int n=(int)req.Number("id",max:current.Pauses.Length-1);
                var gap=current.Pauses[n].Range;
                double half=Math.Max(0,req.Number("keep",.24)-.24)/2;
                if(gap.Length>2*half+.001)ranges.Add(new(gap.Start+half,gap.End-half));
            }
            foreach(var req in args.List("tightenPausesIn"))
            {
                var area=req.Span(film.Length);
                ranges.AddRange(current.Pauses.Select(p=>p.Range).Where(r=>r.Start>=area.Start&&r.End<=area.End));
            }
        }
        if(ranges.Count==0)throw new InvalidOperationException("没有要剪掉的区间。");
        List<SpanTime> merged=[];
        foreach(var range in ranges.OrderBy(x=>x.Start))
        {
            if(merged.Count>0&&range.Start<=merged[^1].End)merged[^1]=new(merged[^1].Start,Math.Max(range.End,merged[^1].End));
            else merged.Add(range);
        }
        return merged.ToArray();
    }
    private AgentChange SpeechChange(Movie film,string name,JsonElement args)
    {
        if(name=="timeline_cut")
        {
            var spans=Cuts(film,args);
            return new(film.Remove(spans),$"已剪掉 {spans.Length} 处，共 {spans.Sum(s=>s.Length):0.##} 秒",spans,Lane.Picture);
        }
        var speech=Matching(film,args);
        Subtitle[] captions;
        if(name=="subtitles_set_from_words")
        {
            captions=args.List("cues",10000).Select(c=>
            {
                var span=Words(speech,c);
                int first=(int)c.Number("from"),last=(int)c.Number("to");
                var main=c.Text("text",string.Join(" ",speech.Words[first..(last+1)].Select(w=>w.Text))).Trim();
                string second=c.Text("secondary").Trim();
                double start=c.Number("start",span.Start,0,film.Length);
                return new Subtitle(start,c.Number("end",span.End,start+.001,film.Length),main+(second.Length==0?"":"\n"+second));
            }).ToArray();
        }
        else
        {
            var current=film.Subtitles();
            if(speech.Words.Length==0||current.Length==0)throw new InvalidOperationException("请先生成字幕并识别口播。");
            int previous=-1;
            captions=current.Select(c=>
            {
                int best=-1;double distance=double.MaxValue;
                for(int i=previous+1;i<speech.Words.Length;i++)
                {
                    var candidate=speech.Words[i];
                    if(candidate.Start>c.End+3)break;
                    var delta=Math.Abs(candidate.Start-c.Start)+Math.Abs(candidate.End-c.End);
                    if(c.Text.StartsWith(candidate.Text,StringComparison.OrdinalIgnoreCase))delta*=.1;
                    if(delta>=distance||delta>4)continue;
                    distance=delta;best=i;
                }
                if(best<0)return c;
                previous=best;
                return c with{Start=speech.Words[best].Start,End=speech.Words[best].End};
            }).ToArray();
        }
        if(captions.Length==0)throw new InvalidOperationException("没有匹配到口播。");
        return new(film.WithSubtitles(captions),$"已按口播更新 {captions.Length} 条字幕",
            captions.Select(c=>new SpanTime(c.Start,c.End)).ToArray(),Lane.Caption);
    }
    private async Task<AgentReply> Speech(Movie film,string name,JsonElement args,CancellationToken ct)
    {
        if(name=="audio_preview_cuts")
        {
            var spans=Cuts(film,args);
            var speech=analysis!=null&&analysis.Film==film?analysis.Words:film.Subtitles();
            var after=film.WithSubtitles(speech).Remove(spans);
            Activity?.Invoke(new("预选剪辑区间",spans,Lane.Audio,Read:true));
            return new(new{revision,ranges=spans,duration=after.Length,remaining=after.Subtitles()});
        }
        string language=args.Text("language","auto");
        bool mic=args.Text("speechInput","narration")!="recording",check=name=="audio_analyze_edits";
        double from=args.Number("from",0,0,film.Length),to=args.Number("to",film.Length,from,film.Length);
        bool reuse=analysis!=null&&analysis.Film==film&&analysis.Mic==mic&&analysis.Language==language&&!args.Flag("refresh");
        var tools=MediaTools.Find();
        Subtitle[] words=reuse?analysis!.Words:[];
        bool recognized=reuse&&analysis!.Recognized;
        var pauses=reuse?analysis!.Pauses:[];
        var area=new SpanTime(from,to);
        if(!reuse&&check&&film.Subtitles().Length!=0&&!args.Flag("refresh"))words=film.Subtitles();
        if(words.Length==0&&!reuse||!check&&!recognized)
        {
            Activity?.Invoke(new("识别口播",[area],Lane.Audio,Read:true));
            string model=File.Exists(host.Prefs.SpeechModel)?host.Prefs.SpeechModel:MediaTools.BundledModel;
            words=await tools.RecognizeAsync(film,model,language,false,mic,null,ct);
            recognized=true;reuse=false;
        }
        if(check&&(!reuse||analysis!.Pauses.Length==0)&&film.HasAudio)
        {
            Activity?.Invoke(new("检查口播停顿",[area],Lane.Audio,Read:true));
            pauses=await tools.FindSilenceAsync(film,.45,-36,mic,null,ct);
        }
        if(reuse)Activity?.Invoke(new("复用口播分析",[area],Lane.Audio,Read:true));
        Verify(film,ct);
        var result=analysis=new(film,reuse?analysis!.Id:Guid.NewGuid().ToString("N"),language,mic,words,pauses,
            MediaTools.RepeatedPhrases(words),recognized);
        return new(new{revision,analysisId=result.Id,reused=reuse,source=recognized?"whisper":"subtitles",granularity="segment",
            words=words.Select((c,i)=>new{id=i,c.Start,c.End,c.Text}).Where(x=>x.Start<to&&x.End>from).ToArray(),
            pauses=pauses.Select((s,i)=>new{id=i,s.Range.Start,s.Range.End,s.Reason}).Where(x=>x.Start<to&&x.End>from).ToArray(),
            repeated=result.Repeats.Where(s=>s.Range.Start<to&&s.Range.End>from).ToArray()});
    }
}
