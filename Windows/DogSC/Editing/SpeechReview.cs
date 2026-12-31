namespace DogSC.Windows;

internal sealed partial class SpeechEvidence
{
    internal sealed record Repetition(int FirstFrom,int FirstTo,int SecondFrom,int SecondTo,string Text);
    internal readonly Repetition[] Repetitions;
    internal static string Plain(string word)=>string.Concat(word.ToLowerInvariant().Where(char.IsLetterOrDigit));

    // Compare wording independently of how ASR divided Chinese characters or English words.
    internal static Repetition[] Repeats(Subtitle[] words,CancellationToken ct)
    {
        var tokens=words.Select(w=>Plain(w.Text)).ToArray();
        var spoken=Enumerable.Range(0,words.Length).Where(i=>tokens[i].Length>0).ToArray();
        var result=new HashSet<Repetition>();
        for(int i=1;i<spoken.Length;i++)
        {
            int b=spoken[i];
            if(words[b].Start-words[spoken[i-1]].End>1.2)continue;
            string phrase="";
            for(int j=i-1;j>=Math.Max(0,i-3);j--)
            {
                int a=spoken[j];
                phrase=tokens[a]+phrase;
                if(phrase.Length>3||words[b].Start-words[a].Start>2.5)break;
                if(phrase.Length==1&&!"我你他这那就是呃嗯".Contains(phrase))continue;
                string next="";
                for(int k=i;k<Math.Min(i+3,spoken.Length);k++)
                {
                    int end=spoken[k];
                    if(words[end].Start-words[b].Start>1.5)break;
                    next+=tokens[end];
                    if(!phrase.StartsWith(next,StringComparison.Ordinal))break;
                    if(next==phrase){result.Add(new(a,spoken[i-1],b,end,phrase));break;}
                }
            }
        }

        string text=string.Concat(tokens);
        var owner=new int[text.Length];
        for(int i=0,n=0;i<tokens.Length;i++)
        {
            Array.Fill(owner,i,n,tokens[i].Length);
            n+=tokens[i].Length;
        }
        var seeds=new Dictionary<string,Queue<int>>();
        for(int b=0;b<=text.Length-4;b++)
        {
            if((b&255)==0)ct.ThrowIfCancellationRequested();
            string seed=text.Substring(b,4);
            if(seed.Distinct().Count()<3)continue;
            if(!seeds.TryGetValue(seed,out var earlier))seeds.Add(seed,earlier=new());
            while(earlier.TryPeek(out int first)&&words[owner[b]].Start-words[owner[first]].Start>90)earlier.Dequeue();
            foreach(int a in earlier)
            {
                if(owner[a+3]>=owner[b]||a>0&&text[a-1]==text[b-1]&&words[owner[b-1]].Start-words[owner[a-1]].Start<=90)continue;
                int n=4;
                while(b+n<text.Length&&a+n<b&&text[a+n]==text[b+n])n++;
                var match=text.Substring(a,n);
                if(n<12&&match.All(char.IsAscii))continue;
                result.Add(new(owner[a],owner[a+n-1],owner[b],owner[b+n-1],match));
            }
            earlier.Enqueue(b);
        }
        return result.OrderBy(x=>x.FirstFrom).ThenBy(x=>x.SecondFrom).ThenBy(x=>x.FirstTo).ToArray();
    }

    internal object[] CompareTakes(SpanTime area)
    {
        var rows=new List<object>();
        static HashSet<string> Pairs(string text)
        {
            string plain=Plain(text);
            return Enumerable.Range(0,Math.Max(0,plain.Length-1)).Select(i=>plain.Substring(i,2)).ToHashSet();
        }
        var grams=Units.Select(u=>Pairs(u.Text)).ToArray();
        for(int i=0;i<Units.Length;i++)
        {
            var b=Units[i];
            if(b.End<=area.Start||b.Start>=area.End||grams[i].Count<3)continue;
            for(int j=i-1;j>=0&&b.Start-Units[j].Start<=90;j--)
            {
                var a=Units[j];
                if(grams[j].Count<3)continue;
                int common=grams[i].Count(grams[j].Contains);
                double coverage=common/(double)Math.Min(grams[i].Count,grams[j].Count);
                if(common<3||coverage<.45)continue;
                rows.Add(new{first=a,second=b,sharedPairs=common,shorterCoverage=Math.Round(coverage,3),
                    gap=b.Start-a.End,betweenUnits=i-j-1});
            }
        }
        return rows.ToArray();
    }

