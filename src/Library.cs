using System;
using System.IO;
using System.Linq;
using System.Collections.Generic;
using System.Text.RegularExpressions;

namespace AnimeRenamer
{
    public class Entry
    {
        public string PathName, Relative, Stem, Ext, Kind;
        public long Size, Time;
        public bool Special;
    }

    public class Video
    {
        public Entry File;
        public string Source { get { return File.Relative; } }
        public string Number { get; set; }
        public string Group { get; set; }
        public string Version { get; set; }
        public Dictionary<string,string> Tags { get; set; }
        public bool Keep { get; set; }
        public string Notes { get; set; }
        public string SubtitleHint;
        internal string SubtitleCue;
        internal string[] HintSources;
        public string SuggestedCode;
        public bool ExactSubtitle;
        public string ReviewNotes { get { return string.IsNullOrEmpty(SubtitleHint)?Notes:SubtitleHint+"  "+SubtitleCue+"  "+Notes; } }
        public string Evidence;
        public string ReleaseGroup;
        public int? Season, Episode;
        public bool ConflictingNumbers;
        public bool Uncertain;
        internal Video Copy()
        {
            var copy=(Video)MemberwiseClone();
            copy.Tags=new Dictionary<string,string>(Tags);
            return copy;
        }
    }

    public class Track
    {
        public List<Entry> Files = new List<Entry>();
        public string Source { get { return Files[0].Relative + (Files.Count == 2 ? "  (+ .sub)" : ""); } }
        public string Kind { get { return Files[0].Kind; } }
        public string VideoName { get; set; }
        public string Suffix { get; set; }
        public string Notes { get; set; }
        public bool OrphanIdx;
        internal Track Copy() { return (Track)MemberwiseClone(); }
    }

    public class Library
    {
        public string Root;
        public List<Entry> Entries = new List<Entry>();
        public List<Video> Videos = new List<Video>();
        public List<Track> Tracks = new List<Track>();
        public Library ForReview()
        {
            return new Library {Root=Root,Entries=Entries,Videos=Videos.Select(v=>v.Copy()).ToList(),
                Tracks=Tracks.Select(t=>t.Copy()).ToList()};
        }
        public const string Unmatched = "（未匹配，保留）";
        public const string Decide = "（请选择对应视频）";
        static readonly string[] VideoExt = ".mkv .mp4 .avi .mov .ts .m4v .webm .m2ts .mpg .mpeg .wmv .flv .rmvb".Split();
        static readonly string[] SubExt = ".ass .ssa .srt .vtt .sup .sub .idx .smi .ttml".Split();
        static readonly Regex Ep = new Regex(@"(?i)(?<![A-Za-z])(?:S(?<s>\d{1,3})[ ._-]*E|EP?\.?\s*|第\s*)(?<e>\d{1,4})(?!\d)|(?:^|[\[【]| - )(?<e>\d{1,3})(?=(?:v\d+)?(?:[\]】 ._-]|$))");
        static readonly Regex Technical = new Regex(@"(?ix)^(?>(?:\d{3,4}[pxi]\d*|[248]K|BD(?:Rip|Remux|MV)?|Blu-?ray|Web(?:-?DL|Rip)?|DVD(?:rip)?|HEVC|AV1|[xh]\.?26[45]|AVC|AAC|AC3|FLAC|OPUS|DTS|HDR10?\+?|HDR|DV|Hi10p|\d+bit|CH[ST]|GB|BIG5|内嵌字幕|简日双语|S\d+(?:E\d+)?|\d+(?:-\d+)?(?:v\d+)?|SPs?|OVA|TV|Fin|END|v\d+|[a-f0-9]{8}|Ma10p|Hi10|YUV\d*p?)[ +_.&-]*)+$");
        const string GroupTag=@"(?:VCB-Studio|LoliHouse|Erai-raws|SubsPlease|Lilith-Raws|7³ACG|SweetSub|桜都字幕组|[\w-]+字幕组|[\w-]+-Raws)";
        static readonly Regex Known = new Regex(@"(?i)^(?:[\w-]+\s*[&+]\s*)*" + GroupTag + @"(?:\s*[&+]\s*[\w-]+)*$");
        static readonly Regex PlainGroup = new Regex(@"(?i)(?:^|[ ._-])(" + GroupTag + @"(?:[&+]" + GroupTag + @")*)(?=$|[ ._])");
        static readonly Regex Brackets = new Regex(@"\[([^\]]+)\]|【([^】]+)】");
        static bool IsTechnical(string tag)
        {
            if(Technical.IsMatch(tag) || Regex.IsMatch(tag,@"(?i)^(OVA|OAD)[ ._-]*\d*$")) return true;
            var rest=Naming.Strip(tag).Trim(' ','.','_','-','+','&');
            return rest.Length==0 || Technical.IsMatch(rest);
        }

