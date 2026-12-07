namespace PcHost;

/// <summary>
/// 決定每個筆事件要用「筆注入」還是「滑鼠備援」送出。
/// 手指寫字也用筆注入（瀏覽器會收到 pointerType = "pen"），注入失敗才改用滑鼠。
/// 只在 PadServer 的連線執行緒上呼叫（UI 執行緒只讀 ModeByte / ModeText）。
/// </summary>
sealed class InputRouter : IDisposable
{
    readonly Settings settings;
    readonly ScreenMapper mapper;
    readonly PenInjector pen = new();
    readonly MouseInjector mouse = new();

    bool penInitTried;
    volatile bool penFailed;
    bool? lastUsedPen;
    volatile bool inStroke;
    long lastInjectTick;
    double scrollAccX;
    double scrollAccY;

    /// <summary>偵測實體滑鼠移動（以滑鼠為中心模式用）；由 TrayApp 在 UI 執行緒建立後設定。</summary>
    public MouseWatcher? Watcher { get; set; }

    /// <summary>最後一次注入輸入的時間（Environment.TickCount64）。</summary>
    public long LastInjectTick => Volatile.Read(ref lastInjectTick);

    public InputRouter(Settings settings, ScreenMapper mapper)
    {
        this.settings = settings;
        this.mapper = mapper;
    }

    public byte ModeByte => settings.ForceMouse || penFailed ? Protocol.ModeMouse : Protocol.ModePen;

    public string ModeText =>
        settings.ForceMouse ? "滑鼠模式（手動切換）"
        : penFailed ? $"滑鼠模式（筆注入失敗，錯誤碼 {pen.LastError}）"
        : "筆模式（Windows Ink）";

    public void OnConnected()
    {
        bool usePen = UsePen();
        lastUsedPen = usePen;
    }

    public void OnPen(in PenSample s)
    {
        bool usePen = UsePen();
        if (lastUsedPen != usePen)
        {
            ReleaseAll(); // 模式切換：先把另一邊放開
            lastUsedPen = usePen;
        }

        // 以滑鼠為中心：只在一筆開始前重新置中，寫字途中區域固定不動
        if (settings.FollowCursor && !inStroke && s.Action is PenAction.Down or PenAction.HoverMove)
        {
            if (Watcher != null && Watcher.TryTakeMove(out var moved)) mapper.SetAnchor(moved);
            else if (!mapper.HasAnchor) mapper.SetAnchor(Cursor.Position);
        }
        if (s.Action == PenAction.Down) inStroke = true;
        else if (s.Action is PenAction.Up or PenAction.Cancel) inStroke = false;
        Volatile.Write(ref lastInjectTick, Environment.TickCount64);

        var p = mapper.Map(s.X, s.Y);
        if (usePen)
        {
            if (DispatchPen(p, s)) return;
            penFailed = true;
            Log.Info($"筆注入失敗（錯誤碼 {pen.LastError}），改用滑鼠模式");
            pen.Reset();
            lastUsedPen = false;
        }
        DispatchMouse(p, s);
    }

    /// <param name="dx">手指移動量，單位 1/8 dp</param>
    /// <param name="dy">手指移動量，單位 1/8 dp</param>
    public void OnScroll(short dx, short dy)
    {
        Volatile.Write(ref lastInjectTick, Environment.TickCount64);
        // 自然捲動：手指往上推 → 內容往上 → 往下捲（滾輪負值）
        scrollAccY += dy / 8.0 * settings.ScrollSpeed;
        scrollAccX += -dx / 8.0 * settings.ScrollSpeed;
        int wy = (int)scrollAccY;
        int wx = (int)scrollAccX;
        scrollAccY -= wy;
        scrollAccX -= wx;
        if (wy != 0) mouse.Wheel(wy);
        if (wx != 0) mouse.HWheel(wx);
    }

    /// <summary>
    /// 沒在寫字時，實體滑鼠一移動就重新置中（讓手機上的投影跟著滑鼠走）。
    /// 由 ScreenStreamer 在每次擷取前呼叫。
    /// </summary>
    public void RefreshAnchorIfIdle()
    {
        if (!settings.FollowCursor || inStroke || Watcher == null) return;
        if (Watcher.TryTakeMove(out var moved)) mapper.SetAnchor(moved);
        else if (!mapper.HasAnchor) mapper.SetAnchor(Cursor.Position);
    }

    public void OnDisconnected()
    {
        ReleaseAll();
        inStroke = false;
        scrollAccX = scrollAccY = 0;
    }

    bool UsePen()
    {
        if (settings.ForceMouse || penFailed) return false;
        if (!penInitTried)
        {
            penInitTried = true;
            if (!pen.Init())
            {
                penFailed = true;
                return false;
            }
        }
        return true;
    }

    bool DispatchPen(Point p, in PenSample s) => s.Action switch
    {
        PenAction.Down => pen.Down(p, s),
        PenAction.Move => pen.Move(p, s),
        // 觸控筆收筆後通常還在懸停範圍；手指收筆就直接離開範圍
        PenAction.Up => pen.Up(p, s) && (s.IsStylus || pen.Exit()),
        PenAction.HoverMove => pen.Hover(p, s),
        PenAction.HoverExit => pen.Exit(),
        PenAction.Cancel => pen.Cancel(),
        _ => true,
    };

    void DispatchMouse(Point p, in PenSample s)
    {
        switch (s.Action)
        {
            case PenAction.Down:
                mouse.Down(p);
                break;
            case PenAction.Move:
                if (mouse.LeftDown) mouse.Move(p);
                else mouse.Down(p);
                break;
            case PenAction.Up:
                mouse.Up(p);
                break;
            case PenAction.Cancel:
                mouse.Release(); // Cancel 的座標可能無效，原地放開
                break;
            case PenAction.HoverMove:
                if (mouse.LeftDown) mouse.Up(p);
                else mouse.Move(p);
                break;
        }
    }

    void ReleaseAll()
    {
        pen.Reset();
        mouse.Release();
    }

    public void Dispose() => pen.Dispose();
}
