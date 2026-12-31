using System.Text.Json;

namespace DogSC.Windows;

internal static class AssistantEdits
{
    internal static string Id(char group,int index)=>group+(index+1).ToString(System.Globalization.CultureInfo.InvariantCulture);
    internal static int Find(string id,char group,int count)
    {
        if(!id.StartsWith(group)||!int.TryParse(id.AsSpan(1),out int n)||n<1||n>count)
            throw new InvalidDataException("片段已变更或不存在，请重新读取时间线。");
        return n-1;
    }
    internal static string[] Identifiers(JsonElement args)
    {
        var ids=args.List("ids").Select(v=>v.GetString()??"").Distinct().ToArray();
        if(ids.Length==0||ids.Any(id=>id.Length<2))throw new InvalidDataException("请选择片段。");
        return ids;
    }
    internal static string Color(string raw)
    {
        string value=raw.TrimStart('#');
        if(value.Length!=6||value.Any(c=>!Uri.IsHexDigit(c)))throw new InvalidDataException("请使用六位色值。");
        return value.ToUpperInvariant();
    }
    private static UnitRect Box(JsonElement a,UnitRect b)=>new(a.Number("x",b.X,-2,3),a.Number("y",b.Y,-2,3),
        a.Number("width",b.W,.001,4),a.Number("height",b.H,.001,4));
    internal static Element VideoLayout(Movie movie,Element item,JsonElement a)
    {
        double canvas=VideoFraming.Canvas(movie);
        var f=VideoFraming.Resolve(item,canvas);
        var shape=a.Text("maskShape") switch
        {
            ""=>item.Shape,"矩形"=>Shape.Frame,"圆角矩形"=>Shape.Rounded,"圆形"=>Shape.Circle,
            _=>throw new InvalidDataException("请选择矩形、圆角矩形或圆形蒙版。")
        };
        bool above=a.Text("cameraMode") switch
        {
            ""=>f.CameraAbove,"pictureInPicture"=>true,"videoInFront"=>false,
            _=>throw new InvalidDataException("请检查摄像头叠放顺序。")
        };
        return VideoFraming.Set(item,f with{Radius=a.Number("maskCornerRadius",f.Radius,0,.5),CameraAbove=above},canvas,shape);
    }
    private static UnitRect Placement(JsonElement p,Element old)
    {
        if(old.IsLens)return old.Bounds;
        if(old.Lane!=Lane.Overlay)return Box(p,old.Bounds);
        var b=old.Bounds;
        double width=p.Number("width",b.W,.001,8);
        double height=p.Number("height",Math.Min(8,b.H*width/b.W),.001,8);
        return new UnitRect(0,0,width,height).CenterAt(p.Number("x",b.CenterX,-8,8),p.Number("y",b.CenterY,-8,8));
    }
    internal static AgentChange Install(Movie movie,Element item,string label)
    {
        if(!movie.Tracks.CanEdit(item.Lane))throw new InvalidOperationException("轨道已锁定。");
        if(item.Lane==Lane.Overlay)item=item with{Layer=movie.NextArtworkLayer(item.Start,item.End)};
        return new(movie.Add(item),label,[new(item.Start,item.End)],item.Lane);
    }
    private static Lens Lens(JsonElement a,Lens old)
    {
        double time=a.Number("transition",a.Number("leadIn",old.EaseIn,0,600),0,600);
        return old with{X=a.Number("x",old.X,-3,3),Y=a.Number("y",old.Y,-3,3),
            Amount=a.Number("scale",old.Amount,.1,10),Pitch=a.Number("rotationX",old.Pitch,-85,85),
            Yaw=a.Number("rotationY",old.Yaw,-85,85),Roll=a.Number("rotationZ",old.Roll,-360,360),
            EaseIn=time,EaseOut=a.Number("easeOut",a.Field("transition").ValueKind==JsonValueKind.Undefined?old.EaseOut:time,0,600)};
    }
    private static string CaptionText(JsonElement a,string fallback="")
    {
        string[] old=fallback.Split('\n',2);
        string line=a.Text("text",old[0]).Trim();
        string second=a.Text("secondary",old.Length>1?old[1]:"").Trim();
        if(line.Length==0)throw new InvalidDataException("字幕不能为空。");
        return second.Length==0?line:line+"\n"+second;
    }
    private static AgentChange Subtitles(Movie movie,JsonElement args,bool replace)
    {
        var original=movie.Subtitles();
        var changes=args.List("cues",10000);
        var cues=replace?new Subtitle[changes.Length]:original.ToArray();
        List<SpanTime> times=[];
        for(int n=0;n<changes.Length;n++)
        {
            var arg=changes[n];
            int i=replace?n:Find(arg.Text("id"),'c',original.Length);
            if(replace)
            {
                var span=arg.Span(movie.Length);
                cues[i]=new(span.Start,span.End,CaptionText(arg));
            }
            else cues[i]=original[i] with{Text=CaptionText(arg,original[i].Text)};
            times.Add(new(cues[i].Start,cues[i].End));
        }
        return new(movie.WithSubtitles(cues),$"已更新 {changes.Length} 条字幕",times.ToArray(),Lane.Caption);
    }
    internal static AgentChange Make(Movie movie,string name,JsonElement a)
    {
        double length=movie.Length;
        var v=movie.View;
        switch(name)
        {
            case "marker_add":
                double at=a.Number("start",max:length-.000001),to=a.Number("end",at,at,length);
                return new(movie.PlaceMark(at,to-at,name:a.Text("name",max:256)),"已添加录制标记",[new(at,to)]);
            case "timeline_insert_black":
                double t=a.Number("start",max:length),duration=a.Number("duration",2,.05,86400);
                return new(movie.InsertBlank(t,duration),"已插入黑屏",[new(t,t+duration)],Lane.Picture);
            case "timeline_update":return Update(movie,a);
            case "timeline_remove":return Remove(movie,a);
            case "subtitles_set":case "subtitles_update_text":return Subtitles(movie,a,name=="subtitles_set");
            case "subtitles_style":
                var c=v.Caption;
                var style=c with{Margin=a.Number("bottomMargin",c.Margin,0,1),Alpha=a.Number("backgroundOpacity",c.Alpha,0,1),
                    Secondary=a.Flag("showsSecondary",c.Secondary)};
                return new(movie with{View=v with{CaptionSize=.052*a.Number("fontScale",v.CaptionSize/.052,.29,3.07),Caption=style}},
                    "已调整字幕样式",[new(0,length)],Lane.Caption);
            case "settings_set":
                var p=a.Field("patch");var sound=movie.Sound;
                p.Only("zoom","inset","aspect","background","radius","shadow","border","pointerVisible","pointerSize",
                    "camera","mirror","systemVolume","micVolume","clickRings","showCaptions");
                v=v with{Zoom=p.Number("zoom",v.Zoom,1,10),Inset=p.Number("inset",v.Inset,0,.25),Aspect=p.Number("aspect",v.Aspect,0,8),
                    Background=Color(p.Text("background",v.Background)),Camera=p.Flag("camera",v.Camera),Mirror=p.Flag("mirror",v.Mirror),
                    ShowCaptions=p.Flag("showCaptions",v.ShowCaptions),ClickRings=p.Flag("clickRings",v.ClickRings),
                    Pointer=v.Pointer with{Visible=p.Flag("pointerVisible",v.Pointer.Visible),Size=p.Number("pointerSize",v.Pointer.Size,.2,6)},
                    Decor=v.Decor with{Radius=p.Number("radius",v.Decor.Radius,0,512),Shadow=p.Number("shadow",v.Decor.Shadow,0,2),
                        Border=p.Number("border",v.Decor.Border,0,150)}};
                sound=sound with{SystemVolume=p.Number("systemVolume",sound.SystemVolume,0,2),MicVolume=p.Number("micVolume",sound.MicVolume,0,2),
                    Adaptive=p.Flag("adaptive",sound.Adaptive),MatchLoudness=p.Flag("matchLoudness",sound.MatchLoudness)};
                return new(movie with{View=v,Sound=sound},"已更新项目设置",[new(0,length)]);
        }
        var span=a.Span(length);
        Element Item(ElementKind kind,UnitRect box)=>new(kind,span.Start,span.End,box);
        switch(name)
        {
            case "zoom_add":case "motion3d_add":
                bool tilt=name=="motion3d_add";
                if(a.Text("target","recording")!="recording")throw new InvalidDataException("请选择屏幕运镜。");
                var lens=Lens(a,new(Amount:tilt?1.15:1.65));
                return Install(movie,Item(tilt?ElementKind.Tilt:ElementKind.Zoom,UnitRect.Full) with {Lens=lens},
                    tilt?"已添加 3D 运镜":"已添加屏幕缩放");
            case "highlight_add":
                ElementKind kind=a.Text("style","spotlight") switch
                {
                    "spotlight"=>ElementKind.Spotlight,"blur"=>ElementKind.Blur,"block"=>ElementKind.Block,
                    "box"=>ElementKind.Box,"arrow"=>ElementKind.Arrow,_=>throw new InvalidDataException("无效的高亮方式。")
                };
                return Install(movie,Item(kind,Box(a,new(.28,.3,.44,.4))) with{Strength=a.Number("dim",.65,0,1)},
                    kind==ElementKind.Blur?"已添加柔化":"已添加高亮");
            case "title_add":
                var title=new TitleStyle(Text:a.Text("text"),Secondary:a.Text("secondary"),Color:Color(a.Text("color","FFFFFF")),
                    Size:a.Number("size",66,4,1000));
                return Install(movie,Item(ElementKind.Title,Box(a,new(.15,.33,.7,.34))) with{Title=title,
                    Transition=new(Animation.Rise,Animation.Fade)},"已添加标题");
            default:throw new InvalidDataException("不支持的编辑。");
        }
    }
    internal static SpanTime Locate(Movie movie,string id)
    {
        if(id.StartsWith('s'))
        {
            int i=Find(id,'s',movie.Scenes.Length);
            double start=movie.Start(i);return new(start,start+movie.Scenes[i].Length);
        }
        if(id.StartsWith('e'))
        {
            var item=movie.Items[Find(id,'e',movie.Items.Length)];return new(item.Start,item.End);
        }
        if(id.StartsWith('c'))
        {
            var cues=movie.Subtitles();var cue=cues[Find(id,'c',cues.Length)];return new(cue.Start,cue.End);
        }
        var marks=movie.Markers().ToArray();var marker=marks[Find(id,'m',marks.Length)].Marker;
        return new(marker.Time,marker.End);
    }
    private static AgentChange Remove(Movie movie,JsonElement a)
    {
        var selected=Identifiers(a);
        var times=selected.Select(id=>Locate(movie,id)).ToArray();
        var indices=selected.Select((id,i)=>(Group:id[0],Index:int.Parse(id[1..])-1,Time:times[i])).ToArray();
        var cues=movie.Subtitles();
        var marks=movie.Markers().ToArray();
        foreach(char group in indices.Select(e=>e.Group).Distinct())
        {
            var n=indices.Where(e=>e.Group==group).Select(e=>e.Index).ToHashSet();
            movie=group switch
            {
                'c'=>movie.WithSubtitles(cues.Where((_,i)=>!n.Contains(i))),
                'e'=>movie with{Items=movie.Items.Where((_,i)=>!n.Contains(i)).ToArray()},
                'm'=>movie.RemoveMarks(n.Select(i=>marks[i].Marker.Id).ToArray()),
                _=>movie
            };
        }
        var cuts=indices.Where(e=>e.Group=='s').Select(e=>e.Time).ToArray();
        if(cuts.Length!=0)movie=movie.Remove(cuts);
        return new(movie,$"已移除 {indices.Length} 项",times);
    }
    private static AgentChange Update(Movie original,JsonElement a)
    {
        var changes=a.List("changes");
        var movie=original;List<SpanTime> times=[];
        var cues=movie.Subtitles();var marks=movie.Markers().ToArray();
        bool changedText=false;
        foreach(var entry in changes)
        {
            var id=entry.Text("id");var p=entry.Field("patch");
            var previous=Locate(original,id);
            times.Add(previous);
            switch(id[0])
            {
                case 's':
                    p.Only("speed","volume","disableAutomatic","soundVolume","muted");
                    int scene=Find(id,'s',movie.Scenes.Length);
                    var cut=movie.Scenes[scene].Edit;
                    movie=movie.Update(scene,cut with{Speed=p.Number("speed",cut.Speed,.25,4),
                        Motion=cut.Motion is {} motion?motion with{Muted=p.Flag("muted",motion.Muted),
                            MotionGain=p.Has("soundVolume")?p.Number("soundVolume",max:1):p.Has("volume")?p.Number("volume",max:1):motion.MotionGain}:null,
                        Volume=p.Number("volume",cut.Volume,0,2),DisableAutomatic=p.Flag("disableAutomatic",cut.DisableAutomatic)});
                    break;
                case 'e':
                    int i=Find(id,'e',movie.Items.Length);
                    var items=movie.Items.ToArray();var old=items[i];
                    p.Only("start","end","x","y","width","height","rotation","opacity","volume","speed","hidden","muted",
                        "radius","shadow","text","secondary","color","scale","rotationX","rotationY","rotationZ","transition","leadIn","easeOut","strength",
                        "soundVolume","fadeIn","fadeOut","ducking","maskShape","maskCornerRadius","cameraMode");
                    var from=p.Number("start",old.Start,0,movie.Length);
                    var to=p.Number("end",Math.Min(movie.Length,from+old.Length),from+.001,movie.Length+.00001);
                    items[i]=old with{Start=from,End=to,Bounds=Placement(p,old),
                        Rotation=p.Number("rotation",old.Rotation,-3600,3600),Opacity=p.Number("opacity",old.Opacity,0,1),
                        Speed=p.Number("speed",old.Speed,.25,4),Muted=p.Flag("muted",old.Muted),Hidden=p.Flag("hidden",old.Hidden),
                        MotionGain=old.Kind!=ElementKind.Html?null:p.Has("soundVolume")?p.Number("soundVolume",max:1):
                            p.Has("volume")?p.Number("volume",max:1):old.MotionGain,
                        Audio=old.Audio with{Gain=p.Number("volume",old.Audio.Gain,0,4),
                            FadeIn=p.Number("fadeIn",old.Audio.FadeIn,0,86400),FadeOut=p.Number("fadeOut",old.Audio.FadeOut,0,86400),
                            Duck=old.Kind!=ElementKind.Narration&&p.Flag("ducking",old.Audio.Duck>0)?.7:0},Color=Color(p.Text("color",old.Color)),
                        Shadow=p.Number("shadow",old.Shadow,0,1),Radius=p.Number("radius",old.Radius,0,1024),
                        Strength=p.Number("strength",old.Strength,0,1),Lens=old.IsLens?Lens(p,old.Lens):old.Lens,
                        Title=old.Title with{Text=p.Text("text",old.Title.Text),Secondary=p.Text("secondary",old.Title.Secondary),
                            Color=Color(p.Text("color",old.Title.Color))}};
                    if(p.Has("maskShape")||p.Has("maskCornerRadius")||p.Has("cameraMode"))
                    {
                        if(old.Kind!=ElementKind.Video)throw new InvalidDataException("请选择叠加视频。");
                        items[i]=VideoLayout(movie,items[i],p);
                    }
                    movie=movie with{Items=items};
                    break;
                case 'm':
                    p.Only("start","end","name");
                    var m=marks[Find(id,'m',marks.Length)].Marker;
                    double at=p.Number("start",m.Time,0,movie.Length-.000001);
                    movie=movie.PlaceMark(at,p.Number("end",Math.Min(movie.Length,at+m.Duration),at,movie.Length)-at,m.Id,p.Text("name",m.Label,256));
                    break;
                case 'c':
                    p.Only("start","end","text","secondary");
                    int k=Find(id,'c',cues.Length);var cue=cues[k];
                    double start=p.Number("start",cue.Start,0,movie.Length);
                    cues[k]=cue with{Start=start,End=p.Number("end",cue.End,start+.001,movie.Length),Text=CaptionText(p,cue.Text)};
                    changedText=true;break;
            }
        }
        if(changedText)movie=movie.WithSubtitles(cues);
        return new(movie,$"已更新 {changes.Length} 项",times.ToArray());
    }
}
