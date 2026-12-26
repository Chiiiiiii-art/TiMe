using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Net;
using System.Text;
using System.Web.Script.Serialization;

class SrcTask { public string Id = "", Title = "", Cat = "", Plan = ""; public int Step = -1; public int Est; }
class SrcEvent { public DateTime Start; public string Title = ""; }
class SrcDay { public List<string> Cats = new List<string>(); public List<SrcTask> Tasks = new List<SrcTask>(); public List<SrcEvent> Events = new List<SrcEvent>(); }

// 任務來源客戶端：同步執行，呼叫端（Pill）負責放到背景執行緒
static class Source
{
    // (method, url, body) -> 回應內容，失敗丟例外；測試時換成假的
    public static Func<string, string, string, string> Http = DefaultHttp;
    public static SrcDay Today;
    static readonly object gate = new object();

    public static bool Enabled { get { return !string.IsNullOrEmpty(Settings.SourceUrl); } }
    static string PendingPath { get { return Path.Combine(Store.Dir, "pending.tsv"); } }

    static string Url(string path)
    {
        string u = Settings.SourceUrl + path;
        if (!string.IsNullOrEmpty(Settings.SourceToken)) u += "&t=" + Uri.EscapeDataString(Settings.SourceToken);
        return u;
    }

    static string DefaultHttp(string method, string url, string body)
    {
        for (int hop = 0; hop < 5; hop++)
        {
            var rq = (HttpWebRequest)WebRequest.Create(url);
            rq.Method = method; rq.Timeout = 10000; rq.ReadWriteTimeout = 10000; rq.AllowAutoRedirect = false;
            if (method == "POST")
            {
                var b = Encoding.UTF8.GetBytes(body ?? "");
                rq.ContentType = "text/plain;charset=utf-8"; rq.ContentLength = b.Length;
                using (var s = rq.GetRequestStream()) s.Write(b, 0, b.Length);
            }
            using (var rs = (HttpWebResponse)rq.GetResponse())
            {
                int c = (int)rs.StatusCode;
                if (c >= 300 && c < 400 && rs.Headers["Location"] != null) { url = rs.Headers["Location"]; method = "GET"; body = null; continue; } // Apps Script：POST 回 302，GET Location 取結果
                using (var sr = new StreamReader(rs.GetResponseStream(), Encoding.UTF8)) return sr.ReadToEnd();
            }
        }
        throw new WebException("too many redirects");
    }

    public static SrcDay Parse(string json)
    {
        try
        {
            var o = new JavaScriptSerializer().DeserializeObject(json) as Dictionary<string, object>;
            if (o == null) return null;
            var d = new SrcDay();
            foreach (var c in Arr(o, "categories")) { var m = c as Dictionary<string, object>; if (m != null && Str(m, "name") != "") d.Cats.Add(Str(m, "name")); }
            foreach (var t in Arr(o, "tasks"))
            {
                var m = t as Dictionary<string, object>; if (m == null || Str(m, "id") == "") continue;
                var k = new SrcTask { Id = Str(m, "id"), Title = Str(m, "title"), Cat = Str(m, "cat"), Plan = Str(m, "plan") };
                if (!int.TryParse(Str(m, "step"), out k.Step)) k.Step = -1;
                int.TryParse(Str(m, "est"), out k.Est);
                d.Tasks.Add(k);
            }
            foreach (var e in Arr(o, "events"))
            {
                var m = e as Dictionary<string, object>; DateTime st;
                if (m != null && DateTime.TryParse(Str(m, "start"), CultureInfo.InvariantCulture, DateTimeStyles.None, out st)) d.Events.Add(new SrcEvent { Start = st, Title = Str(m, "title") });
            }
            return d;
        }
        catch { return null; }
    }
    static object[] Arr(Dictionary<string, object> o, string k) { object v; return o.TryGetValue(k, out v) && v is object[] ? (object[])v : new object[0]; }
    static string Str(Dictionary<string, object> o, string k) { object v; return o.TryGetValue(k, out v) && v != null ? Convert.ToString(v, CultureInfo.InvariantCulture) : ""; }

    public static event Action Refreshed; // 拿到新資料後（在背景執行緒）
    // 回傳有沒有拿到新資料
    public static bool Refresh()
    {
        bool got = false;
        try
        {
            string url = Url("today"); var d = Parse(Http("GET", url, null));
            if (d != null && url == Url("today")) { MergeLocal(d); Today = d; got = true; } // 期間網址或金鑰改了，舊回應不採用
        }
        catch { }
        var h = Refreshed; if (got && h != null) h();
        return got;
    }

