using System.Text.Json;

namespace PcHost;

/// <summary>設定存在 %APPDATA%\DrawBoard\settings.json</summary>
sealed class Settings
{
    public int Port { get; set; } = 38500;

    /// <summary>對應的螢幕（Screen.DeviceName），null = 主螢幕。</summary>
    public string? MonitorDevice { get; set; }

    /// <summary>true = 寫字區域以滑鼠游標為中心（優先於 UseRegion）。實體滑鼠移動後，下一筆會以新位置為中心。</summary>
    public bool FollowCursor { get; set; } = true;

    /// <summary>以滑鼠為中心時，寫字區域寬度佔該螢幕寬度的百分比。</summary>
    public int CursorAreaPercent { get; set; } = 30;

    /// <summary>true = 對應到框選的區域，而不是整個螢幕。</summary>
    public bool UseRegion { get; set; }
    public int RegionX { get; set; }
    public int RegionY { get; set; }
    public int RegionWidth { get; set; }
    public int RegionHeight { get; set; }

    /// <summary>手指每移動 1 dp 送出多少滾輪單位（120 = 滾輪一格）。</summary>
    public double ScrollSpeed { get; set; } = 3.0;

    /// <summary>把寫字區域的畫面傳到手機上顯示。</summary>
    public bool StreamScreen { get; set; } = true;

    /// <summary>傳送畫面的最高每秒張數。</summary>
    public int StreamFps { get; set; } = 30;

    /// <summary>JPEG 品質（1~100）。</summary>
    public int StreamQuality { get; set; } = 75;

    /// <summary>最後一次成功的無線偵錯位址（IP:連接埠），沒有 USB 時會先試這個。</summary>
    public string? LastWirelessAddress { get; set; }

    /// <summary>強制使用滑鼠模式（筆注入有問題時可手動切換）。</summary>
    public bool ForceMouse { get; set; }

    public bool HasRegion => RegionWidth > 0 && RegionHeight > 0;
    public Rectangle Region => new(RegionX, RegionY, RegionWidth, RegionHeight);

    static string FilePath => Path.Combine(Log.Dir, "settings.json");

    public static Settings Load()
    {
        try
        {
            if (File.Exists(FilePath))
                return JsonSerializer.Deserialize<Settings>(File.ReadAllText(FilePath)) ?? new Settings();
        }
        catch (Exception ex)
        {
            Log.Info($"讀取設定失敗，使用預設值：{ex.Message}");
        }
        return new Settings();
    }

    public void Save()
    {
        try
        {
            Directory.CreateDirectory(Log.Dir);
            File.WriteAllText(FilePath, JsonSerializer.Serialize(this, new JsonSerializerOptions { WriteIndented = true }));
        }
        catch (Exception ex)
        {
            Log.Info($"儲存設定失敗：{ex.Message}");
        }
    }
}