        public static string Suggest(string folder)
        {
            var s = Brackets.Replace(Path.GetFileName(folder), " ");
            s=Naming.Strip(PlainGroup.Replace(s," "));
            s=Regex.Replace(s, @"[._ ]+", " ").Trim(' ', '-');
            s=Regex.Replace(s, @"(?i)\s*(?:[（(](?:19|20)\d{2}[）)]|(?<![A-Za-z])S\d{1,3}\b|Season\s*\d+|第[一二三四五六七八九十\d]+季|\b(?:2160p|1080p|720p|BDRip|WEB-DL)\b).*", "");
            return Regex.Replace(s,@"\s+(?:19|20)\d{2}$","").Trim(' ', '-');
        }

        internal static DirectoryInfo CheckedRoot(string path)
        {
            var d = new DirectoryInfo(Path.GetFullPath(path));
            if (!d.Exists || d.Parent == null) throw new IOException("目录不存在或是盘符根目录："+path);
            for (var p = d; p != null; p = p.Parent)
                CheckLink(p);
            return d;
        }
        internal static bool IsVideo(string ext) { return VideoExt.Contains(ext.ToLowerInvariant()); }
        internal static bool IsTrack(string ext) { return SubExt.Contains(ext.ToLowerInvariant()) || ext.Equals(".mka",StringComparison.OrdinalIgnoreCase); }
        public static Library Scan(string path, bool match=true)
        {
            var d=CheckedRoot(path);
            var lib = new Library { Root = d.FullName.TrimEnd('\\') };
            lib.Walk(d);
            if (!match) return lib;
            lib.Entries = lib.Entries.OrderBy(x => x.Relative, StringComparer.OrdinalIgnoreCase).ToList();
            foreach (var f in lib.Entries.Where(x => x.Kind == "视频"))
                lib.Videos.Add(Parse(f, d.Name));
            lib.Match();
            return lib;
        }
        static void CheckLink(FileSystemInfo p)
        {
            if ((p.Attributes & FileAttributes.ReparsePoint) != 0)
                throw new IOException("为防止越界，不处理链接或重解析点：" + p.FullName);
        }
        void Walk(DirectoryInfo dir)
        {
            foreach (var node in dir.EnumerateFileSystemInfos())
            {
                CheckLink(node);
                var f = node as FileInfo;
                var ext = node.Extension.ToLowerInvariant();
                var item = new Entry {
                    PathName = node.FullName, Relative = node.FullName.Substring(Root.Length + 1),
                    Ext = node.Extension, Stem = Path.GetFileNameWithoutExtension(node.Name),
                    Kind = f == null ? "目录" : IsVideo(ext) ? "视频" : SubExt.Contains(ext) ? "字幕" :
                           ext == ".mka" ? "外置音轨" : "其他",
                    Size = f == null ? 0 : f.Length, Time = f == null ? 0 : f.LastWriteTimeUtc.Ticks
                };
                item.Special = Regex.IsMatch(item.Relative, @"(?i)(^|\\)(?:SPs?|Extras?|特典)\\");
                Entries.Add(item);
                if (f == null) Walk((DirectoryInfo)node);
            }
        }

