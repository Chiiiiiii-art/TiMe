using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;

class OpenApp { public string Exe = "", Path = ""; }

// 看前景視窗、閒置秒數、安靜狀態，給提醒引擎一張 Snapshot。視窗標題只留在記憶體
static class Watch
{
    [DllImport("user32.dll")] static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr h, out uint pid);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern int GetWindowText(IntPtr h, StringBuilder s, int n);
    [StructLayout(LayoutKind.Sequential)] struct LastInput { public uint Size, Time; }
    [DllImport("user32.dll")] static extern bool GetLastInputInfo(ref LastInput li);
    [DllImport("shell32.dll")] static extern int SHQueryUserNotificationState(out int state);

    [DllImport("powrprof.dll")] static extern uint CallNtPowerInformation(int level, IntPtr inBuf, uint inLen, out uint state, uint outLen);
    // 有程式要求螢幕保持開著（瀏覽器播影片時會這樣做）
    static bool MediaPlaying() { uint st; try { return CallNtPowerInformation(16, IntPtr.Zero, 0, out st, 4) == 0 && (st & 2) != 0; } catch { return false; } } // SystemExecutionState、ES_DISPLAY_REQUIRED

    delegate bool EnumProc(IntPtr h, IntPtr l);
    [DllImport("user32.dll")] static extern bool EnumWindows(EnumProc p, IntPtr l);
    [DllImport("user32.dll")] static extern bool IsWindowVisible(IntPtr h);
    [DllImport("user32.dll")] static extern IntPtr GetWindow(IntPtr h, uint cmd);
    [DllImport("user32.dll")] static extern int GetWindowTextLength(IntPtr h);
    [DllImport("user32.dll", EntryPoint = "GetWindowLong")] static extern int GetWindowLong(IntPtr h, int i);

    // 目前開著的視窗屬於哪些程式（只取 exe 名與路徑，視窗標題不保留）
    public static List<OpenApp> OpenApps()
    {
        var res = new List<OpenApp>(); var seen = new HashSet<string>();
        int me = Process.GetCurrentProcess().Id;
        EnumWindows(delegate(IntPtr h, IntPtr l)
        {
            try
            {
                if (!IsWindowVisible(h) || GetWindow(h, 4) != IntPtr.Zero || GetWindowTextLength(h) == 0 || (GetWindowLong(h, -20) & 0x80) != 0) return true; // 要有標題、無擁有者、非工具視窗
                uint pid; GetWindowThreadProcessId(h, out pid);
                if (pid == 0 || pid == me) return true;
                using (var p = Process.GetProcessById((int)pid))
                {
                    string exe = (p.ProcessName + ".exe").ToLowerInvariant(); if (!seen.Add(exe)) return true;
                    string path = ""; try { path = p.MainModule.FileName; } catch { } // 系統程式拿不到路徑，只是沒有圖示
                    res.Add(new OpenApp { Exe = exe, Path = path });
                }
            }
            catch { }
            return true;
        }, IntPtr.Zero);
        return res;
    }

    static readonly string[] Browsers = { "chrome.exe", "msedge.exe", "firefox.exe", "brave.exe", "opera.exe", "vivaldi.exe" };

    // 有沒有瀏覽器視窗的標題含這個網站（含背景與最小化的視窗；只看得到各視窗目前的分頁）
    static bool SiteOpen(string site)
    {
        bool found = false;
        EnumWindows(delegate(IntPtr h, IntPtr l)
        {
            try
            {
                if (!IsWindowVisible(h)) return true;
                var sb = new StringBuilder(512); GetWindowText(h, sb, sb.Capacity);
                if (sb.ToString().IndexOf(site, StringComparison.OrdinalIgnoreCase) < 0) return true;
                uint pid; GetWindowThreadProcessId(h, out pid);
                using (var p = Process.GetProcessById((int)pid)) found = Array.IndexOf(Browsers, (p.ProcessName + ".exe").ToLowerInvariant()) >= 0;
            }
            catch { }
            return !found;
        }, IntPtr.Zero);
        return found;
    }

    // 只有全螢幕 D3D（遊戲）與簡報模式算安靜；Photoshop 全螢幕（QUNS_BUSY）照常提醒
    public static bool QuietFor(int quns) { return quns == 3 || quns == 4; }

    public static Snapshot Take()
    {
        var s = new Snapshot { Now = DateTime.Now, Media = MediaPlaying(), SiteOpen = SiteOpen };
        try
        {
            IntPtr h = GetForegroundWindow();
            uint pid; GetWindowThreadProcessId(h, out pid);
            if (pid != 0) using (var p = Process.GetProcessById((int)pid)) s.Exe = (p.ProcessName + ".exe").ToLowerInvariant();
            var sb = new StringBuilder(512); GetWindowText(h, sb, sb.Capacity); s.Title = sb.ToString();
        }
        catch { } // 程式剛關掉等：當成沒有前景程式
        s.Browser = Array.IndexOf(Browsers, s.Exe) >= 0;
        var li = new LastInput { Size = 8 };
        if (GetLastInputInfo(ref li)) s.IdleSec = (int)(unchecked((uint)Environment.TickCount - li.Time) / 1000);
        int q;
        try { if (SHQueryUserNotificationState(out q) == 0) s.Quiet = QuietFor(q); } catch { }
        return s;
    }
}
