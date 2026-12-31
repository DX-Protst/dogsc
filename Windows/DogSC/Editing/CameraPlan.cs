using System.Runtime.CompilerServices;
using System.Numerics;

namespace DogSC.Windows;

/// Output-time index shared by the timeline, interactions, preview and export.
/// A cut inside one continuous recording must not cause a second camera entry.
internal sealed class CameraPlan
{
    internal sealed record Run(int First,int Last,double Offset,ZoomPlan Classic,Element[] Generated);
    private readonly Movie movie;
    private readonly double[] starts;
    private readonly Run[] runs;
    private readonly Dictionary<(Element,UnitRect),TrackingPath> paths=[];
    private readonly object pathLock=new();
    internal readonly Element[] Zooms,Tilts;
    private static readonly ConditionalWeakTable<Movie,CameraPlan> plans=new();
    internal static CameraPlan For(Movie film)=>plans.GetValue(film,f=>new(f));
    internal Run Group(int i)=>runs[i];
    internal Element[] AtScene(int i)=>runs[i].First==i?runs[i].Generated:[];
    internal double Start(int i)=>starts[i];
    internal bool NeedsSceneCamera(int i)=>runs[i].Generated.Length>0&&
        (runs[i].First!=runs[i].Last||movie.StyleAt(i).ContinuousMotion)||
        i>0&&runs[i-1].Generated.Any(e=>e.End>starts[i]);

