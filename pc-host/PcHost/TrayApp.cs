using System.Diagnostics;
using System.Drawing.Drawing2D;
using System.Reflection;
using Microsoft.Win32;

namespace PcHost;

/// <summary>系統匣小程式：顯示狀態、選擇螢幕 / 框選區域、切換模式、結束。</summary>
sealed class TrayApp : ApplicationContext
{
    readonly Settings settings;
    readonly ScreenMapper mapper;
    readonly InputRouter router;
    readonly PadServer server;
    readonly AdbManager adb;

    readonly NotifyIcon tray;
    readonly ContextMenuStrip menu;
    readonly ToolStripMenuItem adbItem = new() { Enabled = false };
    readonly ToolStripMenuItem phoneItem = new() { Enabled = false };
    readonly ToolStripMenuItem modeItem = new() { Enabled = false };
    readonly ToolStripMenuItem areaItem = new() { Enabled = false };
    readonly ToolStripMenuItem screensMenu = new("對應整個螢幕");
    readonly ToolStripMenuItem followItem = new("以滑鼠為中心");
    readonly ToolStripMenuItem sizeMenu = new("區域大小（以滑鼠為中心）");
    readonly MouseWatcher watcher;
    readonly ToolStripMenuItem pickRegionItem = new("框選寫字區域…");
    readonly ToolStripMenuItem useRegionItem = new("使用框選的寫字區域") { CheckOnClick = false };
    readonly ToolStripMenuItem showAreaItem = new("顯示目前寫字區域");
    readonly ToolStripMenuItem forceMouseItem = new("強制使用滑鼠模式");
    readonly ToolStripMenuItem streamItem = new("在手機上顯示畫面");
    readonly System.Windows.Forms.Timer timer = new() { Interval = 500 };

    readonly Dictionary<Color, Icon> icons = new();
    bool adbHelpShown;
    bool wasConnected;

    public TrayApp()
    {
        settings = Settings.Load();
        mapper = new ScreenMapper(settings);
        router = new InputRouter(settings, mapper);
        server = new PadServer(settings, mapper, router);
        adb = new AdbManager(settings, () => server.Connected);
        watcher = new MouseWatcher(() => router.LastInjectTick);
        router.Watcher = watcher;

        menu = new ContextMenuStrip();
        menu.Items.Add(new ToolStripMenuItem("DrawBoard 繪圖板") { Enabled = false, Font = new Font(menu.Font, FontStyle.Bold) });
        menu.Items.Add(adbItem);
        menu.Items.Add(phoneItem);
        menu.Items.Add(modeItem);
        menu.Items.Add(areaItem);
        menu.Items.Add(new ToolStripMenuItem("無線連線…", null, (_, _) => ShowWirelessDialog()));
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add(followItem);
        menu.Items.Add(sizeMenu);
        menu.Items.Add(screensMenu);
        menu.Items.Add(pickRegionItem);
        menu.Items.Add(useRegionItem);
        menu.Items.Add(showAreaItem);
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add(streamItem);
        menu.Items.Add(forceMouseItem);
        menu.Items.Add(new ToolStripMenuItem("開啟記錄檔", null, (_, _) => OpenLog()));
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add(new ToolStripMenuItem("結束", null, (_, _) => ExitThread()));

        screensMenu.DropDownItems.Add("(載入中)");
        screensMenu.DropDownOpening += (_, _) => BuildScreensMenu();
        followItem.Click += (_, _) => ToggleFollow();
        foreach (var pct in new[] { 20, 30, 40, 60 })
        {
            var item = new ToolStripMenuItem($"螢幕寬度的 {pct}%") { Tag = pct };
            item.Click += (_, _) => SetAreaPercent(pct);
            sizeMenu.DropDownItems.Add(item);
        }
        pickRegionItem.Click += (_, _) => PickRegion();
        useRegionItem.Click += (_, _) => ToggleUseRegion();
        showAreaItem.Click += (_, _) => FlashArea();
        forceMouseItem.Click += (_, _) => ToggleForceMouse();
        streamItem.Click += (_, _) =>
        {
            settings.StreamScreen = !settings.StreamScreen;
            settings.Save();
            UpdateUi();
        };
        menu.Opening += (_, _) => UpdateUi();

        tray = new NotifyIcon
        {
            Icon = IconFor(Color.Gray),
            Text = "DrawBoard",
            Visible = true,
            ContextMenuStrip = menu,
        };
        tray.MouseClick += (_, e) =>
        {
            if (e.Button == MouseButtons.Left) ShowMenuAtCursor();
        };

        SystemEvents.DisplaySettingsChanged += OnDisplayChanged;

        server.Start();
        adb.Start();
        timer.Tick += (_, _) => UpdateUi();
        timer.Start();
        UpdateUi();
    }

