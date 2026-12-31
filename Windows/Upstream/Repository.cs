using System.Diagnostics;
using System.Text;
using System.Text.RegularExpressions;
using System.Xml;
using System.Xml.Linq;

namespace DogSC.Upstream;

internal sealed record Source(string Repository,string Branch,string Tag,string TagObject,string InitialPort,Guide Guide,Revision Mac);
internal sealed record Guide(string Branch,string Sha);
internal sealed record Revision(string Version,string Build,string Sha,string Tree);
internal sealed record Change(string Status,string Path);
internal sealed record Commit(string Sha,string Summary,Change[] Files);

internal sealed class Repository(string path)
{
    internal const string Url="https://github.com/laogou717/dogsc.git";
    internal const string Page="https://github.com/laogou717/dogsc";
    internal string Root {get;}=Path.GetFullPath(path);
    internal string Folder=>Path.Combine(Root,"Windows","Upstream");
    internal string FileAt(string name)=>Path.Combine(Folder,name);
    private string Cache=>Git("rev-parse","--path-format=absolute","--git-path","dogsc-upstream.git");
    internal static string AsSha(string value)=>Regex.IsMatch(value,@"\A[0-9a-f]{40}\z")?value:
        throw new InvalidDataException("请使用完整的 40 位小写 Git 提交号。");
    internal static Repository Here()
    {
        var repo=new Repository(Environment.CurrentDirectory);
        return new(repo.Git("rev-parse","--show-toplevel"));
    }
    public string Git(params string[] args)=>Execute("git",["--no-replace-objects",..args]).TrimEnd('\r','\n');
    internal string Execute(string program,string[] args,TimeSpan? limit=null)
    {
        var info=new ProcessStartInfo(program){UseShellExecute=false,CreateNoWindow=true,WorkingDirectory=Root,
            RedirectStandardOutput=true,RedirectStandardError=true,StandardOutputEncoding=Encoding.UTF8,StandardErrorEncoding=Encoding.UTF8};
        foreach(string arg in args)info.ArgumentList.Add(arg);
        info.Environment["GIT_TERMINAL_PROMPT"]="0";
        using var process=Process.Start(info)??throw new IOException($"未能运行 {program}");
        var output=process.StandardOutput.ReadToEndAsync();
        var error=process.StandardError.ReadToEndAsync();
        if(!process.WaitForExit((int)(limit??TimeSpan.FromMinutes(4)).TotalMilliseconds))
        {
            process.Kill(true);
            throw new TimeoutException($"{program} 超时。请检查网络和本地工具。");
        }
        string result=output.GetAwaiter().GetResult(),detail=error.GetAwaiter().GetResult();
        if(process.ExitCode!=0)throw new InvalidOperationException($"{program} 执行失败（{process.ExitCode}）\n{detail}\n{result}");
        return result;
    }

