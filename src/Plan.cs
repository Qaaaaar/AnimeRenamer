using System;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Collections.Generic;
using System.Web.Script.Serialization;

namespace AnimeRenamer
{
    public class Change
    {
        public string Kind { get; set; }
        public string From { get; set; }
        public string To { get; set; }
        public string SourceLabel { get; set; }
        public string TargetLabel { get; set; }
        public string Reason { get; set; }
        public string Video { get; set; }
        public long Size { get; set; }
        public long Time { get; set; }
        public string Extension { get; set; }
        public bool Directory { get; set; }
        public bool Create { get; set; }
        public bool Move { get; set; }
        public bool Merge { get; set; }
        public string Action { get { return Merge ? "合并" : Create ? "创建" : Move ? "整理" : "保留"; } }
        public string Detail { get { return From + "\n→ " + To + "\n" + Reason + (Video == null ? "" : "\n对应视频  " + Video); } }
    }

    public class Plan
    {
        public string Root, Target, Url, Description, Summary;
        // A merge keeps both roots. Existing target entries never become move/undo operations.
        List<Entry> existingTarget;
        public bool Merge { get { return existingTarget!=null; } }
        public List<Change> Rows = new List<Change>();
        public List<string> Missing = new List<string>();
        public List<string> Repeated = new List<string>();
        public static readonly StringComparer Names = StringComparer.OrdinalIgnoreCase;