    internal object[] IsolatedSounds(SpanTime area)
    {
        var result=new List<object>();
        int cursor=0;
        for(int i=1;i<Groups.Length;i++)
        {
            var left=Groups[i-1];var right=Groups[i];
            double start=left.End,end=right.Start;
            if(start>=area.End||end<=area.Start||end-start is <.05 or >.70||
                left.Range.Length<.29999||right.Range.Length<.29999)continue;
            while(cursor<Words.Length&&Words[cursor].End<=start)cursor++;
            var ids=new List<int>();
            for(int j=cursor;j<Words.Length&&Words[j].Start<end;j++)
                if(Words[j].End>start&&Words[j].Text.Any(char.IsLetterOrDigit))ids.Add(j);
            int a=(int)Math.Round(start*100),b=Math.Min(Text.Levels.Length,(int)Math.Round(end*100));
            if(a>=b)continue;
            var peak=Text.Levels[a..b].Max();
            var region=Regions[left.Recordings.Max()];
            int lo=Math.Clamp(Math.Max(a-600,(int)Math.Ceiling(region.Start*100)),0,Text.Levels.Length);
            int hi=Math.Clamp(Math.Min(b+600,(int)Math.Floor(region.End*100)),lo,Text.Levels.Length);
            float[] context=region.End>=end?Text.Levels[lo..hi]:[];
            var reference=context.Where(db=>db>-55).Order().ToArray();
            result.Add(new{start,end,before=left.Range.Length,after=right.Range.Length,wordIDs=ids,
                text=Transcript.Join(ids.Select(id=>Words[id])),peakDBFS=Math.Round(peak),
                quieterByDB=reference.Length>=40?(double?)Math.Round(reference[(int)((reference.Length-1)*.9)]-peak):null});
        }
        return result.ToArray();
    }
}

internal sealed partial class MediaTools
{
    // Compare luma only on the same source segment. A missing frame or a cut is not evidence of stillness.
    internal async Task<object[]> ScreenReviewAsync(Movie film,SpeechEvidence data,SpanTime area,CancellationToken ct)
    {
        var jobs=data.Groups.Select(g=>(g.Id,start:Math.Max(area.Start,g.Start),end:Math.Min(area.End,g.End)))
            .Where(g=>g.end-g.start>=1.5).OrderByDescending(g=>g.end-g.start).Take(8).OrderBy(g=>g.start);
        var review=new List<object>();
        foreach(var job in jobs)
        {
            ct.ThrowIfCancellationRequested();
            int clicks=data.Regions.Where(r=>r.Start<job.end&&r.End>job.start)
                .Sum(r=>film.Scenes[r.Index].Clicks().Count(c=>r.Start+c.Time>=job.start&&r.Start+c.Time<job.end));
            int prior=-1;
            byte[]? previous=null;
            var changes=new List<double>();
            foreach(double ratio in new[]{.08,.35,.65,.92})
            {
                var pos=film.Locate(job.start+(job.end-job.start)*ratio);
                var scene=film.Scenes[pos.Index];
                if(scene.Source.Video.IsPicture||scene.Edit.FreezeAt!=null||scene.Edit.Motion!=null)continue;
                var frame=new byte[80*48];
                try
                {
                    long read=await ReadRawAsync(["-nostdin","-v","error","-protocol_whitelist","file",
                        "-ss",Number(pos.Source),"-threads","2","-i",scene.Source.Video.Path,"-an","-sn","-dn",
                        "-vf","scale=80:48:flags=area","-frames:v","1","-pix_fmt","gray","-f","rawvideo","pipe:1"],
                        bytes=>{bytes.CopyTo(frame);return ValueTask.CompletedTask;},ct).ConfigureAwait(false);
                    if(read!=frame.Length){previous=null;continue;}
                }
                catch(InvalidDataException){previous=null;continue;}
                if(prior==pos.Index&&previous!=null)
                {
                    int changed=0;
                    for(int i=0;i<frame.Length;i++)if(Math.Abs(frame[i]-previous[i])>16)changed++;
                    changes.Add(changed/(double)frame.Length);
                }
                prior=pos.Index;previous=frame;
            }
            string screen=changes.Count(d=>d>=.025)>=2?"changing":
                clicks>0||changes.Any(d=>d>=.01)?"interaction_or_change":changes.Count==3?"little_change":"unknown";
            review.Add(new{pauseGroup=job.Id,job.start,job.end,clicks,screen,changedPercent=changes.Select(d=>Math.Round(d*100,1)).ToArray()});
        }
        return review.ToArray();
    }
}
