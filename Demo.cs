// 宣傳影片與 logo 的離屏渲染（TiMe.exe --demo <資料夾>）。
// 背景是程式畫的桌布，膠囊用真正的擬態玻璃渲染器（tiglass.dll tg_offscreen）畫上去，
// 每格存成 PNG，再用 ffmpeg 合成影片。完全不碰螢幕、不移動滑鼠。
// 視覺風格：瑞士編排（Swiss editorial）。12 欄細線網格、超大緊排無襯線字貼齊欄線、小編號，不加裝飾。
using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Drawing.Text;
using System.IO;
using System.Runtime.InteropServices;

static class Demo
{
    const int W = 1920, H = 1080, Fps = 30;
    const int Margin = 120, Cols = 12;
    static float Col(int i) { return Margin + i * (W - 2f * Margin) / Cols; } // 第 i 條欄線的 x

    static float Clamp(float x) { return Math.Max(0f, Math.Min(1f, x)); }
    static float Smooth(float x) { x = Clamp(x); return x * x * (3 - 2 * x); }
    static float Lerp(float a, float b, float t) { return a + (b - a) * t; }
    static float OutExpo(float x) { x = Clamp(x); return x >= 1 ? 1 : 1 - (float)Math.Pow(2, -10 * x); }
    // 欠阻尼彈簧 0→1：水滴落下後的回彈
    static float Spring(float t) { if (t <= 0) return 0; return 1 - (float)(Math.Exp(-5.5 * t) * Math.Cos(10 * t)); }

    // 底圖：鮮豔漸層色塊 + 12 欄細線網格；右側漸入夜色，示範文字深淺自動切換
    static Bitmap Wallpaper()
    {
        var bmp = new Bitmap(W, H, PixelFormat.Format32bppArgb);
        using (var g = Graphics.FromImage(bmp))
        {
            g.SmoothingMode = SmoothingMode.AntiAlias;
            using (var br = new LinearGradientBrush(new Rectangle(0, 0, W, H), Color.FromArgb(255, 238, 222), Color.FromArgb(150, 180, 255), 20f))
                g.FillRectangle(br, 0, 0, W, H);
            Blob(g, 420, 280, 460, Color.FromArgb(255, 110, 80));
            Blob(g, 980, 560, 420, Color.FromArgb(255, 60, 170));
            Blob(g, 1180, 200, 340, Color.FromArgb(255, 200, 40));
            Blob(g, 300, 900, 400, Color.FromArgb(40, 190, 255));
            Blob(g, 760, 980, 300, Color.FromArgb(120, 90, 255));
            using (var br = new LinearGradientBrush(new Rectangle(1240, 0, 420, H), Color.FromArgb(0, 12, 12, 28), Color.FromArgb(242, 12, 12, 28), 0f))
                g.FillRectangle(br, 1250, 0, 400, H);
            using (var br = new SolidBrush(Color.FromArgb(242, 12, 12, 28))) g.FillRectangle(br, 1649, 0, W - 1649, H);
            using (var pen = new Pen(Color.FromArgb(80, 255, 255, 255), 1.5f))
            {
                for (int i = 0; i <= Cols; i++) g.DrawLine(pen, Col(i), 0, Col(i), H);
                g.DrawLine(pen, 0, 96, W, 96); g.DrawLine(pen, 0, H - 96, W, H - 96);
            }
        }
        return bmp;
    }
    static void Blob(Graphics g, float cx, float cy, float r, Color c)
    {
        using (var path = new GraphicsPath())
        {
            path.AddEllipse(cx - r, cy - r, 2 * r, 2 * r);
            using (var br = new PathGradientBrush(path) { CenterColor = Color.FromArgb(210, c), SurroundColors = new[] { Color.FromArgb(0, c) } })
                g.FillPath(br, path);
        }
    }

