package com.drawboard.pad

import java.nio.ByteBuffer
import java.nio.ByteOrder

/**
 * 手機 ↔ 電腦的二進位協定（小端序）。電腦端對應檔案：pc-host/PcHost/Protocol.cs
 *
 * 手機 → 電腦
 *   PEN    (18 bytes): u8 type=1, u8 action, u8 tool, u8 buttons,
 *                      u16 x, u16 y, u16 pressure   (0~1 × 65535)
 *                      i8 tiltX, i8 tiltY (度), u16 rotation (度), u32 timeMs
 *   HELLO  (10 bytes): u8 type=2, "DRWB", u8 version, u16 viewWidthPx, u16 viewHeightPx
 *   HEARTBEAT (1 byte): u8 type=3
 *   SCROLL (5 bytes):  u8 type=4, i16 dx, i16 dy   (單位 1/8 dp，手指移動量)
 *
 * 電腦 → 手機
 *   STATUS (2 bytes):  u8 type=0x10, u8 mode (1 = 筆模式, 2 = 滑鼠模式)，每 500ms 一次兼作心跳
 */
object Protocol {
    const val PORT = 38500
    const val VERSION = 1

    const val MSG_PEN: Byte = 1
    const val MSG_HELLO: Byte = 2
    const val MSG_HEARTBEAT: Byte = 3
    const val MSG_SCROLL: Byte = 4
    const val MSG_STATUS: Byte = 0x10
    /** 電腦 → 手機：u8 type, u32 長度, JPEG（寫字區域畫面）；長度 0 = 清除畫面 */
    const val MSG_FRAME: Byte = 0x11
    const val MAX_FRAME_BYTES = 16 * 1024 * 1024

    const val ACTION_DOWN = 0
    const val ACTION_MOVE = 1
    const val ACTION_UP = 2
    const val ACTION_HOVER_MOVE = 3
    const val ACTION_HOVER_EXIT = 4
    const val ACTION_CANCEL = 5

    const val TOOL_FINGER = 0
    const val TOOL_STYLUS = 1
    const val TOOL_ERASER = 2
    const val TOOL_MOUSE = 3

    const val BTN_PRIMARY = 1
    const val BTN_SECONDARY = 2

    const val MODE_PEN = 1
    const val MODE_MOUSE = 2

    private const val PEN_SIZE = 18
    private const val HELLO_SIZE = 10
    private const val SCROLL_SIZE = 5

    val HEARTBEAT = byteArrayOf(MSG_HEARTBEAT)

    fun pen(
        action: Int, tool: Int, buttons: Int,
        x: Float, y: Float, pressure: Float,
        tiltX: Int, tiltY: Int, rotation: Int, timeMs: Long,
    ): ByteArray {
        val b = ByteBuffer.allocate(PEN_SIZE).order(ByteOrder.LITTLE_ENDIAN)
        b.put(MSG_PEN)
        b.put(action.toByte())
        b.put(tool.toByte())
        b.put(buttons.toByte())
        b.putShort(unorm16(x))
        b.putShort(unorm16(y))
        b.putShort(unorm16(pressure))
        b.put(tiltX.coerceIn(-90, 90).toByte())
        b.put(tiltY.coerceIn(-90, 90).toByte())
        b.putShort(rotation.coerceIn(0, 359).toShort())
        b.putInt(timeMs.toInt())
        return b.array()
    }

    fun hello(widthPx: Int, heightPx: Int): ByteArray {
        val b = ByteBuffer.allocate(HELLO_SIZE).order(ByteOrder.LITTLE_ENDIAN)
        b.put(MSG_HELLO)
        b.put('D'.code.toByte()); b.put('R'.code.toByte()); b.put('W'.code.toByte()); b.put('B'.code.toByte())
        b.put(VERSION.toByte())
        b.putShort(widthPx.coerceIn(0, 65535).toShort())
        b.putShort(heightPx.coerceIn(0, 65535).toShort())
        return b.array()
    }

    fun scroll(dxEighthDp: Int, dyEighthDp: Int): ByteArray {
        val b = ByteBuffer.allocate(SCROLL_SIZE).order(ByteOrder.LITTLE_ENDIAN)
        b.put(MSG_SCROLL)
        b.putShort(dxEighthDp.coerceIn(-32768, 32767).toShort())
        b.putShort(dyEighthDp.coerceIn(-32768, 32767).toShort())
        return b.array()
    }

    private fun unorm16(v: Float): Short {
        val c = if (v.isNaN()) 0f else v.coerceIn(0f, 1f)
        return (c * 65535f + 0.5f).toInt().toShort()
    }
}
