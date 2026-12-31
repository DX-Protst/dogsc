using System.Diagnostics;

namespace DogSC.Upstream;

/// <summary>Only fixed test arguments from this program may be executed. No upstream command is evaluated.</summary>
internal static class Suites
{
    internal static readonly string[] Known=["core","window","desktop","session","camera-monitor","mix","composition",
        "preview","prerender","export","shell","style","motion","optics","titles","html","opening","captions","bin","assistant"];
    private static string[] Arguments(string suite,string artifacts,string? model)=>suite switch
    {
        "core"=>model==null?[]:["--model",Path.GetFullPath(model)],
        "window"=>["--window"],
        "desktop" or "session" or "mix" or "export"=>["--ui-only","--"+suite],
        _ when Known.Contains(suite)=>["--ui-only","--"+suite,artifacts],
        _=>throw new InvalidOperationException("未知回归套件 "+suite)
    };
    internal static CheckRun Run(Repository repo,Revision target,string[] required,string? model)
    {
        if(!OperatingSystem.IsWindows())throw new InvalidOperationException("请在 Windows 上运行桌面回归。");
        if(model!=null&&!File.Exists(model))throw new FileNotFoundException("找不到本地语音模型。");
        repo.RequireClean();
        string head=repo.Head;
        var when=DateTimeOffset.UtcNow;
        var folder=Path.Combine(repo.Root,"Windows","checks-out","upstream",target.Sha[..12],when.ToString("yyyyMMdd-HHmmss-fff"));
        string runner=Directory.CreateDirectory(Path.Combine(folder,"runner")).FullName;
        var results=new List<Result>();
        bool Test(string key,string[] arguments,bool build=false)
        {
            var sw=Stopwatch.StartNew();
            bool success=true;
            string log;
            Console.WriteLine($"正在验证 {key} …");
            try{log=repo.Execute("dotnet",arguments,TimeSpan.FromMinutes(25));}
            catch(Exception ex){success=false;log=ex.Message;}
            var lines=log.Split('\n');
            int passes=lines.Count(line=>line.StartsWith("PASS ",StringComparison.Ordinal));
            if(!build&&(passes==0||lines.Any(l=>l.StartsWith("SKIP ",StringComparison.Ordinal))))success=false;
            string file=Path.Combine(folder,key+".log");
            File.WriteAllText(file,log);
            results.Add(new(key,success,(int)sw.Elapsed.TotalSeconds,passes,Path.GetRelativePath(repo.Root,file).Replace('\\','/')));
            Console.WriteLine($"{key} {(success?"通过":"未通过")}，{passes} 组检查，{sw.Elapsed.TotalSeconds:0.0} 秒");
            if(!success)Console.Error.WriteLine($"日志保存在 {file}");
            return success;
        }
        if(Test("build",["build","Windows/Checks","-c","Release","-warnaserror","-v:q","-o",runner],true))
        {
            foreach(string key in required.OrderBy(x=>x=="core"?0:1))
            {
                var artifacts=Directory.CreateDirectory(Path.Combine(folder,key)).FullName;
                Test(key,[Path.Combine(runner,"Checks.dll"),..Arguments(key,artifacts,model)]);
            }
        }
        repo.SameSources(head);
        return new(head,target.Sha,when,results.ToArray());
    }
}
