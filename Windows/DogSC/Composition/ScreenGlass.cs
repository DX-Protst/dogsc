using SkiaSharp;

namespace DogSC.Windows;

/// SkSL port of DogSC MediaEngine/ScreenOpticsRenderer.swift. The shader input is
/// the transparent screen layer with its shell and pointer, before other artwork.
internal static class ScreenGlass
{
    private const string Prelude="""
        uniform shader layer;
        uniform float2 size;
        uniform float2 focus;
        uniform float2 origin;
        uniform float2 axisX;
        uniform float2 pad;
        uniform float power;
        uniform float time;
        uniform float magnification;
        uniform float scanlines;

        float3 readColor(float2 point, float3 baseColor) {
            float4 rgba = layer.eval(point + pad);
            return mix(baseColor, rgba.rgb / max(rgba.a, 0.0001), smoothstep(0.35, 0.98, rgba.a));
        }
        float noiseAt(float2 p) {
            float3 q = fract(p.xyx * float3(0.1031,0.1030,0.0973));
            q += dot(q, q.yzx + 33.33);
            return fract((q.x + q.y) * q.z);
        }
        half4 main(float2 coord) {
            float2 pos = coord;
            @warp
            float4 orig = layer.eval(pos + pad);
            float3 base = orig.rgb / max(orig.a, 0.0001);
            float3 rgb = base;
            float unit = min(size.x, size.y);
            float2 axisY = float2(-axisX.y,axisX.x);
            float2 uv = pos / size;
            float2 p = uv * 2.0 - 1.0;
            float a = power * smoothstep(0.35, 0.98, orig.a);
            @look
            return half4(clamp(rgb, float3(0), float3(1)) * orig.a, orig.a);
        }
        """;
    private const string Tube="""
        float2 radial = coord * 2.0 / size - 1.0;
        pos += (coord - 0.5 * size) * (0.0575 * power * (dot(radial,radial) - 1.0));
        """;
    private static string Body(Texture texture)=>texture switch
    {
        Texture.Crt=>"""
            float r = dot(p,p);
            float lineY = dot(pos - origin,axisY);
            float lines = cos(lineY * 6.283185 / (max(3.2, unit / 284.0) * magnification));
            float sweep = fract(1.0 - uv.y - time * 0.18);
            float scan = exp(-90.0 * (sweep - 0.5) * (sweep - 0.5));
            float shade = 1.0 - a * (0.24 * scanlines * (1.0 + lines) + 0.23 * r - 0.055 * scan);
            rgb = base * float3(1.0 - 0.07*a, 1.0, 1.0 - 0.04*a) * shade;
            """,
        Texture.Vhs=>"""
            float y = -dot(pos-origin,axisY)/unit;
            float phase = fract(y * 0.46 + time * 0.19 + 0.5) - 0.5;
            float tracking = exp(-phase*phase*1600.0);
            float drift = sin(time*2.7 + y*5.0) + 0.35*sin(time*4.4 - y*13.0);
            float offset = a * unit * (0.00065*drift + 0.0032*tracking);
            float2 tape = pos + axisX*offset;
            float2 lag = axisX * unit * a * (0.0018 + tracking*0.0009);
            float3 sampleY = readColor(tape,base);
            float3 weights = float3(0.299,0.587,0.114);
            float luma = dot(sampleY,weights);
            float3 soft = 0.6*readColor(tape-lag,base) + 0.4*readColor(tape+lag,base);
            float3 chroma = mix(sampleY,soft,0.74*a);
            float clock = time*18.0;
            float tick = mod(floor(clock),79.0);
            float2 grain = floor(uv*float2(740.0,420.0));
            float snow = mix(noiseAt(grain+tick),noiseAt(grain+mod(tick+1.0,79.0)),
                             smoothstep(0.0,1.0,fract(clock))) - 0.5;
            float bias = 0.022 + 0.012*tracking + snow*(0.015+0.035*tracking);
            rgb = float3(luma*(1.0-0.17*a)+a*bias) + (chroma-dot(chroma,weights))*(1.0-0.24*a);
            rgb *= float3(1.0-0.035*a,1.0,1.0+0.028*a);
            """,
        Texture.Fisheye=>"""
            float2 delta = pos - focus;
            float radius = length(delta) / (0.72 * unit);
            float bulge = max(0.0, 1.0 - radius * radius);
            rgb = readColor( pos - delta * (0.58 * a * bulge * bulge), base);
            """,
        Texture.Film=>"""
            float tick = floor(time * 24.0);
            float2 grainUV = pos / max(unit / 810.0, 1.0) + float2(17.0,31.0)*mod(tick, 97.0);
            float grain = noiseAt(floor(grainUV)) - 0.5;
            float luma = dot(base, float3(0.2126,0.7152,0.0722));
            float3 stock = mix(float3(luma), base, 0.84) * float3(1.02,0.96,0.84);
            stock += float3(0.018,0.022,0.029) * max(0.0,1.0-luma);
            stock += grain * (0.017 + 0.13*sqrt(max(0.0,luma))) + (noiseAt(float2(tick, 1.0))-0.5)*0.012;
            rgb = mix(base,stock,a);
            """,
        Texture.Macro=>"""
            float pitch = max(6.0,unit/155.0) * magnification;
            float2 delta = pos - origin;
            float2 cell = float2(dot(delta,axisX),dot(delta,axisY)) / pitch;
            float2 f = fract(cell + 0.5);
            float2 center = pos + ((0.5 - f.x)*axisX + (0.5 - f.y)*axisY) * pitch;
            float3 sub = abs(f.x - float3(0.16667,0.5,0.83333))*6.0;
            float vertical = abs(f.y-0.5)*2.0;
            float3 emitters = 1.0-smoothstep(float3(0.57),float3(1.13),
                                         sqrt(sub*sub + 0.8*pow(vertical,6.0)));
            float amount = a * smoothstep(0.13,0.53,length(pos-focus)/unit);
            float3 cellColor = mix(base,readColor(center,base),0.44);
            rgb = mix(base,cellColor*(0.50+1.12*emitters)*(1.0-0.36*smoothstep(0.75,1.0,vertical)),amount);
            """,
        Texture.Prism=>"""
            float2 delta = (pos-focus)/unit;
            float radius = length(p);
            float edge = smoothstep(0.55,1.32,radius) * smoothstep(0.17,0.44,length(delta));
            float2 axis = 0.894427*axisX + 0.447214*axisY;
            float side = dot(p,axis);
            float amount = a * edge;
            float2 normal = (p+0.35*axis*side)/max(radius,0.01);
            float2 glass = pos - normal*(amount*0.012*unit);
            float2 dispersion = normal*(amount*0.0032*unit);
            rgb = readColor(glass,base);
            rgb.r = readColor(glass + dispersion,base).r;
            rgb.b = readColor(glass - dispersion,base).b;
            float bevel = 0.5+0.5*cos(7.0*side+1.6);
            float3 tint = 0.5 + 0.5*cos(5.0*side+float3(0.0,2.094,4.189));
            rgb = mix(rgb,0.06+0.85*tint,amount*(0.10+0.22*bevel));
            """,
        _=>""
    };
    private static readonly Lazy<SKRuntimeEffect>[] Effects=Enum.GetValues<Texture>().Select(t=>new Lazy<SKRuntimeEffect>(()=>
    {
        var code=Prelude.Replace("@warp",t==Texture.Crt?Tube:"").Replace("@look",Body(t));
        return SKRuntimeEffect.CreateShader(code,out var error)??throw new InvalidDataException($"镜头质感 {t} 无法加载。{error}");
    })).ToArray();
    internal static SKPoint TubePoint(SKPoint pt,float width,float height,float power)
    {
        float x=pt.X-width/2,y=pt.Y-height/2;
        float u=2*x/width,v=2*y/height,k=.0575f*power,r=k*(u*u+v*v),scale=1;
        for(int i=0;i<4;i++)
        {
            float q=r*scale*scale;
            scale-=((1-k+q)*scale-1)/(1-k+3*q);
        }
        return new(width/2+x*scale,height/2+y*scale);
    }
    internal static void Render(SKCanvas canvas,SKImage image,int w,int h,Glass glass,SKPoint focus,
        SKPoint start,SKPoint axis,double time,float magnification,int px=0,int py=0)
    {
        if(glass.Style==Texture.None||glass.Power<=0){canvas.DrawImage(image,-px,-py);return;}
        var effect=Effects[(int)glass.Style].Value;
        using var source=image.ToShader(SKShaderTileMode.Decal,SKShaderTileMode.Decal,PointerArt.Smooth);
        using var children=new SKRuntimeEffectChildren(effect){{"layer",source}};
        using var values=new SKRuntimeEffectUniforms(effect)
        {
            ["size"]=new SKSize(w,h),["focus"]=focus,["origin"]=start,["axisX"]=axis,["pad"]=new SKPoint(px,py),
            ["power"]=(float)glass.Power,["time"]=(float)time,["magnification"]=Math.Clamp(magnification,.25f,6f),
            ["scanlines"]=(float)glass.Lines
        };
        using var shader=effect.ToShader(values,children);
        using var paint=new SKPaint{Shader=shader};
        canvas.DrawRect(0,0,w,h,paint);
    }
}
