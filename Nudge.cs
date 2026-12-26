using System;
using System.Collections.Generic;
using System.Linq;

// 提醒引擎：純狀態機。Watch 每 5 秒給一張 Snapshot，Pill 執行回傳的動作
class Snapshot { public DateTime Now; public string Exe = ""; public string Title = ""; public bool Browser; public int IdleSec; public bool Quiet, Media; public Func<string, bool> SiteOpen; } // Media：有影片在播；SiteOpen：還有沒有瀏覽器視窗停在這個網站（可能在背景）
class TimerView { public bool Active, Paused; public string TaskId = "", Cat = "", Kind = "work"; }
enum Act { Bubble, PillText, PillClear, StartFun, EndFun, ResumeWork, PauseWork, TrimIdle, StopAt }
class NAction { public Act A; public string Id = ""; public string Arg = ""; public long Sec; public DateTime At; }
class NudgeCfg
{
    public Dictionary<string, List<string>> WorkApps = new Dictionary<string, List<string>>(); // exe(小寫) -> 類別（可多個，第一個優先）
    public int IdleMin = 5; public bool SwitchAway = true;
    public List<string> FunSites = new List<string> { "Facebook" };
    public int FunMin = 5, FunPerDay = 0; // FunPerDay 0 = 關
    public bool Events = false; public List<SrcEvent> EventList = new List<SrcEvent>();
    public Func<string, SrcTask> BestTask;
}

// ResumeWork 的 Id：空字串＝繼續被娛樂暫停的工作；"N1"/"N1b"/"N4b"/"N5"＝依 Arg 開始新工作段
// （N1 Arg=任務 Id，N1b Arg=類別，N4b Arg=網站名，N5 Arg=行程標題）。EndFun Arg "work"＝本段改歸工作；At 非 MinValue＝在該時間結束
class NudgeEngine
{
    NudgeCfg c;
    List<NAction> o;
    DateTime prev;
    // 一次一個氣泡
    string pend; int pendPri; DateTime pendAt; long pendSec; DateTime pendTime;
    // N1：每個程式前景累積秒數、最後在前景的時間、本次開啟是否已問
    Dictionary<string, double> appAcc = new Dictionary<string, double>();
    Dictionary<string, DateTime> appLast = new Dictionary<string, DateTime>();
    HashSet<string> appAsked = new HashSet<string>();
    // 閒置
    bool idling; DateTime idleSince; int idleMax;
    // 娛樂段
    bool fun, funPaused, n4Done; string funSite = "", pausedTask = ""; DateTime funStart, funLast;
    string workSite; // 「這是工作」或使用者接手後此網站不再算娛樂，直到瀏覽器離開前景
    DateTime funDay; int funCount;
    // 切走
    DateTime awayStart; bool awayOn, p2Done;

    // 離開的提問（N2、N3）會留到使用者回答；安靜模式時先不顯示，結束後補
    string awayArg = ""; bool awayHidden;
    public static bool IsAway(string id) { return id == "N2" || id == "N3"; }

    public bool Hold; // 氣泡被游標壓著時由 Pill 設定
    public NudgeEngine(NudgeCfg c) { this.c = c; }

    static int Pri(string id)
    {
        switch (id) { case "N3": return 5; case "N2": return 4; case "N4": case "N4b": return 3; case "N1": case "N1b": return 2; default: return 1; }
    }

    void Add(Act a, string id, string arg) { o.Add(new NAction { A = a, Id = id, Arg = arg }); }

    // 送氣泡；安靜模式時直接略過。回傳 true＝已處理（送出或安靜跳過）
    bool Bubble(Snapshot s, string id, string arg, long sec, DateTime at)
    {
        int p = Pri(id);
        if (pend != null && p <= pendPri) return false;
        pend = id; pendPri = p; pendAt = s.Now; pendSec = sec; pendTime = at;
        if (s.Quiet) { pend = null; return true; }
        Add(Act.Bubble, id, arg);
        return true;
    }

