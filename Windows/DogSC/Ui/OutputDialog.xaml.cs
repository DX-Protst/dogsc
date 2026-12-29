using System.Windows;
using System.Windows.Controls;

namespace DogSC.Windows;

internal partial class OutputDialog : Window
{
    private static readonly int[] Heights = [0,2160,1440,1080,720];
    private static readonly int[] Rates = [0,30,60];
    private static readonly int[] Qualities = [18,14,23];
    internal static readonly string[] Engines = ["自动 · 优先硬件","NVIDIA NVENC","AMD AMF","Intel QSV","CPU 软件编码"];
    private readonly Movie movie;
    public ExportOptions Options => new((FormatKind)Format.SelectedIndex,(EncoderKind)Hardware.SelectedIndex,
        Heights[Math.Max(0, Resolution.SelectedIndex)],Rates[Math.Max(0, Rate.SelectedIndex)],
        Qualities[Math.Max(0, Quality.SelectedIndex)]);

    public OutputDialog(Movie source, ExportOptions options)
    {
        movie=source;
        InitializeComponent();
        Details.Text=$"{source.Scenes.Length} 个片段    ·    {source.Length:0.00} 秒    ·    {source.Subtitles().Length} 条字幕";
        Hardware.ItemsSource=Engines;
        Hardware.SelectedIndex=(int)options.Encoder;
        Quality.ItemsSource=new[] {"高质量","精细画质 · 较大文件","紧凑 · 较小文件"};
        Quality.SelectedIndex=Math.Max(0,Array.IndexOf(Qualities,options.Quality));
        Resolution.ItemsSource=new[] {"首段原始尺寸","最高 2160p","最高 1440p","最高 1080p","最高 720p"};
        Resolution.SelectedIndex=Math.Max(0,Array.IndexOf(Heights,options.MaxHeight));
        Rate.ItemsSource=new[] {"跟随首段","30 fps","60 fps"};
        Rate.SelectedIndex=Math.Max(0,Array.IndexOf(Rates,options.FrameRate));
        Format.ItemsSource=new[] {"MP4 · H.264   兼容性优先","MP4 · HEVC   高压缩率","M4A · AAC   仅声音"};
        Format.SelectedIndex=(int)options.Format;
    }

    private void Refresh(object sender,SelectionChangedEventArgs e)
    {
        if (Format.SelectedIndex<0) return;
        bool video=Format.SelectedIndex!=2;
        VideoOptions.Visibility=video?Visibility.Visible:Visibility.Collapsed;
        var render=RenderPlan.Create(movie,Options);
        string audio=movie.HasAudio && !movie.Sound.Mute ? "AAC 立体声" : "无声";
        bool text=movie.View.ShowCaptions && movie.Scenes.Any(s=>s.Edit.Captions.Length>0);
        Summary.Text=video?$"{render.Width} × {render.Height}    ·    {render.Fps} fps    ·    {audio}\n"+
            (text?"字幕写入画面。":"") + "硬件不可用时会自动改用 CPU。":"仅导出混合后的声音。48 kHz，192 kbps。";
    }

    private void Confirm(object sender,RoutedEventArgs e)
    {
        if (Options.Format==FormatKind.Audio && (!movie.HasAudio || movie.Sound.Mute))
        {
            MessageBox.Show(this,"当前没有可导出的声音。请确认音轨和静音设置。","DogSC"); return;
        }
        DialogResult=true;
    }
}
