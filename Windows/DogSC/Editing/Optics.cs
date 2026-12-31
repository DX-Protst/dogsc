using System.Text.Json.Serialization;

namespace DogSC.Windows;

internal enum Texture { None,Crt,Vhs,Fisheye,Film,Macro,Prism }
internal sealed record Glass(Texture Style=Texture.None,double Power=.55,double Lines=.50)
{
    [JsonIgnore] public bool Valid=>Enum.IsDefined(Style)&&Power is >=0 and <=1&&Lines is >=0 and <=1;
    internal static readonly Glass None=new();
    internal static Glass Blend(Glass a,Glass b,double t)
    {
        if(t<=0||a==b)return a;
        if(t>=1)return b;
        if(a.Style==b.Style)return a with{Power=a.Power+(b.Power-a.Power)*t,Lines=a.Lines+(b.Lines-a.Lines)*t};
        if(a.Style==Texture.None)return b with{Power=b.Power*t};
        if(b.Style==Texture.None)return a with{Power=a.Power*(1-t)};
        var next=t<.5?a:b;
        double f=Math.Abs(t*2-1);
        return next with{Power=next.Power*f*f*(3-2*f)};
    }
}
internal sealed record Optics(double Depth=0,double Angle=-18,bool Automatic=true,double Clear=.38,double Vignette=0,
    Glass? Texture=null,bool ShotsOnly=false,double Position=.5)
{
    internal static readonly Optics Off=new();
    [JsonIgnore] public bool Valid=>Depth is >=0 and <=1&&Angle is >=-360 and <=360&&Clear is >=0 and <=1&&
        Vignette is >=0 and <=1&&Texture is not {Valid:false}&&Position is >=0 and <=1;
    [JsonIgnore] public Glass Surface=>Texture??Glass.None;
    [JsonIgnore] public bool Any=>Depth>0||Vignette>0||Surface.Style!=global::DogSC.Windows.Texture.None&&Surface.Power>0;
    internal Optics OverriddenBy(Lens lens)
    {
        var result=this;
        if(lens.Depth>0||lens.OwnDepth)
            result=result with{Depth=lens.Depth,Angle=lens.Direction,Clear=lens.Clear,Automatic=lens.AutoDirection,Position=lens.Focus};
        if(lens.Vignette>0||lens.OwnVignette)result=result with{Vignette=lens.Vignette};
        if(lens.Texture!=null)result=result with{Texture=lens.Texture};
        return result;
    }
    internal static Optics Blend(Optics a,Optics b,double t)
    {
        if(t<=0||a==b)return a;
        if(t>=1)return b;
        double Mix(double f,double g)=>f+(g-f)*t;
        return new(Mix(a.Depth,b.Depth),a.Depth<=0?b.Angle:b.Depth<=0?a.Angle:
            a.Angle+Math.IEEERemainder(b.Angle-a.Angle,180)*t,
            (t<.5&&a.Depth>0||b.Depth==0?a:b).Automatic,Mix(a.Clear,b.Clear),Mix(a.Vignette,b.Vignette),
            Glass.Blend(a.Surface,b.Surface,t),false,Mix(a.Position,b.Position));
    }
    internal static bool Customized(Lens lens)=>lens.Depth>0||lens.OwnDepth||lens.OwnVignette||lens.Vignette>0||lens.Texture!=null;
    internal static Lens Reset(Lens lens)=>lens with{Depth=0,OwnDepth=false,Vignette=0,OwnVignette=false,Texture=null};
}

internal enum EffectComponent { Depth,Vignette,Texture }
internal sealed record ShotMemory(Optics? Focus=null,double? Vignette=null)
{
    internal Lens Seed(Lens l)=>l with
    {
        OwnDepth=Focus!=null,Depth=Focus?.Depth??l.Depth,Clear=Focus?.Clear??l.Clear,Focus=Focus?.Position??l.Focus,
        AutoDirection=Focus?.Automatic??l.AutoDirection,Direction=Focus?.Angle??l.Direction,
        OwnVignette=Vignette!=null,Vignette=Vignette??l.Vignette
    };
}
internal sealed partial record Movie
{
    internal ShotMemory LastEffects {get;init;}=new();
    internal Movie SetOptic(int index,Optics value,EffectComponent component)
    {
        var element=Items[index];var l=element.Lens;var memory=LastEffects;
        switch(component)
        {
            case EffectComponent.Depth:
                l=l with{OwnDepth=true,Depth=value.Depth,Clear=value.Clear,Focus=value.Position,Direction=value.Angle,
                    AutoDirection=value.Automatic};
                memory=memory with{Focus=value};break;
            case EffectComponent.Vignette:
                l=l with{OwnVignette=true,Vignette=value.Vignette};memory=memory with{Vignette=value.Vignette};break;
            case EffectComponent.Texture:l=l with{Texture=value.Surface};break;
        }
        return Set(index,element with{Lens=l}) with{LastEffects=memory};
    }
    internal Movie SpreadGlass(Glass texture)
    {
        var plan=CameraPlan.For(this);
        var pieces=Scenes.Select((s,i)=>plan.Group(i).Generated.Length==0?s:s with{Edit=s.Edit with{DisableAutomatic=true}}).ToArray();
        var all=Items.Concat(Enumerable.Range(0,Scenes.Length).SelectMany(plan.AtScene));
        return this with{Scenes=pieces,Items=all.Select(e=>!e.IsLens?e:e with{Lens=e.Lens with{Texture=texture}}).ToArray()};
    }
}
