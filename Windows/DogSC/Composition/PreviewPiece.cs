using System.Runtime.InteropServices;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using SkiaSharp;

namespace DogSC.Windows;

/// <summary>Independently seekable JPEG frames. The mask permits clearing exactly the requested
/// part of a packet without cutting a new movie or perturbing neighbouring source times.</summary>
internal sealed record PreviewPiece(string FileName,int Width,int Height,PreviewBand All,int[] Starts,PreviewBand[] Visible)
{
    internal const int Signature=0x31505344,Header=5*sizeof(int);
    internal static PreviewPiece Read(string path,int w,int h,int total)
    {
        using var input=new FileStream(path,FileMode.Open,FileAccess.Read,FileShare.ReadWrite|FileShare.Delete);
        using var reader=new BinaryReader(input);
        if(reader.ReadInt32()!=Signature||reader.ReadInt32()!=w||reader.ReadInt32()!=h)throw new InvalidDataException();
        int first=reader.ReadInt32(),count=reader.ReadInt32();
        if(first<0||count is <1 or >180||first>total-count)throw new InvalidDataException();
        var visible=reader.ReadBytes(count);
        var offsets=new int[count+1];
        offsets[0]=Header+5*count;
        for(int i=0;i<count;i++)
        {
            int length=reader.ReadInt32();
            if(length is <16 or >10000000)throw new InvalidDataException();
            offsets[i+1]=offsets[i]+length;
        }
        if(input.Length!=offsets[^1]||visible.Length!=count)throw new InvalidDataException();
        var ranges=PreviewBand.Merge(Enumerable.Range(0,count).Where(i=>visible[i]==1)
            .Select(i=>new PreviewBand(first+i,first+i+1)));
        return new(path,w,h,new(first,first+count),offsets,ranges);
    }
    internal PreviewPiece? Clear(PreviewBand[] remove)
    {
        var ranges=PreviewBand.Minus(Visible,remove);
        if(Visible.SequenceEqual(ranges))return this;
        if(ranges.Length==0){TakeFiles.TryDelete(FileName);return null;}
        byte[] mask=new byte[All.Count];
        foreach(var range in ranges)Array.Fill(mask,(byte)1,range.First-All.First,range.Count);
        using var stream=new FileStream(FileName,FileMode.Open,FileAccess.Write,FileShare.Read|FileShare.Delete);
        stream.Position=Header;stream.Write(mask);
        return this with{Visible=ranges};
    }
    internal BitmapSource Decode(int frame)
    {
        int index=frame-All.First;
        using var stream=new FileStream(FileName,FileMode.Open,FileAccess.Read,FileShare.ReadWrite|FileShare.Delete);
        stream.Position=Starts[index];
        var bytes=new byte[Starts[index+1]-Starts[index]];
        stream.ReadExactly(bytes);
        using var data=SKData.CreateCopy(bytes);
        using var codec=SKCodec.Create(data);
        if(codec==null||codec.Info.Width!=Width||codec.Info.Height!=Height)throw new InvalidDataException();
        var info=new SKImageInfo(Width,Height,SKColorType.Bgra8888,SKAlphaType.Opaque);
        using var pixels=new SKBitmap(info);
        if(codec.GetPixels(info,pixels.GetPixels())!=SKCodecResult.Success)throw new InvalidDataException();
        var frameImage=BitmapSource.Create(Width,Height,96,96,PixelFormats.Bgr32,null,pixels.GetPixels(),info.BytesSize,info.RowBytes);
        frameImage.Freeze();return frameImage;
    }

    internal static async Task<PreviewPiece> Render(string folder,Movie film,MediaTools tools,PreviewBand band,int index,
        double offset,int width,int height,Action<int> progress,CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        Directory.CreateDirectory(folder);
        string file=Path.Combine(folder,Guid.NewGuid().ToString("N")+".preview");
        string partial=file+".partial";
        var part=new RenderPart(film.Scenes[index],index,band.Count,PreviewBand.Rate,(long)Math.Round(offset*PreviewBand.Rate));
        try
        {
            using(var stream=new FileStream(partial,FileMode.CreateNew,FileAccess.Write,FileShare.None,131072))
            {
                using var writer=new PacketWriter(stream,width,height,band,progress);
                await tools.ComposeAsync(writer,film,new(width,height,part.Fps,[part],part.Frames),part,token,
                    Math.Max(0,band.First/(double)PreviewBand.Rate-offset),origin:offset).ConfigureAwait(false);
                writer.Finish();
            }
            token.ThrowIfCancellationRequested();
            RenderStorage.Reserve(new FileInfo(partial).Length,folder);
            var ready=Read(partial,width,height,band.End);
            token.ThrowIfCancellationRequested();
            System.IO.File.Move(partial,file);
            return ready with{FileName=file};
        }
        finally{TakeFiles.TryDelete(partial);}
    }

    private sealed class PacketWriter:Stream
    {
        private readonly FileStream stream;
        private readonly SKImageInfo info;
        private readonly PreviewBand band;
        private readonly int[] sizes;
        private readonly Action<int> progress;
        private int current;
        internal PacketWriter(FileStream file,int w,int h,PreviewBand frames,Action<int> report)
        {
            stream=file;info=new(w,h,SKColorType.Bgra8888,SKAlphaType.Opaque);
            band=frames;sizes=new int[frames.Count];progress=report;
            stream.Position=Header+5*frames.Count;
        }
        public override ValueTask WriteAsync(ReadOnlyMemory<byte> buffer,CancellationToken cancellationToken=default)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if(buffer.Length!=info.BytesSize||!MemoryMarshal.TryGetArray(buffer,out var storage))throw new InvalidDataException();
            Write(storage.Array!,storage.Offset,storage.Count);return ValueTask.CompletedTask;
        }
        public override void Write(byte[] buffer,int offset,int count)
        {
            var pin=GCHandle.Alloc(buffer,GCHandleType.Pinned);
            try
            {
                using var image=SKImage.FromPixels(info,pin.AddrOfPinnedObject()+offset,info.RowBytes);
                using var encoded=image.Encode(SKEncodedImageFormat.Jpeg,94)??throw new InvalidDataException("无法写入预览帧。");
                encoded.SaveTo(stream);sizes[current++]=checked((int)encoded.Size);progress(current);
            }
            finally{pin.Free();}
        }
        internal void Finish()
        {
            if(current!=sizes.Length)throw new InvalidDataException("缺少预览帧。");
            stream.Position=0;
            using var writer=new BinaryWriter(stream,System.Text.Encoding.UTF8,true);
            writer.Write(Signature);writer.Write(info.Width);writer.Write(info.Height);writer.Write(band.First);writer.Write(band.Count);
            foreach(int _ in sizes)writer.Write((byte)1);
            foreach(int length in sizes)writer.Write(length);
        }
        public override bool CanRead=>false;
        public override bool CanSeek=>false;
        public override bool CanWrite=>true;
        public override long Length=>stream.Length;
        public override long Position{get=>stream.Position;set=>throw new NotSupportedException();}
        public override void Flush()=>stream.Flush();
        public override int Read(byte[] buffer,int offset,int count)=>throw new NotSupportedException();
        public override long Seek(long offset,SeekOrigin origin)=>throw new NotSupportedException();
        public override void SetLength(long value)=>throw new NotSupportedException();
    }
}
