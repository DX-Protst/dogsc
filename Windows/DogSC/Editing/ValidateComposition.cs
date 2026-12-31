using System.Text.RegularExpressions;

namespace DogSC.Windows;

internal static partial class ProjectFile
{
    private static bool Color(string? value)=>value is {Length:6}&&Regex.IsMatch(value,"^[0-9a-fA-F]{6}$");
    private static bool Text(string? value,int length)=>value!=null&&value.Length<=length&&!value.Contains('\0');
    private static bool Unit(double n)=>n is >=0 and <=1;
    private static bool Rect(UnitRect box)=>box.W is >=.001 and <=8&&box.H is >=.001 and <=8&&
        box.X is >=-8 and <=8&&box.Y is >=-8 and <=8;
    private static void ValidateLook(Layout view)
    {
        var d=view.Decor;var p=view.Pip;var c=view.Caption;var o=view.Opening;
        if(view.Aspect is <0 or >8 or (>0 and <.125)||view.FollowThreshold is <.08 or >.38||view.Effects is not {Valid:true}||
            d==null||p==null||o==null||c==null||
            !Enum.IsDefined(d.Kind)||!Enum.IsDefined(d.Frame)||!Enum.IsDefined(d.Fit)||!Color(d.End)||
            !Color(d.Third)||!Color(d.Edge)||Math.Abs(d.Angle)>720||!Unit(d.Intensity)||!Unit(d.Blur)||
            d.PatternSize is <4 or >500||d.Radius is <0 or >512||d.Shadow is <0 or >2||
            d.Border is <0 or >150||d.Scale is <.05 or >8||Math.Abs(d.Tilt)>360||Math.Abs(d.X)>4||
            Math.Abs(d.Y)>4||!Text(d.Url,1024)||!Text(d.Title,240)||d.Bezel is <.6 or >1.6||d.Toolbar is <.65 or >1.6||
            d.Outside is <0 or >160||d.Inside is <0 or >160||!Unit(d.BorderAlpha)||d.Orientation is <0 or >2||d.Crop is {} crop&&
            (!Rect(crop)||crop.X<0||crop.Y<0||crop.X+crop.W>1.0001||crop.Y+crop.H>1.0001))
            throw new InvalidDataException("画布、背景或裁切设置无效。");
        if(!Enum.IsDefined(p.Shape)||p.Radius is <0 or >512||p.Shadow is <0 or >2||p.Border is <0 or >80||
            !Color(p.Edge)||p.X is <-1 or >2||p.Y is <-1 or >2||p.Zoom is <1 or >8||!Unit(p.FocusX)||!Unit(p.FocusY)||
            !Unit(p.Opacity)||Math.Abs(p.Brightness)>1||!Unit(p.Beauty)||p.ScaleOnZoom is <0 or >2)
            throw new InvalidDataException("相机样式无效。");
        if(!Text(c.Family,200)||!Color(c.Fill)||!Color(c.SecondColor)||!Color(c.Outline)||!Unit(c.Margin)||
            !Unit(c.Alpha)||c.TranslationSize is <.3 or >2||c.Radius is <0 or >200||c.Width is <.1 or >1||
            c.LineHeight is <.5 or >4||c.Stroke is <0 or >50||!Enum.IsDefined(c.Alignment)||!Enum.IsDefined(c.Entrance)||
            !Text(o.Title,1024)||!Text(o.Subtitle,2048)||o.Duration is <.1 or >120||!Enum.IsDefined(o.Animation)||
            !Color(o.Color)||!Color(o.Background)||!Unit(o.Opacity)||!Enum.IsDefined(o.Kind))
            throw new InvalidDataException("字幕或开场设置无效。");
    }
    internal static void ValidateComposition(Movie movie)
    {
        ValidateOptions(movie.View,movie.Sound);
        movie.Media.Validate();
        if(movie.LastEffects.Focus is {Valid:false}||movie.LastEffects.Vignette is <0 or >1||
            movie.Items.Length>10000||movie.Library.Length>10000||movie.Tracks.Hidden==null||
            movie.Tracks.Locked==null||movie.Tracks.Hidden.Concat(movie.Tracks.Locked).Any(l=>!Enum.IsDefined(l))||
            !Text(movie.Name,512)||movie.Library.Any(a=>string.IsNullOrEmpty(a.Path)||!Text(a.Label,1024)
            ||a.Start is <0 or >86400||a.End>86400||a.End<a.Start))
            throw new InvalidDataException("工程轨道或素材库参数无效。");
        static void ValidateVideoSound(VideoSound? link)
        {
            if(link==null)return;
            if(link.Detached==Guid.Empty||link.Parts==null||link.Parts.Length>10000||
                link.Detached==null&&link.Parts.Length==0||
                link.Parts.Any(p=>p==null||string.IsNullOrWhiteSpace(p.Path)||p.Path.Length>32767||
                    p.Origin==null||!p.Origin.Valid||link.Detached is {} group&&p.Origin.Group!=group||
                    Math.Abs(p.Start)>86400*32d||p.Length<=0||p.Length>86400*2000d||p.SourceIn is <0 or >86400||
                    p.Speed is <.0625 or >16||p.Kind is not (ElementKind.Audio or ElementKind.Music or ElementKind.Narration)||
                    p.Name==null||p.Name.Length>1024||p.Audio==null||p.Audio.Gain is <0 or >4||!Unit(p.Audio.Duck)||
                    p.Audio.FadeIn is <0 or >345600||p.Audio.FadeOut is <0 or >345600||Math.Abs(p.Audio.Pan)>1))
                throw new InvalidDataException("视频关联的声音轨道无效。");
        }
        foreach(var scene in movie.Scenes)
        {
            if(scene.Edit.Channels is not {Valid:true})throw new InvalidDataException("片段音量无效。");
            ValidateVideoSound(scene.Edit.VideoSound);
            if(scene.Edit.Style!=null)ValidateOptions(scene.Edit.Style.Apply(movie.View),movie.Sound);
            foreach(var appearance in scene.Edit.Captions.Select(c=>c.Appearance).OfType<SubtitleAppearance>().Distinct())
                ValidateOptions(appearance.Apply(movie.View),movie.Sound);
        }
        foreach(var e in movie.Items.Concat(movie.Scenes.Select(s=>s.Edit.Motion).OfType<Element>()))
        {
            if(e.Origin!=null&&(!e.AudioOnly||!e.Origin.Valid)||e.VideoSound!=null&&e.Kind!=ElementKind.Video)
                throw new InvalidDataException("视频声音关联无效。");
            ValidateVideoSound(e.VideoSound);
            if(e.Kind!=ElementKind.Html&&(e.AttachedSound!=null||e.MotionGain!=null)||
                e.MotionGain is <0 or >1||e.AttachedSound!=null&&!Clip.Audio(e.AttachedSound))
                throw new InvalidDataException("动效声音或音量无效。");
            var t=e.Title;var l=e.Lens;var a=e.Audio;var f=e.Transition;
            if(e.Html==null||e.Html.Fields==null||e.Html.Nodes==null||e.Html.Fields.Length>256||e.Html.Nodes.Length>512||
                e.Html.Fields.Any(p=>p==null||!Text(p.Key,200)||!Text(p.Value,8192))||
                e.Html.Nodes.Any(p=>p==null||!Text(p.Key,512)||p.Text!=null&&!Text(p.Text,8192)||
                    p.Font!=null&&!Text(p.Font,200)||p.Color!=null&&!Color(p.Color)||p.Fill is {Length:>0}&&!Color(p.Fill)||
                    Math.Abs(p.X)>8||Math.Abs(p.Y)>8||p.Size is <.01 or >10||!Unit(p.Opacity)||Math.Abs(p.Angle)>3600))
                throw new InvalidDataException("HTML 动效编辑参数无效。");
            if(!Enum.IsDefined(e.Kind)||e.Start<-.0001||e.End<=e.Start||e.End>86400*2000d||
                e.SourceIn is <0 or >86400||e.StillAt is <0 or >86400||e.Speed is <.25 or >4||!Text(e.Name,1024)||
                !Rect(e.Bounds)||e.Framing!=null&&(e.Kind!=ElementKind.Video||!e.Framing.Valid)||
                !Color(e.Color)||Math.Abs(e.Rotation)>3600||!Unit(e.Opacity)||!Unit(e.Strength)||
                !Unit(e.Shadow)||!Unit(e.BackgroundBlur)||e.Width is <0 or >200||e.Radius is <0 or >1024||!Enum.IsDefined(e.Shape)||
                (e.AudioOnly||e.Lane==Lane.Overlay)&&string.IsNullOrWhiteSpace(e.File)||
                e.Kind==ElementKind.Image&&!Clip.Picture(e.File!)||t==null||l==null||a==null||f==null)
                throw new InvalidDataException("时间线项目位置或时长无效。");
            if(!Text(t.Text,8192)||!Text(t.Secondary,8192)||!Text(t.Family,200)||!Enum.IsDefined(t.Template)||
                !Enum.IsDefined(t.Alignment)||t.Size is <4 or >1000||Math.Abs(t.Spacing)>100||t.LineHeight is <.4 or >5||
                !Color(t.Color)||!Color(t.Accent)||!Color(t.Outline)||!Color(t.Box)||!Unit(t.Shadow)||!Unit(t.BoxOpacity)||
                t.Stroke is <0 or >60||t.Radius is <0 or >512||t.Padding is <0 or >200)
                throw new InvalidDataException("标题样式无效。");
            if(e.Effects is {Valid:false}||l.Texture is {Valid:false}||
                !Enum.IsDefined(l.Mode)||!Enum.IsDefined(l.Curve)||!Enum.IsDefined(l.Flight)||l.Amount is <.1 or >10||
                Math.Abs(l.X)>3||Math.Abs(l.Y)>3||Math.Abs(l.Pitch)>85||Math.Abs(l.Yaw)>85||
                Math.Abs(l.Roll)>360||l.Perspective is <0 or >2||!Unit(l.MotionBlur)||!Unit(l.Depth)||
                Math.Abs(l.Direction)>360||!Unit(l.Focus)||!Unit(l.Clear)||!Unit(l.Vignette)||!Unit(l.Stability)||!Unit(l.Threshold)||
                l.EaseIn is <0 or >600||l.EaseOut is <0 or >600||!Unit(l.X1)||!Unit(l.X2)||
                Math.Abs(l.Y1)>4||Math.Abs(l.Y2)>4)
                throw new InvalidDataException("运镜参数无效。");
            if(!Enum.IsDefined(f.In)||!Enum.IsDefined(f.Out)||!Enum.IsDefined(f.Curve)||
                f.Enter is <0 or >600||f.Exit is <0 or >600||a.Gain is <0 or >4||
                a.FadeIn is <0 or >86400||a.FadeOut is <0 or >86400||Math.Abs(a.Pan)>1||!Unit(a.Duck))
                throw new InvalidDataException("过渡或声音参数无效。");
        }
    }
}
