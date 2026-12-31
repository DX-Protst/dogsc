using System.Buffers.Binary;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using NAudio.Wave;

namespace DogSC.Windows;

/// <summary>Actual sample peaks. Very short transients survive reduction to one line per 3 DIPs.</summary>
internal sealed class EffectWave : FrameworkElement
{
    internal readonly float[] Peaks;
    internal readonly double Duration;
    private double progress;
    internal double Progress
    {
        get=>progress;
        set{progress=Math.Clamp(value,0,1);InvalidateVisual();}
    }
    internal EffectWave(string path)
    {
        using var reader=new WaveFileReader(path);
        Duration=reader.TotalTime.TotalSeconds;
        if(reader.WaveFormat.BitsPerSample!=16||reader.WaveFormat.Channels!=2||reader.Length>Feedback.Rate*12)
            throw new InvalidDataException("试听音频格式不正确。");
        Width=112;Height=24;
        Peaks=new float[224];
        var pcm=new byte[reader.Length];
        reader.ReadExactly(pcm);
        for(int i=0;i<pcm.Length;i+=2)
        {
            int index=i*Peaks.Length/pcm.Length;
            Peaks[index]=Math.Max(Peaks[index],Math.Abs(BinaryPrimitives.ReadInt16LittleEndian(pcm.AsSpan(i))/32768f));
        }
    }

    protected override void OnRender(DrawingContext canvas)
    {
        var rest=new Pen(Sky.Ink("Mark"),1.8){StartLineCap=PenLineCap.Round,EndLineCap=PenLineCap.Round};
        var active=new Pen(Sky.Ink("Accent"),1.8){StartLineCap=PenLineCap.Round,EndLineCap=PenLineCap.Round};
        int columns=Math.Max(1,(int)(ActualWidth/3));
        double max=Math.Max(.01,Peaks.Max()),middle=ActualHeight*.5;
        for(int k=0;k<columns;k++)
        {
            double peak=0;
            for(int j=k*Peaks.Length/columns;j<(k+1)*Peaks.Length/columns;j++)peak=Math.Max(peak,Peaks[j]);
            double height=Math.Max(.3,Math.Sqrt(peak/max)*middle*.88);
            double fraction=(k+.5)/columns,x=ActualWidth*fraction;
            canvas.DrawLine(fraction<=progress?active:rest,new(x,middle-height),new(x,middle+height));
        }
    }
}

public partial class MainWindow
{
    private readonly MediaPlayer effectPlayer=new();
    private readonly Dictionary<(int,int),string> effectFiles=[];
    private CancellationTokenSource? effectSession;
    private double effectLevel;
    private EffectWave? effectWave;
    private static readonly string[][] timbres=[["原版运镜","低频推进"],["静音微动","清脆微动","触控板"],
        ["毛毡键盘","胡桃木","轻薄键盘","复古打字机"]];

    private string EffectFile(int channel,int style)
    {
        if(effectFiles.TryGetValue((channel,style),out var path)&&File.Exists(path))return path;
        previewFolder??=Directory.CreateTempSubdirectory("dogsc-preview-");
        path=Path.Combine(previewFolder.FullName,$"effect-{channel}-{style}.wav");
        Feedback.Demo(channel,style,1,path);
        return effectFiles[(channel,style)]=path;
    }

    private void StopEffect()
    {
        if(effectSession==null)return;
        effectSession.Cancel();effectSession=null;
        if(effectWave!=null)effectWave.Progress=0;
        effectWave=null;
        if(Interactive)effectPlayer.Close();
    }

    private async void SampleEffect(int channel,int style,EffectWave? wave=null,bool hover=false)
    {
        StopEffect();
        if(movie==null||style<0||voiceBusy||hover&&playing)return;
        using var session=CancellationTokenSource.CreateLinkedTokenSource(lifetime.Token);
        effectSession=session;
        effectWave=wave;
        try
        {
            if(hover)await Task.Delay(180,session.Token);
            if(session.IsCancellationRequested||movie==null||voiceBusy||hover&&playing)return;
            var fx=movie.Sound.Fx;
            effectLevel=channel switch{0=>fx.MoveLevel,1=>fx.ClickLevel,_=>fx.KeyLevel};
            var path=EffectFile(channel,style);
            if(Interactive)
            {
                effectPlayer.Volume=listenVolume*effectLevel;
                effectPlayer.Open(new Uri(path));
                effectPlayer.Play();
            }
            double duration=wave?.Duration??(channel==0?2:1);
            double start=MediaClock.Now;
            while(MediaClock.Now-start<duration+1)
            {
                await Task.Delay(16,session.Token);
                if(session.IsCancellationRequested)return;
                double elapsed=Interactive?effectPlayer.Position.TotalSeconds:MediaClock.Now-start;
                if(wave!=null)wave.Progress=elapsed/duration;
                if(elapsed>=duration-.015)break;
            }
        }
        catch(OperationCanceledException){}
        catch(Exception ex){Notify("无法试听音效。"+ex.Message);}
        finally{if(effectSession==session)StopEffect();}
    }

    internal FlyCard EffectMenu(FrameworkElement anchor,int channel,int selected,Action<int> change)
    {
        StopEffect();
        var panel=MenuAt(anchor,278);
        panel.ContentInset=new(8);
        panel.Closed+=(_,_)=>StopEffect();
        panel.Page("",stack=>
        {
            for(int i=0;i<timbres[channel].Length;i++)
            {
                int style=i;
                string title=timbres[channel][style];
                var wave=new EffectWave(EffectFile(channel,style));
                var play=Sky.Icon("play","试听"+title,()=>SampleEffect(channel,style,wave),12,24).Tone("Accent").Paint("Wash");
                var pick=Sky.Button(title,()=>{panel.Close();if(style!=selected)change(style);},"Bare");
                pick.HorizontalContentAlignment=HorizontalAlignment.Stretch;
                pick.Height=38;pick.Padding=new(4,0,2,0);
                var name=Sky.Label(title,12,style==selected?"Accent":"Ink",true);
                var check=new Symbol("check",13,"Accent"){Opacity=style==selected?1:0};
                pick.Content=Sky.Pair(name,Sky.Row(wave,check.Space(6)),32);
                var controls=new DockPanel();
                controls.Children.Add(play.Space(7,0,5));controls.Children.Add(pick);
                var row=new Border{CornerRadius=new(8),Background=Brushes.Transparent,Child=controls};
                row.MouseEnter+=(_,_)=>{row.Paint("Hot");SampleEffect(channel,style,wave,true);};
                row.MouseLeave+=(_,_)=>{row.Background=Brushes.Transparent;if(effectWave==wave)StopEffect();};
                stack.Children.Add(row);
            }
        });
        return panel;
    }

    private Button EffectChoice(int channel,string title,int style,Action<int> change)
    {
        var button=Sky.Button(title+"音色",()=>{},"Bare");
        button.Click+=(_,_)=>{
            try{EffectMenu(button,channel,style,change).Present();}
            catch(Exception ex){Notify("无法打开音色菜单。"+ex.Message);}
        };
        button.Content=Sky.Row(Sky.Label(timbres[channel][style],12,"Body",true),new Symbol("chevronDown",10,"Muted").Space(6));
        return button;
    }
}
