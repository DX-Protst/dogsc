namespace DogSC.Windows;

internal sealed partial class SpeechEvidence
{
    internal sealed record RemainingPause(double Start,double End,List<SpanTime> Originals,bool BriefActivity);
    private const double Precision=1d/120000;

    internal static SpanTime[] Normalize(IEnumerable<SpanTime> ranges)
    {
        List<SpanTime> merged=[];
        foreach(var r in ranges.OrderBy(x=>x.Start))
        {
            if(r.Length<=Precision)continue;
            if(merged.Count>0&&r.Start-merged[^1].End<=Precision)merged[^1]=new(merged[^1].Start,Math.Max(r.End,merged[^1].End));
            else merged.Add(r);
        }
        return merged.ToArray();
    }

    // Every margin is counted on the new output clock. Adjacent waits around a removed take
    // are one pause even when they came from two different recordings.
    internal RemainingPause[] Retained(SpanTime[] cuts)
    {
        var kept=new List<(SpanTime part,double offset)>();
        double cursor=0,removed=0;
        foreach(var cut in cuts)
        {
            if(cursor<cut.Start)kept.Add((new(cursor,cut.Start),removed));
            removed+=cut.Length;cursor=cut.End;
        }
        if(cursor<Duration)kept.Add((new(cursor,Duration),removed));
        var result=new List<RemainingPause>();
        int start=0;
        foreach(var group in Groups)
        {
            while(start<kept.Count&&kept[start].part.End<=group.Start)start++;
            for(int i=start;i<kept.Count&&kept[i].part.Start<group.End;i++)
            {
                var (part,offset)=kept[i];
                double a=Math.Max(part.Start,group.Start),b=Math.Min(part.End,group.End);
                if(b<=a)continue;
                bool activity=group.BriefActivitySeconds>.00001;
                if(result.LastOrDefault() is {} last&&Math.Abs(last.End-(a-offset))<.00001)
                {
                    last.Originals.Add(new(a,b));
                    result[^1]=last with{End=b-offset,BriefActivity=last.BriefActivity||activity};
                }
                else result.Add(new(a-offset,b-offset,[new(a,b)],activity));
            }
        }
        return result.ToArray();
    }

    internal bool SpokenOverlap(int i,SpanTime pause)
    {
        var word=Captions.Aligned[i];
        if(!word.Text.Any(char.IsLetterOrDigit))return false;
        double length=word.End-word.Start;
        double overlap=Math.Min(word.End,pause.End)-Math.Max(word.Start,pause.Start);
        if(overlap<=0)return false;
        if(length<=.25&&pause.Start<=(word.Start+word.End)/2&&(word.Start+word.End)/2<pause.End)return true;
        if(Captions.LowEnergy.Contains(i)&&overlap>=.5*length)return true;
        return overlap>=Math.Min(.12,.5*length)&&overlap>.04;
    }

    internal (SpanTime[] additional,List<object> pacing) Tighten(SpanTime[] windows,SpanTime[] cuts,List<SpanTime> manual)
    {
        var extra=new List<SpanTime>();
        var notes=new List<object>();
        var edges=cuts.SelectMany(c=>new[]{c.Start,c.End}).ToHashSet();
        int cursor=0;
        double margin=DefaultKeep/2;
        foreach(var wait in Retained(cuts))
        {
            var first=wait.Originals[0];var last=wait.Originals[^1];
            if(!windows.Any(w=>w.Start<=first.Start&&w.End>=last.End)||
                manual.Any(w=>w.Start<last.End&&w.End>first.Start))continue;
            bool atStart=first.Start==0||edges.Contains(first.Start);
            bool atEnd=last.End>=Duration-.01||edges.Contains(last.End);
            bool joined=atStart||atEnd||wait.Originals.Count>1;
            double length=wait.End-wait.Start;
            if(length<.24999&&(!joined||length*Fps<=4.01))continue;
            double left=first.Start,right=last.End,innerA=last.End,innerB=first.Start;
            var protectedWords=new HashSet<int>();
            var words=Captions.Aligned;
            while(cursor<words.Length&&words[cursor].End<=first.Start)cursor++;
            foreach(var piece in wait.Originals)
            {
                for(int i=cursor;i<words.Length&&Words[i].Start<piece.End;i++)
                {
                    if(!SpokenOverlap(i,piece))continue;
                    double a=Math.Max(piece.Start,words[i].Start),b=Math.Min(piece.End,words[i].End);
                    protectedWords.Add(i);
                    if(a<=first.Start+.12)left=Math.Max(left,b);
                    else if(b>=last.End-.12)right=Math.Min(right,a);
                    else{innerA=Math.Min(innerA,a);innerB=Math.Max(innerB,b);}
                }
            }
            void Trim(double a,double b,double minimum)
            {
                var avail=wait.Originals.Sum(p=>Math.Max(0,Math.Min(b,p.End)-Math.Max(a,p.Start)));
                if(avail<minimum-.00001)return;
                if(!atStart||a!=first.Start)a+=margin;
                if(!atEnd||b!=last.End)b-=margin;
                foreach(var p in wait.Originals)
                {
                    var range=new SpanTime(Math.Max(a,p.Start),Math.Min(b,p.End));
                    if(range.Length<=Precision)continue;
                    extra.Add(range);
                    notes.Add(new{range.Start,range.End,evidence=joined?"join_margin":"narration_pause"});
                }
            }
            if(innerA<innerB)
            {
                Trim(left,Math.Min(innerA,right),.6);
                Trim(Math.Max(innerB,left),right,.6);
            }
            else Trim(left,right,protectedWords.Count>0 ? .25 : 0);
            if(protectedWords.Count>0)notes.Add(new{first.Start,last.End,protectedWords,evidence="review_soft_speech"});
        }
        return (extra.ToArray(),notes);
    }

    private object Around(double at)
    {
        var middle=Array.FindIndex(Words,w=>w.End>at);
        if(middle<0)middle=Words.Length;
        int first=Math.Max(0,middle-4),last=Math.Min(Words.Length,middle+4);
        int a=Math.Clamp((int)Math.Ceiling(100*(at-.15)),0,Text.Levels.Length);
        int b=Math.Clamp((int)Math.Floor(100*(at+.15)),a,Text.Levels.Length);
        return new{time=at,context=Transcript.Join(Words[first..last]),crossingWords=Enumerable.Range(first,last-first)
            .Where(i=>Words[i].Start<at&&Words[i].End>at).ToArray(),
            measurementStep=.01,from=a*.01,db=Text.Levels[a..b].Select(db=>Math.Round(db,1)).ToArray()};
    }
    internal object[] JoinReview(SpanTime[] cuts)
    {
        double removed=0;
        return cuts.Select(span=>
        {
            double time=span.Start-removed;
            removed+=span.Length;
            return (object)new{span.Start,span.End,outputTime=time,head=Around(span.Start),tail=Around(span.End)};
        }).ToArray();
    }
}
