using System;
using System.IO;
using System.Linq;
using System.Text;
using System.Collections.Generic;

namespace AnimeRenamer
{
    // In-memory undo is limited to the verified plan in this session. Never execute an imported plan.
    public class Run
    {
        readonly Plan plan;
        readonly Stack<Change> done = new Stack<Change>();
        bool renamed;
        public string Folder { get; private set; }
        public bool Complete { get; private set; }
        public Run(Plan value) { plan = value; }

        void Log(string text)
        {
            File.AppendAllText(Path.Combine(Folder,"操作记录.txt"),
                DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss") + "  " + text + Environment.NewLine, Encoding.UTF8);
        }

        static void CheckPath(string path, Change file)
        {
            var info = new FileInfo(path);
            if (!info.Exists || info.Length != file.Size || info.LastWriteTimeUtc.Ticks != file.Time ||
                (info.Attributes & FileAttributes.ReparsePoint) != 0)
                throw new IOException("源文件发生变化：" + path);
        }
        static void CheckParents(string path)
        {
            for (var d=Directory.GetParent(path); d!=null; d=d.Parent)
                if (!d.Exists || (d.Attributes & FileAttributes.ReparsePoint)!=0)
                    throw new IOException("路径已改变或含链接：" + d.FullName);
        }
        static void Move(string from, string to, Change file)
        {
            CheckParents(from);
            CheckParents(to);
            CheckPath(from,file);
            File.Move(from,to);
        }

        public void Apply(string history, Action<int> progress = null, bool approveMerge = false)
        {
            if (Folder != null) throw new IOException("请重新生成计划。");
            if (plan.Merge && !approveMerge) throw new IOException("请先确认合并到已有目录：" + plan.Target);
            plan.Check();
            plan.Verify(false);
            Folder = Path.GetFullPath(Path.Combine(history,DateTime.Now.ToString("yyyyMMdd-HHmmss-") + Guid.NewGuid().ToString("N").Substring(0,8)));
            if (plan.Inside(Folder)) throw new IOException("日志目录不能位于待整理目录内。");
            Directory.CreateDirectory(Folder);
            CheckParents(Path.Combine(Folder,"计划.json"));
            plan.Export(Path.Combine(Folder,"计划.json"));
            Log(plan.Description + "  " + plan.Url + "\n" + plan.Summary);
            try {
                foreach (var row in plan.Rows.Where(x=>x.Create)) {
                    var dir = plan.Staging(row);
                    CheckParents(dir);
                    if (Directory.Exists(dir)) throw new IOException("季目录已出现：" + dir);
                    Directory.CreateDirectory(dir);
                    Log("创建 " + dir);
                }
                foreach (var row in plan.Rows.Where(x=>x.Move && !x.Directory).OrderBy(x=>x.Video ?? x.From)) {
                    var dest = plan.Staging(row);
                    Log("准备 " + row.From + " → " + dest);
                    Move(row.From,dest,row);
                    done.Push(row);
                    Log("完成 " + dest);
                    if (progress!=null) progress(done.Count);
                }
                if (!plan.Merge && plan.Root != plan.Target) {
                    Log("准备更名 " + plan.Root + " → " + plan.Target);
                    Directory.Move(plan.Root,plan.Target);
                    renamed = true;
                }
                plan.Verify(true);
                Log("核验通过 " + plan.Target + "\n" + string.Join("\n",plan.Rows.Select(x=>x.To + "    " + x.Reason)));
                Complete = true;
            } catch (Exception ex) {
                string state;
                try { Restore(); state="已恢复文件原路径，新建季目录如有则保留。"; }
                catch (Exception e) { state="未能完整回退，请核对日志：" + e.Message; }
                try { Log("失败 " + ex.Message + "\n" + state); } catch (IOException) { }
                throw new IOException(ex.Message + "\n" + state + "\n记录目录：" + Folder);
            }
        }
        void Restore()
        {
            if (renamed) { Directory.Move(plan.Target,plan.Root); renamed=false; }
            var errors = new List<string>();
            while (done.Count > 0) {
                var row = done.Pop();
                try { Move(plan.Staging(row),row.From,row); }
                catch (Exception ex) { errors.Add(ex.Message); }
            }
            if (errors.Count>0) throw new IOException(string.Join("\n",errors));
            plan.Verify(false,true);
        }
        public void Undo()
        {
            if (!Complete) throw new IOException("没有可撤销的执行记录。");
            plan.Verify(true);
            if (renamed && (Directory.Exists(plan.Root) || File.Exists(plan.Root))) throw new IOException("原根路径已被占用。");
            Log("准备撤销");
            Complete = false;
            try { Restore(); Log("已撤销并核验，保留创建的季目录。"); }
            catch (Exception ex) { Log("撤销异常，请核对 " + ex.Message); throw; }
        }
    }
}
