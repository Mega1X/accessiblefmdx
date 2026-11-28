// HTTP requests: tuner information, ping and the public server list.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Text.RegularExpressions;
using System.Threading.Tasks;

namespace FmDxAccessible
{
    class TunerInfo
    {
        public string TunerName = "", TunerDesc = "", TunerType = "";
        public List<string> AntNames = new List<string> { "Default" };
        public int ActiveAnt;
    }

    class ServerEntry
    {
        public string Name, Url, City, Country, CountryName, Tuner, Desc, AudioQuality;
        public int Status;
        public bool Online => Status == 1;
        public string Where => string.Join(", ", new[] { City, string.IsNullOrEmpty(CountryName) ? Country : CountryName }.Where(s => !string.IsNullOrWhiteSpace(s)).Select(s => s.Trim()));
    }

    static class Web
    {
        public static string UserAgent = "fm-dx-accessible";
        static HttpClient client;

        static HttpClient Client
        {
            get
            {
                if (client == null)
                {
                    var h = new HttpClientHandler { AutomaticDecompression = DecompressionMethods.GZip | DecompressionMethods.Deflate };
                    client = new HttpClient(h) { Timeout = TimeSpan.FromSeconds(10) };
                    client.DefaultRequestHeaders.UserAgent.TryParseAdd(UserAgent);
                }
                return client;
            }
        }

        public static async Task<string> GetString(string url)
        {
            using (var res = await Client.GetAsync(url).ConfigureAwait(false))
            {
                res.EnsureSuccessStatusCode();
                return await res.Content.ReadAsStringAsync().ConfigureAwait(false);
            }
        }

        static string Relative(string baseUrl, string rel) => new Uri(new Uri(baseUrl), rel).ToString();

        static string Meta(string html, string property)
        {
            var m = Regex.Match(html, "<meta[^>]+property=\"" + Regex.Escape(property) + "\"[^>]*content=\"([^\"]*)\"", RegexOptions.IgnoreCase);
            if (!m.Success) m = Regex.Match(html, "<meta[^>]+content=\"([^\"]*)\"[^>]*property=\"" + Regex.Escape(property) + "\"", RegexOptions.IgnoreCase);
            return m.Success ? WebUtility.HtmlDecode(m.Groups[1].Value) : "";
        }

        // Port of getTunerInfo in tunerinfo.cjs.
        public static async Task<TunerInfo> GetTunerInfo(string url)
        {
            var info = new TunerInfo();
            int? activeAnt = null;
            var antNames = new List<string>();
            try
            {
                var data = Json.ParseObject(await GetString(Relative(url, "static_data")).ConfigureAwait(false)) ?? new Dictionary<string, object>();
                info.TunerName = data.Str("tunerName");
                info.TunerDesc = data.Str("tunerDesc");
                info.TunerType = data.Get("tuner") != null ? data.Str("tuner") : data.Str("device");
                var antObj = data.Obj("ant") ?? new Dictionary<string, object>();
                if (data.Get("antSel") != null) activeAnt = (int?)data.Num("antSel");
                else if (data.Get("activeAnt") != null) activeAnt = (int?)data.Num("activeAnt");
                else if (antObj.Get("active") != null) activeAnt = (int?)antObj.Num("active");
            }
            catch { /* ignore, like the original */ }

            string html;
            try { html = await GetString(url).ConfigureAwait(false); }
            catch { return new TunerInfo(); }

            if (info.TunerName == "") info.TunerName = Meta(html, "og:title").Replace("FM-DX WebServer ", "");
            if (info.TunerDesc == "") info.TunerDesc = Meta(html, "og:description").Replace("Server description: ", "").Trim();

            int ant = html.IndexOf("id=\"data-ant\"", StringComparison.Ordinal);
            if (ant >= 0)
            {
                int end = html.IndexOf("</ul>", ant, StringComparison.Ordinal);
                string seg = end > ant ? html.Substring(ant, end - ant) : html.Substring(ant, Math.Min(4000, html.Length - ant));
                foreach (Match m in Regex.Matches(seg, "<li[^>]*>(.*?)</li>", RegexOptions.Singleline))
                {
                    var name = WebUtility.HtmlDecode(Regex.Replace(m.Groups[1].Value, "<[^>]+>", "")).Trim();
                    if (name != "") antNames.Add(name);
                }
                if (activeAnt == null)
                {
                    var ph = Regex.Match(seg, "<input[^>]*placeholder=\"([^\"]*)\"");
                    var am = Regex.Match(ph.Success ? ph.Groups[1].Value : "", @"Ant\s*([A-Z])", RegexOptions.IgnoreCase);
                    if (am.Success) activeAnt = char.ToUpperInvariant(am.Groups[1].Value[0]) - 'A';
                }
            }
            if (antNames.Count == 0 && (ant >= 0 || html.Contains("id=\"data-ant-container\""))) antNames.Add("Default");
            if (antNames.Count == 0) antNames.Add("Default");
            info.AntNames = antNames;
            info.ActiveAnt = activeAnt ?? 0;
            info.TunerType = (info.TunerType ?? "").ToLowerInvariant();
            return info;
        }

