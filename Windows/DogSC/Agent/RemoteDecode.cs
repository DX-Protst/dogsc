using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using System.Xml;
using System.Xml.Linq;
using SkiaSharp;

namespace DogSC.Windows;

internal sealed partial class RemoteMedia
{
    private static InvalidDataException BadPicture()=>new("请使用独立的 SVG，或 4800 万像素以内的 PNG、JPEG、WebP 图片。");
    private static string Raster(byte[] bytes)
    {
        using var data=SKData.CreateCopy(bytes);
        using var codec=SKCodec.Create(data)??throw BadPicture();
        var suffix=codec.EncodedFormat switch
        {
            SKEncodedImageFormat.Png=>".png",SKEncodedImageFormat.Jpeg=>".jpg",SKEncodedImageFormat.Webp=>".webp",
            _=>throw BadPicture()
        };
        var info=codec.Info;
        if(info.Width<2||info.Height<2||(long)info.Width*info.Height>48_000_000)throw BadPicture();
        using var bmp=new SKBitmap(new SKImageInfo(info.Width,info.Height,SKColorType.Bgra8888,SKAlphaType.Premul));
        if(bmp.GetPixels()==0||codec.GetPixels(bmp.Info,bmp.GetPixels())!=SKCodecResult.Success)throw BadPicture();
        return suffix;
    }
    private static async Task<byte[]> Svg(byte[] bytes,CancellationToken ct)
    {
        if(bytes.Length>2*1024*1024)throw BadPicture();
        try
        {
            string xml=new UTF8Encoding(false,true).GetString(bytes).TrimStart('\uFEFF');
            using var reader=XmlReader.Create(new StringReader(xml),new XmlReaderSettings
                {DtdProcessing=DtdProcessing.Prohibit,XmlResolver=null,MaxCharactersInDocument=2*1024*1024});
            var doc=XDocument.Load(reader);
            if(doc.Root is not {} root||root.Name!=XName.Get("svg","http://www.w3.org/2000/svg")||
                doc.DescendantNodes().OfType<XProcessingInstruction>().Any())throw BadPicture();
            foreach(var node in root.DescendantsAndSelf())
            {
                if(node.Name.LocalName.ToLowerInvariant() is "image" or "script" or "foreignobject" or "feimage"||
                    node.Attributes().Any(a=>a.Name.LocalName.Equals("href",StringComparison.OrdinalIgnoreCase)&&
                    !a.Value.Trim().StartsWith('#')||a.Name.LocalName.StartsWith("on",StringComparison.OrdinalIgnoreCase)))throw BadPicture();
            }
            foreach(var css in root.DescendantsAndSelf().SelectMany(e=>e.Attributes().Select(a=>a.Value))
                .Concat(root.Descendants().Where(e=>e.Name.LocalName=="style").Select(e=>e.Value)))
            {
                if(css.Contains("@import",StringComparison.OrdinalIgnoreCase)||css.Contains('\\'))throw BadPicture();
                foreach(Match link in Regex.Matches(css,@"url\s*\(([^)]*)\)",RegexOptions.IgnoreCase|RegexOptions.NonBacktracking))
                    if(!link.Groups[1].Value.Trim(' ','\t','\r','\n','\'','"').StartsWith('#'))throw BadPicture();
            }
            static double V(string? s)=>double.TryParse(s?.Trim().Replace("px",""),NumberStyles.Float,
                CultureInfo.InvariantCulture,out double n)&&double.IsFinite(n)&&n>0?n:0;
            double w=V(root.Attribute("width")?.Value),h=V(root.Attribute("height")?.Value);
            if((w<=0||h<=0)&&root.Attribute("viewBox") is {} view)
            {
                var parts=Regex.Split(view.Value.Trim(),@"[\s,]+");
                if(parts.Length==4){w=V(parts[2]);h=V(parts[3]);}
            }
            if(w<=0||h<=0)throw BadPicture();
            double size=Math.Max(w,h);
            return await MotionDocument.RasterizeIcon(bytes,Math.Max(2,(int)Math.Round(w/size*1024)),
                Math.Max(2,(int)Math.Round(h/size*1024)),ct).ConfigureAwait(false);
        }
        catch(Exception e)when(e is XmlException or DecoderFallbackException){throw BadPicture();}
    }

    private static (string suffix,string format) Audio(ReadOnlySpan<byte> bytes)
    {
        if(bytes.Length>=12)
        {
            if(bytes.StartsWith("fLaC"u8))return (".flac","flac");
            if(bytes.StartsWith("caff"u8))return (".caf","caf");
            if(bytes.StartsWith("FORM"u8)&&(bytes[8..].StartsWith("AIFF"u8)||bytes[8..].StartsWith("AIFC"u8)))return (".aiff","aiff");
            if((bytes.StartsWith("RIFF"u8)||bytes.StartsWith("RF64"u8))&&bytes[8..].StartsWith("WAVE"u8))return (".wav","wav");
            if(bytes[4..].StartsWith("ftyp"u8))return (".m4a","mov");
            if(bytes[0]==0xff&&(bytes[1]&0xf6)==0xf0)return (".aac","aac");
            if(bytes.StartsWith("ID3"u8)||bytes[0]==0xff&&(bytes[1]&0xe0)==0xe0)return (".mp3","mp3");
        }
        throw new InvalidDataException("请选择 MP3、WAV、M4A、AIFF、AAC、CAF 或 FLAC 格式的 CC0 音效直链。");
    }

    private sealed record Downloaded(string Path,MediaSourceInfo Source,double? Duration);
    private static string Hash(byte[] bytes)=>Convert.ToHexString(SHA256.HashData(bytes));
    private async Task<Downloaded> Fetch(MediaRequest request,string folder,CancellationToken ct)
    {
        byte[] bytes=await Download(request,ct).ConfigureAwait(false);
        string digest=Hash(bytes);
        ct.ThrowIfCancellationRequested();
        string suffix,format="";
        if(request.Sound)(suffix,format)=Audio(bytes);
        else
        {
            if(Encoding.UTF8.GetString(bytes.AsSpan(0,Math.Min(1024,bytes.Length))).TrimStart('\uFEFF',' ','\t','\r','\n').StartsWith('<'))
                bytes=await Svg(bytes,ct).ConfigureAwait(false);
            suffix=Raster(bytes);
        }
        string path=Path.Combine(folder,"media"+suffix);
        await System.IO.File.WriteAllBytesAsync(path,bytes,ct).ConfigureAwait(false);
        double? seconds=null;
        if(request.Sound)
        {
            var tools=MediaTools.Find();
            await MediaTools.RunAsync(tools.FFmpeg,["-v","error","-xerror","-nostdin","-protocol_whitelist","file",
                "-f",format,"-i",path,"-map","0:a:0","-t","0.25","-f","null","-"],_=>{},ct).ConfigureAwait(false);
            seconds=await tools.AudioDurationAsync(path,ct).ConfigureAwait(false);
        }
        var source=new MediaSourceInfo(request.Url.GetLeftPart(UriPartial.Path),request.Page.GetLeftPart(UriPartial.Path),
            request.License,request.Id,digest,Hash(bytes));
        return new(path,source,seconds);
    }
}
