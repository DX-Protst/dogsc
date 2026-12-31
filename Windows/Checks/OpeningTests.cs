using System.IO;
using SkiaSharp;
using static DogSC.Windows.Fixtures;

namespace DogSC.Windows;
internal static class OpeningTests
{
    internal static async Task RunAsync(string root,string preview)
    {
        var tools=MediaTools.Find();
        string video=Path.Combine(root,"first.mp4");
        await FF("-f","lavfi","-i","testsrc2=size=640x360:d=2:rate=30","-c:v","libx264",video);
        var clip=await tools.ProbeAsync(video);
        var baseFilm=Movie.From(new(clip,[new(.49,.73,.25)]));
        baseFilm=baseFilm with{View=Looks.Default() with{CaptionSize=.057,Zoom=1,ClickRings=false,CaptionColor="FF009A"}};
        baseFilm=baseFilm.WithSubtitles([new(.06,1.5,"字幕保持原位")]);
        var first=baseFilm.Scenes[0];
        var focus=FrameComposer.FocusAtStart(baseFilm,640,360);
        Check(focus.X is >400 and <460&&focus.Y is >90 and <142,"retained click");
        Check(FrameComposer.FocusAtStart(baseFilm.Split(.32),640,360)==new SKPoint(320,180),"first clip limit");
        Movie Look(OpeningKind style,string title="从零开始")=>baseFilm with{View=baseFilm.View with
            {Opening=Opening.Default with {Kind=style,Enabled=true,Title=title}}};
        Task<byte[]> Frame(Movie movie,double t,int w=640,int h=360)=>tools.ExactAsync(movie,movie.Locate(t),w,h,default);
        void Save(string key,byte[] data,int w=640,int h=360)
        {
            using var frame=new PixelFrame(w,h);
            data.CopyTo(frame.Bytes,0);using var image=frame.Image();
            using var encoded=image.Encode(SKEncodedImageFormat.Png,100);
            File.WriteAllBytes(Path.Combine(preview,"intro-"+key+".png"),encoded.ToArray());
        }
        var headline=Look(OpeningKind.Headline);
        var start=await Frame(headline,.42);
        var plain=await Frame(baseFilm,.42);
        var triptych=await Frame(Look(OpeningKind.Triptych),.42);
        var focusImage=await Frame(Look(OpeningKind.Spotlight),.42);
        var empty=await Frame(Look(OpeningKind.Headline,"  "),.42);
        Check(empty.SequenceEqual(focusImage)&&!focusImage.SequenceEqual(plain),"blank uses spotlight");
        Check((await Frame(headline,1.6)).SequenceEqual(await Frame(baseFilm,1.6)),"exit is clean");
        int White(byte[] bytes,int x,int y)
        {
            int offset=4*(y*640+x);
            return Math.Min(bytes[offset],Math.Min(bytes[offset+1],bytes[offset+2]));
        }
        int letters=0,blue=0,pink=0;
        for(int x=0;x<640;x++)for(int y=0;y<360;y++)
        {
            int i=4*(y*640+x);
            if(y is >95 and <215&&White(start,x,y)>244)letters++;
            if(y is >190 and <245&&start[i]>240&&start[i+1] is >110 and <155&&start[i+2]<40)blue++;
            if(y>280&&start[i+2]>250&&start[i+1]<6&&start[i] is >147 and <163&&
                plain[i+2]>250&&plain[i+1]<6&&plain[i] is >147 and <163)pink++;
        }
        Check(letters>750&&blue>300&&pink>35,$"type {letters}, accent {blue} and reading size {pink}");
        static bool Seam(byte[] data,int w,int h,bool vertical)
        {
            int n=vertical?w:h,cross=vertical?h:w;
            return Enumerable.Range((int)(n*.15),(int)(n*.18)).Any(x=>
                Enumerable.Range(0,cross).Count(y=>
                {
                    int i=4*(vertical?y*w+x:x*w+y);
                    return data[i]==28&&data[i+1]==15&&data[i+2]==10;
                })>.75*cross);
        }
        var portrait=await Frame(Look(OpeningKind.Triptych),.1,360,640);
        Check(Seam(triptych,640,360,true)&&Seam(portrait,360,640,false),"columns in landscape, rows in portrait");
        Save("portrait",portrait,360,640);Save("triple",triptych);Save("type",start);Save("spot",focusImage);
        string project=Path.Combine(root,"开场.dogscwin");
        await ProjectFile.SaveAsync(headline,project);
        var editor=await UiChecks.OpenEditor();await editor.LoadVideoAsync(project);
        editor.Seek(1.62);editor.Inspect(Pane.Opening);
        await Task.Delay(730);
        UiChecks.SaveLayout(editor.Details,Path.Combine(preview,"intro-panel.png"),2);
        Check(editor.Document!.View.Opening==headline.View.Opening,"opening roundtrip");editor.Close();
        string output=Path.Combine(root,"intro.mp4");
        await tools.RenderAsync(headline,new(),output,null,default);
        var data=await FF("-i",output,"-an","-vf","select=eq(n\\,12)","-fps_mode","passthrough","-pix_fmt","bgra","-f","rawvideo","pipe:1");
        var expected=await Frame(headline,.4);
        Check(data.Length==expected.Length&&data.Zip(expected,(a,b)=>Math.Abs(a-b)).Average()<6,"export matches exact preview");
        Console.WriteLine("PASS opening focus and fallback, landscape/portrait triptych, headline, subtitle position and decoded video compared to preview");
    }
}
