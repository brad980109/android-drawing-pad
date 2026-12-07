using System.Runtime.InteropServices;
using static PcHost.Native.NativeMethods;

namespace PcHost;

/// <summary>SendInput 模擬滑鼠：筆注入失敗時的備援，以及兩指捲動的滾輪。</summary>
sealed class MouseInjector
{
    static readonly int InputSize = Marshal.SizeOf<INPUT>();

    public bool LeftDown { get; private set; }

    public void Move(Point p) => Send(Absolute(p, MOUSEEVENTF_MOVE));

    public void Down(Point p)
    {
        Send(Absolute(p, MOUSEEVENTF_MOVE | MOUSEEVENTF_LEFTDOWN));
        LeftDown = true;
    }

    public void Up(Point p)
    {
        if (!LeftDown) return;
        Send(Absolute(p, MOUSEEVENTF_MOVE | MOUSEEVENTF_LEFTUP));
        LeftDown = false;
    }

    public void Release()
    {
        if (!LeftDown) return;
        Send(new INPUT { type = INPUT_MOUSE, mi = new MOUSEINPUT { dwFlags = MOUSEEVENTF_LEFTUP } });
        LeftDown = false;
    }

    /// <summary>正值 = 往上捲（內容往下），120 = 一格。</summary>
    public void Wheel(int delta) =>
        Send(new INPUT { type = INPUT_MOUSE, mi = new MOUSEINPUT { mouseData = delta, dwFlags = MOUSEEVENTF_WHEEL } });

    /// <summary>正值 = 往右捲。</summary>
    public void HWheel(int delta) =>
        Send(new INPUT { type = INPUT_MOUSE, mi = new MOUSEINPUT { mouseData = delta, dwFlags = MOUSEEVENTF_HWHEEL } });

    static INPUT Absolute(Point p, uint flags)
    {
        // 絕對座標以「整個虛擬桌面」為 0~65535
        int vx = GetSystemMetrics(SM_XVIRTUALSCREEN);
        int vy = GetSystemMetrics(SM_YVIRTUALSCREEN);
        int vw = Math.Max(2, GetSystemMetrics(SM_CXVIRTUALSCREEN));
        int vh = Math.Max(2, GetSystemMetrics(SM_CYVIRTUALSCREEN));
        return new INPUT
        {
            type = INPUT_MOUSE,
            mi = new MOUSEINPUT
            {
                dx = (int)Math.Round((p.X - vx) * 65535.0 / (vw - 1)),
                dy = (int)Math.Round((p.Y - vy) * 65535.0 / (vh - 1)),
                dwFlags = flags | MOUSEEVENTF_ABSOLUTE | MOUSEEVENTF_VIRTUALDESK,
            },
        };
    }

    static void Send(INPUT input)
    {
        var arr = new[] { input };
        if (SendInput(1, arr, InputSize) != 1)
            Log.Info($"SendInput 失敗：錯誤碼 {Marshal.GetLastWin32Error()}");
    }
}
