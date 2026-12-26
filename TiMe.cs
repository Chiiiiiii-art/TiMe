// TiMe: 永遠置頂、點擊穿透的正計時器 + 工時記錄。
// 編譯: build.ps1 (使用 Windows 內建 .NET Framework csc，C# 5 語法)
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Drawing.Text;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Windows.Forms;
using Microsoft.Win32;

// 介面語言：系統是中文就用繁中，其他一律英文；--lang zh|en 可覆寫
static class Lang
{
    public static bool Zh = CultureInfo.CurrentUICulture.TwoLetterISOLanguageName == "zh";
    public static string T(string zh, string en) { return Zh ? zh : en; }
    public static CultureInfo Culture { get { return Zh ? new CultureInfo("zh-TW") : new CultureInfo("en-US"); } }
}

class Rec
{
    public DateTime Start, End;
    public long Seconds; // 實際計時秒數 (扣除暫停)
    public string Name = "";
    public string Cat = "", TaskId = "", Kind = "work"; // Kind: work | fun
    public int Step = -1; // -1 = 無

    const string Fmt = "yyyy-MM-dd HH:mm:ss";
    public static string Clean(string s) { return (s ?? "").Replace("\t", " ").Replace("\r", " ").Replace("\n", " "); }
    public string ToLine()
    {
        return Start.ToString(Fmt, CultureInfo.InvariantCulture) + "\t" + End.ToString(Fmt, CultureInfo.InvariantCulture)
            + "\t" + Seconds + "\t" + Clean(Name) + "\t" + Clean(Cat) + "\t" + Clean(TaskId) + "\t" + Step + "\t" + Clean(Kind);
    }
    public static Rec Parse(string line)
    {
        var p = line.Split('\t');
        if (p.Length < 3) return null;
        var r = new Rec();
        if (!DateTime.TryParseExact(p[0], Fmt, CultureInfo.InvariantCulture, DateTimeStyles.None, out r.Start)) return null;
        if (!DateTime.TryParseExact(p[1], Fmt, CultureInfo.InvariantCulture, DateTimeStyles.None, out r.End)) return null;
        if (!long.TryParse(p[2], out r.Seconds)) return null;
        r.Name = p.Length > 3 ? p[3] : "";
        r.Cat = p.Length > 4 ? p[4] : "";
        r.TaskId = p.Length > 5 ? p[5] : "";
        if (p.Length <= 6 || !int.TryParse(p[6], out r.Step)) r.Step = -1;
        r.Kind = p.Length > 7 && p[7] != "" ? p[7] : "work";
        return r;
    }
    public static DateTime ParseTime(string s) { return DateTime.ParseExact(s, Fmt, CultureInfo.InvariantCulture); }
    public static string FmtTime(DateTime t) { return t.ToString(Fmt, CultureInfo.InvariantCulture); }
}

static class Store
{
    public static string Dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "TiMe");
    static string LogPath { get { return Path.Combine(Dir, "log.tsv"); } }

    public static List<Rec> Load()
    {
        var list = new List<Rec>();
        if (!File.Exists(LogPath)) return list;
        foreach (var l in File.ReadAllLines(LogPath, Encoding.UTF8)) { var r = Rec.Parse(l); if (r != null) list.Add(r); }
        return list;
    }
    public static void Save(List<Rec> list)
    {
        Directory.CreateDirectory(Dir);
        var lines = new List<string>();
        foreach (var r in list) lines.Add(r.ToLine());
        // 先寫暫存檔再換名，避免當機時毀掉記錄
        string tmp = LogPath + ".tmp";
        File.WriteAllLines(tmp, lines, Encoding.UTF8);
        if (File.Exists(LogPath)) File.Replace(tmp, LogPath, null); else File.Move(tmp, LogPath);
    }
    // 執行中狀態: 首次開始時間 \t 已累積秒數 \t 本段開始(空=暫停中) \t 名稱 \t 類別 \t 任務 \t 步驟 \t 種類
    // file：state.tsv＝正在跑的；held.tsv＝被娛樂段暫停、收起來的工作
    public static void SaveState(Timer2 t, string file = "state.tsv")
    {
        Directory.CreateDirectory(Dir); string StatePath = Path.Combine(Dir, file);
        if (!t.Active) { if (File.Exists(StatePath)) File.Delete(StatePath); return; }
        File.WriteAllText(StatePath, Rec.FmtTime(t.FirstStart) + "\t" + t.Accum + "\t"
            + (t.SegStart.HasValue ? Rec.FmtTime(t.SegStart.Value) : "") + "\t" + Rec.Clean(t.Name)
            + "\t" + Rec.Clean(t.Cat) + "\t" + Rec.Clean(t.TaskId) + "\t" + t.Step + "\t" + Rec.Clean(t.Kind), Encoding.UTF8);
    }
    public static DateTime StateTime() { return File.GetLastWriteTime(Path.Combine(Dir, "state.tsv")); }
    public static void SetStateTime(DateTime at) { File.SetLastWriteTime(Path.Combine(Dir, "state.tsv"), at); }
    public static void LoadState(Timer2 t, string file = "state.tsv")
    {
        string StatePath = Path.Combine(Dir, file);
        try
        {
            if (!File.Exists(StatePath)) return;
            var p = File.ReadAllText(StatePath, Encoding.UTF8).Split('\t');
            t.FirstStart = Rec.ParseTime(p[0]);
            t.Accum = long.Parse(p[1]);
            t.SegStart = p[2] == "" ? (DateTime?)null : Rec.ParseTime(p[2]);
            t.Name = p.Length > 3 ? p[3] : "";
            t.Cat = p.Length > 4 ? p[4] : "";
            t.TaskId = p.Length > 5 ? p[5] : "";
            if (p.Length <= 6 || !int.TryParse(p[6], out t.Step)) t.Step = -1;
            t.Kind = p.Length > 7 && p[7] != "" ? p[7] : "work";
            t.Active = true;
        }
        catch { } // 狀態檔壞掉就當沒在計時
    }
}

class Timer2
{
    public bool Active;
    public DateTime FirstStart;
    public long Accum;
    public DateTime? SegStart;
    public string Name = "", Cat = "", TaskId = "", Kind = "work";
    public int Step = -1;
    public bool Paused { get { return Active && !SegStart.HasValue; } }

    public long Elapsed(DateTime now)
    {
        if (!Active) return 0;
        return Accum + (SegStart.HasValue ? (long)(now - SegStart.Value).TotalSeconds : 0);
    }
    public void Start(DateTime now, string name) { Start(now, name, "", "", -1, "work"); }
    public void Start(DateTime now, string name, string cat, string taskId, int step, string kind)
    {
        Active = true; FirstStart = now; Accum = 0; SegStart = now; Name = name ?? "";
        Cat = cat ?? ""; TaskId = taskId ?? ""; Step = step; Kind = string.IsNullOrEmpty(kind) ? "work" : kind;
    }
    public void Reset(DateTime now) { FirstStart = now; Accum = 0; if (SegStart.HasValue) SegStart = now; }
    public void Pause(DateTime now) { if (SegStart.HasValue) { Accum = Elapsed(now); SegStart = null; } }
    public void Resume(DateTime now) { if (Active && !SegStart.HasValue) SegStart = now; }
    public Rec Stop(DateTime now)
    {
        var r = new Rec { Start = FirstStart, End = now, Seconds = Elapsed(now), Name = Name, Cat = Cat, TaskId = TaskId, Step = Step, Kind = Kind };
        Active = false; SegStart = null; Accum = 0; Name = ""; Cat = ""; TaskId = ""; Step = -1; Kind = "work";
        return r;
    }
    // 在過去某一刻結束（閒置起點、上次存檔）：之後的不算，也不會變負數
    public Rec StopAt(DateTime at) { var r = Stop(at); r.Seconds = Math.Max(0, r.Seconds); return r; }
    public static string Hm(long s) { return (s / 3600) + ":" + (s / 60 % 60).ToString("00"); }
}

// 毛玻璃膠囊：平常只顯示時間；滑鼠移上去才展開按鈕。拖曳本體可移動，位置會記住。
class Pill : Form
{
    [StructLayout(LayoutKind.Sequential)] struct AccentPolicy { public int State, Flags, Gradient, Anim; }
    [StructLayout(LayoutKind.Sequential)] struct WinCompData { public int Attr; public IntPtr Data; public int Size; }
    [DllImport("user32.dll")] static extern int SetWindowCompositionAttribute(IntPtr h, ref WinCompData d);
    [DllImport("dwmapi.dll")] static extern int DwmSetWindowAttribute(IntPtr h, int attr, ref int v, int size);
    [DllImport("user32.dll")] static extern bool SetWindowPos(IntPtr h, IntPtr after, int x, int y, int cx, int cy, uint f);
    [DllImport("user32.dll")] static extern int SetWindowRgn(IntPtr h, IntPtr rgn, bool redraw);
    [DllImport("gdi32.dll")] static extern IntPtr CreateRectRgn(int l, int t, int r, int b);
    const int WS_EX_TOOLWINDOW = 0x80, WS_EX_NOACTIVATE = 0x8000000, WS_EX_TOPMOST = 0x8;

    // Kind: 0 一般、1 主要動作（藍色玻璃）、2 破壞性動作（hover 變紅）
    public class Btn { public string Glyph, Tip, Text; public Action Do; public Rectangle R; public int Kind; public float H; } // H：hover 淡入程度
    public List<Btn> Buttons = new List<Btn>();
    public Color Dot = Color.Gray;
    // 卡片：膠囊整塊往下長高，第二列放「這是什麼」和動作（提醒、娛樂中）。Tint：文字顏色（空＝一般字色）；Btns 是實心小膠囊，Kind 1＝主要
    public class Card { public string Text = ""; public Color Tint = Color.Empty; public List<Btn> Btns = new List<Btn>(); }
    public Card Note; bool bubbleUp, noteOpen; float noteT, noteV; Rectangle noteR; int noteExtra; // noteR：第二列起的內容區（完全長大時，視窗座標）
    public bool NoteOpen { get { return noteOpen && Note != null; } }
    float NT { get { return Math.Max(0f, Math.Min(1f, noteT)); } }
    public Rectangle NoteBounds { get { return Note == null ? Rectangle.Empty : new Rectangle(Left + noteR.X, Top + noteR.Y, noteR.Width, noteR.Height); } }
    public void ShowNote(Card c) { Note = c; noteOpen = true; Layout2(); Kick(); }
    public void HideNote() { if (!noteOpen) return; noteOpen = false; Kick(); }
    void Kick() { if (!anim.Enabled) lastT = clock.Elapsed.TotalSeconds; anim.Start(); }
    static readonly Color[] CatPalette = { Color.FromArgb(0, 122, 255), Color.FromArgb(175, 82, 222), Color.FromArgb(255, 149, 0), Color.FromArgb(48, 176, 199), Color.FromArgb(255, 45, 85), Color.FromArgb(162, 132, 94), Color.FromArgb(88, 86, 214), Color.FromArgb(52, 199, 89) };
    // 類別顏色：依在來源類別清單裡的順序取固定色盤；不認得的類別用灰色
    public static Color CatColor(string cat)
    {
        var d = Source.Today; int i = d == null ? -1 : d.Cats.IndexOf(cat ?? "");
        return i < 0 ? Color.FromArgb(150, 150, 150) : CatPalette[i % CatPalette.Length];
    }
    bool hover;
    // 展開程度 0~1，用彈簧動畫：寬度、秒數、按鈕跟著同一個值一起動，展開微微回彈、收合不回彈
    float reveal, vel; double lastT; System.Diagnostics.Stopwatch clock = System.Diagnostics.Stopwatch.StartNew();
    System.Windows.Forms.Timer anim = new System.Windows.Forms.Timer { Interval = 10 };
    public bool Hover
    {
        get { return hover; }
        set { if (hover == value) return; hover = value; Kick(); }
    }
    float R01 { get { return Math.Max(0f, Math.Min(1f, reveal)); } }
    public long Seconds; // 由 App 每秒更新
    string Hm { get { return Timer2.Hm(Seconds); } }
    void Step()
    {
        double now = clock.Elapsed.TotalSeconds; float dt = (float)Math.Min(0.05, now - lastT); lastT = now;
        float target = hover ? 1f : 0f;
        if (Theme.ReducedMotion) { reveal = target; vel = 0; anim.Stop(); Layout2(); return; }
        float k = 300f, c = 2f * (float)Math.Sqrt(k) * (hover ? 0.72f : 1f);
        for (int i = 0; i < 4; i++) { float h = dt / 4; vel += (k * (target - reveal) - c * vel) * h; reveal += vel * h; }
        bool done = Math.Abs(target - reveal) < 0.002f && Math.Abs(vel) < 0.02f;
        if (done) { reveal = target; vel = 0; }
        // 卡片：臨界阻尼不回彈；收起比長出快
        float nt = noteOpen ? 1f : 0f, nk = noteOpen ? 200f : 380f, nc = 2f * (float)Math.Sqrt(nk) * (noteOpen ? 0.7f : 1f); // 冒出來微微回彈，收回不彈
        for (int i = 0; i < 4; i++) { float h = dt / 4; noteV += (nk * (nt - noteT) - nc * noteV) * h; noteT += noteV * h; }
        if (Math.Abs(nt - noteT) < 0.002f && Math.Abs(noteV) < 0.02f) { noteT = nt; noteV = 0; if (!noteOpen) { Note = null; noteExtra = 0; } } else done = false;
        if (done) anim.Stop();
        Layout2();
    }
    // 背景偏暗時字轉白（0 = 深色字、1 = 白字），平滑過渡
    float dark, darkTarget; int lumaN;
    static readonly Color Ink = Color.FromArgb(29, 29, 31);
    void SampleLuma()
    {
        int w = pillW - 2 * M, h = PH - 2 * M; if (w < 8 || h < 8) return;
        try
        {
            // 膠囊不會被擷取，所以這裡拿到的就是它背後的畫面
            using (var b = new Bitmap(w, h, PixelFormat.Format32bppRgb))
            {
                using (var g = Graphics.FromImage(b)) g.CopyFromScreen(Left + pillX + M, Top + up + M, 0, 0, b.Size);
                var d = b.LockBits(new Rectangle(0, 0, w, h), ImageLockMode.ReadOnly, PixelFormat.Format32bppRgb);
                var px = new int[d.Stride / 4 * h]; Marshal.Copy(d.Scan0, px, 0, px.Length); b.UnlockBits(d);
                double sum = 0; int n = 0;
                for (int i = 0; i < px.Length; i += 3) { int v = px[i]; sum += 0.2126 * ((v >> 16) & 255) + 0.7152 * ((v >> 8) & 255) + 0.0722 * (v & 255); n++; }
                double avg = sum / n / 255;
                if (avg < 0.42) darkTarget = 1; else if (avg > 0.58) darkTarget = 0; // 中間帶不切換，避免閃爍
            }
        }
        catch { }
    }
    Btn pressed;
    static Color Accent { get { return Theme.Accent; } }
    static readonly Color Destructive = Color.FromArgb(255, 59, 48);
    public Action DoubleClickAction, OnMoved;
    Btn hot;
    Point downAt; bool dragging, down;
    ToolTip tip = new ToolTip();

    // 玻璃模式：視窗永遠是「完全展開」的大小，膠囊是裡面的一塊（pillX, pillW）。展開／收合只動這一塊，
    // 視窗本身不移動、不改大小，所以向左展開時玻璃不會因為視窗位置先變、內容晚一拍而一格一格抖
    int pillX, pillW, rgnX = -1, rgnW = -1;
    public Rectangle PillBounds { get { return new Rectangle(Left + pillX, Top + up, pillW, PH); } }
    public int PillTop { get { return Top + up; } }
    int up; // 泡泡在上方時，膠囊在視窗裡往下讓出的距離（膠囊在螢幕上不動）
    int PH { get { return S(36) + 2 * M; } } // 膠囊本身（含陰影留邊）的高度；視窗下方可能多出卡片
    float zoom = 1f;
    public float Zoom { get { return zoom; } }
    Font TimeFont, IconFont, LabelFont, NoteFont;
    public static readonly string IconFamily = PickIconFamily();
    static string PickIconFamily()
    {
        // Win11 有 Segoe Fluent Icons，Win10 退回 MDL2
        foreach (FontFamily f in FontFamily.Families) if (f.Name == "Segoe Fluent Icons") return f.Name;
        return "Segoe MDL2 Assets";
    }
    static bool HasFamily(string n) { foreach (FontFamily f in FontFamily.Families) if (f.Name == n) return true; return false; }
    public static float Dpi = 1f; // 系統 DPI 縮放（程式是 DPI aware，玻璃才會以實際像素清晰繪製）
    int S(float v) { return (int)Math.Round(v * Zoom * Dpi); }

    // ---- 擬態玻璃（tiglass.dll：DirectComposition 透明視窗 + Desktop Duplication 背景）----
    // DLL 不在、GPU 不支援時退回毛玻璃畫法
    [DllImport("user32.dll")] static extern bool SetWindowDisplayAffinity(IntPtr h, uint a);
    public const float GlassDispersion = 0.35f, GlassTint = 0.22f, ShapeDispersion = 0.2f; // 示範影片也用這組
    LiquidGlass.Host glass;
    LiquidGlass.Material mat; LiquidGlass.Shape shapeDefault;
    Bitmap over; bool overDirty = true; Point lastPointer; bool glassFailed;
    System.Windows.Forms.Timer frame = new System.Windows.Forms.Timer { Interval = 16 }; // 60fps：高光跟手
    static readonly bool GlassAvailable = Embedded.LoadGlass() || File.Exists(Path.Combine(Path.GetDirectoryName(Application.ExecutablePath), "tiglass.dll"));
    bool WantGlass { get { return GlassAvailable && !glassFailed; } }
    int M { get { return glass != null ? S(12) : 0; } } // 玻璃外留邊給陰影（透明）
    public bool IsGlass { get { return glass != null; } }

    void InitGlass()
    {
        if (!WantGlass) return;
        try
        {
            // 不出現在螢幕擷取裡：玻璃取背景時才不會看到自己
            if (!SetWindowDisplayAffinity(Handle, 0x11)) throw new InvalidOperationException("SetWindowDisplayAffinity");
            glass = new LiquidGlass.Host(Handle);
            LiquidGlass.Host.Defaults(out shapeDefault, out mat);
            mat.Dispersion = GlassDispersion; // 邊緣彩虹色散
            mat.Tint = GlassTint;             // 淺色玻璃，透出背景
            mat.Specular = 1.25f;
            frame.Tick += delegate { RenderGlass(false); };
            frame.Start();
            Log("glass ok");
        }
        catch (Exception ex)
        {
            if (glass != null) glass.Dispose();
            glass = null; glassFailed = true; Log("glass off: " + ex.Message);
            // 透明視窗樣式在沒有玻璃時會整個看不見：重建成一般視窗
            BeginInvoke(new Action(RecreateHandle));
        }
    }

    static void Log(string s) { try { Directory.CreateDirectory(Store.Dir); File.WriteAllText(Path.Combine(Store.Dir, "glass.log"), DateTime.Now.ToString("s") + " " + s); } catch { } }

    void RenderGlass(bool force)
    {
        if (glass == null || Width < 4 || Height < 4) return;
        if (Settings.TextMode != 0) darkTarget = Settings.TextMode == 2 ? 1f : 0f; else if (lumaN++ % 20 == 0) SampleLuma();
        foreach (var b in Note != null ? Buttons.Concat(Note.Btns) : Buttons) { float tg = b == hot ? 1f : 0f; if (b.H != tg) { b.H += (tg - b.H) * 0.45f; if (Math.Abs(tg - b.H) < 0.02f) b.H = tg; overDirty = true; } } // 約 80ms 淡入
        if (dark != darkTarget) { dark += (darkTarget - dark) * 0.12f; if (Math.Abs(darkTarget - dark) < 0.004f) dark = darkTarget; overDirty = true; }
        if (overDirty || over == null || over.Size != Size)
        {
            if (over == null || over.Size != Size) { if (over != null) over.Dispose(); over = new Bitmap(Width, Height, PixelFormat.Format32bppPArgb); }
            using (var g = Graphics.FromImage(over)) { g.Clear(Color.Transparent); DrawContent(g); }
            var od = over.LockBits(new Rectangle(Point.Empty, Size), ImageLockMode.ReadOnly, PixelFormat.Format32bppPArgb);
            try { glass.SetOverlay(od.Scan0, od.Width, od.Height, od.Stride); } finally { over.UnlockBits(od); }
            overDirty = false; force = true;
        }
        var p = PointToClient(Cursor.Position);
        if (p != lastPointer && hover) force = true; // 高光跟著游標
        lastPointer = p;
        var s = Shapes(0, 0);
        mat.PointerX = p.X; mat.PointerY = p.Y; mat.Tint = Settings.Tint;
        try { glass.Frame(s, ref mat, 0.18f, Dpi, force || anim.Enabled); }
        catch (Exception ex) { Log("frame: " + ex.Message); }
    }
    LiquidGlass.Shape MakeShape(float ox, float oy)
    {
        var s = shapeDefault;
        float sw = pillW - 2 * M, sh = ShapeH;
        s.X = ox + pillX + pillW / 2f; s.Y = oy + up + M + sh / 2f; s.HalfWidth = sw / 2; s.HalfHeight = sh / 2; s.Radius = Rad;
        s.Polarity = -1f + 2f * dark; // -1 淺色玻璃配深色字，+1 深色玻璃配白字
        s.Dispersion = ShapeDispersion;
        s.Press = hover ? 0.6f : 0f;
        // 泡泡分開途中 Merge 大（拉出細頸），快停下時收小，頸子斷開
        float tt = Math.Max(0f, Math.Min(1f, (noteT - 0.7f) / 0.3f)); s.Merge = Note == null ? 0 : S(14) + (S(3) - S(14)) * tt * tt * (3 - 2 * tt);
        return s;
    }
    // 泡泡：膠囊下方獨立一顆玻璃。從膠囊裡長出、往下滑開；Merge 讓兩顆靠近時黏在一起，拉開時斷開
    LiquidGlass.Shape[] Shapes(float ox, float oy)
    {
        var p = MakeShape(ox, oy);
        if (Note == null) return new[] { p };
        var r = BubbleR(); var b = p;
        b.X = ox + r.X + r.Width / 2; b.Y = oy + r.Y + r.Height / 2; b.HalfWidth = r.Width / 2; b.HalfHeight = r.Height / 2;
        b.Radius = Math.Min(r.Height / 2, Rad); b.Press = 0;
        return new[] { p, b };
    }
    // 泡泡目前的位置（視窗座標）：t=0 藏在膠囊裡，t=1 停在 noteR
    RectangleF BubbleR()
    {
        float t = noteT, hh0 = S(9), hh1 = noteR.Height / 2f;
        float hw1 = noteR.Width / 2f, hw0 = hh0; // 從膠囊裡一顆小圓珠開始
        float cy0 = up + M + S(18), cy1 = noteR.Y + hh1;
        float e = Math.Max(0f, Math.Min(1f, t)), hw = hw0 + (hw1 - hw0) * e * e, hh = Math.Max(S(4), hh0 + (hh1 - hh0) * e * e), cy = cy0 + (cy1 - cy0) * (1 - (1 - e) * (1 - e)) + (cy1 - cy0) * (t - e); // 先快速掉出膠囊成水珠，再攤開；回彈時跟著 t 超出
        float cx = Settings.Mirror ? noteR.Right - hw : noteR.X + hw;
        return new RectangleF(cx - hw, cy - hh, 2 * hw, 2 * hh);
    }
    // 除錯截圖：玻璃視窗不會出現在螢幕擷取裡，所以拿它背後的畫面離屏再畫一次玻璃和內容（--snap、--render 用）
    public Bitmap Glassy(Bitmap bg, int ox, int oy)
    {
        if (!GlassAvailable) return null;
        if (mat.Tint == 0 && mat.Specular == 0) { LiquidGlass.Host.Defaults(out shapeDefault, out mat); mat.Dispersion = GlassDispersion; mat.Specular = 1.25f; }
        int W = bg.Width, H = bg.Height;
        using (var ov = new Bitmap(W, H, PixelFormat.Format32bppPArgb))
        {
            using (var g = Graphics.FromImage(ov)) { g.Clear(Color.Transparent); g.TranslateTransform(ox, oy); DrawContent(g); }
            var m = mat; m.Tint = Settings.Tint; m.PointerX = -9999; m.PointerY = -9999;
            var outPx = new byte[W * H * 4];
            LiquidGlass.Host.Offscreen(Demo.Bytes(bg, PixelFormat.Format32bppArgb), Demo.Bytes(ov, PixelFormat.Format32bppPArgb), W, H, Shapes(ox, oy), ref m, 0.18f, Dpi, outPx);
            return Demo.FromBytes(outPx, W, H);
        }
    }
    public Bitmap Snap()
    {
        var bg = new Bitmap(Width, Height, PixelFormat.Format32bppArgb);
        using (var g = Graphics.FromImage(bg)) g.CopyFromScreen(Left, Top, 0, 0, bg.Size); // 擬態玻璃模式擷取不到自己＝背後的畫面；毛玻璃模式直接就是畫面
        if (glass == null) return bg;
        var res = Glassy(bg, 0, 0); bg.Dispose(); return res;
    }
    static float Ease(float x) { return 1 - (1 - x) * (1 - x) * (1 - x); } // ease-out cubic
    // 新左邊界，使 cursor 在新寬度中的相對位置與舊的一樣
    public static int AnchorAt(int cursor, int oldStart, int oldSize, int newSize)
    {
        return cursor - (int)Math.Round((cursor - oldStart) * (double)newSize / Math.Max(1, oldSize));
    }
    public void SetZoom(float z)
    {
        zoom = Math.Max(0.6f, Math.Min(3f, z));
        MakeFonts(); Layout2(); KeepOnScreen();
    }
    Font TryFont(string name, FontStyle st) { try { return new Font(name, 13f * Zoom, st); } catch { return null; } }
    void MakeFonts()
    {
        if (TimeFont != null) { TimeFont.Dispose(); IconFont.Dispose(); LabelFont.Dispose(); NoteFont.Dispose(); }
        FontStyle st = Settings.Bold ? FontStyle.Bold : FontStyle.Regular;
        Font f = Settings.FontName != "" && HasFamily(Settings.FontName) ? (TryFont(Settings.FontName, st) ?? TryFont(Settings.FontName, FontStyle.Regular)) : null;
        if (f == null && HasFamily("Segoe UI Variable Display")) f = TryFont(Settings.Bold ? "Segoe UI Variable Display Semibold" : "Segoe UI Variable Display", FontStyle.Regular);
        TimeFont = f ?? new Font("Segoe UI", 13f * Zoom, st);
        IconFont = new Font(IconFamily, 10.5f * Zoom);
        LabelFont = Theme.UI(10.5f * Zoom); NoteFont = Theme.UI(9f * Zoom);
    }
    int laidMirror = -1;
    // 設定改了（字體、方向、秒數…）：重做字體與版面。換方向時，收合的膠囊留在原地
    public void Restyle()
    {
        bool m = Settings.Mirror;
        if (laidMirror >= 0 && (laidMirror == 1) != m)
        {
            int wc = WidthFor(false, 0, CollapsedText), l0 = laidMirror == 1 ? Right - wc : Left;
            Left = m ? l0 + wc - Width : l0;
        }
        laidMirror = m ? 1 : 0;
        if (Settings.TextMode != 0) { darkTarget = Settings.TextMode == 2 ? 1f : 0f; dark = darkTarget; }
        MakeFonts(); Layout2(); KeepOnScreen();
    }
    // 展開時固定不動的那一側（向右展開是左緣，向左展開是右緣），位置記憶用
    public int AnchorX { get { return Settings.Mirror ? Right : Left; } }
    public void SetAnchor(int x, int y) { laidMirror = Settings.Mirror ? 1 : 0; Location = new Point(Settings.Mirror ? x - Width : x, y); }

