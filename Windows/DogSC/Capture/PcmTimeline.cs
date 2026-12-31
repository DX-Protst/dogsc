using System.Buffers.Binary;
using System.Runtime.InteropServices;

namespace DogSC.Windows;

/// <summary>Clock-align an endpoint to its own start, leaving gaps for silence and capture stalls.</summary>
internal sealed class PcmTimeline : IDisposable
{
    private readonly FileStream file;
    private readonly int sampleRate, channels, outputChannels, bytesPerSample;
    private readonly bool floating;
    private readonly NarrationMeter? meter;
    private long frames, nextCheckpoint;
    private short[] converted = [];
    public long Frames => frames;

    public PcmTimeline(string path, int rate, int inputs, int bits, bool isFloat, bool voice,NarrationMeter? meter=null)
    {
        if (bits is not (16 or 24 or 32) || (isFloat && bits != 32) ||
            inputs is < 1 or > 32 || rate is < 8000 or > 768000)
            throw new InvalidDataException("音频设备的采样格式不受支持。");
        (sampleRate, channels, bytesPerSample, floating) = (rate, inputs, bits / 8, isFloat);
        this.meter=voice?meter:null;
        outputChannels = voice || inputs == 1 ? 1 : 2;
        file = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.Read, 65536);
        Checkpoint();
    }

    public float Push(ReadOnlySpan<byte> samples, double time, bool silent)
    {
        int stride = bytesPerSample * channels;
        int count = samples.Length / stride;
        long expected = (long)Math.Round(time * sampleRate);
        // Ignore normal packet jitter. Correct larger discontinuities instead of letting drift accumulate.
        if (expected > frames + sampleRate / 50) Pad(expected);
        int skip = expected < frames - sampleRate / 50 ? (int)Math.Min(count, frames - expected) : 0;
        if (skip >= count) return 0;
        if (silent)
        {
            meter?.Append([],frames,count-skip,sampleRate);
            Pad(frames + count - skip);
            return 0;
        }
        int size = (count - skip) * outputChannels;
        if (converted.Length < size) converted = new short[size];
        float peak = 0;
        int output = 0;
        for (int index = skip; index < count; index++)
        {
            var row = samples.Slice(index * stride, stride);
            float l = Sample(row), r = channels > 1 ? Sample(row[bytesPerSample..]) : l;
            if (channels >= 3)
            {
                // Conventional WAVEFORMATEXTENSIBLE order: L, R, C, LFE, back L, back R, side L, side R.
                float center = .7071f * Sample(row[(2 * bytesPerSample)..]);
                l += center;
                r += center;
                for (int i = 4; i < channels; i++)
                {
                    var value = .5f * Sample(row[(i * bytesPerSample)..]);
                    if (i % 2 == 0) l += value; else r += value;
                }
            }
            if (outputChannels == 1) l = (l + r) * .5f;
            peak = Math.Max(peak, Math.Max(Math.Abs(l), Math.Abs(r)));
            converted[output++] = Quantize(l);
            if (outputChannels == 2) converted[output++] = Quantize(r);
        }
        file.Write(MemoryMarshal.AsBytes(converted.AsSpan(0, size)));
        meter?.Append(converted.AsSpan(0,size),frames,count-skip,sampleRate);
        frames += count - skip;
        if (frames >= nextCheckpoint) Checkpoint();
        return Math.Min(1, peak);
    }

    private float Sample(ReadOnlySpan<byte> data)
    {
        if (floating)
        {
            float sample = BinaryPrimitives.ReadSingleLittleEndian(data);
            return float.IsFinite(sample) ? Math.Clamp(sample, -2f, 2f) : 0;
        }
        return bytesPerSample switch
        {
            2 => BinaryPrimitives.ReadInt16LittleEndian(data) / 32768f,
            3 => ((data[2] << 24) | (data[1] << 16) | (data[0] << 8)) / 2147483648f,
            _ => BinaryPrimitives.ReadInt32LittleEndian(data) / 2147483648f
        };
    }

    private static short Quantize(float sample) =>
        (short)Math.Clamp((int)MathF.Round(sample * 32768f), short.MinValue, short.MaxValue);

    public void Advance(double time)
    {
        long end = (long)Math.Round(time * sampleRate);
        if (end > frames + sampleRate / 50) Pad(end);
    }

    private void Pad(long end)
    {
        if (end <= frames) return;
        file.Position = 80 + end * outputChannels * 2 - 1;
        file.WriteByte(0);
        frames = end;
        if (frames >= nextCheckpoint) Checkpoint();
    }

    // Leave space for RF64's ds64 chunk so takes can safely exceed RIFF's 4 GiB size.
    // Update lengths periodically to keep interrupted sessions recoverable.
    private void Checkpoint()
    {
        long length = frames * outputChannels * 2;
        bool large = length + 72 >= uint.MaxValue;
        file.Position = 0;
        using var writer = new BinaryWriter(file, System.Text.Encoding.ASCII, true);
        writer.Write(large ? "RF64"u8 : "RIFF"u8);
        writer.Write(large ? uint.MaxValue : (uint)(length + 72));
        writer.Write("WAVE"u8);
        writer.Write(large ? "ds64"u8 : "JUNK"u8);
        writer.Write(28);
        writer.Write(length + 72);
        writer.Write(length);
        writer.Write(frames);
        writer.Write(0);
        writer.Write("fmt "u8);
        writer.Write(16);
        writer.Write((short)1);
        writer.Write((short)outputChannels);
        writer.Write(sampleRate);
        writer.Write(sampleRate * outputChannels * 2);
        writer.Write((short)(outputChannels * 2));
        writer.Write((short)16);
        writer.Write("data"u8);
        writer.Write(large ? uint.MaxValue : (uint)length);
        writer.Flush();
        file.Position = length + 80;
        nextCheckpoint = frames + 2L * sampleRate;
    }

    public void Dispose()
    {
        try { Checkpoint(); }
        finally { file.Dispose(); }
    }
}
