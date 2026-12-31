using System;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Collections.Generic;
using System.Threading.Tasks;
using Microsoft.Win32;

namespace AnimeRenamer
{
    public partial class App
    {
        readonly List<Job> jobs=new List<Job>();
        Job editing;
        List<Job> preview;
        List<Change> previewRows;
        volatile bool stop;
        Job Selected { get { return Table("Jobs").SelectedItem as Job; } }

        void InitQueue()
        {
            var grid=Table("Jobs");
            Column(grid,"原始文件夹","Folder",0);
            Column(grid,"TMDB 条目 / 搜索词","Result",0);
            Column(grid,"资源 / 待处理原因","Note",0);
            grid.SelectionChanged+=(s,e)=>ShowJob();
            grid.MouseDoubleClick+=(s,e)=>{
                var node=e.OriginalSource as DependencyObject;
                if(node!=null && ItemsControl.ContainerFromElement(grid,node) is DataGridRow) Review();
            };
            Btn("Browse").Click+=(s,e)=>Pick();
            Btn("AddJobs").Click+=(s,e)=>Pick();
            Btn("ReviewJob").Click+=(s,e)=>Review();
            Btn("ToQueue").Click+=(s,e)=>Page(0);
            Btn("Scan").Click+=(s,e)=>ReadLines();
            Box("Folder").KeyDown+=(s,e)=>{ if(e.Key==Key.Enter && Keyboard.Modifiers==ModifierKeys.Control) ReadLines(); };
            Btn("StopBatch").Click+=(s,e)=>{stop=true; Btn("StopBatch").IsEnabled=false;};
            Btn("RetryAll").Click+=(s,e)=>{
                var failed=jobs.Where(j=>j.Failed && j.Plan==null).ToList();
                if(failed.Count>0) Work("正在重试匹配…",()=>PrepareJobs(failed));
            };
            Get<CheckBox>("OnlyIssues").Click+=(s,e)=>RefreshQueue();
            Btn("Retry").Click+=(s,e)=>{
                var old=Selected;
                if(old==null || old.Done) return;
                if(old.Manual && !Confirm("重新扫描会替换本项的手动计划，是否继续？")) return;
                Work("正在重新扫描并匹配…",async ()=>{
                    var updated=await Task.Run(()=>new AutoPlanner{Parts=parts}.Prepare(old.Root));
                    jobs[jobs.IndexOf(old)]=updated;
                    editing=updated;
                    RefreshQueue();
                });
            };
            Btn("RemoveJob").Click+=(s,e)=>{
                var old=Selected;
                if(old==null || (old.Done && !Confirm("移除记录将无法在本次会话撤销这一项。继续？"))) return;
                jobs.Remove(old);
                Page(0);
            };
            Btn("ClearJobs").Click+=(s,e)=>{
                if(!Confirm("清空队列和本次会话的撤销记录？已整理的文件和磁盘日志保持不变。")) return;
                jobs.Clear();
                editing=null;
                Get<CheckBox>("OnlyIssues").IsChecked=false;
                Page(0);
            };
        }
        void Pick(bool parent=false)
        {
            try { ImportFolders(FolderPicker.Pick(Window,parent),parent); }
            catch(Exception e) { Error("未能打开多选窗口，可直接拖入多个目录。\n"+e.Message); }
        }
        void ReadLines()
        {
            var lines=Box("Folder").Text.Split(new[]{'\r','\n'},StringSplitOptions.RemoveEmptyEntries)
                .Where(x=>!string.IsNullOrWhiteSpace(x)).ToArray();
            if(lines.Length==0) { Error("请输入动画文件夹路径。"); return; }
            ImportFolders(lines);
        }
        void ImportFolders(string[] input,bool parent=false)
        {
            if(input.Length==0) return;
            Work("检查导入范围…",async ()=>{
                if(input.Length==1) {
                    var root=await Task.Run(()=>BatchPlans.NewRoots(input,new Job[0]).Single());
                    var result=await Discover(root,parent);
                    if(result==null) return;
                    if(result.Expanded) { ShowDiscovery(root,result); return; }
                }
                await Enqueue(input);
            });
        }
        async Task Enqueue(string[] input)
        {
            var paths=await Task.Run(()=>BatchPlans.NewRoots(input,jobs));
            if(paths.Length==0) { Status("这些目录已在队列中。"); return; }
            var added=paths.Select(root=>new Job{Root=root}).ToList();
            jobs.AddRange(added);
            Box("Folder").Text="";
            Get<CheckBox>("OnlyIssues").IsChecked=false;
            editing=null;
            Page(0);
            await PrepareJobs(added);
        }
        async Task PrepareJobs(List<Job> pending)
        {
            var planner=new AutoPlanner{Parts=parts};
            Show("StopBatch",true); Btn("StopBatch").IsEnabled=true; stop=false;
            try {
                for(int i=0;i<pending.Count;i++) {
                    var old=pending[i];
                    if(stop) { old.Issue="已停止，请重新匹配。"; old.Failed=true; continue; }
                    Status("扫描并匹配  "+(i+1)+" / "+pending.Count+"    "+old.Folder);
                    var job=await Task.Run(()=>planner.Prepare(old.Root));
                    jobs[jobs.IndexOf(old)]=job;
                    Table("Jobs").Items.Refresh();
                }
            } finally {
                Show("StopBatch",false);
                RefreshQueue();
            }
        }