        static Video Parse(Entry f, string root)
        {
            var v = new Video { File = f, Keep = f.Special, Group = "", Version = "" };
            var names = (root + "\\" + f.Relative).Split('\\');
            names[names.Length-1]=f.Stem;
            v.Tags=Naming.Parse(names);
            var groups = new List<string>();
            var evidence = new List<string>();
            var unknown = new List<string>();
            foreach (var name in names)
            {
                foreach (Match m in Brackets.Matches(name))
                {
                    string tag = m.Groups[1].Value + m.Groups[2].Value;
                    if (IsTechnical(tag)) continue;
                    if (Known.IsMatch(tag)) { groups.Add(tag); evidence.Add(tag + " ← " + name); }
                    else unknown.Add(tag);
                }
                foreach (Match m in PlainGroup.Matches(Brackets.Replace(name," "))) {
                    var group=m.Groups[1].Value;
                    groups.Add(group);
                    evidence.Add(group+" ← "+name);
                }
            }
            var canonical = Regex.Match(f.Stem, @"\(\d{4}\)(?:S\d+E\d+)?\.(.+)$", RegexOptions.IgnoreCase);
            string tail=Naming.Strip(canonical.Groups[1].Value).Trim(' ','.');
            if (canonical.Success && tail!="" && !Known.IsMatch(tail) && !IsTechnical(tail))
                unknown.Add(tail);
            if (canonical.Success && Known.IsMatch(tail) && !groups.Contains(tail)) {
                groups.Add(tail);
                evidence.Add("原文件名 " + tail);
            }
            groups = groups.Distinct(StringComparer.OrdinalIgnoreCase).ToList();
            if (groups.Count == 1) v.Group = groups[0];
            v.ReleaseGroup=v.Group;
            v.Uncertain = groups.Count > 1 || unknown.Count != 0;
            v.Evidence = string.Join("；", evidence.Concat(unknown.Distinct().Select(x => "待辨认 [" + x + "]")));
            string stripped=Naming.Strip(f.Stem);
            var numbers=Ep.Matches(stripped).Cast<Match>().ToArray();
            v.ConflictingNumbers=numbers.Select(x=>int.Parse(x.Groups["e"].Value)).Distinct().Count()>1 ||
                numbers.Where(x=>x.Groups["s"].Success).Select(x=>int.Parse(x.Groups["s"].Value)).Distinct().Count()>1;
            var mEp = numbers.OrderByDescending(x=>x.Groups["s"].Success).FirstOrDefault();
            if (mEp!=null) {
                v.Episode = int.Parse(mEp.Groups["e"].Value);
                if (mEp.Groups["s"].Success) v.Season = int.Parse(mEp.Groups["s"].Value);
                else {
                    var dir = Regex.Match(f.Relative, @"(?i)(?:^|\\)(?:S|Season\s*)(\d{1,3})\\");
                    if (dir.Success) v.Season = int.Parse(dir.Groups[1].Value);
                }
            }
            if (Regex.IsMatch(stripped, @"(?i)(?:E\d+|\[\d+)(?:-E?\d+|E\d+|\.\d+)")) v.Episode = null;
            v.Notes = (f.Special ? "SP 默认保留  " : "") + (groups.Count > 1 ? "组名冲突  " : "") +
                (v.Uncertain ? "请核对  " : "") + v.Evidence;
            return v;
        }

        static bool Same(string a, string b) { return StringComparer.OrdinalIgnoreCase.Equals(a,b); }
        static bool Prefix(Entry t, Entry f)
        {
            return Same(t.Stem, f.Stem) || t.Stem.StartsWith(f.Stem + ".", StringComparison.OrdinalIgnoreCase);
        }
        public static string Tail(Entry t, Entry f)
        {
            return Prefix(t,f) ? t.Stem.Substring(f.Stem.Length).TrimStart('.') : "";
        }
        // Only remove trailing technical tags. Never strip episode, group or edition markers.
        static string WithoutEncoding(string stem)
        {
            var clean = Regex.Replace(stem,@"(?:[ ._-]*\[([^\]]+)\])+$", m=>{
                var tags=m.Groups[1].Captures.Cast<Capture>().ToArray();
                int last=tags.Length-1;
                while(last>=0 && IsTechnical(tags[last].Value) &&
                      Naming.Strip(tags[last].Value)!=tags[last].Value) last--;
                return last==tags.Length-1 ? m.Value : last<0 ? "" :
                       m.Value.Substring(0,tags[last].Index-m.Index+tags[last].Length+1);
            });
            return clean.TrimEnd();
        }