    // 使用者自己在某個標籤下建立的任務：當天留在清單（Plan＝當天，隔天 Groups 就不列），不寫回來源，時間照常回報
    static List<SrcTask> local;
    static string LocalPath { get { return Path.Combine(Store.Dir, "local.tsv"); } }
    static List<SrcTask> Local
    {
        get
        {
            if (local != null) return local;
            local = new List<SrcTask>(); string td = DateTime.Today.ToString("yyyy-MM-dd");
            try { foreach (var l in File.ReadAllLines(LocalPath, Encoding.UTF8)) { var p = l.Split('\t'); if (p.Length == 3 && p[0] == td) local.Add(new SrcTask { Plan = p[0], Cat = p[1], Title = p[2] }); } }
            catch { } // 沒檔案就是沒有
            return local;
        }
    }
    static void MergeLocal(SrcDay d)
    {
        lock (gate) foreach (var k in Local) if (!d.Tasks.Exists(x => x.Cat == k.Cat && x.Title == k.Title)) d.Tasks.Add(k);
    }
    public static void AddLocal(string cat, string title)
    {
        if (cat == "" || title == "") return;
        var k = new SrcTask { Plan = DateTime.Today.ToString("yyyy-MM-dd"), Cat = cat, Title = title };
        lock (gate)
        {
            local = null; Local.RemoveAll(x => x.Plan != k.Plan); // 跨日：舊的丟掉
            if (Local.Exists(x => x.Cat == cat && x.Title == title)) return;
            Local.Add(k);
            try { Directory.CreateDirectory(Store.Dir); File.WriteAllLines(LocalPath, Local.ConvertAll(x => x.Plan + "\t" + Rec.Clean(x.Cat) + "\t" + Rec.Clean(x.Title)), Encoding.UTF8); }
            catch { } // 存不了只是重開後清單裡沒有，時間照常記錄
        }
        var d = Today; if (d != null) MergeLocal(d);
    }

    public static string Body(Rec r)
    {
        const string F = "yyyy-MM-dd'T'HH:mm:ss";
        var m = new Dictionary<string, object>();
        m["taskId"] = r.TaskId ?? ""; m["step"] = r.Step < 0 ? null : (object)r.Step;
        m["start"] = r.Start.ToString(F, CultureInfo.InvariantCulture); m["end"] = r.End.ToString(F, CultureInfo.InvariantCulture);
        m["seconds"] = r.Seconds; m["cat"] = r.Cat ?? ""; m["name"] = r.Name ?? ""; m["kind"] = r.Kind ?? "work";
        return new JavaScriptSerializer().Serialize(m);
    }

    // 只排進 pending.tsv（以 start 去重）；送出由呼叫端在背景執行緒呼叫 Flush
    public static void Report(Rec r)
    {
        if (!Enabled) return;
        lock (gate)
        {
            try
            {
                Directory.CreateDirectory(Store.Dir);
                string key = Rec.FmtTime(r.Start) + "\t";
                if (!(File.Exists(PendingPath) && Array.Exists(File.ReadAllLines(PendingPath, Encoding.UTF8), delegate(string l) { return l.StartsWith(key); })))
                    File.AppendAllText(PendingPath, r.ToLine() + "\n", new UTF8Encoding(false));
            }
            catch { }
        }
    }

    static int flushing;
    public static void Flush()
    {
        if (System.Threading.Interlocked.Exchange(ref flushing, 1) == 1) return; // 不重入
        try
        {
            string[] snap;
            lock (gate) { try { if (!File.Exists(PendingPath)) return; snap = File.ReadAllLines(PendingPath, Encoding.UTF8); } catch { return; } }
            int done = 0;
            try
            {
                foreach (var line in snap)
                {
                    var r = Rec.Parse(line);
                    if (r != null) Http("POST", Url("time"), Body(r)); // 壞行直接丟棄；HTTP 不持鎖
                    done++;
                }
            }
            catch { }
            if (done == 0) return;
            lock (gate)
            {
                try
                {
                    // 只有 Flush 會刪行（且不重入），所以目前檔案開頭 done 行就是已送出的；期間 Report 附加的行保留
                    var cur = new List<string>(File.ReadAllLines(PendingPath, Encoding.UTF8));
                    cur.RemoveRange(0, Math.Min(done, cur.Count));
                    string tmp = PendingPath + ".tmp";
                    File.WriteAllText(tmp, cur.Count == 0 ? "" : string.Join("\n", cur.ToArray()) + "\n", new UTF8Encoding(false));
                    File.Replace(tmp, PendingPath, null);
                }
                catch { }
            }
        }
        finally { flushing = 0; }
    }