    public Pill()
    {
        FormBorderStyle = FormBorderStyle.None; ShowInTaskbar = false; TopMost = true;
        StartPosition = FormStartPosition.Manual; BackColor = Color.Black; DoubleBuffered = true;
        Size = new Size(96, 36);
        anim.Tick += delegate { Step(); };
    }
    protected override CreateParams CreateParams
    {
        get { var cp = base.CreateParams; cp.ExStyle |= WS_EX_TOOLWINDOW | WS_EX_NOACTIVATE | WS_EX_TOPMOST | (WantGlass ? 0x00200000 : 0); return cp; } // 0x00200000 = WS_EX_NOREDIRECTIONBITMAP
    }
    protected override bool ShowWithoutActivation { get { return true; } }

    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        RegisterHotKey(Handle, 1, 0x4003, (int)Keys.T); // MOD_ALT | MOD_CONTROL | MOD_NOREPEAT
        RegisterHotKey(Handle, 2, 0x4007, (int)Keys.S); // Ctrl+Alt+Shift+S：除錯截圖
        InitGlass();
        if (glass == null && !WantGlass) { int round = 2; DwmSetWindowAttribute(Handle, 33, ref round, 4); SetAcrylic(false); } // 退回毛玻璃
        Layout2();
    }
    protected override void OnPaintBackground(PaintEventArgs e) { if (glass == null) base.OnPaintBackground(e); }
    // Ctrl+Alt+T：顯示／隱藏膠囊。被別的程式佔走就沒有快速鍵，通知區圖示仍叫得回來
    [DllImport("user32.dll")] static extern bool RegisterHotKey(IntPtr h, int id, int mods, int vk);
    public Action OnHotKey, OnSnapKey, OnShutdown;
    protected override void WndProc(ref Message m)
    {
        if (m.Msg == 0x312) { var a = (int)m.WParam == 2 ? OnSnapKey : OnHotKey; if (a != null) a(); } // WM_HOTKEY
        if (m.Msg == 0x16 && m.WParam != IntPtr.Zero && OnShutdown != null) OnShutdown(); // WM_ENDSESSION：確定要關機、重新啟動或登出
        base.WndProc(ref m);
    }
    protected override void OnLocationChanged(EventArgs e) { base.OnLocationChanged(e); RenderGlass(true); }
    // 毛玻璃底色：平常較淡、hover 較實，達到「不礙眼但要看時看得清」
    public void SetAcrylic(bool strong)
    {
        if (glass != null) return;
        var ap = new AccentPolicy { State = 4, Flags = 2, Gradient = strong ? unchecked((int)0xB0F6F6F8) : 0x60F6F6F8 };
        int sz = Marshal.SizeOf(ap); IntPtr p = Marshal.AllocHGlobal(sz);
        try { Marshal.StructureToPtr(ap, p, false); var d = new WinCompData { Attr = 19, Data = p, Size = sz }; SetWindowCompositionAttribute(Handle, ref d); }
        finally { Marshal.FreeHGlobal(p); }
    }
    public void ReassertTopmost() { SetWindowPos(Handle, new IntPtr(Settings.OnTop ? -1 : -2), 0, 0, 0, 0, 0x0001 | 0x0002 | 0x0010); } // -1 置頂、-2 取消置頂

    // 時間欄寬以「數字全換成 0」來量，按鈕位置才不會隨秒數抖動
    int TimeWidth(string text) { return TextRenderer.MeasureText(System.Text.RegularExpressions.Regex.Replace(text, "[0-9]", "0"), TimeFont).Width; }
    int Lead { get { return Settings.ShowDot ? S(26) : S(14); } } // 狀態圓點佔的邊
    string CollapsedText { get { return Settings.Seconds == 1 ? Hm + ":00" : Hm; } }
    string ExpandedText { get { return Settings.Seconds == 2 ? Hm : Hm + ":00"; } }
    int BtnW(Btn b) { return S(30); }
    int BtnsW() { int w = 0; foreach (var b in Buttons) w += BtnW(b); return w; }
    int WidthFor(bool hover, int btnsW, string text) { return Lead + TimeWidth(text) + (hover ? S(6) + btnsW : 0) + S(12) + 2 * M; }
    // 展開後最寬的寬度：貼邊時預留這麼多空間，展開才能永遠往右長
    public int MaxWidth { get { return WidthFor(true, Math.Max(5 * S(30), BtnsW()), "00:00:00"); } }

    // 左邊永遠不動，控制按鈕一律從右邊長出來，時間不會跳
    public void Layout2()
    {
        if (TimeFont == null) return;
        string full = ExpandedText; // 展開時多出秒數
        int wc = WidthFor(false, 0, CollapsedText), we = WidthFor(true, BtnsW(), full);
        int w = wc + (int)Math.Round((we - wc) * reveal); // reveal 可略超過 1：回彈
        // 有卡片：膠囊長到展開寬度（至少 300），寬高跟著同一個彈簧值
        int nw = Note == null ? 0 : Math.Min(S(380), NoteOneRowW()) + 2 * M; // 泡泡自己的寬度：一列放得下就一列
        // 向右展開：按鈕貼著左緣排；向左展開（左右相反）：貼著右緣、往左排
        int ww = glass != null ? Math.Max(Math.Max(we, nw) + S(20), w) : Math.Max(w, nw); // 玻璃模式：視窗固定在最寬的大小（多留一點給彈簧回彈）
        pillW = w; pillX = Settings.Mirror ? ww - w : 0;
        if (Note != null) LayoutNote(Settings.Mirror ? ww - nw : 0, nw);
        int h = PH + (Note == null ? 0 : Gap + noteExtra), bw = S(30);
        int up2 = Note != null && bubbleUp ? Gap + noteExtra : 0, wy = Top + up - up2; // 膠囊在螢幕上不動，視窗往上長
        if (up2 != up) { up = up2; if (Note != null) LayoutNote(Settings.Mirror ? ww - nw : 0, nw); }
        int edge = M + Lead + TimeWidth(full) + S(6), off = 0;
        for (int i = 0; i < Buttons.Count; i++)
        {
            int bwi = BtnW(Buttons[i]);
            int x = Settings.Mirror ? pillX + w - edge - off - bwi + S(1) : edge + off;
            Buttons[i].R = new Rectangle(x, up + M + S(4), bwi - S(2), S(36) - S(8));
            off += bwi;
        }
        overDirty = true;
        bool moved = ww != Width || h != Height || wy != Top;
        if (moved) SetBounds(Settings.Mirror ? Right - ww : Left, wy, ww, h);
        if (glass != null && IsHandleCreated)
        {
            // 視窗只收到膠囊那一塊：透明的部分不擋住底下的視窗
            if (moved || pillX != rgnX || pillW != rgnW || Note != null || ShapeH != rgnH) { SetRegion(); rgnX = pillX; rgnW = pillW; rgnH = ShapeH; RenderGlass(true); }
        }
        else if (IsHandleCreated && (moved || Note != null || ShapeH != rgnH)) { SetRegion(); rgnH = ShapeH; }
        if (glass == null) Invalidate(); // 玻璃模式由 RenderGlass 負責畫，不必再排一次重繪
    }

    int rgnH = -1;
    int ShapeH { get { return S(36); } } // 膠囊本體高度（不含陰影留邊）；泡泡是另一顆
    int Gap { get { return S(10); } } // 泡泡停下時和膠囊的距離：剛好比 Merge 遠，靜止時分開
    float Rad { get { return S(36) / 2f; } } // 長高時圓角不變：從膠囊變成圓角矩形
    [DllImport("gdi32.dll")] static extern int CombineRgn(IntPtr d, IntPtr a, IntPtr b, int mode);
    [DllImport("gdi32.dll")] static extern bool DeleteObject(IntPtr o);
    [DllImport("gdi32.dll")] static extern IntPtr CreateRoundRectRgn(int l, int t, int r, int b, int w, int h);
    // 視窗只收到玻璃那一塊：透明的部分不擋住底下的視窗
    void SetRegion()
    {
        if (glass == null && Note == null) { SetWindowRgn(Handle, IntPtr.Zero, false); return; } // 毛玻璃模式沒卡片：整個視窗就是膠囊
        int d = (int)(2 * Rad);
        IntPtr rg = glass != null ? CreateRectRgn(pillX, up, pillX + pillW, up + ShapeH + 2 * M) : CreateRoundRectRgn(pillX, up, pillX + pillW + 1, up + ShapeH + 1, d, d);
        if (Note != null)
        {
            var b = BubbleR(); int m = glass != null ? M : 0; // 玻璃模式留陰影邊
            IntPtr br = glass != null ? CreateRectRgn((int)b.X - m, (int)b.Y - m, (int)b.Right + m, (int)b.Bottom + m) : CreateRoundRectRgn((int)b.X, (int)b.Y, (int)b.Right + 1, (int)b.Bottom + 1, (int)Math.Min(b.Height, 2 * Rad), (int)Math.Min(b.Height, 2 * Rad));
            CombineRgn(rg, rg, br, 2); DeleteObject(br); // RGN_OR
        }
        SetWindowRgn(Handle, rg, false); // 視窗接手 region，不必刪
    }
    // 第二列：文字對齊時間的起點，按鈕靠右；放不下就把按鈕排到第三列
    int NoteOneRowW() { int w = S(16) + (int)TextW(Note.Text, NoteFont) + S(14) + S(6); foreach (var b in Note.Btns) w += NoteBtnW(b) + S(6); return w; }
    void LayoutNote(int x0, int nw)
    {
        int rh = S(36), bh = S(24), right = x0 + nw - M - S(6), tx = x0 + M + S(16);
        int bws = 0; foreach (var b in Note.Btns) bws += NoteBtnW(b) + S(6);
        bool two = Note.Btns.Count > 0 && tx + TextW(Note.Text, NoteFont) + S(16) + bws - S(6) > right;
        int rows = two ? 2 : 1;
        noteExtra = rows * rh;
        var wa = Screen.FromPoint(new Point(Left + Width / 2, Top + up)).WorkingArea;
        if (!noteOpen || noteT < 0.02f) bubbleUp = Top + up + PH + Gap + noteExtra > wa.Bottom; // 下面放不下就往上；動畫途中不換邊
        int y = bubbleUp ? M : PH - M + Gap;
        noteR = new Rectangle(x0 + M, y, nw - 2 * M, noteExtra);
        int by = y + (two ? rh : 0) + (rh - bh) / 2, bx = right;
        for (int i = Note.Btns.Count - 1; i >= 0; i--) { var b = Note.Btns[i]; int bwi = NoteBtnW(b); bx -= bwi; b.R = new Rectangle(bx, by, bwi, bh); bx -= S(6); }
    }
    // 量法和畫法一致（GDI+ 排版字寬）
    static float TextW(string s, Font f)
    {
        using (var b = new Bitmap(1, 1)) using (var g = Graphics.FromImage(b)) { g.TextRenderingHint = TextRenderingHint.AntiAliasGridFit; return g.MeasureString(s, f, PointF.Empty, StringFormat.GenericTypographic).Width; }
    }
    int NoteBtnW(Btn b) { return (int)TextW(b.Text, NoteFont) + S(20); }

    static GraphicsPath RoundRect(RectangleF r, float rad)
    {
        var p = new GraphicsPath(); float d = rad * 2;
        p.AddArc(r.X, r.Y, d, d, 180, 90); p.AddArc(r.Right - d, r.Y, d, d, 270, 90);
        p.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90); p.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
        p.CloseFigure(); return p;
    }

    // Ctrl + 滾輪 調整大小
    public Action OnZoomed;
    protected override void OnMouseWheel(MouseEventArgs e)
    {
        if ((ModifierKeys & Keys.Control) == 0) return;
        // 以游標為中心縮放：游標下的點留在游標下，滾輪才不會掉到底下的網頁去
        var c = Cursor.Position; int oldL = Left + pillX, oldT = Top, oldW = pillW, oldH = Height;
        SetZoom(Zoom + (e.Delta > 0 ? 0.1f : -0.1f));
        Location = new Point(AnchorAt(c.X, oldL, oldW, pillW) - pillX, AnchorAt(c.Y, oldT, oldH, Height));
        KeepOnScreen();
        if (OnZoomed != null) OnZoomed();
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        if (TimeFont == null) return;
        if (glass != null) { overDirty = true; RenderGlass(true); return; }
        var g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        // 玻璃邊緣的高光：上緣亮、下緣暗，模擬光線打在玻璃上
        using (var path = RoundRect(new RectangleF(pillX + 0.5f, up + 0.5f, pillW - 1.5f, ShapeH - 1.5f), Rad))
        using (var rim = new LinearGradientBrush(new Rectangle(0, 0, Width, PH), Color.FromArgb(hover ? 110 : 70, 255, 255, 255), Color.FromArgb(18, 255, 255, 255), 90f))
        using (var pen = new Pen(rim, 1f)) g.DrawPath(pen, path);
        DrawContent(g);
    }

    // 時間、狀態點、按鈕：毛玻璃模式直接畫在視窗上；擬態玻璃模式畫成疊在玻璃上的透明圖層
    void DrawContent(Graphics g) { var st = g.Save(); g.TranslateTransform(0, up); DrawPill(g); g.Restore(st); g.ResetClip(); DrawNote(g); }
    void DrawNote(Graphics g)
    {
        if (Note == null) return;
        var bub = BubbleR();
        if (glass == null) Theme.Fill(g, bub, Math.Min(bub.Height / 2, Rad), Color.FromArgb(235, Theme.Mix(Color.White, Color.FromArgb(40, 40, 44), dark))); // 毛玻璃模式：泡泡自己畫底
        int a = (int)(255 * Math.Max(0f, Math.Min(1f, (NT - 0.55f) / 0.45f))); // 先分開，字後到
        if (a <= 0) return;
        using (var clip = Theme.RoundRect(bub, Math.Min(bub.Height / 2, Rad))) g.SetClip(clip);
        var st = g.Save(); g.TranslateTransform(0, bub.Y + bub.Height / 2 - (noteR.Y + noteR.Height / 2f)); // 字跟著泡泡走
        Color ink = Theme.Mix(Ink, Color.White, dark), acc = Theme.Mix(Accent, Color.FromArgb(100, 175, 255), dark);
        var sf = (StringFormat)StringFormat.GenericTypographic.Clone();
        sf.LineAlignment = StringAlignment.Center; sf.FormatFlags |= StringFormatFlags.NoWrap; sf.Trimming = StringTrimming.EllipsisCharacter;
        int rh = S(36); bool two = Note.Btns.Count > 0 && Note.Btns[0].R.Y >= noteR.Y + rh;
        float tx = noteR.X + S(16), right = !two && Note.Btns.Count > 0 ? Note.Btns[0].R.X - S(12) : noteR.Right - S(16);
        Color tc = Color.FromArgb(Note.Tint == Color.Empty ? 255 : 165, ink); // 網站名是背景資訊：次要灰，紫色只留給圓點
        using (var br = new SolidBrush(Color.FromArgb(a * tc.A / 255, tc))) g.DrawString(Note.Text, NoteFont, br, new RectangleF(tx, noteR.Y, Math.Max(0, right - tx), rh), sf);
        foreach (var b in Note.Btns)
        {
            float h = glass != null ? b.H : (b == hot ? 1f : 0f);
            var rr = (RectangleF)b.R;
            if (b == pressed && b == hot) rr.Inflate(-rr.Width * 0.015f, -rr.Height * 0.03f); // 按下微縮
            // 主要：強調色底白字；次要：半透明的玻璃底。指到時略深
            // 主要：淡強調色底、強調色字；次要：無底，指到才浮出一層
            Color bg = b.Kind == 1 ? Color.FromArgb((int)(38 + 24 * h), acc) : Color.FromArgb((int)(22 * h), Theme.Mix(Color.Black, Color.White, dark));
            Theme.Fill(g, rr, rr.Height / 2f, Color.FromArgb(bg.A * a / 255, bg));
            using (var br = new SolidBrush(Color.FromArgb(a, b.Kind == 1 ? acc : ink))) using (var cf = (StringFormat)sf.Clone()) { cf.Alignment = StringAlignment.Center; cf.Trimming = StringTrimming.None; g.DrawString(b.Text, NoteFont, br, rr, cf); }
        }
        g.Restore(st); g.ResetClip();
    }
    void DrawPill(Graphics g)
    {
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;
        float r = R01;
        Color ink = Theme.Mix(Ink, Color.White, dark);
        int alpha = 215 + (int)(40 * r);
        // 內容裁在膠囊內：收合時一起被「吸」回去，不會一顆顆消失
        using (var clip = Theme.RoundRect(new RectangleF(pillX + M, M, pillW - 2 * M, ShapeH), Rad)) g.SetClip(clip);
        bool mir = Settings.Mirror;
        if (Settings.ShowDot) using (var br = new SolidBrush(Color.FromArgb(alpha, Dot))) g.FillEllipse(br, mir ? pillX + pillW - M - S(20) : M + S(12), PH / 2 - S(4), S(8), S(8));
        var sf = (StringFormat)StringFormat.GenericTypographic.Clone();
        sf.LineAlignment = StringAlignment.Center; sf.FormatFlags |= StringFormatFlags.NoWrap | StringFormatFlags.MeasureTrailingSpaces;
        float hw = g.MeasureString(Hm, TimeFont, PointF.Empty, sf).Width, secW = g.MeasureString(":00", TimeFont, PointF.Empty, sf).Width;
        float secA = Settings.Seconds == 1 ? 1f : Settings.Seconds == 2 ? 0f : r; // 秒數：一律／隱藏／跟著展開淡入
        // 向左展開時整段時間靠右對齊，秒數長出來時分跟著往左讓
        float tx = mir ? pillX + pillW - M - Lead - S(1) - hw - secW * secA : M + Lead + S(1);
        using (var br = new SolidBrush(Color.FromArgb(alpha, ink))) g.DrawString(Hm, TimeFont, br, new RectangleF(tx, 0, S(300), PH), sf);
        if (secA > 0)
            using (var br = new SolidBrush(Color.FromArgb((int)(alpha * secA), ink)))
                g.DrawString(":" + (Seconds % 60).ToString("00"), TimeFont, br, new RectangleF(tx + hw, 0, S(100), PH), sf);
        float ba = Math.Max(0f, Math.Min(1f, (r - 0.3f) / 0.7f)); // 按鈕晚出現、早消失
        if (ba <= 0) { g.ResetClip(); return; }
        int a = (int)(255 * ba);
        // 深色背景用較亮的藍與紅，才看得清楚
        Color acc = Theme.Mix(Accent, Color.FromArgb(100, 175, 255), dark), red = Theme.Mix(Destructive, Color.FromArgb(255, 120, 112), dark);
        float cy = M + (PH - 2 * M) / 2f;
        foreach (var b in Buttons)
        {
            float d = (Math.Min(b.R.Width, b.R.Height) - S(2)) * (0.75f + 0.25f * ba); // 從小長大
            float cx = b.R.X + b.R.Width / 2f;
            float press = b == pressed && b == hot ? 0.88f : 1f; d *= press; // 按下就微縮（不等放開），像真實按鈕
            float h = glass != null ? b.H : (b == hot ? 1f : 0f);
            Color tint = b.Kind == 1 ? acc : b.Kind == 2 ? red : ink;
            if (h > 0.01f) // hover：淡淡的圓底，主要／破壞性動作帶自己的顏色
            {
                Color hb = b.Kind == 0 ? Theme.Mix(Color.Black, Color.White, dark) : tint;
                using (var br = new SolidBrush(Color.FromArgb((int)((b.Kind == 0 ? 20 + 26 * dark : 40 + 20 * dark) * h * ba), hb))) g.FillEllipse(br, cx - d / 2, cy - d / 2, d, d);
            }
            Color fg = b.Kind == 2 ? Theme.Mix(ink, red, h) : tint; // 捨棄平常跟其他鈕一樣，指到才轉紅
            DrawIcon(g, b.Glyph, cx, cy, S(12.5f) * (0.75f + 0.25f * ba) * press, Color.FromArgb(a, fg));
        }
        g.ResetClip();
    }

    // 向量圖示（SF Symbols 風格），以 (cx, cy) 為中心、s 為大小，保證置中
    public static void DrawIcon(Graphics g, string k, float cx, float cy, float s, Color col)
    {
        g.SmoothingMode = SmoothingMode.AntiAlias;
        using (var pen = new Pen(col, Math.Max(1.3f, s * 0.13f)) { StartCap = LineCap.Round, EndCap = LineCap.Round, LineJoin = LineJoin.Round })
        using (var br = new SolidBrush(col))
        {
            float h = s / 2;
            switch (k)
            {
                case "play":
                    { var p = new[] { new PointF(cx - h * 0.62f, cy - h * 0.8f), new PointF(cx - h * 0.62f, cy + h * 0.8f), new PointF(cx + h * 0.82f, cy) }; g.FillPolygon(br, p); g.DrawPolygon(pen, p); break; }
                case "pause":
                    Theme.Fill(g, new RectangleF(cx - h * 0.66f, cy - h * 0.82f, h * 0.48f, h * 1.64f), h * 0.16f, col);
                    Theme.Fill(g, new RectangleF(cx + h * 0.18f, cy - h * 0.82f, h * 0.48f, h * 1.64f), h * 0.16f, col); break;
                case "reset":
                    {
                        float r = h * 0.82f; g.DrawArc(pen, cx - r, cy - r, 2 * r, 2 * r, -50, -270); // 逆時針箭頭
                        double t = -50 * Math.PI / 180; var e = new PointF(cx + r * (float)Math.Cos(t), cy + r * (float)Math.Sin(t));
                        var dir = new PointF((float)Math.Sin(t), -(float)Math.Cos(t)); var per = new PointF(-dir.Y, dir.X);
                        float L = h * 0.62f;
                        g.FillPolygon(br, new[] { new PointF(e.X + dir.X * L * 0.9f, e.Y + dir.Y * L * 0.9f), new PointF(e.X + per.X * L * 0.7f - dir.X * L * 0.2f, e.Y + per.Y * L * 0.7f - dir.Y * L * 0.2f), new PointF(e.X - per.X * L * 0.7f - dir.X * L * 0.2f, e.Y - per.Y * L * 0.7f - dir.Y * L * 0.2f) });
                        break;
                    }
                case "check": g.DrawLines(pen, new[] { new PointF(cx - h * 0.78f, cy + h * 0.02f), new PointF(cx - h * 0.22f, cy + h * 0.6f), new PointF(cx + h * 0.82f, cy - h * 0.62f) }); break;
                case "x": g.DrawLine(pen, cx - h * 0.62f, cy - h * 0.62f, cx + h * 0.62f, cy + h * 0.62f); g.DrawLine(pen, cx + h * 0.62f, cy - h * 0.62f, cx - h * 0.62f, cy + h * 0.62f); break;
                case "more": for (int i = -1; i <= 1; i++) g.FillEllipse(br, cx + i * h * 0.72f - h * 0.19f, cy - h * 0.19f, h * 0.38f, h * 0.38f); break;
                case "plus": g.DrawLine(pen, cx - h * 0.8f, cy, cx + h * 0.8f, cy); g.DrawLine(pen, cx, cy - h * 0.8f, cx, cy + h * 0.8f); break;
                case "share":
                    g.DrawLines(pen, new[] { new PointF(cx - h * 0.62f, cy - h * 0.1f), new PointF(cx - h * 0.62f, cy + h * 0.86f), new PointF(cx + h * 0.62f, cy + h * 0.86f), new PointF(cx + h * 0.62f, cy - h * 0.1f) });
                    g.DrawLine(pen, cx, cy + h * 0.3f, cx, cy - h * 0.9f);
                    g.DrawLines(pen, new[] { new PointF(cx - h * 0.36f, cy - h * 0.54f), new PointF(cx, cy - h * 0.9f), new PointF(cx + h * 0.36f, cy - h * 0.54f) }); break;
            }
        }
    }

    // 離屏預覽（--render 用）：不用顯示在螢幕上就能檢查置中與配色
    public Bitmap Preview(float rev, float dk, Color bg, int hotIndex, float note = 1f)
    {
        noteT = Note != null ? note : 0; reveal = rev; if (Note == null) noteExtra = 0; dark = dk; hover = rev > 0; hot = hotIndex >= 0 ? Buttons[hotIndex] : null; Layout2();
        foreach (var b in Buttons) b.H = b == hot ? 1 : 0;
        var bmp = new Bitmap(Width + 20, Height + 20);
        using (var g = Graphics.FromImage(bmp))
        {
            g.Clear(bg); g.TranslateTransform(10, 10); g.SmoothingMode = SmoothingMode.AntiAlias;
            Theme.Fill(g, new RectangleF(pillX + M, up + M, pillW - 2 * M, ShapeH), Rad, Color.FromArgb(70, dk > 0.5f ? Color.Black : Color.White));
            DrawContent(g);
        }
        return bmp;
    }

    // 宣傳影片（--demo 用）：直接設定動畫狀態，畫出文字圖層
    public void DemoState(float rev, float dk, int hotIndex)
    {
        reveal = rev; dark = dk; hover = rev > 0.5f; hot = hotIndex >= 0 ? Buttons[hotIndex] : null; Layout2();
    }
    public void DrawOverlay(Graphics g) { DrawContent(g); }

    Btn HitBtn(Point p)
    {
        if (Note != null && noteT > 0.9f) foreach (var b in Note.Btns) if (b.R.Contains(p)) return b;
        if (reveal < 0.9f) return null; foreach (var b in Buttons) if (b.R.Contains(p)) return b; return null;
    }

    protected override void OnMouseDown(MouseEventArgs e)
    {
        if (e.Button != MouseButtons.Left) return;
        if (gx != null) { gx.Snap(Left); gy.Snap(Top); } // 滑回途中再抓：停在手上
        down = true; dragging = false; downAt = e.Location;
        pressed = HitBtn(e.Location); Invalidate();
    }
    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        if (down && !dragging && !Settings.Locked && (Math.Abs(e.X - downAt.X) > 3 || Math.Abs(e.Y - downAt.Y) > 3) && HitBtn(downAt) == null) dragging = true;
        if (dragging) { Location = new Point(Cursor.Position.X - downAt.X, Cursor.Position.Y - downAt.Y); return; }
        var h = HitBtn(e.Location);
        if (h != hot) { hot = h; tip.SetToolTip(this, h == null ? "" : h.Tip); if (glass != null) RenderGlass(true); else Invalidate(); } // 直接重畫，hover 不延遲
    }
    protected override void OnMouseUp(MouseEventArgs e)
    {
        if (e.Button != MouseButtons.Left || !down) return;
        down = false; pressed = null; Invalidate();
        if (dragging) { dragging = false; GlideOnScreen(); return; }
        var b = HitBtn(e.Location);
        if (b != null && b == HitBtn(downAt)) b.Do();
    }
    protected override void OnMouseDoubleClick(MouseEventArgs e)
    {
        if (e.Button == MouseButtons.Left && HitBtn(e.Location) == null && DoubleClickAction != null) DoubleClickAction();
    }

    // 拖出螢幕外放開：滑回來，不是一格跳回去
    Ease gx, gy;
    void GlideOnScreen()
    {
        var from = Location; KeepOnScreen(); var to = Location;
        if (from == to || Theme.ReducedMotion) { if (OnMoved != null) OnMoved(); return; }
        Location = from;
        if (gx == null)
        {
            Action move = delegate
            {
                Location = new Point((int)Math.Round(gx.Value), (int)Math.Round(gy.Value));
                if (!gx.Running && !gy.Running && OnMoved != null) OnMoved();
            };
            gx = new Ease(0, 70, move); gy = new Ease(0, 70, move);
        }
        gx.Snap(from.X); gy.Snap(from.Y); gx.To(to.X); gy.To(to.Y);
    }
    public void KeepOnScreen()
    {
        var scr = Screen.FromPoint(new Point(Left + Width / 2, Top + Height / 2)).WorkingArea;
        int y = Math.Max(scr.Top, Math.Min(Top, scr.Bottom - Height));
        if (Settings.Mirror) Location = new Point(Math.Max(scr.Left + MaxWidth, Math.Min(Right, scr.Right)) - Width, y); // 向左展開：左邊要留空間
        else Location = new Point(Math.Max(scr.Left, Math.Min(Left, scr.Right - MaxWidth)), y);
    }
}

