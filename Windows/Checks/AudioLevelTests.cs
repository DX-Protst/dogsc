using System.IO;
using static DogSC.Windows.Fixtures;

namespace DogSC.Windows;

internal static class AudioLevelTests
{
    internal static async Task Run(string root)
    {
        var meter=new Loudness();
        float[] silence=new float[48000*4];
        meter.Read(silence);
        Check(meter.Lufs==null&&meter.SourceGain==1&&meter.ProgrammeGain==1,"silent analysis");
        silence[2400]=silence[2401]=.95f;meter.Read(silence);
        Check(meter.Lufs==null&&meter.SourceGain==1&&meter.ProgrammeGain<.9,"isolated click gate");
        Check(Loudness.Integrated(Enumerable.Repeat(.00002,36).ToArray())==null,"noise floor");
        string At(string name)=>Path.Combine(root,name);
        var tools=MediaTools.Find();
        async Task<string> Tone(string name,string wave)
        {
            string path=At(name+".wav");
            string signal=wave+"*sin(2*PI*1000*t)";
            await FF("-f","lavfi","-i",$"aevalsrc='{signal}|{signal}':s=48000:d=4","-c:a","pcm_f32le",path);
            return path;
        }
        var quiet=await Tone("quiet","0.04");
        var varied=await Tone("varied","if(lt(t,2),0.08,0.38)");
        Check(await tools.AudioDurationAsync(varied,default)==4,"recognize RIFF even if periodic samples look like TS");
        var profile=await tools.MeasureSourceAsync(quiet,default);
        Check(profile.Lufs is >-28.2 and <-27.6&&profile.SourceGain is >3.7 and <4.1,"stereo K weighting");
        string silent=At("level-preview.mp4");
        await FF("-f","lavfi","-i","color=black:r=30:d=4:s=192x108","-c:v","libx264",silent);
        var clip=await tools.ProbeAsync(silent);
        var audio=new ExportOptions(FormatKind.Audio);
        async Task<(float[] pcm,Loudness meter)> Render(Movie film,string name,ExportScope? scope=null)
        {
            var target=At(name+".m4a");
            await tools.RenderAsync(film,audio,target,null,default,scope:scope);
            return (await DecodeAudio(target),await tools.MeasureSourceAsync(target,default));
        }
        var adaptive=Movie.From(new(clip,[],Microphone:quiet)).Split(1.9) with{Sound=new(){Adaptive=true}};
        var boosted=await Render(adaptive,"raised");
        Check(boosted.meter.Lufs is >-16.35 and <-15.65&&Math.Abs(Level(boosted.pcm,1.87)-Level(boosted.pcm,2.1))<.004,
            "calibrated source or cut discontinuity");
        var variedFilm=Movie.From(new(clip,[],SystemAudio:varied)).Split(2) with{Sound=new(){Adaptive=true}};
        var selection=await Render(variedFilm,"unchanged-source",new(0,0));
        Check(selection.meter.Lufs is >-22.25 and <-21.6,"source measurement follows original, not selection");
        var programme=variedFilm with{Sound=new(){Adaptive=true,MatchLoudness=true}};
        var mastered=await Render(programme,"entire-mix");
        var section=await Render(programme,"just-first-half",new(0,0));
        double ratio=Level(mastered.pcm,2.65)/Level(mastered.pcm,1.08);
        Check(mastered.meter.Lufs is >-16.4 and <-15.6&&mastered.meter.Peak<.87&&ratio is >4.5 and <5,
            $"one gain across whole selection {mastered.meter.Lufs} / {ratio}");
        Check(section.meter.Lufs is >-16.35 and <-15.65&&Math.Abs(section.pcm.Length/48000d-2)<.04,
            "programme gain respects selected export");
        var background=new Element(ElementKind.Music,0,4,UnitRect.Full){File=quiet,Audio=new(Duck:.7)};
        var muted=new Element(ElementKind.Narration,.2,.95,UnitRect.Full){File=quiet,Muted=true};
        var mix=Movie.From(new(clip,[])).Split(1.9).Add(background).Add(muted)
            .WithSubtitles([new(1.5,1.83,"甲"),new(2.02,2.5,"乙")]);
        var dips=SpeechDips.For(mix);
        Check(Math.Abs(dips.At(background,1.375)-.65)<.001&&Math.Abs(dips.At(background,1.93)-.3)<.001&&
            dips.At(background,.46)==1,"ducking shoulders / merged cues / muted voice");
        var levels=(await Render(mix,"ducked")).pcm;
        double Relative(double time)=>Level(levels,time,.04)/Level(levels,.42,.06);
        Check(Relative(1.355) is >.59 and <.71&&Relative(1.88) is >.27 and <.33&&Relative(2.26) is >.27 and <.33
            &&Relative(3.12) is >.96 and <1.04,$"rendered envelope across cut {Relative(1.355)} / {Relative(1.88)} / {Relative(2.26)}");
        var withVoice=mix.Set(1,muted with{Muted=false});
        Check(Math.Abs(SpeechDips.For(withVoice).At(background,.46)-.3)<.001,"voiceover ducking");
        var defaults=AudioStyle.Defaults(ElementKind.Music,2);
        Check(defaults.Gain==.4&&defaults.FadeIn==.5&&defaults.FadeOut==2d/3&&defaults.Duck==.7,"short music defaults");
        var copied=Attributes.Apply(background with{Audio=new(.38)},background,AttributeSet.Ducking);
        Check(copied.Audio==new AudioStyle(.38,Duck:.7),"ducking paste");
        var final=withVoice with{Sound=new(){MatchLoudness=true,Adaptive=true}};
        string project=At("master.dogscwin");
        await ProjectFile.SaveAsync(final,project);
        var loaded=await ProjectFile.OpenAsync(project,tools);
        Check(loaded.Sound==final.Sound&&loaded.Items[0].Audio.Duck==.7,"loudness controls round trip");
        var mixed=await Render(loaded,"mastered-voice");
        Check(mixed.meter.Lufs is >-16.4 and <-15.6,"master with voice calibration and ducking");
        Console.WriteLine($"PASS loudness {profile.Lufs:F2} → {boosted.meter.Lufs:F2} LUFS, programme {mastered.meter.Lufs:F2}, selection {section.meter.Lufs:F2}, ratio {ratio:F2}, duck {Relative(1.88):P1}");
    }
}
