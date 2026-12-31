using System.Windows.Media;

namespace DogSC.Windows;

internal static class ExportTone
{
    private static MediaPlayer? current;
    internal static void Play()
    {
        Stop();
        try
        {
            var tone=current=new MediaPlayer{Volume=.45};
            tone.MediaEnded+=(_,_)=>{if(tone==current)Stop();};
            tone.MediaFailed+=(_,_)=>{if(tone==current)Stop();};
            tone.Open(new Uri(Soundtrack.Get("chime")));
            tone.Play();
        }
        catch(Exception ex) when(ex is IOException or UnauthorizedAccessException or InvalidOperationException)
        {Stop();}
    }
    internal static void Stop(){var previous=current;current=null;previous?.Close();}
}