        void Match()
        {
            var tracks = Entries.Where(x => x.Kind == "字幕" || x.Kind == "外置音轨")
                .ToDictionary(x => x.PathName, StringComparer.OrdinalIgnoreCase);
            foreach (var t in tracks.Values.OrderBy(x => x.Relative))
            {
                Entry sub;
                if (Same(t.Ext, ".sub") && tracks.ContainsKey(Path.ChangeExtension(t.PathName,".idx"))) continue;
                var track = new Track { Suffix = "", VideoName = Unmatched };
                Tracks.Add(track);
                track.Files.Add(t);
                if (Same(t.Ext, ".idx")) {
                    if (tracks.TryGetValue(Path.ChangeExtension(t.PathName,".sub"),out sub)) track.Files.Add(sub);
                    else track.OrphanIdx = true;
                }
                var matches = Videos.Where(v => Prefix(t,v.File)).ToList();
                if (matches.Count > 1) {
                    int longest = matches.Max(v => v.File.Stem.Length);
                    matches = matches.Where(v => v.File.Stem.Length == longest).ToList();
                }
                if (matches.Count == 1) {
                    var v = matches[0];
                    track.VideoName = v.Source;
                    track.Suffix = Tail(t,v.File);
                    track.Notes = "同名匹配";
                    var season=Regex.Match(t.Relative,@"(?i)(?:^|\\)(?:S|Season\s*)(\d{1,3})\\");
                    if(t.Special!=v.File.Special || (season.Success && v.Season.HasValue && int.Parse(season.Groups[1].Value)!=v.Season)) {
                        track.VideoName=Decide;
                        track.Notes="同名，但目录归属不一致";
                    }
                    if (track.Suffix.Length > 0 && !Regex.IsMatch(track.Suffix, @"(?i)^(?:(?:zh(?:-Hans|-Hant)?|ch[st]|[st]c|简体|繁体|日语|国语|jpn?|ja|eng?|forced|default|SDH|HI|CC|Signs|Songs|Commentary|评论|配音|v\d+)(?:\.|$))+$")) {
                        track.VideoName = Decide;
                        track.Notes = "请核对后缀及版本 → " + v.Source;
                    }
                } else if (matches.Count > 1) {
                    track.VideoName = Decide;
                    track.Notes = "多个同名视频，请选择并核对后缀";
                    track.Suffix = Tail(t,matches[0].File);
                } else {
                    var ep = Ep.Match(t.Stem);
                    var possible = Videos.Where(v => v.File.Special == t.Special && (!ep.Success ||
                        (v.Episode == int.Parse(ep.Groups["e"].Value) &&
                        (!ep.Groups["s"].Success || !v.Season.HasValue || int.Parse(ep.Groups["s"].Value) == v.Season)))).ToList();
                    track.Notes = "未匹配，核对语言及版本";
                    if (possible.Count > 0) {
                        track.VideoName = Decide;
                        track.Notes = "待核对：" + (possible.Count == 1 ? possible[0].Source : "有多个可能视频");
                    }
                    var suffix = Regex.Match(t.Stem,@"(?i)\.((?:ch[st]|zh(?:-Han[st])?|[st]c|简体|繁体|jpn?|ja|eng?|forced|default|SDH|HI|CC|Signs|Songs|Commentary)(?:\..+)?)$");
                    if (suffix.Success) track.Suffix = suffix.Groups[1].Value;
                    string stem=t.Stem.Substring(0,t.Stem.Length-suffix.Length);
                    var exact=possible.Where(v=>Same(WithoutEncoding(v.File.Stem),stem)).ToList();
                    if (ep.Success && exact.Count==1 && possible.Count==1 &&
                        !exact[0].Uncertain && !string.IsNullOrWhiteSpace(stem)) {
                        track.VideoName=exact[0].Source;
                        track.Notes="片名、集号一致，仅尾部技术参数不同";
                    }
                }
                if (track.OrphanIdx) { track.VideoName = Unmatched; track.Notes = "缺少 SUB，保留"; }
                if (Same(t.Ext, ".sub")) {
                    track.VideoName = Decide;
                    track.Notes = "无同名 IDX，请确认是独立 SUB 后再匹配";
                }
            }
        }
    }
}
