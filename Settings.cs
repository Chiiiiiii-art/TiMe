// 設定：存在 %APPDATA%\TiMe\settings.ini（key=value），加上設定面板與它用的控件。C# 5 語法。
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Windows.Forms;

static class Settings
{
    // 外觀
    public static string FontName = "";            // "" = 預設字體
    public static string SourceUrl = "", SourceToken = ""; // 任務來源（空 = 未啟用）
    public static bool Bold = true, ShowDot = true;
    public static int TextMode;                    // 0 自動（依背景明暗）、1 深色、2 淺色
    public static float Tint = Pill.GlassTint;     // 玻璃濃度
    public static int Accent;                      // Accents 的索引
    public static float Zoom = 1f;
    // 行為
    public static bool Mirror;                     // 左右相反：向左展開
    public static int Seconds;                     // 0 滑過時、1 一律、2 隱藏
    public static bool AlwaysOpen;                 // 控制按鈕一律展開
    public static int DoubleClick;                 // 0 開始／暫停、1 開啟記錄、2 無
    public static bool Locked, OnTop = true;
    // 一般
    public static int Language;                    // 0 跟隨系統、1 English、2 繁體中文
    public static bool Notify = true, AutoUpdate = true;
    // 提醒
    public static Dictionary<string, string> WorkApps = new Dictionary<string, string>(); // exe(小寫) -> 類別
    public static bool WorkOn = true, SwitchAway = true, FunOn = true, Events;
    public static int IdleMin = 5, FunMin = 5, FunPerDay; // FunPerDay 0 = 關
    public static List<string> FunSites = new List<string> { "Facebook", "YouTube" };
    // 位置：向右展開存左緣，向左展開存右緣（展開時固定不動的那一側）
    public static int X, Y; public static bool HasPos;

    public static readonly Color[] Accents = { Color.FromArgb(0, 122, 255), Color.FromArgb(175, 82, 222), Color.FromArgb(255, 45, 85), Color.FromArgb(255, 149, 0), Color.FromArgb(48, 176, 199), Color.FromArgb(99, 99, 102) };
    static readonly bool SysZh = CultureInfo.CurrentUICulture.TwoLetterISOLanguageName == "zh";
    static string FilePath { get { return Path.Combine(Store.Dir, "settings.ini"); } }

    public static void ApplyLanguage() { Lang.Zh = Language == 2 || (Language == 0 && SysZh); }
    public static void ApplyTheme() { Theme.Accent = Accents[Math.Max(0, Math.Min(Accents.Length - 1, Accent))]; }

    public static void Reset()
    {
        FontName = ""; Bold = true; ShowDot = true; TextMode = 0; Tint = Pill.GlassTint; Accent = 0; Zoom = 1f;
        Mirror = false; Seconds = 0; AlwaysOpen = false; DoubleClick = 0; Locked = false; OnTop = true;
        Language = 0; Notify = true; AutoUpdate = true;
        WorkApps = new Dictionary<string, string>(); WorkOn = true; SwitchAway = true; FunOn = true; Events = false; IdleMin = 5; FunMin = 5; FunPerDay = 0; FunSites = new List<string> { "Facebook", "YouTube" };
        ApplyTheme(); ApplyLanguage();
    }

    // 清單用 ; 分隔、key=值 用 = 分隔；值裡的 \ ; = 以反斜線跳脫
    static string Esc(string v) { return v.Replace("\\", "\\\\").Replace(";", "\\;").Replace("=", "\\="); }
    static List<string> SplitEsc(string s, char sep)
    {
        var res = new List<string>(); var cur = new StringBuilder();
        for (int i = 0; i < s.Length; i++)
        {
            if (s[i] == '\\' && i + 1 < s.Length) { cur.Append(s[i]).Append(s[i + 1]); i++; }
            else if (s[i] == sep) { res.Add(cur.ToString()); cur.Length = 0; }
            else cur.Append(s[i]);
        }
        res.Add(cur.ToString()); return res;
    }
    static string Unesc(string v) { return Regex.Replace(v, @"\\(.)", "$1"); }

    // 把設定帶進提醒引擎（BestTask 不動）；關掉的項目用空清單
    public static void FillNudge(NudgeCfg c)
    {
        c.WorkApps = WorkOn ? new Dictionary<string, string>(WorkApps) : new Dictionary<string, string>();
        c.IdleMin = IdleMin; c.SwitchAway = SwitchAway; c.FunSites = FunOn ? new List<string>(FunSites) : new List<string>();
        c.FunMin = FunMin; c.FunPerDay = FunPerDay; c.Events = Events;
    }

    static string F(float v) { return v.ToString("0.###", CultureInfo.InvariantCulture); }
    static string B(bool v) { return v ? "1" : "0"; }