    // 大字：由下往上遮罩滑入（像排版被揭開），兩行錯開
    static void Words(Graphics g, float t)
    {
        g.TextRenderingHint = TextRenderingHint.AntiAlias;
        using (var big = new Font("Segoe UI Black", 250f, FontStyle.Regular, GraphicsUnit.Pixel))
        using (var idx = new Font("Segoe UI Semibold", 22f, FontStyle.Regular, GraphicsUnit.Pixel))
        {
            Word(g, t, 0.15f, "focus.", big, idx, "01", Col(0) - 14, 150, false);
            Word(g, t, 0.45f, "create.", big, idx, "02", Col(Cols) + 14, 600, true);
        }
    }
    static void Word(Graphics g, float t, float start, string text, Font big, Font idx, string num, float x, float y, bool right)
    {
        float k = OutExpo((t - start) / 1.1f);
        if (k <= 0) return;
        var sf = (StringFormat)StringFormat.GenericTypographic.Clone();
        var size = g.MeasureString(text, big, PointF.Empty, sf);
        float left = right ? x - size.Width : x;
        var box = new RectangleF(left - 20, y, size.Width + 40, size.Height + 10);
        var state = g.Save();
        g.SetClip(box);
        using (var br = new SolidBrush(Color.FromArgb(240, 255, 255, 255)))
            g.DrawString(text, big, br, left, y + (1 - k) * size.Height, sf);
        g.Restore(state);
        // 編號貼齊同一條欄線、放在字形頂端上方（字型上方留白約 0.3 字高）
        using (var br = new SolidBrush(Color.FromArgb((int)(220 * Smooth((t - start - 0.4f) / 0.5f)), 255, 255, 255)))
            g.DrawString(num, idx, br, new RectangleF(Col(0), y + size.Height * 0.2f - 40, Col(Cols) - Col(0), 30),
                new StringFormat { Alignment = right ? StringAlignment.Far : StringAlignment.Near });
    }

    public static byte[] Bytes(Bitmap b, PixelFormat pf)
    {
        var d = b.LockBits(new Rectangle(0, 0, b.Width, b.Height), ImageLockMode.ReadOnly, pf);
        var px = new byte[b.Width * b.Height * 4];
        for (int y = 0; y < b.Height; y++) Marshal.Copy(d.Scan0 + y * d.Stride, px, y * b.Width * 4, b.Width * 4);
        b.UnlockBits(d); return px;
    }
    public static Bitmap FromBytes(byte[] px, int w, int h)
    {
        var b = new Bitmap(w, h, PixelFormat.Format32bppRgb);
        var d = b.LockBits(new Rectangle(0, 0, w, h), ImageLockMode.WriteOnly, PixelFormat.Format32bppRgb);
        for (int y = 0; y < h; y++) Marshal.Copy(px, y * w * 4, d.Scan0 + y * d.Stride, w * 4);
        b.UnlockBits(d); return b;
    }

    static LiquidGlass.Material Mat()
    {
        LiquidGlass.Shape s; LiquidGlass.Material m;
        LiquidGlass.Host.Defaults(out s, out m);
        m.Dispersion = 0.10f; m.Tint = 0.35f; m.Specular = 1.25f; // 跟 Pill.InitGlass 一致（logo 也用這組）
        return m;
    }
    static LiquidGlass.Shape Capsule(float x, float y, float w, float h, float dark, float press)
    {
        LiquidGlass.Shape s; LiquidGlass.Material m;
        LiquidGlass.Host.Defaults(out s, out m);
        s.X = x + w / 2; s.Y = y + h / 2; s.HalfWidth = w / 2; s.HalfHeight = h / 2; s.Radius = h / 2;
        s.Polarity = -1f + 2f * dark; s.Dispersion = 0.06f; s.Press = press;
        return s;
    }

