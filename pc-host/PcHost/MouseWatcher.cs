using System.Runtime.InteropServices;
using static PcHost.Native.NativeMethods;

namespace PcHost;

/// <summary>
/// 低階滑鼠掛鉤：記下「實體滑鼠」最後移動到的位置，供以滑鼠為中心模式重新置中。
/// 會忽略：帶 LLMHF_INJECTED 標記的移動（SendInput 等），以及剛注入完筆輸入後 250ms 內的移動（筆輸入衍生的游標移動）。
/// 必須在有訊息迴圈的 UI 執行緒建立。
/// </summary>
sealed class MouseWatcher : IDisposable
{
    const long IgnoreAfterInjectMs = 250;

    readonly LowLevelMouseProc proc; // 保持參考，避免被 GC 回收
    readonly Func<long> lastInjectTick;
    readonly object gate = new();
    IntPtr hook;
    Point? pendingMove;

    public MouseWatcher(Func<long> lastInjectTick)
    {
        this.lastInjectTick = lastInjectTick;
        proc = Callback;
        hook = SetWindowsHookEx(WH_MOUSE_LL, proc, GetModuleHandle(null), 0);
        if (hook == IntPtr.Zero)
            Log.Info($"SetWindowsHookEx 失敗：錯誤碼 {Marshal.GetLastWin32Error()}（以滑鼠為中心只會在第一次使用時置中）");
    }

    /// <summary>取出（並清除）上次之後實體滑鼠移動到的位置。</summary>
    public bool TryTakeMove(out Point p)
    {
        lock (gate)
        {
            if (pendingMove is Point m)
            {
                p = m;
                pendingMove = null;
                return true;
            }
        }
        p = default;
        return false;
    }

    IntPtr Callback(int nCode, IntPtr wParam, IntPtr lParam)
    {
        if (nCode >= 0 && wParam == (IntPtr)WM_MOUSEMOVE)
        {
            var info = Marshal.PtrToStructure<MSLLHOOKSTRUCT>(lParam);
            if ((info.flags & LLMHF_INJECTED) == 0 &&
                Environment.TickCount64 - lastInjectTick() > IgnoreAfterInjectMs)
            {
                lock (gate) pendingMove = new Point(info.pt.X, info.pt.Y);
            }
        }
        return CallNextHookEx(hook, nCode, wParam, lParam);
    }

    public void Dispose()
    {
        if (hook != IntPtr.Zero)
        {
            UnhookWindowsHookEx(hook);
            hook = IntPtr.Zero;
        }
    }
}
