using System;
using System.Collections.Generic;
using System.Linq;

namespace DogSC.Windows;

/// <summary>Seconds from the start of the source, and fractions of its width and height from top left.</summary>
public readonly record struct ClickPoint(double Time, double X, double Y);

/// <summary>Source viewport: center (X, Y), width and height each 1 / Scale of the recording.</summary>
public readonly record struct ZoomFrame(double Scale, double X, double Y);

/// <summary>
/// Click-only port of RecorderCore/AutoZoomPlanner.swift and ZoomAnimation.swift.
/// Input excludes recorder controls. A hotkey stop has no click to discard.
/// Without a pointer track, we pan between stable click regions and do not
/// extend the hold for subsequent cursor movement.
/// </summary>
public sealed class ZoomPlan
{
    private const double Transition = 0.7, Hold = 0.9, GroupGap = 1.4, Anticipation = 0.18;
    private static readonly ZoomFrame Overview = new(1, 0.5, 0.5);
    private readonly record struct Focus(double Start, double X, double Y);
    private sealed record Shot(double Start, double HoldEnd, double End, Focus[] Regions);
    private readonly Shot[] shots;
    private readonly double scale;

    private ZoomPlan(Shot[] shots, double scale) => (this.shots, this.scale) = (shots, scale);

    /// <summary>Number of zooms. A continuous zoom can contain several pans.</summary>
    public int Count => shots.Length;
    internal IEnumerable<(double Start,double End,double X,double Y,double Release)> Ranges() =>
        shots.Select(s=>(s.Start,s.End,s.Regions[0].X,s.Regions[0].Y,s.End-s.HoldEnd));

    public static ZoomPlan Create(IReadOnlyList<ClickPoint> clicks, double duration, double maxScale = 1.6)
    {
        if (!double.IsFinite(duration) || duration <= 0 || !double.IsFinite(maxScale) || maxScale <= 1)
            return new([], 1);

        double scale = Math.Min(maxScale, 6);
        var ordered = clicks.Where(c => c.Time >= 0 && c.Time < duration &&
                                         c.X is >= 0 and <= 1 && c.Y is >= 0 and <= 1)
                            .OrderBy(c => c.Time).ToArray();
        var shots = new List<Shot>();
        for (int first = 0; first < ordered.Length;)
        {
            int last = first;
            while (last + 1 < ordered.Length && ordered[last + 1].Time - ordered[last].Time <= GroupGap)
                last++;

            double earliest = shots.Count == 0 ? 0 : shots[^1].End;
            double start = Math.Max(earliest, ordered[first].Time - Transition * Anticipation);
            var regions = GroupRegions(ordered.AsSpan(first, last - first + 1), start, scale);
            double holdEnd = Math.Min(duration, Math.Max(ordered[last].Time + Hold, regions[^1].Start + Transition));
            if (holdEnd - start > 0.01)
                shots.Add(new(start, holdEnd, Math.Min(duration, holdEnd + Transition), regions));
            first = last + 1;
        }
        return new(shots.ToArray(), scale);
    }

    private static Focus[] GroupRegions(ReadOnlySpan<ClickPoint> clicks, double start, double scale)
    {
        var regions = new List<Focus>();
        double inset = Math.Max(0.12, 0.5 / scale);
        for (int i = 0; i < clicks.Length;)
        {
            var first = clicks[i++];
            double minX = first.X, maxX = first.X, minY = first.Y, maxY = first.Y;
            // Group by total bounds, not pairwise distance: a slow sequence
            // of clicks can still walk all the way across the display.
            while (i < clicks.Length)
            {
                var next = clicks[i];
                if (Math.Max(maxX, next.X) - Math.Min(minX, next.X) > 0.50 / scale ||
                    Math.Max(maxY, next.Y) - Math.Min(minY, next.Y) > 0.70 / scale)
                    break;
                minX = Math.Min(minX, next.X);
                maxX = Math.Max(maxX, next.X);
                minY = Math.Min(minY, next.Y);
                maxY = Math.Max(maxY, next.Y);
                i++;
            }
            if (regions.Count > 0)
                start = Math.Max(first.Time - Transition, regions[^1].Start + 0.16);
            regions.Add(new(start, Math.Clamp((minX + maxX) / 2, inset, 1 - inset),
                                   Math.Clamp((minY + maxY) / 2, inset, 1 - inset)));
        }
        return regions.ToArray();
    }

    public ZoomFrame At(double time)
    {
        if (!double.IsFinite(time)) return Overview;
        int index = ActiveIndex(shots, time, static shot => shot.Start);
        if (index < 0 || time > shots[index].End) return Overview;

        var shot = shots[index];
        double strength = time <= shot.HoldEnd
            ? Spring((time - shot.Start) / Math.Min(Transition, shot.HoldEnd - shot.Start))
            : 1 - Spring((time - shot.HoldEnd) / (shot.End - shot.HoldEnd));

        var regions = shot.Regions;
        int i = ActiveIndex(regions, Math.Min(time, shot.HoldEnd), static region => region.Start);
        var target = regions[i];
        double x = target.X, y = target.Y;
        if (i > 0)
        {
            var previous = regions[i - 1];
            double nextStart = i + 1 < regions.Length ? regions[i + 1].Start : shot.HoldEnd;
            double span = Math.Min(Transition, Math.Min(shot.HoldEnd, nextStart) - target.Start);
            double pan = span > 0 ? Spring((time - target.Start) / span) : 0;
            x = previous.X + (x - previous.X) * pan;
            y = previous.Y + (y - previous.Y) * pan;
        }

        // As in ZoomViewportTransform, interpolate the transform from the
        // overview to the legal full-zoom crop, keeping its optical pivot fixed.
        double z = 1 + (scale - 1) * strength;
        double weight = scale * strength / z;
        double edge = 0.5 / z;
        double Center(double focus) => Math.Clamp(0.5 + (focus - 0.5) * weight, edge, 1 - edge);
        return new(z, Center(x), Center(y));
    }

    private static int ActiveIndex<T>(T[] values, double time, Func<T, double> start)
    {
        int lo = 0, hi = values.Length;
        while (lo < hi)
        {
            int mid = lo + (hi - lo) / 2;
            if (start(values[mid]) <= time) lo = mid + 1;
            else hi = mid;
        }
        return lo - 1;
    }

    // ZoomInterpolator.springProgress with the default MotionStyle parameters.
    internal static double Spring(double t)
    {
        if (t <= 0 || t >= 1) return Math.Clamp(t, 0, 1);
        const double mass = 2.4, stiffness = 210, damping = 42, duration = 0.72;
        const double decay = damping / (2 * mass);
        double frequency = Math.Sqrt(stiffness / mass - decay * decay);
        double Response(double s) => 1 - Math.Exp(-decay * s) *
            (Math.Cos(frequency * s) + decay / frequency * Math.Sin(frequency * s));
        return Math.Clamp(Response(t * duration) / Response(duration), 0, 1);
    }
}