    void AskAway(Snapshot s, long sec, DateTime since)
    {
        if (pend == "N3") return; // 還沒回答更早那次長時間離開
        string id = sec >= 3600 ? "N3" : "N2";
        if (pend == "N2" && id == "N2") sec += pendSec; // 又離開一次：一起問
        pend = id; pendPri = Pri(id); pendAt = s.Now; pendSec = sec; pendTime = since;
        awayArg = id == "N2" ? (sec / 60).ToString() : since.ToString(since.Date == s.Now.Date ? "HH:mm" : "yyyy-MM-dd HH:mm");
        awayHidden = s.Quiet; if (!awayHidden) Add(Act.Bubble, id, awayArg);
    }
    // 那段計時已經結束或重設：不用再問。回傳 true＝原本有在問
    public bool DropAway() { if (!IsAway(pend)) return false; pend = null; return true; }
    // 關機時該結束在哪一刻：人還沒回來就是離開的時間；長時間離開的提問還沒回答，就扣掉那一段（trim 秒）
    public DateTime EndAt(DateTime now, out long trim)
    {
        trim = pend == "N3" ? pendSec : 0;
        return idling ? idleSince : now;
    }
    // 長時間離開還沒回答：重開後要從離開的時間再問一次
    public DateTime? Unanswered { get { return pend == "N3" ? pendTime : (DateTime?)null; } }
    // 重開程式時計時還在跑：從上次存檔的時間接著看，中間隔太久就當成離開
    public void Since(DateTime alive) { prev = alive; }