    // Keep the original checkout, its branches and the fork's refs completely separate.
    // This bare partial clone contains commit/tree metadata. Only Info.plist is read as a blob.
    internal Repository Upstream(bool refresh)
    {
        string directory=Cache;
        if(!Directory.Exists(directory))
        {
            if(!refresh)throw new InvalidOperationException("缺少上游元数据，请联网执行 scan。");
            Git("clone","--quiet","--bare","--no-tags","--single-branch","--branch","main","--filter=blob:none",Url,directory);
        }
        var repo=new Repository(directory);
        if(repo.Git("rev-parse","--is-bare-repository")!="true"||repo.Git("remote","get-url","origin")!=Url)
            throw new InvalidDataException("元数据目录并非 laogou717/dogsc 的独立裸仓库。");
        if(refresh)repo.Git("fetch","--quiet","--no-tags","--filter=blob:none","--no-write-fetch-head","origin",
            "refs/heads/main:refs/remotes/origin/main");
        return repo;
    }
    internal string Main=>AsSha(Git("rev-parse","--verify","refs/remotes/origin/main^{commit}"));
    internal string Head=>AsSha(Git("rev-parse","--verify","HEAD^{commit}"));
    internal void CheckSource(Source original)
    {
        if(original.Repository!="laogou717/dogsc"||original.Branch!="main"||original.Guide.Branch!="gh-pages")
            throw new InvalidDataException("上游仓库或分支与锁定记录不一致。");
        AsSha(original.Guide.Sha);AsSha(original.TagObject);
        if(Git("rev-parse",AsSha(original.InitialPort)+"^")!=original.Mac.Sha||ReadRevision(original.Mac.Sha)!=original.Mac)
            throw new InvalidDataException("首个 Windows 提交的父提交、版本号、构建号或文件树与原始记录不一致。");
        if(Git("tag","--list",original.Tag).Length!=0&&
            (Git("rev-parse",original.Tag)!=original.TagObject||Git("rev-parse",original.Tag+"^{commit}")!=original.Mac.Sha))
            throw new InvalidDataException("本地发行标签不匹配，基准保持不变。");
    }
    internal Revision ReadRevision(string sha)
    {
        AsSha(sha);
        string tree=AsSha(Git("rev-parse",sha+"^{tree}"));
        string xml=Git("show",sha+":Resources/Info.plist");
        using var input=XmlReader.Create(new StringReader(xml),new XmlReaderSettings{DtdProcessing=DtdProcessing.Ignore,
            XmlResolver=null,MaxCharactersInDocument=1024*1024});
        var dict=XDocument.Load(input).Root?.Element("dict")??throw new InvalidDataException("缺少 plist 字典。");
        string Value(string key)
        {
            var node=dict.Elements("key").Single(x=>x.Value==key).ElementsAfterSelf().First();
            if(node.Name.LocalName is not ("string" or "integer")||!Regex.IsMatch(node.Value,@"\A[\w.+-]{1,64}\z"))
                throw new InvalidDataException($"无法确认 {key}。");
            return node.Value;
        }
        return new(Value("CFBundleShortVersionString"),Value("CFBundleVersion"),sha,tree);
    }
    internal void Ancestor(string before,string after)
    {
        if(Git("merge-base",AsSha(before),AsSha(after))!=before)
            throw new InvalidDataException("上游历史与已记录的提交分叉。请人工核实，不会覆盖跟踪记录。");
    }
    internal Change[] Changes(string from,string to)
    {
        // Do not invoke textconv, external diff tools or rename heuristics on untrusted upstream files.
        string[] fields=Git("--no-lazy-fetch","diff","--no-ext-diff","--no-textconv","--no-renames","--name-status","-z",
            AsSha(from),AsSha(to),"--").Split('\0',StringSplitOptions.RemoveEmptyEntries);
        if(fields.Length%2!=0)throw new InvalidDataException("无法解析文件差异。");
        var changes=new Change[fields.Length/2];
        for(int i=0;i<changes.Length;i++)changes[i]=new(fields[i*2],fields[i*2+1]);
        return changes;
    }
    internal IEnumerable<Commit> Commits(string from,string to)
    {
        var history=Git("--no-lazy-fetch","log","--reverse","--topo-order","-z","--format=%H%x00%P%x00%s",
            AsSha(from)+".."+AsSha(to),"--").Split('\0');
        for(int i=0;i+2<history.Length;i+=3)
        {
            string sha=AsSha(history[i]),first=history[i+1].Split(' ')[0];
            var changes=first.Length!=0?Changes(first,sha):
                Git("--no-lazy-fetch","ls-tree","-r","--name-only","-z",sha)
                    .Split('\0',StringSplitOptions.RemoveEmptyEntries).Select(p=>new Change("A",p)).ToArray();
            yield return new(sha,history[i+2],changes);
        }
    }
    private static readonly string[] Paths=["Windows/DogSC","Windows/Checks","Windows/publish.ps1","Windows/Upstream/*.cs",
        "Windows/Upstream/*.csproj","Windows/Upstream/modules.json","Resources/Fonts","Resources/Support/Soundtrack"];
    internal void RequireClean()
    {
        if(Git(["status","--porcelain","--untracked-files=all","--",..Paths]).Length>0)
            throw new InvalidOperationException("Windows 代码、依赖、检查工具或映射尚有未提交更改。请先保存为提交，再记录验证。");
    }
    internal void SameSources(string tested)
    {
        RequireClean();
        Ancestor(tested,Head);
        if(Git(["diff","--name-only","--no-renames",AsSha(tested),"HEAD","--",..Paths]).Length!=0)
            throw new InvalidDataException("验证后的源码、套件或模块映射已变动，请重新运行 verify。");
    }
}
