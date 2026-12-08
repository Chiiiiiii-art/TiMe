// tiglass.dll 的 C# 介面（native/tiglass.cpp）。Shape / Material 的欄位順序必須與
// vendor/liquid-glass-windows/lib/include/liquidglass.h 的 lg::Shape / lg::Material 一致。
using System;
using System.Runtime.InteropServices;
using System.Text;

namespace LiquidGlass
{
    [StructLayout(LayoutKind.Sequential)]
    public struct Shape
    {
        public float X, Y, HalfWidth, HalfHeight, Radius, CornerExponent, Merge, Frost, Tint, Refraction, Magnify, Press, Bezel, Polarity, Rim, Dispersion;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct Material
    {
        public float Refraction, Falloff, Dispersion, Bezel, Tint, Saturation, Specular, Shadow;
        public float AccentR, AccentG, AccentB, AccentAmount;
        public float InkR, InkG, InkB;
        public float LightX, LightY;
        public float PointerX, PointerY;
        public int RefractionModel;
        public float Ior, Thickness, EdgeDarkening;
        public float DarkTintR, DarkTintG, DarkTintB;
        public float LightTintR, LightTintG, LightTintB;
    }

    public sealed class Host : IDisposable
    {
        IntPtr h;
        public Host(IntPtr hwnd)
        {
            h = tg_create(hwnd);
            if (h == IntPtr.Zero) throw new InvalidOperationException("tiglass: " + LastError());
        }
        public static void Defaults(out Shape s, out Material m) { tg_defaults(out s, out m); }
        public void SetOverlay(IntPtr px, int w, int hgt, int stride) { Check(tg_set_overlay(h, px, w, hgt, stride)); }
        // 回傳 true = 這次有畫
        public bool Frame(Shape[] shapes, ref Material m, float frost, float scale, bool force)
        {
            int r = tg_frame(h, shapes, shapes.Length, ref m, frost, scale, force ? 1 : 0);
            Check(r); return r == 1;
        }
        // 離屏：背景 bg（BGRA）上畫玻璃，結果寫入 outPx；overlay 為 premultiplied BGRA 或 null
        public static void Offscreen(byte[] bg, byte[] overlay, int w, int hgt, Shape[] shapes, ref Material m, float frost, float scale, byte[] outPx)
        {
            Check(tg_offscreen(bg, overlay, w, hgt, shapes, shapes.Length, ref m, frost, scale, outPx));
        }
        public void Dispose() { if (h != IntPtr.Zero) tg_destroy(h); h = IntPtr.Zero; }
        static void Check(int r) { if (r < 0) throw new InvalidOperationException("tiglass: " + LastError()); }

        const string Dll = "tiglass.dll";
        [DllImport(Dll)] static extern IntPtr tg_create(IntPtr hwnd);
        [DllImport(Dll)] static extern void tg_destroy(IntPtr h);
        [DllImport(Dll)] static extern void tg_defaults(out Shape s, out Material m);
        [DllImport(Dll)] static extern int tg_set_overlay(IntPtr h, IntPtr px, int w, int hgt, int stride);
        [DllImport(Dll)] static extern int tg_frame(IntPtr h, Shape[] shapes, int count, ref Material m, float frost, float scale, int force);
        [DllImport(Dll)] static extern IntPtr tg_last_error();
        [DllImport(Dll)] static extern int tg_offscreen(byte[] bg, byte[] overlay, int w, int hgt, Shape[] shapes, int count, ref Material m, float frost, float scale, byte[] outPx);
        static string LastError()
        {
            IntPtr p = tg_last_error(); if (p == IntPtr.Zero) return "";
            int n = 0; while (Marshal.ReadByte(p, n) != 0) n++;
            var b = new byte[n]; Marshal.Copy(p, b, 0, n); return Encoding.UTF8.GetString(b);
        }
    }
}
