using System.Text.RegularExpressions;

namespace DogSC.Windows;

internal readonly record struct WordCue(int From,int To,string? Text=null,string? Secondary=null,
    double? Start=null,double? End=null,bool HoldToNext=true,bool KeepInterjection=false);

/// <summary>Display cleanup is separate from the transcript. A spelling change never retimes a word.</summary>
internal sealed class SpeechCaptions
{
    // Keep the Mac SubtitleText rules on the concatenated transcript, even when a match spans tokens.
    private static readonly Regex Fillers=new("""([“‘「『"']\s*(?:啊|呃|嗯|哦|噢|唉|诶|欸)+\s*[”’」』"']|(?:啊|呃|嗯|哦|噢|唉|诶|欸)+\s*[!！]+|哇哦|吟哦|哦姆|哦豁|嗯哼|呃逆|啊[哈呀哟唷Qq这]|天[啊呐]|唉声叹气|欸乃)|(?:啊|呃|嗯|哦|噢|唉|诶|欸)""");
    private static readonly Regex Profanity=new("""([他她它]\s*妈\s*的|特\s*么\s*的|(?<![a-z0-9])tmd(?![a-z0-9]))|(?:操\s*你\s*妈|傻\s*逼|狗\s*屎|屎(?!\s*壳\s*郎)|我\s*操(?=\s*(?:[，,。！？!?；;]|$))|(?<![a-z0-9])(?:motherfuck(?:er|ing)|fuck(?:s|ed|ing)?|bullshit|shit(?:ty)?|asshole|bitch)(?![a-z0-9]))""",RegexOptions.IgnoreCase|RegexOptions.CultureInvariant);
    private static readonly Regex Numeric=new(@"(?<![0-9])[0-9]+(?:\.[0-9]+)+(?![0-9])");
    private readonly Transcript raw;
    private readonly double duration;
    internal readonly Subtitle[] Aligned;
    internal readonly string[] Wording;
    internal readonly HashSet<int> Breaks=[];
    internal readonly HashSet<int> LowEnergy=[];
    private readonly string[] display;
    private static bool Spoken(string text)=>text.Any(char.IsLetterOrDigit);
    private static string Literal(string text)=>string.Concat(text.Where(char.IsLetterOrDigit));

    private static string[] Replace(string[] original,Regex pattern,Func<Match,string?> replacement)
    {
        var offsets=new int[original.Length+1];
        for(int i=0;i<original.Length;i++)offsets[i+1]=offsets[i]+original[i].Length;
        var output=original.ToArray();
        int token=original.Length-1;
        foreach(Match m in pattern.Matches(string.Concat(original)).Reverse())
        {
            if(replacement(m) is not string substitute)continue;
            int first=m.Index,end=m.Index+m.Length;
            while(offsets[token]>=end)token--;
            while(offsets[token+1]>first)
            {
                int left=Math.Max(first,offsets[token]),right=Math.Min(end,offsets[token+1]);
                if(left<right)
                {
                    int index=left-offsets[token];
                    output[token]=output[token].Remove(index,right-left).Insert(index,left==first?substitute:"");
                }
                if(offsets[token]<=first)break;
                token--;
            }
        }
        return output;
    }
    private static string[] Censor(string[] tokens)=>Replace(tokens,Profanity,m=>m.Groups[1].Success?"TM":" ");
    private static string[] RemoveFiller(string[] tokens)=>Replace(tokens,Fillers,m=>m.Groups[1].Success?null:"");
    private static string Correct(string text,string reference)
    {
        foreach(Match m in Numeric.Matches(reference))
        {
            string pattern=@"(?<![0-9])"+string.Join(@"\s*(?:\.|点|point)\s*",m.Value.Split('.'))+@"(?![0-9])";
            text=Regex.Replace(text,pattern,m.Value,RegexOptions.IgnoreCase|RegexOptions.CultureInvariant);
        }
        return CaptionText.Display(Censor([text])[0]);
    }

