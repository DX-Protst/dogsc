using System.Collections.Concurrent;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Windows.Interop;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Microsoft.Web.WebView2.Core;

namespace DogSC.Windows;

internal sealed record MotionField(string Key,string Value,string Type="string");
internal sealed record MotionPatch(string Key,string? Text=null,string? Color=null,string? Fill=null,string? Font=null,
    bool? Bold=null,double Size=1,double X=0,double Y=0,double Angle=0,double Opacity=1,bool Hidden=false);
internal sealed record MotionEdits(MotionField[] Fields,MotionPatch[] Nodes)
{
    public bool Equals(MotionEdits? other)=>ReferenceEquals(this,other)||other!=null&&
        Fields.AsSpan().SequenceEqual(other.Fields)&&Nodes.AsSpan().SequenceEqual(other.Nodes);
    public override int GetHashCode()
    {
        var hash=new HashCode();
        foreach(var field in Fields)hash.Add(field);
        foreach(var node in Nodes)hash.Add(node);
        return hash.ToHashCode();
    }
}
internal sealed record MotionNode(string Key,string Name,string? Text,string Color,string Fill,string Font,bool Bold,bool Hidden,UnitRect Box);
internal sealed record MotionInfo(MotionField[] Fields,MotionNode[] Nodes);
internal sealed record MotionSnapshot(byte[] Png,MotionInfo? Info);
internal sealed record MotionSource(string Html,string Fingerprint,double Seconds,bool Script,MotionSoundScore? Sound=null);

