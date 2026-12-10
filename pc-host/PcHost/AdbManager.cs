using System.Diagnostics;
using System.Text;
using System.Text.RegularExpressions;

namespace PcHost;

enum AdbState { Searching, NotFound, NoDevice, Unauthorized, Offline, Ready, Error }

/// <summary>
/// 找 adb、每 2 秒檢查裝置，對新插入（或還沒連上 App）的裝置執行 adb reverse。
/// USB 拔掉再插回時會自動重新設定。
///
/// 無線偵錯：
///   - 沒有任何可用裝置時，用 `adb mdns services` 找同一個 Wi-Fi 裡已配對的手機並 `adb connect`，
///     也會試上次成功的位址（無線偵錯每次重開連接埠都會變，mDNS 可以找到新的連接埠）。
///   - 離線（offline）的無線裝置會先 disconnect，下一輪再重連。
///   - 同時有 USB 和無線時，優先用 USB。
/// </summary>
sealed class AdbManager
{
    public const string DownloadUrl = "https://developer.android.com/tools/releases/platform-tools";
    const long WirelessRetryMs = 15000;

    static readonly Regex AddressPattern = new(@"^[A-Za-z0-9\.\-\[\]:%]+:\d{1,5}$");

    readonly Settings settings;
    readonly int port;
    readonly Func<bool> isPhoneConnected;
    readonly HashSet<string> reversed = new();
    readonly Dictionary<string, long> nextConnectTry = new();
    readonly ManualResetEventSlim stopSignal = new(false);
    Thread? thread;

    public AdbManager(Settings settings, Func<bool> isPhoneConnected)
    {
        this.settings = settings;
        port = settings.Port;
        this.isPhoneConnected = isPhoneConnected;
    }

    public volatile string? AdbPath;
    public volatile AdbState State = AdbState.Searching;
    public volatile string Status = "尋找 adb…";

    /// <summary>目前使用的連線方式：「USB」、「無線」或空字串。</summary>
    public volatile string Transport = "";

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

    /// <summary>無線裝置的 serial 是「IP:埠」或 mDNS 名稱（adb-XXXX._adb-tls-connect._tcp）。</summary>
    public static bool IsWireless(string serial) =>
        serial.Contains(':') || serial.Contains("._adb-tls-connect");

    /// <summary>整理使用者輸入的位址：去空白、全形冒號改半形。不合法時回傳 null。</summary>
    public static string? NormalizeAddress(string input)
    {
        var s = input.Trim().Replace('：', ':').Replace(" ", "");
        return AddressPattern.IsMatch(s) ? s : null;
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
        if (state != AdbState.Ready) Transport = "";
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

        var devices = ListDevices();

        // 離線的無線裝置：斷開，讓下面重新連線（手機休眠、換 Wi-Fi 後常見）
        foreach (var d in devices.Where(d => IsWireless(d.Serial) && d.State == "offline").ToList())
        {
            Log.Info($"無線裝置離線，斷開：{d.Serial}");
            TryRun($"disconnect {d.Serial}");
            devices.Remove(d);
        }

        var ready = devices.Where(d => d.State == "device").ToList();
        if (ready.Count == 0 && TryWirelessConnect())
        {
            devices = ListDevices();
            ready = devices.Where(d => d.State == "device").ToList();
        }

        reversed.IntersectWith(devices.Select(d => d.Serial));

        if (devices.Count == 0)
        {
            Set(AdbState.NoDevice, "沒有偵測到手機（檢查 USB 線、USB 偵錯，或無線偵錯）");
            return;
        }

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

        var usb = ready.Where(d => !IsWireless(d.Serial)).ToList();
        var targets = usb.Count > 0 ? usb : ready;
        bool phoneConnected = isPhoneConnected();

        // 有 USB 而且手機 App 還沒連上：拿掉無線裝置上的 reverse，讓 App 走 USB
        if (usb.Count > 0 && !phoneConnected)
        {
            foreach (var d in ready.Where(d => IsWireless(d.Serial) && reversed.Contains(d.Serial)).ToList())
            {
                TryRun($"-s {d.Serial} reverse --remove tcp:{port}");
                reversed.Remove(d.Serial);
            }
        }

        // 還沒連上 App 時每次都重做 reverse（便宜又能修復 adbd 重啟造成的失效）
        foreach (var d in targets)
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

        var main = targets[0];
        Transport = IsWireless(main.Serial) ? "無線" : "USB";
        Set(AdbState.Ready, $"已連接 {ShortName(main.Serial)}（{Transport}）" +
                            (targets.Count > 1 ? $" 等 {targets.Count} 台" : ""));
    }