    public static void Save()
    {
        try
        {
            Directory.CreateDirectory(Store.Dir);
            var sb = new StringBuilder();
            Action<string, string> w = delegate(string k, string v) { sb.Append(k).Append('=').Append(v.Replace("\r", "").Replace("\n", "")).Append('\n'); };
            w("font", FontName); w("bold", B(Bold)); w("dot", B(ShowDot)); w("text", TextMode.ToString()); w("tint", F(Tint)); w("accent", Accent.ToString()); w("zoom", F(Zoom));
            w("mirror", B(Mirror)); w("seconds", Seconds.ToString()); w("alwaysopen", B(AlwaysOpen)); w("dblclick", DoubleClick.ToString()); w("locked", B(Locked)); w("ontop", B(OnTop));
            w("sourceurl", SourceUrl); w("sourcetoken", SourceToken); w("language", Language.ToString()); w("notify", B(Notify)); w("autoupdate", B(AutoUpdate));
            var wa = new List<string>(); foreach (var kv in WorkApps) wa.Add(Esc(kv.Key) + "=" + Esc(kv.Value));
            var fs = new List<string>(); foreach (var f in FunSites) fs.Add(Esc(f));
            w("workon", B(WorkOn)); w("workapps", string.Join(";", wa.ToArray())); w("idlemin", IdleMin.ToString()); w("switchaway", B(SwitchAway));
            w("funon", B(FunOn)); w("funsites", string.Join(";", fs.ToArray())); w("funmin", FunMin.ToString()); w("funperday", FunPerDay.ToString()); w("events", B(Events));
            if (HasPos) { w("x", X.ToString()); w("y", Y.ToString()); }
            File.WriteAllText(FilePath, sb.ToString(), new UTF8Encoding(false));
        }
        catch { } // 寫不進去只是下次不記得，不影響使用
    }

    static int Clamp(int v, int lo, int hi) { return Math.Max(lo, Math.Min(hi, v)); }
    static float ClampF(float v, float lo, float hi) { return Math.Max(lo, Math.Min(hi, v)); }

    public static void Load()
    {
        Reset();
        try
        {
            var d = new Dictionary<string, string>();
            if (File.Exists(FilePath))
                foreach (var line in File.ReadAllLines(FilePath, Encoding.UTF8)) { int i = line.IndexOf('='); if (i > 0) d[line.Substring(0, i)] = line.Substring(i + 1); }
            else
            {
                // 舊版只有 pos.txt：x,y,zoom
                string old = Path.Combine(Store.Dir, "pos.txt");
                if (File.Exists(old)) { var p = File.ReadAllText(old).Split(','); d["x"] = p[0]; d["y"] = p[1]; if (p.Length > 2) d["zoom"] = p[2]; }
            }
            Func<string, string, string> s = delegate(string k, string def) { string v; return d.TryGetValue(k, out v) ? v : def; };
            Func<string, int, int> gi = delegate(string k, int def) { int v; return int.TryParse(s(k, null), out v) ? v : def; };
            Func<string, float, float> gf = delegate(string k, float def) { float v; return float.TryParse(s(k, null), NumberStyles.Float, CultureInfo.InvariantCulture, out v) ? v : def; };
            Func<string, bool, bool> gb = delegate(string k, bool def) { string v = s(k, null); return v == null ? def : v == "1"; };
            SourceUrl = s("sourceurl", "").Trim(); SourceToken = s("sourcetoken", "").Trim(); FontName = s("font", ""); Bold = gb("bold", Bold); ShowDot = gb("dot", ShowDot);
            TextMode = Clamp(gi("text", 0), 0, 2); Tint = ClampF(gf("tint", Tint), 0f, 0.6f); Accent = Clamp(gi("accent", 0), 0, Accents.Length - 1); Zoom = ClampF(gf("zoom", 1f), 0.6f, 3f);
            Mirror = gb("mirror", false); Seconds = Clamp(gi("seconds", 0), 0, 2); AlwaysOpen = gb("alwaysopen", false); DoubleClick = Clamp(gi("dblclick", 0), 0, 2);
            Locked = gb("locked", false); OnTop = gb("ontop", true);
            Language = Clamp(gi("language", 0), 0, 2); Notify = gb("notify", true); AutoUpdate = gb("autoupdate", true);
            WorkOn = gb("workon", true); SwitchAway = gb("switchaway", true); FunOn = gb("funon", true); Events = gb("events", false);
            IdleMin = Clamp(gi("idlemin", 5), 1, 120); FunMin = Clamp(gi("funmin", 5), 1, 120); FunPerDay = Clamp(gi("funperday", 0), 0, 50);
            WorkApps = new Dictionary<string, string>();
            foreach (var part in SplitEsc(s("workapps", ""), ';'))
            {
                var kv = SplitEsc(part, '='); if (kv.Count != 2) continue;
                string exe = Unesc(kv[0]).Trim().ToLowerInvariant(), cat = Unesc(kv[1]).Trim(); if (exe != "" && cat != "") WorkApps[exe] = cat;
            }
            if (s("funsites", null) != null) { FunSites = new List<string>(); foreach (var part in SplitEsc(s("funsites", ""), ';')) { string v = Unesc(part).Trim(); if (v != "") FunSites.Add(v); } }
            int x = 0, y = 0; HasPos = int.TryParse(s("x", null), out x) && int.TryParse(s("y", null), out y);
            if (HasPos) { X = x; Y = y; }
        }
        catch { }
        ApplyTheme(); ApplyLanguage();
    }
}

// ---- 控件 ----