// 淺色 Apple 風格：圓角按鈕、圓角輸入框、無標題列的對話框。按鈕用具體動詞（不用「是/否」），取消在左、動作在右
static class Theme
{
    public static readonly Color Bg = Color.FromArgb(242, 242, 247), Card = Color.White, Field = Color.FromArgb(229, 229, 234), Line = Color.FromArgb(226, 226, 230);
    public static readonly Color Text = Color.FromArgb(29, 29, 31), Secondary = Color.FromArgb(110, 110, 115), Tertiary = Color.FromArgb(165, 165, 170);
    public static Color Accent = Color.FromArgb(0, 122, 255);
    public static readonly Color Destructive = Color.FromArgb(255, 59, 48), Running = Color.FromArgb(52, 199, 89), SelBg = Color.FromArgb(222, 235, 255);
    public static readonly Color Control = Color.FromArgb(232, 232, 237);
    public static readonly Color Fun = Color.FromArgb(175, 82, 222); // 娛樂中：膠囊圓點與卡片上的網站名同色，看得出是同一件事
    [DllImport("dwmapi.dll")] static extern int DwmSetWindowAttribute(IntPtr h, int attr, ref int v, int size);
    public static Font UI(float size, FontStyle st = FontStyle.Regular) { return new Font("Microsoft JhengHei UI", size, st); }
    // Windows「顯示動畫」關掉時（設定 > 協助工具 > 視覺效果），動畫一律直接到位
    [DllImport("user32.dll")] static extern bool SystemParametersInfo(uint a, uint p, ref bool v, uint f);
    public static bool ReducedMotion { get { bool on = true; try { SystemParametersInfo(0x1042, 0, ref on, 0); } catch { } return !on; } } // SPI_GETCLIENTAREAANIMATION
    public static void Round(IntPtr h) { int r = 2; DwmSetWindowAttribute(h, 33, ref r, 4); }
    // Win11：淺色標題列 + 圓角
    public static void Apply(Form f)
    {
        f.BackColor = Bg; f.ForeColor = Text; f.Font = UI(10f); f.ShowIcon = false;
        f.HandleCreated += delegate { int on = 0; DwmSetWindowAttribute(f.Handle, 20, ref on, 4); Round(f.Handle); };
    }
    // 版面是以 96 DPI 寫的像素，依系統縮放放大（字型以點為單位會自動放大）
    public static void Fit(Form f) { if (Pill.Dpi != 1f) f.Scale(new SizeF(Pill.Dpi, Pill.Dpi)); }
    // 0 一般、1 主要、2 破壞性（紅底）、3 小標籤、4 圓形圖示鈕、5 破壞性（紅字，工具列用）（icon 為 Pill.DrawIcon 名稱）
    public static RoundBtn Btn(string text, int kind)
    {
        return new RoundBtn { Text = text, Kind = kind, Width = kind == 4 ? 32 : 96, Height = kind == 3 ? 26 : 32, Font = UI(kind == 3 ? 9f : 10f, kind == 1 ? FontStyle.Bold : FontStyle.Regular) };
    }
    public static RoundBtn Icon(string icon, string tip, ToolTip tt) { var b = Btn("", 4); b.Icon = icon; b.AccessibleName = tip; tt.SetToolTip(b, tip); return b; }
    public static int Fit(RoundBtn b) { b.Width = TextRenderer.MeasureText(b.Text, b.Font).Width + 28; return b.Width; } // 寬度跟著文字
    public static GraphicsPath RoundRect(RectangleF r, float rad)
    {
        var p = new GraphicsPath(); float d = Math.Max(1f, Math.Min(rad * 2, Math.Min(r.Width, r.Height)));
        p.AddArc(r.X, r.Y, d, d, 180, 90); p.AddArc(r.Right - d, r.Y, d, d, 270, 90);
        p.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90); p.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
        p.CloseFigure(); return p;
    }
    public static Color Mix(Color a, Color b, float t)
    {
        t = Math.Max(0f, Math.Min(1f, t));
        return Color.FromArgb((int)(a.R + (b.R - a.R) * t), (int)(a.G + (b.G - a.G) * t), (int)(a.B + (b.B - a.B) * t));
    }
    public static void Fill(Graphics g, RectangleF r, float rad, Color c) { using (var p = RoundRect(r, rad)) using (var b = new SolidBrush(c)) g.FillPath(b, p); }
    public const TextFormatFlags Center = TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix | TextFormatFlags.NoPadding;
}

// 指數趨近：起步快、慢慢停（ease-out），隨時可換目標，從畫面上當下的值接著動，不會跳。約 3×tau 到位
class Ease
{
    public float Value, Target; readonly float tau; readonly Action changed;
    readonly System.Windows.Forms.Timer t = new System.Windows.Forms.Timer { Interval = 10 };
    readonly System.Diagnostics.Stopwatch sw = System.Diagnostics.Stopwatch.StartNew(); double last;
    public Ease(float value, float tauMs, Action changed)
    {
        Value = Target = value; tau = tauMs / 1000f; this.changed = changed;
        t.Tick += delegate
        {
            double now = sw.Elapsed.TotalSeconds; float dt = (float)Math.Min(0.05, now - last); last = now;
            Value += (Target - Value) * (1f - (float)Math.Exp(-dt / tau));
            if (Math.Abs(Target - Value) < 0.003f) { Value = Target; t.Stop(); }
            changed();
        };
    }
    public bool Running { get { return t.Enabled; } }
    public void To(float target)
    {
        Target = target;
        if (Theme.ReducedMotion) { t.Stop(); Value = target; changed(); return; }
        if (!t.Enabled) { last = sw.Elapsed.TotalSeconds; t.Start(); }
    }
    public void Snap(float v) { t.Stop(); Value = Target = v; }
    public void Stop() { t.Stop(); t.Dispose(); }
    // 自我測試用：不靠計時器，一次走 dt 秒
    public void Step(float dt) { Value += (Target - Value) * (1f - (float)Math.Exp(-dt / tau)); }
}

class RoundBtn : Button
{
    public int Kind; public string Icon; bool over, down;
    public RoundBtn()
    {
        SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer, true);
        FlatStyle = FlatStyle.Flat; FlatAppearance.BorderSize = 0; Cursor = Cursors.Hand;
    }
    protected override void OnMouseEnter(EventArgs e) { over = true; Invalidate(); base.OnMouseEnter(e); }
    protected override void OnMouseLeave(EventArgs e) { over = down = false; Invalidate(); base.OnMouseLeave(e); }
    protected override void OnMouseDown(MouseEventArgs e) { down = true; Invalidate(); base.OnMouseDown(e); }
    protected override void OnMouseUp(MouseEventArgs e) { down = false; Invalidate(); base.OnMouseUp(e); }
    protected override void OnGotFocus(EventArgs e) { Invalidate(); base.OnGotFocus(e); }
    protected override void OnLostFocus(EventArgs e) { Invalidate(); base.OnLostFocus(e); }
    protected override void OnEnabledChanged(EventArgs e) { Invalidate(); base.OnEnabledChanged(e); }
    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics; g.Clear(Parent != null ? Parent.BackColor : Theme.Bg); g.SmoothingMode = SmoothingMode.AntiAlias;
        var r = new RectangleF(1, 1, Width - 2, Height - 2);
        float rad = Kind == 3 || Kind == 4 ? r.Height / 2 : 8 * Pill.Dpi;
        Color bg = Kind == 1 ? Theme.Accent : Kind == 2 ? Theme.Destructive : Kind == 3 ? Color.White : Theme.Control;
        if (!Enabled) bg = Theme.Mix(bg, Theme.Bg, 0.5f);
        else if (down) bg = Theme.Mix(bg, Color.Black, 0.14f); else if (over) bg = Theme.Mix(bg, Color.Black, 0.06f);
        Theme.Fill(g, r, rad, bg);
        if (Kind == 3) using (var p = Theme.RoundRect(r, rad)) using (var pen = new Pen(Theme.Line)) g.DrawPath(pen, p);
        if (Focused && ShowFocusCues) using (var p = Theme.RoundRect(new RectangleF(1, 1, Width - 2, Height - 2), rad)) using (var pen = new Pen(Color.FromArgb(150, Theme.Accent), 2f)) g.DrawPath(pen, p);
        Color fg = !Enabled ? Theme.Tertiary : Kind == 1 || Kind == 2 ? Color.White : Kind == 5 ? Theme.Destructive : Theme.Text;
        if (Kind == 4) Pill.DrawIcon(g, Icon, Width / 2f, Height / 2f, Height * 0.4f, fg);
        else TextRenderer.DrawText(g, Text, Font, new Rectangle(0, 0, Width, Height), fg, Theme.Center | TextFormatFlags.EndEllipsis);
    }
}

// 圓角輸入框：外框是畫的，裡面放一個無邊框 TextBox；可加提示文字（placeholder）
class RoundField : Panel
{
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern IntPtr SendMessage(IntPtr h, int msg, IntPtr w, string l);
    public TextBox Box = new TextBox { BorderStyle = BorderStyle.None, BackColor = Color.White, ForeColor = Theme.Text };
    public string Placeholder;
    public RoundField()
    {
        DoubleBuffered = true; Controls.Add(Box); Cursor = Cursors.IBeam;
        Box.GotFocus += delegate { Invalidate(); }; Box.LostFocus += delegate { Invalidate(); };
        Box.HandleCreated += delegate { if (Placeholder != null) SendMessage(Box.Handle, 0x1501, (IntPtr)1, Placeholder); }; // EM_SETCUEBANNER
        Click += delegate { Box.Focus(); };
    }
    protected override void OnFontChanged(EventArgs e) { Box.Font = Font; base.OnFontChanged(e); }
    protected override void OnResize(EventArgs e) { int p = (int)(10 * Pill.Dpi); Box.SetBounds(p, (Height - Box.Height) / 2, Width - 2 * p, Box.Height); base.OnResize(e); }
    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics; g.Clear(Parent != null ? Parent.BackColor : Theme.Bg); g.SmoothingMode = SmoothingMode.AntiAlias;
        var r = new RectangleF(1, 1, Width - 2, Height - 2); float rad = 8 * Pill.Dpi;
        Theme.Fill(g, r, rad, Color.White);
        bool f = Box.Focused;
        using (var p = Theme.RoundRect(r, rad)) using (var pen = new Pen(f ? Theme.Accent : Theme.Line, f ? 2f : 1f)) g.DrawPath(pen, p);
    }
}

// 無標題列的圓角視窗（保留系統陰影），拖空白處可移動
class Sheet : Form
{
    [DllImport("user32.dll")] static extern bool SetWindowPos(IntPtr h, IntPtr after, int x, int y, int cx, int cy, uint f);
    [StructLayout(LayoutKind.Sequential)] struct Margins { public int L, R, T, B; }
    [DllImport("dwmapi.dll")] static extern int DwmExtendFrameIntoClientArea(IntPtr h, ref Margins m);
    public Sheet()
    {
        FormBorderStyle = FormBorderStyle.FixedDialog; ControlBox = false; MaximizeBox = false; MinimizeBox = false;
        StartPosition = FormStartPosition.CenterScreen; ShowInTaskbar = false; TopMost = true; Text = "TiMe";
        Theme.Apply(this); BackColor = Color.FromArgb(248, 248, 250);
    }
    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        var m = new Margins { T = 1 }; DwmExtendFrameIntoClientArea(Handle, ref m); // 留住陰影
        SetWindowPos(Handle, IntPtr.Zero, 0, 0, 0, 0, 0x0001 | 0x0002 | 0x0004 | 0x0010 | 0x0020);
    }
    // 出現時淡入（偶爾才開的視窗才值得動）；用鍵盤或按鈕關掉時立刻消失，不拖慢
    public static bool NoFade; // --render 用
    Ease appear; bool vanishing;
    protected virtual void Fade(float v) { Opacity = v; }
    protected override void OnLoad(EventArgs e)
    {
        base.OnLoad(e);
        if (NoFade || Theme.ReducedMotion) return;
        appear = new Ease(0, 45, delegate { Fade(appear.Value); if (vanishing && appear.Value <= 0) Close(); });
        Fade(0); appear.To(1);
    }
    // 收起：沿出現的路徑退回去再關（氣泡逾時用）
    protected void Vanish() { if (appear == null) { Close(); return; } vanishing = true; appear.To(0); }
    protected override void OnFormClosed(FormClosedEventArgs e) { if (appear != null) appear.Stop(); base.OnFormClosed(e); }
    protected override void WndProc(ref Message m)
    {
        if (m.Msg == 0x83 && m.WParam != IntPtr.Zero) { m.Result = IntPtr.Zero; return; } // WM_NCCALCSIZE：整個視窗都是內容
        base.WndProc(ref m);
        if (m.Msg == 0x84 && m.Result == (IntPtr)1) m.Result = (IntPtr)2; // 空白處當標題列拖
    }
    public Label Add(string text, float size, FontStyle st, Color c, int x, int y, int w, int h)
    {
        var l = new Label { Text = text, Font = Theme.UI(size, st), ForeColor = c, Left = x, Top = y, Width = w, Height = h, BackColor = Color.Transparent, UseMnemonic = false };
        Controls.Add(l); return l;
    }
    // 右下角「取消／動作」一組按鈕，回傳底部 y
    public RoundBtn Buttons(string action, int kind, int y, int W, int P, string cancel = null)
    {
        var ok = Theme.Btn(action, kind); var no = Theme.Btn(cancel ?? Lang.T("取消", "Cancel"), 0);
        ok.Width = no.Width = Math.Max(88, Math.Max(TextRenderer.MeasureText(action, ok.Font).Width + 32, 88));
        ok.Top = no.Top = y; ok.Left = W - P - ok.Width; no.Left = ok.Left - no.Width - 10;
        ok.DialogResult = DialogResult.OK; no.DialogResult = DialogResult.Cancel;
        Controls.Add(ok); Controls.Add(no); AcceptButton = ok; CancelButton = no;
        Size = new Size(W, y + 32 + P);
        return no;
    }
}

static class Ask
{
    public static List<string> Recent; // 新計時對話框底下的「最近使用」
    public static SrcDay Tasks;        // 有任務來源時，取代「最近使用」的任務
    public static List<Rec> Recs;      // 所有記錄：找出當天計過時的與最近的任務
    public static SrcTask Picked;      // 使用者點了哪個任務（沒點 = 自己打字）
    public static string PickedCat = ""; // 自己打字時選的標籤（"" = 沒選）
    public static string CancelText;   // 取消鈕另取名字（例：結束時的「略過」）
    public static string RowIcon = "play"; // 任務列開頭的圖示：開始計時用 ▶，歸到任務用 ✓

    static string Key(string id, int step) { return id + "\t" + step; }
    // 「今天」標題，其下依類別（來源順序；不在清單裡的類別排後面）：排在當天的，加上當天計過時的。
    // 接著「最近」標題：前 7 天計過時的，最多 3 個。其他任務用 Search 找。標題的清單是空的，類別 "" 不畫小標
    public static List<KeyValuePair<string, List<SrcTask>>> Groups(SrcDay d, DateTime day, List<Rec> recs)
    {
        var res = new List<KeyValuePair<string, List<SrcTask>>>();
        if (d == null) return res;
        string date = day.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        var timed = new HashSet<string>(); var before = new List<string>();
        var rs = new List<Rec>(recs ?? new List<Rec>()); rs.Sort((a, b) => b.Start.CompareTo(a.Start));
        foreach (var r in rs)
        {
            if (r.TaskId == "") continue;
            string k = Key(r.TaskId, r.Step); var rd = r.Start.Date;
            if (rd == day.Date) timed.Add(k); else if (rd < day.Date && rd >= day.Date.AddDays(-7) && !before.Contains(k)) before.Add(k);
        }
        Predicate<SrcTask> isToday = t => t.Plan == date || t.Id != "" && timed.Contains(Key(t.Id, t.Step));
        var cats = new List<string>(d.Cats);
        foreach (var t in d.Tasks) if (!cats.Contains(t.Cat)) cats.Add(t.Cat);
        foreach (var c in cats)
        {
            var items = d.Tasks.FindAll(t => t.Cat == c && isToday(t));
            if (items.Count > 0) res.Add(new KeyValuePair<string, List<SrcTask>>(c, items));
        }
        if (res.Count > 0) res.Insert(0, new KeyValuePair<string, List<SrcTask>>(day.Date == DateTime.Today ? Lang.T("今天", "Today") : day.ToString(Lang.T("M月d日", "MMM d"), Lang.Culture), new List<SrcTask>()));
        var recent = new List<SrcTask>();
        foreach (var k in before)
        {
            var t = d.Tasks.Find(x => Key(x.Id, x.Step) == k); // 來源已經沒有的＝做完了，不列
            if (t != null && !isToday(t) && recent.Count < 3) recent.Add(t);
        }
        if (recent.Count > 0)
        {
            res.Add(new KeyValuePair<string, List<SrcTask>>(Lang.T("最近", "Recent"), new List<SrcTask>()));
            res.Add(new KeyValuePair<string, List<SrcTask>>("", recent));
        }
        return res;
    }
    // 名稱或類別包含每個字詞的任務；當天與最近的在前，其餘照來源順序
    public static List<SrcTask> Search(SrcDay d, string q, DateTime day, List<Rec> recs)
    {
        var all = new List<SrcTask>(); if (d == null) return all;
        foreach (var g in Groups(d, day, recs)) all.AddRange(g.Value);
        foreach (var t in d.Tasks) if (!all.Contains(t)) all.Add(t);
        var words = q.Split((char[])null, StringSplitOptions.RemoveEmptyEntries);
        return all.FindAll(t => Array.TrueForAll(words, w => (t.Title + " " + t.Cat).IndexOf(w, StringComparison.OrdinalIgnoreCase) >= 0));
    }
    // 回傳使用者輸入（有 input 時）或 "" 表示確認；取消回傳 null。message 在有 input 時當作輸入框提示文字
    public static string Show(string title, string message, string action, int kind, string input)
    {
        TextBox box; Picked = null; PickedCat = "";
        using (var f = Build(title, message, action, kind, input, out box))
        {
            if (f.ShowDialog() != DialogResult.OK) return null;
            return box != null ? box.Text.Trim() : "";
        }
    }
    public static Form Build(string title, string message, string action, int kind, string input, out TextBox box)
    {
        const int W = 360, P = 24;
        var f = new Sheet();
        f.Add(title, 13f, FontStyle.Bold, Theme.Text, P, 22, W - 2 * P, 28);
        int y = 56;
        box = null;
        bool src = input != null && Tasks != null && Tasks.Tasks.Count > 0;
        TaskList list = null;
        if (input == null && message != "") { f.Add(message, 10f, FontStyle.Regular, Theme.Secondary, P, y, W - 2 * P, 42); y += 50; }
        if (input != null)
        {
            var fld = new RoundField { Left = P, Top = y, Width = W - 2 * P, Height = 36, Font = Theme.UI(11f), Placeholder = src ? Lang.T("搜尋或輸入名稱", "Search or enter a name") : message };
            fld.Box.Text = input; box = fld.Box; f.Controls.Add(fld); y += 48;
            if (src)
            {
                // 沒打字時列今天與最近的任務，打字就搜尋全部；太長就捲動
                list = new TaskList(Tasks, DateTime.Today) { Left = P, Top = y, Width = W - 2 * P, BackColor = f.BackColor };
                list.Height = list.FitHeight(170, 250, (int)((W - 2 * P) * Pill.Dpi)); list.Attach(box); f.Controls.Add(list); y += list.Height + 12;
                list.Pick += delegate(SrcTask k) { Picked = k; PickedCat = k.Cat; f.DialogResult = DialogResult.OK; };
                // 重新整理：開啟時背景也會更新一次，拿到就直接換上
                string idle = Lang.T("重新整理", "Refresh");
                var re = Theme.Btn(idle, 3); re.Width = 88; re.Left = W - P - re.Width; re.Top = 23; re.TabStop = false; f.Controls.Add(re); re.BringToFront();
                bool loading = false; var tl = list;
                Action got = delegate { try { f.BeginInvoke(new Action(delegate { tl.Reload(Source.Today); })); } catch { } }; // 視窗剛好關掉
                re.Click += delegate
                {
                    fld.Box.Focus(); if (loading) return;
                    loading = true; re.Text = Lang.T("更新中…", "Updating…");
                    System.Threading.ThreadPool.QueueUserWorkItem(delegate
                    {
                        bool ok = Source.Refresh();
                        try { f.BeginInvoke(new Action(delegate { loading = false; re.Text = ok ? Lang.T("已更新", "Updated") : Lang.T("再試一次", "Try Again"); })); } catch { }
                    });
                };
                f.HandleCreated += delegate { Source.Refreshed -= got; Source.Refreshed += got; }; f.Disposed += delegate { Source.Refreshed -= got; };
                // 標籤：打的名稱歸到哪一類，也會留在那一類底下（當天）；再點一次取消
                var cats = new List<string>(Tasks.Cats); foreach (var k in Tasks.Tasks) if (k.Cat != "" && !cats.Contains(k.Cat)) cats.Add(k.Cat);
                if (cats.Count > 0) { f.Add(Lang.T("標籤", "Tag"), 9f, FontStyle.Regular, Theme.Secondary, P, y, 200, 18); y += 22; }
                var chips = new List<RoundBtn>(); int x = P;
                foreach (var c in cats)
                {
                    var chip = Theme.Btn(c, 3); chip.Width = Math.Min(W - 2 * P, TextRenderer.MeasureText(c, chip.Font).Width + 26);
                    if (x > P && x + chip.Width > W - P) { x = P; y += 34; }
                    chip.Left = x; chip.Top = y; x += chip.Width + 8;
                    var cat = c; chips.Add(chip);
                    chip.Click += delegate { list.Select(-1); PickedCat = PickedCat == cat ? "" : cat; foreach (var o in chips) { o.Kind = o.Text == PickedCat ? 1 : 3; o.Invalidate(); } };
                    f.Controls.Add(chip);
                }
                if (cats.Count > 0) y += 38;
            }
            if (input == "" && !src && Recent != null && Recent.Count > 0)
            {
                f.Add(Lang.T("最近使用", "Recent"), 9f, FontStyle.Regular, Theme.Secondary, P, y, 200, 18); y += 22;
                int x = P; var bx0 = box;
                foreach (var n in Recent)
                {
                    var chip = Theme.Btn(n, 3);
                    chip.Width = Math.Min(150, TextRenderer.MeasureText(n, chip.Font).Width + 26);
                    if (x + chip.Width > W - P) break;
                    chip.Left = x; chip.Top = y; x += chip.Width + 8;
                    var name = n; chip.Click += delegate { bx0.Text = name; bx0.Focus(); bx0.SelectAll(); };
                    f.Controls.Add(chip);
                }
                y += 38;
            }
        }
        var no = f.Buttons(action, kind, y + 6, W, P, CancelText);
        var bx = box; f.Shown += delegate { f.Activate(); if (bx != null) bx.Focus(); else no.Focus(); }; // 破壞性動作預設焦點在「取消」
        // 用上下鍵選了任務再按 Enter（或主按鈕）＝選那個任務
        if (list != null) ((RoundBtn)f.AcceptButton).Click += delegate { list.PickSelected(); };
        Theme.Fit(f); if (list != null) list.Fill("");
        return f;
    }
}