        public static async Task<int> GetPingTime(string url)
        {
            var u = new UriBuilder(url);
            if (!u.Path.EndsWith("/")) u.Path += "/";
            u.Path += "ping";
            var sw = Stopwatch.StartNew();
            using (var res = await Client.GetAsync(u.Uri).ConfigureAwait(false))
            {
                res.EnsureSuccessStatusCode();
                await res.Content.ReadAsByteArrayAsync().ConfigureAwait(false);
            }
            return (int)sw.ElapsedMilliseconds;
        }

        // ----- public server list (servers.js) -----

        const string ServerListUrl = "https://servers.fmdx.org/api/";

        public static async Task<List<ServerEntry>> FetchServers()
        {
            var j = Json.ParseObject(await GetString(ServerListUrl).ConfigureAwait(false));
            var ds = j.Arr("dataset");
            if (ds == null) throw new Exception("Unexpected response from the server directory");
            var list = new List<ServerEntry>();
            foreach (var o in ds)
            {
                if (!(o is Dictionary<string, object> e)) continue;
                var url = e.Str("url");
                if (url == "") continue;
                list.Add(new ServerEntry
                {
                    Name = e.Str("name").Trim(), Url = url, City = e.Str("city"), Country = e.Str("country"),
                    CountryName = e.Str("countryName"), Tuner = e.Str("tuner"), Desc = e.Str("desc"),
                    AudioQuality = e.Str("audioQuality"), Status = (int)(e.Num("status") ?? 0),
                });
            }
            return list;
        }

        static string Norm(string s) => (s ?? "").ToLowerInvariant();

        public static int ScoreEntry(ServerEntry e, string q)
        {
            if (string.IsNullOrEmpty(q)) return 0;
            var fields = new[] { (Norm(e.Name), 40), (Norm(e.City), 20), (Norm(e.CountryName), 10), (Norm(e.Country), 30) };
            int best = -1;
            foreach (var (h, w) in fields)
            {
                if (h == "") continue;
                if (h == q) best = Math.Max(best, w + 1000);
                else if (h.StartsWith(q, StringComparison.Ordinal)) best = Math.Max(best, w + 500);
                else
                {
                    int i = h.IndexOf(q, StringComparison.Ordinal);
                    if (i != -1) best = Math.Max(best, w + 100 - Math.Min(i, 99));
                }
            }
            return best;
        }

        public static List<ServerEntry> SortEntries(IEnumerable<ServerEntry> list) =>
            list.OrderBy(e => Norm(string.IsNullOrEmpty(e.CountryName) ? e.Country : e.CountryName), StringComparer.Ordinal)
                .ThenBy(e => Norm(e.Name), StringComparer.Ordinal).ToList();

        public static List<ServerEntry> FilterServers(List<ServerEntry> all, string query, bool onlineOnly)
        {
            var pool = all.Where(e => !(onlineOnly && !e.Online));
            var needle = Norm(query).Trim();
            if (needle == "") return SortEntries(pool);
            return pool.Select(e => (e, s: ScoreEntry(e, needle))).Where(x => x.s >= 0)
                       .OrderByDescending(x => x.s).Select(x => x.e).ToList();
        }

        public static string NormalizeUrl(string s) => (s ?? "").ToLowerInvariant().Replace("#", "").Replace("?", "");

        public static bool IsValidUrl(string s) => Uri.TryCreate(s, UriKind.Absolute, out var u) && (u.Scheme == "http" || u.Scheme == "https");

        // "host:8080" -> "http://host:8080", lower-cased as the original does.
        public static string ToServerUrl(string s)
        {
            s = (s ?? "").Trim();
            if (s == "") return null;
            var u = NormalizeUrl(s.Contains("://") ? s : "http://" + s);
            return IsValidUrl(u) ? u : null;
        }
    }
}
