// 單一 exe：tiglass.dll 以資源嵌在 exe 裡，啟動時解到 %LOCALAPPDATA%\TiMe\glass\<hash>\ 再載入。
// 更新：從 GitHub Releases 抓最新的 TiMe.exe，換掉自己，重新啟動後生效。
using System;
using System.IO;
using System.Net;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Threading;
using System.Windows.Forms;

static class Embedded
{
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] static extern IntPtr LoadLibrary(string path);

    // 載入成功後，[DllImport("tiglass.dll")] 會直接用這個已載入的模組
    public static bool LoadGlass()
    {
        try
        {
            using (var s = typeof(Embedded).Assembly.GetManifestResourceStream("tiglass.dll"))
            {
                if (s == null) return false;
                var bytes = new byte[s.Length]; s.Read(bytes, 0, bytes.Length);
                string hash;
                using (var sha = SHA256.Create()) hash = BitConverter.ToString(sha.ComputeHash(bytes), 0, 8).Replace("-", "");
                // 每個版本一個資料夾：舊版還在執行時鎖著舊檔也不衝突
                string dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "TiMe", "glass", hash);
                string path = Path.Combine(dir, "tiglass.dll");
                if (!File.Exists(path) || new FileInfo(path).Length != bytes.Length)
                {
                    Directory.CreateDirectory(dir);
                    string tmp = path + "." + Guid.NewGuid().ToString("N");
                    File.WriteAllBytes(tmp, bytes);
                    try { File.Move(tmp, path); } catch { File.Delete(tmp); } // 另一個程序剛好先寫好
                }
                return LoadLibrary(path) != IntPtr.Zero;
            }
        }
        catch { return false; }
    }
}

static class Updater
{
    public const string Version = "1.4.0";
    const string Api = "https://api.github.com/repos/Chiiiiiii-art/TiMe/releases/latest";

    static readonly string Exe = Application.ExecutablePath, OldPath = Exe + ".old";
    public static volatile string Ready; // 已換好、等重新啟動的版本
    public static Action Restart;        // 由 App 設定
    static readonly object gate = new object();

    // 在背景檢查；有新版就下載並換掉 exe。回呼（已換好的新版本或 null, 有沒有檢查成功），在背景執行緒
    public static void Check(Action<string, bool> done)
    {
        new Thread(delegate()
        {
            bool ok = true;
            lock (gate)
                if (Ready == null)
                {
                    CleanOld();
                    try { Ready = Run(); } catch { ok = false; } // 沒網路、被限流：下次再試
                }
            done(Ready, ok);
        }) { IsBackground = true }.Start();
    }
    // 上次更新留下的舊檔
    public static void CleanOld() { try { if (File.Exists(OldPath)) File.Delete(OldPath); } catch { } }

    static string Run()
    {
        ServicePointManager.SecurityProtocol = SecurityProtocolType.Tls12;
        string json;
        using (var wc = Client()) json = wc.DownloadString(Api);
        var rel = (System.Collections.Generic.Dictionary<string, object>)new System.Web.Script.Serialization.JavaScriptSerializer().DeserializeObject(json);
        string tag = ((string)rel["tag_name"]).TrimStart('v');
        if (!IsNewer(tag, Version)) return null;
        string url = null;
        foreach (System.Collections.Generic.Dictionary<string, object> a in (object[])rel["assets"])
            if ((string)a["name"] == "TiMe.exe") url = (string)a["browser_download_url"];
        if (url == null || !url.StartsWith("https://github.com/Chiiiiiii-art/TiMe/releases/download/")) return null;

        string exe = Exe, tmp = exe + ".new";
        using (var wc = Client()) wc.DownloadFile(url, tmp);
        if (new FileInfo(tmp).Length < 100000) { File.Delete(tmp); return null; } // 不是完整的 exe
        // 執行中的 exe 不能覆寫，但可以改名：舊的移開、新的放到原位
        if (File.Exists(OldPath)) File.Delete(OldPath);
        File.Move(exe, OldPath);
        try { File.Move(tmp, exe); } catch { File.Move(OldPath, exe); throw; }
        return tag;
    }

    static WebClient Client() { var wc = new WebClient(); wc.Headers["User-Agent"] = "TiMe-updater"; return wc; }

    public static bool IsNewer(string remote, string local)
    {
        Version r, l;
        return System.Version.TryParse(remote, out r) && System.Version.TryParse(local, out l) && r > l;
    }
}
