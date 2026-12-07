namespace PcHost;

static class Program
{
    [STAThread]
    static void Main()
    {
        using var mutex = new Mutex(true, @"Local\DrawBoardHost", out bool created);
        if (!created)
        {
            MessageBox.Show("DrawBoard 電腦端已經在執行中，請看右下角系統匣。", "DrawBoard",
                MessageBoxButtons.OK, MessageBoxIcon.Information);
            return;
        }

        // 會依 csproj 的 ApplicationHighDpiMode 設成 Per-Monitor V2：
        // 之後所有螢幕座標都是實體像素，筆輸入注入才會對準。
        ApplicationConfiguration.Initialize();
        Log.Init();
        Application.Run(new TrayApp());
    }
}
