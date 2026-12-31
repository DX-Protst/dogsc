using System.Runtime.CompilerServices;

namespace DogSC.Windows;

/// Motion and background visibility are independent. At a cut both images can travel across
/// the boundary while a shared "background only" treatment must stay at full strength.
internal sealed class StickerTrack
{
    internal readonly record struct Treatment(double Screen,double Camera,double Blur,double CameraBlur)
    {
        internal static Treatment For(Element e,double visibility)=>new(
            e.HideScreen?visibility:0,e.HideCamera?visibility:0,e.HideScreen?0:e.BackgroundBlur*visibility,
            e.BlurCamera?e.BackgroundBlur*visibility:0);
        internal Treatment Max(Treatment t)=>new(Math.Max(Screen,t.Screen),Math.Max(Camera,t.Camera),
            Math.Max(Blur,t.Blur),Math.Max(CameraBlur,t.CameraBlur));
        internal Treatment Min(Treatment t)=>new(Math.Min(Screen,t.Screen),Math.Min(Camera,t.Camera),
            Math.Min(Blur,t.Blur),Math.Min(CameraBlur,t.CameraBlur));
        internal Treatment Mix(Treatment t,double q)=>new(Screen+(t.Screen-Screen)*q,Camera+(t.Camera-Camera)*q,
            Blur+(t.Blur-Blur)*q,CameraBlur+(t.CameraBlur-CameraBlur)*q);
    }
    internal readonly record struct Frame(Animation Preset,double Progress,bool Exiting,double Visible);
    private sealed record Join(double A,double B,Treatment From,Treatment To,Timing Curve)
    {
        internal bool Active(double time)=>time>=A&&time<B;
        internal double At(double time)=>B<=A?time>=B?1:0:Math.Clamp((time-A)/(B-A),0,1);
    }
    private sealed class Entry
    {
        internal readonly Element Item;
        internal readonly double Enter,Exit;
        internal Join? Before,After;
        internal Entry(Element element)
        {
            Item=element;
            var tr=element.Transition;
            double scale=Math.Min(1,element.Length/Math.Max(.00001,tr.Enter+tr.Exit));
            Enter=tr.In==Animation.None?0:tr.Enter*scale;
            Exit=tr.Out==Animation.None?0:tr.Exit*scale;
        }
        internal bool Active(double time)=>Item.Active(time)||Before?.Active(time)==true||After?.Active(time)==true;
        internal Frame At(double time)
        {
            var tr=Item.Transition;
            double a=Before?.At(time)??(Enter==0?1:(time-Item.Start)/Enter);
            double b=After!=null?1-After.At(time):Exit==0?1:(Item.End-time)/Exit;
            double enter=Ease(a,tr.Curve),exit=Ease(b,tr.Curve);
            bool exiting=After!=null?time>=After.A:Exit>0&&Item.End-time<Exit;
            double visible=Math.Min(tr.In==Animation.None?1:enter,tr.Out==Animation.None?1:exit);
            return new(exiting?tr.Out:tr.In,exiting?exit:enter,exiting,visible);
        }
    }

    // These are the three authored element curves, distinct from the camera's spring.
    internal static double Ease(double x,Timing curve)
    {
        x=Math.Clamp(x,0,1);
        return curve switch
        {
            Timing.Ease=>1-Math.Pow(1-x,4),Timing.Slow=>x*x*x*(x*(x*6-15)+10),
            Timing.Quick=>1-Math.Pow(1-x,3),_=>Math.Clamp(SceneCamera.Ease(x,curve),0,1)
        };
    }
    private static readonly ConditionalWeakTable<Movie,StickerTrack> cache=new();
    internal static StickerTrack For(Movie film)=>cache.GetValue(film,static m=>new(m));
    private const double Epsilon=1e-7;
    private readonly Dictionary<Element,Entry> cards=new(ReferenceEqualityComparer.Instance);
    private readonly List<Join> bridges=[];
    private StickerTrack(Movie movie)
    {
        var entries=movie.Items.Where(e=>e.Sticker&&!e.Hidden&&movie.Tracks.Visible(e.Lane)&&e.End>e.Start)
            .OrderBy(e=>e.Layer).Select(e=>new Entry(e)).ToArray();
        if(entries.Length==0)return;
        foreach(var e in entries)cards[e.Item]=e;
        var ends=entries.SelectMany(e=>new[]{(T:e.Item.Start,In:true,E:e),(T:e.Item.End,In:false,E:e)})
            .OrderBy(v=>v.T).ToArray();
        static Treatment Union(Entry[] rows)=>rows.Aggregate(default(Treatment),(a,b)=>a.Max(Treatment.For(b.Item,1)));
        for(int i=0;i<ends.Length;)
        {
            double time=ends[i].T;int start=i++;
            while(i<ends.Length&&ends[i].T-time<=Epsilon)i++;
            if(i==start+1)continue;
            var current=ends[start..i];
            var left=current.Where(p=>!p.In&&p.E.Item.Start<time).Select(p=>p.E).ToArray();
            var right=current.Where(p=>p.In&&p.E.Item.End>time+Epsilon).Select(p=>p.E).ToArray();
            if(left.Length==0||right.Length==0)continue;
            var join=new Join(left.Min(e=>e.Item.End)-left.Min(e=>e.Exit),
                right.Max(e=>e.Item.Start)+right.Min(e=>e.Enter),Union(left),Union(right),right[^1].Item.Transition.Curve);
            foreach(var e in left)e.After=join;
            foreach(var e in right)e.Before=join;
            if(join.From!=default||join.To!=default)bridges.Add(join);
        }
        // A crossing pair also retains the common portion of the treatment. A sticker
        // contained within another does not replace it.
        var ordered=entries.Where(e=>Treatment.For(e.Item,1)!=default).OrderBy(e=>e.Item.Start).ThenBy(e=>e.Item.End).ToArray();
        for(int i=0;i<ordered.Length;i++)
        {
            var a=ordered[i];
            for(int j=i+1;j<ordered.Length;j++)
            {
                var b=ordered[j];
                if(b.Item.Start>=a.Item.End-Epsilon)break;
                if(b.Item.End<=a.Item.End||a.Item.End-a.Exit>=b.Item.Start+b.Enter)continue;
                var common=Treatment.For(a.Item,1).Min(Treatment.For(b.Item,1));
                if(common!=default)bridges.Add(new(a.Item.End-a.Exit,b.Item.Start+b.Enter,common,common,Timing.Linear));
            }
        }
    }

    internal bool Overlaps(Element e,double from,double to)=>cards.TryGetValue(e,out var item)&&
        (item.Before?.A??e.Start)<to&&(item.After?.B??e.End)>from;

    internal Frame? At(Element item,double time)=>cards.TryGetValue(item,out var e)&&e.Active(time)?e.At(time):null;

    internal Treatment Backdrop(Element[] elements,double time)
    {
        Treatment total=default;
        foreach(var b in bridges)
            if(b.Active(time))total=total.Max(b.From.Mix(b.To,Ease(b.At(time),b.Curve)));
        foreach(var item in elements)
        {
            if(!item.HideScreen&&!item.HideCamera&&item.BackgroundBlur==0)continue;
            if(!cards.TryGetValue(item,out var e))
            {
                if(item.Active(time))total=total.Max(Treatment.For(item,1));
                continue;
            }
            if(e.Before?.Active(time)!=true&&e.After?.Active(time)!=true&&item.Active(time))
                total=total.Max(Treatment.For(item,e.At(time).Visible));
        }
        return total;
    }
}