        public static void Valid(string name)
        {
            if (string.IsNullOrWhiteSpace(name) || name.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0 ||
                name.TrimEnd(' ','.') != name || name.Length > 255 ||
                Regex.IsMatch(name,@"(?i)^(CON|NUL|COM[1-9¹²³]|LPT[1-9¹²³]|PRN|AUX|CONIN\$|CONOUT\$) *(\.|$)"))
                throw new IOException("Windows 不允许此名称，请核对：" + name);
        }
        static string Suffix(string value)
        {
            if (string.IsNullOrEmpty(value)) return "";
            Valid(value);
            if (value.StartsWith(".") || value.Trim() != value) throw new IOException("后缀无需首个句点或首尾空格：" + value);
            return "." + value;
        }
        static string Under(string root, string relative)
        {
            var path = Path.GetFullPath(Path.Combine(root, relative));
            if (!path.StartsWith(root + "\\",StringComparison.OrdinalIgnoreCase) || path.Length >= 260)
                throw new IOException("目标路径越界或过长：" + path);
            return path;
        }
        public string Staging(Change c) { return Merge ? c.To : Under(Root, c.To.Substring(Target.Length+1)); }
        static bool Exists(string path) { return Directory.Exists(path) || File.Exists(path); }
        public static Plan Build(Library lib, Title title, List<Episode> episodes, string main,NameParts parts=NameParts.Group)
        {
            Valid(main);
            if (main != title.Main && title.Main.IndexOfAny(Path.GetInvalidFileNameChars()) < 0)
                throw new IOException("须使用 TMDB 主标题。");
            if (!Regex.IsMatch(title.Year,@"^\d{4}$")) throw new IOException("缺少 TMDB 年份。");
            var baseName = main + " (" + title.Year + ")";
            Valid(baseName);
            var plan = new Plan {
                Root = lib.Root, Target = Under(Path.GetDirectoryName(lib.Root),baseName),
                Url = title.Link, Description = title.Label + " · " + title.Original + " · " + title.Date
            };
            if (lib.Root != plan.Target && Names.Equals(lib.Root,plan.Target))
                throw new IOException("根目录仅大小写不同，请先手动核对目录名。");
            if (plan.Root!=plan.Target && Directory.Exists(plan.Target))
                plan.existingTarget=Library.Scan(plan.Target,false).Entries;
            string labels=string.Join("、",Naming.Selected(parts).Select(f=>f.Label));
            plan.Rows.Add(new Change {Kind="动画文件夹",From=plan.Root,To=plan.Target,Directory=true,
                Merge=plan.Merge,Move=!plan.Merge && plan.Root!=plan.Target,
                Reason=(plan.Merge?"合并到已有目录，仅移动已确认的视频及附件，保留原目录和其他文件。":"")+
                    plan.Description + "  " + title.Link+"；文件名保留 "+(labels==""?"无可选字段":labels)});
            plan.Rows[0].SourceLabel=Path.GetFileName(plan.Root);
            plan.Rows[0].TargetLabel=baseName;
            var map = new Dictionary<Entry, Change>();
            foreach (var f in lib.Entries) {
                var row = new Change {From=f.PathName,To=plan.Merge?f.PathName:Under(plan.Target,f.Relative),Directory=f.Kind=="目录",
                    Kind=f.Kind,Size=f.Size,Time=f.Time,Extension=f.Ext,Reason="保留名称及相对位置"};
                map.Add(f,row);
            }
            var dirs = new HashSet<string>(Names);
            var codes = new List<string>();
            var videos = lib.Videos.ToDictionary(x=>x.Source);
            foreach (var tr in lib.Tracks) {
                if (tr.VideoName == Library.Decide || (!videos.ContainsKey(tr.VideoName) && tr.VideoName != Library.Unmatched))
                    throw new IOException("请核对附件，选择对应视频或明确保留未匹配文件：" + tr.Source);
                if (tr.OrphanIdx && tr.VideoName != Library.Unmatched)
                    throw new IOException("缺少配对 SUB，不能单独移动 IDX：" + tr.Source);
                if (tr.VideoName == Library.Unmatched)
                    foreach (var f in tr.Files) map[f].Reason = "未匹配" + f.Kind + "，保留原名及相对位置";
            }
            foreach (var v in lib.Videos) {
                var row = map[v.File];
                var linked = lib.Tracks.Where(x=>x.VideoName==v.Source).ToList();
                string reason;
                string dest = null;
                if (v.Keep) {
                    reason = v.File.Special ? "SP 保留原名，未确认具体对应项" : "用户选择保留原名";
                } else {
                    var code = "";
                    var dir = "";
                    reason = "电影正片";
                    if (title.Tv) {
                        var ep = episodes.SingleOrDefault(e=>Names.Equals(e.Code,v.Number));
                        if (ep == null) throw new IOException("请选择已加载的 TMDB 集号，或勾选保留：" + v.Source);
                        code = ep.Code;
                        codes.Add(code);
                        dir = "S" + ep.season_number;
                        dirs.Add(dir);
                        reason = ep.Label + "  " + ep.air_date;
                        if (code==v.SuggestedCode) reason+="；"+v.SubtitleHint;
                    }
                    var suffix=new StringBuilder();
                    foreach(var field in Naming.Selected(parts)) {
                        var value=field.Part==NameParts.Group?v.Group:v.Tags[field.Key];
                        if(string.IsNullOrEmpty(value)) continue;
                        if(value.Contains(" / ")) throw new IOException(field.Label+"存在多个标记，请双击对应列核对："+value+"\n"+v.Source);
                        suffix.Append(Suffix(value));
                    }
                    dest = Path.Combine(dir,baseName + code + suffix + Suffix(v.Version));
                    Valid(Path.GetFileName(dest) + v.File.Ext);
                    row.To = Under(plan.Target,dest+v.File.Ext);
                    row.Move = row.From != plan.Staging(row);
                    reason += "；组名 " + (!parts.HasFlag(NameParts.Group)?"不保留":string.IsNullOrEmpty(v.Group) ? "无" : v.Group) +
                        "；版本 " + (string.IsNullOrEmpty(v.Version) ? "默认" : v.Version);
                }
                if (!linked.Any(x=>x.Kind=="字幕")) reason += "；无外置字幕";
                row.Reason = reason + (v.Evidence=="" ? "" : "；来源 " + v.Evidence);
                foreach (var tr in linked)
                    foreach (var f in tr.Files) {
                        var part = map[f];
                        part.Video = v.File.PathName;
                        part.Reason = (v.Keep ? reason : "同步归档 · " + (tr.Suffix ?? "")) + "；" + tr.Notes;
                        if (v.Keep) continue;
                        var name = dest + Suffix(tr.Suffix) + f.Ext;
                        Valid(Path.GetFileName(name));
                        part.To = Under(plan.Target,name);
                        part.Move = part.From != plan.Staging(part);
                    }
            }
            if (!lib.Videos.Any(v=>!v.Keep)) throw new IOException("没有选中可整理的视频。");
            foreach (var dir in dirs) {
                var existing = (plan.existingTarget??lib.Entries).FirstOrDefault(x=>Names.Equals(x.Relative,dir));
                if (existing == null)
                    plan.Rows.Add(new Change {Kind="季目录",Directory=true,Create=true,From="",To=Under(plan.Target,dir),Reason="按实际集号创建"});
                else if (existing.Relative != dir || existing.Kind != "目录")
                    throw new IOException("季目录名称冲突：" + existing.PathName);
                else if (plan.Merge)
                    plan.Rows.Add(new Change {Kind="季目录",Directory=true,From=existing.PathName,To=existing.PathName,Reason="复用目标中的季目录"});
                else { map[existing].Reason="复用已有季目录"; map[existing].Kind="季目录"; }
            }
            plan.Rows.AddRange(lib.Entries.Select(f=>map[f]));
            foreach(var row in plan.Rows.Skip(1)) {
                row.SourceLabel=row.Create ? "—" : plan.Merge ? row.From : row.From.Substring(plan.Root.Length+1);
                row.TargetLabel=plan.Merge ? row.To : row.To.Substring(plan.Target.Length+1);
            }
            plan.Missing = episodes.Where(e=>!codes.Contains(e.Code)).Select(e=>e.Label).ToList();
            plan.Repeated = codes.GroupBy(x=>x).Where(g=>g.Count()>1).Select(g=>g.Key).ToList();
            var counts = new[]{"视频","字幕","外置音轨"}.Select(k=>k + " " + plan.Rows.Count(x=>x.Kind==k && x.Move) + "/" + plan.Rows.Count(x=>x.Kind==k));
            plan.Summary = (plan.Merge?"合并至已有目录    ":"")+"改名或归档 / 总数    " + string.Join("    ",counts) +
                "    SP 保留 " + lib.Videos.Count(v=>v.File.Special && v.Keep) +
                "    无字幕 " + plan.Rows.Count(x=>x.Kind=="视频" && x.Reason.Contains("无外置字幕")) +
                "    未配字幕 " + plan.Rows.Count(x=>x.Reason.StartsWith("未匹配字幕")) +
                "    未配音轨 " + plan.Rows.Count(x=>x.Reason.StartsWith("未匹配外置音轨"));
            plan.Check();
            return plan;
        }
        public void Check()
        {
            if (Merge) Library.CheckedRoot(Target);
            else if (Root != Target && Exists(Target)) throw new IOException("目标根路径已占用，请重新匹配：" + Target);
            var conflict = Rows.GroupBy(x=>x.To,Names).FirstOrDefault(g=>g.Count()>1);
            if (conflict != null) throw new IOException("多个来源指向同一目标，请核对版本或后缀：\n" +
                conflict.Key + "\n" + string.Join("\n",conflict.Select(x=>x.From)));
            var occupied=new List<string>();
            foreach (var c in Rows.Skip(1)) {
                var path = Staging(c);
                if (Merge && (c.Create || c.Move) && !path.StartsWith(Target+"\\",StringComparison.OrdinalIgnoreCase))
                    throw new IOException("合并路径越界：" + path);
                if ((c.Create || c.Move) && Exists(path)) occupied.Add(path);
                if (c.Create && path.Length >= 248) throw new IOException("季目录路径过长：" + path);
            }
            if (occupied.Count>0) throw new IOException("目标已占用，禁止覆盖（"+occupied.Count+" 项）：\n"+string.Join("\n",occupied));
        }
        public void Verify(bool after, bool allowCreated = false)
        {
            var lib = Library.Scan(after && !Merge ? Target : Root,false);
            var current = lib.Entries.ToDictionary(f=>f.PathName,StringComparer.Ordinal);
            if (Merge) {
                foreach (var item in Library.Scan(Target,false).Entries) current.Add(item.PathName,item);
                foreach (var item in existingTarget)
                    VerifyEntry(current,item.PathName,item.Size,item.Time,item.Kind=="目录");
            }
            foreach (var row in Rows.Skip(1)) {
                // Reused season directories are already accounted for in the target snapshot.
                if (Merge && row.Kind=="季目录" && !row.Create) continue;
                var path = after ? row.To : row.From;
                if (!after && row.Create) {
                    if (allowCreated && current.ContainsKey(Staging(row))) VerifyEntry(current,Staging(row),0,0,true);
                    continue;
                }
                VerifyEntry(current,path,row.Size,row.Time,row.Directory);
            }
            if (current.Count != 0) throw new IOException("目录中出现额外文件或文件夹：" + current.Keys.First());
        }
        static void VerifyEntry(Dictionary<string,Entry> current,string path,long size,long time,bool directory)
        {
            Entry f;
            if (!current.TryGetValue(path,out f) || f.Size!=size || f.Time!=time || (f.Kind=="目录")!=directory)
                throw new IOException("路径、大小或修改时间发生变化：" + path);
            current.Remove(path);
        }
        public void Export(string path)
        {
            var full = Path.GetFullPath(path);
            if (Inside(full)) throw new IOException("请把计划保存到动画目录之外。");
            WriteJson(full,this);
        }
        internal static void WriteJson(string full,object data)
        {
            var json = new JavaScriptSerializer { MaxJsonLength=int.MaxValue }.Serialize(data);
            using (var stream = new FileStream(full,FileMode.CreateNew,FileAccess.Write,FileShare.None))
            using (var writer = new StreamWriter(stream,new UTF8Encoding(true))) writer.Write(json);
        }
        public bool Inside(string full)
        {
            return new[]{Root,Target}.Any(dir=>Names.Equals(dir,full) || full.StartsWith(dir+"\\",StringComparison.OrdinalIgnoreCase));
        }
    }
}
