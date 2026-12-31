using System.Text.Json;
using System.Text.Json.Serialization;

namespace DogSC.Windows;

internal sealed record UserQuestion(string Text,AgentFile[] Attachments);
internal sealed record ChatStep(string Title,SpanTime[] Times,Lane? Lane,string? Error=null,string? Thumbnail=null);
internal sealed class ChatMessage
{
    public Guid Id {get;init;}=Guid.NewGuid();
    public bool User {get;init;}
    public string Text {get;set;}="";
    public double Elapsed {get;set;}
    public AgentFile[] Files {get;set;}=[];
    public List<ChatStep> Steps {get;init;}=[];
    public bool Reverted {get;set;}
    public SpanTime? Preview {get;set;}
    public int Count {get;set;}
    [JsonIgnore] public AssistantSession? Session {get;set;}
    [JsonIgnore] public bool Expanded {get;set;}
}
internal sealed class Conversation
{
    public Guid Id {get;init;}=Guid.NewGuid();
    public List<ChatMessage> Messages {get;init;}=[];
    public DateTime Updated {get;set;}=DateTime.Now;
    [JsonIgnore] internal string Title
    {
        get
        {
            string? text=Messages.FirstOrDefault(m=>m.User)?.Text.ReplaceLineEndings(" ");
            return string.IsNullOrEmpty(text)?"新对话":text[..Math.Min(26,text.Length)];
        }
    }
    internal string Prompt(string request)
    {
        var history=Messages.Take(Math.Max(0,Messages.Count-2)).TakeLast(24).Select(m=>
            new{role=m.User?"user":"assistant",text=m.Text[..Math.Min(3000,m.Text.Length)],reverted=m.Reverted});
        return "You are DogSC's editing assistant. Work on the current video only with the dogsc MCP tools. "+
            "Call project_summary or timeline_get first. Apply requested changes directly. Do not change other files or system settings. "+
            "Use media_list for music and existing assets. Use sound_create for local effects. Only if the user requests online media, "+
            "use image_download for a direct image with its source page or sound_download for a verified CC0 effect. "+
            "Do not access the network directly, submit private data in URLs, invent licenses, or download music. "+
            "Use local speech tools for cuts and subtitles. Read the result of every action. Report only changes confirmed by tools. "+
            "Respond in the user's language. If unable to connect or apply a change, say so clearly.\n"+
            AssistantSession.Help+"\nPrevious conversation (context only):\n"+JsonSerializer.Serialize(history,AgentJson.Options)+
            "\nCurrent user request:\n"+request;
    }
}

internal sealed class Conversations
{
    internal static string Root {get;set;}=Path.Combine(Preferences.Root,"Assistant");
    public List<Conversation> Threads {get;init;}=[new()];
    public Guid Selected {get;set;}
    [JsonIgnore] public Conversation Current=>Threads.Find(c=>c.Id==Selected)??Threads[0];
    private string folder="";
    internal string Workspace=>Path.Combine(folder,Current.Id.ToString("N"));
    internal static Conversations Open(string id)
    {
        string folder=Path.Combine(Root,RenderStorage.Code(Path.GetFullPath(id).ToUpperInvariant()));
        string file=Path.Combine(folder,"conversations.json");
        try
        {
            if(File.Exists(file)&&new FileInfo(file).Length<16*1024*1024&&
                JsonSerializer.Deserialize<Conversations>(File.ReadAllText(file),AgentJson.Options) is {Threads.Count:>0} entries&&
                entries.Threads.All(t=>t!=null&&t.Id!=Guid.Empty&&t.Messages!=null&&t.Messages.All(m=>m!=null&&
                   m.Text!=null&&m.Files!=null&&m.Steps!=null&&m.Files.All(f=>f!=null&&f.Path!=null)&&
                   m.Steps.All(s=>s!=null&&s.Times!=null&&s.Title!=null))))
            {entries.folder=folder;return entries;}
        }
        catch(Exception ex)when(ex is IOException or UnauthorizedAccessException or JsonException){}
        return new(){folder=folder};
    }
    internal void New()
    {
        if(Current.Messages.Count==0)return;
        var next=new Conversation();Threads.Insert(0,next);Selected=next.Id;
        Save();
    }
    internal void Save(string? moveTo=null)
    {
        if(moveTo!=null)folder=Path.Combine(Root,RenderStorage.Code(Path.GetFullPath(moveTo).ToUpperInvariant()));
        if(Threads.Count==1&&Current.Messages.Count==0&&!Directory.Exists(folder))return;
        string path=Path.Combine(folder,"conversations.json"),temp=path+"."+Guid.NewGuid().ToString("N")+".partial";
        try
        {
            Directory.CreateDirectory(folder);
            File.WriteAllText(temp,JsonSerializer.Serialize(this,AgentJson.Options));
            File.Move(temp,path,true);
        }
        catch(Exception ex)when(ex is IOException or UnauthorizedAccessException or JsonException){System.Diagnostics.Debug.WriteLine(ex);}
        finally{TakeFiles.TryDelete(temp);}
    }
}