// 任務清單：沒有搜尋字時列當天與最近，有字時列符合的全部任務。在 Theme.Fit 之後才 Fill（列的尺寸是實際像素）
class TaskList : Panel
{
    SrcDay src; string query = ""; readonly DateTime day; readonly List<TaskRow> rows = new List<TaskRow>(); int sel = -1;
    public event Action<SrcTask> Pick;          // 「無」回傳 null
    public bool AllowNone, SelectFirst;         // 第一列放「無」；搜尋時自動選第一個結果
    public Predicate<SrcTask> Current;          // 有給時只在目前的任務前打勾，其他列不放圖示（null ＝「無」）
    public TaskList(SrcDay src, DateTime day) { this.src = src; this.day = day; AutoScroll = true; }
    // 未縮放的高度：剛好放得下就好；還有別的任務可搜尋時至少留 min 給結果
    // width 是實際像素：名稱會換行，列高跟著寬度變
    public int FitHeight(int min, int max, int width)
    {
        int h = AllowNone ? 36 : 0, shown = 0;
        foreach (var g in Ask.Groups(src, day, Ask.Recs))
        {
            h += g.Value.Count == 0 ? 24 : g.Key != "" ? 22 : 0; shown += g.Value.Count;
            foreach (var t in g.Value) h += (int)Math.Ceiling(TaskRow.Measure(t.Title, g.Key == "" ? Note(t) : "", width) / Pill.Dpi) + 2;
        }
        return Math.Min(max, shown < src.Tasks.Count ? Math.Max(min, h) : h);
    }
    public void Attach(TextBox q)
    {
        q.TextChanged += delegate { Fill(q.Text); };
        q.KeyDown += delegate(object s, KeyEventArgs e)
        {
            if (e.KeyCode != Keys.Down && e.KeyCode != Keys.Up) return;
            Select(Math.Max(e.KeyCode == Keys.Up ? -1 : 0, Math.Min(rows.Count - 1, sel + (e.KeyCode == Keys.Down ? 1 : -1)))); e.Handled = true;
        };
    }
    public void Select(int i)
    {
        if (i >= rows.Count) i = -1;
        if (sel >= 0) rows[sel].Sel = false;
        sel = i; if (sel < 0) return;
        rows[sel].Sel = true;
        if (sel == 0) AutoScrollPosition = Point.Empty; else ScrollControlIntoView(rows[sel]); // 第一列連標題一起露出來
    }
    public bool PickSelected() { if (sel < 0) return false; Pick(rows[sel].Task); return true; }
    // 來源更新了：內容有變才重畫，鍵盤選到的任務留著
    public void Reload(SrcDay d)
    {
        Func<SrcDay, string> sig = x => string.Join("\n", x.Tasks.ConvertAll(k => k.Id + "\t" + k.Step + "\t" + k.Title + "\t" + k.Cat + "\t" + k.Plan).ToArray());
        if (d == null || sig(d) == sig(src)) { if (d != null) src = d; return; }
        var was = sel >= 0 ? rows[sel].Task : null; src = d; Fill(query);
        if (was != null) Select(rows.FindIndex(r => r.Task != null && r.Task.Id == was.Id && r.Task.Step == was.Step && r.Task.Title == was.Title));
    }
    public void Fill(string query)
    {
        this.query = query;
        float d = Pill.Dpi; string q = query.Trim(); Func<int, int> px = v => (int)(v * d);
        SuspendLayout(); sel = -1; rows.Clear(); AutoScrollPosition = Point.Empty;
        while (Controls.Count > 0) Controls[0].Dispose();
        var groups = q == "" ? Ask.Groups(src, day, Ask.Recs) : new List<KeyValuePair<string, List<SrcTask>>>();
        if (q != "")
        {
            var hit = Ask.Search(src, q, day, Ask.Recs);
            if (hit.Count > 50) hit.RemoveRange(50, hit.Count - 50); // shortcut: 最多畫 50 列，多打幾個字就會縮小；真的不夠時改自繪清單
            if (hit.Count > 0) groups.Add(new KeyValuePair<string, List<SrcTask>>("", hit));
        }
        bool plain = q != "";
        Action<SrcTask, string, string> row = delegate(SrcTask t, string text, string note)
        {
            var r = new TaskRow(text) { Task = t, Note = note, Icon = Current == null ? Ask.RowIcon : Current(t) ? "check" : "", Left = 0 };
            r.Click += delegate { Pick(t); };
            rows.Add(r); Controls.Add(r);
        };
        if (AllowNone && q == "") row(null, Lang.T("無", "None"), "");
        foreach (var g in groups)
        {
            if (g.Value.Count == 0) { Controls.Add(new Label { Text = g.Key, Font = Theme.UI(9f), ForeColor = Theme.Tertiary, BackColor = Color.Transparent, UseMnemonic = false, Left = 0, Height = px(22) }); plain = true; continue; }
            if (g.Key != "") { Controls.Add(new CatLabel(g.Key, Pill.CatColor(g.Key)) { Left = 0, Height = px(20) }); }
            // 沒有類別小標的列（最近、搜尋結果）在名稱下方寫類別與日期
            foreach (var t in g.Value) row(t, t.Title, plain && g.Key == "" ? Note(t) : "");
        }
        if (rows.Count == 0) Controls.Add(new Label { Text = q != "" ? Lang.T("沒有結果", "No Results") : Lang.T("今天沒有任務", "No Tasks Today"), Font = Theme.UI(10f), ForeColor = Theme.Secondary, BackColor = Color.Transparent, TextAlign = ContentAlignment.MiddleCenter, Height = Height });
        if (Place(Width) > Height) Place(Width - SystemInformation.VerticalScrollBarWidth - px(8)); // 只有會捲動時才預留捲軸寬度
        ResumeLayout(); if (q != "" && SelectFirst && rows.Count > 0) Select(0);
    }
    // 由上往下排；任務列的高度跟著寬度換行。回傳總高度
    int Place(int w)
    {
        int y = 0;
        foreach (Control c in Controls)
        {
            var r = c as TaskRow; int h = r != null ? TaskRow.Measure(r.Text, r.Note, w) : c.Height;
            c.SetBounds(0, y, w, h); y += h + (int)(2 * Pill.Dpi);
        }
        return y;
    }
    string Note(SrcTask t)
    {
        DateTime p; bool dated = DateTime.TryParseExact(t.Plan, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out p) && p != day.Date;
        string s = dated ? p.ToString(Lang.T("M月d日", "MMM d"), Lang.Culture) : "";
        return t.Cat != "" && s != "" ? t.Cat + Lang.T("・", " · ") + s : t.Cat + s;
    }
}

// 任務清單裡的類別小標與任務列
class CatLabel : Control
{
    string text; Color dot;
    public CatLabel(string text, Color dot) { this.text = text; this.dot = dot; SetStyle(ControlStyles.SupportsTransparentBackColor, true); BackColor = Color.Transparent; }
    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics; g.SmoothingMode = SmoothingMode.AntiAlias; float d = Pill.Dpi;
        using (var br = new SolidBrush(dot)) g.FillEllipse(br, 2 * d, Height / 2f - 4 * d, 8 * d, 8 * d);
        using (var f = Theme.UI(9f)) TextRenderer.DrawText(g, text, f, new Rectangle((int)(16 * d), 0, Width - (int)(16 * d), Height), Theme.Secondary, TextFormatFlags.VerticalCenter | TextFormatFlags.Left | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine);
    }
}
class TaskRow : Control
{
    bool over, sel; public string Icon = "play", Note = ""; public SrcTask Task;
    public bool Sel { set { sel = value; Invalidate(); } } // 鍵盤選到的列
    public TaskRow(string text) { Text = text; AccessibleName = text; AccessibleRole = AccessibleRole.ListItem; Cursor = Cursors.Hand; DoubleBuffered = true; }
    // 名稱完整顯示，放不下就換行；類別與日期在下一行
    const TextFormatFlags Wrap = TextFormatFlags.WordBreak | TextFormatFlags.TextBoxControl | TextFormatFlags.NoPrefix;
    static int TextW(int width) { return Math.Max(1, width - (int)(34 * Pill.Dpi) - (int)(8 * Pill.Dpi)); }
    static int TitleH(string text, int width) { using (var f = Theme.UI(10.5f)) return TextRenderer.MeasureText(text == "" ? " " : text, f, new Size(TextW(width), int.MaxValue), Wrap).Height; }
    static int NoteH(string note) { if (note == "") return 0; using (var f = Theme.UI(9f)) return TextRenderer.MeasureText(note, f).Height; }
    public static int Measure(string text, string note, int width) { return Math.Max((int)(34 * Pill.Dpi), TitleH(text, width) + NoteH(note) + (int)(12 * Pill.Dpi)); }
    protected override void OnMouseEnter(EventArgs e) { over = true; Invalidate(); base.OnMouseEnter(e); }
    protected override void OnMouseLeave(EventArgs e) { over = false; Invalidate(); base.OnMouseLeave(e); }
    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics; g.Clear(Parent != null ? Parent.BackColor : Theme.Bg); g.SmoothingMode = SmoothingMode.AntiAlias; float d = Pill.Dpi;
        // 無外框、淡色底、開頭一個強調色的 ▶：和白底外框的輸入框不一樣，看得出按下去就開始
        Theme.Fill(g, new RectangleF(0, 1, Width, Height - 2), 8 * d, sel ? Theme.Accent : Theme.Mix(Theme.Accent, Color.White, over ? 0.80f : 0.90f));
        int x = (int)(34 * d), w = TextW(Width), th = TitleH(Text, Width), nh = NoteH(Note), top = (Height - th - nh) / 2;
        using (var f = Theme.UI(10.5f))
        {
            Pill.DrawIcon(g, Icon, 18 * d, top + TextRenderer.MeasureText("A", f).Height / 2f, 11 * d, sel ? Color.White : Theme.Accent); // 對齊名稱第一行
            TextRenderer.DrawText(g, Text, f, new Rectangle(x, top, w, th), sel ? Color.White : Theme.Text, Wrap);
        }
        if (Note != "") using (var f = Theme.UI(9f)) TextRenderer.DrawText(g, Note, f, new Rectangle(x, top + th, w, nh), sel ? Color.White : Theme.Secondary, TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine);
    }
}

// 編輯或加入一筆記錄：Apple 式分組卡片。名稱、任務一組；日期、開始、結束一組，值放在右側灰色膠囊裡
static class EditRec
{
    public static bool Show(Rec r, bool isNew, List<string> names)
    {
        Func<bool> commit;
        using (var f = Build(r, isNew, names, out commit)) return f.ShowDialog() == DialogResult.OK && commit();
    }
    // 白底圓角卡片，列之間畫內縮細線
    class Card : Panel
    {
        public List<int> Seps = new List<int>();
        public Card() { DoubleBuffered = true; BackColor = Theme.Bg; }
        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics; g.SmoothingMode = SmoothingMode.AntiAlias; float d = Pill.Dpi;
            Theme.Fill(g, new RectangleF(0, 0, Width - 1, Height - 1), 10 * d, Color.White);
            using (var p = new Pen(Theme.Line)) foreach (int y in Seps) g.DrawLine(p, 16 * d, y * d, Width, y * d);
        }
    }
    static Label RowLabel(string text, int y)
    {
        return new Label { Text = text, Left = 16, Top = y + 1, Width = 110, Height = 42, Font = Theme.UI(10.5f), ForeColor = Theme.Text, BackColor = Color.White, TextAlign = ContentAlignment.MiddleLeft, UseMnemonic = false };
    }
    public static Form Build(Rec r, bool isNew, List<string> names, out Func<bool> commit)
    {
        const int W = 380, P = 20, RH = 44;
        var f = new Sheet(); f.BackColor = Theme.Bg;
        f.Add(isNew ? Lang.T("加入記錄", "Add Entry") : Lang.T("編輯記錄", "Edit Entry"), 13f, FontStyle.Bold, Theme.Text, P, 20, W - 2 * P, 28);
        int y = 60, cw = W - 2 * P;

        // 第一組：名稱、任務
        var src = Source.Today; // 背景更新會換掉它，這個視窗用同一份
        bool hasTask = src != null && src.Tasks.Count > 0 || r.TaskId != "";
        var c1 = new Card { Left = P, Top = y, Width = cw, Height = hasTask ? 2 * RH : RH };
        var name = new TextBox { BorderStyle = BorderStyle.None, BackColor = Color.White, ForeColor = Theme.Text, Font = Theme.UI(10.5f), Left = 16, Width = cw - 32, Text = r.Name };
        name.Top = (RH - name.PreferredHeight) / 2;
        name.AutoCompleteMode = AutoCompleteMode.SuggestAppend; name.AutoCompleteSource = AutoCompleteSource.CustomSource;
        name.AutoCompleteCustomSource.AddRange(names.ToArray());
        name.HandleCreated += delegate { RoundFieldCue(name, Lang.T("名稱", "Name")); };
        c1.Controls.Add(name);
        var right = new List<Chip>(); Action<Chip> place = delegate(Chip c) { c.Fit(); c.Left = c.Parent.Width - (int)(12 * Pill.Dpi) - c.Width; };
        string tid = r.TaskId, tcat = r.Cat; int tstep = r.Step;
        if (hasTask)
        {
            c1.Seps.Add(RH);
            c1.Controls.Add(RowLabel(Lang.T("任務", "Task"), RH));
            string cur = tid == "" ? Lang.T("無", "None") : r.Name;
            if (tid != "" && src != null) foreach (var t in src.Tasks) if (t.Id == tid && t.Step == tstep) cur = t.Title;
            var chip = new Chip { Text = cur, Dot = tid == "" ? Color.Empty : Pill.CatColor(tcat), Menu = true, Top = RH + 7, Height = 30 };
            chip.MaxW = cw - 130; right.Add(chip);
            chip.Click += delegate
            {
                float d = Pill.Dpi; int w = (int)(300 * d), pad = (int)(8 * d);
                var dd = new ToolStripDropDown { Padding = Padding.Empty, DropShadowEnabled = true, BackColor = Color.White };
                var qf = new RoundField { Placeholder = Lang.T("搜尋", "Search"), Font = Theme.UI(10.5f), Width = w, Height = (int)(32 * d), BackColor = Color.White };
                var list = new TaskList(src ?? new SrcDay(), r.Start.Date) { AllowNone = true, SelectFirst = true, Width = w, BackColor = Color.White };
                list.Current = t => t == null ? tid == "" : tid != "" && t.Id == tid && t.Step == tstep;
                list.Height = (int)(list.FitHeight(180, 280, w) * d); list.Fill(""); list.Attach(qf.Box);
                qf.Box.KeyDown += delegate(object o, KeyEventArgs k) { if (k.KeyCode == Keys.Enter) { k.SuppressKeyPress = true; list.PickSelected(); } };
                list.Pick += delegate(SrcTask t)
                {
                    if (t == null) { if (name.Text == chip.Text) name.Text = ""; tid = ""; tcat = ""; tstep = -1; chip.Text = Lang.T("無", "None"); chip.Dot = Color.Empty; }
                    else
                    {
                        if (name.Text.Trim() == "" || name.Text == chip.Text) name.Text = t.Title;
                        tid = t.Id; tcat = t.Cat; tstep = t.Step; chip.Text = t.Title; chip.Dot = Pill.CatColor(t.Cat);
                    }
                    place(chip); dd.Close();
                };
                dd.Items.Add(new ToolStripControlHost(qf) { Margin = new Padding(pad), Padding = Padding.Empty, AutoSize = false, Size = qf.Size });
                dd.Items.Add(new ToolStripControlHost(list) { Margin = new Padding(pad, 0, pad, pad), Padding = Padding.Empty, AutoSize = false, Size = list.Size });
                dd.HandleCreated += delegate { Theme.Round(dd.Handle); };
                dd.Opened += delegate { qf.Box.Focus(); }; dd.Closed += delegate { f.BeginInvoke(new Action(dd.Dispose)); };
                dd.Show(chip, new Point(chip.Width - w - 2 * pad, chip.Height + 4));
            };
            c1.Controls.Add(chip);
        }
        f.Controls.Add(c1); y += c1.Height + 20;

        // 第二組：日期、開始、結束
        var c2 = new Card { Left = P, Top = y, Width = cw, Height = 3 * RH }; c2.Seps.Add(RH); c2.Seps.Add(2 * RH);
        c2.Controls.Add(RowLabel(Lang.T("日期", "Date"), 0));
        c2.Controls.Add(RowLabel(Lang.T("開始", "Starts"), RH));
        c2.Controls.Add(RowLabel(Lang.T("結束", "Ends"), 2 * RH));
        var day = new Chip { Kind = 1, Value = r.Start.Date, Top = 7, Height = 30 };
        var s = new Chip { Kind = 2, Value = r.Start, Top = RH + 7, Height = 30 };
        var e = new Chip { Kind = 2, Value = r.End, Top = 2 * RH + 7, Height = 30 };
        foreach (var c in new[] { day, s, e }) { right.Add(c); c2.Controls.Add(c); }
        f.Controls.Add(c2); y += c2.Height + 10;

        var len = f.Add("", 9.5f, FontStyle.Regular, Theme.Secondary, P + 16, y, cw - 16, 20);
        bool changed = isNew;
        Func<DateTime> st = delegate { return day.Value.Date + new TimeSpan(s.Value.Hour, s.Value.Minute, 0); };
        Func<DateTime> en = delegate { var t = day.Value.Date + new TimeSpan(e.Value.Hour, e.Value.Minute, 0); return t <= st() ? t.AddDays(1) : t; }; // 跨午夜
        Action upd = delegate
        {
            long sec = changed ? (long)(en() - st()).TotalSeconds : r.Seconds;
            len.Text = Lang.T("總計 ", "Total ") + Timer2.Hm(sec) + (!changed && r.Seconds < (long)(r.End - r.Start).TotalSeconds - 59 ? Lang.T("・不含暫停時間", " · excludes pauses") : "") + (en().Date != st().Date ? Lang.T("・結束於隔天", " · ends next day") : "");
        };
        EventHandler ch = delegate { changed = true; upd(); place(day); };
        day.Changed += ch; s.Changed += ch; e.Changed += ch;
        upd(); y += 36;
        f.Buttons(isNew ? Lang.T("加入", "Add") : Lang.T("儲存", "Save"), 1, y, W, P);
        f.Shown += delegate { f.Activate(); name.Focus(); };
        Theme.Fit(f); foreach (var c in right) place(c);
        commit = delegate
        {
            r.Name = name.Text.Trim().Replace("\t", " ");
            r.TaskId = tid; r.Cat = tcat; r.Step = tstep;
            if (changed) { r.Start = st(); r.End = en(); r.Seconds = (long)(r.End - r.Start).TotalSeconds; }
            return true;
        };
        return f;
    }
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern IntPtr SendMessage(IntPtr h, int msg, IntPtr w, string l);
    static void RoundFieldCue(TextBox b, string cue) { SendMessage(b.Handle, 0x1501, (IntPtr)1, cue); } // EM_SETCUEBANNER
}

// 右側灰色膠囊：Kind 0 文字選單、1 日期（點開月曆）、2 時間（點時或分，上下鍵、滾輪或直接打數字）
class Chip : Control
{
    public int Kind; DateTime val; public DateTime Value { get { return val; } set { val = value; Invalidate(); } } public Color Dot = Color.Empty; public bool Menu; public int MaxW = 400;
    public event EventHandler Changed;
    int part = -1; string typed = ""; bool over;
    public Chip() { DoubleBuffered = true; Cursor = Cursors.Hand; Font = Theme.UI(10.5f); SetStyle(ControlStyles.Selectable, true); TabStop = true; BackColor = Color.White; }
    public override string Text { get { return Kind == 1 ? Value.ToString(Lang.T("yyyy年M月d日", "MMM d, yyyy"), Lang.Culture) : Kind == 2 ? Value.ToString("HH:mm") : base.Text; } set { base.Text = value; Invalidate(); } }
    public void Fit()
    {
        float d = Pill.Dpi; int w = TextRenderer.MeasureText(Text, Font, new Size(9999, 99), TextFormatFlags.NoPadding).Width + (int)(24 * d);
        if (Dot != Color.Empty) w += (int)(14 * d);
        if (Menu) w += (int)(16 * d);
        Width = Math.Min(w, (int)(MaxW * d)); Invalidate();
    }
    void Set(DateTime v) { Value = v; Invalidate(); if (Changed != null) Changed(this, EventArgs.Empty); }
    void Step(int dir)
    {
        if (Kind == 1) Set(Value.AddDays(dir));
        else if (Kind == 2) Set(part == 0 ? Value.AddHours(dir) : Value.Date.Add(new TimeSpan(Value.Hour, (Value.Minute + dir + 60) % 60, 0)));
    }
    protected override bool IsInputKey(Keys k) { return k == Keys.Up || k == Keys.Down || k == Keys.Left || k == Keys.Right || base.IsInputKey(k); }
    protected override void OnGotFocus(EventArgs e) { if (Kind == 2 && part < 0) part = 0; typed = ""; Invalidate(); base.OnGotFocus(e); }
    protected override void OnLostFocus(EventArgs e) { part = -1; typed = ""; Invalidate(); base.OnLostFocus(e); }
    protected override void OnMouseEnter(EventArgs e) { over = true; Invalidate(); base.OnMouseEnter(e); }
    protected override void OnMouseLeave(EventArgs e) { over = false; Invalidate(); base.OnMouseLeave(e); }
    protected override void OnMouseDown(MouseEventArgs e)
    {
        Focus();
        if (Kind == 2) { part = e.X < Width / 2 ? 0 : 1; typed = ""; Invalidate(); }
        else if (Kind == 1) ShowCal();
        base.OnMouseDown(e);
    }
    protected override void OnMouseWheel(MouseEventArgs e) { if (Kind == 2) part = e.X < Width / 2 ? 0 : 1; if (Kind != 0) Step(e.Delta > 0 ? 1 : -1); base.OnMouseWheel(e); }
    protected override void OnKeyDown(KeyEventArgs e)
    {
        if (Kind != 0 && (e.KeyCode == Keys.Up || e.KeyCode == Keys.Down)) { Step(e.KeyCode == Keys.Up ? 1 : -1); e.Handled = true; }
        else if (Kind == 2 && (e.KeyCode == Keys.Left || e.KeyCode == Keys.Right)) { part = e.KeyCode == Keys.Left ? 0 : 1; typed = ""; Invalidate(); e.Handled = true; }
        else if (Kind == 1 && (e.KeyCode == Keys.Space || e.KeyCode == Keys.F4)) { ShowCal(); e.Handled = true; }
        else if (Kind == 0 && e.KeyCode == Keys.Space) { OnClick(EventArgs.Empty); e.Handled = true; }
        base.OnKeyDown(e);
    }
    protected override void OnKeyPress(KeyPressEventArgs e)
    {
        if (Kind != 2 || !char.IsDigit(e.KeyChar)) return;
        typed += e.KeyChar; int v = int.Parse(typed), max = part == 0 ? 23 : 59;
        if (v > max) { typed = e.KeyChar.ToString(); v = int.Parse(typed); }
        Set(Value.Date.Add(part == 0 ? new TimeSpan(v, Value.Minute, 0) : new TimeSpan(Value.Hour, v, 0)));
        if (typed.Length == 2 || v * 10 > max) { typed = ""; if (part == 0) part = 1; Invalidate(); }
        e.Handled = true;
    }
    void ShowCal()
    {
        var cal = new MonthCalendar { MaxSelectionCount = 1, SelectionStart = Value, ShowToday = false, ShowTodayCircle = false };
        var dd = new ToolStripDropDown { Padding = Padding.Empty };
        dd.Items.Add(new ToolStripControlHost(cal) { Margin = Padding.Empty, Padding = Padding.Empty });
        cal.DateSelected += delegate { Set(cal.SelectionStart.Date); dd.Close(); };
        dd.HandleCreated += delegate { Theme.Round(dd.Handle); };
        dd.Closed += delegate { dd.BeginInvoke(new Action(dd.Dispose)); };
        dd.Show(this, new Point(Width - dd.PreferredSize.Width, Height + 4));
    }
    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics; g.Clear(BackColor); g.SmoothingMode = SmoothingMode.AntiAlias; float d = Pill.Dpi;
        var r = new RectangleF(0, 0, Width - 1, Height - 1);
        Theme.Fill(g, r, 7 * d, over || (Focused && Kind != 2) ? Theme.Mix(Theme.Field, Color.Black, 0.05f) : Theme.Field);
        var tf = TextFormatFlags.VerticalCenter | TextFormatFlags.Left | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine | TextFormatFlags.NoPadding;
        if (Kind == 2)
        {
            string hh = Value.ToString("HH"), mm = Value.ToString("mm");
            int wh = TextRenderer.MeasureText(hh, Font, new Size(999, 99), TextFormatFlags.NoPadding).Width, wc = TextRenderer.MeasureText(":", Font, new Size(999, 99), TextFormatFlags.NoPadding).Width;
            int x = (int)(12 * d);
            for (int i = 0; i < 2; i++)
            {
                string s = i == 0 ? hh : mm; var cell = new Rectangle(x, 0, wh, Height);
                bool sel = Focused && part == i;
                if (sel) Theme.Fill(g, new RectangleF(x - 3 * d, 5 * d, wh + 6 * d, Height - 10 * d), 4 * d, Theme.Accent);
                TextRenderer.DrawText(g, s, Font, cell, sel ? Color.White : Theme.Text, tf);
                x += wh; if (i == 0) { int k = (int)(4 * d); x -= k; TextRenderer.DrawText(g, ":", Font, new Rectangle(x, 0, wc, Height), Theme.Text, tf); x += wc - k; } // 冒號貼近數字
            }
            return;
        }
        int left = (int)(12 * d);
        if (Dot != Color.Empty) { using (var br = new SolidBrush(Dot)) g.FillEllipse(br, left, Height / 2f - 4 * d, 8 * d, 8 * d); left += (int)(14 * d); }
        int right = Menu ? (int)(26 * d) : (int)(12 * d);
        TextRenderer.DrawText(g, Text, Font, new Rectangle(left, 0, Width - left - right, Height), Theme.Text, tf);
        if (Menu) // 上下兩個小箭頭：macOS 彈出式選單
            using (var p = new Pen(Theme.Secondary, 1.5f * d)) { float cx = Width - 15 * d, cy = Height / 2f;
                g.DrawLines(p, new[] { new PointF(cx - 3.5f * d, cy - 2 * d), new PointF(cx, cy - 5.5f * d), new PointF(cx + 3.5f * d, cy - 2 * d) });
                g.DrawLines(p, new[] { new PointF(cx - 3.5f * d, cy + 2 * d), new PointF(cx, cy + 5.5f * d), new PointF(cx + 3.5f * d, cy + 2 * d) }); }
    }
}