/// <summary>One private WebView dispatcher. The export queue and the editor never share WebView2
/// COM objects. Templates are served from memory. Page navigation, network resources, web messages,
/// downloads, device permissions and host objects do not participate in the animation protocol.</summary>
internal static class MotionDocument
{
    internal static string DataFolder {get;set;}=Path.Combine(Preferences.Root,"MotionRenderer");
    private static readonly ConcurrentDictionary<string,byte> allowed=new();
    private static readonly ConcurrentDictionary<string,(long Stamp,MotionSource Doc)> documents=new(StringComparer.OrdinalIgnoreCase);
    private static readonly JsonSerializerOptions json=new(JsonSerializerDefaults.Web);
    private const int MaxBytes=16*1024*1024;
    private static readonly Lazy<Task<Dispatcher>> ui=new(Start);
    private static Task<CoreWebView2Environment>? environment;
    private static readonly List<Page> pages=[];
    private static readonly SemaphoreSlim gate=new(1);
    private static readonly Lazy<string> controllerScript=new(()=>
    {
        using var data=typeof(MotionDocument).Assembly.GetManifestResourceStream("DogSC.Motion.js")!;
        using var sr=new StreamReader(data);return sr.ReadToEnd().Trim();
    });
    public static bool Allowed(MotionSource source)=>allowed.ContainsKey(source.Fingerprint);
    public static void Allow(MotionSource source,bool enable)
    {
        if(enable)allowed[source.Fingerprint]=1;else allowed.TryRemove(source.Fingerprint,out _);
    }
    private static Task<Dispatcher> Start()
    {
        var result=new TaskCompletionSource<Dispatcher>(TaskCreationOptions.RunContinuationsAsynchronously);
        var thread=new Thread(()=>
        {
            try
            {
                var d=Dispatcher.CurrentDispatcher;
                SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext(d));
                result.TrySetResult(d);
                Dispatcher.Run();
            }
            catch(Exception ex){result.TrySetException(ex);}
        }){IsBackground=true,Name="DogSC Motion"};
        thread.SetApartmentState(ApartmentState.STA);thread.Start();
        return result.Task;
    }
    public static void Close()
    {
        if(!ui.IsValueCreated||!ui.Value.IsCompletedSuccessfully)return;
        var dispatcher=ui.Value.Result;
        if(dispatcher.HasShutdownStarted)return;
        dispatcher.Invoke(()=>
        {
            foreach(var page in pages)page.Dispose();pages.Clear();
            dispatcher.BeginInvokeShutdown(DispatcherPriority.Background);
        });
    }
    internal static async Task<MotionSource> ReadAsync(string file,CancellationToken ct)
    {
        var info=new FileInfo(file);
        if(!info.Exists||info.Length>MaxBytes||!Clip.Html(file))throw new InvalidDataException("请选择不超过 16 MiB 的本地 HTML 动效。");
        long stamp=info.LastWriteTimeUtc.Ticks;
        if(documents.TryGetValue(file,out var hit)&&hit.Stamp==stamp&&
            (hit.Doc.Sound==null||File.Exists(hit.Doc.Sound.File)))return hit.Doc;
        var bytes=await File.ReadAllBytesAsync(file,ct).ConfigureAwait(false);
        string text=new UTF8Encoding(false,true).GetString(bytes).TrimStart('\uFEFF');
        string hash=Convert.ToHexString(SHA256.HashData(bytes));
        double length=3;
        const RegexOptions options=RegexOptions.IgnoreCase|RegexOptions.CultureInvariant;
        foreach(Match m in Regex.Matches(text,@"<meta\b[^>]{0,1024}>",options,TimeSpan.FromSeconds(1)))
        {
            if(!Regex.IsMatch(m.Value,@"\bname\s*=\s*['""]?dogsc-duration\b",options))continue;
            var content=Regex.Match(m.Value,@"\bcontent\s*=\s*['""]?([0-9.]+)",options);
            if(double.TryParse(content.Groups[1].Value,NumberStyles.AllowDecimalPoint,CultureInfo.InvariantCulture,out var n)&&n is >=.016 and <=86400)length=n;
            break;
        }
        bool scripted=Regex.IsMatch(text,@"<script\b(?![^>]{0,512}application/json)",options,TimeSpan.FromSeconds(1));
        var sound=MotionSoundScore.Prepare(file,stamp,bytes.Length,text,hash,ct);
        var doc=new MotionSource(text,hash,length,scripted,sound);
        if(documents.Count>=12)documents.Clear();
        documents[file]=(stamp,doc);
        return doc;
    }
    public static async Task<double> DurationAsync(string file,CancellationToken ct)=>(await ReadAsync(file,ct).ConfigureAwait(false)).Seconds;
    public static async Task<BitmapSource> PosterAsync(string file,CancellationToken ct,int width=640,int height=360,double? time=null)
    {
        double seconds=await DurationAsync(file,ct).ConfigureAwait(false);
        var e=new Element(ElementKind.Html,0,seconds,UnitRect.Full){File=file};
        var still=await RenderAsync(e,time??Math.Min(1,seconds*.45),640,RenderPlan.Even(640d*height/width),false,ct).ConfigureAwait(false);
        using var data=new MemoryStream(still.Png,false);
        var poster=new BitmapImage();poster.BeginInit();poster.StreamSource=data;poster.CacheOption=BitmapCacheOption.OnLoad;
        poster.EndInit();poster.Freeze();return poster;
    }
    public static async Task<MotionSnapshot> RenderAsync(Element item,double projectTime,int w,int h,bool inspect,CancellationToken ct)
    {
        var doc=await ReadAsync(item.File!,ct).ConfigureAwait(false);
        double scale=Math.Clamp(item.Bounds.W,.05,4);
        int width=RenderPlan.Even(Math.Clamp(w*scale,480,4096));
        int height=RenderPlan.Even(Math.Clamp(width*(double)h/w,128,4096));
        double t=Math.Max(0,item.SourceIn+(projectTime-item.Start)*item.Speed);
        return await Snapshot(doc,item.Html,t,width,height,inspect,ct).ConfigureAwait(false);
    }
    internal static async Task<byte[]> RasterizeIcon(byte[] svg,int width,int height,CancellationToken ct)
    {
        string html="<meta charset='utf-8'><style>html,body,img{margin:0;width:100%;height:100%;display:block}</style>"+
            "<img src='data:image/svg+xml;base64,"+Convert.ToBase64String(svg)+"'>";
        var doc=new MotionSource(html,"svg-"+Convert.ToHexString(SHA256.HashData(svg)),1,false);
        return (await Snapshot(doc,new([],[]),0,width,height,false,ct).ConfigureAwait(false)).Png;
    }
    private static async Task<MotionSnapshot> Snapshot(MotionSource doc,MotionEdits edits,double t,int width,int height,
        bool inspect,CancellationToken ct)
    {
        var dispatcher=await ui.Value.WaitAsync(ct).ConfigureAwait(false);
        await gate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            var job=dispatcher.InvokeAsync(()=>Frame(doc,edits,t,width,height,inspect,ct),DispatcherPriority.Normal,ct);
            return await job.Task.Unwrap().ConfigureAwait(false);
        }
        catch(WebView2RuntimeNotFoundException ex){throw new InvalidOperationException("使用 HTML 动效需要安装 Microsoft Edge WebView2 运行时。",ex);}
        catch(TimeoutException ex){throw new InvalidDataException("HTML 动效未能及时完成渲染。请检查模板。",ex);}
        finally{gate.Release();}
    }
    private static async Task<MotionSnapshot> Frame(MotionSource doc,MotionEdits edits,double t,int w,int h,bool inspect,CancellationToken ct)
    {
        string serialized=JsonSerializer.Serialize(edits,json);
        bool run=Allowed(doc);
        var page=pages.Find(p=>p.Matches(doc.Fingerprint,serialized,w,h,run));
        if(page==null)
        {
            while(pages.Count>=4){pages[0].Dispose();pages.RemoveAt(0);}
            page=new Page(doc.Fingerprint,serialized,w,h,run);
            try{await page.OpenAsync(doc.Html);}
            catch{page.Dispose();throw;}
        }
        else pages.Remove(page);
        pages.Add(page);
        ct.ThrowIfCancellationRequested();
        try{return await page.SnapshotAsync(t,inspect,ct);}
        catch(OperationCanceledException){throw;}
        catch{pages.Remove(page);page.Dispose();throw;}
    }

    private sealed class Page(string fingerprint,string edits,int width,int height,bool script):IDisposable
    {
        private HwndSource? window;
        private CoreWebView2Controller? controller;
        private CoreWebView2 browser=null!;
        private readonly string origin=$"https://dogsc-motion.invalid/{Guid.NewGuid():N}/index.html";
        private readonly List<Stream> resources=[];
        private double last=-1;
        private MotionSnapshot? saved;
        public bool Matches(string hash,string jsonEdits,int w,int h,bool run)=>
            fingerprint==hash&&edits==jsonEdits&&width==w&&height==h&&script==run;
        public async Task OpenAsync(string html)
        {
            // Use software composition for the invisible browser only. On some graphics drivers
            // a GPU-backed HWND with no desktop surface waits for a compositor timeout per PNG.
            environment??=CoreWebView2Environment.CreateAsync(null,DataFolder,new CoreWebView2EnvironmentOptions
                {AdditionalBrowserArguments="--disable-background-timer-throttling --disable-renderer-backgrounding --disable-backgrounding-occluded-windows --disable-gpu --mute-audio"});
            var env=await environment.WaitAsync(TimeSpan.FromSeconds(25));
            window=new HwndSource(new HwndSourceParameters("DogSC HTML Motion",width,height)
            {
                PositionX=-30000,PositionY=-30000,WindowStyle=unchecked((int)0x80000000),ExtendedWindowStyle=0x08000080
            });
            var opts=env.CreateCoreWebView2ControllerOptions();
            opts.IsInPrivateModeEnabled=true;
            controller=await env.CreateCoreWebView2ControllerAsync(window.Handle,opts).WaitAsync(TimeSpan.FromSeconds(12));
            controller.ShouldDetectMonitorScaleChanges=false;controller.RasterizationScale=1;
            controller.Bounds=new(0,0,width,height);controller.ZoomFactor=Math.Clamp(width/1920d,.25,5);
            controller.DefaultBackgroundColor=System.Drawing.Color.Transparent;controller.IsVisible=true;
            browser=controller.CoreWebView2;
            browser.IsMuted=true;
            var settings=browser.Settings;
            settings.AreHostObjectsAllowed=false;settings.IsWebMessageEnabled=false;settings.IsScriptEnabled=script;
            settings.IsPinchZoomEnabled=false;settings.AreDevToolsEnabled=false;settings.AreDefaultContextMenusEnabled=false;
            settings.AreDefaultScriptDialogsEnabled=false;settings.IsZoomControlEnabled=false;settings.IsStatusBarEnabled=false;
            settings.IsGeneralAutofillEnabled=false;settings.IsPasswordAutosaveEnabled=false;
            browser.NewWindowRequested+=(_,e)=>e.Handled=true;
            browser.FrameNavigationStarting+=(_,e)=>e.Cancel=true;
            browser.PermissionRequested+=(_,e)=>{e.State=CoreWebView2PermissionState.Deny;e.Handled=true;};
            browser.DownloadStarting+=(_,e)=>{e.Cancel=true;e.Handled=true;};
            browser.LaunchingExternalUriScheme+=(_,e)=>e.Cancel=true;
            browser.ScriptDialogOpening+=(_,e)=>e.Accept();
            bool initial=true;
            browser.NavigationStarting+=(_,e)=>{if(e.Uri!=origin||!initial)e.Cancel=true;else initial=false;};
            var ready=new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
            browser.NavigationCompleted+=(_,e)=>ready.TrySetResult(e.IsSuccess);
            browser.ProcessFailed+=(_,_)=>ready.TrySetResult(false);
            string csp="sandbox"+(script?" allow-scripts":"")+"; default-src 'none'; base-uri 'none'; object-src 'none'; "+
                "img-src data:; font-src data:; style-src 'unsafe-inline'; script-src "+(script?"'unsafe-inline'":"'none'")+
                "; connect-src 'none'; frame-src 'none'; form-action 'none'; worker-src 'none'";
            string headers="Content-Type: text/html; charset=utf-8\r\nCache-Control: no-store\r\nContent-Security-Policy: "+csp+
                "\r\nX-DNS-Prefetch-Control: off\r\nPermissions-Policy: camera=(), microphone=(), geolocation=(), display-capture=()";
            var bytes=Encoding.UTF8.GetBytes(html);
            browser.AddWebResourceRequestedFilter("*",CoreWebView2WebResourceContext.All,CoreWebView2WebResourceRequestSourceKinds.All);
            browser.WebResourceRequested+=(_,e)=>
            {
                if(e.Request.Uri==origin&&e.ResourceContext==CoreWebView2WebResourceContext.Document&&resources.Count==0)
                {
                    var stream=new MemoryStream(bytes,false);resources.Add(stream);
                    e.Response=env.CreateWebResourceResponse(stream,200,"OK",headers);
                }
                else if(!e.Request.Uri.StartsWith("data:",StringComparison.OrdinalIgnoreCase))
                    e.Response=env.CreateWebResourceResponse(null,403,"Forbidden","Content-Length: 0");
            };
            if(script)await browser.AddScriptToExecuteOnDocumentCreatedAsync("window.__dogscTimelineControlled=true;");
            browser.Navigate(origin);
            if(!await ready.Task.WaitAsync(TimeSpan.FromSeconds(9))||browser.Source!=origin)
                throw new InvalidDataException("无法载入 HTML 动效。");
            var result=await Evaluate(controllerScript.Value+"("+edits+")");
            if(result.ValueKind!=JsonValueKind.True)throw new InvalidDataException("无法初始化动效参数。");
        }
        private async Task<JsonElement> Evaluate(string expression)
        {
            if(browser.Source!=origin)throw new InvalidDataException("动效页面已离开本地预览。");
            var request=JsonSerializer.Serialize(new{expression,returnByValue=true,awaitPromise=true,userGesture=false,timeout=3500});
            string response=await browser.CallDevToolsProtocolMethodAsync("Runtime.evaluate",request).WaitAsync(TimeSpan.FromSeconds(5));
            if(response.Length>4*1024*1024)throw new InvalidDataException("动效返回的元素过多。");
            using var result=JsonDocument.Parse(response);
            if(result.RootElement.TryGetProperty("exceptionDetails",out var err)||!result.RootElement.GetProperty("result").TryGetProperty("value",out var value))
            {
                string detail=err.ValueKind==JsonValueKind.Object&&err.TryGetProperty("exception",out var exception)&&
                    exception.TryGetProperty("description",out var description)?description.GetString()?.Split('\n')[0]??"":"";
                throw new InvalidDataException("无法逐帧定位 HTML 动效。"+detail[..Math.Min(detail.Length,160)]);
            }
            return value.Clone();
        }
        public async Task<MotionSnapshot> SnapshotAsync(double t,bool inspect,CancellationToken ct)
        {
            if(saved!=null&&Math.Abs(t-last)<.000001&&(!inspect||saved.Info!=null))return saved;
            var data=await Evaluate($"window.__dogscFrame({MediaTools.Number(t)},{(inspect?"true":"false")})");
            MotionInfo? info=inspect?data.Deserialize<MotionInfo>(json):null;
            ct.ThrowIfCancellationRequested();
            using var stream=new MemoryStream();
            await browser.CapturePreviewAsync(CoreWebView2CapturePreviewImageFormat.Png,stream).WaitAsync(TimeSpan.FromSeconds(5));
            if(stream.Length==0)throw new InvalidDataException("HTML 动效没有生成画面。");
            var png=stream.ToArray();
            last=t;
            return saved=new(png,info);
        }
        public void Dispose()
        {
            controller?.Close();controller=null;window?.Dispose();window=null;
            foreach(var data in resources)data.Dispose();resources.Clear();
        }
    }
}
