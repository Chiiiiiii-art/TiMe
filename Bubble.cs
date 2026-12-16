using System;
using System.Drawing;
using System.Windows.Forms;

// 提醒氣泡：膠囊旁冒出，不搶焦點；標題一行＋最多兩鈕（右＝主鈕）。8 秒後自己收，不回答（不理它由引擎判斷）
class Bubble : Sheet
{
    const int WS_EX_TOOLWINDOW = 0x80, WS_EX_NOACTIVATE = 0x8000000, WS_EX_TOPMOST = 0x8;
    static Bubble cur; // 一次一個，新的取代舊的
    string title, left, right;
    Rectangle rl, rr, rt; int hot = -1;
    Action<bool> answer;
    System.Windows.Forms.Timer hide = new System.Windows.Forms.Timer { Interval = 8000 };
    const TextFormatFlags TF = TextFormatFlags.WordBreak | TextFormatFlags.NoPrefix;
    Font tf = Theme.UI(10.5f, FontStyle.Bold), bf = Theme.UI(10f), bfb = Theme.UI(10f, FontStyle.Bold);

    public Bubble(string title, string left, string right)
    {
        this.title = title; this.left = left; this.right = right;
        DoubleBuffered = true; Cursor = Cursors.Default;
        hide.Tick += delegate { hide.Stop(); Vanish(); };
        float d = Pill.Dpi; int P = (int)(14 * d), gap = (int)(8 * d), bh = (int)(30 * d), maxT = (int)(300 * d);
        int one = TextRenderer.MeasureText(title, tf).Width;
        var ts = one <= maxT ? new Size(one, TextRenderer.MeasureText("A", tf).Height) : new Size(maxT, TextRenderer.MeasureText("A\nA", tf).Height); // 標題最多兩行
        int wl = left == null ? 0 : Math.Max((int)(72 * d), TextRenderer.MeasureText(left, bf).Width + (int)(28 * d));
        int wr = Math.Max((int)(72 * d), TextRenderer.MeasureText(right, bfb).Width + (int)(28 * d));
        int W = Math.Max(ts.Width, wl + (wl > 0 ? gap : 0) + wr) + 2 * P;
        rt = new Rectangle(P, P, W - 2 * P, ts.Height);
        int y = rt.Bottom + (int)(12 * d);
        rr = new Rectangle(W - P - wr, y, wr, bh);
        rl = left == null ? Rectangle.Empty : new Rectangle(rr.Left - gap - wl, y, wl, bh);
        ClientSize = new Size(W, y + bh + P);
    }

    protected override CreateParams CreateParams
    {
        get { var cp = base.CreateParams; cp.ExStyle |= WS_EX_TOOLWINDOW | WS_EX_NOACTIVATE | WS_EX_TOPMOST; return cp; }
    }
    protected override bool ShowWithoutActivation { get { return true; } }
    protected override void WndProc(ref Message m)
    {
        if (m.Msg == 0x21) { m.Result = (IntPtr)3; return; } // WM_MOUSEACTIVATE → MA_NOACTIVATE
        base.WndProc(ref m);
        if (m.Msg == 0x84 && m.Result == (IntPtr)2) m.Result = (IntPtr)1; // 氣泡不拖，按鈕要收得到點擊
    }

    public static void Show(Pill anchor, string title, string left, string right, Action<bool> answer)
    {
        Dismiss();
        var b = new Bubble(title, left, right); b.answer = answer;
        b.StartPosition = FormStartPosition.Manual; b.Location = b.Beside(anchor.PillBounds);
        b.home = b.Location; b.dy = b.Top > anchor.PillBounds.Top ? -(int)(8 * Pill.Dpi) : (int)(8 * Pill.Dpi); // 從膠囊那一側冒出來
        cur = b; b.Show(); b.hide.Start();
    }
    Point home; int dy;
    protected override void Fade(float v) { base.Fade(v); if (home != Point.Empty) Location = new Point(home.X, home.Y + (int)Math.Round(dy * (1 - v))); }
    public static void Dismiss() { if (cur != null && !cur.IsDisposed) cur.Close(); cur = null; }

    // 膠囊下方（沒空間就上方），對齊膠囊不動的那一側：向左展開時靠右對齊
    Point Beside(Rectangle p)
    {
        var wa = Screen.FromRectangle(p).WorkingArea; int g = (int)(6 * Pill.Dpi);
        int y = p.Bottom + g; if (y + Height > wa.Bottom) y = p.Top - g - Height;
        int x = Settings.Mirror ? p.Right - Width : p.Left;
        return new Point(Math.Max(wa.Left, Math.Min(x, wa.Right - Width)), Math.Max(wa.Top, y));
    }

    protected override void OnPaint(PaintEventArgs e) { Draw(e.Graphics); }
    // --render 用：只畫內容（離屏時系統標題列還在，DrawToBitmap 會蓋住標題）
    public Bitmap Picture()
    {
        var b = new Bitmap(ClientSize.Width, ClientSize.Height);
        using (var g = Graphics.FromImage(b)) { g.Clear(BackColor); Draw(g); }
        return b;
    }
    void Draw(Graphics g)
    {
        g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
        TextRenderer.DrawText(g, title, tf, rt, Theme.Text, TF);
        if (left != null) DrawBtn(g, rl, left, false, hot == 0);
        DrawBtn(g, rr, right, true, hot == 1);
    }
    void DrawBtn(Graphics g, Rectangle r, string text, bool primary, bool over)
    {
        Color bg = primary ? Theme.Accent : Theme.Control;
        if (over) bg = Theme.Mix(bg, Color.Black, 0.06f);
        Theme.Fill(g, new RectangleF(r.X, r.Y, r.Width, r.Height), 8 * Pill.Dpi, bg);
        TextRenderer.DrawText(g, text, primary ? bfb : bf, r, primary ? Color.White : Theme.Text, Theme.Center | TextFormatFlags.EndEllipsis);
    }
    int Hit(Point p) { return left != null && rl.Contains(p) ? 0 : rr.Contains(p) ? 1 : -1; }
    protected override void OnMouseMove(MouseEventArgs e)
    {
        int h = Hit(e.Location); if (h == hot) return;
        hot = h; Cursor = h >= 0 ? Cursors.Hand : Cursors.Default; Invalidate();
    }
    public static bool Hovered { get { return cur != null && !cur.IsDisposed && cur.over; } }
    bool over;
    // 游標在氣泡上不收；離開後留 3 秒（比引擎兩拍的判定誤差短，確保引擎不會比氣泡早放棄）
    protected override void OnMouseEnter(EventArgs e) { over = true; hide.Stop(); base.OnMouseEnter(e); }
    protected override void OnMouseLeave(EventArgs e) { over = false; hot = -1; Invalidate(); hide.Interval = 3000; hide.Stop(); hide.Start(); base.OnMouseLeave(e); }
    protected override void OnMouseUp(MouseEventArgs e)
    {
        int h = e.Button == MouseButtons.Left ? Hit(e.Location) : -1;
        if (h < 0) return;
        var a = answer; answer = null; Vanish();
        if (a != null) a(h == 1);
    }
    protected override void OnFormClosed(FormClosedEventArgs e) { hide.Stop(); hide.Dispose(); if (cur == this) cur = null; base.OnFormClosed(e); }
}
