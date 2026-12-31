using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;

namespace AnimeRenamer
{
    public sealed class FolderChoice
    {
        public string Root { get; set; }
        public string Label { get; set; }
        public int Videos { get; set; }
        public bool Include { get; set; }
        public string CountLabel { get { return Videos+" 个视频"; } }
    }

    // Discovery is local and read-only. Only selected work roots reach the TMDB planner.
    public sealed class Discovery
    {
        static readonly Regex Extras=new Regex(@"(?i)^(?:SPs?|Specials?|Extras?|Bonus|特典|花絮|预告片|Trailers?|NCOP|NCED|CDs?|OST|Scans?|Fonts?|字体|Subs?|Subtitles?|字幕|Audio|音轨|Artwork|Covers?|@eaDir|\$RECYCLE\.BIN|System Volume Information)$");
        static readonly Regex Part=new Regex(@"(?i)^(?:(?:S|Season|Part|Vol|Disc|Disk|DVD|BD)[ ._-]*\d{1,3}(?:$|[ ._\-\[（(])|第[零〇一二三四五六七八九十百\d]+[季部卷]|TV$|OVA$|OAD$|正片$|Videos?$|Main$|BDRip$|BDMV$|STREAM$)");
        static readonly Regex Category=new Regex(@"(?i)^(?:anime|动画|动漫|番剧|剧集|电影|剧场版|合集|TV|TV Shows|Movies|Series|(?:19|20)\d{2}年?)$");
        public readonly List<FolderChoice> Choices=new List<FolderChoice>();
        public readonly List<string> Notices=new List<string>();
        public bool Expanded;
        readonly Func<bool> cancelled;
        readonly Action<int> progress;
        readonly List<string> occupied;
        int visited;

        sealed class Node
        {
            public DirectoryInfo Dir;
            public int Direct, Tracks, Total;
            public readonly List<Node> Children=new List<Node>();
        }

        Discovery(IEnumerable<Job> current,Func<bool> cancel,Action<int> report)
        {
            occupied=current.SelectMany(j=>j.Done?new[]{j.Root,j.Plan.Target}:new[]{j.Root}).ToList();
            cancelled=cancel;
            progress=report;
        }
        public static Discovery Find(string root,bool parent,IEnumerable<Job> current,
                                     Func<bool> cancel=null,Action<int> report=null)
        {
            var discovery=new Discovery(current,cancel,report);
            var dir=Library.CheckedRoot(root);
            var node=discovery.Read(dir);
            if(node==null) throw new IOException(string.Join("\n",discovery.Notices));
            discovery.Expanded=parent || discovery.IsCollection(node);
            if(discovery.Expanded) discovery.Split(node,dir.FullName.TrimEnd('\\'));
            else discovery.Add(node,dir.Parent.FullName);
            discovery.Choices.Sort((a,b)=>Plan.Names.Compare(a.Label,b.Label));
            return discovery;
        }
        void CheckStop()
        {
            if(cancelled!=null && cancelled()) throw new OperationCanceledException();
        }
        Node Read(DirectoryInfo dir)
        {
            CheckStop();
            if(progress!=null && ++visited%25==0) progress(visited);
            var node=new Node{Dir=dir};
            try {
                foreach(var entry in dir.EnumerateFileSystemInfos()) {
                    CheckStop();
                    if((entry.Attributes & FileAttributes.ReparsePoint)!=0) {
                        Notices.Add("跳过链接或重解析点  "+entry.FullName);
                        continue;
                    }
                    var sub=entry as DirectoryInfo;
                    if(sub==null) {
                        if(Library.IsVideo(entry.Extension)) node.Direct++;
                        if(Library.IsTrack(entry.Extension)) node.Tracks++;
                        continue;
                    }
                    if((entry.Attributes & (FileAttributes.System|FileAttributes.Hidden))!=0 ||
                        sub.Name.StartsWith(".") || Extras.IsMatch(sub.Name)) continue;
                    var child=Read(sub);
                    if(child!=null && child.Total>0) node.Children.Add(child);
                }
            } catch(Exception e) {
                if(!(e is IOException || e is UnauthorizedAccessException || e is System.Security.SecurityException)) throw;
                Notices.Add("目录无法读取  "+dir.FullName+"  "+e.Message);
                return null;
            }
            node.Total=node.Direct+node.Children.Sum(c=>c.Total);
            return node;
        }
        static bool IsPart(Node child)
        {
            if(Category.IsMatch(child.Dir.Name) && child.Direct==0 && child.Children.Count>0) return false;
            return Part.IsMatch(child.Dir.Name) || Naming.Strip(child.Dir.Name).Trim(' ','.','_','-','[',']')=="";
        }
        static bool SameWork(Node parent,Node child)
        {
            var name=Library.Suggest(parent.Dir.Name);
            return name.Length!=0 && Plan.Names.Equals(name,Library.Suggest(child.Dir.Name));
        }
        bool IsCollection(Node node)
        {
            if(node.Children.Count==0 || node.Children.Any(c=>IsPart(c) || SameWork(node,c))) return false;
            if(node.Direct>0 || node.Tracks>0) return node.Children.Count>1;
            return node.Children.Count>1 || Category.IsMatch(node.Dir.Name) || IsCollection(node.Children[0]);
        }
        void Split(Node parent,string baseDir)
        {
            CheckStop();
            if(parent.Direct>0 || parent.Tracks>0)
                Notices.Add("保留散放文件  "+parent.Dir.FullName+"（视频 "+parent.Direct+"，字幕和音轨 "+parent.Tracks+"）");
            foreach(var child in parent.Children) {
                if(IsPart(child)) {
                    Notices.Add("未单独导入分季或资源目录  "+child.Dir.FullName);
                } else if(IsCollection(child)) {
                    Split(child,baseDir);
                } else Add(child,baseDir);
            }
        }
        void Add(Node node,string baseDir)
        {
            string path=node.Dir.FullName.TrimEnd('\\');
            if(occupied.Any(x=>BatchPlans.Overlap(x,path))) {
                Notices.Add("与现有任务相同或重叠  "+path);
                return;
            }
            Choices.Add(new FolderChoice{Root=path,Label=path.Substring(baseDir.TrimEnd('\\').Length+1),
                Videos=node.Total,Include=true});
        }
    }
}
