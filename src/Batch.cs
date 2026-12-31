using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;

namespace AnimeRenamer
{
    public class Job
    {
        public string Root, Query, Issue, Conflict;
        public Library Data;
        public Title[] Hits;
        public Title Match;
        public List<Episode> Episodes;
        public Plan Plan;
        public Run Run;
        public bool Manual, Failed;
        public string ConfirmedMain;

        // Only jobs that reached the planning stage can be rebuilt by a naming preference.
        public void Rebuild(NameParts parts)
        {
            if(ConfirmedMain==null || Run!=null || Failed) return;
            Plan=null;
            try {
                Plan=AnimeRenamer.Plan.Build(Data,Match,Episodes,ConfirmedMain,parts);
                if(!Manual) Plan.Rows[0].Reason+="；自动匹配：片名、动画类型、年份及视频信息已核对";
                Issue=null;
            } catch(Exception e) { Issue=e.Message; }
        }
        public string Folder { get { return Path.GetFileName(Root); } }
        public string Result { get { return Match==null ? Query : Match.Label; } }
        public bool Done { get { return Run!=null && Run.Complete; } }
        public bool Changed { get { return Plan!=null && Plan.Rows.Any(c=>c.Move || c.Create); } }
        public bool Ready { get { return !Done && Changed && Conflict==null && Issue==null; } }
        public string State {
            get { return Done?"已完成":Conflict!=null?"目录冲突":Failed?"处理失败":Issue!=null?"待确认":
                Plan==null?"等待处理":!Changed?"无需改名":Plan.Merge?"待合并":Manual?"已确认":"已匹配"; }
        }
        public string Note {
            get {
                if(Done) return "核验通过  ·  "+Run.Folder;
                if(Conflict!=null || Issue!=null) return Conflict??Issue;
                if(Plan==null) return "";
                return (Plan.Merge?"合并到已有目录    ":"")+string.Join("    ",new[]{"视频","字幕","外置音轨"}.Select(k=>k+" "+Plan.Rows.Count(c=>c.Kind==k)))+
                    (Plan.Missing.Count==0?"":"    未分配 "+Plan.Missing.Count+" 集");
            }
        }
        public string Info {
            get { return Root + (Plan==null?"":"\n→ "+Plan.Target) + (Match==null?"":"    "+Match.Link)+
                "\n"+Note + (Plan==null?"":"\n"+Plan.Summary) +
                (Run!=null && !Done && Run.Folder!=null?"\n操作记录  "+Run.Folder:""); }
        }
    }

    // No matching decision depends on the order returned by search or the file system.
    public class AutoPlanner
    {
        public NameParts Parts=NameParts.Group;
        public Func<string,Title[]> Search=Tmdb.Candidates;
        public Func<Title,Title> Detail=Tmdb.Detail;
        public Func<Title,Season[],List<Episode>> Episodes=Tmdb.Episodes;
        readonly Dictionary<string,Title[]> cache=new Dictionary<string,Title[]>(StringComparer.OrdinalIgnoreCase);
        static readonly Regex Year=new Regex(@"(?:^|[\s._（(\[])(?<y>(?:19|20)\d{2})(?=$|[\s._）)\]])");
        static readonly Regex SeasonTag=new Regex(@"(?i)(?<![a-z])(?:S(?:eason\s*)?|第)(\d{1,3})(?:季|(?=\b|E\d|_))");
        static readonly Regex Special=new Regex(@"(?i)(?:^|[\W_])(?:OVA|OAD|SP|NCOP|NCED|PV|CM|OP|ED|Extras?|Trailer|Specials?|Sample|Menu|Encore|Director.?s.Cut|Extended|DVD.Order|Absolute.Order)(?:\d|[\W_]|$)|总集篇|特别篇|番外篇|预告片|特典");
        static string Key(string name)
        {
            return Regex.Replace((name??"").Normalize(NormalizationForm.FormKC).ToUpperInvariant()
                .Replace('Ā','A').Replace('Ī','I').Replace('Ū','U').Replace('Ē','E').Replace('Ō','O'),@"[^\p{L}\p{Nd}]","");
        }
        static string[] Names(Title t)
        {
            return new[]{t.Main,t.Original,t.English}.Concat(t.Romanized).Select(Key).Where(x=>x.Length>0).Distinct().ToArray();
        }
        internal static bool Matches(Title item,string query) { return Names(item).Contains(Key(query)); }
        internal static bool PossibleAnimation(Title item)
        {
            return item.genre_ids==null || item.genre_ids.Length==0 || item.genre_ids.Contains(16);
        }
        static void Require(bool test,string message)
        {
            if(!test) throw new ReviewNeeded(message);
        }
        class ReviewNeeded:Exception { public ReviewNeeded(string reason):base(reason){} }

