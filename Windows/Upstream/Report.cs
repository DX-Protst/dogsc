using System.Text;

namespace DogSC.Upstream;

internal static class Report
{
    private static string Encode(string text)
    {
        var escaped=new StringBuilder();
        foreach(char c in text)
            if(char.IsControl(c)||char.GetUnicodeCategory(c)==System.Globalization.UnicodeCategory.Format)
                escaped.Append($"\\u{(int)c:x4}");
            else if("|\\<>&[]()!*_#~".Contains(c)||c==96)escaped.Append($"&#{(int)c};");
            else escaped.Append(c);
        return escaped.ToString();
    }
    private static string Source(Revision r)=>$"[v{r.Version}（{r.Build}） · {r.Sha[..12]}]({Repository.Page}/commit/{r.Sha})";
    private static string Status(string name)=>name switch
    {
        "ported"=>"已移植","covered"=>"已覆盖","na"=>"不适用","blocked"=>"受阻","started"=>"处理中",_=>"待评估"
    };
    internal static string Markdown(Batch b,Area[] modules)
    {
        var output=new StringBuilder();
        void Line(string s="")=>output.AppendLine(s);
        Line("# 上游更新待办");
        Line();
        Line("本表只记录当前移植范围以后的变动。[维护说明](../README.md)介绍如何刷新、补充处理依据、验证和推进基准。");
        Line();
        Line($"- 当前基准 {Source(b.Baseline)}");
        Line($"- 检测到的目标 {Source(b.Target)}");
        Line($"- [区间差异]({Repository.Page}/compare/{b.Baseline.Sha}...{b.Target.Sha}) 共 {b.Commits.Length} 次提交，最终涉及 {b.Delta.Length} 个文件。");
        Line($"- 共 {b.Tasks.Length} 项，其中 {b.Tasks.Count(t=>!Ledger.Resolved(t))} 项尚未处理完毕。");
        Line();
        Line("## 后续任务");
        foreach(var commit in b.Commits)
        {
            Line();
            Line($"### [{commit.Sha[..12]}]({Repository.Page}/commit/{commit.Sha}) {Encode(commit.Summary)}");
            Line();
            Line("| 编号 | 模块与文件数 | 状态 | 处理依据与 Windows 提交 |");
            Line("| --- | --- | --- | --- |");
            foreach(var task in b.Tasks.Where(t=>t.Commit==commit.Sha))
            {
                var area=modules.Single(a=>a.Id==task.Area);
                var d=task.Decision;
                string reference=d.WindowsCommit is {} sha?$" [\u0060{sha[..12]}\u0060](https://github.com/DX-Protst/dogsc/commit/{sha})":"";
                Line($"| \u0060{task.Id}\u0060 | {area.Name}（{task.Files.Length}） | {Status(d.Status)} | {Encode(d.Reason??"")}{reference} |");
            }
        }
        Line();Line("## Windows 对照位置和检查套件");Line();
        Line("一处源文件可以影响多个模块。文件位置是排查起点，功能范围需结合实际改动判断。未匹配路径归入人工评估。");
        Line();Line("| 模块 | 建议核对位置 | 回归套件 |");Line("| --- | --- | --- |");
        foreach(var area in modules.Where(a=>b.Tasks.Any(t=>t.Area==a.Id)))
        {
            string paths=string.Join("、",area.Windows.Select(w=>$"[{Path.GetFileName(w)}](../../{w})"));
            Line($"| {area.Name} | {paths} | {string.Join("、",area.Suites)} |");
        }
        Line();Line("## 后续版本的回归记录");Line();
        if(b.Runs.Length==0)Line("尚未验证此更新。当前 Windows 基准版的回归记录单独保存。");
        foreach(var run in b.Runs)
        {
            Line($"### {run.When:u} · Windows {run.WindowsCommit[..12]} → Mac {run.Target[..12]}");Line();
            foreach(var result in run.Suites)
                Line($"- {result.Name} {(result.Passed?"通过":"未通过")}，{result.Assertions} 组检查，{result.Seconds} 秒");
            Line();
        }
        Line();Line("## 每次提交的文件明细");Line();
        foreach(var commit in b.Commits)
        {
            Line($"<details><summary>{commit.Sha[..12]} · {commit.Files.Length} 个文件</summary>");Line();
            Line("| 改动 | 上游文件 | 关联模块 |");Line("| --- | --- | --- |");
            foreach(var file in commit.Files)
            {
                var tags=b.Tasks.Where(t=>t.Commit==commit.Sha&&t.Files.Contains(file)).Select(t=>t.Area);
                Line($"| {file.Status} | {Encode(file.Path)} | {string.Join("、",tags)} |");
            }
            Line();Line("</details>");Line();
        }
        return output.ToString();
    }
}