    private CameraPlan(Movie film)
    {
        movie=film;
        int n=film.Scenes.Length;
        starts=new double[n+1];runs=new Run[n];
        for(int i=0;i<n;i++)starts[i+1]=starts[i]+film.Scenes[i].Length;
        var created=new List<Element>();
        for(int i=0;i<n;)
        {
            int first=i;
            while(i+1<n&&Unbroken(film,i,i+1))i++;
            var group=Build(first,i);
            for(int k=first;k<=i;k++)runs[k]=group;
            created.AddRange(group.Generated);
            i++;
        }
        var lenses=film.Items.Where(e=>e.IsLens&&!e.Hidden).Select(Resolve).OrderBy(e=>e.Start).ToArray();
        Zooms=film.Tracks.Visible(Lane.Zoom)?created.Concat(lenses.Where(e=>e.Kind==ElementKind.Zoom)).ToArray():[];
        Tilts=film.Tracks.Visible(Lane.Tilt)?lenses.Where(e=>e.Kind==ElementKind.Tilt).ToArray():[];
    }
    internal Element Resolve(Element shot)
    {
        if(!shot.Lens.InheritMotion)return shot;
        var look=movie.StyleAt(Index(shot.Start));
        return shot with{Lens=shot.Lens with{Threshold=look.FollowThreshold,Continuous=look.ContinuousMotion}};
    }
    internal static bool SameSource(Scene a,Scene b)=>a.Edit.FreezeAt==null&&b.Edit.FreezeAt==null&&
        Math.Abs(a.Edit.Out-b.Edit.In)<.00001&&MediaIndex.Paths.Equals(a.Source.Video.Path,b.Source.Video.Path);
    private static bool Unbroken(Movie film,int a,int b)
    {
        var l=film.Scenes[a];var r=film.Scenes[b];
        if(!SameSource(l,r)||l.Edit.DisableAutomatic!=r.Edit.DisableAutomatic)return false;
        var x=film.StyleAt(a);var y=film.StyleAt(b);
        return x.Zoom==y.Zoom&&x.ContinuousMotion==y.ContinuousMotion&&x.FollowThreshold==y.FollowThreshold&&x.Decor.Crop==y.Decor.Crop;
    }
    private Run Build(int first,int last)
    {
        var view=movie.StyleAt(first);var scene=movie.Scenes[first];
        double start=starts[first],end=starts[last+1],length=end-start;
        bool disabled=scene.Edit.DisableAutomatic||view.Zoom<=1||scene.Edit.FreezeAt!=null;
        if(disabled)return new(first,last,start,ZoomPlan.Create([],0),[]);
        var crop=view.Decor.Crop??UnitRect.Full;
        var clicks=new List<ClickPoint>();
        for(int i=first;i<=last;i++)
            foreach(var tap in movie.Scenes[i].Clicks())
                if(!view.ContinuousMotion||crop.Contains(tap.X,tap.Y))clicks.Add(tap with{Time=tap.Time+starts[i]-start});
        double releaseRoom=view.ContinuousMotion&&last+1<movie.Scenes.Length&&
            !SameSource(movie.Scenes[last],movie.Scenes[last+1])?Math.Min(.7,starts[^1]-end):0;
        var classic=ZoomPlan.Create(clicks,length+releaseRoom,view.Zoom);
        bool follow=scene.Source.Input?.Pointer.Length>0;
        var generated=new List<Element>();
        foreach(var s in classic.Ranges())
        {
            double hold=Math.Min(length,s.End-s.Release);
            double finish=Math.Min(length+releaseRoom,hold+Math.Max(s.Release,releaseRoom));
            if(hold-s.Start<.001)continue;
            var shot=new Element(ElementKind.Zoom,start+s.Start,start+finish,UnitRect.Full)
            {
                Lens=new(follow?LensMode.Follow:LensMode.Fixed,view.Zoom,s.X,s.Y,
                    EaseIn:Math.Min(.7,hold-s.Start),EaseOut:finish-hold,
                    Curve:view.ContinuousMotion?Timing.Ease:Timing.Spring,Continuous:view.ContinuousMotion,
                    Threshold:view.FollowThreshold,InheritMotion:true)
            };
            if(follow&&view.ContinuousMotion&&generated.Count>0&&generated[^1] is {} prior)
            {
                double gap=shot.Start-prior.End;
                var tail=PointerAt(Math.BitDecrement(prior.End))??new Vector2((float)prior.Lens.X,(float)prior.Lens.Y);
                double distance=Vector2.Distance(tail,new((float)s.X,(float)s.Y));
                if(gap>=-1e-6&&gap<=(distance<.28?1:.36))
                {
                    generated[^1]=prior with{End=shot.End,Lens=prior.Lens with{EaseOut=shot.Lens.EaseOut}};
                    continue;
                }
            }
            generated.Add(shot);
        }
        return new(first,last,start,classic,generated.ToArray());
    }
    internal Movie Detach(int index)
    {
        var group=runs[index];
        var scenes=movie.Scenes.ToArray();
        for(int i=group.First;i<=group.Last;i++)
            scenes[i]=scenes[i] with{Edit=scenes[i].Edit with{DisableAutomatic=true}};
        return movie with{Scenes=scenes,Items=[..movie.Items,..group.Generated]};
    }
    private int Index(double time)
    {
        int i=Array.BinarySearch(starts,time);
        return Math.Clamp(i<0?~i-1:i,0,runs.Length-1);
    }
    internal Vector2? PointerAt(double time)
    {
        int index=Index(time);var scene=movie.Scenes[index];
        if(scene.Source.Input?.Pointer is not {Length:>0} points)return null;
        double t=scene.Edit.FreezeAt??scene.Edit.ToSource(time-starts[index]);
        int lo=0,hi=points.Length;
        while(lo<hi)
        {
            int m=(lo+hi)/2;
            if(points[m].Time<=t)lo=m+1;else hi=m;
        }
        var from=points[Math.Max(0,lo-1)];
        if(from.Role==PointerRole.Hidden)return null;
        var p=new Vector2((float)from.X,(float)from.Y);
        if(lo==0||lo>=points.Length||points[lo].Role==PointerRole.Hidden)return p;
        var to=points[lo];
        return Vector2.Lerp(p,new((float)to.X,(float)to.Y),(float)Math.Clamp((t-from.Time)/Math.Max(.000001,to.Time-from.Time),0,1));
    }
    internal ClickPoint? FirstTap(double start,double end,UnitRect crop)
    {
        for(int i=Index(start);i<runs.Length&&starts[i]<end;i++)
            foreach(var tap in movie.Scenes[i].Clicks())
            {
                double time=tap.Time+starts[i];
                if(time>=start&&time<end&&crop.Contains(tap.X,tap.Y))return tap with{Time=time};
            }
        return null;
    }
    internal TrackingPath.Sample Follow(Element shot,UnitRect crop,double time)
    {
        bool tilt=shot.Kind==ElementKind.Tilt;
        if(tilt)
        {
            int i=Array.IndexOf(Tilts,shot);
            if(i>=0)
            {
                int a=i,b=i;
                bool Joined(Element x,Element y)=>Math.Abs(x.End-y.Start)<.00001&&x.Lens.Mode==LensMode.Follow&&
                    y.Lens.Mode==LensMode.Follow&&x.Lens.Continuous&&y.Lens.Continuous&&
                    x.Lens.Amount==y.Lens.Amount&&x.Lens.Threshold==y.Lens.Threshold;
                while(a>0&&Joined(Tilts[a-1],Tilts[a]))a--;
                while(b+1<Tilts.Length&&Joined(Tilts[b],Tilts[b+1]))b++;
                if(a!=b)shot=Tilts[a] with{End=Tilts[b].End,Lens=Tilts[a].Lens with{EaseOut=Tilts[b].Lens.EaseOut}};
            }
        }
        TrackingPath path;
        lock(pathLock)
        {
            if(!paths.TryGetValue((shot,crop),out path!))
            {
                if(paths.Count>=96)paths.Clear();
                paths[(shot,crop)]=path=new TrackingPath(this,shot,crop);
            }
        }
        return path.At(time);
    }
}

