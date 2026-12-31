using System.Text.Json;

namespace DogSC.Windows;

internal sealed partial class AssistantSession
{
    private sealed record SpeechAnalysis(string Fingerprint,string Id,string Language,bool Mic,bool Recognized,SpeechEvidence Data);
    private SpeechAnalysis? analysis;
    // Non-audio changes (markers, backgrounds, etc.) leave token numbers valid. Check external file
    // changes as well as edit points, levels, speech-track visibility, playback speed and source clocks.
    private static string AudioFingerprint(Movie film,bool mic,bool cues)
    {
        var source=MediaTools.SpeechSource(film,mic);
        var files=source.Scenes.SelectMany(s=>new[]{s.Source.Video.Path,s.Source.SystemAudio,s.Source.Microphone})
            .Concat(source.SoundItems.Select(e=>e.File)).OfType<string>().Distinct(StringComparer.OrdinalIgnoreCase)
            .Select(f=>new FileInfo(f)).Select(f=>new{f.FullName,f.LastWriteTimeUtc.Ticks,length=f.Exists?f.Length:-1});
        var bytes=JsonSerializer.SerializeToUtf8Bytes(new{
            mic,files,source.Sound.MicDelay,source.Sound.SystemMute,source.Sound.MicMute,
            source.Sound.MicVolume,source.Sound.SystemVolume,film.Output?.FrameRate,
            scenes=source.Scenes.Select(s=>new{s.Source.Video.Path,s.Source.SystemAudio,s.Source.Microphone,
                s.Edit.In,s.Edit.Out,s.Edit.Speed,s.Edit.Volume,s.Edit.FreezeAt,s.Edit.Channels,s.Edit.VideoSound}),
            other=source.SoundItems.Select(e=>new{e.Kind,e.Start,e.End,e.SourceIn,e.Speed,e.File,e.Muted,e.Audio}),
            captions=cues?film.Subtitles():null});
        return Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(bytes));
    }

    private static bool Input(JsonElement args,bool fallback=true)=>args.Text("speechInput",fallback?"narration":"recording") switch
    {
        "narration"=>true,"recording"=>false,_=>throw new InvalidDataException("speechInput 只接受 narration 或 recording。")
    };
    private static string Language(string language)=>language.ToLowerInvariant().Replace('_','-').Split('-')[0] switch
    {
        "zh"=>"zh","en"=>"en","ja"=>"ja","auto"=>"auto",_=>throw new InvalidDataException("请选择中文、英语、日语或自动检测。")
    };
    private static InvalidOperationException StaleAudio()=>new("口播分析和当前音轨不一致，请重新分析。");
    private SpeechAnalysis Matching(Movie film,JsonElement args,bool required=true)
    {
        if(analysis==null||(required||args.Has("analysisId"))&&analysis.Id!=args.Text("analysisId")||
            AudioFingerprint(film,analysis.Mic,!analysis.Recognized)!=analysis.Fingerprint)throw StaleAudio();
        return analysis;
    }

    private sealed record SpeechPlan(SpanTime[] Ranges,List<object> Evidence,List<object> Pacing,SpeechAnalysis? Analysis)
    {
        internal object[]? Joins=>Analysis?.Data.JoinReview(Ranges);
        internal SpeechEvidence.RemainingPause[]? Remaining=>Analysis?.Data.Retained(Ranges)
            .Where(r=>r.End-r.Start>=.24999).ToArray();
    }
    private SpeechPlan Cuts(Movie film,JsonElement args)
    {
        var ranges=args.List("ranges").Select(r=>r.Span(film.Length)).ToList();
        var evidence=new List<object>();
        var pacing=new List<object>();
        var words=args.List("wordRanges");var pauses=args.List("pauses");var groups=args.List("pauseGroups");
        var windows=args.List("tightenPausesIn").Select(w=>w.Span(film.Length)).ToArray();
        SpeechAnalysis? current=null;
        if(words.Length+pauses.Length+groups.Length+windows.Length>0||args.Has("analysisId"))
        {
            current=Matching(film,args);
            var data=current.Data;
            foreach(var item in words)
            {
                int from=item.Index("from",data.Words.Length),to=item.Index("to",data.Words.Length);
                if(to<from)throw new InvalidDataException("请按先后顺序指定词编号。");
                double start=item.Number("start",data.Words[from].Start,0,film.Length);
                double end=item.Number("end",Math.Min(film.Length,data.Words[from..(to+1)].Max(w=>w.End)),start+1d/120000,film.Length);
                ranges.Add(new(start,end));
                evidence.Add(new{from,to,start,end,timing=item.Has("start")||item.Has("end")?"explicit":"recognizer",
                    head=data.Edges[from].Evidence,tail=data.Edges[to+1].Evidence,
                    withinAnalysedRecordings=data.Owners[from..(to+1)].All(o=>o!=null)});
            }
            var manual=new List<SpanTime>();
            void ReadPauses(JsonElement[] entries,bool grouped)
            {
                var seen=new HashSet<int>();
                foreach(var item in entries)
                {
                    int id=item.Index("id",grouped?data.Groups.Length:data.Pauses.Length);
                    if(!seen.Add(id))throw new InvalidDataException("停顿编号重复。");
                    var gap=grouped?data.Groups[id].Range:data.Pauses[id].Range;
                    manual.Add(gap);
                    double keep=item.Number("keep",data.DefaultKeep);
                    if(gap.Length-keep<=1d/120000)continue;
                    var cut=new SpanTime(gap.Start+keep/2,gap.End-keep/2);
                    ranges.Add(cut);
                    evidence.Add(new{id,keep,cut.Start,cut.End,evidence=grouped?"pause_group":"low_energy"});
                }
            }
            ReadPauses(pauses,false);ReadPauses(groups,true);
            if(windows.Length!=0)
            {
                var (additional,notes)=data.Tighten(SpeechEvidence.Normalize(windows),SpeechEvidence.Normalize(ranges),manual);
                ranges.AddRange(additional);pacing=notes;
            }
        }
        else if(analysis!=null&&analysis.Fingerprint==AudioFingerprint(film,analysis.Mic,!analysis.Recognized))current=analysis;
        var merged=SpeechEvidence.Normalize(ranges);
        if(merged.Length==0)throw new InvalidOperationException("没有要剪掉的区间。");
        return new(merged,evidence,pacing,current);
    }

    private static IEnumerable<WordCue> WordLines(SpeechEvidence data,JsonElement args)
    {
        int last=-1;
        foreach(var c in args.List("cues",10000))
        {
            int from=c.Index("from",data.Words.Length),to=c.Index("to",data.Words.Length);
            if(from<=last||to<from)throw new InvalidDataException("字幕的词区间重复或顺序有误。");
            last=to;
            string? text=c.Has("text")?c.Text("text").Trim():null;
            if(text=="")throw new InvalidDataException("使用识别结果时可省略 text，修正文字不能为空。");
            string secondary=c.Text("secondary").Trim();
            double? start=c.Has("start")?c.Number("start",max:data.Duration):null;
            double? end=c.Has("end")?c.Number("end",min:start??0,max:data.Duration):null;
            bool hold=c.Flag("holdToNext",true),keep=c.Flag("keepInterjection");
            int first=from;
            while(first<to&&!data.Captions.Wording[first].Any(char.IsLetterOrDigit))first++;
            var breaks=Enumerable.Range(first+1,to-first).Where(data.Captions.Breaks.Contains).ToArray();
            if(breaks.Length>0&&(text!=null||secondary.Length>0))
            {
                var parts=breaks.Prepend(from).Zip(breaks.Append(to+1),(a,b)=>$"{a}–{b-1}");
                throw new InvalidDataException("请按测得的停顿分别填写改写或译文（"+string.Join("、",parts)+"），再提交完整字幕。");
            }
            int head=from;
            foreach(int next in breaks.Append(to+1))
            {
                yield return new(head,next-1,text,secondary,head==from?start:null,next==to+1?end:null,hold,keep);
                head=next;
            }
        }
    }

    private AgentChange SpeechChange(Movie film,string name,JsonElement args)
    {
        if(name=="timeline_cut")
        {
            var plan=Cuts(film,args);
            var spans=plan.Ranges;
            var after=film.Remove(spans);
            return new(after,$"已剪掉 {spans.Length} 处，共 {film.Length-after.Length:0.##} 秒",spans,Lane.Picture,
                new{appliedRanges=spans,plan.Evidence,plan.Pacing,cutReview=plan.Joins,remainingPauses=plan.Remaining});
        }
        var speech=Matching(film,args,false);
        var data=speech.Data;
        var lines=WordLines(data,args).ToArray();
        var captions=data.Captions.Timed(lines);
        if(captions.Length==0)throw new InvalidOperationException("没有匹配到口播。");
        var covered=lines.SelectMany(x=>Enumerable.Range(x.From,x.To-x.From+1)).ToHashSet();
        var uncoveredWords=Enumerable.Range(0,data.Words.Length).Where(i=>!covered.Contains(i)&&
            data.Captions.Wording[i].Any(char.IsLetterOrDigit)).ToArray();
        var gaps=new List<object>();
        var review=new List<object>();
        for(int i=0;i<captions.Length;i++)
        {
            var c=captions[i];
            string primary=CaptionText.Lines(c.Text).primary;
            if(primary.Sum(ch=>char.IsAscii(ch)?1:2)>32)review.Add(new{id="c"+(i+1),primary,reason="long_line"});
            if(i==0)continue;
            double gap=c.Start-captions[i-1].End;
            if(gap<-.00001)throw new InvalidDataException($"第 {i} 与 {i+1} 条字幕时间重叠。");
            if(gap>.00001)gaps.Add(new{start=captions[i-1].End,end=c.Start,duration=gap,durationFrames=gap*data.Fps});
        }
        return new(film.WithSubtitles(captions),$"已按口播更新 {captions.Length} 条字幕",
            captions.Select(c=>new SpanTime(c.Start,c.End)).ToArray(),Lane.Caption,
            new{analysisId=speech.Id,count=captions.Length,cueTimes=captions,omittedEmptyCues=lines.Length-captions.Length,
                gaps,uncoveredWords,segmentationReview=review,videoFrameRate=data.Fps,
                onsetReview=lines.Where(l=>data.Owners[l.From]==null||data.Captions.LowEnergy.Contains(l.From))
                    .Select(l=>new{firstWord=l.From,text=data.Words[l.From].Text}).ToArray()});
    }
    private async Task<AgentChange> Align(Movie film,JsonElement args,CancellationToken ct)
    {
        Activity?.Invoke(new("分析短暂静音",[new SpanTime(0,film.Length)],Lane.Audio,Read:true));
        var previous=film.Subtitles();
        var lines=await MediaTools.Find().AlignCaptionsAsync(film,Input(args),null,ct);
        var changed=lines.Where((c,i)=>c!=previous[i]).Select(c=>new SpanTime(c.Start,c.End)).ToArray();
        return new(changed.Length==0?film:film.WithSubtitles(lines),$"已对齐 {changed.Length} 条字幕",changed,Lane.Caption);
    }

    private async Task<AgentReply> Speech(Movie film,string name,JsonElement args,CancellationToken ct)
    {
        if(name=="audio_preview_cuts")
        {
            var plan=Cuts(film,args);
            var spans=plan.Ranges;
            var source=plan.Analysis?.Data.Words??film.Subtitles();
            var after=film.WithSubtitles(source).Remove(spans);
            Activity?.Invoke(new("预选剪辑区间",spans,Lane.Audio,Read:true));
            return new(new{revision,analysisId=plan.Analysis?.Id,ranges=spans,duration=after.Length,
                removedDuration=film.Length-after.Length,remaining=after.Subtitles(),plan.Evidence,plan.Pacing,
                cutReview=plan.Joins,remainingPauses=plan.Remaining});
        }
        bool pinned=args.Has("analysisId"),refresh=args.Flag("refresh"),check=name=="audio_analyze_edits";
        if(pinned&&refresh)throw new InvalidDataException("刷新分析时请省略 analysisId。");
        var saved=pinned?Matching(film,args):analysis;
        string language=Language(args.Text("language",pinned?saved!.Language:"auto"));
        bool mic=Input(args,!pinned||saved!.Mic);
        string model=File.Exists(host.Prefs.SpeechModel)?host.Prefs.SpeechModel:MediaTools.BundledModel;
        bool useCues=check&&!refresh&&!File.Exists(model)&&film.Subtitles().Length>0;
        if(pinned)useCues=!saved!.Recognized;
        double from=args.Number("from",0,0,film.Length);
        bool review=args.Flag("speechReview");
        double requested=args.Number("to",Math.Min(film.Length,from+180));
        if(from>=film.Length||requested<=from)throw new InvalidDataException("请选择成片内的正时长范围。");
        var area=new SpanTime(from,check?Math.Min(film.Length,Math.Min(requested,from+(review?90:300))):film.Length);
        if(args.Flag("includeWaveform")&&area.Length>30.00001)throw new InvalidDataException("查看波形时请指定最多 30 秒的范围。");
        string fingerprint=AudioFingerprint(film,mic,useCues);
        bool reuse=!refresh&&saved!=null&&saved.Fingerprint==fingerprint&&saved.Mic==mic&&saved.Language==language&&
            saved.Recognized!=useCues;
        if(pinned&&!reuse)throw StaleAudio();
        if(!reuse)
        {
            Activity?.Invoke(new(useCues?"核对字幕与录音":"识别口播",[area],Lane.Audio,Read:true));
            var tools=MediaTools.Find();
            var text=useCues?await tools.MeasureCuesAsync(film,mic,ct):
                (await tools.TranscribeAsync(film,model,language,false,mic,null,ct)).text;
            var data=await Task.Run(()=>new SpeechEvidence(film,text,mic,ct),ct);
            Verify(film,ct);
            if(fingerprint!=AudioFingerprint(film,mic,useCues))throw StaleAudio();
            saved=analysis=new(fingerprint,Guid.NewGuid().ToString("N"),language,mic,!useCues,data);
        }
        else Activity?.Invoke(new("复用口播分析",[area],Lane.Audio,Read:true));
        Verify(film,ct);
        return await SpeechPage(film,saved!,reuse,args,check,review,area,ct);
    }
}