        public Job Prepare(string root)
        {
            var job=new Job {Root=root};
            try {
                job.Data=Library.Scan(root);
                var videos=job.Data.Videos.Where(v=>!v.File.Special).ToList();
                Require(videos.Count>0,"没有可自动确认的正片，请核对目录。");
                job.Query=Library.Suggest(root);
                string key=Key(job.Query);
                Require(key.Length>0,"未提取到片名，请手动搜索。");
                if(!cache.TryGetValue(job.Query,out job.Hits))
                    cache[job.Query]=job.Hits=Search(job.Query);
                Require(job.Hits.Length>0,"TMDB 搜索无结果，请尝试原名或编号。");
                var years=Year.Matches(job.Folder).Cast<Match>().Select(m=>m.Groups["y"].Value).Distinct().ToList();
                Require(years.Count<=1,"目录包含多个年份，请确认上映或首播年份。");
                var matches=job.Hits.Where(t=>Names(t).Contains(key) &&
                    PossibleAnimation(t) &&
                    (years.Count==0 || years.Contains(t.Year) || t.Year=="未知")).ToArray();
                Require(matches.Length>0,"片名、年份或动画类型不能与候选条目准确对应。");
                Require(matches.Length==1,"存在多个同名候选，请确认电影或剧集及年份。");
                var hit=matches[0];
                Require(!hit.PartialSearch || years.Count==1,"搜索结果有多页且缺少年份，请确认条目。");
                var item=Detail(hit);
                job.Match=item;
                item.English=hit.English;
                item.Romanized=hit.Romanized;
                Require(item.Link==hit.Link && Names(item).Contains(key) && item.Year==hit.Year &&
                    !string.IsNullOrWhiteSpace(item.Original) && !string.IsNullOrWhiteSpace(item.overview) &&
                    item.genres!=null && item.genres.Any(g=>g.id==16),"TMDB 详情证据不足，请核对名称、简介、类型和年份。");
                Require(item.Main.IndexOfAny(Path.GetInvalidFileNameChars())<0,"主标题含 Windows 禁用字符，请指定替代写法。");
                Require(!Special.IsMatch(job.Folder),"目录中有特别篇、版本或特殊排列标记。");
                var hints=SeasonTag.Matches(job.Folder).Cast<Match>().Select(m=>int.Parse(m.Groups[1].Value)).Distinct().ToList();
                if(!item.Tv) {
                    Require(videos.Count==1 && hints.Count==0 && !videos[0].Episode.HasValue,
                        "电影目录含多段视频或剧集标记，请确认正片和版本。");
                    job.Episodes=new List<Episode>();
                } else {
                    MapSeries(job,videos,hints);
                }
                foreach(var v in videos) {
                    Require(!v.Uncertain,"组名冲突或标记待辨认："+v.Source);
                    var source=item.Tv && Specials.IsOva(v)?Specials.Marker.Replace(v.Source," "):v.Source;
                    Require(!Special.IsMatch(source),"特殊内容或版本待确认："+v.Source);
                    Require(!Year.Matches(v.File.Stem).Cast<Match>().Any(m=>m.Groups["y"].Value!=item.Year),
                        "视频年份与 TMDB 不一致："+v.Source);
                    CheckVideoName(v,item);
                }
                var pending=job.Data.Tracks.FirstOrDefault(t=>t.VideoName==Library.Decide || t.OrphanIdx);
                Require(pending==null,"字幕或音轨需确认："+(pending==null?"":pending.Source));
                job.ConfirmedMain=item.Main;
                job.Rebuild(Parts);
            } catch(ReviewNeeded e) { job.Issue=e.Message; }
            catch(Exception e) { job.Failed=true; job.Issue=e.Message; }
            return job;
        }

        static void CheckVideoName(Video v,Title item)
        {
            string stem=Regex.Replace(v.File.Stem,@"\[[^\]]+\]|【[^】]+】"," ");
            if(!string.IsNullOrEmpty(v.Group)) stem=stem.Replace(v.Group," ");
            stem=Year.Replace(stem," ");
            if(item.Tv) {
                stem=Specials.Marker.Replace(stem," ");
                stem=Regex.Replace(stem,@"(?i)(?<![A-Za-z])(?:S\d{1,3}[ ._-]*E|EP?\.?\s*|第\s*)\d{1,4}(?:话|集)?|(?:^| - )\d{1,3}(?=$|[ ._-])"," ");
                stem=SeasonTag.Replace(stem," ");
            }
            stem=Regex.Replace(Naming.Strip(stem),@"(?i)(?<![a-z0-9])(?:CHS|CHT)(?![a-z0-9])"," ");
            var name=Key(stem);
            Require((item.Tv && name=="") || Names(item).Contains(name),"视频片名或版本与目录不一致："+v.Source);
            Require(!Regex.IsMatch(v.File.Stem,@"(?i)\b(?:ver(?:sion)?|rev)\.?\s*\d+|(?:^|[\W_\d])v\d+(?:[\W_]|$)"),
                "请确认视频版本标识："+v.Source);
        }

