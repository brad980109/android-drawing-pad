using System.Runtime.InteropServices;
using static PcHost.Native.NativeMethods;

namespace PcHost;

/// <summary>
/// 用 InjectSyntheticPointerInput 模擬一支 Windows Ink 筆（PT_PEN）。
/// 只在 PadServer 的連線執行緒上使用。
/// 狀態：離開範圍 → 懸停（INRANGE）→ 接觸（INRANGE | INCONTACT）
/// </summary>
sealed class PenInjector : IDisposable
{
    IntPtr device;
    bool inRange;
    bool inContact;
    Point lastPoint;
    PenSample lastSample;

    /// <summary>最後一次失敗的 Win32 錯誤碼；-1 = 系統不支援此 API。</summary>
    public int LastError { get; private set; }

    public bool Init()
    {
        try
        {
            device = CreateSyntheticPointerDevice(PT_PEN, 1, POINTER_FEEDBACK_DEFAULT);
            if (device == IntPtr.Zero)
            {
                LastError = Marshal.GetLastWin32Error();
                Log.Info($"CreateSyntheticPointerDevice 失敗：錯誤碼 {LastError}");
                return false;
            }
            Log.Info($"已建立虛擬筆裝置（POINTER_TYPE_INFO = {Marshal.SizeOf<POINTER_TYPE_INFO>()} bytes）");
            return true;
        }
        catch (EntryPointNotFoundException)
        {
            LastError = -1;
            Log.Info("這個 Windows 版本沒有 InjectSyntheticPointerInput（需要 Windows 10 1809 以上）");
            return false;
        }
    }

    public bool Hover(Point p, in PenSample s)
    {
        if (inContact && !Up(p, s)) return false;
        if (!Inject(p, s, POINTER_FLAG_INRANGE | POINTER_FLAG_UPDATE, contact: false)) return false;
        inRange = true;
        return true;
    }

    public bool Down(Point p, in PenSample s)
    {
        if (inContact) return Move(p, s);
        // 先進入懸停範圍再落筆，部分系統不接受直接從範圍外落筆
        if (!inRange && !Hover(p, s)) return false;
        if (!Inject(p, s, POINTER_FLAG_INRANGE | POINTER_FLAG_INCONTACT | POINTER_FLAG_DOWN, contact: true)) return false;
        inContact = true;
        return true;
    }

    public bool Move(Point p, in PenSample s)
    {
        if (!inContact) return Down(p, s);
        return Inject(p, s, POINTER_FLAG_INRANGE | POINTER_FLAG_INCONTACT | POINTER_FLAG_UPDATE, contact: true);
    }

    public bool Up(Point p, in PenSample s)
    {
        if (!inContact) return true;
        if (!Inject(p, s, POINTER_FLAG_INRANGE | POINTER_FLAG_UP, contact: false)) return false;
        inContact = false;
        return true;
    }

    /// <summary>離開感應範圍（手指寫完一筆、或觸控筆離開螢幕上方）。</summary>
    public bool Exit()
    {
        if (inContact && !Up(lastPoint, lastSample)) return false;
        if (!inRange) return true;
        if (!Inject(lastPoint, lastSample, POINTER_FLAG_UPDATE, contact: false)) return false;
        inRange = false;
        return true;
    }

    public bool Cancel()
    {
        if (inContact)
        {
            if (!Inject(lastPoint, lastSample, POINTER_FLAG_INRANGE | POINTER_FLAG_UP | POINTER_FLAG_CANCELED, contact: false))
                return false;
            inContact = false;
        }
        return Exit();
    }

    /// <summary>斷線或切換模式時呼叫：盡量收筆，不管成功與否都清掉狀態。</summary>
    public void Reset()
    {
        try { Cancel(); } catch { }
        inContact = false;
        inRange = false;
    }

    bool Inject(Point p, in PenSample s, uint flags, bool contact)
    {
        if (device == IntPtr.Zero)
        {
            LastError = -2;
            return false;
        }

        var info = new POINTER_TYPE_INFO { type = PT_PEN };
        ref var pen = ref info.penInfo;
        pen.pointerInfo.pointerType = PT_PEN;
        pen.pointerInfo.pointerId = 0;
        pen.pointerInfo.pointerFlags = flags;
        pen.pointerInfo.ptPixelLocation = new POINT { X = p.X, Y = p.Y };
        pen.pointerInfo.ptPixelLocationRaw = pen.pointerInfo.ptPixelLocation;

        uint penFlags = 0;
        if (s.Barrel) penFlags |= PEN_FLAG_BARREL;
        if (s.Tool == PenTool.Eraser) penFlags |= PEN_FLAG_INVERTED | (contact ? PEN_FLAG_ERASER : 0);
        pen.penFlags = penFlags;
        pen.penMask = PEN_MASK_PRESSURE | PEN_MASK_ROTATION | PEN_MASK_TILT_X | PEN_MASK_TILT_Y;
        pen.pressure = contact ? (uint)Math.Clamp(Math.Round(s.Pressure * 1024), 1, 1024) : 0;
        pen.rotation = (uint)Math.Clamp(s.Rotation, 0, 359);
        pen.tiltX = Math.Clamp(s.TiltX, -90, 90);
        pen.tiltY = Math.Clamp(s.TiltY, -90, 90);

        lastPoint = p;
        lastSample = s;

        if (!InjectSyntheticPointerInput(device, ref info, 1))
        {
            LastError = Marshal.GetLastWin32Error();
            Log.Info($"InjectSyntheticPointerInput 失敗：錯誤碼 {LastError}，flags=0x{flags:X}，位置 {p}");
            return false;
        }
        return true;
    }

    public void Dispose()
    {
        Reset();
        if (device != IntPtr.Zero)
        {
            try { DestroySyntheticPointerDevice(device); } catch { }
            device = IntPtr.Zero;
        }
    }
}