    public static int SelfTest(Action<bool, string> check)
    {
        var oldHttp = Http; string oldUrl = Settings.SourceUrl, oldTok = Settings.SourceToken;
        try
        {
            Settings.SourceUrl = "https://x.test/api?"; Settings.SourceToken = "";
            var d = Parse("{\"categories\":[{\"name\":\"論文\",\"color\":\"#C9A227\"}],\"tasks\":[{\"id\":\"abc\",\"title\":\"讀 X 論文\",\"cat\":\"論文\",\"step\":null,\"est\":60,\"plan\":\"2026-12-15\"}],\"events\":[{\"start\":\"2026-12-15T16:00\",\"title\":\"電話面試\"}],\"extra\":1}");
            check(d != null && d.Tasks.Count == 1 && d.Tasks[0].Id == "abc" && d.Tasks[0].Cat == "論文" && d.Tasks[0].Est == 60 && d.Tasks[0].Step == -1, "source parse task");
            check(d != null && d.Events.Count == 1 && d.Events[0].Start == new DateTime(2026, 12, 15, 16, 0, 0) && d.Cats.Count == 1, "source parse event");
            var e = Parse("{}"); check(e != null && e.Tasks.Count == 0 && e.Events.Count == 0, "source parse empty");
            check(Parse("not json") == null, "source parse bad");

            var calls = new List<string>(); bool fail = true; int failAt = -1;
            Http = delegate(string m, string u, string b) { calls.Add(m + " " + u + " " + b); if (fail || calls.Count == failAt) throw new Exception("x"); return "{}"; };
            var t0 = new DateTime(2026, 12, 8, 9, 0, 0);
            var r1 = new Rec { Start = t0, End = t0.AddHours(1), Seconds = 3600, Name = "讀", Cat = "論文", TaskId = "abc" };
            var r2 = new Rec { Start = t0.AddHours(2), End = t0.AddHours(3), Seconds = 3600, Name = "fun", Kind = "fun" };
            var r3 = new Rec { Start = t0.AddHours(4), End = t0.AddHours(5), Seconds = 60, Name = "c" };
            string pp = Path.Combine(Store.Dir, "pending.tsv");
            if (File.Exists(pp)) File.Delete(pp);
            Source.Report(r1); check(File.ReadAllLines(pp).Length == 1, "pending 1");
            Source.Report(r1); check(File.ReadAllLines(pp).Length == 1, "pending dedupe");
            Source.Report(r2); check(File.ReadAllLines(pp).Length == 2, "pending 2");
            fail = false; calls.Clear(); Source.Flush();
            check(calls.Count == 2 && calls[0].Contains("\"start\":\"2026-12-08T09:00:00\"") && calls[1].Contains("\"kind\":\"fun\"") && calls[0].StartsWith("POST https://x.test/api?time "), "flush order");
            check(File.ReadAllText(pp).Trim() == "", "flush empties");
            Source.Report(r1); check(calls.Count == 2 && File.ReadAllLines(pp).Length == 1, "report only queues");
            Source.Flush(); check(calls.Count == 3 && File.ReadAllText(pp).Trim() == "", "flush sends queued");

            Source.Report(r1); Source.Report(r2); Source.Report(r3);
            fail = false; calls.Clear(); failAt = 2; Source.Flush();
            var left = File.ReadAllLines(pp);
            check(calls.Count == 2 && left.Length == 2 && left[0].StartsWith(Rec.FmtTime(r2.Start)) && left[1].StartsWith(Rec.FmtTime(r3.Start)), "flush stops at failure");
            failAt = -1; Source.Flush(); check(File.ReadAllText(pp).Trim() == "", "flush resumes");

            string body = Body(r1);
            check(body.Contains("\"taskId\":\"abc\"") && body.Contains("\"kind\":\"work\"") && body.Contains("\"name\":\"讀\"") && body.Contains("\"step\":null") && body.Contains("\"seconds\":3600"), "body fields");
            Settings.SourceToken = "a b&"; calls.Clear(); fail = false; Source.Report(r3); Source.Flush();
            check(calls.Count == 1 && calls[0].Contains("time&t=a%20b%26"), "token appended");

            Settings.SourceToken = "";
            // Flush 進行中 Report 附加的行要留下；Flush 不重入
            var r4 = new Rec { Start = t0.AddHours(6), End = t0.AddHours(7), Seconds = 5, Name = "late" };
            Source.Report(r1); calls.Clear(); bool inner = false; failAt = -1; fail = false;
            Http = delegate(string m, string u, string b) { calls.Add(b); if (!inner) { inner = true; Source.Report(r4); Source.Flush(); } return "{}"; };
            Source.Flush();
            var after = File.ReadAllLines(pp);
            check(calls.Count == 1 && after.Length == 1 && after[0].StartsWith(Rec.FmtTime(r4.Start)), "append during flush survives, no reentry");
            Settings.SourceUrl = ""; Source.Report(r1); check(File.ReadAllLines(pp).Length == 1, "report no-op when disabled");
            Settings.SourceUrl = "https://x.test/api?"; Http = oldHttp; Http = delegate(string m, string u, string b) { throw new Exception("x"); };
            File.Delete(pp);
            Today = d; fail = true; check(!Refresh() && Today == d, "refresh failure keeps Today");
            fail = false; Http = delegate(string m, string u, string b) { return "{\"tasks\":[]}"; }; check(Refresh() && Today != d && Today.Tasks.Count == 0, "refresh success replaces");
            Http = delegate(string m, string u, string b) { Settings.SourceUrl = "https://y.test/api?"; return "{\"tasks\":[{\"id\":\"z\"}]}"; };
            var before = Today; Refresh(); check(Today == before, "refresh drops stale response");
            Settings.SourceUrl = "https://x.test/api?";
            Http = delegate(string m, string u, string b) { return "garbage"; }; var keep = Today; Refresh(); check(Today == keep, "refresh garbage keeps Today");
        }
        finally { Http = oldHttp; Settings.SourceUrl = oldUrl; Settings.SourceToken = oldTok; Today = null; }
        return 0;
    }
}
