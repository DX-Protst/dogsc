using System.Text;
using System.Text.Json;

namespace DogSC.Windows;

internal sealed partial class AssistantSession
{
    private static string MediaKind(string file)=>Clip.Audio(file)?"audio":Clip.Picture(file)?"image":
        Clip.Html(file)?"html":Path.GetExtension(file).ToLowerInvariant() is ".md" or ".txt" or ".srt" or ".json"?"text":"video";
    private object Media(JsonElement args)
    {
        string kind=args.Text("kind","all");
        return new{revision,assets=files.Where(pair=>kind is "all" or ""||MediaKind(pair.Value)==kind)
            .Select(pair=>new{path=pair.Key,kind=MediaKind(pair.Value),name=Path.GetFileName(pair.Value)}).ToArray()};
    }
    private static Movie AddFile(Movie film,string file,string label="")
    {
        if(film.Library.Any(a=>a.Path.Equals(file,StringComparison.OrdinalIgnoreCase)))return film;
        ProjectFile.ValidateMedia(file,Clip.Audio(file),Clip.Html(file));
        return film with{Library=[..film.Library,new LibraryAsset(file,label)]};
    }
    private string NewAsset(string extension)
    {
        Directory.CreateDirectory(workspace);
        return Path.Combine(workspace,"DogSC-"+DateTime.Now.ToString("yyyyMMdd-HHmmss")+"-"+Guid.NewGuid().ToString("N")[..8]+extension);
    }
    private (Movie film,string file,double duration,DateTime stamp)? priorMix;
    private async Task<AgentChange> CreateSound(Movie film,JsonElement args,CancellationToken ct)
    {
        string label=args.Text("name",max:120).Trim();
        if(label.Length==0)label="音效";
        bool place=args.Has("start");
        double at=args.Number("start",0,0,film.Length);
        double gain=args.Number("volume",1,0,4);
        if(place&&(film.Length-at<.001||!film.Tracks.CanEdit(Lane.Audio)))
            throw new InvalidOperationException("请在成片范围内放置音效，并解锁音频轨道。");
        string dest=NewAsset(".m4a");
        try
        {
            var tools=MediaTools.Find();
            double seconds=await tools.CreateEffectAsync(args.List("events",256),dest,ct);
            if(Math.Abs(await tools.AudioDurationAsync(dest,ct)-seconds)>.06)
                throw new InvalidDataException("音效写入不完整。");
            Verify(film,ct);
            var added=AddFile(film,dest,label);
            AgentChange change=place?AssistantEdits.Install(added,new(ElementKind.Audio,at,Math.Min(film.Length,at+seconds),UnitRect.Full)
                {Name=label,File=dest,Audio=new(gain)},"已制作并放置音效"):new(added,"已将音效加入素材箱",[]);
            string handle=Handle(dest);
            CreatedFiles.Add(new(dest,label));
            return change with{Details=new{path=handle,duration=seconds,clipId=place?"e"+change.Film.Items.Length:null}};
        }
        catch{TakeFiles.TryDelete(dest);throw;}
    }
    private async Task<AgentReply> PreviewAsset(Movie film,string name,JsonElement args,CancellationToken ct)
    {
        if(name=="audio_export")
        {
            if(!args.Has("path")&&priorMix is {} mix&&ReferenceEquals(film,mix.film)&&File.Exists(mix.file)&&
                File.GetLastWriteTimeUtc(mix.file)==mix.stamp&&!film.Files.Any(f=>File.GetLastWriteTimeUtc(f)>mix.stamp))
                return new(new{revision,path=Handle(mix.file),mix.duration,name=Path.GetFileName(mix.file),reused=true});
            string dest=NewAsset(".m4a");
            var result=await MediaTools.Find().RenderAsync(film,new(FormatKind.Audio),dest,null,ct);
            priorMix=(film,dest,result.Duration,File.GetLastWriteTimeUtc(dest));
            string label=Path.GetFileNameWithoutExtension(args.Text("path",Path.GetFileName(dest)));
            return new(new{revision,path=Handle(dest),result.Duration,name=label+".m4a",reused=false},Files:[new(dest,label)]);
        }
        string file=Resolve(args.Text("path"));
        ProjectFile.ValidateMedia(file,false,true);
        var doc=await MotionDocument.ReadAsync(file,ct);
        if(name=="template_read")return new(new{revision,doc.Seconds,doc.Script,
            html=args.Flag("includeSource")?doc.Html[..Math.Min(256000,doc.Html.Length)]:null});
        if(!ShareFrames)throw new InvalidOperationException("用户未开启画面访问。");
        var times=args.List("times",8).Select(t=>t.GetDouble()).Order().ToArray();
        var images=new List<byte[]>();
        var item=new Element(ElementKind.Html,0,doc.Seconds,UnitRect.Full){File=file};
        foreach(double time in times)
        {
            if(!double.IsFinite(time)||time<0||time>doc.Seconds)throw new InvalidDataException("动效时间超出范围。");
            var snapshot=await MotionDocument.RenderAsync(item,time,640,360,false,ct);
            images.Add(snapshot.Png);
            Activity?.Invoke(new("预览 HTML 动效",[],Lane.Overlay,images.Count,times.Length,Read:true,Image:snapshot.Png));
        }
        return new(new{revision,times,format="image/png"},images.ToArray());
    }
    private async Task<AgentChange> AssetEdit(Movie film,string name,JsonElement args,CancellationToken ct)
    {
        if(name=="sound_create")return await CreateSound(film,args,ct);
        if(name=="media_import")
        {
            var selected=args.List("paths",200).Select(n=>Resolve(n.GetString()??"")).Distinct().ToArray();
            foreach(string path in selected)film=AddFile(film,path);
            return new(film,$"已将 {selected.Length} 项素材放入素材箱",[]);
        }
        bool html=name is "html_create" or "html_update";
        string label="",file;
        if(html)
        {
            string source=args.Text("html",max:1_000_000);
            if(source.Trim().Length==0)throw new InvalidDataException("动效内容为空。");
            label=args.Text("name","HTML 动效",120);
            file=NewAsset(".html");
            await using(var stream=new FileStream(file,FileMode.CreateNew,FileAccess.Write,FileShare.None,65536,true))
                await stream.WriteAsync(Encoding.UTF8.GetBytes(source),ct);
            _=await MotionDocument.ReadAsync(file,ct);
            Handle(file);CreatedFiles.Add(new(file));film=AddFile(film,file,label);
            if(name=="html_update")
            {
                string id=args.Text("id");
                var range=AssistantEdits.Locate(film,id);
                if(id.StartsWith('s'))
                {
                    int n=AssistantEdits.Find(id,'s',film.Scenes.Length);
                    var cut=film.Scenes[n].Edit;
                    if(cut.Motion==null)throw new InvalidOperationException("请选择 HTML 动效。");
                    return new(film.Update(n,cut with{Motion=cut.Motion with{File=file,Html=new([],[])}}),"已更新主轨动效",[range],Lane.Picture);
                }
                int i=AssistantEdits.Find(id,'e',film.Items.Length);
                var elements=film.Items.ToArray();
                if(elements[i].Kind!=ElementKind.Html)throw new InvalidOperationException("请选择 HTML 动效。");
                elements[i]=elements[i] with{File=file,Html=new([],[])};
                return new(film with{Items=elements},"已更新动效",[range],Lane.Overlay);
            }
            if(args.Text("placement")=="bin")return new(film,"已将动效放入素材箱",[],Details:new{path=Handle(file)});
        }
        else file=Resolve(args.Text("path"));
        var tools=MediaTools.Find();
        double at=args.Number("start",0,0,film.Length);
        if(name=="timeline_add_video")at=Math.Min(at,Math.Max(0,film.Length-.25));
        double gain=args.Number("volume",1,0,4);
        var sound=new AudioStyle(gain,args.Number("fadeIn",0),args.Number("fadeOut",0));
        if(name=="timeline_add_audio")
        {
            ProjectFile.ValidateMedia(file,true);
            double seconds=await tools.AudioDurationAsync(file,ct);
            ElementKind type=args.Text("kind") switch{"music"=>ElementKind.Music,"narration"=>ElementKind.Narration,_=>ElementKind.Audio};
            if(film.Length-at<.001)throw new InvalidOperationException("请在成片内添加音频。");
            var defaults=AudioStyle.Defaults(type,Math.Min(seconds,film.Length-at));
            sound=defaults with{Gain=args.Number("volume",defaults.Gain,0,4),
                FadeIn=args.Number("fadeIn",defaults.FadeIn,0,86400),FadeOut=args.Number("fadeOut",defaults.FadeOut,0,86400),
                Duck=type!=ElementKind.Narration&&args.Flag("ducking",defaults.Duck>0)?.7:0};
            return AssistantEdits.Install(AddFile(film,file),new(type,at,Math.Min(film.Length,at+seconds),UnitRect.Full)
                {File=file,Audio=sound},"已添加声音片段");
        }
        string expected=html?"html":name=="timeline_add_sticker"?"image":"video";
        if(MediaKind(file)!=expected)throw new InvalidOperationException("请检查素材类型。");
        ProjectFile.ValidateMedia(file,false,html);
        Clip? clip=html?null:await tools.ProbeAsync(file);
        double duration=html?args.Number("duration",await MotionDocument.DurationAsync(file,ct),.016,86400):
            args.Number("end",Math.Min(film.Length,at+clip!.Duration),at+.001,film.Length)-at;
        string? attached=null;
        double? volume=null;
        if(html)
        {
            if(args.Has("speechAnchor"))
            {
                var anchor=args.Field("speechAnchor");
                var data=Matching(film,anchor).Data;
                int word=anchor.Index("word",data.Words.Length);
                at=data.Captions.Aligned[word].Start-anchor.Number("localTime",0,0,duration);
                if(at<0||at>=film.Length)throw new InvalidDataException("动效起点超出成片，请调整口播锚点。");
            }
            if(args.Has("soundVolume"))volume=args.Number("soundVolume",max:1);
            if(args.Has("soundPath"))
            {
                attached=Resolve(args.Text("soundPath"));
                ProjectFile.ValidateMedia(attached,true);
                _=await tools.AudioDurationAsync(attached,ct);
            }
            else if(args.Has("sound"))
            {
                attached=NewAsset(".m4a");
                try{await tools.CreateEffectAsync(args.List("sound",256),attached,ct);}
                catch{TakeFiles.TryDelete(attached);throw;}
                CreatedFiles.Add(new(attached,label+" 音效"));
            }
        }
        if(html&&args.Text("placement") is "primary" or "main")
        {
            var content=new Element(ElementKind.Html,0,duration,UnitRect.Full){Name=label,File=file,
                AttachedSound=attached,MotionGain=volume};
            var inserted=film.InsertBlank(at,duration,content);
            return new(inserted,"已插入主轨动效",[new(at,at+duration)],Lane.Picture,
                new{path=Handle(file),start=at,duration,segmentId="s"+(inserted.Locate(at).Index+1)});
        }
        if(film.Length-at<.001)throw new InvalidOperationException("请在成片内放置素材。");
        bool video=expected=="video",sticker=expected=="image";
        var (w,h)=RenderPlan.Canvas(film);
        var framing=video?new VideoFraming(clip!.Width/(double)clip.Height,CameraAbove:host.Prefs.OverlayCameraAbove):null;
        double width=args.Number("width",framing?.Fit(w/(double)h)??(html?1:.38),.001,3);
        double height=args.Number("height",clip==null?width:Math.Min(3,width*clip.Height*w/clip.Width/h),.001,3);
        UnitRect box=new UnitRect(0,0,width,height).CenterAt(args.Number("x",.5,-2,2),args.Number("y",.5,-2,2));
        var kind=html?ElementKind.Html:clip!.IsPicture?ElementKind.Image:ElementKind.Video;
        var overlay=new Element(kind,at,Math.Min(film.Length,at+duration),box)
            {File=file,Name=label,Opacity=args.Number("opacity",1,0,1),HasSourceAudio=clip?.HasAudio==true,
                Sound=clip?.HasAudio==true&&gain>0,Audio=sound,AttachedSound=attached,MotionGain=volume,Framing=framing,
                Width=0,Radius=sticker?18:0,Shadow=sticker?.24:0,BackgroundBlur=sticker?1d/3:0,
                Transition=sticker?new(Animation.Pop,Animation.Pop,.45,.3,AutoExit:true):new()};
        if(video)overlay=AssistantEdits.VideoLayout(film,overlay,args);
        var result=AssistantEdits.Install(AddFile(film,file),overlay,html?"已添加 HTML 动效":"已添加叠加素材");
        return result with{Details=new{path=Handle(file),start=at,duration=overlay.Length,clipId="e"+result.Film.Items.Length}};
    }
}
