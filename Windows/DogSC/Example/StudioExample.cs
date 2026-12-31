using SkiaSharp;

namespace DogSC.Windows;

/// <summary>A generated desktop demo, not a recording of the host. The project keeps all clicks,
/// gestures and camera moves editable. The photo is the unmodified DogSC guide asset.</summary>
internal static class StudioExample
{
    public const string Name="山野来信 · 相册演示";
    private const int Width=1536,Height=864,Rate=30;
    private const int Frames=9*Rate;
    private static readonly double[] typing=[2.55,2.70,2.91,3.19,3.35,3.54,3.93];
    private static InputTrack Input()
    {
        (double t,double x,double y)[] route=[
            (0,.421,.551),(.45,.448,.56),(1.44,.142,.816),(1.79,.142,.816),(2.32,.43,.481),
            (3.96,.437,.482),(4.54,.589,.604),(4.78,.589,.604),(5.84,.695,.58),(6.31,.694,.58),
            (7.35,.924,.112),(8.04,.924,.112),(8.88,.704,.323),(9,.704,.323)];
        List<PointerFrame> points=[];
        int r=0;
        for(int i=0;i<9*120;i++)
        {
            var t=i/120d;
            while(route[r+1].t<t)r++;
            var a=route[r];var b=route[r+1];var p=(t-a.t)/(b.t-a.t);p=p*p*(3-2*p);
            var role=t is >=1.31 and <=1.82 or >=4.4 and <=4.83 or >=7.22 and <=8.15?PointerRole.Hand:
                t is >=2.17 and <=3.95?PointerRole.IBeam:PointerRole.Arrow;
            points.Add(new(t,a.x+(b.x-a.x)*p,a.y+(b.y-a.y)*p,role,t is >=1.63 and <=1.75 or >=4.63 and <=4.76,i is 196 or 556));
        }
        return new(points.ToArray(),typing.Select(t=>new HintBeat(t,HintKind.Typing)).ToArray());
    }
    public static async Task<string> CreateAsync(string folder,MediaTools tools,CancellationToken ct)
    {
        string project=Path.Combine(folder,Name+ProjectFile.Extension),src=Path.Combine(folder,"Wander.mp4");
        if(File.Exists(project))return project;
        Directory.CreateDirectory(folder);
        if(File.Exists(src))throw new IOException("示例目录中已有 Wander.mp4，请使用新的空目录。");
        var temp=Path.Combine(folder,$"Wander-{Guid.NewGuid():N}.mp4");
        try
        {
            await MediaTools.RunAsync(tools.FFmpeg,["-hide_banner","-v","error","-nostdin","-n","-f","rawvideo",
                "-pixel_format","bgra","-video_size",$"{Width}x{Height}","-framerate","30","-i","pipe:0",
                "-an","-pix_fmt","yuv420p","-c:v","libx264","-crf","16","-preset","veryfast","-g","30","-movflags","+faststart",temp],
                _=>{},ct,feed:WriteAsync).ConfigureAwait(false);
            File.Move(temp,src);
        }
        finally{TakeFiles.TryDelete(temp);}
        var input=Input();
        var clicks=input.Pointer.Where(p=>p.Click).Select(p=>new ClickPoint(p.Time,p.X,p.Y)).ToArray();
        var source=new Footage(await tools.ProbeAsync(src).ConfigureAwait(false),clicks,Input:input);
        var view=Looks.Default() with{Background="061633",Aspect=16d/9,Decor=new(Backdrop.Fluid,"146BF5","14D4F5",-29,1,
            Radius:16,Shadow:.56,Frame:Mockup.Mac)};
        view=view with {Zoom=1.66,Pointer=view.Pointer with {Style=PointerStyle.Rounded,Size=2.5},
            Decor=view.Decor with {Frame=Mockup.Mac,Title="Wander",Toolbar=1.42,Outside=18,Inside=0,Radius=0,Shadow=.56}};
        var scene=Scene.Full(source);
        scene=scene with{Edit=scene.Edit with{DisableAutomatic=true,HintBlocks=[new(2.04,4.06,HintKind.Typing)]}};
        var film=new Movie([scene],view,new(){Fx=new(true,true,true)}){Name=Name,Output=new(FrameRate:Rate)};
        film=film.Split(1.8).Split(5.1).Split(7.2)
            .Add(new(ElementKind.Zoom,.36,4.97,UnitRect.Full){Lens=new(LensMode.Follow,1.66,.18,.765,EaseIn:.93,EaseOut:.56,Threshold:.22)})
            .Add(new(ElementKind.Tilt,5.1,8.9,UnitRect.Full){Name="3D 1",Lens=new(Amount:1.035,Pitch:7,Yaw:-18,Roll:-3,
                Direction:-24,Depth:.44,Clear:.6,Vignette:.18,Perspective:.98,EaseIn:1.2,EaseOut:1.12)});
        await ProjectFile.SaveAsync(film,project,ct,false).ConfigureAwait(false);
        return project;
    }
    private static async Task WriteAsync(Stream pipe,CancellationToken ct)
    {
        using var data=typeof(StudioExample).Assembly.GetManifestResourceStream("DogSC.Example.Alpine")!;
        using var image=SKImage.FromEncodedData(data);
        using var frame=new PixelFrame(Width,Height);
        using var surface=frame.Surface();
        using var normal=SKTypeface.FromFamilyName("Microsoft YaHei UI",SKFontStyle.Normal);
        using var bold=SKTypeface.FromFamilyName("Microsoft YaHei UI",SKFontStyle.Bold);
        using var paint=new SKPaint{IsAntialias=true};
        var c=surface.Canvas;
        var white=SKColors.White;
        var blue=new SKColor(0xff235cbf);
        var ink=new SKColor(0xff142334);
        void Text(string value,float x,float y,float size,SKColor color,bool strong=false)
        {
            using var f=new SKFont(strong?bold:normal,size){Subpixel=true,Edging=SKFontEdging.Antialias};
            paint.Color=color;c.DrawText(value,x,y,SKTextAlign.Left,f,paint);
        }
        void Box(float x,float y,float width,float height,float radius,SKColor color)
        {paint.Color=color;c.DrawRoundRect(x,y,width,height,radius,radius,paint);}
        c.DrawImage(image,FrameComposer.Cover(new(0,0,Width,Height),image.Width,image.Height),new SKSamplingOptions(SKFilterMode.Linear));
        c.Save();c.Scale(Width/1600f,1);
        using(var shade=SKShader.CreateLinearGradient(new(52,790),new(866,305),
            [new SKColor(0xcc071830),new SKColor(0x00071830)],SKShaderTileMode.Clamp))
        {
            paint.Shader=shade;c.DrawRect(0,0,1600,Height,paint);paint.Shader=null;
        }
        using(var mountain=new SKPath())
        {
            mountain.MoveTo(80,98);mountain.LineTo(97,72);mountain.LineTo(115,98);mountain.Close();
            mountain.MoveTo(101,98);mountain.LineTo(124,63);mountain.LineTo(148,98);mountain.Close();
            paint.Color=white;c.DrawPath(mountain,paint);
        }
        Text("Wander",156,98,39,white,true);
        Box(1442,55,72,72,36,new SKColor(0x4c091326));
        using(var arrows=new SKPaint{Color=white,StrokeWidth=3,StrokeCap=SKStrokeCap.Round,IsAntialias=true})
        {
            foreach(int sign in new[]{-1,1})
            {
                float x=1478+sign*14,y=91+sign*14;
                c.DrawLine(x,y,1478+sign*3,91+sign*3,arrows);
                c.DrawLine(x,y,x-sign*11,y,arrows);c.DrawLine(x,y,x,y-sign*11,arrows);
            }
        }
        Text("F I E L D    N O T E S        /       0 1",94,494,19,new SKColor(0xffdbe6f9),true);
        Text("山野来信",90,606,84,white,true);
        c.Restore();
        using var baseFrame=surface.Snapshot();
        const string album="Alpine Walk";
        for(int i=0;i<Frames;i++)
        {
            ct.ThrowIfCancellationRequested();
            double t=(double)i/Rate;
            c.DrawImage(baseFrame,0,0);
            c.Save();c.Scale(Width/1600f,1);
            bool saved=t>=4.88;
            bool press=t is >=1.63 and <1.75;
            Box(94,670,222,70,35,press?new SKColor(0xffbccff2):white);
            using(var flag=new SKPath())
            using(var stroke=new SKPaint{Color=saved?blue:ink,Style=saved?SKPaintStyle.Fill:SKPaintStyle.Stroke,StrokeWidth=2.5f,IsAntialias=true})
            {
                flag.MoveTo(127,693);flag.LineTo(146,693);flag.LineTo(146,718);flag.LineTo(136,711);flag.LineTo(127,718);flag.Close();
                c.DrawPath(flag,stroke);
            }
            Text(saved?"已收藏":"收藏到相册",162,714,24,saved?blue:ink,true);
            if(t>=1.79&&t<5.08)
            {
                float open=(float)Math.Clamp(Math.Min((t-1.79)/.21,(5.08-t)/.2),0,1);
                c.Save();c.Scale(.84f+open*.16f,.84f+open*.16f,800,432);
                Box(480,262,640,352,30,new SKColor(0x3f081e39));Box(480,250,640,350,30,white);
                Text("收藏到相册",526,324,34,ink,true);Text("相册名称",526,373,21,new SKColor(0xff637386));
                Box(525,392,550,66,12,blue);Box(528,395,544,60,9,white);
                int n=typing.Count(x=>x<=t);
                var text=album[..new[]{0,1,2,4,5,6,9,11}[n]];
                Text(text,550,436,29,ink);
                if(t<4&&i%22<15)
                {
                    using var f=new SKFont(normal,29);
                    Box(552+f.MeasureText(text),407,3,36,1,blue);
                }
                Text("取消",783,543,24,new SKColor(0xff61728b));
                Box(884,498,191,65,13,t>4.63?new SKColor(0xff134597):blue);
                Text("保存",957,541,25,white,true);c.Restore();
            }
            if(t>=5.1&&t<7.19)
            {
                Box(594,378,412,106,24,new SKColor(0xeeffffff));
                Box(634,405,51,51,26,blue);
                using var pen=new SKPaint{Color=white,StrokeWidth=4,StrokeCap=SKStrokeCap.Round,IsAntialias=true};
                c.DrawLine(648,431,658,441,pen);c.DrawLine(658,441,672,420,pen);
                Text("已收藏到 Alpine Walk",705,441,26,ink,true);
            }
            c.Restore();c.Flush();
            await pipe.WriteAsync(frame.Bytes,ct).ConfigureAwait(false);
        }
    }
}

public partial class MainWindow
{
    internal async void OpenExample()
    {
        if(!Idle||!await ConfirmReplaceAsync())return;
        var dir=Path.Combine(folder,"示例",StudioExample.Name);
        var project=Path.Combine(dir,StudioExample.Name+ProjectFile.Extension);
        if(!File.Exists(project)&&Directory.Exists(dir))dir=Path.Combine(folder,"示例",StudioExample.Name+" "+DateTime.Now.ToString("yyyyMMdd-HHmmss"));
        home?.Opening(true);
        try
        {
            await WorkAsync("正在准备示例项目",async ct=>
            {
                string file=await StudioExample.CreateAsync(dir,Tools,ct);
                var film=await ProjectFile.OpenAsync(file,Tools,ct);
                LoadMovie(film,file);
                Seek(.17);
            });
        }
        finally{home?.Opening(false);}
    }
}