    public static void Run(string dir)
    {
        Embedded.LoadGlass();
        Directory.CreateDirectory(dir);
        string frames = Path.Combine(dir, "frames"); Directory.CreateDirectory(frames);
        Pill.Dpi = 1f;
        var wall = Wallpaper();
        var outPx = new byte[W * H * 4];
        var mat = Mat();
        Logo(dir, null, Mat());
        mat.Dispersion = Pill.GlassDispersion; mat.Tint = Pill.GlassTint;

        var p = new Pill(); p.SetZoom(2.2f); p.Dot = Color.FromArgb(52, 199, 89);
        Action<string, int> btn = delegate(string gl, int kind) { p.Buttons.Add(new Pill.Btn { Glyph = gl, Tip = "", Kind = kind, Do = delegate { } }); };
        btn("pause", 0); btn("reset", 0); btn("check", 0); btn("x", 2); btn("more", 0);

        // 時間軸（秒）：大字揭開 0-1.5、玻璃水滴落下拉成膠囊 1.2-2.6、展開 3-7、滑進夜色 7.6-9.6、片尾 10.6-12.5
        int total = (int)(12.5f * Fps);
        float reveal = 0, vel = 0, dark = 0;
        var overlay = new Bitmap(W, H, PixelFormat.Format32bppPArgb);
        var content = new Bitmap(W, H, PixelFormat.Format32bppPArgb);
        var bgFrame = new Bitmap(W, H, PixelFormat.Format32bppArgb);
        var logo = new Bitmap(Path.Combine(dir, "logo.png"));
        p.DemoState(0, 0, -1);
        float cw = p.Width, ch = p.Height; // 收合時的膠囊大小
        float x0 = Col(5) - 20, y0 = 495;
        for (int f = 0; f < total; f++)
        {
            float t = f / (float)Fps;
            bool open = t >= 3 && t < 6.9f;
            float k = 300f, c = 2f * (float)Math.Sqrt(k) * (open ? 0.72f : 1f), dt = 1f / Fps;
            for (int i = 0; i < 8; i++) { float h = dt / 8; vel += (k * ((open ? 1 : 0) - reveal) - c * vel) * h; reveal += vel * h; }
            int hotI = t >= 3.8f && t < 6.8f ? Math.Min(4, (int)((t - 3.8f) / 0.6f)) : -1;

            float x = t < 7.6f ? x0 : Lerp(x0, Col(10) + 20, Smooth((t - 7.6f) / 2f));
            float targetDark = x > 1380 ? 1 : 0; dark += (targetDark - dark) * 0.12f;
            p.Seconds = 3725 + (long)t;
            p.DemoState(reveal, dark, hotI);

            using (var g = Graphics.FromImage(bgFrame)) { g.DrawImageUnscaled(wall, 0, 0); g.SmoothingMode = SmoothingMode.AntiAlias; Words(g, t); }
            var bg = Bytes(bgFrame, PixelFormat.Format32bppArgb);

            // 進場：一滴玻璃從上方落下、彈一下，再橫向拉成膠囊，內容最後淡入
            float drop = Spring((t - 1.2f) * 1.1f), stretch = OutExpo((t - 1.75f) / 0.8f), fade = Smooth((t - 2.05f) / 0.45f);
            float sw = Lerp(ch, p.Width, stretch), sh = ch * Clamp(drop * 1.4f);
            float cy = y0 + ch / 2 - (1 - Math.Min(1f, drop)) * 140;
            float cx = x + Lerp(ch / 2, p.Width / 2f, stretch);
            if (t >= 2.6f) { sw = p.Width; sh = ch; cy = y0 + ch / 2; cx = x + p.Width / 2f; }

            using (var g = Graphics.FromImage(content)) { g.Clear(Color.Transparent); g.TranslateTransform(x, y0); p.DrawOverlay(g); }
            using (var g = Graphics.FromImage(overlay))
            {
                g.Clear(Color.Transparent);
                if (fade > 0)
                {
                    var ia = new ImageAttributes(); ia.SetColorMatrix(new ColorMatrix { Matrix33 = fade });
                    g.DrawImage(content, new Rectangle(0, 0, W, H), 0, 0, W, H, GraphicsUnit.Pixel, ia);
                }
            }
            var ov = Bytes(overlay, PixelFormat.Format32bppPArgb);
            var shapes = sh < 2 ? new LiquidGlass.Shape[0] : new[] { Capsule(cx - sw / 2, cy - sh / 2, sw, sh, dark, reveal > 0.5f ? 0.6f : 0f) };
            if (shapes.Length > 0) { var s0 = shapes[0]; s0.Dispersion = Pill.ShapeDispersion; shapes[0] = s0; }
            mat.PointerX = hotI >= 0 ? x + p.Buttons[hotI].R.X + p.Buttons[hotI].R.Width / 2f : cx;
            mat.PointerY = y0 + ch / 2f;
            LiquidGlass.Host.Offscreen(bg, ov, W, H, shapes, ref mat, 0.18f, 1f, outPx);

            using (var frame = FromBytes(outPx, W, H))
            {
                using (var g = Graphics.FromImage(frame))
                {
                    g.SmoothingMode = SmoothingMode.AntiAlias; g.TextRenderingHint = TextRenderingHint.AntiAlias;
                    EndCard(g, Smooth((t - 10.6f) / 0.8f), logo);
                }
                frame.Save(Path.Combine(frames, "f" + f.ToString("0000") + ".png"), ImageFormat.Png);
            }
            if (f == (int)(5 * Fps)) File.Copy(Path.Combine(frames, "f" + f.ToString("0000") + ".png"), Path.Combine(dir, "hero.png"), true);
        }
    }