    public List<NAction> Tick(Snapshot s, TimerView t)
    {
        o = new List<NAction>();
        double dt = prev == default(DateTime) ? 0 : (s.Now - prev).TotalSeconds;
        if (IsAway(pend))
        {
            if (!t.Active) { Add(Act.PillClear, pend, ""); pend = null; }
            else if (awayHidden && !s.Quiet) { awayHidden = false; Add(Act.Bubble, pend, awayArg); }
        }
        else if (pend != null && Hold) pendAt = s.Now; // 游標在氣泡上：不計入不理它
        else if (pend != null && (s.Now - pendAt).TotalSeconds >= 8) pend = null;
        if (s.Now.Date != funDay) { funDay = s.Now.Date; funCount = 0; }
        string exe = (s.Exe ?? "").ToLowerInvariant();
        bool working = t.Active && !t.Paused && t.Kind == "work";
        if (!t.Active) p2Done = false;
        // 兩拍間隔超過閒置門檻＝睡眠/休眠：當成從上一拍起離開
        bool gap = prev != default(DateTime) && dt > c.IdleMin * 60;
        if (gap && fun) { funPaused = false; EndFun(false, prev); } // 睡醒不自動繼續工作，留給使用者
        else if (gap && t.Active && t.Kind == "work")
        {
            if (!idling) { idling = true; idleSince = prev; idleMax = 0; }
            idleMax = Math.Max(idleMax, (int)(s.Now - idleSince).TotalSeconds);
        }
        // 使用者自己開了工作：娛樂段由 Pill 結束，這裡安靜放掉
        if (fun && t.Active && t.Kind == "work") DropFun();
        double step = Math.Min(dt, 10); // 活動累積只算正常拍距，醒來那拍不一次灌滿

        // 娛樂：只認瀏覽器標題
        if (!s.Browser) workSite = null;
        string site = null;
        if (s.Browser)
            foreach (var f in c.FunSites) if (f != workSite && s.Title.IndexOf(f, StringComparison.OrdinalIgnoreCase) >= 0) { site = f; break; }
        if (site != null && (fun || !(t.Active && t.Paused && t.Kind == "work"))) // 手動暫停的工作不開娛樂段
        {
            bool moved = fun && site != funSite && s.Title.IndexOf(funSite, StringComparison.OrdinalIgnoreCase) < 0; // 換到另一個娛樂網站：前一段結束，另開一段
            if (moved)
            {
                o.Add(new NAction { A = Act.EndFun, Arg = "", At = funLast });
                if (funPaused) Add(Act.PauseWork, "", ""); // 結束娛樂段會把工作放回來，再收起來
            }
            if (!fun || moved)
            {
                if (!moved) funPaused = false;
                fun = true; funSite = site; funStart = s.Now; n4Done = false;
                if (working) { funPaused = true; pausedTask = t.TaskId; Add(Act.PauseWork, "", ""); }
                Add(Act.StartFun, "", site);
                funCount++;
                if (c.FunPerDay > 0 && funCount > c.FunPerDay) Add(Act.PillText, "P3", site + "|" + funCount);
            }
            funLast = s.Now;
            if (!n4Done && (s.Now - funStart).TotalSeconds >= c.FunMin * 60)
                n4Done = Bubble(s, funPaused ? "N4" : "N4b", funSite + "|" + c.FunMin + "|" + (funPaused ? pausedTask : ""), 0, s.Now);
        }
        // 網站不見了（關分頁、換分頁、關視窗）＝真的離開，10 秒就結束；切到別的程式、網站還開在背景，可能只是一下，等 60 秒
        else if (fun && (s.Now - funLast).TotalSeconds >= (s.Browser || s.SiteOpen != null && !s.SiteOpen(funSite) ? 10 : 60)) EndFun(false, funLast); // 結束在最後一次看到網站的時間

        // N1：工作程式前景、有在操作、未計時
        if (c.WorkApps != null && c.WorkApps.ContainsKey(exe))
        {
            DateTime last;
            if (appLast.TryGetValue(exe, out last) && (s.Now - last).TotalMinutes > 30) { appAcc.Remove(exe); appAsked.Remove(exe); }
            appLast[exe] = s.Now;
            double acc; appAcc.TryGetValue(exe, out acc);
            if (s.IdleSec < 5) acc += step;
            appAcc[exe] = acc;
            if (!t.Active && !fun && acc >= 120 && !appAsked.Contains(exe))
            {
                var cl = c.WorkApps[exe]; string cat = cl.Count > 0 ? cl[0] : ""; SrcTask bt = null;
                if (c.BestTask != null) foreach (var k in cl) { bt = c.BestTask(k); if (bt != null) break; } // 依序找第一個有任務的類別
                if (bt != null ? Bubble(s, "N1", bt.Title, 0, s.Now) : Bubble(s, "N1b", cat, 0, s.Now)) { appAsked.Add(exe); n1Arg = bt != null ? bt.Id : cat; }
            }
        }

        // 閒置：娛樂中或在瀏覽器看影片時不開始算；已在閒置（含睡眠間隔）則照常等回來
        if (working && (idling || (!fun && !(s.Browser && s.Media))))
        {
            if (s.IdleSec >= c.IdleMin * 60)
            {
                if (!idling) { idling = true; idleSince = s.Now.AddSeconds(-s.IdleSec); idleMax = 0; }
                if (!gap) idleMax = Math.Max(idleMax, s.IdleSec);
            }
            else if (idling)
            {
                idling = false;
                AskAway(s, idleMax, idleSince);
            }
        }
        else idling = false;

        // 切走：計時中，前景不在該類別程式、不是瀏覽器或檔案總管，連續 3 分鐘
        bool off = c.SwitchAway && working && c.WorkApps != null && c.WorkApps.Values.Any(l => l.Contains(t.Cat))
            && !(c.WorkApps.ContainsKey(exe) && c.WorkApps[exe].Contains(t.Cat)) && !s.Browser && exe != "explorer.exe";
        if (!off) awayOn = false;
        else
        {
            if (!awayOn) { awayOn = true; awayStart = s.Now; }
            if (!p2Done && (s.Now - awayStart).TotalSeconds >= 180) { p2Done = true; Add(Act.PillText, "P2", ""); }
        }

        // 行程：開始時間落在這一拍內、未計時
        DateTime lo = prev == default(DateTime) ? s.Now : (prev > s.Now.AddSeconds(-30) ? prev : s.Now.AddSeconds(-30)); // (上一拍, 現在]；第一拍不補發、睡醒不補舊行程
        if (c.Events && c.EventList != null && !t.Active)
            foreach (var e in c.EventList)
                if (e.Start > lo && e.Start <= s.Now && Bubble(s, "N5", e.Title, 0, e.Start)) n5Arg = e.Title;

        prev = s.Now;
        return o;
    }

    void EndFun(bool work, DateTime at)
    {
        o.Add(new NAction { A = Act.EndFun, Arg = work ? "work" : "", At = at });
        if (funPaused) Add(Act.ResumeWork, "", pausedTask);
        fun = false; funPaused = false;
    }

    public List<NAction> Answer(string id, bool primary)
    {
        o = new List<NAction>();
        if (id != pend) return o;
        pend = null;
        if (id == "N1" || id == "N1b") { if (primary) Add(Act.ResumeWork, id, n1Arg); }
        else if (id == "N2") { if (!primary) o.Add(new NAction { A = Act.TrimIdle, Id = id, Sec = pendSec }); }
        else if (id == "N3") { if (primary) o.Add(new NAction { A = Act.StopAt, Id = id, At = pendTime }); }
        else if (id == "N4" || id == "N4b") FunAnswer(primary);
        else if (id == "N5") { if (primary) Add(Act.ResumeWork, id, n5Arg); }
        return o;
    }

