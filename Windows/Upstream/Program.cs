using System.Text;
using System.Text.Json;

namespace DogSC.Upstream;

internal static class Program
{
    private const string Usage="""
        dotnet run --project Windows/Upstream -- <命令>
          check                         核对当前锁定版本、首个 Windows 提交和映射
          scan [完整上游提交号]           查询原仓库 main 或其中指定的提交并刷新后续待办
          status                        离线查看当前基准和后续待办
          show <编号>                    列出改动、Windows 路径和回归套件
          mark <编号> <状态> "依据"       记录处理结果和当前 Windows 提交号
          verify-current [本地模型路径]    对当前版本运行全套回归并单独记录
          verify [本地模型路径]            对已处理的后续任务运行回归
          advance <完整上游提交号>         归档已通过的后续任务，更新当前基准
          test                          在临时 Git 仓库验证跟踪工具本身
        """;
    public static int Main(string[] args)
    {
        Console.OutputEncoding=new UTF8Encoding(false);
        try
        {
            if(args is [] or ["help"] or ["--help"]){Console.WriteLine(Usage);return 0;}
            if(args is ["test"]){SelfTest.Run();return 0;}
            var repo=Repository.Here();
            if(!Directory.Exists(repo.Folder))throw new InvalidOperationException("请从 DogSC Git 工作区运行。");
            string guard=repo.Git("rev-parse","--path-format=absolute","--git-path","dogsc-upstream.lock");
            using var gate=new FileStream(guard,FileMode.OpenOrCreate,FileAccess.ReadWrite,FileShare.None);
            var original=Ledger.Load<Source>(repo.FileAt("original.json"));
            var modules=Ledger.Load<Area[]>(repo.FileAt("modules.json"));
            Ledger.CheckMap(modules,repo.Root);
            repo.CheckSource(original);
            var ledger=new Ledger(repo,modules);
            var from=ledger.Baseline;
            Repository.AsSha(from.Sha);
            if(original.Mac!=from)
            {
                var history=Ledger.Load<Batch>(repo.FileAt($"history/{from.Sha}.json"));
                if(!history.Reviewed||history.Target!=from||history.Runs.LastOrDefault() is not {} validation||
                    validation.Target!=from.Sha||validation.Suites.Length==0||validation.Suites.Any(s=>!s.Passed))
                    throw new InvalidDataException("当前基准缺少通过验证的推进记录。");
            }
            Console.WriteLine($"本轮基准 v{from.Version} ({from.Build})  {from.Sha}");
            if(args is ["check"]){Console.WriteLine($"初始版本、构建号、文件树和 {modules.Length} 项模块配置已核对。");return 0;}
            if(args is ["verify-current"] or ["verify-current",_])
            {
                var result=Suites.Run(repo,from,Suites.Known,args.ElementAtOrDefault(1));
                string destination=repo.FileAt($"validation/{from.Sha}.json");
                var runs=File.Exists(destination)?Ledger.Load<CheckRun[]>(destination):[];
                Ledger.Write(destination,JsonSerializer.Serialize(runs.Append(result),Ledger.Json));
                return result.Suites.All(s=>s.Passed)?0:1;
            }
            if(args is ["scan"] or ["scan",_])
            {
                string? desired=args.Length>1?Repository.AsSha(args[1]):null;
                var source=repo.Upstream(true);
                string tip=source.Main;
                if(source.ReadRevision(from.Sha)!=from)throw new InvalidDataException("上游基准元数据不匹配。");
                if(desired!=null)source.Ancestor(desired,tip);
                string candidate=desired??tip;
                source.Ancestor(from.Sha,candidate);
                var next=ledger.Build(source,from,source.ReadRevision(candidate),ledger.Previous);
                ledger.Save(next);
                Status(next);return 0;
            }
            if(args[0] is not ("status" or "show" or "mark" or "verify" or "advance"))
                throw new ArgumentException(Usage);
            var saved=ledger.Previous??throw new InvalidOperationException("请先执行 scan。");
            if(saved.Baseline!=from)throw new InvalidOperationException("待办与当前基准不一致。");
            if(args is ["status"]){Status(saved);return 0;}
            if(args is ["show",var id])
            {
                var task=saved.Tasks.Single(t=>t.Id==id);
                var area=modules.Single(m=>m.Id==task.Area);
                Console.WriteLine($"{area.Name}  {task.Decision.Status}  {task.Decision.Reason}");
                Console.WriteLine($"{Repository.Page}/commit/{task.Commit}");
                foreach(var file in task.Files)Console.WriteLine(file.Status+" "+JsonSerializer.Serialize(file.Path,Ledger.Json));
                foreach(var path in area.Windows)Console.WriteLine("Windows/"+path);
                Console.WriteLine(string.Join(", ",area.Suites));return 0;
            }
            if(args is ["mark",var key,var state,var evidence])
            {
                if(state is "ported" or "covered" or "na")repo.RequireClean();
                ledger.Save(Ledger.Mark(saved,key,state,evidence,repo.Head));
                Console.WriteLine($"已更新 {key} → {state}");return 0;
            }
            if(args is not (["verify"] or ["verify",_] or ["advance",_]))throw new ArgumentException(Usage);
            if(saved.Tasks.Length==0||saved.Tasks.Any(t=>!Ledger.Resolved(t)))throw new InvalidOperationException("待办尚未全部处理或没有可推进的改动。");
            var cache=repo.Upstream(false);
            var rebuilt=ledger.Build(cache,from,cache.ReadRevision(saved.Target.Sha),saved);
            if(!Ledger.IdenticalPlan(rebuilt,saved))throw new InvalidDataException("待办或模块映射不完整，请先重新扫描。");
            if(args[0]=="verify")
            {
                var result=Suites.Run(repo,saved.Target,ledger.Required(saved),args.ElementAtOrDefault(1));
                bool pass=result.Suites.All(s=>s.Passed);
                ledger.Save(saved with{Runs=[..saved.Runs,result],Reviewed=pass});
                return pass?0:1;
            }
            ledger.Advance(saved,args[1]);
            Console.WriteLine("版本已在本地归档。请检查 Git 差异后提交。");
            return 0;
        }
        catch(Exception ex){Console.Error.WriteLine(ex.Message);return 1;}
    }
    private static void Status(Batch b)
    {
        Console.WriteLine($"后续目标 v{b.Target.Version} ({b.Target.Build})  {b.Target.Sha}");
        Console.WriteLine($"{b.Commits.Length} 个新增提交，{b.Delta.Length} 个文件，{b.Tasks.Count(t=>!Ledger.Resolved(t))}/{b.Tasks.Length} 项未完成。");
        foreach(var t in b.Tasks)Console.WriteLine($"  {t.Id,-29} {t.Decision.Status,-9} {t.Files.Length} 个文件");
        Console.WriteLine("明细见 Windows/Upstream/tracking/REPORT.md");
    }
}