class Toggle : Control
{
    bool on; public event EventHandler Changed;
    public bool Checked { get { return on; } set { if (on == value) return; on = value; Invalidate(); } }
    public Toggle()
    {
        SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw | ControlStyles.Selectable, true);
        Size = new Size(46, 28); Cursor = Cursors.Hand; TabStop = true;
    }
    void Flip() { on = !on; Invalidate(); if (Changed != null) Changed(this, EventArgs.Empty); }
    protected override void OnMouseDown(MouseEventArgs e) { Focus(); Flip(); base.OnMouseDown(e); }
    protected override void OnKeyDown(KeyEventArgs e) { if (e.KeyCode == Keys.Space) { Flip(); e.Handled = true; } base.OnKeyDown(e); }
    protected override void OnGotFocus(EventArgs e) { Invalidate(); base.OnGotFocus(e); }
    protected override void OnLostFocus(EventArgs e) { Invalidate(); base.OnLostFocus(e); }
    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics; g.Clear(Parent != null ? Parent.BackColor : Theme.Bg); g.SmoothingMode = SmoothingMode.AntiAlias;
        var r = new RectangleF(1, 3, Width - 2, Height - 6);
        Theme.Fill(g, r, r.Height / 2, on ? Theme.Accent : Color.FromArgb(209, 209, 214));
        if (Focused && ShowFocusCues) using (var p = Theme.RoundRect(new RectangleF(0, 2, Width - 1, Height - 4), (Height - 4) / 2f)) using (var pen = new Pen(Color.FromArgb(150, Theme.Accent), 2f)) g.DrawPath(pen, p);
        float d = r.Height - 4, x = on ? r.Right - d - 2 : r.Left + 2;
        using (var br = new SolidBrush(Color.FromArgb(40, 0, 0, 0))) g.FillEllipse(br, x, r.Top + 3, d, d);
        g.FillEllipse(Brushes.White, x, r.Top + 2, d, d);
    }
}

class Slider : Control
{
    public float Min, Max, Step; public Func<float, string> Fmt; public event EventHandler Changed;
    float val; bool drag;
    public float Value { get { return val; } set { val = Math.Max(Min, Math.Min(Max, value)); Invalidate(); } }
    public Slider(float min, float max, float step)
    {
        Min = min; Max = max; Step = step; Cursor = Cursors.Hand; Size = new Size(220, 28);
        SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
    }
    float LabelW { get { return 48 * Pill.Dpi; } }
    RectangleF Track { get { float d = Pill.Dpi; return new RectangleF(9 * d, 0, Width - LabelW - 6 * d - 18 * d, Height); } }
    void SetFrom(int px)
    {
        var t = Track; float f = Math.Max(0f, Math.Min(1f, (px - t.Left) / t.Width));
        float v = Min + f * (Max - Min); if (Step > 0) v = Min + (float)Math.Round((v - Min) / Step) * Step;
        v = Math.Max(Min, Math.Min(Max, v));
        if (Math.Abs(v - val) > 1e-6f) { val = v; Invalidate(); if (Changed != null) Changed(this, EventArgs.Empty); }
    }
    protected override void OnMouseDown(MouseEventArgs e) { drag = true; Capture = true; SetFrom(e.X); base.OnMouseDown(e); }
    protected override void OnMouseMove(MouseEventArgs e) { if (drag) SetFrom(e.X); base.OnMouseMove(e); }
    protected override void OnMouseUp(MouseEventArgs e) { drag = false; Capture = false; base.OnMouseUp(e); }
    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics; g.Clear(Parent != null ? Parent.BackColor : Theme.Bg); g.SmoothingMode = SmoothingMode.AntiAlias;
        float d = Pill.Dpi; var t = Track; float cy = Height / 2f, th = 4 * d, f = (val - Min) / (Max - Min), kx = t.Left + f * t.Width, kr = 9 * d;
        Theme.Fill(g, new RectangleF(t.Left, cy - th / 2, t.Width, th), th / 2, Color.FromArgb(220, 220, 225));
        Theme.Fill(g, new RectangleF(t.Left, cy - th / 2, kx - t.Left, th), th / 2, Theme.Accent);
        using (var br = new SolidBrush(Color.FromArgb(45, 0, 0, 0))) g.FillEllipse(br, kx - kr, cy - kr + 1.5f * d, 2 * kr, 2 * kr);
        g.FillEllipse(Brushes.White, kx - kr, cy - kr, 2 * kr, 2 * kr);
        using (var pen = new Pen(Color.FromArgb(40, 0, 0, 0))) g.DrawEllipse(pen, kx - kr, cy - kr, 2 * kr, 2 * kr);
        if (Fmt != null) using (var fnt = Theme.UI(9.5f)) TextRenderer.DrawText(g, Fmt(val), fnt, new Rectangle((int)(Width - LabelW), 0, (int)LabelW, Height), Theme.Secondary, TextFormatFlags.Right | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix);
    }
}

class Swatches : Control
{
    Color[] cols; int index; public event EventHandler Changed;
    public int Index { get { return index; } set { index = value; Invalidate(); } }
    public Swatches(Color[] cols)
    {
        this.cols = cols; Cursor = Cursors.Hand; Size = new Size(cols.Length * 32 - 6, 28);
        SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
    }
    protected override void OnMouseDown(MouseEventArgs e)
    {
        int i = (int)(e.X / (32 * Pill.Dpi)); if (i < 0 || i >= cols.Length || i == index) return;
        index = i; Invalidate(); if (Changed != null) Changed(this, EventArgs.Empty);
    }
    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics; g.Clear(Parent != null ? Parent.BackColor : Theme.Bg); g.SmoothingMode = SmoothingMode.AntiAlias;
        float d = Pill.Dpi, s = 22 * d;
        for (int i = 0; i < cols.Length; i++)
        {
            float x = i * 32 * d + 3 * d, y = (Height - s) / 2;
            using (var br = new SolidBrush(cols[i])) g.FillEllipse(br, x, y, s, s);
            if (i == index) { using (var pen = new Pen(cols[i], 2f)) g.DrawEllipse(pen, x - 3 * d, y - 3 * d, s + 6 * d, s + 6 * d); Pill.DrawIcon(g, "check", x + s / 2, y + s / 2, 10 * d, Color.White); }
        }
    }
}

