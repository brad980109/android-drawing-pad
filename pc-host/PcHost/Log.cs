namespace PcHost;

/// <summary>簡單的記錄檔：%APPDATA%\DrawBoard\pchost.log</summary>
static class Log
{
    static readonly object Gate = new();

    public static string Dir { get; } =
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "DrawBoard");

    public static string FilePath => Path.Combine(Dir, "pchost.log");

    public static void Init()
    {
        try
        {
            Directory.CreateDirectory(Dir);
            if (File.Exists(FilePath) && new FileInfo(FilePath).Length > 1_000_000) File.Delete(FilePath);
        }
        catch { }
        Info($"==== DrawBoardHost 啟動（{Environment.OSVersion}，{(Environment.Is64BitProcess ? "64" : "32")} 位元）====");
    }

    public static void Info(string message)
    {
        lock (Gate)
        {
            try { File.AppendAllText(FilePath, $"{DateTime.Now:yyyy-MM-dd HH:mm:ss.fff} {message}\r\n"); }
            catch { }
        }
    }
}
