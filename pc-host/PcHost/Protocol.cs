using System.Buffers.Binary;

namespace PcHost;

/// <summary>
/// 與手機端 android-app/.../Protocol.kt 對應的二進位協定（小端序）。
/// 手機 → 電腦：PEN(18) / HELLO(10) / HEARTBEAT(1) / SCROLL(5)
/// 電腦 → 手機：STATUS(2)，每 500ms 一次兼作心跳
/// </summary>
static class Protocol
{
    public const byte MsgPen = 1;
    public const byte MsgHello = 2;
    public const byte MsgHeartbeat = 3;
    public const byte MsgScroll = 4;
    public const byte MsgStatus = 0x10;
    /// <summary>電腦 → 手機：u8 type, u32 長度, JPEG 資料（寫字區域的畫面）</summary>
    public const byte MsgFrame = 0x11;

    public const byte Version = 1;

    // 不含第一個 type byte 的長度
    public const int PenPayload = 17;
    public const int HelloPayload = 9;
    public const int ScrollPayload = 4;

    public const byte ModePen = 1;
    public const byte ModeMouse = 2;
}

enum PenAction : byte { Down = 0, Move = 1, Up = 2, HoverMove = 3, HoverExit = 4, Cancel = 5 }

enum PenTool : byte { Finger = 0, Stylus = 1, Eraser = 2, Mouse = 3 }

readonly record struct PenSample(
    PenAction Action, PenTool Tool, byte Buttons,
    double X, double Y, double Pressure,
    int TiltX, int TiltY, int Rotation, uint Time)
{
    public bool Barrel => (Buttons & 1) != 0;
    public bool IsStylus => Tool is PenTool.Stylus or PenTool.Eraser;

    /// <param name="p">PEN 訊息去掉 type byte 之後的 17 bytes</param>
    public static PenSample Parse(ReadOnlySpan<byte> p) => new(
        (PenAction)p[0],
        (PenTool)p[1],
        p[2],
        BinaryPrimitives.ReadUInt16LittleEndian(p[3..]) / 65535.0,
        BinaryPrimitives.ReadUInt16LittleEndian(p[5..]) / 65535.0,
        BinaryPrimitives.ReadUInt16LittleEndian(p[7..]) / 65535.0,
        (sbyte)p[9],
        (sbyte)p[10],
        BinaryPrimitives.ReadUInt16LittleEndian(p[11..]),
        BinaryPrimitives.ReadUInt32LittleEndian(p[13..]));
}
