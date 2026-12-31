using System.Text.Json;
using System.Windows;

namespace DogSC.Windows;

internal enum SourceMode { Display, Window, Area, Device, Camera }

/// Session and machine choices are deliberately independent of an open movie.
internal sealed class Preferences
{
    public bool Dark {get;set;}
    public bool ReduceMotion {get;set;}
    public bool SeenIntro {get;set;}
    public bool SeenRecorder {get;set;}
    public bool SeenEditor {get;set;}
    public int EditorStep {get;set;}
    public SourceMode Mode {get;set;}
    public int Countdown {get;set;}
    public bool OpenEditor {get;set;}
    public bool Snap {get;set;}
    public bool WaveMode {get;set;}
    public bool OverlayCameraAbove {get;set;}=true;
    public Dictionary<string,Shortcut> KeysForEdit {get;set;}=[];
    public bool SubtitleStylesExpanded {get;set;}
    public bool ShowKeys {get;set;}=true;
    public bool ShowAllTracks {get;set;}
    public bool Skim {get;set;}=true;
    public bool SmoothPreview {get;set;}
    public bool Adaptive {get;set;}=true;
    public bool ExportChime {get;set;}=true;
    public bool Mic {get;set;}
    public bool Cam {get;set;}
    public bool ShowCameraBubble {get;set;}=true;
    public CameraShape BubbleShape {get;set;}
    public bool SystemSound {get;set;}=true;
    public bool ApplicationSound {get;set;}
    public string SystemId {get;set;}="";
    public string MicId {get;set;}="";
    public string DeviceAudioId {get;set;}="";
    public string Camera {get;set;}="";
    public string Mobile {get;set;}="";
    public int CameraResolution {get;set;}
    public bool Mirror {get;set;}=true;
    public bool Beauty {get;set;}
    public double BeautyStrength {get;set;}=.35;
    public bool? PointerOverride {get;set;}
    private bool DefaultPointer=>Presets.Find(p=>p.Name==Starred)?.View.Pointer.Visible??true;
    [System.Text.Json.Serialization.JsonIgnore]
    public bool ShowPointer
    {
        get=>PointerOverride??DefaultPointer;
        set=>PointerOverride=value==DefaultPointer?null:value;
    }
    // Older profiles saved the default unconditionally. Only carry over an explicit "off".
    [System.Text.Json.Serialization.JsonPropertyName("ShowPointer")]
    public bool LegacyPointer {set{if(!value&&PointerOverride==null)PointerOverride=false;}}
    public bool HideDesktop {get;set;}
    public bool HideTaskbar {get;set;}
    public bool CollectPointer {get;set;}=true;
    public bool Keys {get;set;}
    public int Fps {get;set;}=60;
    public FormatKind Codec {get;set;}=FormatKind.Hevc;
    public bool CompactWindow {get;set;}
    // VideoToolbox maps the original option from 0.90 to 0.76. Windows encoders use
    // CQ / QP / CRF and larger values mean stronger quantization.
    internal int CaptureQuality(bool window)=>window&&CompactWindow&&Codec==FormatKind.Hevc?Math.Min(37,Quality+5):Quality;
    public int Quality {get;set;}=18;
    public int MaxHeight {get;set;}
    public EncoderKind Encoder {get;set;}
    public string Folder {get;set;}="";
    public string ExportFolder {get;set;}="";
    public bool PrepareExport {get;set;}=true;
    public int CacheLimitGB {get;set;}
    public bool Teleprompter {get;set;}
    public double PromptSpeed {get;set;}=36;
    public double PromptSize {get;set;}=28;
    public double PromptOpacity {get;set;}=.85;
    public bool MirrorPrompt {get;set;}
    public List<string> Recents {get;set;}=[];
    public List<string> Recordings {get;set;}=[];
    public List<string> Favorites {get;set;}=[];
    public string LibraryLocation {get;set;}="";
    public bool MediaList {get;set;}
    public double TileWidth {get;set;}
    public ExportOptions DefaultExport {get;set;}=new();
    public List<ScenePreset> Presets {get;set;}=[];
    public string Starred {get;set;}="";
    public Guid? UsePresetCrop {get;set;}
    public string SpeechModel {get;set;}="";
    public AssistantKind Assistant {get;set;}
    public bool AssistantFrames {get;set;}
    public Dictionary<AssistantKind,string> CliPaths {get;set;}=[];
    public Dictionary<AssistantKind,string> CliModels {get;set;}=[];
    public Dictionary<AssistantKind,string> CliEfforts {get;set;}=[];
    public static string Root => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"DogSC","Windows");
    private static string Location=>Path.Combine(Root,"settings.json");
    public static Preferences Load()
    {
        if(Application.Current is not App)return new(){SeenIntro=true,SeenRecorder=true,SeenEditor=true};
        try
        {
            if(File.Exists(Location) && new FileInfo(Location).Length < 2_000_000 &&
                JsonSerializer.Deserialize<Preferences>(File.ReadAllText(Location)) is {} p)
            {
                if(!Enum.IsDefined(p.Mode))p.Mode=SourceMode.Display;
                if(!Enum.IsDefined(p.BubbleShape))p.BubbleShape=CameraShape.Circle;
                if(!Enum.IsDefined(p.Assistant))p.Assistant=AssistantKind.None;
                p.CliPaths??=[];p.CliModels??=[];p.CliEfforts??=[];
                if(!Enum.IsDefined(p.Encoder))p.Encoder=EncoderKind.Automatic;
                if(p.Codec is not (FormatKind.H264 or FormatKind.Hevc or FormatKind.ProRes))p.Codec=FormatKind.Hevc;
                if(p.Countdown is not (3 or 5))p.Countdown=0;
                if(p.Fps!=30)p.Fps=60;
                if(p.MaxHeight is not (1080 or 2160))p.MaxHeight=0;
                if(p.CameraResolution is not (720 or 1080 or 2160))p.CameraResolution=0;
                p.Quality=Math.Clamp(p.Quality,12,32);
                if(p.CacheLimitGB is <0 or >65536)p.CacheLimitGB=0;
                p.BeautyStrength=Math.Clamp(p.BeautyStrength,0,1);
                p.KeysForEdit??=[];
                foreach(var name in p.KeysForEdit.Keys.ToArray())
                {
                    if(!Enum.TryParse<EditCommand>(name,out var action)||!Enum.IsDefined(action)||
                        ShortcutMap.Assign(p,action,p.KeysForEdit[name])!=null)p.KeysForEdit.Remove(name);
                }
                p.Recents ??= [];
                p.Recordings??=[];
                p.Recordings.RemoveAll(path=>!IsLocal(path));
                p.Favorites ??= [];
                p.Presets??=[];
                p.Presets.RemoveAll(preset=>
                {
                    if(preset?.View==null||preset.Sound==null||string.IsNullOrEmpty(preset.Name))return true;
                    try
                    {
                        ProjectFile.ValidateOptions(preset.View,preset.Sound);
                        if(preset.View.Decor.Picture!=null)ProjectFile.ValidateMedia(preset.View.Decor.Picture,false);
                        return preset.View.Overlay!=null||preset.Sound.ExtraAudio!=null;
                    }
                    catch(InvalidDataException){return true;}
                });
                if(p.DefaultExport is not {Valid:true})p.DefaultExport=new();
                if(!IsLocal(p.ExportFolder))p.ExportFolder="";
                p.Recents.RemoveAll(path=>!IsLocal(path));
                p.Favorites.RemoveAll(path=>!IsLocal(path));
                if(!IsLocal(p.LibraryLocation))p.LibraryLocation="";
                p.TileWidth=p.TileWidth is >=64 and <=320?p.TileWidth:0;
                if(!IsLocal(p.Folder))p.Folder="";
                return p;
            }
        }
        catch(Exception ex) when(ex is IOException or JsonException or UnauthorizedAccessException or ArgumentException) { }
        return new();
    }
    public void Remember(string file)
    {
        if(!IsLocal(file))return;
        Recents.RemoveAll(s=>string.Equals(s,file,StringComparison.OrdinalIgnoreCase));
        Recents.Insert(0,file);
        if(Recents.Count>40)Recents.RemoveRange(40,Recents.Count-40);
        Save();
    }
    private static bool IsLocal(string? file)=>!string.IsNullOrWhiteSpace(file)&&Path.IsPathFullyQualified(file)&&!file.StartsWith('\\');
    public void Save()
    {
        if(Application.Current is not App)return;
        try
        {
            Directory.CreateDirectory(Root);
            string temp=Location+"."+Guid.NewGuid().ToString("N")+".tmp";
            File.WriteAllText(temp,JsonSerializer.Serialize(this,new JsonSerializerOptions{WriteIndented=true}));
            File.Move(temp,Location,true);
        }
        catch(Exception ex) when(ex is IOException or UnauthorizedAccessException)
        { System.Diagnostics.Trace.WriteLine("DogSC 设置仅在本次运行有效。"+ex.Message); }
    }
}
