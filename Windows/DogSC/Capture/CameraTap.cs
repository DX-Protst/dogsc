using System.Buffers.Binary;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace DogSC.Windows;

/// The recording process has a second, scaled output. Consuming it never waits on the dispatcher.
/// The header of each BMP carries the actual source aspect. No temporary file or second device open.
internal sealed class CameraTap
{
    private readonly object sync=new();
    private byte[] pixels=[];
    private int width,height;
    private long sequence,shown;
    private WriteableBitmap? frame;

    internal static string[] Output(double beauty,int size=512,string? crop=null)
    {
        var filter=$"fps=20,scale={size}:{size}:force_original_aspect_ratio=decrease:force_divisible_by=2";
        if(crop!=null)filter=crop+","+filter;
        if(beauty>0)filter+=","+CaptureTarget.BeautyFilter(beauty);
        return ["-map","0:v:0","-an","-vf",filter,"-c:v","bmp","-threads","1","-pix_fmt","bgra","-f","image2pipe","pipe:1"];
    }

    internal async Task DrainAsync(Stream stream,CancellationToken ct=default)
    {
        var header=new byte[54];
        byte[] buffer=[];
        while(await stream.ReadAsync(header.AsMemory(0,1),ct).ConfigureAwait(false)>0)
        {
            await stream.ReadExactlyAsync(header.AsMemory(1),ct).ConfigureAwait(false);
            int Number(int offset)=>BinaryPrimitives.ReadInt32LittleEndian(header.AsSpan(offset));
            int total=Number(2),offset=Number(10),w=Number(18),h=Number(22);
            if(header[0]!='B'||header[1]!='M'||w is <1 or >2048||h is <1 or >2048||
               header[28]!=32||Number(30)!=0||offset is <54 or >256||total!=w*h*4+offset)
                throw new InvalidDataException("相机预览数据不完整。");
            if(buffer.Length!=total-54)buffer=new byte[total-54];
            await stream.ReadExactlyAsync(buffer,ct).ConfigureAwait(false);
            lock(sync)
            {
                if(pixels.Length!=w*h*4)pixels=new byte[w*h*4];
                width=w;height=h;
                for(int y=0;y<h;y++)Buffer.BlockCopy(buffer,offset-54+y*w*4,pixels,(h-1-y)*w*4,w*4);
                sequence++;
            }
        }
    }

    // UI thread. Rendering can skip old frames when the UI is busy.
    internal BitmapSource? Newest()
    {
        lock(sync)
        {
            if(shown==sequence)return frame;
            if(frame==null||frame.PixelWidth!=width||frame.PixelHeight!=height)
                frame=new(width,height,96,96,PixelFormats.Bgr32,null);
            frame.WritePixels(new Int32Rect(0,0,width,height),pixels,width*4,0);
            shown=sequence;
            return frame;
        }
    }
}
