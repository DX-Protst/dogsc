using System;
using System.IO;
using System.Linq;

namespace DogSC.Windows;

public static class MacClickTests
{
    public static void Run()
    {
        var root = Directory.CreateTempSubdirectory("dogsc-clicks-");
        try
        {
            var package = root.CreateSubdirectory("测试 01.dogscproject");
            var media = package.CreateSubdirectory("media");
            string track = Path.Combine(package.CreateSubdirectory("events").FullName, "pointer.jsonl");
            string mp4 = Create(media, "screen-0001.mp4");
            string mov = Create(media, "screen-0001.mov");
            Check(mp4);

            const string left = """{"cursorAssetID":"arrow","kind":"leftClick","location":{"x":0.25,"y":0.75},"modifiers":[],"time":1.5}""";
            const string right = """{"kind":"rightClick","location":{"x":1,"y":0},"time":0}""";
            const string stop = """{"time":9,"location":{"x":0,"y":1},"kind":"leftClick"}""";
            File.WriteAllText(track, stop);
            Check(mp4);
            File.WriteAllText(track, string.Join("\r\n",
                left,
                """{"kind":"move","location":{"x":0,"y":1},"time":10}""",
                """{"kind":"leftClick","location":{"x":2,"y":0},"time":0}""",
                """{"kind":"rightClick","location":{"x":0,"y":0},"time":1e999}""",
                """{"kind":"leftClick","location":null,"time":0}""",
                """{"kind":"leftClick","location":{"x":"0","y":0},"time":0}""",
                """{"kind":"leftClick","location":{"x":0,"y":0},"time":-1}""",
                """{"kind":"leftClick","time":""",
                new string('a', 150_000),
                stop, right));
            var expected = new[] { new ClickPoint(0, 1, 0), new ClickPoint(1.5, .25, .75) };
            Check(mp4, expected);
            Check(mov, expected);
            Check(Create(media, "screen-0002.mp4"));
            Check(Create(package, "screen-0001.mp4"));
            Check(Create(root.CreateSubdirectory("media"), "screen-0001.mp4"));
            File.WriteAllText(track, new string(' ', 65530) + "\n" + left + "\n" + stop);
            Check(mp4, expected[1]);
        }
        finally { root.Delete(recursive: true); }

        static string Create(DirectoryInfo directory, string name)
        {
            string path = Path.Combine(directory.FullName, name);
            File.WriteAllBytes(path, []);
            return path;
        }

        static void Check(string path, params ClickPoint[] expected)
        {
            if (!MacClickTrack.ReadForVideo(path).SequenceEqual(expected))
                throw new InvalidOperationException($"Unexpected imported Mac clicks for {path}");
        }
    }
}