// 一張圓角白卡片，裡面一列一列的設定
class Card : Panel
{
    public int Rows;
    public Card() { DoubleBuffered = true; BackColor = Color.White; }
    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics; g.Clear(Parent != null ? Parent.BackColor : Theme.Bg); g.SmoothingMode = SmoothingMode.AntiAlias;
        var r = new RectangleF(0.5f, 0.5f, Width - 1.5f, Height - 1.5f);
        Theme.Fill(g, r, 12 * Pill.Dpi, Color.White);
        using (var p = Theme.RoundRect(r, 12 * Pill.Dpi)) using (var pen = new Pen(Theme.Line)) g.DrawPath(pen, p);
        if (Rows > 0) using (var pen = new Pen(Theme.Line))
            for (int i = 1; i < Rows; i++) { float y = Height * i / (float)Rows; g.DrawLine(pen, 16 * Pill.Dpi, y, Width - 16 * Pill.Dpi, y); }
    }
}

class SettingsForm : Form
{
    const int W = 460, RH = 50;
    Seg tabs; List<Panel> pages = new List<Panel>(); Action<string> changed;
    Dictionary<string, Font> fontCache = new Dictionary<string, Font>();

    public SettingsForm(Action<string> changed, Func<bool> getAuto, Action<bool> setAuto)
    {
        this.changed = changed;
        FormBorderStyle = FormBorderStyle.FixedDialog; MaximizeBox = false; MinimizeBox = false; StartPosition = FormStartPosition.CenterScreen;
        Text = Lang.T("設定", "Settings"); ClientSize = new Size(W, 490);
        Theme.Apply(this);
        Controls.Add(new Label { Text = Lang.T("設定", "Settings"), Font = Theme.UI(20f, FontStyle.Bold), Left = 22, Top = 14, Width = 300, Height = 40, BackColor = Color.Transparent, UseMnemonic = false });
        tabs = new Seg(new[] { Lang.T("外觀", "Look"), Lang.T("行為", "Behavior"), Lang.T("一般", "General"), Lang.T("提醒", "Reminders"), Lang.T("任務來源", "Task Source") }) { Left = 22, Top = 62, Width = W - 44, Height = 32, Font = Theme.UI(9f) };
        Controls.Add(tabs);

        // ---- 外觀 ----
        Card c = NewPage();
        var fb = Theme.Btn(FontLabel(), 0); fb.Width = 210; fb.Height = 32;
        fb.Click += delegate { PickFont(fb); };
        Row(c, Lang.T("字體", "Font"), fb);
        var bold = new Toggle { Checked = Settings.Bold };
        bold.Changed += delegate { Settings.Bold = bold.Checked; changed("style"); };
        Row(c, Lang.T("粗體", "Bold"), bold);
        var size = new Slider(0.6f, 3f, 0.1f) { Value = Settings.Zoom, Width = 220, Fmt = delegate(float v) { return (int)Math.Round(v * 100) + "%"; } };
        size.Changed += delegate { Settings.Zoom = size.Value; changed("zoom"); };
        Row(c, Lang.T("大小", "Size"), size);
        var txt = new Seg(new[] { Lang.T("自動", "Auto"), Lang.T("深色", "Dark"), Lang.T("淺色", "Light") }) { Index = Settings.TextMode, Width = 190, Height = 30 };
        txt.Changed += delegate { Settings.TextMode = txt.Index; changed("style"); };
        Row(c, Lang.T("文字顏色", "Text Color"), txt);
        var tint = new Slider(0f, 0.6f, 0.03f) { Value = Settings.Tint, Width = 220, Fmt = delegate(float v) { return (int)Math.Round(v / 0.6f * 100) + "%"; } };
        tint.Changed += delegate { Settings.Tint = tint.Value; changed("style"); };
        Row(c, Lang.T("玻璃濃度", "Glass Tint"), tint);
        var acc = new Swatches(Settings.Accents) { Index = Settings.Accent };
        acc.Changed += delegate { Settings.Accent = acc.Index; Settings.ApplyTheme(); changed("style"); Invalidate(true); };
        Row(c, Lang.T("強調色", "Accent"), acc);

        // ---- 行為 ----
        c = NewPage();
        var dir = new Seg(new[] { Lang.T("向右", "Right"), Lang.T("向左", "Left") }) { Index = Settings.Mirror ? 1 : 0, Width = 150, Height = 30 };
        dir.Changed += delegate { Settings.Mirror = dir.Index == 1; changed("mirror"); };
        Row(c, Lang.T("展開方向", "Expands Toward"), dir);
        var open = new Seg(new[] { Lang.T("滑過時", "On Hover"), Lang.T("一律", "Always") }) { Index = Settings.AlwaysOpen ? 1 : 0, Width = 200, Height = 30 };
        open.Changed += delegate { Settings.AlwaysOpen = open.Index == 1; changed("open"); };
        Row(c, Lang.T("控制按鈕", "Controls"), open);
        var sec = new Seg(new[] { Lang.T("滑過時", "On Hover"), Lang.T("一律", "Always"), Lang.T("隱藏", "Hidden") }) { Index = Settings.Seconds, Width = 270, Height = 30 };
        sec.Changed += delegate { Settings.Seconds = sec.Index; changed("style"); };
        Row(c, Lang.T("秒數", "Seconds"), sec);
        var dot = new Toggle { Checked = Settings.ShowDot };
        dot.Changed += delegate { Settings.ShowDot = dot.Checked; changed("style"); };
        Row(c, Lang.T("狀態圓點", "Status Dot"), dot);
        var dbl = new Seg(new[] { Lang.T("計時", "Timer"), Lang.T("記錄", "Records"), Lang.T("無", "None") }) { Index = Settings.DoubleClick, Width = 230, Height = 30 };
        dbl.Changed += delegate { Settings.DoubleClick = dbl.Index; changed("misc"); };
        Row(c, Lang.T("雙擊膠囊", "Double-Click"), dbl);
        var lck = new Toggle { Checked = Settings.Locked };
        lck.Changed += delegate { Settings.Locked = lck.Checked; changed("misc"); };
        Row(c, Lang.T("鎖定位置", "Lock Position"), lck);
        var top = new Toggle { Checked = Settings.OnTop };
        top.Changed += delegate { Settings.OnTop = top.Checked; changed("top"); };
        Row(c, Lang.T("永遠置頂", "Always on Top"), top);

        // ---- 一般 ----
        c = NewPage();
        var lang = new Seg(new[] { Lang.T("自動", "Auto"), "English", "繁體中文" }) { Index = Settings.Language, Width = 290, Height = 30 };
        lang.Changed += delegate { Settings.Language = lang.Index; changed("lang"); };
        Row(c, Lang.T("語言", "Language"), lang);
        var nt = new Toggle { Checked = Settings.Notify };
        nt.Changed += delegate { Settings.Notify = nt.Checked; changed("misc"); };
        Row(c, Lang.T("通知氣泡", "Notifications"), nt);
        var up = new Toggle { Checked = Settings.AutoUpdate };
        up.Changed += delegate { Settings.AutoUpdate = up.Checked; changed("misc"); };
        Row(c, Lang.T("自動更新", "Auto-Update"), up);
        var lg = new Toggle { Checked = getAuto() };
        lg.Changed += delegate { setAuto(lg.Checked); };
        Row(c, Lang.T("登入時開啟", "Open at Login"), lg);
        var rs = Theme.Btn(Lang.T("還原預設值", "Restore Defaults"), 0); Theme.Fit(rs); rs.Left = 18; rs.Top = c.Bottom + 18;
        rs.Click += delegate
        {
            if (Ask.Show(Lang.T("要還原預設值嗎？", "Restore defaults?"), Lang.T("所有設定會回到初始狀態，記錄不受影響。", "All settings return to their defaults. Your records aren't touched."), Lang.T("還原", "Restore"), 2, null) != null) changed("reset");
        };
        c.Parent.Controls.Add(rs);
        var ver = new Label { Text = "TiMe " + Updater.Version, Font = Theme.UI(9f), ForeColor = Theme.Tertiary, BackColor = Color.Transparent, AutoSize = false, TextAlign = ContentAlignment.MiddleRight, Left = W - 18 - 140, Top = rs.Top, Width = 140, Height = rs.Height };
        c.Parent.Controls.Add(ver);

        // ---- 提醒 ----
        rc = NewPage(); // 內容等第一次切到這頁才建（列舉視窗不在開設定時做）

        // ---- 任務來源 ----
        c = NewPage();
        Func<string, bool, RoundField> fld = delegate(string val, bool secret)
        {
            var rf = new RoundField { Width = 250, Height = 32, Font = Theme.UI(10f) };
            rf.Box.Text = val; rf.Box.UseSystemPasswordChar = secret; return rf;
        };
        var su = fld(Settings.SourceUrl, false); var st = fld(Settings.SourceToken, true);
        // 打完才套用：停 800 ms、離開欄位或關視窗時一次更新，不是每個字都連線
        var deb = new Timer { Interval = 800 };
        Action commit = delegate
        {
            deb.Stop(); string u = su.Box.Text.Trim(), t = st.Box.Text.Trim();
            if (u == Settings.SourceUrl && t == Settings.SourceToken) return;
            Settings.SourceUrl = u; Settings.SourceToken = t; changed("source");
        };
        deb.Tick += delegate { commit(); };
        EventHandler typed = delegate { deb.Stop(); deb.Start(); };
        su.Box.TextChanged += typed; st.Box.TextChanged += typed;
        su.Box.Leave += delegate { commit(); }; st.Box.Leave += delegate { commit(); };
        FormClosing += delegate { commit(); };
        FormClosed += delegate { deb.Dispose(); };
        Row(c, "URL", su); Row(c, "Token", st);

        tabs.Changed += delegate { SelectTab(tabs.Index); };
        SelectTab(0);
        Theme.Fit(this); fitted = true;
        FormClosing += delegate { foreach (var a in pend.ToArray()) a(); };
        FormClosed += delegate { foreach (var im in icons) im.Dispose(); icons.Clear(); };
        FormClosed += delegate { foreach (var f in fontCache.Values) f.Dispose(); fontCache.Clear(); };
    }