// 選單：圓角、內縮的藍色選取、內距加大
class MenuColors : ProfessionalColorTable
{
    public override Color ToolStripDropDownBackground { get { return Color.FromArgb(250, 250, 252); } }
    public override Color ImageMarginGradientBegin { get { return ToolStripDropDownBackground; } }
    public override Color ImageMarginGradientMiddle { get { return ToolStripDropDownBackground; } }
    public override Color ImageMarginGradientEnd { get { return ToolStripDropDownBackground; } }
    public override Color MenuBorder { get { return Theme.Line; } }
}
class MenuLook : ToolStripProfessionalRenderer
{
    public MenuLook() : base(new MenuColors()) { RoundedEdges = false; }
    public static void Style(ToolStripDropDownMenu m)
    {
        m.Renderer = new MenuLook(); m.Font = Theme.UI(10f); m.BackColor = Color.FromArgb(250, 250, 252); m.ForeColor = Theme.Text;
        m.Padding = new Padding(6, 6, 6, 6); m.ShowImageMargin = false;
        m.HandleCreated += delegate { Theme.Round(m.Handle); };
        foreach (ToolStripItem i in m.Items)
        {
            var mi = i as ToolStripMenuItem; if (mi == null) continue;
            mi.Padding = new Padding(0, 4, 8, 4);
            if (mi.HasDropDownItems) Style((ToolStripDropDownMenu)mi.DropDown);
        }
    }
    protected override void OnRenderToolStripBorder(ToolStripRenderEventArgs e) { } // 圓角邊框由系統畫
    protected override void OnRenderImageMargin(ToolStripRenderEventArgs e) { }
    protected override void OnRenderMenuItemBackground(ToolStripItemRenderEventArgs e)
    {
        if (!e.Item.Selected || !e.Item.Enabled) return;
        e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
        Theme.Fill(e.Graphics, new RectangleF(0, 0, e.Item.Width, e.Item.Height), 6 * Pill.Dpi, Theme.Accent); // Padding 已讓項目內縮
    }
    protected override void OnRenderItemText(ToolStripItemTextRenderEventArgs e)
    {
        Color c = !e.Item.Enabled ? Theme.Secondary : e.Item.Selected ? Color.White : Theme.Text;
        TextRenderer.DrawText(e.Graphics, e.Text, e.TextFont, e.TextRectangle, c, e.TextFormat);
    }
    protected override void OnRenderItemCheck(ToolStripItemImageRenderEventArgs e)
    {
        var r = e.ImageRectangle;
        Pill.DrawIcon(e.Graphics, "check", r.X + r.Width / 2f, r.Y + r.Height / 2f, 10 * Pill.Dpi, e.Item.Selected ? Color.White : Theme.Accent);
    }
    protected override void OnRenderArrow(ToolStripArrowRenderEventArgs e) { e.ArrowColor = e.Item.Selected ? Color.White : Theme.Secondary; base.OnRenderArrow(e); }
    protected override void OnRenderSeparator(ToolStripSeparatorRenderEventArgs e)
    {
        int y = e.Item.Height / 2; float d = Pill.Dpi;
        using (var p = new Pen(Theme.Line)) e.Graphics.DrawLine(p, 8 * d, y, e.Item.Width - 8 * d, y);
    }
}

// 分段控制（今天／本週／本月／全部）
class Seg : Control
{
    string[] items; int index; public event EventHandler Changed;
    Ease pos; // 白底滑塊的位置（以段為單位，可在兩段之間）
    public int Index { get { return index; } set { index = value; pos.Snap(value); Invalidate(); } }
    public Seg(string[] items)
    {
        this.items = items; Cursor = Cursors.Hand; Font = Theme.UI(10f);
        pos = new Ease(0, 55, Invalidate);
        Disposed += delegate { pos.Stop(); };
        SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
    }
    protected override void OnMouseDown(MouseEventArgs e)
    {
        var ed = Edges(); int i = items.Length - 1;
        for (int k = 0; k < items.Length; k++) if (e.X < ed[k + 1]) { i = k; break; }
        if (i != index) { index = i; pos.To(i); Invalidate(); if (Changed != null) Changed(this, EventArgs.Empty); }
    }
    // 各段邊界：平均分；若有標籤（粗體）放不下，改依文字寬度加相同留白，繪製與點擊共用
    float[] Edges()
    {
        int n = items.Length; float d = Pill.Dpi, total = Width - 4f, eq = total / n, need = 0; var m = new float[n]; var ed = new float[n + 1];
        using (var f = Theme.UI(Font.SizeInPoints, FontStyle.Bold))
            for (int i = 0; i < n; i++) { m[i] = TextRenderer.MeasureText(items[i], f, new Size(int.MaxValue, 100), TextFormatFlags.NoPadding).Width; need += m[i]; if (m[i] + 24 * d > eq) eq = -1; }
        ed[0] = 2;
        if (eq > 0) { for (int i = 0; i < n; i++) ed[i + 1] = 2 + (i + 1) * total / n; return ed; }
        float pad = Math.Max(0f, (total - need) / n);
        for (int i = 0; i < n; i++) ed[i + 1] = ed[i] + m[i] + pad;
        ed[n] = 2 + total; return ed;
    }
    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics; g.Clear(Parent.BackColor); g.SmoothingMode = SmoothingMode.AntiAlias;
        float d = Pill.Dpi; var ed = Edges();
        Theme.Fill(g, new RectangleF(0, 0, Width, Height), 9 * d, Color.FromArgb(227, 227, 232));
        float pv = Math.Max(0f, Math.Min(items.Length - 1, pos.Value)); int i0 = (int)Math.Floor(pv), i1 = Math.Min(items.Length - 1, i0 + 1); float fr = pv - i0;
        float sl = ed[i0] + (ed[i1] - ed[i0]) * fr, sr = ed[i0 + 1] + (ed[i1 + 1] - ed[i0 + 1]) * fr;
        var sel = new RectangleF(sl, 2, sr - sl, Height - 4);
        Theme.Fill(g, new RectangleF(sel.X, sel.Y + 1, sel.Width, sel.Height), 7 * d, Color.FromArgb(20, 0, 0, 0)); // 陰影
        Theme.Fill(g, sel, 7 * d, Color.White);
        for (int i = 0; i < items.Length; i++)
        {
            if (i > 0 && i != index && i != index + 1) // 未選取的區段之間的細分隔線
                using (var p = new Pen(Color.FromArgb(205, 205, 210))) g.DrawLine(p, ed[i], Height * 0.3f, ed[i], Height * 0.7f);
            using (var f = Theme.UI(Font.SizeInPoints, i == index ? FontStyle.Bold : FontStyle.Regular))
                TextRenderer.DrawText(g, items[i], f, Rectangle.Round(new RectangleF(ed[i], 0, ed[i + 1] - ed[i], Height)), Theme.Text, Theme.Center);
        }
    }
}

class RecordsForm : Form
{
    public List<Rec> Recs; Action save; Action<string> again; Func<Rec> running;
    Seg seg; RecList list; Panel host, bar; RoundBtn selBtn, barAll, barRename, barDel; Label barText;
    public bool Selecting;
    public RecList List { get { return list; } }
    ToolTip tips = new ToolTip();
    System.Windows.Forms.Timer live = new System.Windows.Forms.Timer { Interval = 20000 };

    public RecordsForm(List<Rec> recs, Action save, Action<string> again, Func<Rec> running)
    {
        Recs = recs; this.save = save; this.again = again; this.running = running;
        Text = Lang.T("記錄", "Records"); Size = new Size(520, 640); MinimumSize = new Size(440, 420); StartPosition = FormStartPosition.CenterScreen;
        Theme.Apply(this); KeyPreview = true;

        // 頂部：大標題 + 工具列（選取、加入、輸出），下面是分段控制
        var top = new Panel { Dock = DockStyle.Top, Height = 104 };
        var title = new Label { Text = Lang.T("記錄", "Records"), Font = Theme.UI(20f, FontStyle.Bold), Left = 18, Top = 12, Height = 40, AutoSize = false, Width = 160, TextAlign = ContentAlignment.MiddleLeft };
        selBtn = Theme.Btn(Lang.T("選取", "Select"), 0); Theme.Fit(selBtn); selBtn.Top = 16;
        var add = Theme.Icon("plus", Lang.T("加入記錄", "Add Entry"), tips); add.Top = 16;
        var exp = Theme.Icon("share", Lang.T("輸出…", "Export…"), tips); exp.Top = 16;
        selBtn.Click += delegate { SetSelecting(!Selecting); };
        add.Click += delegate { AddNew(); }; exp.Click += delegate { Export(); };
        seg = new Seg(new[] { Lang.T("今天", "Today"), Lang.T("本週", "This Week"), Lang.T("本月", "This Month"), Lang.T("全部", "All") }) { Left = 20, Top = 62, Height = 32, Index = 1 };
        seg.Changed += delegate { list.Rebuild(); host.AutoScrollPosition = Point.Empty; SelectionChanged(); };
        top.Controls.Add(title); top.Controls.Add(selBtn); top.Controls.Add(add); top.Controls.Add(exp); top.Controls.Add(seg);
        top.Resize += delegate
        {
            int m = (int)(20 * Pill.Dpi), gap = (int)(8 * Pill.Dpi);
            exp.Left = top.ClientSize.Width - m - exp.Width; add.Left = exp.Left - gap - add.Width; selBtn.Left = add.Left - gap - selBtn.Width;
            seg.Width = top.ClientSize.Width - 2 * m;
        };

        // 底部：選取時出現的動作列
        bar = new Panel { Dock = DockStyle.Bottom, Height = 56, BackColor = Color.FromArgb(250, 250, 252), Visible = false };
        bar.Paint += delegate(object s, PaintEventArgs e) { using (var p = new Pen(Theme.Line)) e.Graphics.DrawLine(p, 0, 0, bar.Width, 0); };
        barText = new Label { Left = 20, Top = 12, Height = 32, Width = 200, TextAlign = ContentAlignment.MiddleLeft, ForeColor = Theme.Secondary, UseMnemonic = false };
        barAll = Theme.Btn(Lang.T("全選", "Select All"), 0); barRename = Theme.Btn(Lang.T("重新命名…", "Rename…"), 0); barDel = Theme.Btn(Lang.T("刪除", "Delete"), 5); // 工具列裡只用紅字；紅底留給確認框
        Theme.Fit(barAll); Theme.Fit(barRename); Theme.Fit(barDel);
        barAll.Top = barRename.Top = barDel.Top = 12;
        barAll.Click += delegate { list.SelectAll(!list.AllSelected); SelectionChanged(); };
        barRename.Click += delegate { RenameMany(new List<Rec>(list.Sel)); };
        barDel.Click += delegate { DeleteMany(new List<Rec>(list.Sel)); };
        bar.Controls.Add(barText); bar.Controls.Add(barAll); bar.Controls.Add(barRename); bar.Controls.Add(barDel);
        bar.Resize += delegate
        {
            int m = (int)(20 * Pill.Dpi), gap = (int)(8 * Pill.Dpi);
            barDel.Left = bar.ClientSize.Width - m - barDel.Width; barRename.Left = barDel.Left - gap - barRename.Width; barAll.Left = barRename.Left - gap - barAll.Width;
            barText.Width = Math.Max(10, barAll.Left - barText.Left - gap);
        };

        host = new Panel { Dock = DockStyle.Fill, AutoScroll = true };
        list = new RecList(this);
        host.Controls.Add(list);
        host.Resize += delegate { list.Width = host.Width - SystemInformation.VerticalScrollBarWidth; }; // 預留捲軸寬，才不會出現橫向捲軸
        Controls.Add(host); Controls.Add(bar); Controls.Add(top);
        Theme.Fit(this);
        list.Width = host.Width - SystemInformation.VerticalScrollBarWidth; list.Rebuild();
        live.Tick += delegate { if (running() != null) list.Rebuild(); }; live.Start();
        FormClosed += delegate { live.Dispose(); };
    }
    protected override void OnKeyDown(KeyEventArgs e)
    {
        if (e.KeyCode == Keys.Delete && list.Sel.Count > 0) DeleteMany(new List<Rec>(list.Sel));
        else if (e.KeyCode == Keys.A && e.Control) { list.SelectAll(true); SelectionChanged(); }
        else if (e.KeyCode == Keys.Escape) { if (Selecting) SetSelecting(false); else { list.Sel.Clear(); list.Invalidate(); SelectionChanged(); } }
        base.OnKeyDown(e);
    }
    public void SetSelecting(bool on)
    {
        Selecting = on; selBtn.Text = on ? Lang.T("完成", "Done") : Lang.T("選取", "Select"); Theme.Fit(selBtn); selBtn.Parent.PerformLayout();
        if (!on) list.Sel.Clear();
        var top = selBtn.Parent; top.Width += 1; top.Width -= 1; // 觸發重新排列
        list.Rebuild(); SelectionChanged();
    }
    public void SelectionChanged()
    {
        int n = list.Sel.Count; long s = 0; foreach (var r in list.Sel) s += r.Seconds;
        bar.Visible = Selecting || n > 1;
        barText.Text = n == 0 ? Lang.T("選取項目", "Select Items") : Lang.T("已選取 ", "") + n + Lang.T(" 項・", " selected · ") + Timer2.Hm(s);
        barRename.Enabled = barDel.Enabled = n > 0;
        barAll.Text = list.AllSelected && n > 0 ? Lang.T("取消全選", "Deselect All") : Lang.T("全選", "Select All"); Theme.Fit(barAll); bar.Width += 1; bar.Width -= 1;
    }

    public void Reload() { list.Rebuild(); SelectionChanged(); }
    public Rec Live; // 正在計的這段（列表中顯示但不能改）
    public List<Rec> Filtered()
    {
        var today = DateTime.Today; int r = seg.Index;
        DateTime from = r == 0 ? today : r == 1 ? today.AddDays(-(((int)today.DayOfWeek + 6) % 7)) : r == 2 ? new DateTime(today.Year, today.Month, 1) : DateTime.MinValue;
        var res = new List<Rec>();
        foreach (var x in Recs) if (x.Start >= from) res.Add(x);
        Live = running(); if (Live != null && Live.Start >= from) res.Add(Live);
        res.Sort(delegate(Rec a, Rec b) { return b.Start.CompareTo(a.Start); }); // 新的在上
        return res;
    }
    public List<string> Names()
    {
        var seen = new HashSet<string>(); var res = new List<string>();
        for (int i = Recs.Count - 1; i >= 0; i--) { var n = Recs[i].Name; if (n != "" && seen.Add(n)) res.Add(n); }
        return res;
    }
    public bool TimerRunning { get { return running() != null; } }
    static string Quote(Rec r) { return r.Name != "" ? Lang.T("「", "“") + r.Name + Lang.T("」", "”") : Lang.T("這筆記錄", "this entry"); }

    public void Edit(Rec r) { if (r == Live) return; if (EditRec.Show(r, false, Names())) { save(); Reload(); } }
    public void Again(Rec r) { if (TimerRunning) return; again(r.Name); Reload(); }
    public void DeleteMany(List<Rec> rs)
    {
        rs.Remove(Live); if (rs.Count == 0) return;
        string title = rs.Count == 1 ? Lang.T("要刪除", "Delete ") + Quote(rs[0]) + Lang.T("嗎？", "?") : Lang.T("要刪除 ", "Delete ") + rs.Count + Lang.T(" 個項目嗎？", " items?");
        if (Ask.Show(title, Lang.T("此動作無法還原。", "This can't be undone."), Lang.T("刪除", "Delete"), 2, null) == null) return;
        foreach (var r in rs) Recs.Remove(r);
        list.Sel.Clear(); save(); Reload();
    }
    public void RenameMany(List<Rec> rs)
    {
        rs.Remove(Live); if (rs.Count == 0) return;
        Ask.Recent = null; Ask.Tasks = null;
        string n = Ask.Show(rs.Count == 1 ? Lang.T("重新命名", "Rename") : Lang.T("重新命名 ", "Rename ") + rs.Count + Lang.T(" 個項目", " items"), Lang.T("未命名", "Untitled"), Lang.T("重新命名", "Rename"), 1, rs[0].Name);
        if (n == null) return;
        foreach (var r in rs) r.Name = n.Replace("\t", " ");
        save(); Reload();
    }
    void AddNew()
    {
        var end = DateTime.Now; end = end.AddSeconds(-end.Second).AddMilliseconds(-end.Millisecond);
        var r = new Rec { Start = end.AddHours(-1), End = end, Seconds = 3600 };
        if (!EditRec.Show(r, true, Names())) return;
        Recs.Add(r); save(); Reload();
        Source.Report(r); if (Source.Enabled) System.Threading.ThreadPool.QueueUserWorkItem(delegate { Source.Flush(); }); // 補的記錄也送到任務來源
    }
    void Export()
    {
        var rows = list.Sel.Count > 1 ? new List<Rec>(list.Sel) : Filtered(); // 有多選就只輸出選取的
        rows.Remove(Live); rows.Sort(delegate(Rec a, Rec b) { return a.Start.CompareTo(b.Start); });
        using (var d = new SaveFileDialog { Filter = Lang.T("CSV（可用 Excel 開啟）|*.csv", "CSV (opens in Excel)|*.csv"), FileName = Lang.T("TiMe 記錄 ", "TiMe Records ") + DateTime.Today.ToString("yyyy-MM-dd") + ".csv", InitialDirectory = Environment.GetFolderPath(Environment.SpecialFolder.Desktop) })
        {
            if (d.ShowDialog(this) != DialogResult.OK) return;
            var sb = new StringBuilder(Lang.T("日期,名稱,開始,結束,時間,分鐘\r\n", "Date,Name,Start,End,Time,Minutes\r\n"));
            foreach (var r in rows)
                sb.Append(r.Start.ToString("yyyy-MM-dd")).Append(",\"").Append(r.Name.Replace("\"", "\"\"")).Append("\",")
                  .Append(r.Start.ToString("HH:mm")).Append(',').Append(r.End.ToString("HH:mm")).Append(',')
                  .Append(Timer2.Hm(r.Seconds)).Append(',').Append(r.Seconds / 60).Append("\r\n");
            try
            {
                File.WriteAllText(d.FileName, sb.ToString(), new UTF8Encoding(true)); // 有 BOM，Excel 才不會亂碼
                System.Diagnostics.Process.Start("explorer.exe", "/select,\"" + d.FileName + "\"");
            }
            catch (Exception ex) { Ask.Show(Lang.T("無法輸出", "Couldn't export"), ex.Message, Lang.T("好", "OK"), 1, null); }
        }
    }
    // 摘要卡片的小標寫出實際的日期範圍，不重複分段上已經寫的「本週」
    public string RangeName
    {
        get
        {
            var t = DateTime.Today; var c = Lang.Culture; string md = Lang.T("M月d日", "MMM d");
            if (seg.Index == 0) return t.ToString(Lang.T("M月d日 dddd", "dddd, MMM d"), c);
            if (seg.Index == 1) { var a = t.AddDays(-(((int)t.DayOfWeek + 6) % 7)); return a.ToString(md, c) + " – " + a.AddDays(6).ToString(md, c); }
            if (seg.Index == 2) return t.ToString(Lang.T("yyyy年M月", "MMMM yyyy"), c);
            return Lang.T("所有時間", "All Time");
        }
    }
}

// 記錄清單：總計卡片（含各名稱分佈），再依日期分組的圓角卡片。支援多選
class RecList : Control
{
    RecordsForm owner;
    class Item { public int Kind; public Rec R; public string Title, Right; public int Y, H; public bool Last; public List<KeyValuePair<string, long>> Names; public long Total; public int Count; }
    // Kind: 0 總計卡片、1 日期標題、2 日期卡片底、3 一筆記錄、4 空白提示
    List<Item> items = new List<Item>();
    List<Rec> rows = new List<Rec>();
    Item hot; Rec anchor;
    public HashSet<Rec> Sel = new HashSet<Rec>();
    ContextMenuStrip ctx = new ContextMenuStrip { ShowCheckMargin = false };
    ToolStripMenuItem miEdit, miAgain, miRename, miDel;
    int P(float v) { return (int)Math.Round(v * Pill.Dpi); }

    public RecList(RecordsForm owner)
    {
        this.owner = owner; BackColor = Theme.Bg;
        SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw | ControlStyles.Selectable, true);
        miEdit = new ToolStripMenuItem(Lang.T("編輯…", "Edit…"), null, delegate { foreach (var r in Sel) { owner.Edit(r); break; } });
        miAgain = new ToolStripMenuItem(Lang.T("再次計時", "Start Again"), null, delegate { foreach (var r in Sel) { owner.Again(r); break; } });
        miRename = new ToolStripMenuItem(Lang.T("重新命名…", "Rename…"), null, delegate { owner.RenameMany(new List<Rec>(Sel)); });
        miDel = new ToolStripMenuItem(Lang.T("刪除", "Delete"), null, delegate { owner.DeleteMany(new List<Rec>(Sel)); });
        ctx.Items.AddRange(new ToolStripItem[] { miEdit, miAgain, miRename, new ToolStripSeparator(), miDel });
        MenuLook.Style(ctx);
    }
    int Selectable { get { int n = 0; foreach (var r in rows) if (r != owner.Live) n++; return n; } }
    public bool AllSelected { get { return Sel.Count > 0 && Sel.Count == Selectable; } }
    public void SelectAll(bool on) { Sel.Clear(); if (on) foreach (var r in rows) if (r != owner.Live) Sel.Add(r); Invalidate(); }

    Dictionary<string, string> catOf = new Dictionary<string, string>(); // 名稱 → 類別：長條用類別色
    public void Rebuild()
    {
        items.Clear();
        rows = owner.Filtered();
        Sel.RemoveWhere(delegate(Rec r) { return !rows.Contains(r) || r == owner.Live; });
        int y = P(4);
        long total = 0; var by = new Dictionary<string, long>();
        catOf.Clear();
        foreach (var r in rows) { total += r.Seconds; var n = r.Name == "" ? Lang.T("未命名", "Untitled") : r.Name; long v; by.TryGetValue(n, out v); by[n] = v + r.Seconds; if (r.Cat != "" && !catOf.ContainsKey(n)) catOf[n] = r.Cat; }
        var names = new List<KeyValuePair<string, long>>(by); names.Sort(delegate(KeyValuePair<string, long> a, KeyValuePair<string, long> b) { return b.Value.CompareTo(a.Value); });
        if (names.Count > 5) names.RemoveRange(5, names.Count - 5);
        if (names.Count == 1) names.Clear(); // 只有一種就不必比較
        var sum = new Item { Kind = 0, Y = y, H = P(86 + (names.Count > 0 ? 6 + 26 * names.Count : 0)), Names = names, Total = total, Count = rows.Count, Title = owner.RangeName };
        items.Add(sum); y += sum.H + P(16);
        if (rows.Count == 0) { items.Add(new Item { Kind = 4, Y = y, H = P(80) }); y += P(80); }
        int i = 0;
        while (i < rows.Count)
        {
            var day = rows[i].Start.Date; int j = i; long dt = 0;
            while (j < rows.Count && rows[j].Start.Date == day) { dt += rows[j].Seconds; j++; }
            items.Add(new Item { Kind = 1, Y = y, H = P(30), Title = DayName(day), Right = Timer2.Hm(dt) }); y += P(30);
            items.Add(new Item { Kind = 2, Y = y, H = (j - i) * P(54) });
            for (int k = i; k < j; k++) { items.Add(new Item { Kind = 3, R = rows[k], Y = y, H = P(54), Last = k == j - 1 }); y += P(54); }
            y += P(16); i = j;
        }
        Height = y + P(12);
        Invalidate();
    }
    static string DayName(DateTime d)
    {
        if (d == DateTime.Today) return Lang.T("今天", "Today");
        if (d == DateTime.Today.AddDays(-1)) return Lang.T("昨天", "Yesterday");
        return d.ToString(d.Year == DateTime.Today.Year ? Lang.T("M月d日 dddd", "dddd, MMM d") : Lang.T("yyyy年M月d日 dddd", "dddd, MMM d, yyyy"), Lang.Culture);
    }

    Item Hit(Point p) { foreach (var it in items) if (it.Kind == 3 && p.Y >= it.Y && p.Y < it.Y + it.H && p.X >= P(20) && p.X < Width - P(20)) return it; return null; }
    protected override void OnMouseMove(MouseEventArgs e) { var h = Hit(e.Location); if (h != hot) { hot = h; Cursor = h != null ? Cursors.Hand : Cursors.Default; Invalidate(); } }
    protected override void OnMouseLeave(EventArgs e) { hot = null; Invalidate(); }
    protected override void OnMouseDown(MouseEventArgs e)
    {
        Focus();
        var h = Hit(e.Location); var mods = ModifierKeys;
        Rec r = h != null ? h.R : null; bool live = r != null && r == owner.Live;
        if (e.Button == MouseButtons.Right)
        {
            if (r == null) return;
            if (!Sel.Contains(r)) { Sel.Clear(); if (!live) Sel.Add(r); anchor = r; }
            int n = Sel.Count; bool one = n == 1;
            miEdit.Visible = miAgain.Visible = one || live; miEdit.Enabled = !live; miAgain.Enabled = !owner.TimerRunning;
            if (live) { miAgain.Visible = false; }
            miRename.Text = one ? Lang.T("重新命名…", "Rename…") : Lang.T("重新命名 ", "Rename ") + n + Lang.T(" 個項目…", " items…"); miRename.Visible = n > 0;
            miDel.Text = one ? Lang.T("刪除", "Delete") : Lang.T("刪除 ", "Delete ") + n + Lang.T(" 個項目", " items"); miDel.Visible = n > 0;
            Invalidate(); owner.SelectionChanged();
            if (live && n == 0) return; // 進行中的那段沒有可做的事
            ctx.Show(this, e.Location); return;
        }
        if (r == null) { if (!owner.Selecting && mods == Keys.None) Sel.Clear(); }
        else if (live) { }
        else if ((mods & Keys.Shift) != 0 && anchor != null && rows.Contains(anchor))
        {
            int a = rows.IndexOf(anchor), b = rows.IndexOf(r);
            if ((mods & Keys.Control) == 0) Sel.Clear();
            for (int k = Math.Min(a, b); k <= Math.Max(a, b); k++) if (rows[k] != owner.Live) Sel.Add(rows[k]);
        }
        else if (owner.Selecting || (mods & Keys.Control) != 0) { if (!Sel.Remove(r)) Sel.Add(r); anchor = r; }
        else { Sel.Clear(); Sel.Add(r); anchor = r; }
        Invalidate(); owner.SelectionChanged();
    }
    protected override void OnMouseDoubleClick(MouseEventArgs e) { var h = Hit(e.Location); if (h != null && e.Button == MouseButtons.Left && !owner.Selecting && ModifierKeys == Keys.None) owner.Edit(h.R); }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics; g.Clear(BackColor); g.SmoothingMode = SmoothingMode.AntiAlias;
        int L = P(20), R = Width - P(20); float rad = P(12);
        var clip = e.ClipRectangle;
        var TF = TextFormatFlags.SingleLine | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix | TextFormatFlags.NoPadding;
        using (var fTitle = Theme.UI(10f)) using (var fBig = Theme.UI(24f, FontStyle.Bold)) using (var fName = Theme.UI(10.5f)) using (var fSmall = Theme.UI(9f)) using (var fDur = Theme.UI(11f, FontStyle.Bold)) using (var fHead = Theme.UI(9.5f, FontStyle.Bold))
        foreach (var it in items)
        {
            if (it.Y > clip.Bottom || it.Y + it.H < clip.Top) continue;
            if (it.Kind == 0)
            {
                Theme.Fill(g, new RectangleF(L, it.Y, R - L, it.H), rad, Theme.Card);
                int pad = P(16);
                TextRenderer.DrawText(g, it.Title, fTitle, new Rectangle(L + pad, it.Y + P(12), P(200), P(20)), Theme.Secondary, TF);
                TextRenderer.DrawText(g, it.Count + Lang.T(" 個項目", " items"), fTitle, new Rectangle(R - pad - P(120), it.Y + P(12), P(120), P(20)), Theme.Secondary, TF | TextFormatFlags.Right);
                TextRenderer.DrawText(g, Timer2.Hm(it.Total), fBig, new Rectangle(L + pad, it.Y + P(34), P(260), P(42)), Theme.Text, TF);
                long max = 1; foreach (var n in it.Names) max = Math.Max(max, n.Value);
                int ny = it.Y + P(88), nameW = (R - L) * 36 / 100, barX = L + pad + nameW, barW = R - pad - P(58) - barX;
                foreach (var n in it.Names)
                {
                    TextRenderer.DrawText(g, n.Key, fSmall, new Rectangle(L + pad, ny, nameW - P(10), P(22)), n.Key == Lang.T("未命名", "Untitled") ? Theme.Secondary : Theme.Text, TF);
                    Theme.Fill(g, new RectangleF(barX, ny + P(8), barW, P(6)), P(3), Theme.Field);
                    string cat; bool untitled = n.Key == Lang.T("未命名", "Untitled");
                    Color bc = untitled ? Theme.Tertiary : catOf.TryGetValue(n.Key, out cat) ? Pill.CatColor(cat) : Theme.Accent;
                    Theme.Fill(g, new RectangleF(barX, ny + P(8), Math.Max(P(6), barW * n.Value / (float)max), P(6)), P(3), bc);
                    TextRenderer.DrawText(g, Timer2.Hm(n.Value), fSmall, new Rectangle(R - pad - P(50), ny, P(50), P(22)), Theme.Secondary, TF | TextFormatFlags.Right);
                    ny += P(26);
                }
            }
            else if (it.Kind == 1)
            {
                TextRenderer.DrawText(g, it.Title, fHead, new Rectangle(L + P(16), it.Y, P(260), it.H), Theme.Secondary, TF);
                TextRenderer.DrawText(g, it.Right, fHead, new Rectangle(R - P(16) - P(120), it.Y, P(120), it.H), Theme.Secondary, TF | TextFormatFlags.Right);
            }
            else if (it.Kind == 2) Theme.Fill(g, new RectangleF(L, it.Y, R - L, it.H), rad, Theme.Card);
            else if (it.Kind == 3)
            {
                var r = it.R; bool live = r == owner.Live, sel = Sel.Contains(r);
                var row = new RectangleF(L + P(4), it.Y + P(3), R - L - P(8), it.H - P(6));
                if (sel) Theme.Fill(g, row, P(9), Theme.SelBg);
                else if (it == hot && !live) Theme.Fill(g, row, P(9), Color.FromArgb(245, 245, 248));
                int x = L + P(16), cy = it.Y + it.H / 2;
                if (owner.Selecting) // 選取圈
                {
                    float rr = P(10);
                    if (live) { }
                    else if (sel) { using (var b = new SolidBrush(Theme.Accent)) g.FillEllipse(b, x, cy - rr, 2 * rr, 2 * rr); Pill.DrawIcon(g, "check", x + rr, cy, P(10), Color.White); }
                    else using (var p = new Pen(Theme.Tertiary, 1.5f * Pill.Dpi)) g.DrawEllipse(p, x, cy - rr, 2 * rr, 2 * rr);
                    x += P(32);
                }
                int tx = x;
                if (live) { using (var b = new SolidBrush(Theme.Running)) g.FillEllipse(b, x, it.Y + P(16), P(8), P(8)); tx += P(14); }
                TextRenderer.DrawText(g, r.Name != "" ? r.Name : Lang.T("未命名", "Untitled"), fName, new Rectangle(tx, it.Y + P(8), R - P(100) - tx, P(22)), r.Name != "" ? Theme.Text : Theme.Secondary, TF);
                string span = r.Start.ToString("HH:mm") + " – " + (live ? Lang.T("進行中", "now") : r.End.ToString("HH:mm") + (r.End.Date != r.Start.Date ? Lang.T("（隔天）", " (+1 day)") : ""));
                TextRenderer.DrawText(g, span, fSmall, new Rectangle(x, it.Y + P(30), R - P(100) - x, P(18)), Theme.Secondary, TF);
                TextRenderer.DrawText(g, Timer2.Hm(r.Seconds), fDur, new Rectangle(R - P(16) - P(80), it.Y, P(80), it.H), live ? Theme.Running : Theme.Text, TF | TextFormatFlags.Right);
                if (!it.Last) using (var p = new Pen(Theme.Line)) g.DrawLine(p, x, it.Y + it.H - 1, R, it.Y + it.H - 1);
            }
            else if (it.Kind == 4)
            {
                TextRenderer.DrawText(g, Lang.T("沒有記錄", "No Records"), fName, new Rectangle(L, it.Y + P(10), R - L, P(24)), Theme.Secondary, Theme.Center);
                TextRenderer.DrawText(g, Lang.T("完成一段計時後，記錄就會顯示在這裡。", "Finish a timer and it shows up here."), fSmall, new Rectangle(L, it.Y + P(36), R - L, P(20)), Theme.Tertiary, Theme.Center);
            }
        }
    }
}