    void FunAnswer(bool primary)
    {
        if (!fun) return;
        bool hadWork = funPaused; string s = funSite;
        if (!primary) workSite = funSite; // 這是工作
        EndFun(!primary, DateTime.MinValue);
        if (!primary && !hadWork) Add(Act.ResumeWork, "N4b", s);
    }

    // P4：膠囊 hover 列的「這是工作」，跟 N4 左鈕一樣，不必等氣泡
    public List<NAction> ItsWork()
    {
        o = new List<NAction>();
        if (pend == "N4" || pend == "N4b") pend = null;
        FunAnswer(false);
        return o;
    }

    string n1Arg = "", n5Arg = "";

    void DropFun() { if (fun) workSite = funSite; fun = false; funPaused = false; pausedTask = ""; }

    // 使用者手動 ⏸ ✓ ✕ ▶：放掉娛樂段與被暫停的工作，不發任何動作（Pill 自己結束娛樂段）
    public void UserChanged() { DropFun(); }

    // ---- 自我測試 ----
    class Rig
    {
        public NudgeEngine E; public Snapshot S = new Snapshot { Now = new DateTime(2026, 12, 15, 9, 0, 0) }; public TimerView T = new TimerView();
        public List<NAction> Got = new List<NAction>();
        public Rig(NudgeCfg c) { E = new NudgeEngine(c); }
        // 以 5 秒一步跑 sec 秒（含起點那一拍）
        public List<NAction> Run(int sec)
        {
            var got = new List<NAction>();
            for (int i = 0; i <= sec; i += 5) { if (i > 0) S.Now = S.Now.AddSeconds(5); got.AddRange(E.Tick(S, T)); }
            Got.AddRange(got); return got;
        }
        public List<NAction> Step(int sec) { S.Now = S.Now.AddSeconds(sec); var g = E.Tick(S, T); Got.AddRange(g); return g; }
    }
    static int Count(List<NAction> l, Act a, string id) { return l.Count(x => x.A == a && (id == null || x.Id == id)); }
    static NudgeCfg Cfg()
    {
        var c = new NudgeCfg(); c.WorkApps["photoshop.exe"] = new List<string> { "c1" };
        c.BestTask = delegate(string cat) { return cat == "c1" ? new SrcTask { Id = "t1", Title = "修圖", Cat = "c1" } : null; };
        return c;
    }