    // ---- 提醒頁：開關展開時整張卡片重排（列高一致，分隔線才對得齊）----
    public static Func<List<OpenApp>> ListApps = Watch.OpenApps;
    Card rc; List<OpenApp> apps = new List<OpenApp>(); List<Image> icons = new List<Image>(); bool fitted, remBuilt; List<Action> pend = new List<Action>(); // 目前這批類別欄位的存檔動作，關視窗時一起跑

    static Control Mins(int val, string unit, string placeholder, int lo, int hi, Action<int> set)
    {
        var box = new Panel { Width = 130, Height = 32, BackColor = Color.White };
        var rf = new RoundField { Left = 0, Top = 0, Width = 60, Height = 32, Font = Theme.UI(10f), Placeholder = placeholder };
        rf.Box.Text = val == 0 && placeholder != null ? "" : val.ToString(); rf.Box.TextAlign = HorizontalAlignment.Center;
        Action commit = delegate
        {
            int v; if (rf.Box.Text.Trim() == "" && lo == 0) v = 0; else if (!int.TryParse(rf.Box.Text.Trim(), out v)) return;
            set(Math.Max(lo, Math.Min(hi, v)));
        };
        rf.Box.TextChanged += delegate { commit(); };
        rf.Box.Leave += delegate { int v; if (int.TryParse(rf.Box.Text.Trim(), out v)) { v = Math.Max(lo, Math.Min(hi, v)); rf.Box.Text = v == 0 && placeholder != null ? "" : v.ToString(); } };
        box.Controls.Add(rf);
        box.Controls.Add(new Label { Text = unit, Font = Theme.UI(10f), ForeColor = Theme.Secondary, BackColor = Color.White, AutoSize = false, UseMnemonic = false, Left = 66, Top = 0, Width = 64, Height = 32, TextAlign = ContentAlignment.MiddleLeft });
        return box;
    }