        void RefreshQueue()
        {
            BatchPlans.CheckConflicts(jobs);
            int count=jobs.Count(x=>x.Ready);
            var issues=jobs.Where(x=>x.Issue!=null || x.Conflict!=null).ToList();
            string totals="共 "+jobs.Count+" 部    ·    就绪 "+count+"    ·    待处理 "+issues.Count+
                "    ·    无需改名 "+jobs.Count(x=>x.State=="无需改名")+"    ·    已完成 "+jobs.Count(x=>x.Done);
            Say("Heading","批量整理队列");
            Say("Intro",totals);
            var grid=Table("Jobs");
            var current=editing??Selected;
            editing=null;
            var filter=Get<CheckBox>("OnlyIssues");
            if(issues.Count==0) filter.IsChecked=false;
            filter.IsEnabled=issues.Count>0;
            var shown=filter.IsChecked==true ? issues : jobs;
            grid.ItemsSource=null;
            grid.ItemsSource=shown;
            grid.SelectedItem=shown.Contains(current)?current:(issues.FirstOrDefault()??shown.FirstOrDefault());
            if(Selected!=null) grid.ScrollIntoView(Selected);
            ShowJob();
            Show("RetryAll",jobs.Any(j=>j.Failed && j.Plan==null));
            Btn("Next").IsEnabled=count>0;
            Btn("Next").Content="预览就绪计划（"+count+"） →";
            Status("双击可核对单项。预览包含全部就绪目录，跳过待处理项。");
        }
        void ShowJob()
        {
            var j=Selected;
            Box("JobDetails").Text=j==null?"":j.Info;
            Btn("ReviewJob").IsEnabled=j!=null && j.Data!=null && j.Data.Videos.Count>0 && !j.Done;
            Btn("RemoveJob").IsEnabled=j!=null;
            Btn("Retry").IsEnabled=j!=null && !j.Done;
            Show("Undo",j!=null && j.Done);
        }
        void Review()
        {
            var job=Selected;
            if(job==null || job.Data==null || job.Data.Videos.Count==0 || job.Done || busy) return;
            editing=job;
            library=job.Data.ForReview();
            editingTracks=library.Tracks.Any(t=>t.VideoName==Library.Decide);
            lastTitle=null; episodes=null;
            ClearTitle();
            Box("Query").Text=job.Query??"";
            List("Results").ItemsSource=null;
            List("Results").ItemsSource=job.Hits;
            title=job.Match;
            if(title!=null) DisplayTitle();
            if(title!=null && job.Episodes!=null) {
                episodes=job.Episodes;
                lastTitle=title.Link;
                if(title.Tv) {
                    List("Seasons").UnselectAll();
                    foreach(var s in title.seasons.Where(s=>episodes.Any(e=>e.season_number==s.season_number)))
                        List("Seasons").SelectedItems.Add(s);
                }
                if(job.ConfirmedMain!=null) Box("ReplaceTitle").Text=job.ConfirmedMain;
                SetupTables();
                Page(2);
            } else Page(1);
            if(job.Issue!=null || job.Conflict!=null) Status(job.Conflict??job.Issue);
        }

        void DisplayTitle()
        {
            Say("Title",title.Main);
            Say("Original",(title.Tv?"剧集首播":"电影上映")+"  "+title.Date+"   ·   "+title.Original);
            Box("Link").Text=title.Link;
            Say("Overview",title.overview??"");
            Say("SeasonHint",title.Tv?"选择资源涉及的季（可多选）":"电影正片将直接放在电影根目录");
            Show("Seasons",title.Tv);
            List("Seasons").ItemsSource=title.seasons;
            if(title.Tv && title.seasons!=null && title.seasons.Count(x=>x.season_number>0)==1)
                List("Seasons").SelectedItem=title.seasons.First(x=>x.season_number>0);
            if(title.Tv && title.seasons!=null && library.Videos.Any(Specials.IsOva)) {
                var zero=title.seasons.FirstOrDefault(x=>x.season_number==0);
                if(zero!=null) List("Seasons").SelectedItems.Add(zero);
            }
            Show("Replacement",title.Main.IndexOfAny(Path.GetInvalidFileNameChars())>=0);
            Box("ReplaceTitle").Text=title.Main;
            Btn("Next").IsEnabled=true;
            Status(Counts()+"    ·    请确认条目类型和身份。");
        }

