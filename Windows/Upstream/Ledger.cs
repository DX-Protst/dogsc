using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;
using System.Text.Encodings.Web;

namespace DogSC.Upstream;

internal sealed record Area(string Id,string Name,string? Pattern,string[] Windows,string[] Suites)
{
    private readonly Regex? matcher=Pattern==null?null:new(Pattern,RegexOptions.CultureInvariant|RegexOptions.IgnoreCase,
        TimeSpan.FromSeconds(1));
    internal bool Matches(string path)=>matcher?.IsMatch(path)??false;
}
internal sealed record Decision(string Status="pending",string? Reason=null,string? WindowsCommit=null);
internal sealed record PortTask(string Id,string Commit,string Area,Change[] Files,Decision Decision);
internal sealed record Result(string Name,bool Passed,int Seconds,int Assertions,string? LogFile);
internal sealed record CheckRun(string WindowsCommit,string Target,DateTimeOffset When,Result[] Suites);
internal sealed record Batch(Revision Baseline,Revision Target,Commit[] Commits,Change[] Delta,PortTask[] Tasks,
    CheckRun[] Runs,bool Reviewed=false);

internal sealed class Ledger(Repository repo,Area[] modules)
{
    internal static readonly JsonSerializerOptions Json=new(JsonSerializerDefaults.Web)
    {
        WriteIndented=true,Encoder=JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
        DefaultIgnoreCondition=JsonIgnoreCondition.WhenWritingNull
    };
    internal static T Load<T>(string file)=>JsonSerializer.Deserialize<T>(File.ReadAllText(file),Json)
        ??throw new InvalidDataException("内容为空，请检查 "+Path.GetFileName(file));
    internal static void Write(string path,string text)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        text=text.ReplaceLineEndings("\n").TrimEnd()+"\n";
        if(File.Exists(path)&&File.ReadAllText(path).ReplaceLineEndings("\n")==text)return;
        var temp=path+"."+Guid.NewGuid().ToString("N")+".tmp";
        try{File.WriteAllText(temp,text);File.Move(temp,path,true);}
        finally{if(File.Exists(temp))File.Delete(temp);}
    }
    internal string Current=>repo.FileAt("baseline.json");
    internal string Backlog=>repo.FileAt("tracking/pending.json");
    internal Revision Baseline=>Load<Revision>(Current);
    internal Batch? Previous=>File.Exists(Backlog)?Load<Batch>(Backlog):null;
    internal void Save(Batch batch)
    {
        Write(Backlog,JsonSerializer.Serialize(batch,Json));
        Write(repo.FileAt("tracking/REPORT.md"),Report.Markdown(batch,modules));
    }
    internal static void CheckMap(Area[] areas,string root)
    {
        if(areas.Length==0||areas.Count(a=>a.Pattern==null)!=1||areas.Select(a=>a.Id).Distinct().Count()!=areas.Length)
            throw new InvalidDataException("模块 ID 重复或缺少唯一的人工归类入口。");
        foreach(var a in areas)
        {
            if(!Regex.IsMatch(a.Id,"^[a-z0-9-]+$")||a.Windows.Length==0||a.Suites.Length==0||
                a.Windows.Any(f=>Path.IsPathRooted(f)||f.Contains("..")||!File.Exists(Path.Combine(root,"Windows",f)))||
                a.Suites.Any(s=>!Suites.Known.Contains(s)))
                throw new InvalidDataException($"映射 {a.Id} 的 Windows 位置或检查套件无效。");
        }
    }

    internal Batch Build(Repository source,Revision from,Revision to,Batch? old)
    {
        if(old!=null&&old.Baseline!=from)throw new InvalidDataException("待办属于其他基准，拒绝覆盖。");
        source.Ancestor(from.Sha,to.Sha);
        if(old!=null)source.Ancestor(old.Target.Sha,to.Sha);
        var commits=source.Commits(from.Sha,to.Sha).ToArray();
        var delta=source.Changes(from.Sha,to.Sha);
        var tasks=new List<PortTask>();
        var earlier=old?.Tasks.ToDictionary(t=>t.Id)??[];
        var fallback=modules.Single(a=>a.Pattern==null);
        foreach(var commit in commits)
        {
            // Retain files reverted later in the range; the net diff alone would miss these commits.
            var grouped=new Dictionary<string,List<Change>>();
            if(commit.Files.Length==0)grouped.Add(fallback.Id,[]);
            foreach(var file in commit.Files)
            {
                var matches=modules.Where(a=>a.Matches(file.Path)).DefaultIfEmpty(fallback);
                foreach(var area in matches)
                {
                    if(!grouped.TryGetValue(area.Id,out var list))grouped[area.Id]=list=[];
                    list.Add(file);
                }
            }
            foreach(var (area,files) in grouped.OrderBy(g=>g.Key,StringComparer.Ordinal))
            {
                var id=commit.Sha[..12]+"-"+area;
                var previous=earlier.GetValueOrDefault(id);
                var decision=previous!=null&&previous.Commit==commit.Sha&&previous.Files.SequenceEqual(files)?
                    previous.Decision:new Decision();
                tasks.Add(new(id,commit.Sha,area,files.ToArray(),decision));
            }
        }
        if(tasks.Select(t=>t.Id).Distinct().Count()!=tasks.Count)
            throw new InvalidDataException("任务标识不唯一，无法安全合并。");
        var output=new Batch(from,to,commits,delta,tasks.ToArray(),old?.Runs??[]);
        return output with{Reviewed=old!=null&&old.Reviewed&&IdenticalPlan(output,old)};
    }
    internal static bool IdenticalPlan(Batch fresh,Batch saved)
    {
        static string Plan(Batch batch)=>JsonSerializer.Serialize(batch with{Runs=[],Reviewed=false},Json);
        return Plan(fresh)==Plan(saved);
    }
    internal static Batch Mark(Batch batch,string id,string state,string note,string windows)
    {
        if(state is not ("pending" or "started" or "blocked" or "ported" or "covered" or "na"))
            throw new InvalidDataException("状态请用 pending、started、blocked、ported、covered 或 na。");
        if(string.IsNullOrWhiteSpace(note)||note.Length>2000)throw new ArgumentException("请填写处理依据或阻塞原因。");
        if(!batch.Tasks.Any(t=>t.Id==id))throw new InvalidDataException("没有找到该任务编号。");
        var tasks=batch.Tasks.Select(t=>t.Id==id?t with{Decision=new(state,note.Trim(),Repository.AsSha(windows))}:t).ToArray();
        return batch with{Tasks=tasks,Reviewed=false};
    }
    internal static bool Resolved(PortTask task)=>task.Decision.Status is "ported" or "covered" or "na"&&
        !string.IsNullOrWhiteSpace(task.Decision.Reason)&&task.Decision.WindowsCommit!=null;
    internal string[] Required(Batch batch)=>batch.Tasks.Select(t=>modules.Single(a=>a.Id==t.Area))
        .SelectMany(a=>a.Suites).Append("core").Distinct().Order(StringComparer.Ordinal).ToArray();
    internal void RequireVerified(Batch batch)
    {
        if(batch.Target==batch.Baseline||batch.Tasks.Length==0)throw new InvalidOperationException("没有新的上游提交。");
        if(batch.Tasks.Any(t=>!Resolved(t)))throw new InvalidOperationException("还有未处理、未说明依据或受阻的待办。");
        if(!batch.Reviewed||batch.Runs.LastOrDefault() is not {} run||run.Target!=batch.Target.Sha||
            run.Suites.Any(s=>!s.Passed)||Required(batch).Except(run.Suites.Select(s=>s.Name)).Any())
            throw new InvalidOperationException("需要在待办处理完毕后通过所有相关回归套件。");
        repo.SameSources(run.WindowsCommit);
        foreach(string revision in batch.Tasks.Select(t=>t.Decision.WindowsCommit!).Distinct())
            repo.Ancestor(revision,run.WindowsCommit);
    }
    internal void Advance(Batch batch,string target)
    {
        if(Repository.AsSha(target)!=batch.Target.Sha||Baseline!=batch.Baseline)
            throw new InvalidOperationException("指定目标与已核对的快照不一致。");
        RequireVerified(batch);
        var archive=repo.FileAt($"history/{batch.Target.Sha}.json");
        if(File.Exists(archive)&&JsonSerializer.Serialize(Load<Batch>(archive),Json)!=JsonSerializer.Serialize(batch,Json))
            throw new InvalidOperationException("同名历史记录已有不同内容，停止推进。");
        Write(archive,JsonSerializer.Serialize(batch,Json));
        Write(Current,JsonSerializer.Serialize(batch.Target,Json));
        Save(new(batch.Target,batch.Target,[],[],[],[]));
    }
}
