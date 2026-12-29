using System.IO;
using System.Diagnostics;
using Drawing=System.Drawing;
using Forms=System.Windows.Forms;
using static DogSC.Windows.Fixtures;

namespace DogSC.Windows;

internal static class SoakTests
{
    internal sealed class PatternWindow : Forms.Form
    {
        protected override bool ShowWithoutActivation => true;
        public PatternWindow(int width,int height)
        {
            Text="DogSC · frame clock test";
            StartPosition=Forms.FormStartPosition.Manual;
            var desktop = Forms.SystemInformation.VirtualScreen;
            var area = Forms.Screen.PrimaryScreen!.WorkingArea;
            Location=new Drawing.Point(area.Right-64,area.Bottom-48);
            FormBorderStyle=Forms.FormBorderStyle.None;
            ClientSize=new Drawing.Size(width,height);
            ShowInTaskbar=false;
            BackColor=Drawing.Color.Navy;
        }
    }

    // An isolated color target supplies a physical clock reference every few seconds. Only its HWND
    // is captured. No desktop, camera, pointer or sound device is read by this test.
    public static async Task RunAsync(string folder,int seconds)
    {
        var tools=MediaTools.Find();
        using var window=new PatternWindow(2560,1440);
        window.Show();
        window.Refresh();
        var request=new CaptureRequest(new(new Drawing.Rectangle(Drawing.Point.Empty,window.ClientSize),
            window.Handle, Cursor:false),60,false,EncoderKind.Automatic);
        var encoder=await CaptureRun.ProbeAsync(request,tools,default);
        Console.WriteLine($"Starting {seconds}s on {encoder.Name} {window.ClientSize}");
        var files=new TakeFiles(folder,985);
        using var repaint = new Forms.Timer { Interval = 25 };
        int pulse=0;
        repaint.Tick += (_,_) => { using var g = window.CreateGraphics(); g.FillRectangle(pulse++%2==0?Drawing.Brushes.White:Drawing.Brushes.Blue,1,1,6,6); };
        repaint.Start();
        await using var recording=await CaptureRun.StartAsync(request,files,tools,encoder,default);
        var watch=Stopwatch.StartNew();
        int step=0;
        while (watch.Elapsed.TotalSeconds<seconds)
        {
            if(recording.Interrupted)throw new Exception("capture interrupted");
            if(watch.Elapsed.TotalSeconds>=.45+step*3)
            {
                window.BackColor=step%2==0?Drawing.Color.OrangeRed:Drawing.Color.Navy;
                window.Refresh();
                recording.Mark();
                step++;
                if(step%10==0)Console.WriteLine($"captured {watch.Elapsed.TotalSeconds:F1}s");
            }
            // Simulate a moving foreground control, leaving the center pixel for the color test.
            using(var graphics=window.CreateGraphics())
            {
                int x=(int)(watch.Elapsed.TotalSeconds*530)%Math.Max(1,window.ClientSize.Width-70);
                graphics.FillRectangle(Drawing.Brushes.DarkSlateBlue,0,30,window.ClientSize.Width,80);
                graphics.FillRectangle(Drawing.Brushes.White,x,38,65,64);
            }
            await Task.Delay(40);
        }
        var saved=await recording.StopAsync();
        repaint.Stop();
        window.Close();
        var clip=saved.Media.Video;
        Check(saved.Warning==null && clip.Fps==60 && clip.Width>=1920,saved.Warning??"bad capture");
        byte[] center=await FF("-i",clip.Path,"-vf","crop=12:12:14:14,scale=1:1","-pix_fmt","rgb24","-f","rawvideo","pipe:1");
        var edges=new List<double>();
        bool red=false;
        for(int i=0;i<center.Length/3;i++)
        {
            bool current=center[3*i]>150;
            if (red!=current) edges.Add(i/60d);
            red=current;
        }
        Console.WriteLine($"Recorded {clip.Width}x{clip.Height} for {clip.Duration:F3}s, read {center.Length/3} frames, {edges.Count}/{saved.Markers.Length} edges. First RGB {string.Join(",", center.Take(3))}");
        Check(edges.Count==saved.Markers.Length && edges.Count>0,"dropped transitions");
        var errors=edges.Zip(saved.Markers,(t,m)=>Math.Abs(m.Time-t)*1000).Order().ToArray();
        Console.WriteLine($"Clock error P50={errors[errors.Length/2]:F1}ms, max={errors[^1]:F1}ms");
        Check(errors[^1]<170,"timestamp drift");
        var source=saved.Media with {Clicks=saved.Markers.Select((m,i)=>new ClickPoint(m.Time,i%2==0?.1:.8,.45)).ToArray()};
        Movie film=Movie.From(source);
        if (film.Length>8)
        {
            double cut=film.Length*.5;
            film=film.Remove([new(cut-1,cut+1)]);
        }
        var build=Stopwatch.StartNew();
        var result=await tools.RenderAsync(film,new(MaxHeight:1080),Path.Combine(folder,"clock-check.mp4"),null,default);
        Console.WriteLine($"PASS real capture and 1080p60 zoom export {result.Duration:F2}s with {result.Encoder} in {build.Elapsed.TotalSeconds:F2}s");
    }
}