internal sealed class TrackingPath
{
    private readonly Vector2[] aims,optics;
    private readonly double start,rate,lead;
    internal readonly record struct Sample(Vector2 Focus,Vector2 Optical,Vector2 Velocity);
    internal TrackingPath(CameraPlan plan,Element cue,UnitRect crop)
    {
        var lens=cue.Lens;bool projected=cue.Kind==ElementKind.Tilt;
        float scale=(float)Math.Clamp(lens.Amount,1,6);
        float limit=(float)Math.Clamp(lens.Threshold,.08,.38);
        var dimensions=new Vector2((float)crop.W,(float)crop.H);
        var origin=new Vector2((float)crop.X,(float)crop.Y);
        var half=new Vector2(projected?0:.5f/scale);
        Vector2 Local(Vector2 p)=>(p-origin)/dimensions;
        Vector2 Constrain(Vector2 p)=>Vector2.Clamp(p,half,Vector2.One-half);
        start=cue.Start;
        double factor=Math.Min(1,cue.Length/Math.Max(.00001,lens.EaseIn+lens.EaseOut));
        double end=Math.Max(start,Math.BitDecrement(cue.End-factor*lens.EaseOut));
        // Bound storage for a manually stretched, hours-long shot.
        rate=Math.Min(60,240000/Math.Max(1,end-start));
        lead=.04*(scale/1.65)*Math.Sqrt(.28/(.5-limit));
        int count=(int)Math.Ceiling((end-start)*rate)+1;
        aims=new Vector2[count];optics=new Vector2[count];
        var focus=Constrain(Local(new((float)lens.X,(float)lens.Y)));
        double follow=start;
        if(plan.FirstTap(start,Math.Min(end,start+.75),crop) is {} first)
        {
            focus=Constrain(Local(new((float)first.X,(float)first.Y)));
            follow=first.Time+.04;
        }
        var pointer=focus;
        float floor=Math.Min(limit,.035f+Math.Clamp((scale-1.25f)*.08f,0,.12f));
        float Radius(float p)
        {
            if(!projected)return limit/scale;
            float u=Math.Clamp(Math.Min(p,1-p)*scale/.32f,0,1);
            return (floor+(limit-floor)*u*u*(3-2*u))/scale;
        }
        for(int i=0;i<count;i++)
        {
            double t=Math.Min(end,start+i/rate);
            if(plan.PointerAt(t) is {} pos&&crop.Contains(pos.X,pos.Y))pointer=Local(pos);
            if(t>=follow)
            {
                var r=new Vector2(Radius(pointer.X),Radius(pointer.Y));
                focus=Constrain(Vector2.Clamp(focus,pointer-r,pointer+r));
            }
            aims[i]=origin+focus*dimensions;optics[i]=origin+pointer*dimensions;
        }
        int radius=(int)Math.Round(18*lens.Stability*rate/60);
        if(radius>0){Smooth(aims,radius);Smooth(optics,radius);}
    }
    private static void Smooth(Vector2[] values,int radius)
    {
        var next=new Vector2[values.Length];
        for(int pass=0;pass<3;pass++)
        {
            double x=0,y=0;
            Vector2 Sample(int n)=>values[Math.Clamp(n,0,values.Length-1)];
            for(int k=-radius;k<=radius;k++){var p=Sample(k);x+=p.X;y+=p.Y;}
            for(int i=0;i<values.Length;i++)
            {
                next[i]=new((float)(x/(2*radius+1)),(float)(y/(2*radius+1)));
                var add=Sample(i+radius+1);var drop=Sample(i-radius);
                x+=add.X-(double)drop.X;y+=add.Y-(double)drop.Y;
            }
            next.CopyTo(values,0);
        }
    }
    internal Sample At(double time)
    {
        double position=Math.Clamp((time-start+lead)*rate,0,aims.Length-1);
        int a=(int)position,b=Math.Min(a+1,aims.Length-1);
        float q=(float)(position-a);
        var velocity=a==b?Vector2.Zero:(aims[b]-aims[Math.Max(0,a-1)])*(float)(rate/2);
        return new(Vector2.Lerp(aims[a],aims[b],q),Vector2.Lerp(optics[a],optics[b],q),velocity);
    }
}