    void Mark() { changed("nudge"); }

    bool focusSite; // 加入網站後重建畫面，焦點留在輸入框，可以接著打下一個
    void BuildReminders()
    {
        var c = rc;
        c.Left = 18; c.Top = 0; c.Width = W - 56; c.Rows = 0; c.Height = 0; // 寬度留出捲軸
        foreach (Control k in new List<Control>(c.Controls.Cast<Control>())) { c.Controls.Remove(k); k.Dispose(); }
        foreach (var im in icons) im.Dispose(); icons.Clear(); pend.Clear();

        var wk = new Toggle { Checked = Settings.WorkOn };
        wk.Changed += delegate { Settings.WorkOn = wk.Checked; if (wk.Checked) apps = ListApps(); Mark(); BeginInvoke(new Action(BuildReminders)); };
        Row(c, Lang.T("開工作程式時", "When a Work App Opens"), wk);
        if (Settings.WorkOn)
        {
            var cats = new List<string>(); if (Source.Today != null) cats.AddRange(Source.Today.Cats);
            foreach (var v in Settings.WorkApps.Values) if (!cats.Contains(v)) cats.Add(v);
            var list = new List<OpenApp>(apps);
            foreach (var kv in Settings.WorkApps) { bool has = false; foreach (var a in list) if (a.Exe == kv.Key) has = true; if (!has) list.Add(new OpenApp { Exe = kv.Key }); }
            foreach (var a in list)
            {
                string exe = a.Exe;
                var cb = new RoundField { Width = 150, Height = 32, Font = Theme.UI(10f), Placeholder = Lang.T("關", "Off") };
                string cur; cb.Box.Text = Settings.WorkApps.TryGetValue(exe, out cur) ? cur : "";
                Action put = delegate // 離開欄位、按 Enter 或選單選取才存
                {
                    string v = cb.Box.Text.Trim(); string old;
                    if (v == "") { if (!Settings.WorkApps.Remove(exe)) return; }
                    else { if (Settings.WorkApps.TryGetValue(exe, out old) && old == v) return; Settings.WorkApps[exe] = v; }
                    Mark();
                };
                cb.Box.Leave += delegate { put(); }; pend.Add(put);
                cb.Box.KeyDown += delegate(object o, KeyEventArgs ke) { if (ke.KeyCode == Keys.Enter) { put(); ke.SuppressKeyPress = true; } };
                var arrow = new Label { Text = "▾", Font = Theme.UI(10f), ForeColor = Theme.Secondary, BackColor = Color.White, AutoSize = false, TextAlign = ContentAlignment.MiddleCenter, Left = 126, Top = 4, Width = 22, Height = 24, Cursor = Cursors.Hand };
                arrow.Click += delegate // 選單：關＋類別；也可以直接在欄位打新類別
                {
                    var m = new ContextMenuStrip { ShowImageMargin = false }; MenuLook.Style(m);
                    m.Items.Add(Lang.T("關", "Off")).Click += delegate { cb.Box.Text = ""; put(); };
                    foreach (var ct in cats) { string name = ct; m.Items.Add(name).Click += delegate { cb.Box.Text = name; put(); }; }
                    m.Show(arrow, new Point(arrow.Width - m.Width, arrow.Height + 4));
                };
                cb.Controls.Add(arrow); arrow.BringToFront();
                Row(c, exe.EndsWith(".exe") ? exe.Substring(0, exe.Length - 4) : exe, cb);
                var lbl = (Label)c.Controls[c.Controls.Count - 2]; lbl.Left += 28; lbl.Width -= 28;
                var pb = new PictureBox { Left = 16, Top = lbl.Top - 1, Width = 24, Height = 24, SizeMode = PictureBoxSizeMode.Zoom, BackColor = Color.Transparent };
                var gb = new Bitmap(20, 20); icons.Add(gb); pb.Image = gb; // 沒有圖示時畫一個通用的灰色方塊
                using (var g = Graphics.FromImage(gb)) { g.SmoothingMode = SmoothingMode.AntiAlias; Theme.Fill(g, new RectangleF(2, 2, 16, 16), 4, Color.FromArgb(200, 200, 206)); }
                try { if (a.Path != "") { using (var ic = Icon.ExtractAssociatedIcon(a.Path)) { var bm = ic.ToBitmap(); icons.Add(bm); pb.Image = bm; } } } catch { }
                c.Controls.Add(pb);
            }
        }

        Row(c, Lang.T("離開座位", "When I Step Away"), Mins(Settings.IdleMin, Lang.T("分鐘", "min"), null, 1, 120, delegate(int v) { Settings.IdleMin = v; Mark(); }));
        var sw = new Toggle { Checked = Settings.SwitchAway };
        sw.Changed += delegate { Settings.SwitchAway = sw.Checked; Mark(); };
        Row(c, Lang.T("切到其他程式", "When I Switch Away"), sw);

        var fn = new Toggle { Checked = Settings.FunOn };
        fn.Changed += delegate { Settings.FunOn = fn.Checked; Mark(); BeginInvoke(new Action(BuildReminders)); };
        Row(c, Lang.T("娛樂網站", "Distracting Sites"), fn);
        if (Settings.FunOn)
        {
            // 一個網站一列：分頁標題含這個字就算
            foreach (var site in Settings.FunSites.ToArray())
            {
                var rm = Theme.Btn(Lang.T("移除", "Remove"), 3); Theme.Fit(rm); var v = site;
                rm.Click += delegate { Settings.FunSites.Remove(v); Mark(); BeginInvoke(new Action(BuildReminders)); };
                Row(c, site, rm);
            }
            var add = new RoundField { Width = 180, Height = 32, Font = Theme.UI(10f), Placeholder = Lang.T("例如 YouTube", "e.g. YouTube") };
            add.Box.KeyDown += delegate(object o, KeyEventArgs e)
            {
                if (e.KeyCode != Keys.Enter) return;
                e.SuppressKeyPress = true; string v = add.Box.Text.Trim();
                if (v != "" && !Settings.FunSites.Contains(v)) { Settings.FunSites.Add(v); Mark(); }
                focusSite = true; BeginInvoke(new Action(BuildReminders));
            };
            if (focusSite) { focusSite = false; BeginInvoke(new Action(delegate { add.Box.Focus(); })); }
            Row(c, Lang.T("加入網站", "Add Site"), add);
            Row(c, Lang.T("每次", "Per Visit"), Mins(Settings.FunMin, Lang.T("分鐘", "min"), null, 1, 120, delegate(int v) { Settings.FunMin = v; Mark(); }));
            Row(c, Lang.T("每天", "Per Day"), Mins(Settings.FunPerDay, Lang.T("次", "times"), Lang.T("關", "Off"), 0, 50, delegate(int v) { Settings.FunPerDay = v; Mark(); }));
        }

        var ev = new Toggle { Checked = Settings.Events };
        ev.Changed += delegate { Settings.Events = ev.Checked; Mark(); };
        Row(c, Lang.T("行程開始", "When an Event Starts"), ev);

        if (fitted && Pill.Dpi != 1f) c.Scale(new SizeF(Pill.Dpi, Pill.Dpi));
        c.Invalidate();
    }

