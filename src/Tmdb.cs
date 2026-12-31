using System;
using System.IO;
using System.Net;
using System.Linq;
using System.Text;
using System.Web.Script.Serialization;
using System.Collections.Generic;

namespace AnimeRenamer
{
    public class Season
    {
        public int season_number { get; set; }
        public int episode_count { get; set; }
        public string name { get; set; }
        public Episode[] episodes { get; set; }
        public override string ToString() { return "S" + season_number + "  " + name + "  ·  " + episode_count + " 集"; }
    }
    public class Episode
    {
        public int season_number { get; set; }
        public int episode_number { get; set; }
        public string name { get; set; }
        public string air_date { get; set; }
        public string overview { get; set; }
        public static string Key(int s,int e) { return "S" + s.ToString("00") + "E" + e.ToString("00"); }
        public string Code { get { return Key(season_number,episode_number); } }
        public string Label { get { return Code + "   " + name; } }
    }
    public class Genre { public int id { get; set; } }
    public class Title
    {
        public int id { get; set; }
        public string media_type { get; set; }
        public string name { get; set; }
        public string title { get; set; }
        public string original_name { get; set; }
        public string original_title { get; set; }
        public string first_air_date { get; set; }
        public string release_date { get; set; }
        public string overview { get; set; }
        public Season[] seasons { get; set; }
        public Genre[] genres { get; set; }
        public int[] genre_ids { get; set; }
        public string English;
        public string[] Romanized=new string[0];
        public bool PartialSearch;
        public bool Tv { get { return media_type == "tv"; } }
        public string Main { get { return Tv ? name : title; } }
        public string Original { get { return Tv ? original_name : original_title; } }
        public string Date { get { return Tv ? first_air_date : release_date; } }
        public string Year { get { return string.IsNullOrEmpty(Date) || Date.Length < 4 ? "未知" : Date.Substring(0,4); } }
        public string Link { get { return "https://www.themoviedb.org/" + media_type + "/" + id; } }
        public string Label { get { return (Tv ? "剧集" : "电影") + "   " + Year + "    " + Main; } }
        public string Info { get { return Original + "    ·    TMDB " + id; } }
    }
    public class SearchResult { public Title[] results { get; set; } public int total_pages { get; set; } }
    public class AlternateName
    {
        public string iso_3166_1 { get; set; }
        public string title { get; set; }
        public string type { get; set; }
    }
    public class AlternateNames
    {
        public AlternateName[] results { get; set; } // TV
        public AlternateName[] titles { get; set; }  // Movie
        public string[] Romanized()
        {
            return (results??titles??new AlternateName[0]).Where(x=>x!=null && x.iso_3166_1=="JP" &&
                System.Text.RegularExpressions.Regex.IsMatch(x.type??"", @"(?i)^(?:r[oō]maji|romanized|romanization)?$") &&
                System.Text.RegularExpressions.Regex.IsMatch(x.title??"", @"[A-Za-z]") &&
                !System.Text.RegularExpressions.Regex.IsMatch(x.title,@"[\u3040-\u30ff\u3400-\u9fff]"))
                .Select(x=>x.title).Distinct().ToArray();
        }
    }
    public static class Tmdb
    {
        public class Authentication { public bool success { get; set; } }
        public static void Validate(string token)
        {
            var result = Request<Authentication>("authentication", TokenStore.Normalize(token));
            if (result == null || !result.success) throw new IOException("TMDB 未通过认证，请检查读访问令牌。");
        }
        static T Request<T>(string path, string candidate = null)
        {
            var token = candidate ?? TokenStore.Current.Read();
            if (string.IsNullOrEmpty(token)) throw new IOException("请点击右上角“TMDB 令牌”完成配置后重试。");
            ServicePointManager.SecurityProtocol = SecurityProtocolType.Tls12;
            var request = (HttpWebRequest)WebRequest.Create("https://api.themoviedb.org/3/" + path);
            request.AllowAutoRedirect = false;
            request.Timeout = request.ReadWriteTimeout = 18000;
            request.AutomaticDecompression = DecompressionMethods.GZip | DecompressionMethods.Deflate;
            try {
                request.Headers[HttpRequestHeader.Authorization] = "Bearer " + token;
                using (var response = (HttpWebResponse)request.GetResponse())
                using (var stream = new StreamReader(response.GetResponseStream(),Encoding.UTF8)) {
                    if (response.StatusCode != HttpStatusCode.OK) throw new IOException();
                    return new JavaScriptSerializer { MaxJsonLength = 16000000 }.Deserialize<T>(stream.ReadToEnd());
                }
            } catch (WebException ex) {
                using (var response = ex.Response as HttpWebResponse) {
                    if (response != null && response.StatusCode == HttpStatusCode.Unauthorized)
                        throw new IOException("TMDB 认证失败（HTTP 401）。请检查 API 读访问令牌是否正确或已失效。");
                    var code = response == null ? ex.Status.ToString() : "HTTP " + (int)response.StatusCode;
                    throw new IOException("TMDB 请求失败（" + code + "）。请检查网络、访问令牌及条目编号后重试。");
                }
            } catch (Exception) { throw new IOException("TMDB 请求或解析失败，请检查令牌和返回数据。"); }
        }
        public static Title[] Search(string text)
        {
            text = text.Trim();
            if (text == "") throw new IOException("请输入片名或 TMDB 编号。");
            var id = System.Text.RegularExpressions.Regex.Match(text,@"^(?:https://www\.themoviedb\.org/)?(tv|movie)/(\d+)(?:[-?/#].*)?$");
            if (id.Success) return new[]{ Detail(new Title { media_type=id.Groups[1].Value, id=int.Parse(id.Groups[2].Value) }) };
            return SearchPage(text,"zh-CN");
        }
        static Title[] SearchPage(string text,string language)
        {
            var page = Request<SearchResult>("search/multi?language="+language+"&query=" + Uri.EscapeDataString(text));
            var hits=page.results.Where(x => x.media_type == "movie" || x.media_type == "tv").ToArray();
            foreach(var hit in hits) hit.PartialSearch=page.total_pages>1;
            return hits;
        }
        public static Title[] Candidates(string query)
        {
            var hits=SearchPage(query,"zh-CN");
            if (hits.Length>0 && System.Text.RegularExpressions.Regex.IsMatch(query,@"[A-Za-z]")) {
                var english=SearchPage(query,"en-US");
                foreach(var hit in hits) {
                    var match=english.FirstOrDefault(x=>x.Link==hit.Link);
                    if(match!=null) hit.English=match.Main;
                }
                // Aliases provide matching evidence only. Always name from the zh-CN detail.
                var possible=hits.Where(AutoPlanner.PossibleAnimation).ToArray();
                if(possible.Length<=6 && !possible.Any(x=>AutoPlanner.Matches(x,query))) {
                    foreach(var hit in possible)
                        hit.Romanized=Request<AlternateNames>(hit.media_type+"/"+hit.id+"/alternative_titles").Romanized();
                }
            }
            return hits;
        }
        public static Title Detail(Title t)
        {
            var item = Request<Title>(t.media_type + "/" + t.id + "?language=zh-CN");
            item.media_type = t.media_type;
            DateTime date;
            if (item.id != t.id || string.IsNullOrWhiteSpace(item.Main) ||
                !DateTime.TryParseExact(item.Date,"yyyy-MM-dd",null,System.Globalization.DateTimeStyles.None,out date))
                throw new IOException("TMDB 详情无法确认主标题或日期，请重新核对条目。");
            return item;
        }
        public static List<Episode> Episodes(Title t, Season[] seasons)
        {
            var result = new List<Episode>();
            if (!t.Tv) return result;
            if (seasons.Length == 0) throw new IOException("请至少选择一季。");
            foreach (var season in seasons) {
                int s = season.season_number;
                var list = Request<Season>("tv/" + t.id + "/season/" + s + "?language=zh-CN");
                if (list.season_number != s || list.episodes == null || list.episodes.Length != season.episode_count ||
                    list.episodes.Any(x => x.season_number != s || x.episode_number < 1) ||
                    list.episodes.Select(x => x.Code).Distinct().Count() != list.episodes.Length)
                    throw new IOException("S" + s + " 列表与 TMDB 系列详情不一致，请刷新核对。");
                result.AddRange(list.episodes);
            }
            return result;
        }
    }
}
