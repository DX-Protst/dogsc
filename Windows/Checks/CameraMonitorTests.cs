using System.IO;
using System.Drawing;
using System.Windows;
using Forms=System.Windows.Forms;
using static DogSC.Windows.Fixtures;

namespace DogSC.Windows;

internal static class CameraMonitorTests
{
    internal static async Task Run(string dir,string output)
    {
        var request=new CaptureRequest(new(default,Camera:"HDMI"),60,false,EncoderKind.Software,
            CameraName:"USB",DeviceAudio:true,PipHeight:720);
        Check(request.CameraInput is {Camera:"USB",CameraHeight:720}&&
            (request with{CameraName="HDMI"}).CameraInput==null,"device recording must preserve a second camera");
        string[] source=["-f","lavfi","-i","color=red:s=400x300:d=0.26,drawbox=color=blue:x=0:y=150:w=400:h=150:t=fill"];
        var test=await FF([..source,..CameraTap.Output(.43)]);
        var tap=new CameraTap();
        await tap.DrainAsync(new MemoryStream(test));
        var frame=tap.Newest()!;
        Check(frame.PixelWidth==512&&frame.PixelHeight==384,"4:3 camera preview");
        byte[] pixel=new byte[4];
        int ColorAt(int y,int channel)
        {
            frame.CopyPixels(new Int32Rect(240,y,1,1),pixel,4,0);
            return pixel[channel];
        }
        Check(ColorAt(30,2)>220&&ColorAt(310,0)>220,"preview top/bottom, BGRA");
        var bubble=new CameraBubble{Left=-20000,Top=-20000};
        bubble.Show();
        foreach(var shape in Enum.GetValues<CameraShape>())
        {
            bubble.Prepare(shape,true,"测试输入",()=>tap);
            Check(Math.Abs(bubble.Radius-(shape==CameraShape.Circle?120:shape==CameraShape.RoundedSquare?42:28))<.01,
                "corner radius");
            Check(bubble.Aperture==(shape==CameraShape.SourceAspect?new System.Windows.Size(288,216):new(240,240)),"preview shape");
            string path=Path.Combine(output,"camera-"+shape+".png");
            UiChecks.SaveLayout(bubble,path);
            var image=new System.Windows.Media.Imaging.BitmapImage(new Uri(Path.GetFullPath(path)));
            image.CopyPixels(new Int32Rect(45,92,1,1),pixel,4,0);
            Check(pixel[2]>220&&pixel[0]<32,"mirror crop must fill aperture "+shape);
        }
        bubble.Close();
        var tools=MediaTools.Find();
        using var win=new Forms.Form{ClientSize=new System.Drawing.Size(640,360),Text="DogSC • synthetic colors",
            BackColor=Color.DarkBlue,ShowInTaskbar=false,FormBorderStyle=Forms.FormBorderStyle.FixedToolWindow};
        win.Show();
        string video=Path.Combine(dir,"dual output.mp4");
        var live=new CameraTap();
        await using var capture=await ScreenRecording.OpenAsync(tools.FFmpeg,video,30,
            new(default,win.Handle,Cursor:false),false,new(EncoderKind.Software,FormatKind.H264),default,live);
        for(int i=0;i<10;i++){win.BackColor=i>3?Color.OrangeRed:Color.DarkBlue;win.Refresh();await Task.Delay(90);}
        var latest=live.Newest();
        Check(latest is {PixelWidth:512,PixelHeight:288},$"live preview {latest?.PixelWidth} × {latest?.PixelHeight}");
        latest!.CopyPixels(new Int32Rect(120,140,1,1),pixel,4,0);
        Check(pixel[2]>180&&pixel[0]<60,"live preview does not advance");
        await capture.StopAsync();
        win.Close();
        var saved=await tools.ProbeAsync(video);
        Check(saved is {Width:640,Height:360,Duration:>.7,HasAudio:false},"scaled thumbnail leaked into file");
        Console.WriteLine($"PASS camera monitor 3 shapes, RGB orientation, preview and full recording from synthetic window, {saved.Duration:0.00}s");
    }
}
