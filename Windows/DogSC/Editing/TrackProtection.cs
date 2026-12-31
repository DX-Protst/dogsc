namespace DogSC.Windows;

/// Guard complete edits, after ripple/retime has been calculated but before undo or clipboard changes.
/// The comparison uses rendered lane content, not whether a lane is currently expanded in the UI.
internal static class TrackProtection
{
    public static Lane? Conflict(Movie before,Movie after)
    {
        foreach(var lane in before.Tracks.Locked)
        {
            if(!before.Items.Where(e=>e.Lane==lane).SequenceEqual(after.Items.Where(e=>e.Lane==lane)))return lane;
            bool changed=lane switch
            {
                Lane.Picture=>!Picture(before).SequenceEqual(Picture(after)),
                Lane.Camera=>!Cameras(before).SequenceEqual(Cameras(after)),
                Lane.Keys=>!Hints(before).SequenceEqual(Hints(after)),
                Lane.Caption=>!before.Subtitles().SequenceEqual(after.Subtitles()),
                Lane.Zoom=>!Zooms(before).SequenceEqual(Zooms(after)),
                _=>false
            };
            if(changed)return lane;
        }
        return null;
    }
    private static IEnumerable<object> Picture(Movie film)
    {
        for(int i=0;i<film.Scenes.Length;i++)
        {
            var scene=film.Scenes[i];var cut=scene.Edit;var view=film.StyleAt(i);
            yield return (scene.Source,cut.In,cut.Out,cut.Speed,cut.FreezeAt,cut.Volume,cut.Motion,cut.VideoSound,cut.Channels,
                view.Decor,view.Inset,view.Background,view.Pointer,view.ClickRings);
        }
    }
    private static IEnumerable<object> Cameras(Movie film)
    {
        double at=0;
        for(int i=0;i<film.Scenes.Length;i++)
        {
            var scene=film.Scenes[i];var cut=scene.Edit;var view=film.StyleAt(i);
            if((view.Overlay??scene.Source.Camera) is {} camera)
                yield return (camera,at,cut.In,cut.Out,cut.Speed,cut.FreezeAt,view.Camera,view.CameraCorner,view.CameraWidth,view.Mirror,view.Pip);
            at+=scene.Length;
        }
    }
    private static IEnumerable<HintBlock> Hints(Movie film)
    {
        double at=0;
        foreach(var scene in film.Scenes)
        {
            foreach(var h in scene.Edit.HintBlocks)
                yield return h with{Start=at+scene.Edit.ToLocal(h.Start),End=at+scene.Edit.ToLocal(h.End)};
            at+=scene.Length;
        }
    }
    private static IEnumerable<(double Start,double End,Lens Lens)> Zooms(Movie film)
    {
        for(int i=0;i<film.Scenes.Length;i++)
            foreach(var shot in MainWindow.Motions(film,i))yield return (shot.Start,shot.End,shot.Lens);
    }
}