    // ------------------------------------------------------------ 無線偵錯

    /// <summary>找已配對的手機並連線。成功連上任何一台就回傳 true。</summary>
    bool TryWirelessConnect()
    {
        var candidates = new List<string>();
        try
        {
            var (code, output, _) = Run("mdns services");
            if (code == 0) candidates.AddRange(ParseMdnsConnectServices(output));
        }
        catch (Exception ex)
        {
            Log.Info($"adb mdns services 失敗：{ex.Message}");
        }
        if (!string.IsNullOrWhiteSpace(settings.LastWirelessAddress))
            candidates.Add(settings.LastWirelessAddress!);

        foreach (var addr in candidates.Distinct())
        {
            long now = Environment.TickCount64;
            if (nextConnectTry.TryGetValue(addr, out var t) && now < t) continue;
            nextConnectTry[addr] = now + WirelessRetryMs;

            var (ok, msg) = Connect(addr);
            if (ok) return true;
            Log.Info($"自動無線連線失敗 {addr}：{msg}");
        }
        return false;
    }

    /// <summary>`adb mdns services` 的輸出中，_adb-tls-connect 服務（已配對手機的連線埠）的位址。</summary>
    static IEnumerable<string> ParseMdnsConnectServices(string output)
    {
        foreach (var raw in output.Split('\n'))
        {
            var parts = raw.Trim().Split(new[] { '\t', ' ' }, StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length >= 3 && parts[1].StartsWith("_adb-tls-connect", StringComparison.Ordinal))
            {
                var addr = NormalizeAddress(parts[2]);
                if (addr != null) yield return addr;
            }
        }
    }

    /// <summary>adb pair（無線偵錯配對）。可從任何執行緒呼叫。</summary>
    public (bool Ok, string Message) Pair(string address, string code)
    {
        if (AdbPath == null) return (false, "找不到 adb");
        try
        {
            var (_, output, error) = Run($"pair {address} {code}", timeoutMs: 20000);
            var all = (output + "\n" + error).Trim();
            if (all.Contains("Successfully paired", StringComparison.OrdinalIgnoreCase))
            {
                Log.Info($"無線配對成功：{address}");
                return (true, "配對成功。手機在同一個 Wi-Fi 時會自動連上。");
            }
            Log.Info($"無線配對失敗：{address}：{all}");
            return (false, "配對失敗：" + FirstLine(all) +
                           "\n請確認配對碼、IP 與「配對」用的連接埠（和連線用的不同），以及兩邊在同一個 Wi-Fi。");
        }
        catch (Exception ex)
        {
            return (false, "配對失敗：" + ex.Message);
        }
    }

    /// <summary>adb connect。成功會記住位址。可從任何執行緒呼叫。</summary>
    public (bool Ok, string Message) Connect(string address)
    {
        if (AdbPath == null) return (false, "找不到 adb");
        try
        {
            var (_, output, error) = Run($"connect {address}", timeoutMs: 12000);
            var all = (output + "\n" + error).Trim();
            bool ok = all.Contains("connected to", StringComparison.OrdinalIgnoreCase) &&
                      !all.Contains("failed", StringComparison.OrdinalIgnoreCase) &&
                      !all.Contains("cannot", StringComparison.OrdinalIgnoreCase);
            if (ok)
            {
                Log.Info($"無線連線成功：{address}");
                settings.LastWirelessAddress = address;
                settings.Save();
                return (true, $"已連上 {address}");
            }
            return (false, FirstLine(all));
        }
        catch (Exception ex)
        {
            return (false, ex.Message);
        }
    }

    // ------------------------------------------------------------ adb 執行

    List<(string Serial, string State)> ListDevices()
    {
        var (code, output, error) = Run("devices");
        if (code != 0) throw new InvalidOperationException($"adb devices 失敗：{FirstLine(error)}");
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

    static string ShortName(string serial)
    {
        int i = serial.IndexOf("._adb-tls-connect", StringComparison.Ordinal);
        return i > 0 ? serial[..i] : serial;
    }

    void TryRun(string args)
    {
        try { Run(args); } catch (Exception ex) { Log.Info($"adb {args} 失敗：{ex.Message}"); }
    }

    (int Code, string Output, string Error) Run(string args, int timeoutMs = 8000)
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
        if (!p.WaitForExit(timeoutMs))
        {
            try { p.Kill(); } catch { }
            throw new TimeoutException($"adb {args.Split(' ')[0]} 逾時");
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