    static void EndCard(Graphics g, float k, Bitmap logo)
    {
        if (k <= 0) return;
        using (var br = new SolidBrush(Color.FromArgb((int)(200 * k), 10, 10, 18))) g.FillRectangle(br, 0, 0, W, H);
        var cm = new ColorMatrix { Matrix33 = k }; var ia = new ImageAttributes(); ia.SetColorMatrix(cm);
        g.InterpolationMode = InterpolationMode.HighQualityBicubic;
        g.DrawImage(logo, new Rectangle(W / 2 - 90, 170, 180, 180), 0, 0, logo.Width, logo.Height, GraphicsUnit.Pixel, ia);
        int a = (int)(255 * k);
        var sf = new StringFormat { Alignment = StringAlignment.Center };
        using (var f = new Font("Segoe UI Black", 150f, FontStyle.Regular, GraphicsUnit.Pixel))
        using (var br = new SolidBrush(Color.FromArgb(a, 255, 255, 255))) g.DrawString("TiMe", f, br, new RectangleF(0, 370, W, 220), sf);
        using (var f = new Font("Segoe UI", 46f, FontStyle.Regular, GraphicsUnit.Pixel))
        using (var br = new SolidBrush(Color.FromArgb((int)(a * 0.8f), 255, 255, 255)))
            g.DrawString("A liquid glass work timer for Windows", f, br, new RectangleF(0, 600, W, 80), sf);
    }

    // Logo：漸層方塊上的一顆玻璃圓，中間一個時鐘指針。輸出 logo.png（512）與 TiMe.ico
    static void Logo(string dir, byte[] unused, LiquidGlass.Material mat)
    {
        const int S = 512;
        var bgb = new Bitmap(S, S, PixelFormat.Format32bppArgb);
        using (var g = Graphics.FromImage(bgb))
        {
            g.SmoothingMode = SmoothingMode.AntiAlias;
            using (var br = new LinearGradientBrush(new Rectangle(0, 0, S, S), Color.FromArgb(255, 140, 90), Color.FromArgb(110, 90, 255), 45f)) g.FillRectangle(br, 0, 0, S, S);
            Blob(g, 150, 140, 200, Color.FromArgb(255, 210, 80));
            Blob(g, 380, 400, 220, Color.FromArgb(255, 70, 160));
            using (var pen = new Pen(Color.FromArgb(90, 255, 255, 255), 6f)) for (int x = -S; x < S; x += 34) g.DrawLine(pen, x, S, x + S, 0);
        }
        var ov = new Bitmap(S, S, PixelFormat.Format32bppPArgb);
        using (var g = Graphics.FromImage(ov))
        {
            g.SmoothingMode = SmoothingMode.AntiAlias; g.Clear(Color.Transparent);
            using (var pen = new Pen(Color.FromArgb(29, 29, 31), 26f) { StartCap = LineCap.Round, EndCap = LineCap.Round })
            {
                g.DrawLine(pen, 256, 256, 256, 160);
                g.DrawLine(pen, 256, 256, 322, 300);
            }
            using (var br = new SolidBrush(Color.FromArgb(52, 199, 89))) g.FillEllipse(br, 238, 238, 36, 36);
        }
        var outPx = new byte[S * S * 4];
        var s = Capsule(76, 76, 360, 360, 0, 0); s.Radius = 180;
        mat.PointerX = 180; mat.PointerY = 150;
        LiquidGlass.Host.Offscreen(Bytes(bgb, PixelFormat.Format32bppArgb), Bytes(ov, PixelFormat.Format32bppPArgb), S, S, new[] { s }, ref mat, 0.18f, 2f, outPx);
        // 圓角方形外框（像 app 圖示）
        using (var full = FromBytes(outPx, S, S))
        using (var icon = new Bitmap(S, S, PixelFormat.Format32bppArgb))
        {
            using (var g = Graphics.FromImage(icon))
            {
                g.SmoothingMode = SmoothingMode.AntiAlias; g.Clear(Color.Transparent);
                using (var tb = new TextureBrush(full)) using (var path = Theme.RoundRect(new RectangleF(0, 0, S, S), 112)) g.FillPath(tb, path);
            }
            icon.Save(Path.Combine(dir, "logo.png"), ImageFormat.Png);
            using (var small = new Bitmap(icon, 256, 256)) SaveIco(small, Path.Combine(dir, "TiMe.ico"));
        }
    }

    // 單張 256x256 PNG 內嵌的 .ico（Vista 起支援）
    static void SaveIco(Bitmap b, string path)
    {
        var ms = new MemoryStream(); b.Save(ms, ImageFormat.Png); var png = ms.ToArray();
        using (var w = new BinaryWriter(File.Create(path)))
        {
            w.Write((short)0); w.Write((short)1); w.Write((short)1);
            w.Write((byte)0); w.Write((byte)0); w.Write((byte)0); w.Write((byte)0);
            w.Write((short)1); w.Write((short)32); w.Write(png.Length); w.Write(22);
            w.Write(png);
        }
    }
}
