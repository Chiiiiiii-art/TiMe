using System;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;

// 看前景視窗、閒置秒數、安靜狀態，給提醒引擎一張 Snapshot。視窗標題只留在記憶體
static class Watch
{
    [DllImport("user32.dll")] static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr h, out uint pid);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern int GetWindowText(IntPtr h, StringBuilder s, int n);
    [StructLayout(LayoutKind.Sequential)] struct LastInput { public uint Size, Time; }
    [DllImport("user32.dll")] static extern bool GetLastInputInfo(ref LastInput li);
    [DllImport("shell32.dll")] static extern int SHQueryUserNotificationState(out int state);

    static readonly string[] Browsers = { "chrome.exe", "msedge.exe", "firefox.exe", "brave.exe", "opera.exe", "vivaldi.exe" };

    // 只有全螢幕 D3D（遊戲）與簡報模式算安靜；Photoshop 全螢幕（QUNS_BUSY）照常提醒
    public static bool QuietFor(int quns) { return quns == 3 || quns == 4; }

    public static Snapshot Take()
    {
        var s = new Snapshot { Now = DateTime.Now };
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