        void PreviewBatch()
        {
            BatchPlans.CheckConflicts(jobs);
            preview=jobs.Where(j=>j.Ready).ToList();
            previewRows=preview.SelectMany(j=>j.Plan.Rows).ToList();
            var counts=new[]{"视频","字幕","外置音轨"}.Select(k=>k+" "+previewRows.Count(c=>c.Kind==k && c.Move));
            Say("Intro","本次执行 "+preview.Count+" 部，跳过 "+(jobs.Count-preview.Count)+" 部。选择任一行查看完整路径。");
            Say("Summary","改名或归档    "+string.Join("    ",counts)+"    ·    新建季目录 "+previewRows.Count(c=>c.Create)+
                "    ·    更名根目录 "+previewRows.Count(c=>c.Directory && c.Move)+"    ·    合并 "+preview.Count(j=>j.Plan.Merge));
            var warnings=preview.Where(j=>j.Plan.Missing.Count>0 || j.Plan.Repeated.Count>0)
                .Select(j=>j.Folder+(j.Plan.Missing.Count==0?"":"    未分配 "+string.Join("、",j.Plan.Missing))+
                    (j.Plan.Repeated.Count==0?"":"    重复 "+string.Join("、",j.Plan.Repeated))).ToList();
            Say("Warnings",warnings.Count>0?string.Join("    |    ",warnings):"所选季无未分配或重复集号。电影按独立条目归档。");
            Box("Filter").Text="";
            Filter();
            Btn("Next").IsEnabled=preview.Count>0;
            Status("筛选只影响显示。可导出包含每部动画完整路径的计划。");
        }
        void ExecuteBatch()
        {
            var merges=preview.Where(j=>j.Plan.Merge).ToArray();
            var notice=merges.Length==0?"":"\n\n确认合并到以下已有目录？仅移动已选视频及对应附件，原目录和其余文件留在原处。遇到冲突停止该部，不覆盖。\n"+
                string.Join("\n",merges.Take(5).Select(j=>j.Folder+" → "+j.Plan.Target))+
                (merges.Length>5?"\n另有 "+(merges.Length-5)+" 部，详见预览中的“合并”行。":"");
            if(preview.Count==0 || !Confirm("执行预览中的 "+preview.Count+" 部动画？其他 "+(jobs.Count-preview.Count)+" 部将跳过。\n\n"+
                Get<TextBlock>("Summary").Text+notice+"\n\n逐部核验，失败时尝试回退该部，其他独立项目继续。")) return;
            Work("正在执行计划…",async ()=>{
                Show("StopBatch",true); Btn("StopBatch").IsEnabled=true; stop=false;
                try {
                    for(int i=0;i<preview.Count && !stop;i++) {
                        var j=preview[i];
                        Status("执行与核验  "+(i+1)+" / "+preview.Count+"    "+j.Folder);
                        await Task.Run(()=>BatchPlans.Execute(j,history,merges.Contains(j)));
                    }
                } finally {
                    Show("StopBatch",false);
                    Page(0);
                    Status("本次核验通过 "+preview.Count(j=>j.Done)+" 部，失败 "+preview.Count(j=>j.Failed)+
                        " 部，未执行 "+preview.Count(j=>j.Ready)+" 部。选择已完成项可查看日志目录或撤销。");
                }
            });
        }
        void Undo()
        {
            var j=Selected;
            if(j==null || !j.Done || !Confirm("恢复以下动画整理前的路径？新建季目录将保留。\n"+j.Plan.Target)) return;
            Work("正在撤销并检查…",async ()=>{
                try {
                    await Task.Run(()=>j.Run.Undo());
                    j.Issue="已撤销，请重新匹配后再执行。";
                } catch(Exception e) {
                    if(!j.Done) { j.Failed=true; j.Issue=e.Message; }
                    throw;
                } finally { RefreshQueue(); }
            });
        }
        void Export()
        {
            var dialog=new SaveFileDialog {Filter="JSON 计划|*.json",FileName="动画整理计划-"+DateTime.Now.ToString("yyyyMMdd-HHmmss")+".json",OverwritePrompt=false};
            if(dialog.ShowDialog(Window)!=true) return;
            string path=Path.GetFullPath(dialog.FileName);
            Work("正在导出…",async ()=>{
                if(jobs.Any(j=>path.StartsWith(j.Root+"\\",StringComparison.OrdinalIgnoreCase) ||
                    (j.Plan!=null && j.Plan.Inside(path)))) throw new IOException("请把计划保存到队列中的动画目录之外。");
                await Task.Run(()=>Plan.WriteJson(path,preview.Select(j=>j.Plan).ToArray()));
                Status("已导出  "+path);
            });
        }
    }
}
