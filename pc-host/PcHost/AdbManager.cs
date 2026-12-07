using System.Diagnostics;
using System.Text;

namespace PcHost;

enum AdbState { Searching, NotFound, NoDevice, Unauthorized, Offline, Ready, Error }

/// <summary>
/// 找 adb、每 2 秒檢查裝置，對新插入（或還沒連上 App）的裝置執行 adb reverse。
/// 拔掉再插回 USB 時會自動重新設定。
/// </summary>
sealed class AdbManager
{
    public const string DownloadUrl = "https://developer.android.com/tools/releases/platform-tools";

    readonly int port;
    readonly Func<bool> isPhoneConnected;
    readonly HashSet<string> reversed = new();
    readonly ManualResetEventSlim stopSignal = new(false);
    Thread? thread;

    public AdbManager(int port, Func<bool> isPhoneConnected)
    {
        this.port = port;
        this.isPhoneConnected = isPhoneConnected;
    }

    public volatile string? AdbPath;
    public volatile AdbState State = AdbState.Searching;
    public volatile string Status = "尋找 adb…";

    public void Start()
    {
        thread = new Thread(Loop) { IsBackground = true, Name = "AdbManager" };
        thread.Start();
    }

    public void Stop()
    {
        stopSignal.Set();
        thread?.Join(3000);
    }

    void Loop()
    {
        while (!stopSignal.IsSet)
        {
            try
            {
                Poll();
            }
            catch (Exception ex)
            {
                Set(AdbState.Error, $"adb 錯誤：{ex.Message}");
            }
            stopSignal.Wait(2000);
        }
    }

    void Set(AdbState state, string status)
    {
        if (State != state || Status != status) Log.Info($"adb：{status}");
        State = state;
        Status = status;
    }

    void Poll()
    {
        AdbPath ??= FindAdb();
        if (AdbPath == null)
        {
            Set(AdbState.NotFound, "找不到 adb（需要 Android platform-tools）");
            return;
        }

        // 先確保 adb server 在跑。不轉向輸出，避免 server 繼承管線讓我們一直等不到結束。
        RunNoCapture("start-server");

        var (code, output, error) = Run("devices");
        if (code != 0)
        {
            Set(AdbState.Error, $"adb devices 失敗：{FirstLine(error)}");
            return;
        }

        var devices = ParseDevices(output);
        reversed.IntersectWith(devices.Select(d => d.Serial));

        if (devices.Count == 0)
        {
            Set(AdbState.NoDevice, "沒有偵測到手機（檢查 USB 線與 USB 偵錯）");
            return;
        }

        var ready = devices.Where(d => d.State == "device").ToList();
        if (ready.Count == 0)
        {
            var first = devices[0];
            if (first.State == "unauthorized")
                Set(AdbState.Unauthorized, "手機尚未授權：請在手機上按「允許 USB 偵錯」");
            else if (first.State == "offline")
                Set(AdbState.Offline, "裝置離線：請重新插拔 USB 線");
            else
                Set(AdbState.Error, $"裝置狀態：{first.State}");
            return;
        }

        // 還沒連上 App 時每次都重做 reverse（便宜又能修復 adbd 重啟造成的失效）
        bool phoneConnected = isPhoneConnected();
        foreach (var d in ready)
        {
            if (reversed.Contains(d.Serial) && phoneConnected) continue;
            var (rc, _, rerr) = Run($"-s {d.Serial} reverse tcp:{port} tcp:{port}");
            if (rc == 0)
            {
                if (reversed.Add(d.Serial)) Log.Info($"adb reverse 完成：{d.Serial} tcp:{port}");
            }
            else
            {
                reversed.Remove(d.Serial);
                Set(AdbState.Error, $"adb reverse 失敗：{FirstLine(rerr)}");
                return;
            }
        }

        Set(AdbState.Ready, $"已連接 {ready[0].Serial}" + (ready.Count > 1 ? $" 等 {ready.Count} 台" : ""));
    }

    static List<(string Serial, string State)> ParseDevices(string output)
    {
        var list = new List<(string, string)>();
        foreach (var raw in output.Split('\n'))
        {
            var line = raw.Trim();
            if (line.Length == 0 || line.StartsWith("List of devices") || line.StartsWith('*')) continue;
            var parts = line.Split(new[] { '\t', ' ' }, StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length >= 2) list.Add((parts[0], parts[1]));
        }
        return list;
    }

    (int Code, string Output, string Error) Run(string args)
    {
        var psi = new ProcessStartInfo(AdbPath!, args)
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            StandardOutputEncoding = Encoding.UTF8,
            StandardErrorEncoding = Encoding.UTF8,
        };
        using var p = Process.Start(psi) ?? throw new InvalidOperationException("無法啟動 adb");
        var stdout = p.StandardOutput.ReadToEndAsync();
        var stderr = p.StandardError.ReadToEndAsync();
        if (!p.WaitForExit(8000))
        {
            try { p.Kill(); } catch { }
            throw new TimeoutException($"adb {args} 逾時");
        }
        stdout.Wait(2000);
        stderr.Wait(2000);
        return (p.ExitCode,
            stdout.IsCompletedSuccessfully ? stdout.Result : "",
            stderr.IsCompletedSuccessfully ? stderr.Result : "");
    }

    void RunNoCapture(string args)
    {
        var psi = new ProcessStartInfo(AdbPath!, args) { UseShellExecute = false, CreateNoWindow = true };
        using var p = Process.Start(psi);
        if (p != null && !p.WaitForExit(10000))
        {
            try { p.Kill(); } catch { }
        }
    }

    static string FirstLine(string s)
    {
        var line = s.Split('\n').Select(l => l.Trim()).FirstOrDefault(l => l.Length > 0);
        return line ?? "（沒有訊息）";
    }

    /// <summary>依序尋找 adb.exe。</summary>
    public static string? FindAdb()
    {
        var candidates = new List<string>
        {
            Path.Combine(AppContext.BaseDirectory, "platform-tools", "adb.exe"),
            Path.Combine(AppContext.BaseDirectory, "adb.exe"),
        };

        foreach (var dir in (Environment.GetEnvironmentVariable("PATH") ?? "").Split(';'))
        {
            if (dir.Trim().Length > 0) candidates.Add(Path.Combine(dir.Trim().Trim('"'), "adb.exe"));
        }

        foreach (var env in new[] { "ANDROID_HOME", "ANDROID_SDK_ROOT" })
        {
            var v = Environment.GetEnvironmentVariable(env);
            if (!string.IsNullOrWhiteSpace(v)) candidates.Add(Path.Combine(v, "platform-tools", "adb.exe"));
        }

        var local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        candidates.Add(Path.Combine(local, "Android", "Sdk", "platform-tools", "adb.exe"));
        candidates.Add(Path.Combine(home, "platform-tools", "adb.exe"));
        candidates.Add(Path.Combine(home, "Downloads", "platform-tools", "adb.exe"));
        candidates.Add(Path.Combine(home, "Desktop", "platform-tools", "adb.exe"));
        candidates.Add(@"C:\platform-tools\adb.exe");
        candidates.Add(@"C:\Android\platform-tools\adb.exe");

        foreach (var c in candidates)
        {
            try
            {
                if (File.Exists(c))
                {
                    Log.Info($"找到 adb：{c}");
                    return c;
                }
            }
            catch { }
        }
        return null;
    }
}
