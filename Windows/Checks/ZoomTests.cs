using System;
using DogSC.Windows;

public static class ZoomTests
{
    public static void Run()
    {
        static void Check(bool passed, string message)
        {
            if (!passed) throw new InvalidOperationException("ZoomPlan: " + message);
        }
        static bool Near(double a, double b) => Math.Abs(a - b) < 1e-8;
        var overview = new ZoomFrame(1, 0.5, 0.5);
        Check(ZoomPlan.Create([], 4).At(1) == overview, "empty track");
        var single = ZoomPlan.Create([new(1, 0, 1)], 4);
        Check(single.Count == 1, "retain the last content click");
        Check(single.At(0.87) == overview, "before anticipation");
        // Halfway through the original 0.7 s spring, using the Swift default parameters.
        Check(Near(single.At(1 - 0.7 * 0.18 + 0.35).Scale, 1.528356678047624), "entry response");
        var held = single.At(1.8);
        Check(Near(held.Scale, 1.6) && Near(held.X, 0.3125) && Near(held.Y, 0.6875), "edge clamp");
        Check(Near(single.At(2.25).Scale, 1.071643321952376), "exit response");
        Check(single.At(2.61) == overview, "overview restored");

        var grouped = ZoomPlan.Create([new(2.4, 0.95, 0.5), new(1.3, 0.48, 0.5),
            new(1, 0.32, 0.5), new(5, 0.6, 0.5)], 7);
        Check(grouped.Count == 2, "separate interaction bursts");
        Check(Near(grouped.At(1.65).X, 0.4), "stable bounding-box focus");
        var pan = grouped.At(2.0);
        Check(Near(pan.Scale, 1.6) && pan.X is > 0.4 and < 0.6875, "pan without zoom reset");
        Check(Near(grouped.At(2.5).X, 0.6875), "second region");
        Check(grouped.At(4.1) == overview, "gap between interactions");

        var clipped = ZoomPlan.Create([new(0.1, 0, 0), new(0.15, 1, 1), new(0.2, 0, 1),
            new(0.25, 1, 0), new(0.3, 1, 1)], 0.5, 6);
        Check(clipped.Count == 1 && clipped.At(0.51) == overview, "recording boundary");
        for (int i = 0; i <= 500; i++)
        {
            var f = clipped.At(i / 1000.0);
            double half = 0.5 / f.Scale;
            Check(f.Scale is >= 1 and <= 6 && f.X >= half && f.X <= 1 - half &&
                  f.Y >= half && f.Y <= 1 - half, "crop always inside source");
        }
        Check(ZoomPlan.Create([new(-1, 0, 0), new(double.NaN, 0, 0), new(0, double.NaN, 0),
            new(5, 1, 1), new(0.4, -1, 1)], 5).Count == 0, "invalid or out-of-range clicks");
        Check(ZoomPlan.Create([new(1, 0, 0)], 2, 1).Count == 0, "zoom disabled");
    }
}
