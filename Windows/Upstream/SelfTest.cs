namespace DogSC.Upstream;

internal static class SelfTest
{
    internal static void Run()
    {
        int count=0;
        void Assert(bool condition,string description)
        {
            if(!condition)throw new InvalidOperationException("未通过 "+description);
            count++;
        }
        void Reject(Action action,string description)
        {
            try{action();}
            catch(Exception ex) when(ex is InvalidOperationException or InvalidDataException or ArgumentException){count++;return;}
            throw new Exception("错误地允许了 "+description);
        }
        var temp=Directory.CreateTempSubdirectory("dogsc-upstream-tests-");
        try
        {
            var r=new Repository(temp.FullName);
            r.Git("init","-q","-b","main");
            void FileAt(string name,string body)=>Ledger.Write(Path.Combine(temp.FullName,name),body);
            string Commit(string message)
            {
                r.Git("add","--all");
                r.Git("-c","user.name=DogSC test","-c","user.email=test@example.invalid","-c","commit.gpgSign=false",
                    "-c","core.hooksPath=no-hooks","commit","-qm",message);
                return r.Head;
            }
            void Version(int n)=>FileAt("Resources/Info.plist",$"""
                <?xml version="1.0"?>
                <plist><dict><key>CFBundleShortVersionString</key><string>0.0.{n}</string>
                <key>CFBundleVersion</key><string>{n}</string></dict></plist>
                """);
            Version(1);
            FileAt("Sources/Editor.swift","original");
            FileAt("Windows/DogSC/Test.cs","one");
            var start=r.ReadRevision(Commit("fixture"));
            var areas=new Area[]{new("editor","编辑",@"^Sources/",["DogSC/Test.cs"],["core"]),
                new("swift","共享",@".*\.swift$",["DogSC/Test.cs"],["preview"]),
                new("other","待分类",null,["DogSC/Test.cs"],["core"])};
            Ledger.CheckMap(areas,r.Root);
            var ledger=new Ledger(r,areas);
            FileAt("Sources/Editor.swift","changed");
            FileAt("New/未知 加号+ 新文件", "new");
            var first=r.ReadRevision(Commit("changes | <script>"));
            Ledger.Write(ledger.Current,System.Text.Json.JsonSerializer.Serialize(start,Ledger.Json));
            var saved=ledger.Build(r,start,first,null);
            Assert(saved.Tasks.Length==3&&saved.Delta.Length==2&&saved.Tasks.Any(t=>t.Area=="other"),"多模块与未识别路径");
            Assert(!Report.Markdown(saved,areas).Contains("<script>"),"转义上游文本");
            Reject(()=>ledger.RequireVerified(saved),"未处理任务");
            Reject(()=>Ledger.Mark(saved,"unknown","na","已审阅",r.Head),"错误编号");
            Reject(()=>Ledger.Mark(saved,saved.Tasks[0].Id,"covered","",r.Head),"无处理依据");
            saved=Ledger.Mark(saved,saved.Tasks[0].Id,"covered","测试覆盖",r.Head);
            ledger.Save(saved);
            var repeat=ledger.Build(r,start,first,ledger.Previous);
            Assert(Ledger.IdenticalPlan(saved,repeat),"重复扫描幂等");
            Version(2);
            FileAt("Sources/Editor.swift","original");
            var second=r.ReadRevision(Commit("restore editor before release"));
            var fresh=ledger.Build(r,start,second,saved);
            Assert(fresh.Delta.All(c=>c.Path!="Sources/Editor.swift")&&fresh.Commits.SelectMany(c=>c.Files)
                .Count(c=>c.Path=="Sources/Editor.swift")==2,"保留回改的提交");
            Assert(fresh.Tasks[0].Decision==saved.Tasks[0].Decision&&fresh.Tasks.Last().Decision.Status=="pending","增量处理");
            Reject(()=>ledger.Build(r,start,first,fresh),"回退覆盖");
            Reject(()=>ledger.Advance(fresh,second.Sha),"提前推进");
            foreach(var task in fresh.Tasks)fresh=Ledger.Mark(fresh,task.Id,"ported","test fixture only",r.Head);
            var required=ledger.Required(fresh);
            Assert(required.SequenceEqual(["core","preview"]),"自动路由套件");
            Batch Tested(bool passed)=>fresh with {Reviewed=true,Runs=[new(r.Head,second.Sha,DateTimeOffset.UtcNow,
                required.Select(name=>new Result(name,passed,1,1,null)).ToArray())]};
            var failed=Tested(false);
            Reject(()=>ledger.RequireVerified(failed),"回归失败");
            var ok=Tested(true);
            var incomplete=ok with{Runs=[ok.Runs[0] with{Suites=[ok.Runs[0].Suites[0]]}]};
            Reject(()=>ledger.RequireVerified(incomplete),"缺少测试");
            Reject(()=>ledger.Advance(ok,first.Sha),"推进非目标提交");
            Reject(()=>ledger.RequireVerified(Ledger.Mark(ok,ok.Tasks[0].Id,"na","依据已改动",r.Head)),"变更待办后复用旧测试");
            FileAt("Windows/DogSC/Test.cs","two");
            Reject(()=>ledger.RequireVerified(ok),"未提交的代码修改");
            Commit("code changed after validation");
            Reject(()=>ledger.RequireVerified(ok),"已过期的回归结果");
            Assert(ledger.Baseline==start,"基准保持锁定");
            ok=Tested(true);
            ledger.Save(ok);
            Commit("ledger only");
            ledger.RequireVerified(ok);
            ledger.Advance(ok,second.Sha);
            Assert(ledger.Baseline==second&&ledger.Previous?.Tasks.Length==0&&File.Exists(r.FileAt($"history/{second.Sha}.json")),
                "通过验证，归档并推进");
            Console.WriteLine($"PASS {count} 项跟踪检查，所有推进操作均在临时仓库完成。");
        }
        finally
        {
            // Only remove the private directory created by this test, never a checkout or caller-supplied path.
            foreach(var file in temp.EnumerateFiles("*",SearchOption.AllDirectories))file.IsReadOnly=false;
            temp.Delete(true);
        }
    }
}