class App : ApplicationContext
{
    Pill pill = new Pill();
    NotifyIcon tray = new NotifyIcon();
    Timer2 t = new Timer2();
    List<Rec> recs;
    System.Windows.Forms.Timer tick = new System.Windows.Forms.Timer(), hoverTick = new System.Windows.Forms.Timer();
    RecordsForm recForm;
    ToolStripMenuItem miAuto, miToday, miSync;
    ContextMenuStrip menu;
    int ticks;
    System.Windows.Forms.Timer srcTick = new System.Windows.Forms.Timer();
    public const string ShowEventName = "TiMe_show_panel", SnapEventName = "TiMe_snap";
    // 除錯截圖：只寫一張圖到 SnapPath，不改任何狀態
    void SaveSnap()
    {
        try { using (var b = pill.Visible ? pill.Snap() : null) { if (b != null) b.Save(SnapPath); else File.WriteAllText(SnapPath + ".txt", "hidden"); } }
        catch (Exception ex) { File.WriteAllText(SnapPath + ".txt", ex.ToString()); }
    }
    public static string SnapPath { get { return Path.Combine(Store.Dir, "snap.png"); } }

    // Segoe Fluent Icons 字碼
    const string GPlay = "play", GPause = "pause", GReset = "reset", GSave = "check", GCancel = "x", GMore = "more"; // Pill.DrawIcon 的向量圖示

    public App(bool fromUser)
    {
        recs = Store.Load(); Ask.Recs = recs;
        Store.LoadState(t); DateTime alive = Store.StateTime();
        held = new Timer2(); Store.LoadState(held, "held.tsv"); if (!held.Active) held = null;
        // 重開時還在娛樂段：引擎已不記得，就在上次存檔那刻結束它，被暫停的工作放回來、維持暫停
        if (t.Active && t.Kind == "fun") { EndFun(Store.StateTime(), false); SaveHeld(); Store.SaveState(t); }

        BuildMenu();

        tray.Icon = MakeIcon(); tray.Text = "TiMe"; tray.Visible = true;
        tray.MouseClick += delegate(object s, MouseEventArgs e) { if (e.Button == MouseButtons.Left) Reveal(); };
        // 啟動 15 秒後檢查（不跟開機搶資源），之後每 6 小時一次
        Updater.Restart = delegate { Relaunch = true; Quit(); };
        updTick.Interval = 15000; updTick.Tick += delegate
        {
            updTick.Interval = 6 * 3600 * 1000; Updater.CleanOld();
            if (Settings.Update != 2 && Updater.Ready == null) Updater.Check(delegate(string v, bool ok) { if (v != null) pill.BeginInvoke(new Action(delegate {
                if (Settings.Update == 1) Notify(4000, Lang.T("TiMe 已更新到 ", "TiMe updated to ") + v, Lang.T("下次開啟時生效。", "It takes effect next time TiMe opens."), ToolTipIcon.None); })); });
        }; updTick.Start();
        pill.DoubleClickAction = delegate { if (Settings.DoubleClick == 1) ShowRecords(); else if (Settings.DoubleClick == 0) { if (!t.Active) StartNew(); else TogglePause(); } };
        pill.OnMoved = SaveSettings;
        pill.OnZoomed = SaveSettings;
        pill.OnHotKey = delegate { if (pill.Visible) { userHidden = true; SyncVisible(); } else Reveal(); };

        if (!LoadSettings()) PlaceDefault();
        pill.Show(); pill.KeepOnScreen();
        tick.Interval = 1000; tick.Tick += delegate { Update(); }; tick.Start();
        hoverTick.Interval = 120; hoverTick.Tick += delegate { CheckHover(); }; hoverTick.Start();
        pill.MouseMove += delegate { if (!pill.Hover) CheckHover(); }; // 一進來就展開，不等下一次輪詢
        SystemEvents.DisplaySettingsChanged += delegate { pill.KeepOnScreen(); };
        srcTick.Interval = 600000; srcTick.Tick += delegate { RefreshSource(); }; srcTick.Start(); // 每 10 分鐘更新今天的任務
        RefreshSource();
        Engine = new NudgeEngine(MakeCfg());
        // 沒收到關機通知（斷電、當機）但電腦重開過：結束在最後一次存檔。否則從那時接著看，隔太久就問
        if (t.Active && !t.Paused && DateTime.Now.AddMilliseconds(-(double)GetTickCount64()) > alive) { Finish(t, alive); Store.SaveState(t); }
        else if (t.Active && !t.Paused) Engine.Since(alive);
        watchTick.Interval = 5000; watchTick.Tick += delegate
        {
            try
            {
                ncfg.EventList = Source.Today != null ? Source.Today.Events : new List<SrcEvent>(); Engine.Hold = CardHeld();
                Run(Engine.Tick(Watch.Take(), View()));
                if (t.Active && (t.Kind == "fun" || ++beat % 12 == 0)) SaveAlive(); // 讓重開時 StateTime 反映最後一次還在計時（工作每分鐘一次就夠）
                if (Settings.Update == 0 && Updater.Ready != null && CanRestart()) Updater.Restart();
            }
            catch (Exception ex) { NudgeLog(ex); } // 這一拍跳過，不跳錯誤視窗
        }; watchTick.Start();
        Update();

        // 再點一次 exe：讓膠囊閃一下、展開，告訴使用者「我在這」
        var ev = new EventWaitHandle(false, EventResetMode.AutoReset, ShowEventName);
        var th = new Thread(delegate() { while (ev.WaitOne()) pill.BeginInvoke(new Action(Reveal)); });
        th.IsBackground = true; th.Start();
        // 除錯截圖（TiMe.exe --snap）：只寫一張圖，不改任何狀態
        var sev = new EventWaitHandle(false, EventResetMode.AutoReset, SnapEventName);
        pill.OnSnapKey = SaveSnap; pill.OnShutdown = EndForShutdown;
        var sth = new Thread(delegate() { while (sev.WaitOne()) pill.BeginInvoke(new Action(SaveSnap)); });
        sth.IsBackground = true; sth.Start();
        if (fromUser) Reveal();
    }

    void BuildMenu()
    {
        var old = menu; menu = new ContextMenuStrip { ShowImageMargin = false, ShowCheckMargin = true };
        miToday = new ToolStripMenuItem { Enabled = false }; // 選單頂端直接顯示今日總計
        menu.Items.Add(miToday); menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add(Lang.T("記錄…", "Records…"), null, delegate { ShowRecords(); });
        miSync = new ToolStripMenuItem(Lang.T("重新整理任務", "Refresh Tasks"), null, delegate
        {
            System.Threading.ThreadPool.QueueUserWorkItem(delegate
            {
                bool ok = Source.Refresh(); Source.Flush();
                pill.BeginInvoke(new Action(delegate { Notify(2500, ok ? Lang.T("任務已更新", "Tasks Updated") : Lang.T("無法更新任務", "Couldn't Update Tasks"), ok ? Lang.T("共 ", "") + Source.Today.Tasks.Count + Lang.T(" 個任務", " tasks") : Lang.T("請檢查網路連線與任務來源設定。", "Check your connection and task source settings."), ToolTipIcon.None); }));
            });
        });
        menu.Items.Add(miSync);
        menu.Items.Add(Lang.T("設定…", "Settings…"), null, delegate { ShowSettings(); });
        menu.Items.Add(new ToolStripMenuItem(Lang.T("隱藏", "Hide"), null, delegate { userHidden = true; SyncVisible(); }) { ShortcutKeyDisplayString = "Ctrl+Alt+T" });
        menu.Items.Add(new ToolStripMenuItem(Lang.T("除錯截圖", "Debug Snapshot"), null, delegate { pill.BeginInvoke(new Action(SaveSnap)); })); // 選單收起後才截
        var miSize = new ToolStripMenuItem(Lang.T("大小", "Size"));
        foreach (var z in new[] { new { N = Lang.T("小", "Small"), V = 0.8f }, new { N = Lang.T("中", "Medium"), V = 1f }, new { N = Lang.T("大", "Large"), V = 1.4f }, new { N = Lang.T("特大", "Extra Large"), V = 2f } })
        {
            var item = new ToolStripMenuItem(z.N) { Tag = z.V };
            item.Click += delegate(object s, EventArgs e) { pill.SetZoom((float)((ToolStripMenuItem)s).Tag); SaveSettings(); };
            miSize.DropDownItems.Add(item);
        }
        miSize.DropDownOpening += delegate { foreach (ToolStripMenuItem i in miSize.DropDownItems) i.Checked = Math.Abs((float)i.Tag - pill.Zoom) < 0.05f; };
        menu.Items.Add(miSize);
        menu.Items.Add(Lang.T("移到右上角", "Move to Top Right"), null, delegate { PlaceDefault(); SaveSettings(); });
        miAuto = new ToolStripMenuItem(Lang.T("登入時開啟", "Open at Login"), null, delegate { SetAutostart(!IsAutostart()); });
        menu.Items.Add(miAuto);
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add(Lang.T("結束 TiMe", "Quit TiMe"), null, delegate { Quit(); });
        MenuLook.Style(menu);
        menu.Opened += delegate { SetForegroundWindow(menu.Handle); }; // 膠囊不搶焦點；選單自己拿到焦點，點其他地方才會收起
        menu.Opening += delegate { miAuto.Checked = IsAutostart(); miSync.Visible = Source.Enabled; miToday.Text = Lang.T("今天  ", "Today  ") + Timer2.Hm(TodaySeconds()); };

        tray.ContextMenuStrip = menu; pill.ContextMenuStrip = menu;
        if (old != null) old.Dispose();
    }

    System.Windows.Forms.Timer updTick = new System.Windows.Forms.Timer();
    public static bool Relaunch; // 結束後由 Main 開啟換好的新版
    // 沒在計時、沒開視窗、沒在操作膠囊，而且沒有隱藏（重開會讓膠囊跑出來）
    bool CanRestart()
    {
        if (t.Active || held != null || cardKind != "" || pill.Hover || userHidden || menu.Visible) return false;
        foreach (Form f in Application.OpenForms) if (f.Visible && (f is Sheet || f is SettingsForm || f is RecordsForm)) return false;
        return true;
    }
    int beat;
    void Notify(int ms, string title, string text, ToolTipIcon icon) { if (Settings.Notify) tray.ShowBalloonTip(ms, title, text, icon); }
    int revealUntil;
    void Reveal()
    {
        userHidden = false; SyncVisible();
        pill.KeepOnScreen(); pill.ReassertTopmost();
        revealUntil = Environment.TickCount + 4000; // 展開 4 秒讓使用者看到按鈕
        SetHover(true);
        if (!t.Active) Notify(3000, "TiMe", Lang.T("按一下 ▶ 開始計時。拖移即可移動位置。", "Click ▶ to start. Drag to move."), ToolTipIcon.None);
    }

    void CheckHover()
    {
        var cur = Cursor.Position; int now = Environment.TickCount;
        if (++fsTicks % 4 == 0) { bool fs = Fullscreen(); if (fs != fullHidden) { fullHidden = fs; SyncVisible(); } }
        bool onPill = pill.Visible && pill.PillBounds.Contains(cur), onCard = pill.Visible && pill.NoteOpen && pill.NoteBounds.Contains(cur);
        bool inside = Settings.AlwaysOpen || onPill || onCard || now < revealUntil || menu.Visible; // 選單開著時別收合
        if (inside != pill.Hover) SetHover(inside);
        // 卡片：游標在膠囊或卡片上就留著，離開 2 秒後收；娛樂中指到膠囊就再長出來
        if (onPill && cardKind == "" && t.Active && t.Kind == "fun") ShowFunCard();
        if (cardKind != "" && pill.Visible)
        {
            if (onPill || onCard) cardHideAt = Math.Max(cardHideAt, now + 2000);
            else if (now - cardHideAt >= 0 && !NudgeEngine.IsAway(askId)) HideCard(); // 離開的提問等到回答為止
        }
    }
    // ---- 卡片：膠囊下方長出來的一列（提醒、娛樂中的資訊）----
    string cardKind = "", askId = ""; int cardHideAt; // cardKind：fun | ask | note
    const int CardMs = 6000;
    void ShowCard(string kind, Pill.Card c, int ms)
    {
        cardKind = kind; cardHideAt = Environment.TickCount + ms;
        if (kind == "ask" && userHidden) { userHidden = false; SyncVisible(); } // 隱藏時有新提醒：膠囊自己回來（全螢幕時先等）
        pill.ShowNote(c);
    }
    void HideCard() { cardKind = ""; askId = ""; pill.HideNote(); }
    // 引擎在等回答時，游標壓著卡片或正在全螢幕，就先別當作沒理它
    bool CardHeld() { return cardKind == "ask" && (fullHidden || userHidden || (pill.NoteOpen && pill.NoteBounds.Contains(Cursor.Position))); }
    // 設定裡打的字（可能全小寫）首字大寫，顯示起來像名稱
    static string SiteName(string s) { return s == "" ? s : char.ToUpper(s[0]) + s.Substring(1); }
    void ShowFunCard()
    {
        var c = new Pill.Card { Text = SiteName(t.Name), Tint = Theme.Fun };
        // 只留更正：離開網站會自動結束，✓／✕ 已能手動結束
        c.Btns.Add(new Pill.Btn { Text = Lang.T("這是工作", "It's Work"), Kind = 1, Do = delegate { HideCard(); Run(Engine.ItsWork()); } });
        ShowCard("fun", c, CardMs);
    }

    // ---- 隱藏：使用者按的（選單、Ctrl+Alt+T）與全螢幕自動的；通知區圖示或快速鍵叫回來 ----
    bool userHidden, fullHidden; int fsTicks;
    void SyncVisible()
    {
        bool show = !userHidden && !fullHidden;
        if (show == pill.Visible) return;
        if (show) { pill.Show(); pill.ReassertTopmost(); if (cardKind != "") cardHideAt = Environment.TickCount + CardMs; } // 回來時卡片重新算時間
        else pill.Hide();
    }
    [DllImport("user32.dll")] static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")] static extern bool GetWindowRect(IntPtr h, out Rect r);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern int GetClassName(IntPtr h, StringBuilder s, int n);
    struct Rect { public int L, T, R, B; }
    // 前景視窗蓋滿膠囊所在的螢幕（影片、簡報、遊戲）；桌面本身不算
    bool Fullscreen()
    {
        var h = GetForegroundWindow(); Rect r;
        if (h == IntPtr.Zero || h == pill.Handle || !GetWindowRect(h, out r)) return false;
        var cn = new StringBuilder(64); GetClassName(h, cn, 64); string c = cn.ToString();
        if (c == "Progman" || c == "WorkerW" || c == "Shell_TrayWnd") return false;
        var sb = Screen.FromRectangle(pill.PillBounds).Bounds;
        return r.L <= sb.Left && r.T <= sb.Top && r.R >= sb.Right && r.B >= sb.Bottom;
    }

    void SetHover(bool h)
    {
        pill.Hover = h; pill.SetAcrylic(h); Update();
    }

    void Update()
    {
        var now = DateTime.Now;
        long s = t.Elapsed(now);
        // hover 時顯示秒數，讓人確認「它真的在跑」
        pill.Seconds = s; // 展開時膠囊自己顯示秒數
        pill.Dot = !t.Active ? Color.FromArgb(150, 150, 150) : t.Paused ? Color.FromArgb(255, 185, 0) : t.Kind == "fun" ? Theme.Fun : t.Cat != "" ? Pill.CatColor(t.Cat) : Color.FromArgb(108, 203, 95);
        pill.Buttons.Clear();
        if (!t.Active) AddBtn(GPlay, Lang.T("開始", "Start"), StartNew, 1);
        else
        {
            AddBtn(t.Paused ? GPlay : GPause, t.Paused ? Lang.T("繼續", "Resume") : Lang.T("暫停", "Pause"), TogglePause, t.Paused ? 1 : 0);
            if (t.Kind != "fun") AddBtn(GReset, Lang.T("重設", "Reset"), ResetTimer, 0); // 娛樂段不重設
            AddBtn(GSave, Lang.T("完成", "Done"), StopAndSave, 0);
            AddBtn(GCancel, Lang.T("捨棄", "Discard"), CancelTimer, 2);
        }
        AddBtn(GMore, Lang.T("更多", "More"), ShowMenu, 0); // 任何狀態都到得了選單
        pill.Layout2();
        tray.Text = t.Active ? ("TiMe " + Timer2.Hm(s) + (t.Paused ? Lang.T(" 已暫停", " paused") : "") + (t.Name != "" ? " - " + t.Name : "")) : "TiMe";
        if (++ticks % 5 == 0) pill.ReassertTopmost(); // 工作列等視窗可能搶走最上層
    }
    [DllImport("user32.dll")] static extern bool SetForegroundWindow(IntPtr h);
    void ShowMenu()
    {
        var b = pill.Buttons[pill.Buttons.Count - 1].R;
        menu.Show(pill, new Point(b.Left, b.Bottom + 4));
    }
    long TodaySeconds()
    {
        long s = 0; foreach (var r in recs) if (r.Start.Date == DateTime.Today) s += r.Seconds;
        if (t.Active && t.FirstStart.Date == DateTime.Today) s += t.Elapsed(DateTime.Now); // 含正在計的這段
        return s;
    }
    void AddBtn(string g, string tipText, Action a, int kind) { pill.Buttons.Add(new Pill.Btn { Glyph = g, Tip = tipText, Do = a, Kind = kind }); }

    static Icon MakeIcon()
    {
        var bmp = new Bitmap(16, 16);
        using (var g = Graphics.FromImage(bmp))
        {
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.FillEllipse(Brushes.DimGray, 1, 1, 14, 14);
            g.DrawLine(new Pen(Color.White, 2f), 8, 8, 8, 3); g.DrawLine(new Pen(Color.White, 2f), 8, 8, 11, 10);
        }
        return Icon.FromHandle(bmp.GetHicon());
    }

    void StartNew()
    {
        if (t.Active) return;
        Engine.UserChanged();
        string name = Prompt();
        if (name == null) return; // 按取消
        if (Ask.Picked != null) { StartTask(Ask.Picked); return; }
        string cat = Ask.PickedCat; Source.AddLocal(cat, name);
        t.Start(DateTime.Now, name == "" ? cat : name, cat, "", -1, "work"); Store.SaveState(t); Update(); RefreshRecords();
    }
    // 綁定任務的計時：之後每段停下來的記錄都帶任務 id，寫回來源
    public SrcTask Bound { get { return t.Active && t.TaskId != "" ? new SrcTask { Id = t.TaskId, Title = t.Name, Cat = t.Cat, Step = t.Step } : null; } }
    public void StartTask(SrcTask k)
    {
        if (t.Active) return;
        t.Start(DateTime.Now, k.Title, k.Cat, k.Id, k.Step, "work"); Store.SaveState(t); Update(); RefreshRecords();
    }
    public void StartFun(string site)
    {
        if (t.Active) return;
        t.Start(DateTime.Now, site, "", "", -1, "fun"); Store.SaveState(t); Update(); RefreshRecords();
    }
    // 任務來源都在背景執行緒，不擋介面
    void RefreshSource() { if (Source.Enabled) System.Threading.ThreadPool.QueueUserWorkItem(delegate { Source.Refresh(); Source.Flush(); }); else Source.Today = null; }
    void ReportRec(Rec r)
    {
        Source.Report(r);
        if (Source.Enabled) System.Threading.ThreadPool.QueueUserWorkItem(delegate { Source.Flush(); });
    }
    void TogglePause()
    {
        if (TakeOverFun(true)) return;
        if (t.Paused) t.Resume(DateTime.Now); else t.Pause(DateTime.Now);
        Store.SaveState(t); Update();
    }
    void ResetTimer()
    {
        Engine.UserChanged();
        if (Ask.Show(Lang.T("要重設計時嗎？", "Reset the timer?"), Lang.T("目前的 ", "The current ") + Timer2.Hm(t.Elapsed(DateTime.Now)) + Lang.T(" 不會被記錄，計時會從 0:00 重新開始。", " won't be logged and the timer restarts at 0:00."), Lang.T("重設", "Reset"), 2, null) == null) return;
        DropAway(); t.Reset(DateTime.Now); Store.SaveState(t); Update();
    }
    void DropAway() { if (Engine.DropAway()) HideCard(); }
    void CancelTimer()
    {
        if (Ask.Show(Lang.T("要捨棄這段計時嗎？", "Discard this timer?"), Lang.T("目前的 ", "The current ") + Timer2.Hm(t.Elapsed(DateTime.Now)) + Lang.T(" 不會被記錄。", " won't be logged."), Lang.T("捨棄", "Discard"), 2, null) == null) return;
        if (TakeOverFun(false)) return;
        DropAway(); t.Stop(DateTime.Now); Store.SaveState(t); Update(); RefreshRecords();
    }
    void StopAndSave()
    {
        if (!t.Active || TakeOverFun(true)) return;
        DropAway(); var r = t.Stop(DateTime.Now); Store.SaveState(t); Update();
        if (r.Kind == "work" && r.Cat == "" && r.TaskId == "") Assign(r); // 開始時沒選，結束時補
        recs.Add(r); Store.Save(recs); ReportRec(r);
        Notify(2500, Lang.T("已記錄 ", "Logged ") + Timer2.Hm(recs[recs.Count - 1].Seconds), Lang.T("在「更多」>「記錄」中查看。", "See More > Records."), ToolTipIcon.None);
        RefreshRecords();
    }
    // 沒歸類的計時結束：有任務可選才問；略過就照原樣存
    void Assign(Rec r)
    {
        var d = Source.Enabled ? Source.Today : null;
        if (d == null || d.Tasks.Count == 0) return;
        Ask.Recent = null; Ask.Tasks = d; Ask.CancelText = Lang.T("略過", "Skip"); Ask.RowIcon = "check";
        string n = Ask.Show(Lang.T("這段時間要歸到哪裡？", "Assign Time"), Lang.T("名稱（選填）", "Name (optional)"), Lang.T("完成", "Done"), 1, r.Name);
        Ask.CancelText = null; Ask.RowIcon = "play";
        if (n == null) return;
        var k = Ask.Picked;
        if (k != null) { r.Name = k.Title; r.Cat = k.Cat; r.TaskId = k.Id; r.Step = k.Step; return; }
        r.Cat = Ask.PickedCat; r.Name = n != "" ? n : r.Cat; Source.AddLocal(r.Cat, n);
    }
    // ---- 提醒：Watch 每 5 秒一張 Snapshot → NudgeEngine → 這裡執行動作 ----
    NudgeEngine Engine; NudgeCfg ncfg;
    System.Windows.Forms.Timer watchTick = new System.Windows.Forms.Timer();
    // Timer2 只有一個：娛樂段暫停工作時，把工作的計時器整個收到 held，娛樂段結束再放回（存 held.tsv，重開也接得上）
    Timer2 held;

