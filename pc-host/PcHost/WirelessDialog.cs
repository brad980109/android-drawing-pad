using System.Text.RegularExpressions;

namespace PcHost;

/// <summary>無線偵錯：配對（只需一次）與手動連線。</summary>
sealed class WirelessDialog : Form
{
    readonly AdbManager adb;
    readonly TextBox pairAddress = new() { Width = 220 };
    readonly TextBox pairCode = new() { Width = 120, MaxLength = 6 };
    readonly TextBox connectAddress = new() { Width = 220 };
    readonly Button pairButton = new() { Text = "配對", AutoSize = true };
    readonly Button connectButton = new() { Text = "連線", AutoSize = true };
    readonly Label status = new() { AutoSize = true, MaximumSize = new Size(560, 0), ForeColor = Color.DimGray };

    public WirelessDialog(AdbManager adb, Settings settings)
    {
        this.adb = adb;

        Text = "DrawBoard：無線連線";
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MaximizeBox = false;
        MinimizeBox = false;
        StartPosition = FormStartPosition.CenterScreen;
        AutoScaleMode = AutoScaleMode.Dpi;
        Font = SystemFonts.MessageBoxFont;
        AutoSize = true;
        AutoSizeMode = AutoSizeMode.GrowAndShrink;
        Padding = new Padding(12);

        var last = settings.LastWirelessAddress;
        if (!string.IsNullOrEmpty(last))
        {
            connectAddress.Text = last;
            int colon = last.LastIndexOf(':');
            if (colon > 0) pairAddress.Text = last[..(colon + 1)]; // 預填 IP，連接埠由使用者補上
        }

        var table = new TableLayoutPanel
        {
            AutoSize = true,
            ColumnCount = 3,
            Dock = DockStyle.Fill,
        };

        void Row(Control a, Control? b = null, Control? c = null)
        {
            int r = table.RowCount++;
            table.Controls.Add(a, 0, r);
            if (b == null && c == null)
            {
                table.SetColumnSpan(a, 3);
                return;
            }
            if (b != null) table.Controls.Add(b, 1, r);
            if (c != null) table.Controls.Add(c, 2, r);
        }

        Label Heading(string text) => new()
        {
            Text = text, AutoSize = true, Font = new Font(Font, FontStyle.Bold), Margin = new Padding(3, 10, 3, 3),
        };
        Label Note(string text) => new() { Text = text, AutoSize = true, MaximumSize = new Size(560, 0) };
        Label Field(string text) => new() { Text = text, AutoSize = true, Anchor = AnchorStyles.Left, Margin = new Padding(3, 7, 3, 3) };

        Row(Note("手機和電腦要連同一個 Wi-Fi，並在手機的「開發人員選項」開啟「無線偵錯」。"));

        Row(Heading("1. 配對（每台電腦只需要做一次）"));
        Row(Note("手機：無線偵錯 →「使用配對碼配對裝置」，把畫面上的 IP 位址與連接埠、6 位數配對碼填進來。"));
        Row(Field("IP 位址:連接埠"), pairAddress);
        Row(Field("配對碼"), pairCode, pairButton);

        Row(Heading("2. 連線（通常會自動完成）"));
        Row(Note("配對過的手機在同一個 Wi-Fi 時，電腦端會自動找到並連上。\n" +
                 "自動連不上時，填入「無線偵錯」主畫面上「IP 位址和連接埠」那一行（和配對用的連接埠不同）："));
        Row(Field("IP 位址:連接埠"), connectAddress, connectButton);

        Row(status);

        var close = new Button { Text = "關閉", AutoSize = true, DialogResult = DialogResult.Cancel, Anchor = AnchorStyles.Right };
        Row(new Label(), null, close);
        CancelButton = close;

        Controls.Add(table);

        pairButton.Click += async (_, _) => await DoPair();
        connectButton.Click += async (_, _) => await DoConnect();
        pairCode.KeyDown += async (_, e) => { if (e.KeyCode == Keys.Enter) { e.SuppressKeyPress = true; await DoPair(); } };
        connectAddress.KeyDown += async (_, e) => { if (e.KeyCode == Keys.Enter) { e.SuppressKeyPress = true; await DoConnect(); } };
    }

    async Task DoPair()
    {
        var addr = AdbManager.NormalizeAddress(pairAddress.Text);
        var code = pairCode.Text.Trim();
        if (addr == null)
        {
            ShowStatus("請輸入像 192.168.1.23:37000 這樣的「IP 位址:連接埠」。", error: true);
            return;
        }
        if (!Regex.IsMatch(code, @"^\d{6}$"))
        {
            ShowStatus("配對碼是 6 位數字。", error: true);
            return;
        }

        SetBusy(true, "配對中…（手機上的配對畫面要保持開著）");
        var (ok, msg) = await Task.Run(() => adb.Pair(addr, code));
        SetBusy(false, msg, !ok);
        if (ok) pairCode.Clear();
    }

    async Task DoConnect()
    {
        var addr = AdbManager.NormalizeAddress(connectAddress.Text);
        if (addr == null)
        {
            ShowStatus("請輸入像 192.168.1.23:41235 這樣的「IP 位址:連接埠」。", error: true);
            return;
        }

        SetBusy(true, $"連線到 {addr}…");
        var (ok, msg) = await Task.Run(() => adb.Connect(addr));
        SetBusy(false, ok ? msg + "。可以拔掉 USB 線了，手機 App 會自動接上。"
                          : "連線失敗：" + msg + "\n請確認已經配對過、連接埠是「無線偵錯」主畫面上的那個，且兩邊在同一個 Wi-Fi。",
            !ok);
    }

    void SetBusy(bool busy, string message, bool error = false)
    {
        pairButton.Enabled = !busy;
        connectButton.Enabled = !busy;
        UseWaitCursor = busy;
        ShowStatus(message, error);
    }

    void ShowStatus(string message, bool error)
    {
        status.Text = message;
        status.ForeColor = error ? Color.Firebrick : Color.DimGray;
    }
}
