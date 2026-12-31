using System.IO;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Text.Json;
using SkiaSharp;
using static DogSC.Windows.Fixtures;

namespace DogSC.Windows;

internal static class RemoteTests
{
    private const string Host="https://media.example.invalid/";
    private const string Page="https://author.example.invalid/collection";
    private const string Cc0="https://creativecommons.org/publicdomain/zero/1.0/";
    private const string Logo="<svg xmlns='http://www.w3.org/2000/svg' viewBox='0 0 64 32'><circle cx='32' cy='16' r='14' fill='#12cd4d'/></svg>";
    private sealed class Local(byte[] png,byte[] wav):HttpMessageHandler
    {
        public int Calls;
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage req,CancellationToken ct)
        {
            Calls++;
            Check(req.RequestUri!.Host=="media.example.invalid","unexpected remote destination");
            var reply=new HttpResponseMessage(HttpStatusCode.OK);
            byte[] bytes=req.RequestUri.AbsolutePath switch
            {
                "/effect"=>wav,"/icon"=>Encoding.UTF8.GetBytes(Logo),
                "/link"=>Encoding.UTF8.GetBytes(Logo.Replace("</svg>","<image href='https://else.example.invalid/image'/></svg>")),
                "/broken"=>"not a file"u8.ToArray(),_=>png
            };
            reply.Content=new ByteArrayContent(bytes);
            if(req.RequestUri.AbsolutePath=="/redirect")
            {
                reply.StatusCode=HttpStatusCode.Found;
                reply.Headers.Location=new Uri("https://localhost/ignored");
            }
            if(req.RequestUri.AbsolutePath=="/large")reply.Content.Headers.ContentLength=13*1024*1024;
            return Task.FromResult(reply);
        }
    }

    internal static async Task Run(MainWindow host,string root,string image)
    {
        var before=host.Document!;
        int prior=before.Library.Length;
        string wav=Path.Combine(root,"download-test.wav");
        await FF("-f","lavfi","-i","sine=f=810:d=0.2:r=24000",wav);
        using var http=new Local(await File.ReadAllBytesAsync(image),await File.ReadAllBytesAsync(wav));
        bool grant=false;int confirms=0;
        var session=new AssistantSession(host,Path.Combine(root,"下载测试"),false)
        {Downloads=new RemoteMedia(http),ConfirmImport=_=>{confirms++;return grant;}};
        async Task<JsonElement> Call(string name,object args)=>AgentJson.Data((await session.Call(name,AgentJson.Data(args),default)).Value);
        async Task Reject(string name,object args)
        {
            try{await Call(name,args);}
            catch(Exception e)when(e is InvalidDataException or InvalidOperationException){return;}
            throw new Exception("import should be declined");
        }
        object Image(string key)=>new{url=Host+key,sourceURL=Page,name="测试 图"};
        var request=Image("logo?token=temporary-test");
        await Call("timeline_get",new{});
        await Reject("image_download",request);
        Check(confirms==1&&http.Calls==0,"declined request made no network call");
        grant=true;
        foreach(string url in new[]{"http://example.invalid/", "https://127.0.0.1/", "https://[::1]/",
            "https://[::ffff:10.0.0.1]/","https://169.254.1.1/","https://10.0.0.1/","file:///C:/test","https://user@a.invalid/"})
            await Reject("image_download",new{url,sourceURL=Page});
        await Reject("sound_download",new{url=Host+"effect",sourceURL=Page,licenseURL="https://example.invalid/cc0"});
        Check(http.Calls==0,"address and license checks before transport");
        foreach(var path in new[]{"redirect","large","broken","link"})await Reject("image_download",Image(path));
        Check(host.Document==before&&http.Calls==4,"rejected input changed project or followed redirect");
        var first=await Call("image_download",request);
        int count=http.Calls;
        var again=await Call("image_download",request);
        Check(!first.Flag("reused")&&again.Flag("reused")&&http.Calls==count&&first.Text("path")==again.Text("path")&&
            first.Text("sharedPath")!=first.Text("path")&&host.Document!.Library.Length==prior+1,"local import reuse");
        var same=await Call("image_download",Image("other"));
        Check(same.Flag("reused")&&host.Document!.Library.Length==prior+1,"digest reuse");
        var icon=await Call("image_download",Image("icon"));
        var local=host.Document!.Library.Single(a=>a.Remote?.Sha256==icon.Text("sha256"));
        using(var bitmap=SKBitmap.Decode(local.Path))
            Check(bitmap.Width==1024&&bitmap.Height==512&&bitmap.GetPixel(3,3).Alpha==0&&bitmap.GetPixel(512,256).Green>180,
                "self-contained SVG raster");
        var sound=await Call("sound_download",new{url=Host+"effect",sourceURL=Page,licenseURL=Cc0,name="测试音效"});
        Check(Math.Abs(sound.Number("duration")-.2)<.01&&sound.Text("licenseURL")==Cc0,"CC0 effect");
        await Call("timeline_add_audio",new{path=sound.Text("path"),start=.5});
        await Call("timeline_add_sticker",new{path=icon.Text("path"),start=.4,end=1.1});
        string copy=Path.Combine(root,"网络素材测试.dogscwin");
        await ProjectFile.SaveAsync(host.Document!,copy);
        var reopened=await ProjectFile.OpenAsync(copy,MediaTools.Find());
        bool invalid=false;
        try{new MediaIndex([],[local with{Remote=local.Remote! with{FileDigest=new string('-',64)}}]).Validate();}
        catch(InvalidDataException){invalid=true;}
        Check(invalid,"invalid import provenance rejected");
        Check(!(await File.ReadAllTextAsync(copy)).Contains("temporary-test")&&
            reopened.Library.Count(a=>a.Remote!=null)==3&&reopened.Items.Length==before.Items.Length+2,"provenance and reopen");
        Check(session.Undo()&&host.Document!.Library.Length==prior&&File.Exists(local.Path),"undo registration keeps media");
        Console.WriteLine("PASS local HTTPS fixtures, SVG transparency, CC0 checks, limits, cancellation, deduplication, placement and reopen");
    }
}