    NudgeCfg MakeCfg()
    {
        var c = ncfg = new NudgeCfg(); Settings.FillNudge(c);
        c.BestTask = delegate(string cat)
        {
            var d = Source.Today; if (d == null) return null;
            string td = DateTime.Today.ToString("yyyy-MM-dd");
            foreach (var k in d.Tasks) if (k.Cat == cat && k.Plan == td) return k;
            return null;
        };
        return c;
    }
    // 只記例外型別與堆疊，不含視窗標題
    static void NudgeLog(Exception ex) { try { Directory.CreateDirectory(Store.Dir); File.WriteAllText(Path.Combine(Store.Dir, "nudge.log"), DateTime.Now.ToString("s") + " " + ex.GetType().Name + "\n" + ex.StackTrace); } catch { } }
    TimerView View() { return new TimerView { Active = t.Active, Paused = t.Paused, TaskId = t.TaskId, Cat = t.Cat, Kind = t.Kind }; }
    void SaveHeld() { Store.SaveState(held ?? new Timer2(), "held.tsv"); }

    void Run(List<NAction> acts)
    {
        if (acts.Count == 0) return;
        var now = DateTime.Now;
        foreach (var a in acts)
            switch (a.A)
            {
                case Act.Bubble: ShowBubble(a.Id, a.Arg); break;
                case Act.PillText:
                    if (cardKind == "ask") break; // 不蓋掉還沒回答的提問
                    var p = a.Arg.Split('|');
                    ShowCard("note", new Pill.Card { Text = a.Id == "P3" ? (Lang.Zh ? p[0] + " 今天第 " + p[1] + " 次" : p[0] + ": " + Ordinal(int.Parse(p[1])) + " time today")
                        : Lang.T("還在做「", "Still on \"") + TaskName(t.TaskId, t.Name) + Lang.T("」？", "\"?") }, CardMs); break;
                case Act.PillClear: if (cardKind == "ask" && askId == a.Id) HideCard(); break;
                case Act.PauseWork: if (t.Active && t.Kind != "fun") { t.Pause(now); held = t; t = new Timer2(); } break;
                case Act.StartFun:
                    if (t.Active) break;
                    t.Start(now, a.Arg, "", "", -1, "fun");
                    if (cardKind != "ask") ShowFunCard(); break; // 自動開始的要讓人知道
                case Act.EndFun: if (cardKind == "fun" || askId.StartsWith("N4")) HideCard(); EndFun(a.At == DateTime.MinValue ? now : a.At, a.Arg == "work"); break;
                case Act.ResumeWork: ResumeWork(a.Id, a.Arg, now); break;
                case Act.TrimIdle: var w = t.Kind == "fun" && held != null ? held : t; if (w.Active) w.Accum -= Math.Min(a.Sec, w.Elapsed(now)); break; // 等於在離開時暫停、現在繼續
                case Act.StopAt:
                    if (t.Active && t.Kind == "work") Finish(t, a.At);
                    else if (held != null) { Finish(held, a.At); held = null; } // 回答時正在娛樂段
                    break;
            }
        SaveHeld(); Store.SaveState(t); Update(); RefreshRecords();
    }
    [DllImport("kernel32.dll")] static extern ulong GetTickCount64();
    // 關機：正在跑的、暫停的、被娛樂段收起來的都結束並存檔；寫回來源等下次開機
    void EndForShutdown()
    {
        long trim; var at = Engine.EndAt(DateTime.Now, out trim);
        foreach (var x in new[] { held, t })
        {
            if (x == null || !x.Active) continue;
            if (x.Kind == "work") x.Accum -= trim; // StopAt 不會變成負數
            Finish(x, at < x.FirstStart ? x.FirstStart : at);
        }
        held = null; SaveHeld(); Store.SaveState(t);
    }
    // 結束目前這段並存檔、寫回；結束時間之後的不算
    void Finish(Timer2 x, DateTime at)
    {
        var r = x.StopAt(at);
        recs.Add(r); Store.Save(recs); ReportRec(r);
    }
    // 娛樂段結束；改歸工作時掛到被暫停的任務上（沒有就用網站名）。被暫停的工作放回來，先維持暫停，要不要繼續由 ResumeWork 決定
    void EndFun(DateTime at, bool work)
    {
        if (t.Active && t.Kind == "fun")
        {
            if (work)
            {
                t.Kind = "work";
                if (held != null) { t.Name = held.Name; t.Cat = held.Cat; t.TaskId = held.TaskId; t.Step = held.Step; }
            }
            Finish(t, at);
        }
        if (held != null && !t.Active) { t = held; held = null; }
    }
    void ResumeWork(string id, string arg, DateTime now)
    {
        if (id == "") { if (t.Paused) t.Resume(now); return; }
        if (t.Active) return;
        if (id == "N1") { var k = FindTask(arg); if (k != null) t.Start(now, k.Title, k.Cat, k.Id, k.Step, "work"); }
        else if (id == "N1b") t.Start(now, arg, arg, "", -1, "work");
        else t.Start(now, arg); // N4b 網站名、N5 行程標題
    }
    static SrcTask FindTask(string id)
    {
        var d = Source.Today; if (d == null || id == "") return null;
        foreach (var k in d.Tasks) if (k.Id == id) return k;
        return null;
    }
    static string TaskName(string id, string fallback)
    {
        var k = FindTask(id); string n = k != null ? k.Title : fallback;
        return string.IsNullOrEmpty(n) ? Lang.T("未命名", "Untitled") : n;
    }
    static string Ordinal(int n)
    {
        int h = n % 100, d = n % 10;
        return n + (h >= 11 && h <= 13 ? "th" : d == 1 ? "st" : d == 2 ? "nd" : d == 3 ? "rd" : "th");
    }
    static string Min(string m) { return m + Lang.T(" 分鐘", " min"); }
    // 氣泡文案（spec §4 文案表）：{標題, 左鈕, 右主鈕}；task＝N4 被暫停的任務名
    public static string[] Copy(string id, string arg, string task)
    {
        var p = arg.Split('|');
        switch (id)
        {
            case "N1": case "N1b": return new[] { Lang.T("開始計時「" + arg + "」？", "Start timing \"" + arg + "\"?"), Lang.T("現在不要", "Not Now"), Lang.T("開始", "Start") };
            case "N2": return new[] { Lang.T("你離開了 ", "You were away for ") + Min(arg), Lang.T("移除這段", "Remove"), Lang.T("保留", "Keep") };
            case "N3":
                // 不是今天離開的會帶日期
                var ad = DateTime.ParseExact(arg, new[] { "HH:mm", "yyyy-MM-dd HH:mm" }, CultureInfo.InvariantCulture, DateTimeStyles.None);
                string at = Lang.Zh ? ad.ToString("HH:mm") : ad.ToString("h:mm tt", new CultureInfo("en-US"));
                string on = arg.Length > 5 ? Lang.Zh ? ad.ToString("M月d日 ") + at : ad.ToString("MMM d, ", new CultureInfo("en-US")) + at : at;
                return new[] { Lang.T("你從 " + on + " 起離開", "You've been away since " + on), Lang.T("繼續計時", "Keep Going"), Lang.T("在 " + at + " 結束", "End at " + at) };
            case "N4": case "N4b":
                string title = Lang.T("已在 " + p[0] + " " + Min(p[1]), Min(p[1]) + " on " + p[0]);
                return new[] { title, Lang.T("這是工作", "It's Work"), id == "N4" ? Lang.T("回到工作", "Back to Work") : Lang.T("結束", "Stop") };
            default: return new[] { Lang.T("「" + arg + "」開始了", "\"" + arg + "\" is starting"), Lang.T("現在不要", "Not Now"), Lang.T("開始計時", "Start Timing") };
        }
    }
    void ShowBubble(string id, string arg)
    {
        string task = "";
        if (id == "N4") { var p = arg.Split('|'); task = TaskName(p.Length > 2 ? p[2] : "", held != null ? held.Name : ""); }
        var c = Copy(id, arg, task);
        var card = new Pill.Card { Text = c[0] };
        card.Btns.Add(new Pill.Btn { Text = c[1], Do = delegate { HideCard(); Run(Engine.Answer(id, false)); } });
        card.Btns.Add(new Pill.Btn { Text = c[2], Kind = 1, Do = delegate { HideCard(); Run(Engine.Answer(id, true)); } });
        ShowCard("ask", card, CardMs); askId = id;
    }
    // 使用者在娛樂段按 ⏸ ✓ ✕：引擎放掉記憶，娛樂段由這裡結束（✕ 不存），被暫停的工作放回來、維持暫停
    bool TakeOverFun(bool save)
    {
        Engine.UserChanged();
        if (!t.Active || t.Kind != "fun") return false;
        if (cardKind == "fun" || askId.StartsWith("N4")) HideCard();
        if (save) Finish(t, DateTime.Now); else t.Stop(DateTime.Now);
        if (held != null) { t = held; held = null; }
        SaveHeld(); Store.SaveState(t); Update(); RefreshRecords();
        return true;
    }

    void ShowRecords()
    {
        if (recForm == null || recForm.IsDisposed) recForm = new RecordsForm(recs, delegate { Store.Save(recs); }, StartNamed, RunningRec);
        recForm.Show(); recForm.Activate();
    }
    void SaveAlive()
    {
        Store.SaveState(t);
        if (t.Active && t.Kind == "work" && Engine.Unanswered.HasValue) Store.SetStateTime(Engine.Unanswered.Value); // 重開後再問一次
    }
    void Quit()
    {
        SaveAlive(); // 計時中關掉，下次開啟會接著算
        tray.Visible = false; ExitThread();
    }

    // 位置與所有設定（settings.ini）
    void PlaceDefault()
    {
        var wa = Screen.PrimaryScreen.WorkingArea;
        int x = wa.Right - pill.MaxWidth - 160, y = wa.Top + 8; // 避開視窗右上角的關閉鈕
        pill.SetAnchor(Settings.Mirror ? x + pill.MaxWidth : x, y);
    }
    void SaveSettings()
    {
        Settings.Zoom = pill.Zoom; Settings.X = pill.AnchorX; Settings.Y = pill.PillTop; Settings.HasPos = true;
        Settings.Save();
    }
    bool LoadSettings()
    {
        pill.SetZoom(Settings.Zoom); pill.Restyle();
        if (!Settings.HasPos) return false;
        pill.SetAnchor(Settings.X, Settings.Y);
        return true;
    }

    // ---- 設定面板 ----
    SettingsForm setForm;
    void ShowSettings()
    {
        if (setForm != null && !setForm.IsDisposed) { setForm.Show(); setForm.Activate(); return; }
        setForm = new SettingsForm(ApplySetting, IsAutostart, SetAutostart);
        setForm.Show();
    }
    // 讓膠囊在使用者調設定時展開幾秒，改了什麼馬上看得到
    void Peek() { revealUntil = Environment.TickCount + 3000; SetHover(true); }
    void ApplySetting(string key)
    {
        if (key == "lang" || key == "reset")
        {
            if (key == "reset") { Settings.Reset(); Settings.FillNudge(ncfg); pill.SetZoom(Settings.Zoom); }
            Settings.ApplyLanguage(); BuildMenu(); pill.Restyle(); pill.ReassertTopmost();
            var old = setForm; var loc = old.Location; // 重開設定視窗，文字才會換語言／帶入預設值
            old.BeginInvoke(new Action(delegate { old.Close(); setForm = null; ShowSettings(); setForm.StartPosition = FormStartPosition.Manual; setForm.Location = loc; }));
        }
        else if (key == "zoom") pill.SetZoom(Settings.Zoom);
        else if (key == "top") pill.ReassertTopmost();
        else if (key == "source") RefreshSource();
        else if (key == "nudge") Settings.FillNudge(ncfg);
        else if (key != "misc") pill.Restyle();
        SaveSettings();
        if (key != "lang" && key != "top" && key != "misc" && key != "source" && key != "nudge") Peek();
        CheckHover(); Update();
    }

    string Prompt() { Ask.Recent = RecentNames(4); Ask.Tasks = Source.Enabled ? Source.Today : null; RefreshSource(); return Ask.Show(Lang.T("新計時", "New Timer"), Lang.T("名稱（選填）", "Name (optional)"), Lang.T("開始", "Start"), 1, ""); }
    List<string> RecentNames(int n)
    {
        var seen = new HashSet<string>(); var res = new List<string>();
        for (int i = recs.Count - 1; i >= 0 && res.Count < n; i--) if (recs[i].Name != "" && seen.Add(recs[i].Name)) res.Add(recs[i].Name);
        return res;
    }
    // 記錄視窗的「再計一次」
    void StartNamed(string name) { if (t.Active) return; Engine.UserChanged(); t.Start(DateTime.Now, name); Store.SaveState(t); Update(); RefreshRecords(); }
    Rec RunningRec() { if (!t.Active) return null; var now = DateTime.Now; return new Rec { Start = t.FirstStart, End = now, Seconds = t.Elapsed(now), Name = t.Name }; }
    void RefreshRecords() { if (recForm != null && !recForm.IsDisposed) recForm.Reload(); }

    const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
    static bool IsAutostart()
    {
        using (var k = Registry.CurrentUser.OpenSubKey(RunKey)) return k != null && k.GetValue("TiMe") != null;
    }
    static void SetAutostart(bool on)
    {
        try
        {
            using (var k = Registry.CurrentUser.OpenSubKey(RunKey, true))
                if (on) k.SetValue("TiMe", "\"" + Application.ExecutablePath + "\" --autostart"); else k.DeleteValue("TiMe", false);
        }
        catch { } // 沒寫成只是不自動啟動，不影響計時
    }

