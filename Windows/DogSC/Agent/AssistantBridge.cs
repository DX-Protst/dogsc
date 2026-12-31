using System.IO.Pipes;
using System.Text;
using System.Text.Json;
using System.Windows.Threading;

namespace DogSC.Windows;

/// <summary>The transient endpoint is scoped to one open project. The small stdio mode of our
/// executable forwards MCP to the current Windows user's pipe. No TCP port or registration.</summary>
internal sealed class AssistantBridge:IDisposable
{
    private const string Prefix="DogSC.Windows.";
    private readonly CancellationTokenSource closing=new();
    private readonly AssistantSession session;
    private readonly Dispatcher dispatcher;
    internal string Id {get;}=Guid.NewGuid().ToString("N");
    internal static string Executable=>Path.Combine(AppContext.BaseDirectory,"DogSC.Windows.exe");
    internal string[] Args=>["--mcp",Id];
    internal string Config=>JsonSerializer.Serialize(new{mcpServers=new{dogsc=new{command=Executable,args=Args}}});
    internal Task Completion {get;}
    internal AssistantBridge(AssistantSession session)
    {
        this.session=session;dispatcher=Dispatcher.CurrentDispatcher;
        Completion=Task.Run(()=>Serve(closing.Token));
    }
    private async Task Serve(CancellationToken ct)
    {
        try
        {
            while(!ct.IsCancellationRequested)
            {
                await using var pipe=new NamedPipeServerStream(Prefix+Id,PipeDirection.InOut,1,PipeTransmissionMode.Byte,
                    PipeOptions.Asynchronous|PipeOptions.CurrentUserOnly,65536,65536);
                await pipe.WaitForConnectionAsync(ct).ConfigureAwait(false);
                using var connection=CancellationTokenSource.CreateLinkedTokenSource(ct);
                try{await Exchange(pipe,connection).ConfigureAwait(false);}
                catch(Exception ex)when(ex is IOException or JsonException or DecoderFallbackException or InvalidDataException)
                {System.Diagnostics.Debug.WriteLine(ex.Message);}
                finally{connection.Cancel();}
            }
        }
        catch(Exception ex)when(ct.IsCancellationRequested||ex is IOException or UnauthorizedAccessException)
        {System.Diagnostics.Debug.WriteLine(ex.Message);}
    }
    internal static async Task<int> Relay(string token)
    {
        if(!Guid.TryParseExact(token,"N",out var id))return 2;
        using var client=new NamedPipeClientStream(".",Prefix+id.ToString("N"),PipeDirection.InOut,PipeOptions.Asynchronous|PipeOptions.CurrentUserOnly);
        try
        {
            await client.ConnectAsync(4000).ConfigureAwait(false);
            using var end=new CancellationTokenSource();
            var input=Console.OpenStandardInput();
            var output=Console.OpenStandardOutput();
            var send=Task.Run(()=>Pump(input,client,end.Token));
            var receive=Task.Run(()=>Pump(client,output,end.Token));
            await await Task.WhenAny(send,receive).ConfigureAwait(false);
            end.Cancel();
            return 0;
        }
        catch(Exception ex)when(ex is IOException or TimeoutException or UnauthorizedAccessException or OperationCanceledException)
        {return 1;}
    }
    private static async Task Pump(Stream input,Stream output,CancellationToken token)
    {
        var data=new byte[32768];
        while(!token.IsCancellationRequested)
        {
            int n=await input.ReadAsync(data,token).ConfigureAwait(false);
            if(n==0)return;
            await output.WriteAsync(data.AsMemory(0,n),token).ConfigureAwait(false);
            await output.FlushAsync(token).ConfigureAwait(false);
        }
    }
    private static async IAsyncEnumerable<string> Lines(Stream stream,[System.Runtime.CompilerServices.EnumeratorCancellation]CancellationToken ct)
    {
        var buffer=new byte[16384];
        using var line=new MemoryStream();
        var utf8=new UTF8Encoding(false,true);
        while(true)
        {
            int n=await stream.ReadAsync(buffer,ct).ConfigureAwait(false);
            if(n==0)yield break;
            int start=0;
            while(start<n)
            {
                int end=Array.IndexOf(buffer,(byte)'\n',start,n-start);
                int size=(end<0?n:end)-start;
                if(line.Length+size>4*1024*1024)throw new InvalidDataException("MCP message too large");
                line.Write(buffer,start,size);
                if(end<0)break;
                if(line.Length!=0)yield return utf8.GetString(line.GetBuffer(),0,(int)line.Length);
                line.SetLength(0);start=end+1;
            }
        }
    }
    private async Task Exchange(Stream pipe,CancellationTokenSource connection)
    {
        var token=connection.Token;
        using var write=new SemaphoreSlim(1);
        var active=new Dictionary<string,(CancellationTokenSource Stop,Task Task)>();
        async Task Respond(JsonElement data,CancellationToken ct)
        {
            try
            {
                var response=await Answer(data,ct).ConfigureAwait(false);
                byte[] bytes=Encoding.UTF8.GetBytes(JsonSerializer.Serialize(response,AgentJson.Options)+"\n");
                await write.WaitAsync(token).ConfigureAwait(false);
                try
                {
                    await pipe.WriteAsync(bytes,token).ConfigureAwait(false);
                    await pipe.FlushAsync(token).ConfigureAwait(false);
                }
                finally{write.Release();}
            }
            catch(Exception ex)when(ex is OperationCanceledException or IOException or JsonException or InvalidDataException)
            {System.Diagnostics.Debug.WriteLine(ex.Message);}
        }
        try
        {
            await foreach(var line in Lines(pipe,token).ConfigureAwait(false))
            {
                using var doc=JsonDocument.Parse(line,new(){MaxDepth=32});
                var packet=doc.RootElement;
                if(packet.Text("method")=="notifications/cancelled")
                {
                    var request=packet.Field("params").Field("requestId");
                    if(request.ValueKind!=JsonValueKind.Undefined&&active.TryGetValue(request.GetRawText(),out var task))task.Stop.Cancel();
                    continue;
                }
                foreach(var pair in active.Where(p=>p.Value.Task.IsCompleted).ToArray())
                    if(active.Remove(pair.Key))pair.Value.Stop.Dispose();
                var id=packet.Field("id");
                if(id.ValueKind is not (JsonValueKind.Number or JsonValueKind.String))continue;
                if(active.Count>=16||active.ContainsKey(id.GetRawText()))throw new InvalidDataException("MCP request limit");
                var stop=CancellationTokenSource.CreateLinkedTokenSource(token);
                active[id.GetRawText()]=(stop,Respond(packet.Clone(),stop.Token));
            }
        }
        finally
        {
            connection.Cancel();
            await Task.WhenAll(active.Values.Select(p=>p.Task)).ConfigureAwait(false);
            foreach(var item in active.Values)item.Stop.Dispose();
        }
    }
    private async Task<object> Answer(JsonElement packet,CancellationToken ct)
    {
        var id=packet.Field("id");var data=packet.Field("params");
        object Result(object result)=>new{jsonrpc="2.0",id,result};
        switch(packet.Text("method"))
        {
            case "initialize":
                string requested=data.Text("protocolVersion");
                string version=requested is "2024-11-05" or "2025-03-26" or "2025-06-18" or "2025-11-25"?requested:"2025-06-18";
                return Result(new{protocolVersion=version,serverInfo=new{name="DogSC-Windows",version="0.4.3"},
                    capabilities=new{tools=new{listChanged=false}},instructions=AssistantSession.Help});
            case "ping":return Result(new{});
            case "tools/list":return Result(new{tools=ToolCatalog.All.Select(s=>s.Schema()).ToArray()});
            case "tools/call":
                try
                {
                    string name=data.Text("name");
                    var args=data.Field("arguments");
                    if(args.ValueKind==JsonValueKind.Undefined)args=AgentJson.Data(new{});
                    var reply=await dispatcher.InvokeAsync(()=>session.Call(name,args,ct),DispatcherPriority.Normal,ct).Task.Unwrap().ConfigureAwait(false);
                    List<object> body=[new{type="text",text=JsonSerializer.Serialize(reply.Value,AgentJson.Options)}];
                    foreach(byte[] bytes in reply.Images??[])
                        body.Add(new{type="image",mimeType=bytes[0]==0x89?"image/png":"image/jpeg",data=Convert.ToBase64String(bytes)});
                    return Result(new{content=body.ToArray()});
                }
                catch(Exception ex)
                {
                    string message=ex switch
                    {
                        OperationCanceledException=>"已停止。",
                        InvalidDataException or InvalidOperationException=>ex.Message,
                        _=>"操作未完成，请在 DogSC 中检查素材、时间范围和工具设置。"
                    };
                    return Result(new{isError=true,content=new[]{new{type="text",text=message}}});
                }
            default:return new{jsonrpc="2.0",id,error=new{code=-32601,message="Method not found"}};
        }
    }
    public void Dispose()
    {
        closing.Cancel();
        _=Completion.ContinueWith(_=>closing.Dispose(),TaskScheduler.Default);
    }
}