    // ------------------------------------------------------------ 狀態顯示

    void UpdateUi()
    {
        adbItem.Text = "adb：" + adb.Status;
        phoneItem.Text = "手機：" + server.Status;
        modeItem.Text = "模式：" + (server.Connected ? router.ModeText : "（未連線）");
        var a = mapper.MappedArea;
        areaItem.Text = settings.FollowCursor
            ? $"寫字區域：以滑鼠為中心 {a.Width}×{a.Height}"
            : settings.UseRegion && settings.HasRegion
                ? $"寫字區域：框選 {a.Width}×{a.Height}（位置 {a.X},{a.Y}）"
                : $"寫字區域：{ScreenName(mapper.SelectedScreen())} 的 {a.Width}×{a.Height}";
        followItem.Checked = settings.FollowCursor;
        sizeMenu.Enabled = settings.FollowCursor;
        foreach (ToolStripMenuItem item in sizeMenu.DropDownItems)
            item.Checked = (int)item.Tag! == settings.CursorAreaPercent;
        useRegionItem.Enabled = settings.HasRegion;
        useRegionItem.Checked = !settings.FollowCursor && settings.UseRegion && settings.HasRegion;
        forceMouseItem.Checked = settings.ForceMouse;
        streamItem.Checked = settings.StreamScreen;

        Color color;
        string tip;
        if (server.Connected)
        {
            color = router.ModeByte == Protocol.ModePen ? Color.FromArgb(46, 160, 90) : Color.FromArgb(50, 120, 220);
            tip = "DrawBoard：已連線 · " + (router.ModeByte == Protocol.ModePen ? "筆模式" : "滑鼠模式") +
                  (adb.Transport.Length > 0 ? " · " + adb.Transport : "");
        }
        else if (adb.State == AdbState.Ready)
        {
            color = Color.FromArgb(230, 150, 40);
            tip = "DrawBoard：手機已接上，請開啟手機 App";
        }
        else if (adb.State is AdbState.NotFound or AdbState.Error)
        {
            color = Color.FromArgb(210, 60, 60);
            tip = "DrawBoard：" + adb.Status;
        }
        else
        {
            color = Color.Gray;
            tip = "DrawBoard：" + adb.Status;
        }
        tray.Icon = IconFor(color);
        tray.Text = tip.Length > 120 ? tip[..120] : tip;

        if (server.Connected != wasConnected)
        {
            wasConnected = server.Connected;
            if (wasConnected)
                tray.ShowBalloonTip(2000, "DrawBoard", "手機已連線，" + router.ModeText, ToolTipIcon.Info);
        }

        if (adb.State == AdbState.NotFound && !adbHelpShown)
        {
            adbHelpShown = true;
            ShowAdbHelp();
        }
    }