    public int ReminderRows { get { return rc.Rows; } }
    public int ReminderHeight { get { return rc.Height; } }
    public void RebuildReminders() { BuildReminders(); }
    public void ShowAllReminders() { pages[3].Height = rc.Height + 10; ClientSize = new Size(ClientSize.Width, pages[3].Top + pages[3].Height + 10); } // 只給 --render：拉高視窗看全部列
    public void SelectTab(int i) { if (i == 3 && !remBuilt) { remBuilt = true; if (Settings.WorkOn) apps = ListApps(); BuildReminders(); } tabs.Index = i; for (int k = 0; k < pages.Count; k++) pages[k].Visible = k == i; }

    Card NewPage()
    {
        var p = new Panel { Left = 0, Top = 108, Width = W, Height = 370, BackColor = Theme.Bg, AutoScroll = true };
        var c = new Card { Left = 18, Top = 0, Width = W - 36 };
        p.Controls.Add(c); Controls.Add(p); pages.Add(p);
        return c;
    }
    static void Row(Card c, string label, Control ctl)
    {
        int top = c.Rows * RH; c.Rows++;
        ctl.Left = c.Width - 16 - ctl.Width; ctl.Top = top + (RH - ctl.Height) / 2;
        c.Controls.Add(new Label { Text = label, Font = Theme.UI(10.5f), ForeColor = Theme.Text, BackColor = Color.Transparent, AutoSize = false, UseMnemonic = false, TextAlign = ContentAlignment.MiddleLeft, Left = 16, Top = top + (RH - 24) / 2, Width = ctl.Left - 16 - 8, Height = 24 });
        c.Controls.Add(ctl); c.Height = c.Rows * RH;
    }
    static string FontLabel() { return (Settings.FontName == "" ? Lang.T("預設", "Default") : Settings.FontName) + "  ▾"; }

