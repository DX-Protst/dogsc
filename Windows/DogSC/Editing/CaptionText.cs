using System.Globalization;
using System.Text.RegularExpressions;

namespace DogSC.Windows;

internal static class CaptionText
{
    internal static (string primary,string secondary) Lines(string text)
    {
        var lines=text.ReplaceLineEndings("\n").Split('\n',2);
        return (lines[0],lines.Length==2?lines[1]:"");
    }
    internal static string Join(string primary,string secondary)=>
        string.IsNullOrWhiteSpace(secondary)?primary:primary+"\n"+secondary;

    private static readonly Regex Commas=new(@"(?<![0-9])[，,]|[，,](?![0-9])");
    private static readonly Regex EndPunctuation=new(@"[。！？!?；;：:…\.]+(?=\s*$)");
    private static readonly Regex Filler=new(@"(^|\s)[啊呃嗯哦噢唉诶欸]+(?=\s|$)");
    private static readonly Regex FillerEdges=new(@"^[啊呃嗯哦噢唉诶欸]+|[啊呃嗯哦噢唉诶欸]+$");
    private static readonly Regex Spaces=new(@"\s+");

    internal static string Display(string text)=>
        Spaces.Replace(EndPunctuation.Replace(Commas.Replace(text," ")," ")," ").Trim();

    internal static string Clean(string text)
    {
        var s=EndPunctuation.Replace(Commas.Replace(text," ")," ");
        s=FillerEdges.Replace(Filler.Replace(s,"$1"),"");
        return Spaces.Replace(s," ").Trim();
    }
    internal static Subtitle[] Normalize(IEnumerable<Subtitle> original)
    {
        var output=new List<Subtitle>();
        foreach(var item in original)
        {
            var (first,second)=Lines(item.Text);
            string main=Clean(first);
            if(main.Length>0)output.Add(item with{Text=Join(main,Clean(second))});
        }
        return output.ToArray();
    }
    internal static Subtitle? NewAt(Subtitle[] cues,double position,double duration,double? limit=null)
    {
        double start=Math.Clamp(position,0,Math.Max(0,duration-.3));
        double end=Math.Min(limit??duration,duration);
        foreach(var cue in cues)
        {
            if(cue.End<=start)continue;
            if(cue.Start>start){end=Math.Min(end,cue.Start);break;}
            start=cue.End;
        }
        if(limit==null)end=Math.Min(end,start+2);
        return end-start>.1?new(start,end,"新字幕"):null;
    }

    private static (string,string) Divide(string translation,double share)
    {
        var positions=StringInfo.ParseCombiningCharacters(translation);
        if(positions.Length<=1)return (translation,"");
        int target=(int)Math.Round(positions.Length*share,MidpointRounding.AwayFromZero);
        int boundary=0;
        for(int i=1;i<positions.Length;i++)
            if((translation[positions[i]]==' '||",.;:!?，。；：！？、".Contains(translation[positions[i-1]]))&&
                (boundary==0||Math.Abs(i-target)<Math.Abs(boundary-target)))boundary=i;
        int cut=positions[boundary==0?Math.Clamp(target,1,positions.Length-1):boundary];
        return (translation[..cut].Trim(),translation[cut..].Trim());
    }

    // The WPF caret counts UTF-16 code units. Keep complete grapheme clusters in both languages.
    internal static (Subtitle first,Subtitle second)? Split(Subtitle original,int caret,double? wordStart=null)
    {
        var (primary,secondary)=Lines(original.Text);
        int[] at=StringInfo.ParseCombiningCharacters(primary);
        int offset=Array.BinarySearch(at,caret);
        double length=original.End-original.Start;
        if(offset<=0||length<.2)return null;
        string first=primary[..caret].Trim(),second=primary[caret..].Trim();
        if(first.Length==0||second.Length==0)return null;
        double share=offset/(double)at.Length;
        double byShare=original.Start+length*share;
        double gap=length>.3?.15:Math.Min(length/2,.1);
        double split=length<=.200001?original.Start+length*.5:
            Math.Clamp(length>.3?wordStart??byShare:byShare,original.Start+gap,original.End-gap);
        var (head,tail)=Divide(secondary,share);
        return (original with{Text=Join(first,head),End=split},
            original with{Text=Join(second,tail),Start=split,Continuity=Guid.NewGuid()});
    }
}