    public static void SelfTest(Action<bool, string> check)
    {
        // N1
        var r = new Rig(Cfg()); r.S.Exe = "Photoshop.exe";
        var g = r.Run(120);
        check(Count(g, Act.Bubble, "N1") == 1 && g.First(x => x.A == Act.Bubble).Arg == "修圖", "nudge N1 at 2 min");
        check(Count(r.Run(600), Act.Bubble, null) == 0, "nudge N1 once");
        r = new Rig(Cfg()); r.S.Exe = "photoshop.exe";
        check(Count(r.Run(115), Act.Bubble, null) == 0, "nudge N1 not before 2 min");
        r = new Rig(Cfg()); r.S.Exe = "photoshop.exe"; r.S.Quiet = true;
        check(Count(r.Run(300), Act.Bubble, null) == 0, "nudge quiet no bubble");
        // N1 被拒後，程式離開前景 > 30 分鐘才算新的開啟
        r = new Rig(Cfg()); r.S.Exe = "photoshop.exe"; r.Run(120); r.E.Answer("N1", false);
        r.S.Exe = "game.exe"; r.Run(1805); r.S.Exe = "photoshop.exe";
        check(Count(r.Run(120), Act.Bubble, "N1") == 1, "nudge N1 again after app away 30 min");

        // N2
        r = new Rig(Cfg()); r.T.Active = true; r.S.Exe = "photoshop.exe";
        r.Run(10);
        for (int i = 0; i <= 1380; i += 5) { r.S.IdleSec = i; r.Step(5); }
        r.S.IdleSec = 0; g = r.Step(5);
        check(Count(g, Act.Bubble, "N2") == 1 && g[0].Arg == "23", "nudge N2 23 min");
        g = r.E.Answer("N2", false);
        check(g.Count == 1 && g[0].A == Act.TrimIdle && g[0].Sec == 1380, "nudge N2 remove trims");
        r = new Rig(Cfg()); r.T.Active = true; r.S.Exe = "photoshop.exe";
        r.S.IdleSec = 600; r.Step(5); r.S.IdleSec = 0; r.Step(5);
        g = r.Run(30);
        check(Count(r.Got, Act.Bubble, "N2") == 1 && Count(g, Act.TrimIdle, null) == 0 && Count(g, Act.StopAt, null) == 0, "nudge N2 ignored keeps");

        // 睡眠：閒置一次跳 2 小時
        r = new Rig(Cfg()); r.T.Active = true; r.S.Exe = "photoshop.exe"; r.Run(5);
        r.S.IdleSec = 7200; r.Step(7200);
        DateTime since = r.S.Now.AddSeconds(-7200);
        r.S.IdleSec = 0; g = r.Step(5);
        check(Count(g, Act.Bubble, "N3") == 1 && g[0].Arg == since.ToString("HH:mm"), "nudge sleep N3");
        check(r.Run(600).Count == 0, "nudge N3 stays until answered");
        g = r.E.Answer("N3", true);
        check(g.Count == 1 && g[0].A == Act.StopAt && g[0].At == since, "nudge N3 stops at idle start");
        check(Count(r.Run(60), Act.Bubble, null) == 0, "nudge idle resets after stop");
        // 安靜時先不問，結束後補問
        r = new Rig(Cfg()); r.T.Active = true; r.S.Quiet = true; r.S.IdleSec = 4000; r.Step(5); r.S.IdleSec = 0;
        check(r.Run(60).Count == 0, "nudge quiet away waits");
        r.S.Quiet = false; check(Count(r.Run(30), Act.Bubble, "N3") == 1, "nudge away asked after quiet");
        // 還沒回答又離開：合併；計時結束就收掉
        r = new Rig(Cfg()); r.T.Active = true;
        for (int i = 0; i < 2; i++) { r.S.IdleSec = 600; r.Step(5); r.S.IdleSec = 0; g = r.Step(5); }
        check(g.Count == 1 && g[0].Arg == "20" && r.E.Answer("N2", false)[0].Sec == 1200, "nudge second away adds up");
        r.S.IdleSec = 600; r.Step(5); r.S.IdleSec = 0; r.Step(5); r.T.Active = false; g = r.Step(5);
        check(Count(g, Act.PillClear, "N2") == 1 && r.E.Answer("N2", false).Count == 0, "nudge away dropped when timer ends");
        // 關機：離開中就結束在離開時；回來了但沒回答長時間離開，就扣掉那段
        long tr; r = new Rig(Cfg()); r.T.Active = true; r.Run(5);
        check(r.E.EndAt(r.S.Now, out tr) == r.S.Now && tr == 0, "shutdown ends now");
        r.S.IdleSec = 4000; r.Step(5); since = r.S.Now.AddSeconds(-4000);
        check(r.E.EndAt(r.S.Now, out tr) == since && tr == 0 && r.E.Unanswered == null, "shutdown while away ends at idle start");
        r.S.IdleSec = 0; r.Step(5);
        check(r.E.EndAt(r.S.Now, out tr) == r.S.Now && tr == 4000 && r.E.Unanswered == since, "shutdown with unanswered away trims it");
        // 重開程式，計時還在跑
        r = new Rig(Cfg()); r.T.Active = true; since = r.S.Now.AddDays(-8); r.E.Since(since); g = r.Step(0);
        g.AddRange(r.Step(5));
        check(Count(g, Act.Bubble, "N3") == 1 && g[0].Arg == since.ToString("yyyy-MM-dd HH:mm"), "nudge restart after 8 days asks");
        r = new Rig(Cfg()); r.T.Active = true; r.E.Since(r.S.Now.AddSeconds(-60));
        check(r.Run(60).Count == 0, "nudge quick restart does not ask");
        // 在瀏覽器看影片不算離開；只是開著瀏覽器就算
        r = new Rig(Cfg()); r.T.Active = true; r.S.Browser = r.S.Media = true; r.S.Title = "lecture"; r.S.IdleSec = 1200; r.Step(5); r.S.IdleSec = 0;
        check(Count(r.Run(10), Act.Bubble, null) == 0, "nudge browser video not away");
        r.S.Media = false; r.S.IdleSec = 1200; r.Step(5); r.S.IdleSec = 0;
        check(Count(r.Run(10), Act.Bubble, "N2") == 1, "nudge browser idle asks");

        // 娛樂：計時中
        r = new Rig(Cfg()); r.T.Active = true; r.T.TaskId = "t1"; r.S.Exe = "chrome.exe"; r.S.Browser = true; r.S.Title = "公告 | Facebook";
        g = r.Step(5);
        check(g.Count == 2 && g[0].A == Act.PauseWork && g[1].A == Act.StartFun && g[1].Arg == "Facebook", "nudge fun pauses work");
        r.T.Kind = "fun";
        g = r.Run(300);
        check(Count(g, Act.Bubble, "N4") == 1 && g.First(x => x.A == Act.Bubble).Arg == "Facebook|5|t1", "nudge N4 once");
        DateTime funLastT = r.S.Now; r.S.Title = "Inbox"; r.S.Exe = "chrome.exe";
        g = r.Run(5);
        check(g.Count == 0, "nudge fun leave 9 s");
        g = r.Step(5);
        check(g.Count == 2 && g[0].A == Act.EndFun && g[1].A == Act.ResumeWork && g[0].At == funLastT, "nudge fun leave 10 s resumes, ends at last fun tick");

        // 關掉瀏覽器視窗：10 秒結束；網站還開在背景：60 秒
        foreach (bool open in new[] { false, true })
        {
            bool op = open; r = new Rig(Cfg()); r.S.Browser = true; r.S.Title = "Facebook"; r.S.SiteOpen = x => op; r.Step(5);
            r.S.Browser = false; r.S.Exe = "explorer.exe"; r.S.Title = ""; r.Step(5); g = r.Step(5);
            check(Count(g, Act.EndFun, null) == (op ? 0 : 1), "nudge fun window closed, site open=" + op);
            r.Run(60); check(Count(r.Got, Act.EndFun, null) == 1, "nudge fun ends once, site open=" + op);
        }
        // 換到另一個娛樂網站：分成兩段，工作最後才繼續
        var tc = Cfg(); tc.FunSites.Add("YouTube"); r = new Rig(tc); r.T.Active = true; r.S.Browser = true; r.S.Title = "Facebook"; r.Step(5); r.T.Kind = "fun";
        r.S.Title = "YouTube"; g = r.Step(5);
        check(string.Join(",", g.Select(x => x.A + x.Arg)) == "EndFun,PauseWork,StartFunYouTube" && r.Run(20).Count == 0, "nudge fun site switch");
        r.S.Title = "docs"; g = r.Run(10); check(Count(g, Act.EndFun, null) == 1 && Count(g, Act.ResumeWork, null) == 1, "nudge fun switch then resume");

        // 娛樂：沒在計時
        r = new Rig(Cfg()); r.S.Browser = true; r.S.Title = "Facebook"; g = r.Run(60);
        r.S.Title = "x"; r.Run(60);
        check(Count(r.Got, Act.StartFun, null) == 1 && Count(r.Got, Act.EndFun, null) == 1 && Count(r.Got, Act.Bubble, null) == 0 && Count(r.Got, Act.ResumeWork, null) == 0, "nudge fun idle");

        // 手動暫停的工作遇到娛樂網站：不開娛樂段、不算次數
        var pc = Cfg(); pc.FunPerDay = 1; r = new Rig(pc); r.T.Active = true; r.T.Paused = true; r.S.Browser = true; r.S.Title = "Facebook";
        check(r.Run(30).Count == 0, "nudge manual-paused work no fun");
        r.T.Active = false; g = r.Step(5);
        check(Count(g, Act.StartFun, null) == 1 && Count(g, Act.PillText, null) == 0, "nudge fun count not consumed while paused");
        // 氣泡被 hover 時不判定為不理它
        r = new Rig(Cfg()); r.S.Exe = "photoshop.exe"; r.Run(120); r.E.Hold = true; r.Run(60); r.E.Hold = false; r.Step(5);
        check(r.E.Answer("N1", true).Count == 1, "nudge hovered bubble not ignored");
        r = new Rig(Cfg()); r.S.Exe = "photoshop.exe"; r.Run(120); r.Run(10);
        check(r.E.Answer("N1", true).Count == 0, "nudge ignored bubble expires");

        // 手動改動後不自動繼續
        r = new Rig(Cfg()); r.T.Active = true; r.S.Browser = true; r.S.Title = "Facebook"; r.Step(5);
        r.E.UserChanged(); r.S.Title = "x"; r.Run(60);
        check(Count(r.Got, Act.EndFun, null) == 0 && Count(r.Got, Act.ResumeWork, null) == 0, "nudge user change drops fun silently");
        r.S.Title = "Facebook"; check(r.Run(30).Count == 0, "nudge user change suppresses site while browser stays");
        // 娛樂中使用者自己開了工作計時
        r = new Rig(Cfg()); r.S.Browser = true; r.S.Title = "Facebook"; r.Step(5); r.T.Active = true;
        check(r.Run(120).Count == 0, "nudge user work during fun drops fun");

        // 非瀏覽器標題含關鍵字
        r = new Rig(Cfg()); r.S.Exe = "explorer.exe"; r.S.Title = "Facebook";
        check(r.Run(600).Count == 0, "nudge non-browser not fun");

        // 「這是工作」：改歸工作，標題暫不再算娛樂
        r = new Rig(Cfg()); r.S.Browser = true; r.S.Title = "Facebook group"; r.Run(300);
        g = r.E.Answer("N4b", false);
        check(g.Count == 2 && g[0].A == Act.EndFun && g[0].Arg == "work" && g[1].A == Act.ResumeWork && g[1].Arg == "Facebook", "nudge its work");
        check(r.Run(60).Count == 0, "nudge its work suppresses title");
        r = new Rig(Cfg()); r.T.Active = true; r.T.TaskId = "t1"; r.S.Browser = true; r.S.Title = "Facebook"; r.Step(5); r.T.Kind = "fun";
        g = r.E.ItsWork();
        check(g.Count == 2 && g[0].A == Act.EndFun && g[0].Arg == "work" && g[1].A == Act.ResumeWork && g[1].Id == "", "nudge P4 its work resumes paused task");

        // N1：A 的氣泡未答時 B 也滿 2 分，答 A 仍開 A 的任務
        var nc = Cfg(); nc.WorkApps["blender.exe"] = new List<string> { "c2" };
        nc.BestTask = delegate(string cat) { return new SrcTask { Id = cat == "c1" ? "tA" : "tB", Title = cat }; };
        r = new Rig(nc); r.S.Exe = "blender.exe"; r.Run(115); r.S.Exe = "photoshop.exe"; r.Run(120); r.S.Exe = "blender.exe"; r.Step(5);
        g = r.E.Answer("N1", true);
        check(g.Count == 1 && g[0].A == Act.ResumeWork && g[0].Arg == "tA", "nudge N1 answer keeps its own task");
        // 多個類別：依序找第一個有任務的類別
        var mc = Cfg(); mc.WorkApps["photoshop.exe"] = new List<string> { "c9", "c1" };
        r = new Rig(mc); r.S.Exe = "photoshop.exe"; r.Run(125);
        g = r.E.Answer("N1", true);
        check(g.Count == 1 && g[0].A == Act.ResumeWork && g[0].Arg == "t1", "nudge N1 multi-category picks first with a task");
        // 醒來那拍不一次灌滿 N1 活動時間
        r = new Rig(Cfg()); r.S.Exe = "photoshop.exe"; r.Run(5);
        check(Count(r.Step(3600), Act.Bubble, null) == 0, "nudge N1 gap not counted");
        // 睡眠醒來那拍閒置已歸零（醒來按鍵）
        r = new Rig(Cfg()); r.T.Active = true; r.S.Exe = "photoshop.exe"; r.Run(5); since = r.S.Now;
        g = r.Step(7200);
        check(Count(g, Act.Bubble, "N3") == 1 && g[0].Arg == since.ToString("HH:mm"), "nudge sleep gap idle 0 N3");
        check(r.E.Answer("N3", true)[0].At == since, "nudge sleep gap stops at last tick");
        // 前景是瀏覽器時睡眠
        r = new Rig(Cfg()); r.T.Active = true; r.S.Exe = "chrome.exe"; r.S.Browser = true; r.S.Title = "docs"; r.Run(5);
        g = r.Step(1500);
        check(Count(g, Act.Bubble, "N2") == 1 && g[0].Arg == "25", "nudge sleep gap in browser N2");
        // 娛樂中睡眠：娛樂段在上一拍結束，不跳氣泡
        r = new Rig(Cfg()); r.S.Browser = true; r.S.Title = "Facebook"; r.Run(10); since = r.S.Now; r.S.Title = "x";
        g = r.Step(3 * 3600);
        check(Count(g, Act.EndFun, null) == 1 && g[0].At == since && Count(g, Act.Bubble, null) == 0, "nudge sleep during fun ends at last tick");
        // 娛樂暫停了工作後睡眠：結束娛樂但不自動繼續
        r = new Rig(Cfg()); r.T.Active = true; r.S.Browser = true; r.S.Title = "Facebook"; r.Step(5); r.T.Kind = "fun"; since = r.S.Now;
        g = r.Step(3 * 3600);
        check(Count(g, Act.EndFun, null) == 1 && g.First(x => x.A == Act.EndFun).At == since && Count(g, Act.ResumeWork, null) == 0, "nudge sleep during fun no resume");
        // 娛樂中只靠閒置秒數不觸發 N2/N3
        r = new Rig(Cfg()); r.T.Active = true; r.S.Browser = true; r.S.Title = "Facebook"; r.Step(5); r.T.Kind = "fun";
        r.S.Browser = false; r.S.Exe = "x.exe"; r.S.IdleSec = 1200; r.Step(5); r.S.IdleSec = 0;
        check(Count(r.Run(10), Act.Bubble, null) == 0, "nudge no idle during fun");
        // N5 開始計時帶行程標題
        var fc = Cfg(); fc.Events = true; r = new Rig(fc); fc.EventList.Add(new SrcEvent { Start = r.S.Now, Title = "課" });
        r.Step(-5); r.Step(5);
        g = r.E.Answer("N5", true); check(g.Count == 1 && g[0].Arg == "課", "nudge N5 start carries title");

        // 切走
        var sc = Cfg(); r = new Rig(sc); r.T.Active = true; r.T.Cat = "c1"; r.S.Exe = "game.exe";
        g = r.Run(600);
        check(Count(g, Act.PillText, "P2") == 1, "nudge P2 once");
        r = new Rig(sc); r.T.Active = true; r.T.Cat = "c1"; r.S.Exe = "chrome.exe"; r.S.Browser = true; r.S.Title = "docs";
        check(r.Run(600).Count == 0, "nudge P2 not for browser");

        // 行程
        var ec = Cfg(); ec.Events = true; r = new Rig(ec); ec.EventList.Add(new SrcEvent { Start = r.S.Now, Title = "會議" });
        r.Step(-5); g = r.Step(5);
        check(Count(g, Act.Bubble, "N5") == 1 && g[0].Arg == "會議", "nudge N5");
        r = new Rig(ec); r.S.Now = ec.EventList[0].Start; r.T.Active = true; r.Step(-5);
        check(r.Step(5).Count == 0, "nudge N5 not when timing");
        // 拍距 7 秒（Modal 或延遲）仍恰好觸發一次；第一拍不補發
        r = new Rig(ec); r.S.Now = ec.EventList[0].Start.AddSeconds(-3); r.Step(0);
        g = r.Step(7); g.AddRange(r.Step(5));
        check(Count(g, Act.Bubble, "N5") == 1, "nudge N5 fires once across 7 s tick gap");
        r = new Rig(ec); r.S.Now = ec.EventList[0].Start;
        check(r.Step(0).Count == 0, "nudge N5 skips first tick");

        // 每天次數
        var dc = Cfg(); dc.FunPerDay = 3; r = new Rig(dc); r.S.Browser = true;
        for (int i = 0; i < 4; i++) { r.S.Title = "Facebook"; g = r.Step(5); r.S.Title = "x"; r.Run(60); }
        check(Count(g, Act.PillText, "P3") == 1 && g.First(x => x.A == Act.PillText).Arg == "Facebook|4" && Count(r.Got, Act.PillText, "P3") == 1, "nudge P3 4th today");
        r.S.Now = r.S.Now.Date.AddDays(1).AddHours(9); r.S.Title = "Facebook";
        check(Count(r.Step(0), Act.PillText, null) == 0, "nudge P3 resets next day");

        // 一次一個氣泡；N3 可取代較低的
        r = new Rig(Cfg()); r.S.Exe = "photoshop.exe"; r.Run(120);
        r.T.Active = true; r.S.IdleSec = 4000; r.Step(1); r.S.IdleSec = 0; g = r.Step(1);
        check(Count(g, Act.Bubble, "N3") == 1 && r.E.Answer("N1", true).Count == 0, "nudge higher bubble replaces");
        var oc = Cfg(); oc.Events = true; r = new Rig(oc); r.S.Exe = "photoshop.exe"; r.Run(115);
        oc.EventList.Add(new SrcEvent { Start = r.S.Now.AddSeconds(5), Title = "e" });
        g = r.Step(5);
        check(Count(g, Act.Bubble, null) == 1 && Count(g, Act.Bubble, "N1") == 1, "nudge one bubble at a time");
    }
}
