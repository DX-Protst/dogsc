using System.IO.Compression;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace DogSC.Windows;

internal enum PointerRole:byte { Arrow,Hand,IBeam,Cross,No,Move,Hidden }
internal enum PointerStyle { Rounded,Automatic,Orbit,Glove,Puppy,Rabbit,Lantern,Fir,Pencil,Arcade }
internal enum PointerMotion { Smooth,Medium,Rapid,None }
internal enum ClickEffect { Ripple,Glow,Pulse,Burst,None }
internal enum HintKind:byte { Typing,Copy,Cut,Paste,SelectAll,Find,Save,Undo,Redo }
internal readonly record struct PointerFrame(double Time,double X,double Y,PointerRole Role=PointerRole.Arrow,bool Down=false,bool Click=false);
internal readonly record struct HintBeat(double Time,HintKind Kind);
internal sealed record PointerLook(bool Visible=true,PointerStyle Style=PointerStyle.Rounded,bool White=false,
    double Size=1.3,bool HideIdle=false,double Idle=1.2,PointerMotion Motion=PointerMotion.Smooth,
    double Swing=2,bool Press=true,ClickEffect Effect=ClickEffect.Ripple,string Tint="1560CF",
    double ClickOpacity=.8,double ClickScale=1,double Blur=0);
internal sealed record HintLook(bool Visible=true,double Size=1,double Background=.81,double Opacity=1);
internal readonly record struct HintBlock(double Start,double End,HintKind Kind,bool Hidden=false,bool Muted=false)
{
    public string Label=>Kind switch
    {
        HintKind.Copy=>"Ctrl  C", HintKind.Cut=>"Ctrl  X",HintKind.Paste=>"Ctrl  V",HintKind.SelectAll=>"Ctrl  A",
        HintKind.Find=>"Ctrl  F",HintKind.Save=>"Ctrl  S",HintKind.Undo=>"Ctrl  Z",HintKind.Redo=>"Ctrl  Y",_=>"正在输入"
    };
    public bool Covers(double instant)=>instant>=Start&&instant<End;
}

/// Sampling stores only normalized positions, cursor roles and anonymous editing hints.
/// A bounded, compressed representation keeps high-rate movement portable inside a project.
[JsonConverter(typeof(InputTrackConverter))]
internal sealed record InputTrack(PointerFrame[] Pointer,HintBeat[] Beats)
{
    public const int MaxPointer=2_000_000,MaxHints=500_000;
    public HintBlock[] Groups(double length)
    {
        var hints=new List<HintBlock>();
        foreach(var beat in Beats)
        {
            if(beat.Time>=length)break;
            var next=new HintBlock(beat.Time,Math.Min(length,beat.Time+1.25),beat.Kind);
            if(hints.Count>0)
            {
                var previous=hints[^1];
                if(beat.Kind==HintKind.Typing && previous.Kind==beat.Kind && beat.Time<=previous.End+.55)
                {
                    hints[^1]=previous with{End=next.End};continue;
                }
                if(previous.End>beat.Time)hints[^1]=previous with {End=beat.Time};
            }
            hints.Add(next);
        }
        return hints.Where(h=>h.End>h.Start).ToArray();
    }

    public static string FileFor(string video)=>Path.ChangeExtension(video,".doginput");
    public async Task SaveAsync(string video,CancellationToken ct=default)
    {
        await ProjectFile.WriteAtomicAsync(FileFor(video),stream=>JsonSerializer.SerializeAsync(stream,this,cancellationToken:ct),false,ct);
    }
    public static InputTrack? Read(string video)
    {
        var file=new FileInfo(FileFor(video));
        if(!file.Exists||file.Length>48*1024*1024||file.Attributes.HasFlag(FileAttributes.ReparsePoint))return null;
        using var input=file.OpenRead();
        return JsonSerializer.Deserialize<InputTrack>(input);
    }
}

internal sealed class InputTrackConverter:JsonConverter<InputTrack>
{
    public override InputTrack Read(ref Utf8JsonReader reader,Type type,JsonSerializerOptions options)
    {
        if(reader.TokenType!=JsonTokenType.String||reader.ValueSpan.Length>48*1024*1024)throw new JsonException("输入轨道无效。");
        try
        {
            using var raw=new MemoryStream(reader.GetBytesFromBase64());
            using var stream=new BrotliStream(raw,CompressionMode.Decompress);
            using var data=new BinaryReader(stream);
            byte version=data.ReadByte();
            int count=data.ReadInt32(),hintCount=data.ReadInt32();
            if(version!=1||count is <0 or >InputTrack.MaxPointer||hintCount is <0 or >InputTrack.MaxHints)
                throw new JsonException("输入轨道数量无效。");
            var pointer=new PointerFrame[count];
            var hints=new HintBeat[hintCount];
            double last=0;
            for(int i=0;i<count;i++)
            {
                double t=data.ReadInt32()/1000d;
                double x=data.ReadUInt16()/65535d,y=data.ReadUInt16()/65535d;
                byte flags=data.ReadByte();
                var role=(PointerRole)(flags&0x3f);
                if(!Enum.IsDefined(role)||t<last||t>86401)throw new JsonException("鼠标轨道无效。");
                pointer[i]=new(t,x,y,role,(flags&64)!=0,(flags&128)!=0);
                last=t;
            }
            last=0;
            for(int i=0;i<hintCount;i++)
            {
                double t=data.ReadInt32()/1000d;
                var kind=(HintKind)data.ReadByte();
                if(!Enum.IsDefined(kind)||t<last||t>86401)throw new JsonException("操作提示无效。");
                hints[i]=new(t,kind);last=t;
            }
            if(stream.ReadByte()!=-1)throw new JsonException("操作轨道超出边界。");
            return new(pointer,hints);
        }
        catch(Exception ex) when(ex is EndOfStreamException or FormatException or InvalidDataException or InvalidOperationException)
        {throw new JsonException("录制操作轨道已损坏。",ex);}
    }
    public override void Write(Utf8JsonWriter writer,InputTrack value,JsonSerializerOptions options)
    {
        if(value.Pointer.Length>InputTrack.MaxPointer||value.Beats.Length>InputTrack.MaxHints)throw new JsonException("输入轨道过长。");
        using var root=new MemoryStream();
        using(var packed=new BrotliStream(root,CompressionLevel.Fastest,true))
        using(var data=new BinaryWriter(packed))
        {
            data.Write((byte)1);data.Write(value.Pointer.Length);data.Write(value.Beats.Length);
            foreach(var point in value.Pointer)
            {
                data.Write(checked((int)Math.Round(point.Time*1000)));
                data.Write((ushort)Math.Round(Math.Clamp(point.X,0,1)*65535));
                data.Write((ushort)Math.Round(Math.Clamp(point.Y,0,1)*65535));
                data.Write((byte)((int)point.Role+(point.Down?64:0)+(point.Click?128:0)));
            }
            foreach(var hint in value.Beats)
            {
                data.Write(checked((int)Math.Round(hint.Time*1000)));
                data.Write((byte)hint.Kind);
            }
        }
        writer.WriteBase64StringValue(root.GetBuffer().AsSpan(0,(int)root.Length));
    }
}
