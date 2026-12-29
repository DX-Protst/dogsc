using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;

namespace DogSC.Windows;

/// <summary>Read raw, unedited clicks beside a user-selected Mac screen recording.</summary>
public static class MacClickTrack
{
    public static IReadOnlyList<ClickPoint> ReadForVideo(string videoPath)
    {
        if (!File.Exists(videoPath)) return [];
        try
        {
            // RecordingRun.swift and ProjectStore.swift define these fixed paths.
            // Never open references from a project's editable manifest.
            var video = new FileInfo(videoPath);
            var media = video.Directory;
            var package = media?.Parent;
            const StringComparison cmp = StringComparison.OrdinalIgnoreCase;
            if (package == null || !package.Name.EndsWith(".dogscproject", cmp) ||
                !media!.Name.Equals("media", cmp) ||
                !(video.Name.Equals("screen-0001.mp4", cmp) || video.Name.Equals("screen-0001.mov", cmp)))
                return [];

            var events = new DirectoryInfo(Path.Combine(package.FullName, "events"));
            var track = new FileInfo(Path.Combine(events.FullName, "pointer.jsonl"));
            if (!events.Exists || events.Attributes.HasFlag(FileAttributes.ReparsePoint) ||
                !track.Exists || track.Attributes.HasFlag(FileAttributes.ReparsePoint))
                return [];

            using var input = track.OpenRead();
            if (input.Length > 256L * 1024 * 1024) return [];
            var clicks = new List<ClickPoint>();
            // Bound memory even if a damaged track contains no newlines.
            var buffer = new byte[65536];
            int pending = 0;
            bool skipping = false;
            while (true)
            {
                int read = input.Read(buffer, pending, buffer.Length - pending);
                int length = pending + read;
                int start = 0;
                while (start < length)
                {
                    int size = buffer.AsSpan(start, length - start).IndexOf((byte)'\n');
                    if (size < 0 && read != 0) break;
                    if (size < 0) size = length - start;
                    if (!skipping && Parse(buffer.AsMemory(start, size)) is ClickPoint click)
                    {
                        if (clicks.Count == 100_000) return [];
                        clicks.Add(click);
                    }
                    skipping = false;
                    start += size + 1;
                }
                if (read == 0) break;
                pending = length - start;
                if (pending == buffer.Length)
                {
                    skipping = true;
                    pending = 0;
                }
                buffer.AsSpan(start, pending).CopyTo(buffer);
            }

            // Mirror AutoZoomPlanner: sort stably, then discard the stop click once.
            return clicks.OrderBy(c => c.Time).SkipLast(1).ToArray();
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return []; // An optional track must not block opening the video.
        }
    }

    private static ClickPoint? Parse(ReadOnlyMemory<byte> line)
    {
        // PointerEventJSONLSerializer emits literal kinds. Avoid parsing moves at 240 Hz.
        if (line.Span.IndexOf("Click\""u8) < 0) return null;
        try
        {
            using var doc = JsonDocument.Parse(line);
            var row = doc.RootElement;
            if (row.ValueKind != JsonValueKind.Object ||
                !row.TryGetProperty("kind", out var kind) || kind.ValueKind != JsonValueKind.String ||
                !(kind.ValueEquals("leftClick") || kind.ValueEquals("rightClick")) ||
                !Number(row, "time", out double t) || t < 0 ||
                !row.TryGetProperty("location", out var p) || p.ValueKind != JsonValueKind.Object ||
                !Number(p, "x", out double x) || x is < 0 or > 1 ||
                !Number(p, "y", out double y) || y is < 0 or > 1)
                return null;
            return new ClickPoint(t, x, y);
        }
        catch (JsonException) { return null; }

        static bool Number(JsonElement row, string name, out double value)
        {
            value = 0;
            return row.TryGetProperty(name, out var field) && field.ValueKind == JsonValueKind.Number &&
                   field.TryGetDouble(out value) && double.IsFinite(value);
        }
    }
}
