using System.Windows.Media;

namespace DogSC.Windows;

/// <summary>Preview only. The final mix is generated independently by the FFmpeg render graph.</summary>
internal sealed class AuxAudio
{
    private readonly MediaPlayer player = new();
    private string? file;
    private bool ready,play;
    private double position,speed,volume;
    private bool wasPlaying;
    public event Action<string>? Failed;

    public AuxAudio()
    {
        player.MediaOpened+=(_,_)=>{ready=true;Update(true);};
        player.MediaFailed+=(_,_)=>{ready=false;Failed?.Invoke("无法预览音轨 " + Path.GetFileName(file));};
    }

    public bool Ready=>ready;
    public void Sync(string? path,double time,double rate,double gain,bool playing,bool force,double pan=0,bool loop=false)
    {
        player.Balance=Math.Clamp(pan,-1,1);
        if(loop&&ready&&file==path&&player.NaturalDuration.HasTimeSpan&&player.NaturalDuration.TimeSpan.TotalSeconds>0&&time>=0)
            time%=player.NaturalDuration.TimeSpan.TotalSeconds;
        (position,speed,volume,play)=(time,rate,Math.Clamp(gain,0,1),playing);
        if (path!=file)
        {
            Close();
            if (path==null) return;
            file=path;
            player.Volume=0;
            player.Open(new Uri(file));
            force=true;
        }
        Update(force);
    }

    private void Update(bool force)
    {
        if(!ready)return;
        if(position<0 || (player.NaturalDuration.HasTimeSpan && position>=player.NaturalDuration.TimeSpan.TotalSeconds))
        {
            Pause();return;
        }
        player.Volume=volume;
        if(force || (play && (!wasPlaying || Math.Abs(player.Position.TotalSeconds-position)>.135)))
            player.Position=TimeSpan.FromSeconds(position);
        if (Math.Abs(player.SpeedRatio-speed)>.0001) player.SpeedRatio=speed;
        if(play && !wasPlaying) player.Play();
        else if(!play && wasPlaying) player.Pause();
        wasPlaying=play;
    }

    public void Pause()
    {
        play=false;
        if (wasPlaying) player.Pause();
        wasPlaying=false;
    }

    public void Close()
    {
        if(file!=null)player.Close();
        file=null;ready=false;wasPlaying=false;
    }
}