    static string ScreenName(Screen s) =>
        s.DeviceName.Replace(@"\\.\", "") + (s.Primary ? "（主螢幕）" : "");

    // ------------------------------------------------------------ 選單動作

    void BuildScreensMenu()
    {
        screensMenu.DropDownItems.Clear();
        var screens = Screen.AllScreens;
        var selected = mapper.SelectedScreen();
        for (int i = 0; i < screens.Length; i++)
        {
            var s = screens[i];
            var item = new ToolStripMenuItem($"{i + 1}. {ScreenName(s)}  {s.Bounds.Width}×{s.Bounds.Height}")
            {
                Checked = !settings.FollowCursor && !(settings.UseRegion && settings.HasRegion)
                          && s.DeviceName == selected.DeviceName,
            };
            item.Click += (_, _) =>
            {
                settings.MonitorDevice = s.DeviceName;
                settings.FollowCursor = false;
                settings.UseRegion = false;
                SaveAndApply();
                FlashArea();
            };
            screensMenu.DropDownItems.Add(item);
        }
    }

    void PickRegion()
    {
        var r = RegionPicker.Pick(mapper.PhoneAspect);
        if (r is not Rectangle rect) return;
        settings.RegionX = rect.X;
        settings.RegionY = rect.Y;
        settings.RegionWidth = rect.Width;
        settings.RegionHeight = rect.Height;
        settings.UseRegion = true;
        settings.FollowCursor = false;
        SaveAndApply();
        FlashArea();
    }

    void ToggleUseRegion()
    {
        if (!settings.HasRegion) return;
        bool on = settings.FollowCursor || !settings.UseRegion;
        settings.UseRegion = on;
        if (on) settings.FollowCursor = false;
        SaveAndApply();
        FlashArea();
    }

    void ToggleFollow()
    {
        settings.FollowCursor = !settings.FollowCursor;
        if (settings.FollowCursor) mapper.SetAnchor(Cursor.Position);
        SaveAndApply();
        FlashArea();
    }

    void SetAreaPercent(int pct)
    {
        settings.CursorAreaPercent = pct;
        SaveAndApply();
        FlashArea();
    }

    void ToggleForceMouse()
    {
        settings.ForceMouse = !settings.ForceMouse;
        settings.Save();
        UpdateUi();
    }

    void SaveAndApply()
    {
        settings.Save();
        mapper.Recompute();
        Log.Info($"寫字區域改為 {mapper.MappedArea}");
        UpdateUi();
    }

    WirelessDialog? wirelessDialog;

    void ShowWirelessDialog()
    {
        if (wirelessDialog != null)
        {
            wirelessDialog.Activate();
            return;
        }
        wirelessDialog = new WirelessDialog(adb, settings);
        wirelessDialog.FormClosed += (_, _) =>
        {
            wirelessDialog.Dispose();
            wirelessDialog = null;
        };
        wirelessDialog.Show();
        wirelessDialog.Activate();
    }

    void FlashArea()
    {
        var f = new AreaFlash(mapper.MappedArea);
        f.FormClosed += (_, _) => f.Dispose();
        f.Show();
    }

    void OnDisplayChanged(object? sender, EventArgs e)
    {
        mapper.Recompute();
        Log.Info($"螢幕設定變更，寫字區域 {mapper.MappedArea}");
    }

    void ShowMenuAtCursor()
    {
        // NotifyIcon 預設只有右鍵會開選單；用內部方法讓左鍵也能開（位置與焦點才正確）
        var mi = typeof(NotifyIcon).GetMethod("ShowContextMenu", BindingFlags.Instance | BindingFlags.NonPublic);
        if (mi != null) mi.Invoke(tray, null);
        else menu.Show(Cursor.Position);
    }

    static void OpenLog()
    {
        try
        {
            if (!File.Exists(Log.FilePath)) Log.Info("（開啟記錄檔）");
            Process.Start(new ProcessStartInfo(Log.FilePath) { UseShellExecute = true });
        }
        catch (Exception ex)
        {
            MessageBox.Show($"無法開啟記錄檔：{ex.Message}\n路徑：{Log.FilePath}", "DrawBoard");
        }
    }

    static void ShowAdbHelp()
    {
        var msg =
            "找不到 adb.exe（Android SDK Platform-Tools）。\n\n" +
            "安裝方式：\n" +
            "1. 下載「SDK Platform-Tools for Windows」並解壓縮。\n" +
            "2. 把解壓出來的 platform-tools 資料夾放到以下任一位置：\n" +
            "   • 本程式 DrawBoardHost.exe 旁邊\n" +
            "   • C:\\platform-tools\n" +
            "   • 你的使用者資料夾（例如 C:\\Users\\你的名字\\platform-tools）\n" +
            "   或把它加到系統 PATH。\n" +
            "3. 不用重開本程式，2 秒內會自動找到。\n\n" +
            "要現在開啟下載頁面嗎？\n" + AdbManager.DownloadUrl;
        var r = MessageBox.Show(msg, "DrawBoard：找不到 adb", MessageBoxButtons.YesNo, MessageBoxIcon.Warning);
        if (r == DialogResult.Yes)
        {
            try { Process.Start(new ProcessStartInfo(AdbManager.DownloadUrl) { UseShellExecute = true }); }
            catch { }
        }
    }

    // ------------------------------------------------------------ 圖示

    Icon IconFor(Color color)
    {
        if (icons.TryGetValue(color, out var icon)) return icon;
        using var bmp = new Bitmap(32, 32);
        using (var g = Graphics.FromImage(bmp))
        {
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.Clear(Color.Transparent);
            using var bg = new SolidBrush(color);
            g.FillEllipse(bg, 1, 1, 30, 30);
            using var pen = new Pen(Color.White, 3.5f) { StartCap = LineCap.Round, EndCap = LineCap.Triangle };
            g.DrawLine(pen, 9, 23, 22, 10); // 筆身
            using var tip = new SolidBrush(Color.White);
            g.FillEllipse(tip, 7, 22, 4, 4);
        }
        icon = Icon.FromHandle(bmp.GetHicon());
        icons[color] = icon;
        return icon;
    }

    // ------------------------------------------------------------ 結束

    protected override void ExitThreadCore()
    {
        timer.Stop();
        SystemEvents.DisplaySettingsChanged -= OnDisplayChanged;
        tray.Visible = false;
        watcher.Dispose();
        adb.Stop();
        server.Stop();
        router.Dispose();
        Log.Info("==== DrawBoardHost 結束 ====");
        base.ExitThreadCore();
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            tray.Dispose();
            menu.Dispose();
            timer.Dispose();
        }
        base.Dispose(disposing);
    }
}