    // 離屏把對話框和記錄視窗畫成圖檔，檢查外觀不必打開到使用者畫面上
    static void Render(string dir)
    {
        SetProcessDPIAware(); using (var sg = Graphics.FromHwnd(IntPtr.Zero)) Pill.Dpi = sg.DpiX / 96f; // 跟實際執行一樣的縮放
        Sheet.NoFade = true; Application.EnableVisualStyles(); // 跟實際執行一樣（提示文字、捲軸）
        TextBox b;
        Action<Control> mk = null; mk = delegate(Control x) { var h = x.Handle; foreach (Control k in x.Controls) mk(k); };
        // 在螢幕外真的顯示出來再擷取：無標題列、圓角等非用戶區的處理才會跟實際一樣
        Action<Form, string> snap = delegate(Form f, string n)
        {
            mk(f); f.PerformLayout(); f.StartPosition = FormStartPosition.Manual; f.Location = new Point(-6000, -6000); f.Show(); Application.DoEvents(); f.Refresh(); Application.DoEvents();
            var bmp = new Bitmap(f.Width, f.Height);
            for (int i = 0; i < 2; i++) // 第一次常有子控制項還沒合成（黑塊），第二次才完整
            {
                using (var g = Graphics.FromImage(bmp)) { var hdc = g.GetHdc(); PrintWindow(f.Handle, hdc, 2); g.ReleaseHdc(hdc); } // PW_RENDERFULLCONTENT
                Application.DoEvents(); System.Threading.Thread.Sleep(60);
            }
            f.Hide(); bmp.Save(Path.Combine(dir, n));
        };
        snap(Ask.Build(Lang.T("新計時", "New Timer"), Lang.T("名稱（選填）", "Name (optional)"), Lang.T("開始", "Start"), 1, "", out b), "r_new.png");
        snap(Ask.Build(Lang.T("要捨棄這段計時嗎？", "Discard this timer?"), Lang.T("目前的 0:42 不會被記錄。", "The current 0:42 won't be logged."), Lang.T("捨棄", "Discard"), 2, null, out b), "r_discard.png");
        var t0 = DateTime.Today.AddHours(9);
        var demo = new List<Rec> { new Rec { Start = t0, End = t0.AddMinutes(95), Seconds = 5400, Name = Lang.T("線稿", "Line art") }, new Rec { Start = t0.AddHours(3), End = t0.AddHours(4), Seconds = 3300, Name = "" } };
        demo.Add(new Rec { Start = t0.AddDays(-1), End = t0.AddDays(-1).AddHours(2), Seconds = 7200, Name = Lang.T("上色", "Coloring") });
        var fs = new SrcDay(); fs.Cats.Add(Lang.T("論文", "Thesis")); fs.Cats.Add(Lang.T("設計", "Design"));
        string td = DateTime.Today.ToString("yyyy-MM-dd");
        fs.Tasks.Add(new SrcTask { Id = "1", Title = Lang.T("讀第三章文獻", "Read chapter 3 sources"), Cat = Lang.T("論文", "Thesis"), Plan = td });
        fs.Tasks.Add(new SrcTask { Id = "2", Title = Lang.T("修改研究方法", "Revise methods"), Cat = Lang.T("論文", "Thesis") });
        fs.Tasks.Add(new SrcTask { Id = "3", Title = Lang.T("首頁線稿", "Homepage line art"), Cat = Lang.T("設計", "Design"), Plan = td });
        Source.Today = fs; Ask.Tasks = fs;
        snap(Ask.Build(Lang.T("新計時", "New Timer"), Lang.T("名稱（選填）", "Name (optional)"), Lang.T("開始", "Start"), 1, "", out b), "r_new_src.png");
        Ask.Recs = new List<Rec> { new Rec { Start = DateTime.Today.AddDays(-1), End = DateTime.Today.AddDays(-1), TaskId = "2" } };
        fs.Tasks.Add(new SrcTask { Id = "4", Title = Lang.T("修改作品集的專案說明與封面文字", "Rewrite the portfolio case study and cover"), Cat = Lang.T("設計", "Design"), Plan = DateTime.Today.AddDays(3).ToString("yyyy-MM-dd") });
        snap(Ask.Build(Lang.T("新計時", "New Timer"), "", Lang.T("開始", "Start"), 1, "", out b), "r_new_recent.png");
        Action<string, string> typed = delegate(string q, string n)
        {
            var qs = Ask.Build(Lang.T("新計時", "New Timer"), "", Lang.T("開始", "Start"), 1, "", out b); b.Text = q;
            foreach (Control c in qs.Controls) if (c is TaskList) ((TaskList)c).Select(1);
            snap(qs, n);
        };
        // 編輯記錄的任務選單：下拉視窗會被推回螢幕內，所以只擷取裡面的清單
        var ms = new Sheet { Size = new Size((int)(316 * Pill.Dpi), (int)(296 * Pill.Dpi)), BackColor = Color.White };
        var ml = new TaskList(fs, DateTime.Today) { AllowNone = true, Current = x => x != null && x.Id == "3", Left = 8, Top = 8, Width = (int)(300 * Pill.Dpi), Height = (int)(280 * Pill.Dpi), BackColor = Color.White };
        ml.Fill(""); ms.Controls.Add(ml); snap(ms, "r_edit_menu.png");
        for (int i = 0; i < 3; i++) fs.Tasks.Add(new SrcTask { Id = "p", Step = i, Title = "AI for Pets · " + new[] { Lang.T("MVP 開發", "Build the MVP"), Lang.T("整理同步來源選項（GitHub、Google Drive 等）", "List sync source options (GitHub, Google Drive, and more)"), Lang.T("錄 Demo", "Record the demo") }[i], Cat = Lang.T("設計", "Design"), Plan = DateTime.Today.AddDays(4).ToString("yyyy-MM-dd") });
        typed("pets", "r_new_steps.png"); fs.Tasks.RemoveAll(x => x.Id == "p");
        typed(Lang.T("改", "re"), "r_new_search.png"); typed("zzz", "r_new_noresult.png");
        Ask.CancelText = Lang.T("略過", "Skip"); Ask.RowIcon = "check";
        snap(Ask.Build(Lang.T("這段時間要歸到哪裡？", "Assign Time"), Lang.T("名稱（選填）", "Name (optional)"), Lang.T("完成", "Done"), 1, "", out b), "r_assign.png");
        Ask.CancelText = null; Ask.RowIcon = "play";
        for (int i = 0; i < 6; i++) fs.Tasks.Add(new SrcTask { Id = "x" + i, Title = Lang.T("另一個任務 ", "Another task ") + i, Cat = Lang.T("設計", "Design"), Plan = td });
        snap(Ask.Build(Lang.T("新計時", "New Timer"), Lang.T("名稱（選填）", "Name (optional)"), Lang.T("開始", "Start"), 1, "", out b), "r_new_src_long.png");
        Source.Today = null; Ask.Tasks = null;
        Ask.Recent = new List<string> { Lang.T("線稿", "Line art"), Lang.T("上色", "Coloring"), Lang.T("客戶 A 修改", "Client A revisions") };
        var nf = Ask.Build(Lang.T("新計時", "New Timer"), Lang.T("名稱（選填）", "Name (optional)"), Lang.T("開始", "Start"), 1, "", out b); snap(nf, "r_new.png");
        nf.StartPosition = FormStartPosition.Manual; nf.Location = new Point(-4000, -4000); nf.Show(); Application.DoEvents();
        File.WriteAllText(Path.Combine(dir, "sheet.txt"), nf.Size + " " + nf.ClientSize); nf.Close();
        Func<bool> cm; snap(EditRec.Build(demo[0], false, new List<string>(), out cm), "r_edit.png");
        Source.Today = fs; snap(EditRec.Build(new Rec { Start = DateTime.Today.AddHours(22), End = DateTime.Today.AddHours(23), Seconds = 3600 }, true, new List<string>(), out cm), "r_add_src.png"); Source.Today = null;
        var rf = new RecordsForm(demo, delegate { }, delegate(string s) { }, delegate { return new Rec { Start = DateTime.Now.AddMinutes(-42), End = DateTime.Now, Seconds = 2520, Name = Lang.T("上色", "Coloring") }; });
        rf.Size = new Size((int)(520 * Pill.Dpi), (int)(640 * Pill.Dpi)); snap(rf, "r_records.png");
        rf.SetSelecting(true); int cnt = 0; foreach (var x in demo) if (cnt++ < 2) rf.List.Sel.Add(x); rf.SelectionChanged(); rf.List.Invalidate(); snap(rf, "r_records_sel.png");
        snap(Ask.Build(Lang.T("要刪除 2 個項目嗎？", "Delete 2 items?"), Lang.T("此動作無法還原。", "This can't be undone."), Lang.T("刪除", "Delete"), 2, null, out b), "r_delete.png");
        // 膠囊：淺／深背景、閒置／計時中、指到各按鈕
        var p = new Pill(); p.SetZoom(1f); p.Seconds = 3725;
        Action<string, string, int> btn = delegate(string g, string tip, int kind) { p.Buttons.Add(new Pill.Btn { Glyph = g, Tip = tip, Kind = kind, Do = delegate { } }); };
        btn("play", Lang.T("開始", "Start"), 1); btn("more", Lang.T("更多", "More"), 0);
        p.Preview(1, 0, Color.FromArgb(235, 235, 240), 0).Save(Path.Combine(dir, "p_idle_light.png"));
        p.Preview(0, 0, Color.FromArgb(235, 235, 240), -1).Save(Path.Combine(dir, "p_closed_light.png"));
        p.Buttons.Clear(); btn("pause", Lang.T("暫停", "Pause"), 0); btn("reset", Lang.T("重設", "Reset"), 0); btn("check", Lang.T("完成", "Done"), 0); btn("x", Lang.T("捨棄", "Discard"), 2); btn("more", Lang.T("更多", "More"), 0);
        for (int i = 0; i < 5; i++) p.Preview(1, 0, Color.FromArgb(235, 235, 240), i).Save(Path.Combine(dir, "p_run_light_" + i + ".png"));
        for (int i = 0; i < 5; i++) p.Preview(1, 1, Color.FromArgb(20, 20, 24), i).Save(Path.Combine(dir, "p_run_dark_" + i + ".png"));
        p.Preview(0.5f, 0, Color.FromArgb(235, 235, 240), -1).Save(Path.Combine(dir, "p_half.png"));
        p.SetZoom(2.5f); p.Preview(1, 0, Color.FromArgb(235, 235, 240), 1).Save(Path.Combine(dir, "p_zoom.png"));        var m = new ContextMenuStrip { ShowImageMargin = false, ShowCheckMargin = true }; m.Items.Add(Lang.T("今天  3:12", "Today  3:12")).Enabled = false; m.Items.Add(new ToolStripSeparator()); m.Items.Add(Lang.T("記錄…", "Records…")); m.Items.Add(new ToolStripMenuItem(Lang.T("登入時開啟", "Open at Login")) { Checked = true }); MenuLook.Style(m);
        m.Show(-3000, -3000); var mb = new Bitmap(m.Width, m.Height); m.DrawToBitmap(mb, new Rectangle(0, 0, m.Width, m.Height)); mb.Save(Path.Combine(dir, "r_menu.png")); m.Close();
        try {
        // 左右相反、自訂字體、秒數一律顯示
        p.SetZoom(1f); Settings.Mirror = true; p.Restyle();
        p.Preview(1, 0, Color.FromArgb(235, 235, 240), 1).Save(Path.Combine(dir, "p_mirror_open.png"));
        p.Preview(0, 0, Color.FromArgb(235, 235, 240), -1).Save(Path.Combine(dir, "p_mirror_closed.png"));
        p.Preview(0.5f, 0, Color.FromArgb(235, 235, 240), -1).Save(Path.Combine(dir, "p_mirror_half.png"));
        Settings.FontName = "Consolas"; Settings.Seconds = 1; Settings.Accent = 2; Settings.ApplyTheme(); p.Restyle();
        p.Preview(1, 0, Color.FromArgb(235, 235, 240), 0).Save(Path.Combine(dir, "p_mirror_font.png"));
        Settings.Mirror = false; p.Restyle(); p.Preview(1, 0, Color.FromArgb(235, 235, 240), 0).Save(Path.Combine(dir, "p_font.png"));
        bool zhNow = Lang.Zh; Settings.Reset(); Lang.Zh = zhNow; p.Restyle();
        // 卡片：提醒（文案表每個 Id 一張）、娛樂中、暫時文字；淺／深、左右相反、長到一半
        string task = Lang.T("讀第三章文獻", "Read chapter 3 sources");
        Color lt = Color.FromArgb(235, 235, 240), dkc = Color.FromArgb(20, 20, 24);
        Func<string, string, bool, Pill.Card> card = delegate(string text, string sub, bool two)
        {
            var cd = new Pill.Card { Text = text };
            if (two) { cd.Btns.Add(new Pill.Btn { Text = "", Do = delegate { } }); cd.Btns.Add(new Pill.Btn { Text = "", Kind = 1, Do = delegate { } }); }
            return cd;
        };
        p.Buttons.Clear(); p.Seconds = 42 * 60; btn("pause", "", 0); btn("check", "", 0); btn("x", "", 2); btn("more", "", 0);
        foreach (var n in new[] { new[] { "N1", task }, new[] { "N1b", Lang.T("論文", "Thesis") }, new[] { "N2", "23" }, new[] { "N3", "15:12" }, new[] { "N3", "2026-12-18 20:38" }, new[] { "N4", "Facebook|5|1" }, new[] { "N4b", "Facebook|5|" }, new[] { "N5", Lang.T("電話面試", "Phone interview") } })
        {
            var c = Copy(n[0], n[1], task); var cd = card(c[0], "", true); cd.Btns[0].Text = c[1]; cd.Btns[1].Text = c[2];
            p.ShowNote(cd); p.Preview(0, 0, lt, -1).Save(Path.Combine(dir, "c_" + n[0] + (n[1].Length == 16 ? "_date" : "") + ".png"));
        }
        var fc = card("YouTube", "", true); fc.Tint = Theme.Fun; p.Dot = Theme.Fun;
        fc.Btns[0].Text = Lang.T("這是工作", "It's Work"); fc.Btns[1].Text = Lang.T("回到工作", "Back to Work");
        p.ShowNote(fc);
        p.Preview(0, 0, lt, -1).Save(Path.Combine(dir, "c_fun.png"));
        // 真的玻璃（離屏）：背景拿螢幕左上角的實際畫面，淺／深字各一張
        float gt = 1f; Action<string, float> gl = delegate(string n, float dk)
        {
            using (var bgb = new Bitmap(p.Width + 80, p.Height + 40, PixelFormat.Format32bppArgb))
            {
                using (var g = Graphics.FromImage(bgb)) g.CopyFromScreen(200, 200, 0, 0, bgb.Size);
                p.Preview(p.Hover ? 1 : 0, dk, lt, -1, gt); using (var gb = p.Glassy(bgb, 20, 20)) if (gb != null) gb.Save(Path.Combine(dir, n));
            }
        };
        gl("g_fun.png", 0); gl("g_fun_dark.png", 1);
        foreach (var tt in new[] { 0.2f, 0.4f, 0.6f, 0.8f }) { gt = tt; gl("g_fun_t" + (int)(tt * 100) + ".png", 1); } gt = 1f; // 泡泡分離的中間格
        p.Preview(1, 0, lt, -1).Save(Path.Combine(dir, "c_fun_open.png"));
        p.Preview(1, 1, dkc, -1).Save(Path.Combine(dir, "c_fun_dark.png"));
        p.Preview(0, 0, lt, -1, 0.3f).Save(Path.Combine(dir, "c_fun_t30.png"));
        p.Preview(0, 0, lt, -1, 0.7f).Save(Path.Combine(dir, "c_fun_t70.png"));
        Settings.Mirror = true; p.Restyle(); p.Preview(1, 1, dkc, -1).Save(Path.Combine(dir, "c_fun_mirror_dark.png")); Settings.Mirror = false; p.Restyle();
        p.SetZoom(1.4f); p.Preview(0, 0, lt, -1).Save(Path.Combine(dir, "c_fun_zoom.png")); p.SetZoom(1f);
        p.ShowNote(card(Lang.Zh ? "Facebook 今天第 4 次" : "Facebook: " + Ordinal(4) + " time today", "", false));
        p.Preview(0, 0, lt, -1).Save(Path.Combine(dir, "c_P3.png"));
        p.Note = null; p.Seconds = 3725;
        bool wo = Settings.WorkOn; Settings.WorkOn = false; var sfm = new SettingsForm(delegate(string k) { }, delegate { return false; }, delegate(bool on) { }); sfm.SelectTab(3); snap(sfm, "s_reminders.png"); sfm.Dispose(); Settings.WorkOn = wo;
        string sys = Environment.GetFolderPath(Environment.SpecialFolder.System);
        SettingsForm.ListApps = delegate { return new List<OpenApp> { new OpenApp { Exe = "notepad.exe", Path = Path.Combine(sys, "notepad.exe") }, new OpenApp { Exe = "mspaint.exe", Path = Path.Combine(sys, "mspaint.exe") }, new OpenApp { Exe = "calc.exe", Path = Path.Combine(sys, "calc.exe") } }; };
        Settings.WorkApps["notepad.exe"] = new List<string> { Lang.T("論文", "Thesis"), Lang.T("設計", "Design") }; Settings.WorkApps["mspaint.exe"] = new List<string> { Lang.T("設計", "Design") }; Settings.FunSites = new List<string> { "Facebook", "YouTube" }; Settings.FunPerDay = 3;
        var sf = new SettingsForm(delegate(string k) { }, delegate { return true; }, delegate(bool on) { });
        for (int i = 0; i < 5; i++) { sf.SelectTab(i); snap(sf, "r_settings_" + i + ".png"); }
        sf.SelectTab(3); sf.ShowAllReminders(); snap(sf, "r_settings_3_low.png");
        Settings.WorkOn = false; Settings.FunOn = false; sf.RebuildReminders(); snap(sf, "r_settings_3_off.png");
        Settings.WorkOn = true; Settings.FunOn = true; sf.RebuildReminders(); sf.ShowAllReminders(); snap(sf, "r_settings_3_on_again.png");
        Settings.Reset(); Lang.Zh = zhNow;
        } catch (Exception ex) { File.WriteAllText(Path.Combine(dir, "err.txt"), ex.ToString()); }
    }
    static int SelfTest()
    {
        int fail = 0;
        Action<bool, string> check = delegate(bool ok, string what) { if (!ok) { fail++; Console.WriteLine("FAIL " + what); } };
        var t0 = new DateTime(2026, 12, 8, 9, 0, 0);
        check(Updater.IsNewer("1.10.0", "1.9.0") && !Updater.IsNewer("1.1.0", "1.1.0") && !Updater.IsNewer("x", "1.0.0"), "version compare");
        var tm = new Timer2();
        tm.Start(t0, "寫報告");
        check(tm.Elapsed(t0.AddMinutes(90)) == 5400, "elapsed");
        tm.Pause(t0.AddMinutes(30));
        check(tm.Elapsed(t0.AddHours(5)) == 1800, "paused frozen");
        tm.Resume(t0.AddMinutes(60));
        var r = tm.Stop(t0.AddMinutes(75));
        check(r.Seconds == 2700 && r.Name == "寫報告" && r.Start == t0, "stop rec");
        var ts = new Timer2(); ts.Start(t0, "f", "", "", -1, "fun"); check(ts.StopAt(t0.AddMinutes(10)).Seconds == 600, "stop at past moment");
        ts.Start(t0, "f"); check(ts.StopAt(t0.AddMinutes(-5)).Seconds == 0, "stop at before start not negative");
        check(Timer2.Hm(3725) == "1:02" && Timer2.Hm(0) == "0:00" && Timer2.Hm(36000) == "10:00", "Hm");
        {   // 補間：不超過目標、一路往前、半路換目標時從當下的值接著動（不跳）
            var ez = new Ease(0, 50, delegate { }); ez.Target = 1; float pv = 0; bool ok = true;
            for (int i = 0; i < 10; i++) { ez.Step(0.01f); if (ez.Value < pv || ez.Value > 1) ok = false; pv = ez.Value; }
            ez.Target = 0; ez.Step(0.01f); ok &= ez.Value < pv && pv - ez.Value < 0.25f;
            for (int i = 0; i < 100; i++) ez.Step(0.01f); ok &= ez.Value >= 0 && ez.Value < 0.01f;
            check(ok, "ease"); ez.Stop();
        }
        var back = Rec.Parse(new Rec { Start = t0, End = t0.AddHours(1), Seconds = 3600, Name = "a\tb" }.ToLine());
        check(back != null && back.Seconds == 3600 && back.Name == "a b" && back.End == t0.AddHours(1), "roundtrip");
        check(Rec.Parse("garbage") == null, "bad line");
        var rc = new Rec { Start = t0, End = t0.AddHours(1), Seconds = 3600, Name = "讀", Cat = "c1", TaskId = "abc", Step = 2, Kind = "fun" };
        var rb = Rec.Parse(rc.ToLine()); check(rb.Cat == "c1" && rb.TaskId == "abc" && rb.Step == 2 && rb.Kind == "fun", "rec new cols");
        var ro = Rec.Parse("2026-01-01 10:00:00\t2026-01-01 11:00:00\t3600\told"); check(ro.Kind == "work" && ro.Step == -1 && ro.TaskId == "" && ro.Cat == "", "rec old line");
        var tb = new Timer2(); tb.Start(t0, "n", "c1", "abc", 1, "work"); var rr2 = tb.Stop(t0.AddMinutes(5)); check(rr2.TaskId == "abc" && rr2.Step == 1 && rr2.Cat == "c1" && rr2.Kind == "work", "timer carries task");
        var rt = Rec.Parse(new Rec { Start = t0, End = t0, Name = "n", Cat = "a\tb", TaskId = "i\nd" }.ToLine()); check(rt != null && rt.Cat == "a b" && rt.TaskId == "i d", "rec sanitize new cols");
        // 游標在 x=1150，膠囊 1000~1200 縮成 100 寬：游標應仍在新範圍內、相對位置相同
        int nl = Pill.AnchorAt(1150, 1000, 200, 100); check(nl == 1075 && nl <= 1150 && 1150 < nl + 100, "anchor shrink");
        nl = Pill.AnchorAt(1001, 1000, 200, 400); check(nl == 999, "anchor grow");
        var tr = new Timer2(); tr.Start(t0, "r"); tr.Reset(t0.AddMinutes(50));
        check(tr.Elapsed(t0.AddMinutes(60)) == 600 && tr.Active, "reset running");
        tr.Pause(t0.AddMinutes(60)); tr.Reset(t0.AddMinutes(70));
        check(tr.Elapsed(t0.AddMinutes(90)) == 0 && tr.Paused, "reset paused");
        Store.Dir = Path.Combine(Path.GetTempPath(), "TiMe_selftest_" + Guid.NewGuid().ToString("N"));
        var L = new List<Rec> { r }; Store.Save(L); L.Add(back); Store.Save(L); // 第二次走 File.Replace 路徑
        var L2 = Store.Load();
        check(L2.Count == 2 && L2[0].Name == "寫報告" && L2[1].Seconds == 3600, "store roundtrip");
        var tmS = new Timer2(); tmS.Start(t0, "x"); tmS.Pause(t0.AddMinutes(10)); Store.SaveState(tmS);
        var tmL = new Timer2(); Store.LoadState(tmL);
        check(tmL.Active && tmL.Paused && tmL.Elapsed(t0.AddDays(1)) == 600 && tmL.Name == "x", "state roundtrip");
        var tmT = new Timer2(); tmT.Start(t0, "y", "c1", "abc", 3, "fun"); Store.SaveState(tmT);
        var tmU = new Timer2(); Store.LoadState(tmU);
        check(tmU.Active && tmU.Name == "y" && tmU.Cat == "c1" && tmU.TaskId == "abc" && tmU.Step == 3 && tmU.Kind == "fun", "state roundtrip task");
        File.WriteAllText(Path.Combine(Store.Dir, "state.tsv"), Rec.FmtTime(t0) + "\t60\t\told", Encoding.UTF8);
        var tmO = new Timer2(); Store.LoadState(tmO);
        check(tmO.Active && tmO.Name == "old" && tmO.Cat == "" && tmO.TaskId == "" && tmO.Step == -1 && tmO.Kind == "work", "state old 4-field");
        // 設定：存取、舊版 pos.txt 搬家、值被改壞時退回預設
        Settings.Reset(); Settings.FontName = "Consolas"; Settings.Mirror = true; Settings.Tint = 0.3f; Settings.Seconds = 2; Settings.X = 640; Settings.Y = 30; Settings.HasPos = true; Settings.Save();
        Settings.Reset(); Settings.HasPos = false; Settings.Load();
        check(Settings.FontName == "Consolas" && Settings.Mirror && Math.Abs(Settings.Tint - 0.3f) < 1e-4 && Settings.Seconds == 2 && Settings.X == 640 && Settings.Y == 30 && Settings.HasPos && Settings.Notify, "settings roundtrip");
        File.WriteAllText(Path.Combine(Store.Dir, "settings.ini"), "tint=99" + (char)10 + "seconds=zzz" + (char)10 + "zoom=-4" + (char)10 + "bogus" + (char)10 + "language=7");
        Settings.Load(); check(Settings.Tint == 0.6f && Settings.Seconds == 0 && Settings.Zoom == 0.6f && Settings.Language == 2 && !Settings.Mirror, "settings clamp bad values");
        File.Delete(Path.Combine(Store.Dir, "settings.ini")); File.WriteAllText(Path.Combine(Store.Dir, "pos.txt"), "812,44,1.4");
        Settings.Load(); check(Settings.HasPos && Settings.X == 812 && Settings.Y == 44 && Math.Abs(Settings.Zoom - 1.4f) < 1e-4, "settings migrate pos.txt");
        Settings.Reset(); Settings.WorkOn = false; Settings.WorkApps["a=b;c.exe"] = new List<string> { "x;y=z\\" }; Settings.WorkApps["blender.exe"] = new List<string> { "3D", "2D" };
        Settings.IdleMin = 9; Settings.SwitchAway = false; Settings.FunOn = false; Settings.FunSites = new List<string> { "You;Tube", "a=b" }; Settings.FunMin = 7; Settings.FunPerDay = 4; Settings.Events = true; Settings.Save();
        Settings.Reset(); Settings.Load();
        check(!Settings.WorkOn && Settings.WorkApps.Count == 2 && string.Join("|", Settings.WorkApps["a=b;c.exe"].ToArray()) == "x;y=z\\" && string.Join("|", Settings.WorkApps["blender.exe"].ToArray()) == "3D|2D" && Settings.IdleMin == 9 && !Settings.SwitchAway && !Settings.FunOn
            && Settings.FunSites.Count == 2 && Settings.FunSites[0] == "You;Tube" && Settings.FunSites[1] == "a=b" && Settings.FunMin == 7 && Settings.FunPerDay == 4 && Settings.Events, "settings roundtrip reminders");
        File.WriteAllText(Path.Combine(Store.Dir, "settings.ini"), "idlemin=999" + (char)10 + "funmin=0" + (char)10 + "funperday=99");
        Settings.Load(); check(Settings.IdleMin == 120 && Settings.FunMin == 1 && Settings.FunPerDay == 50, "settings clamp reminders high");
        File.WriteAllText(Path.Combine(Store.Dir, "settings.ini"), "idlemin=0" + (char)10 + "funmin=500" + (char)10 + "funperday=-3");
        Settings.Load(); check(Settings.IdleMin == 1 && Settings.FunMin == 120 && Settings.FunPerDay == 0 && Settings.WorkOn && Settings.FunOn && Settings.FunSites.Count == 2, "settings clamp reminders low and defaults");
        {
            var oldList = SettingsForm.ListApps; SettingsForm.ListApps = delegate { return new List<OpenApp> { new OpenApp { Exe = "a.exe" }, new OpenApp { Exe = "b.exe" } }; };
            Settings.Reset(); var rf = new SettingsForm(delegate(string k) { }, delegate { return false; }, delegate(bool on) { });
            rf.SelectTab(3); int rows0 = rf.ReminderRows; // 工作程式開關 + 2 個程式 + 離開座位 + 切走 + 娛樂 + 加入程式 + 2 個網站 + 加入網站 + 2 子列 + 行程
            Func<bool> tidy = delegate { return rf.ReminderHeight == (int)Math.Round(rf.ReminderRows * 50 * Pill.Dpi) || Math.Abs(rf.ReminderHeight - rf.ReminderRows * 50 * Pill.Dpi) < rf.ReminderRows + 1; };
            Settings.WorkOn = false; Settings.FunOn = false; rf.RebuildReminders(); int rows1 = rf.ReminderRows; bool tidy1 = tidy();
            Settings.WorkOn = true; Settings.FunOn = true; rf.RebuildReminders();
            check(rows0 == 13 && rows1 == 5 && rf.ReminderRows == 13 && tidy1 && tidy(), "reminders page rebuild rows and height");
            rf.Dispose(); SettingsForm.ListApps = oldList; Settings.Reset();
        }
        Settings.Reset();
        // 版面：向右展開，按鈕由左而右、都在時間右邊；向左展開則完全鏡射、都在時間左邊，且都在膠囊內
        var lp = new Pill(); lp.SetZoom(1f); lp.Seconds = 3725;
        for (int i = 0; i < 5; i++) lp.Buttons.Add(new Pill.Btn { Glyph = "x", Tip = "", Kind = 0, Do = delegate { } });
        lp.Preview(1, 0, Color.White, -1);
        bool good = true; for (int i = 0; i < 5; i++) good &= lp.Buttons[i].R.Left >= 0 && lp.Buttons[i].R.Right <= lp.Width && (i == 0 || lp.Buttons[i].R.Left > lp.Buttons[i - 1].R.Left);
        int rw = lp.Width; check(good, "layout right");
        Settings.Mirror = true; lp.Restyle(); lp.Preview(1, 0, Color.White, -1);
        good = lp.Width == rw; for (int i = 0; i < 5; i++) good &= lp.Buttons[i].R.Left >= 0 && lp.Buttons[i].R.Right <= lp.Width && (i == 0 || lp.Buttons[i].R.Left < lp.Buttons[i - 1].R.Left);
        check(good, "layout mirrored");
        int rr = lp.Right; lp.Preview(0, 0, Color.White, -1); check(lp.Right == rr, "mirror keeps right edge when collapsing");
        Settings.Reset();
        Source.SelfTest(check);
        NudgeEngine.SelfTest(check);
        check(Watch.QuietFor(3) && Watch.QuietFor(4) && !Watch.QuietFor(1) && !Watch.QuietFor(2) && !Watch.QuietFor(5) && !Watch.QuietFor(6) && !Watch.QuietFor(7), "watch quiet only D3D full screen and presentation");
        var gd = new SrcDay(); gd.Cats.Add("A"); gd.Cats.Add("B");
        gd.Tasks.Add(new SrcTask { Id = "1", Cat = "A", Plan = "2026-12-15" }); gd.Tasks.Add(new SrcTask { Id = "2", Cat = "A" });
        gd.Tasks.Add(new SrcTask { Id = "3", Cat = "B", Plan = "2026-12-16" }); gd.Tasks.Add(new SrcTask { Id = "4", Cat = "B", Plan = "2026-12-15" });
        gd.Tasks.Add(new SrcTask { Id = "5", Cat = "C" });
        var gday = new DateTime(2026, 12, 15); Func<string, int, Rec> gr = (id, ago) => new Rec { TaskId = id, Start = gday.AddDays(-ago).AddHours(9) };
        Func<List<Rec>, string> ids = rl => { var o = ""; foreach (var g in Ask.Groups(gd, gday, rl)) { o += "[" + g.Key + "]"; foreach (var x in g.Value) o += x.Id; } return o; };
        string gh = "[" + gday.ToString(Lang.T("M月d日", "MMM d"), Lang.Culture) + "]", gn = "[" + Lang.T("最近", "Recent") + "][]"; // 測試當天剛好是這天時標題會是「今天」
        if (DateTime.Today == gday) gh = "[" + Lang.T("今天", "Today") + "]";
        check(ids(null) == gh + "[A]1[B]4", "ask groups: planned today only");
        check(ids(new List<Rec> { gr("5", 0), gr("2", 7), gr("3", 1), gr("1", 1), gr("gone", 1) }) == gh + "[A]1[B]4[C]5" + gn + "32", "ask groups: timed today, recent newest first, no repeats");
        check(ids(new List<Rec> { gr("2", 8) }) == gh + "[A]1[B]4", "ask groups: older than 7 days");
        for (int i = 6; i < 10; i++) gd.Tasks.Add(new SrcTask { Id = i.ToString(), Title = "Draft Page " + i, Cat = "C" });
        check(ids(new List<Rec> { gr("6", 4), gr("7", 3), gr("8", 2), gr("9", 1) }) == gh + "[A]1[B]4" + gn + "987", "ask groups: at most 3 recent");
        var gs = Ask.Search(gd, " page  draft ", gday, new List<Rec> { gr("8", 0) });
        check(gs.Count == 4 && gs[0].Id == "8" && gs[1].Id == "6", "ask search: every word, any case, today first");
        check(Ask.Search(gd, "zzz", gday, null).Count == 0 && Ask.Search(null, "a", gday, null).Count == 0 && Ask.Search(gd, "b", gday, null).Count == 2, "ask search: none, category");
        check(Ask.Groups(null, gday, null).Count == 0 && Ask.Groups(new SrcDay(), gday, null).Count == 0, "ask groups empty");
        check(TaskRow.Measure(new string('長', 60), "", 300) > TaskRow.Measure("a", "", 300) && TaskRow.Measure("a", "n", 300) > TaskRow.Measure("a", "", 300), "task row grows instead of cutting the name");
        TextBox sb; Ask.Tasks = gd; Ask.Recs = null; Ask.Picked = null;
        using (var sf = Ask.Build("t", "", "ok", 1, "", out sb))
        {
            TaskList tl = null; foreach (Control c in sf.Controls) if (c is TaskList) tl = (TaskList)c;
            sb.Text = "page 7"; check(!tl.PickSelected() && Ask.Picked == null, "ask search: typed text wins until a row is selected");
            var gd2 = new SrcDay(); gd2.Tasks.Add(new SrcTask { Id = "n", Title = "Draft Page 70" }); gd2.Tasks.Add(gd.Tasks.Find(x => x.Id == "7"));
            tl.Select(0); tl.Reload(gd2); sb.Text = "page 70"; tl.Select(0); check(tl.PickSelected() && Ask.Picked.Id == "n", "refresh shows new tasks");
            sb.Text = "page 7"; tl.Select(1); tl.Reload(gd); check(tl.PickSelected() && Ask.Picked.Id == "7", "refresh keeps search and selection");
            tl.Select(0); check(tl.PickSelected() && Ask.Picked != null && Ask.Picked.Id == "7", "ask search: selected row is picked");
        }
        Ask.Tasks = null; Ask.Picked = null; Ask.PickedCat = "";
        Directory.Delete(Store.Dir, true);
        Console.WriteLine(fail == 0 ? "SELFTEST OK" : "SELFTEST FAILED " + fail);
        return fail == 0 ? 0 : 1;
    }

    [DllImport("user32.dll")] static extern bool AllowSetForegroundWindow(int pid);
    [DllImport("user32.dll")] static extern bool SetProcessDPIAware();
    [DllImport("user32.dll")] static extern bool PrintWindow(IntPtr h, IntPtr hdc, uint flags);

    [STAThread]
    // 通知執行中的 TiMe 存圖，等它寫好再回報路徑（exit 0 成功）
    static int Snap()
    {
        var t0 = File.Exists(App.SnapPath) ? File.GetLastWriteTimeUtc(App.SnapPath) : DateTime.MinValue;
        try { File.Delete(App.SnapPath + ".txt"); EventWaitHandle.OpenExisting(App.SnapEventName).Set(); } catch { Console.WriteLine("TiMe is not running"); return 1; }
        for (int i = 0; i < 50; i++)
        {
            Thread.Sleep(100);
            if (File.Exists(App.SnapPath + ".txt")) { Console.WriteLine(File.ReadAllText(App.SnapPath + ".txt")); return 1; }
            if (File.Exists(App.SnapPath) && File.GetLastWriteTimeUtc(App.SnapPath) > t0) { Console.WriteLine(App.SnapPath); return 0; }
        }
        Console.WriteLine("timeout"); return 1;
    }
    static int Main(string[] args)
    {
        var al = new List<string>(args); int li = al.IndexOf("--lang");
        int forceZh = -1; // --lang 蓋過設定裡的語言
        if (li >= 0 && li + 1 < al.Count) { forceZh = al[li + 1] == "zh" ? 1 : 0; Lang.Zh = forceZh == 1; al.RemoveRange(li, 2); args = al.ToArray(); }
        if (args.Length > 0 && args[0] == "--selftest") return SelfTest();
        if (args.Length > 1 && args[0] == "--render") { Render(args[1]); return 0; }
        if (args.Length > 1 && args[0] == "--demo") { Demo.Run(args[1]); return 0; }
        if (args.Length > 0 && args[0] == "--snap") return Snap(); // 除錯：把執行中的膠囊存成圖
        bool created;
        using (var mx = new Mutex(true, "TiMe_single_instance", out created))
        {
            if (!created)
            {
                // 已在執行：叫原本那個把面板跳出來
                // 使用者剛點的這個程式有「搶前景」權限，先讓給原本那個，面板才不會被蓋住
                AllowSetForegroundWindow(-1);
                try { EventWaitHandle.OpenExisting(App.ShowEventName).Set(); } catch { }
                return 0;
            }
            // 第一次執行預設開機啟動；之後尊重使用者的開關，只更新 exe 路徑
            string mark = Path.Combine(Store.Dir, "autostart_set");
            if (!File.Exists(mark)) { SetAutostart(true); Directory.CreateDirectory(Store.Dir); File.WriteAllText(mark, "1"); }
            else if (IsAutostart()) SetAutostart(true);
            Settings.Load(); if (forceZh >= 0) Lang.Zh = forceZh == 1;
            SetProcessDPIAware(); // 以實際像素繪製，玻璃與文字才清晰
            using (var sg = Graphics.FromHwnd(IntPtr.Zero)) Pill.Dpi = sg.DpiX / 96f;
            Application.EnableVisualStyles();
            bool boot = args.Length > 0 && args[0] == "--autostart"; // 開機自動啟動時不跳面板
            Application.Run(new App(!boot));
        }
        if (App.Relaunch) System.Diagnostics.Process.Start(Application.ExecutablePath, "--autostart"); // 放掉單一執行個體的鎖之後才開
        return 0;
    }
}