    static readonly Regex NotText = new Regex("Wingdings|Webdings|Symbol|Marlett|MDL2|Fluent Icons|Emoji|Dingbats|Bookshelf|MT Extra|HoloLens|OCR|Barcode", RegexOptions.IgnoreCase);
    public static List<string> FontNames()
    {
        var l = new List<string> { "" }; // 第一項 = 預設
        foreach (FontFamily f in FontFamily.Families)
            if (!f.Name.StartsWith("@") && !NotText.IsMatch(f.Name) && f.IsStyleAvailable(FontStyle.Regular)) l.Add(f.Name);
        return l;
    }

    // 下拉清單：每個字體用自己的樣子顯示，滑過就能比較
    void PickFont(RoundBtn b)
    {
        var all = FontNames(); var names = new List<string>(all); float d = Pill.Dpi;
        var lb = new ListBox { DrawMode = DrawMode.OwnerDrawFixed, ItemHeight = (int)(32 * d), BorderStyle = BorderStyle.None, Width = (int)(290 * d), Height = (int)(320 * d), BackColor = Color.White, IntegralHeight = false };
        foreach (var n in names) lb.Items.Add(n);
        var qf = new RoundField { Placeholder = Lang.T("搜尋", "Search"), Font = Theme.UI(10.5f), Width = lb.Width - (int)(16 * d), Height = (int)(32 * d), BackColor = Color.White };
        var q = qf.Box;
        var dd = new ToolStripDropDown { Padding = Padding.Empty, AutoClose = true, DropShadowEnabled = true, BackColor = Color.White };
        q.KeyDown += delegate(object s, KeyEventArgs e)
        {
            if (e.KeyCode == Keys.Down && lb.Items.Count > 0) { lb.SelectedIndex = Math.Min(lb.SelectedIndex + 1, lb.Items.Count - 1); e.Handled = true; }
            else if (e.KeyCode == Keys.Up && lb.Items.Count > 0) { lb.SelectedIndex = Math.Max(lb.SelectedIndex - 1, 0); e.Handled = true; }
            else if (e.KeyCode == Keys.Enter && lb.SelectedIndex >= 0) { Settings.FontName = names[lb.SelectedIndex]; b.Text = FontLabel(); b.Invalidate(); e.SuppressKeyPress = true; dd.Close(); changed("style"); }
        };
        q.TextChanged += delegate
        {
            string s = q.Text.Trim();
            names.Clear(); foreach (var n in all) if (s == "" || n.IndexOf(s, StringComparison.OrdinalIgnoreCase) >= 0) names.Add(n);
            lb.BeginUpdate(); lb.Items.Clear(); foreach (var n in names) lb.Items.Add(n); lb.EndUpdate();
            if (names.Count > 0) lb.SelectedIndex = 0;
        };
        lb.DrawItem += delegate(object s, DrawItemEventArgs e)
        {
            if (e.Index < 0) return;
            bool sel = (e.State & DrawItemState.Selected) != 0; string n = names[e.Index];
            e.Graphics.FillRectangle(sel ? new SolidBrush(Theme.Accent) : Brushes.White, e.Bounds);
            Font f;
            if (n == "") f = Theme.UI(11f);
            else if (!fontCache.TryGetValue(n, out f)) { try { f = new Font(n, 11f); } catch { f = Theme.UI(11f); } fontCache[n] = f; }
            string text = n == "" ? Lang.T("預設", "Default") : n;
            TextRenderer.DrawText(e.Graphics, text, f, new Rectangle(e.Bounds.X + (int)(12 * d), e.Bounds.Y, e.Bounds.Width - (int)(24 * d), e.Bounds.Height), sel ? Color.White : Theme.Text, TextFormatFlags.VerticalCenter | TextFormatFlags.Left | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
        };
        dd.Items.Add(new ToolStripControlHost(qf) { Margin = new Padding((int)(8 * d), (int)(8 * d), (int)(8 * d), (int)(4 * d)), Padding = Padding.Empty, AutoSize = false, Size = qf.Size });
        dd.Items.Add(new ToolStripControlHost(lb) { Margin = Padding.Empty, Padding = Padding.Empty, AutoSize = false, Size = lb.Size });
        dd.Opened += delegate { q.Focus(); };
        dd.HandleCreated += delegate { Theme.Round(dd.Handle); };
        int cur = names.IndexOf(Settings.FontName); lb.SelectedIndex = Math.Max(0, cur); lb.TopIndex = Math.Max(0, cur - 4);
        lb.MouseMove += delegate(object s, MouseEventArgs e) { int i = lb.IndexFromPoint(e.Location); if (i >= 0 && i != lb.SelectedIndex) lb.SelectedIndex = i; };
        lb.MouseClick += delegate(object s, MouseEventArgs e)
        {
            int i = lb.IndexFromPoint(e.Location); if (i < 0) return;
            Settings.FontName = names[i]; b.Text = FontLabel(); b.Invalidate(); dd.Close(); changed("style");
        };
        dd.Show(b, new Point(b.Width - lb.Width, b.Height + 4));
    }
}
