using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;

namespace AnimeRenamer
{
    [Flags]
    public enum NameParts
    {
        None=0, Group=1, Resolution=2, Source=4, VideoCodec=8, Depth=16,
        Range=32, Rate=64, AudioCodec=128
    }

    public sealed class NameField
    {
        public readonly NameParts Part;
        public readonly string Label, Example;
        public readonly Regex Pattern;
        public NameField(NameParts part, string label, string example, string pattern=null)
        {
            Part=part;
            Label=label;
            Example=example;
            if(pattern!=null) Pattern=new Regex(@"(?<![a-z0-9])(?:"+pattern+@")(?![a-z0-9])",
                RegexOptions.IgnoreCase|RegexOptions.CultureInvariant);
        }
        public string Key { get { return Part.ToString(); } }
    }

    public static class Naming
    {
        public static readonly NameField[] Fields={
            new NameField(NameParts.Group,"压制组名","VCB-Studio"),
            new NameField(NameParts.Resolution,"分辨率","1080p",@"\d{3,5}[x×]\d{3,5}[pi]?|(?:360|480|540|576|720|900|1080|1440|1920|2160|4320)[pi]|[248]K"),
            new NameField(NameParts.Source,"片源","BDRip",@"(?:UHD[ -]?)?BD(?:[ -]?(?:Rip|Remux|MV))?|Blu[ -]?ray(?:[ -]?Remux)?|WEB[ -]?(?:DL|Rip)|DVD(?:Rip)?|HDTV|REMUX"),
            new NameField(NameParts.VideoCodec,"视频编码","x265",@"[xh]\.?26[456]|HEVC|AVC|AV1|VVC|VP[89]|MPEG[ -]?[24]|XviD"),
            new NameField(NameParts.Depth,"位深","10bit",@"(?:8|10|12|16)[ -]?bits?|Hi10P|Ma10P"),
            new NameField(NameParts.Range,"动态范围","HDR10",@"HDR10\+?|HDR|SDR|DV|Dolby[ .-]?Vision|HLG"),
            new NameField(NameParts.Rate,"帧率","23.976fps",@"\d{1,3}(?:\.\d{1,4})?[ -]?fps"),
            new NameField(NameParts.AudioCodec,"音频编码","FLAC",@"DTS(?:[ -]?HD(?:[ -]?MA)?|[ -]?X)?|TrueHD|Atmos|FLAC|Opus|(?:HE[ -]?)?AAC|E[ -]?AC[ -]?3|AC[ -]?3|DDP(?:[257]\.1)?|LPCM|PCM|ALAC|MP3")
        };
        public static readonly NameParts All=Fields.Aggregate(NameParts.None,(flags,f)=>flags|f.Part);
        public static readonly string ConfigPath=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "AnimeRenamer","naming.txt");

        public static NameParts Load(string path)
        {
            try {
                NameParts saved;
                if(File.Exists(path) && Enum.TryParse(File.ReadAllText(path).Trim(),out saved) && (saved & ~All)==0) return saved;
            } catch(IOException) { }
              catch(UnauthorizedAccessException) { }
            return NameParts.Group;
        }
        public static void Save(string path,NameParts value)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path));
            var temp=path+"."+Guid.NewGuid().ToString("N")+".tmp";
            try {
                File.WriteAllText(temp,value.ToString());
                if(File.Exists(path)) File.Replace(temp,path,null);
                else File.Move(temp,path);
            } finally { if(File.Exists(temp)) File.Delete(temp); }
        }

        public static IEnumerable<NameField> Selected(NameParts value)
        {
            return Fields.Where(f=>(value & f.Part)!=0);
        }
        public static string Example(NameParts value)
        {
            return "动画主标题 (2025)S01E01"+string.Concat(Selected(value).Select(f=>"."+f.Example))+".mkv";
        }
        public static string Strip(string input)
        {
            foreach(var field in Fields)
                if(field.Pattern!=null) input=field.Pattern.Replace(input," ");
            return input;
        }
        // Each category is resolved independently. A file's own tags override directory defaults.
        public static Dictionary<string,string> Parse(string[] names)
        {
            var values=new Dictionary<string,string>();
            foreach(var f in Fields.Where(x=>x.Pattern!=null)) {
                values[f.Key]="";
                for(int i=names.Length-1;i>=0;i--) {
                    var tags=f.Pattern.Matches(names[i]).Cast<Match>().Select(m=>m.Value)
                        .Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
                    if(tags.Length==0) continue;
                    bool multi=f.Part==NameParts.AudioCodec || f.Part==NameParts.Range;
                    values[f.Key]=string.Join(multi?".":" / ",tags);
                    break;
                }
            }
            return values;
        }
    }
}