    internal SpeechCaptions(Transcript source,Movie film)
    {
        raw=source;duration=film.Length;
        var words=source.Words;
        Aligned=CaptionSpeech.Settle(words,source.Quiet);
        var literals=words.Select((word,i)=>i>0&&Transcript.Separate(words[i-1].Text,word.Text)?" "+word.Text:word.Text).ToArray();
        Wording=RemoveFiller(literals);
        display=Censor(Wording);
        var seams=new List<double>();
        double t=0;
        foreach(var scene in film.Scenes){if(t>0)seams.Add(t);t+=scene.Length;}
        int previous=-1,seam=0,quiet=0,gap=0;
        for(int i=0;i<words.Length;i++)
        {
            var original=words[i];
            while(quiet<source.Quiet.Length&&source.Quiet[quiet].End<=original.Start)quiet++;
            double muted=0;
            bool syllable=original.End-original.Start>=.3&&Literal(original.Text) is {Length:1} word&&!char.IsAscii(word[0]);
            for(int j=quiet;j<source.Quiet.Length&&source.Quiet[j].Start<original.End;j++)
            {
                var q=source.Quiet[j];
                muted+=Math.Min(original.End,q.End)-Math.Max(original.Start,q.Start);
                if(syllable&&q.Start>=original.Start&&q.Start-original.Start<=.18&&q.Length>=.08&&
                    q.End<=original.End-.03&&q.End>Aligned[i].Start&&q.End<Aligned[i].End)
                    Aligned[i]=Aligned[i] with{Start=q.End};
            }
            if(muted>=(original.End-original.Start)*.8)LowEnergy.Add(i);
            if(!Spoken(Wording[i]))continue;
            if(previous>=0)
            {
                double a=Aligned[previous].End,b=Aligned[i].Start;
                while(seam<seams.Count&&seams[seam]<a)seam++;
                double minimum=seam<seams.Count&&seams[seam]<=b ? .22 : .40;
                while(gap<source.Quiet.Length&&source.Quiet[gap].End<=a)gap++;
                for(int j=gap;j<source.Quiet.Length&&source.Quiet[j].Start<b;j++)
                    if(Math.Min(b,source.Quiet[j].End)-Math.Max(a,source.Quiet[j].Start)>=minimum-.00001)
                    {Breaks.Add(i);break;}
            }
            previous=i;
        }
    }

    internal Subtitle[] Automatic()
    {
        var cues=new List<WordCue>();
        foreach(var sentence in raw.Sentences)
        {
            int from=sentence.From;
            double units=0;
            for(int i=from;i<=sentence.To;i++)
            {
                var text=Wording[i];
                double width=text.Sum(c=>char.IsAscii(c) ? .5 : 1);
                if(i>from&&(Breaks.Contains(i)||units+width>16))
                {cues.Add(new(from,i-1));from=i;units=0;}
                units+=width;
                if(i==sentence.To||text.Length!=0&&"。！？!?；;.".Contains(text[^1])||
                    units>=6&&text.Length!=0&&"，,".Contains(text[^1]))
                {cues.Add(new(from,i));from=i+1;units=0;}
            }
        }
        return Timed(cues);
    }

    internal Subtitle[] Timed(IEnumerable<WordCue> requested)
    {
        var visible=new List<(Subtitle cue,bool extend)>();
        int previous=-1;
        foreach(var line in requested)
        {
            if(line.From<0||line.To<line.From||line.To>=raw.Words.Length||line.From<=previous)
                throw new InvalidDataException("字幕词序需要递增且不能重叠。");
            previous=line.To;
            int first=line.From,last=line.To;
            while(first<=last&&!Spoken(Wording[first]))first++;
            while(last>=first&&!Spoken(Wording[last]))last--;
            if(first>last)
            {
                if(!line.KeepInterjection&&(line.Text==null||!Spoken(RemoveFiller([line.Text])[0])))continue;
                first=line.From;last=line.To;
            }
            else if(line.Text!=null)
            {
                string literal=Literal(line.Text);
                if(first>line.From&&literal.StartsWith(Literal(raw.Words[line.From].Text),StringComparison.Ordinal))first=line.From;
                if(last<line.To&&literal.EndsWith(Literal(raw.Words[line.To].Text),StringComparison.Ordinal))last=line.To;
            }
            string reference=Transcript.Join(raw.Words[line.From..(line.To+1)]);
            string primary=line.Text!=null?Correct(line.Text,reference):
                CaptionText.Display(line.KeepInterjection?Censor([reference])[0]:string.Concat(display[line.From..(line.To+1)]));
            if(primary.Length==0)continue;
            string secondary=line.Secondary==null?"":Correct(line.Secondary,reference);
            double a=Math.Max(Aligned[first].Start,line.Start??0);
            double b=line.End??Math.Min(duration,Aligned[last].End);
            if(a>=b||b>duration+.00001)throw new InvalidDataException($"第 {line.From} 至 {line.To} 词的字幕时间无效。");
            visible.Add((new(a,Math.Min(duration,b),CaptionText.Join(primary,secondary)),line.End==null&&line.HoldToNext));
        }
        Subtitle[] output=new Subtitle[visible.Count];
        for(int i=output.Length-1;i>=0;i--)
        {
            var (cue,extend)=visible[i];
            bool next=i+1<output.Length;
            double until=next?output[i+1].Start:duration;
            if(extend&&cue.End<until)
            {
                int n=CaptionText.Lines(cue.Text).primary.Count(char.IsLetterOrDigit);
                double minimum=n switch{1 or 2=>.6,3 or 4=>.8,5 or 6=>1,_=>0};
                double end=Math.Min(until,Math.Max(cue.End,cue.Start+minimum));
                cue=cue with{End=next&&until-end<=.200001?until:end};
            }
            output[i]=cue;
        }
        return output;
    }
}
