using System.Net;
using System.Net.Http;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace DogSC.Windows;

internal sealed record MediaSourceInfo(string Url,string SourceURL,string? LicenseURL,string UrlId,string Sha256,string FileDigest)
{
    internal const string CC0="https://creativecommons.org/publicdomain/zero/1.0/";
    internal void Validate(string path)
    {
        static bool Digest(string? value)=>value is {Length:64}&&value.All(char.IsAsciiHexDigit);
        if(!Digest(UrlId)||!Digest(Sha256)||!Digest(FileDigest)||Url==null||SourceURL==null||
           (Clip.Audio(path)?LicenseURL!=CC0:LicenseURL!=null||!Clip.Picture(path)))
            throw new InvalidDataException("网络素材的来源或校验信息有误。");
        foreach(string address in new[]{Url,SourceURL})
        {
            var uri=RemoteMedia.PublicUri(address);
            if(uri.Query!=""||uri.Fragment!="")throw new InvalidDataException("素材来源不能含临时查询参数或片段。");
        }
    }
}
internal sealed record MediaRequest(Uri Url,Uri Page,string? License,string Name)
{
    internal bool Sound=>License!=null;
    internal string Id=>Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(Url.AbsoluteUri)));
    internal static MediaRequest From(JsonElement args,bool sound)
    {
        var url=RemoteMedia.PublicUri(args.Text("url"));
        var page=RemoteMedia.PublicUri(args.Text("sourceURL"));
        string? license=null;
        if(sound)
        {
            if(!Uri.TryCreate(args.Text("licenseURL"),UriKind.Absolute,out var uri)||
                uri.Scheme is not ("https" or "http")||uri.UserInfo!=""||!uri.IsDefaultPort||
                uri.IdnHost is not ("creativecommons.org" or "www.creativecommons.org")||
                uri.AbsolutePath.Trim('/')!="publicdomain/zero/1.0")
                throw new InvalidDataException("音效需要已核实的 CC0 1.0 许可页面。");
            license=MediaSourceInfo.CC0;
        }
        string title=string.Concat(args.Text("name",max:160).Where(ch=>!char.IsControl(ch)&&
            !Path.GetInvalidFileNameChars().Contains(ch))).Trim(' ','.');
        if(title=="")title=sound?"音效":"图片";
        return new(url,page,license,title[..Math.Min(80,title.Length)]);
    }
}

internal sealed partial class RemoteMedia
{
    private readonly HttpMessageHandler? transport;
    internal RemoteMedia(HttpMessageHandler? transport=null)=>this.transport=transport;
    internal static bool PublicAddress(IPAddress ip)
    {
        if(ip.IsIPv4MappedToIPv6)ip=ip.MapToIPv4();
        if(IPAddress.IsLoopback(ip))return false;
        var b=ip.GetAddressBytes();
        if(ip.AddressFamily==AddressFamily.InterNetworkV6)
        {
            if((b[0]&0xe0)!=0x20||ip.ScopeId!=0)return false;
            if(b[0]==0x20&&b[1]==0x02)return false;
            return !(b[0]==0x20&&b[1]==1&&(b[2]==0||b[2]==0x0d&&b[3]==0xb8));
        }
        if(ip.AddressFamily!=AddressFamily.InterNetwork)return false;
        return b[0] is not (0 or 10 or 127 or >=224)&&
            !(b[0]==100&&b[1] is >=64 and <=127||b[0]==169&&b[1]==254||
              b[0]==172&&b[1] is >=16 and <=31||b[0]==192&&(b[1]==168||b[1]==0&&b[2] is 0 or 2||b[1]==88&&b[2]==99)||
              b[0]==198&&(b[1] is 18 or 19||b[1]==51&&b[2]==100)||b[0]==203&&b[1]==0&&b[2]==113||
              b is [168,63,129,16]);
    }
    internal static Uri PublicUri(string text)
    {
        if(text.Length>4096||!Uri.TryCreate(text,UriKind.Absolute,out var uri)||uri.Scheme!="https"||
            !string.IsNullOrEmpty(uri.UserInfo)||uri.Port<=0||text.Contains('\\')||text.Any(char.IsControl))
            throw new InvalidDataException("请提供无身份凭据的 HTTPS 直链和来源页。");
        string host=uri.IdnHost.TrimEnd('.');
        if(IPAddress.TryParse(host,out var ip)?!PublicAddress(ip):
            uri.HostNameType!=UriHostNameType.Dns||!host.Contains('.')||
            new[]{".local",".localhost",".internal",".home.arpa"}.Any(s=>host.EndsWith(s,StringComparison.OrdinalIgnoreCase)))
            throw new InvalidDataException("不能访问本机或内部网络地址。");
        return uri;
    }

