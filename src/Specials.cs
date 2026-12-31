using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;

namespace AnimeRenamer
{
    // Only inspect already paired text subtitles. No subtitle text leaves the machine or enters the log.
    internal static class Specials
    {
        internal static readonly Regex Marker=new Regex(@"(?i)(?<![a-z0-9])(?:OVA|OAD)(?:[ ._-]*\d+)?(?![a-z0-9])");
        internal static bool IsOva(Video v) { return Marker.IsMatch(v.File.Stem); }
        static readonly Regex Tags=new Regex(@"\{[^{}]*\}|<[^<>]*>|\\[Nnh]");
        static readonly Regex Timestamp=new Regex(@"^(?:(?:00|0):)?0?[0-4]:[0-5][0-9][.,][0-9]+");
        static string Key(string s)
        {
            return Regex.Replace((s??"").Normalize(NormalizationForm.FormKC).ToUpperInvariant(),@"[^\p{L}\p{Nd}]","");
        }
        class Cue
        {
            public string Text, Key;
        }
        static IEnumerable<Cue> ReadLines(Entry file)
        {
            bool ass=Regex.IsMatch(file.Ext,@"(?i)^\.(ass|ssa)$");
            if(!ass && !Regex.IsMatch(file.Ext,@"(?i)^\.(srt|vtt)$")) yield break;
            if(file.Size>8*1024*1024 || (File.GetAttributes(file.PathName)&FileAttributes.ReparsePoint)!=0) yield break;
            // Cue order in ASS need not follow playback order. Inspect timestamps, not physical line numbers.
            using(var reader=new StreamReader(file.PathName,new UTF8Encoding(false,true),true)) {
                string line;
                string time=null;
                while((line=reader.ReadLine())!=null) {
                    if(line.Length>4096) continue;
                    line=line.Trim();
                    if(ass) {
                        if(!line.StartsWith("Dialogue:",StringComparison.OrdinalIgnoreCase)) continue;
                        var fields=line.Split(new[]{','},10);
                        if(fields.Length!=10) continue;
                        time=Timestamp.Match(fields[1].Trim()).Value;
                        if(time=="") continue;
                        line=fields[9];
                    } else {
                        if(line=="") time=null;
                        if(line.Contains("-->")) { time=Timestamp.Match(line).Value; continue; }
                        if(string.IsNullOrEmpty(time)) continue;
                    }
                    var text=Regex.Replace(Tags.Replace(line," "),@"\s+"," ").Trim();
                    var key=Key(text);
                    if(key.Length>=4 && key.Length<=48 && text.Length<=100)
                        yield return new Cue{Key=key,Text=time+"「"+text+"」"};
                }
            }
        }
        static Entry[] Subtitles(Library lib,Video v)
        {
            return lib.Tracks.Where(t=>t.VideoName==v.Source && t.Kind=="字幕").Select(t=>t.Files[0]).ToArray();
        }
        internal static bool SourcesChanged(Library lib,Video v)
        {
            return v.HintSources!=null && !v.HintSources.SequenceEqual(Subtitles(lib,v).Select(f=>f.PathName));
        }

        // Approximate wording is only a review hint, never an automatic episode assignment.
        static int Similarity(string line,string title)
        {
            if(title.Length<4 || title.Length>48 || Math.Abs(line.Length-title.Length)>3) return 0;
            bool pair=false;
            var lengths=new int[title.Length+1];
            for(int i=0;i<line.Length;i++) {
                int previous=0;
                for(int j=0;j<title.Length;j++) {
                    int old=lengths[j+1];
                    if(line[i]==title[j]) {
                        lengths[j+1]=previous+1;
                        if(i>0 && j>0 && line[i-1]==title[j-1]) pair=true;
                    } else lengths[j+1]=Math.Max(old,lengths[j]);
                    previous=old;
                }
            }
            int common=lengths[title.Length];
            return pair && common>=3 ? 200*common/(line.Length+title.Length) : 0;
        }

        static int Score(string line,string title,string overview)
        {
            if(line==title) return 100;
            if(overview.Contains(line)) return 90;
            return Math.Min(89,Similarity(line,title));
        }

        internal static void Suggest(Library lib,List<Episode> episodes)
        {
            var specials=episodes.Where(e=>e.season_number==0)
                .Select(e=>new {Episode=e,Title=Key(e.name),Overview=Key(e.overview)})
                .Where(x=>x.Title.Length>=4 && !Regex.IsMatch(x.Title,@"^(?:OVA|OAD|EPISODE|SPECIAL|第)?\d+[集话]?$")).ToArray();
            var videos=lib.Videos.Where(IsOva).ToArray();
            foreach(var v in videos) {
                v.Number=v.SuggestedCode=null;
                v.SubtitleCue=null;
                v.ExactSubtitle=false;
                v.SubtitleHint="OVA 未找到唯一字幕依据，请核对或保留。";
                var sources=Subtitles(lib,v);
                v.HintSources=sources.Select(f=>f.PathName).ToArray();
                if(specials.Length==0) continue;
                var lines=new Dictionary<string,string>();
                foreach(var file in sources) {
                    try {
                        foreach(var cue in ReadLines(file).Take(600).ToArray())
                            if(!lines.ContainsKey(cue.Key)) lines.Add(cue.Key,cue.Text);
                    }
                    catch(IOException) { }
                    catch(UnauthorizedAccessException) { }
                    catch(ArgumentException) { }
                }
                if(lines.Count==0) continue;
                var hits=specials.Select(x=>lines.Select(line=>new {
                    x.Episode, Cue=line.Value, Score=Score(line.Key,x.Title,x.Overview)
                }).OrderByDescending(m=>m.Score).First()).Where(x=>x.Score>=54).OrderByDescending(x=>x.Score).ToArray();
                if(hits.Length==0) continue;
                var best=hits[0];
                if(hits.Length>1 && (best.Score-hits[1].Score<10 || hits[1].Score>=90)) {
                    v.SubtitleHint="字幕指向多个特别篇，请核对。";
                    continue;
                }
                v.SuggestedCode=best.Episode.Code;
                v.SubtitleCue=best.Cue;
                v.ExactSubtitle=best.Score==100;
                v.SubtitleHint=(best.Score==100?"字幕命中集名":best.Score==90?"字幕与简介相符，请核对":"字幕与集名近似，请核对")+" · "+best.Episode.Label;
                if(!v.File.Special) v.Number=v.SuggestedCode;
            }
            foreach(var group in videos.Where(v=>v.SuggestedCode!=null).GroupBy(v=>v.SuggestedCode).Where(g=>g.Count()>1))
                foreach(var v in group) {
                    v.SubtitleHint="多个 OVA 指向 "+group.Key+"，请核对。";
                    v.SubtitleCue=null;
                    v.Number=v.SuggestedCode=null;
                    v.ExactSubtitle=false;
                }
        }
    }
}