        void MapSeries(Job job,List<Video> videos,List<int> hints)
        {
            var all=job.Match.seasons??new Season[0];
            var seasons=all.Where(s=>s.season_number>0).ToArray();
            var ova=videos.Where(Specials.IsOva).ToArray();
            videos=videos.Where(v=>!Specials.IsOva(v)).ToList();
            var selected=new HashSet<int>();
            var codes=new HashSet<string>();
            foreach(var v in videos) {
                Require(v.Episode.HasValue && v.Episode>0 && !v.ConflictingNumbers,"无法确认普通集号："+v.Source);
                var dirs=SeasonTag.Matches(v.Source).Cast<Match>()
                    .Select(m=>int.Parse(m.Groups[1].Value)).Distinct().ToArray();
                int s=v.Season ?? (dirs.Length==1?dirs[0]:hints.Count==1?hints[0]:seasons.Length==1?seasons[0].season_number:-1);
                Require(s>0 && seasons.Any(x=>x.season_number==s) && (hints.Count==0 || hints.Contains(s)) &&
                    dirs.All(d=>d==s),"季号不明确或与目录冲突："+v.Source);
                var code=Episode.Key(s,v.Episode.Value);
                Require(codes.Add(code),"重复集号或多个版本："+code);
                selected.Add(s);
                v.Number=code;
            }
            if(ova.Length>0) {
                Require(all.Any(s=>s.season_number==0),"TMDB 未列出第 0 季，请手动核对 OVA 或勾选保留。");
                selected.Add(0);
            }
            var chosen=all.Where(s=>selected.Contains(s.season_number)).ToArray();
            job.Episodes=Episodes(job.Match,chosen);
            if(ova.Length>0) Specials.Suggest(job.Data,job.Episodes);
            var valid=new HashSet<string>(job.Episodes.Where(e=>e.season_number>0).Select(e=>e.Code));
            bool complete=codes.SetEquals(valid);
            foreach(var v in videos) {
                Require(valid.Contains(v.Number),"TMDB 所选季中不存在 "+v.Number+"，请确认跨季映射。");
                if(!v.Season.HasValue && !SeasonTag.IsMatch(Path.GetDirectoryName(v.Source)??"") && hints.Count==0)
                    Require(complete,"原始集号缺少季信息且与完整季列表不一致，请确认排列。");
            }
            if(ova.Any(v=>!v.ExactSubtitle || v.Episode.HasValue || v.ConflictingNumbers))
                throw new ReviewNeeded("请核对 OVA 字幕建议（"+ova.Count(v=>v.SuggestedCode!=null)+"/"+ova.Length+"），无法确定的可勾选保留。");
        }
    }

    public static class BatchPlans
    {
        internal static bool Overlap(string a,string b)
        {
            return Plan.Names.Equals(a,b) || a.StartsWith(b+"\\",StringComparison.OrdinalIgnoreCase) ||
                b.StartsWith(a+"\\",StringComparison.OrdinalIgnoreCase);
        }
        public static string[] NewRoots(IEnumerable<string> input,IEnumerable<Job> current)
        {
            var old=current.SelectMany(j=>j.Done?new[]{j.Root,j.Plan.Target}:new[]{j.Root}).ToList();
            var result=new List<string>();
            foreach(var raw in input) {
                var path=raw.Trim().Trim('"');
                if(!Regex.IsMatch(path,@"^(?:[A-Za-z]:[\\/]|\\\\[^\\?.]+\\[^\\]+\\)"))
                    throw new IOException("请输入文件夹的完整路径："+path);
                var dir=new DirectoryInfo(Path.GetFullPath(path));
                var full=dir.FullName.TrimEnd('\\');
                if(dir.Parent==null || File.Exists(full)) throw new IOException("请选择动画文件夹："+path);
                if(old.Concat(result).Any(x=>Plan.Names.Equals(x,full))) continue;
                if(old.Concat(result).Any(x=>Overlap(x,full))) throw new IOException("不能同时导入父目录与其子目录："+full);
                result.Add(full);
            }
            return result.ToArray();
        }
        public static void CheckConflicts(IEnumerable<Job> source)
        {
            var jobs=source.ToList();
            foreach(var job in jobs) job.Conflict=null;
            foreach(var job in jobs.Where(x=>x.Plan!=null && !x.Done)) {
                var other=jobs.FirstOrDefault(x=>x!=job && (Overlap(job.Plan.Target,x.Root) ||
                    (x.Plan!=null && Overlap(job.Plan.Target,x.Plan.Target))));
                if(other!=null) job.Conflict="目标与另一个任务重叠，请移除冲突项或重新匹配："+other.Root;
            }
        }
        public static void Execute(Job job,string history,bool approveMerge=false)
        {
            if(!job.Ready) throw new IOException("该任务尚未就绪。");
            job.Run=new Run(job.Plan);
            try { job.Run.Apply(history,approveMerge:approveMerge); }
            catch(Exception ex) { job.Failed=true; job.Issue=ex.Message; }
        }
    }
}
