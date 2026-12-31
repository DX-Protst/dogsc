using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using static DogSC.Windows.UiChecks;
using static DogSC.Windows.Fixtures;

namespace DogSC.Windows;

internal static class AudioLevelTests
{
    internal static async Task Run(string root,string? preview=null)
    {
        await VoicePackets(root);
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
        await Controls(silent,mix,preview);
        Console.WriteLine($"PASS loudness {profile.Lufs:F2} → {boosted.meter.Lufs:F2} LUFS, programme {mastered.meter.Lufs:F2}, selection {section.meter.Lufs:F2}, ratio {ratio:F2}, duck {Relative(1.88):P1}");
    }
    private static async Task VoicePackets(string root)
    {
        var trace=new NarrationMeter(6);
        var path=Path.Combine(root,"voice-preroll.wav");
        Check(!await trace.NeedsRetry(default),"no packets must not trigger microphone reset");
        using(var writer=new PcmTimeline(path,48000,1,16,false,true,trace))
        {
            var packet=new short[4800];
            void Send(double time,bool silent)=>writer.Push(MemoryMarshal.AsBytes(packet.AsSpan()),time,silent);
            Send(0,true);Send(.1,false);
            Check(!trace.SilentPreroll,"initial silent buffer");
            Send(.2,true);
            Check(await trace.NeedsRetry(default),"silent preroll reconnect");
            packet[2]=1;packet[4799]=short.MinValue;
            Send(.3,false);
            Check(!await trace.NeedsRetry(default)&&Math.Abs(trace.LastSignal-.4)<1e-5,"one quiet sample cancels retry");
            Array.Clear(packet);Send(.4,true);
            packet[0]=23;Send(2.2,false);
        }
        var values=trace.Read(.3,2.3);
        Check(values.Length==200&&values[0]>0&&values[9]==1&&values[190]>0&&values[135]==0,"time-indexed microphone waveform");
        Check(NarrationMeter.HasSignal(path,.3,.05,default)&&NarrationMeter.HasSignal(path,2.2,.09,default)
            &&!NarrationMeter.HasSignal(path,.4,1.8,default),"exclude signal before/after retained take");
        trace.Append([],48000L*999,5,48000);
        Check(trace.LastSignal<3&&trace.Read(5.5,999).Length==50,"reject invalid mic clock");
        Console.WriteLine("PASS 100 Hz voice peaks, zero-packet retry, silence and retained-range check");
    }
    private static async Task Controls(string silent,Movie film,string? preview)
    {
        var editor=await OpenEditor();
        await editor.LoadVideoAsync(silent);
        editor.Apply(film with{Sound=new(){Fx=new(Motion:true,Click:true,Typing:true)}},1.94,"");
        editor.Inspect(Pane.Sound);
        await Task.Delay(170);
        if(preview!=null)SaveLayout(editor.Details,Path.Combine(preview,"sound-controls.png"),2);
        // Synthetic Click does not toggle a WPF checkbox. Change the value explicitly.
        var master=Named<CheckBox>(editor.Details,"统一导出响度");master.IsChecked=true;Click(master);
        Check(editor.Document!.Sound.MatchLoudness&&!editor.Document.Sound.Adaptive,"independent export loudness switch");
        var choice=Named<Button>(editor.Details,"打字声音色");
        Click(choice);
        var menu=editor.OwnedWindows.OfType<FlyCard>().Single(w=>w.IsVisible);
        await Task.Delay(170);
        var waves=Children<EffectWave>(menu).ToArray();
        Check(waves.Length==4&&waves.All(w=>w.Peaks.Max()>.01)&&!waves[0].Peaks.SequenceEqual(waves[1].Peaks),"real feedback peaks");
        var play=Named<Button>(menu,"试听复古打字机");
        var row=(Border)((DockPanel)play.Parent).Parent;
        void Hover(bool start)=>row.RaiseEvent(new MouseEventArgs(Mouse.PrimaryDevice,0)
            {RoutedEvent=start?Mouse.MouseEnterEvent:Mouse.MouseLeaveEvent});
        Hover(true);
        await Task.Delay(75);
        Check(waves[3].Progress==0,"180ms hover delay");
        await WaitFor(()=>waves[3].Progress>.16,"hover sample");
        Check(editor.Document.Sound.Fx.KeyStyle==1&&editor.AssistantTime==1.94,"preview never picks sound or seeks");
        if(preview!=null)SaveLayout(menu,Path.Combine(preview,"sound-menu.png"),2);
        Hover(false);
        Check(waves[3].Progress==0,"stop feedback on mouse leave");
        Click(play);
        await WaitFor(()=>waves[3].Progress>0,"replay");
        editor.Seek(1.66);
        Check(waves[3].Progress==0,"cancel on seek");
        Click(Named<Button>(menu,"复古打字机"));
        Check(!menu.IsVisible&&editor.Document.Sound.Fx.KeyStyle==3&&editor.AssistantTime==1.66,"pick by name");
        editor.Close();
        Console.WriteLine("PASS independent loudness switch, PCM peaks, hover, replay, cancellation, timbre and playhead");
    }
}