    // Resolve and connect to the very same public addresses. The HTTP handler retains the
    // original host for TLS checks. Revalidate every Location before making another request.
    private static async ValueTask<Stream> Connect(SocketsHttpConnectionContext context,CancellationToken ct)
    {
        var endpoint=context.DnsEndPoint;
        var addresses=await Dns.GetHostAddressesAsync(endpoint.Host,ct).ConfigureAwait(false);
        if(addresses.Length==0||!addresses.All(PublicAddress))throw new HttpRequestException("素材服务器地址不可用。");
        var socket=new Socket(SocketType.Stream,ProtocolType.Tcp){NoDelay=true};
        try
        {
            await socket.ConnectAsync(addresses,endpoint.Port,ct).ConfigureAwait(false);
            return new NetworkStream(socket,true);
        }
        catch{socket.Dispose();throw;}
    }

    private async Task<byte[]> Download(MediaRequest request,CancellationToken ct)
    {
        using var deadline=CancellationTokenSource.CreateLinkedTokenSource(ct);
        deadline.CancelAfter(TimeSpan.FromSeconds(request.Sound?90:45));
        var token=deadline.Token;
        using var client=new HttpClient(transport??new SocketsHttpHandler
        {
            UseProxy=false,UseCookies=false,AllowAutoRedirect=false,ConnectCallback=Connect,
            MaxResponseHeadersLength=32,ConnectTimeout=TimeSpan.FromSeconds(12),Credentials=null
        },disposeHandler:transport==null);
        client.DefaultRequestHeaders.UserAgent.ParseAdd("DogSC-Windows/0.4.3");
        var url=request.Url;
        int max=(request.Sound?64:12)*1024*1024;
        try
        {
            for(int n=0;n<=5;n++)
            {
                using var response=await client.GetAsync(url,HttpCompletionOption.ResponseHeadersRead,token).ConfigureAwait(false);
                if((int)response.StatusCode is 301 or 302 or 303 or 307 or 308&&response.Headers.Location is {} location)
                {
                    url=PublicUri(new Uri(url,location).AbsoluteUri);
                    continue;
                }
                if(!response.IsSuccessStatusCode)throw new InvalidDataException($"素材下载失败（HTTP {(int)response.StatusCode}）。");
                if(response.Content.Headers.ContentLength>max)throw new InvalidDataException("网络素材过大。");
                await using var stream=await response.Content.ReadAsStreamAsync(token).ConfigureAwait(false);
                using var output=new MemoryStream();
                var buffer=new byte[65536];
                while(true)
                {
                    int read=await stream.ReadAsync(buffer,token).ConfigureAwait(false);
                    if(read==0)break;
                    if(output.Length+read>max)throw new InvalidDataException("网络素材过大。");
                    output.Write(buffer,0,read);
                }
                if(output.Length==0||response.Content.Headers.ContentLength is {} size&&size!=output.Length)
                    throw new InvalidDataException("网络素材为空或下载不完整。");
                return output.ToArray();
            }
            throw new InvalidDataException("素材服务器重定向次数过多。");
        }
        catch(OperationCanceledException)when(!ct.IsCancellationRequested){throw new TimeoutException("素材下载超时。");}
    }
}
