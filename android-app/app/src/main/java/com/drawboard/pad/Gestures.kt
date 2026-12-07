package com.drawboard.pad

import android.os.Handler
import android.os.Looper
import android.view.MotionEvent
import android.view.View
import kotlin.math.atan
import kotlin.math.cos
import kotlin.math.roundToInt
import kotlin.math.sin
import kotlin.math.tan

/**
 * 把 MotionEvent 轉成協定訊息。
 *
 * 觸控筆（stylus / eraser）：直接送出，含壓力、傾斜、側鍵、懸停。
 * 手指：
 *   - 一指 = 寫字（固定壓力 FINGER_PRESSURE）
 *   - 兩指拖曳 = 捲動
 *   - 每一筆開頭先暫存 TWO_FINGER_WINDOW_MS；這段時間內第二指落下就丟棄暫存、改為捲動，
 *     否則把暫存的點全部補送，不會漏點。
 *   - 接觸面積超過 PALM_SIZE_MM 視為手掌，整次觸碰忽略。
 *   - 寫字途中多出來的手指（例如手掌）一律忽略。
 */
class InputProcessor(private val view: View, private val out: Output) {

    interface Output {
        fun send(msg: ByteArray)
        fun ink(x: Float, y: Float, action: Int)
    }

    companion object {
        const val FINGER_PRESSURE = 0.5f
        const val TWO_FINGER_WINDOW_MS = 60L
        const val PALM_SIZE_MM = 15f
    }

    private enum class FingerMode { IDLE, PENDING, WRITING, SCROLLING, BLOCKED }

    private class Sample(val msg: ByteArray, val x: Float, val y: Float, val action: Int)

    private val handler = Handler(Looper.getMainLooper())
    private val metrics = view.resources.displayMetrics
    private val palmPx = PALM_SIZE_MM / 25.4f * metrics.xdpi
    private val eighthDpPerPx = 8f / metrics.density

    // 手指狀態
    private var fingerMode = FingerMode.IDLE
    private var fingerId = -1
    private var fingerDownTime = 0L
    private val pending = ArrayList<Sample>()
    private val flushRunnable = Runnable { if (fingerMode == FingerMode.PENDING) flushPending() }

    // 捲動狀態
    private var lastCx = 0f
    private var lastCy = 0f
    private var scrollAccX = 0f
    private var scrollAccY = 0f

    // 觸控筆狀態
    private var stylusActive = false
    private var stylusId = -1

    // ---------------------------------------------------------------- 進入點

    fun onTouch(ev: MotionEvent) {
        val am = ev.actionMasked
        if (!stylusActive && (am == MotionEvent.ACTION_DOWN || am == MotionEvent.ACTION_POINTER_DOWN)) {
            val ai = ev.actionIndex
            if (isStylusTool(ev.getToolType(ai))) {
                abortFinger()
                stylusActive = true
                stylusId = ev.getPointerId(ai)
                emit(sample(ev, ai, -1, Protocol.ACTION_DOWN))
                return
            }
        }
        if (stylusActive) {
            handleStylus(ev)
        } else {
            handleFinger(ev)
        }
    }

    fun onHover(ev: MotionEvent) {
        if (!isStylusTool(ev.getToolType(0))) return
        when (ev.actionMasked) {
            MotionEvent.ACTION_HOVER_ENTER, MotionEvent.ACTION_HOVER_MOVE ->
                emitWithHistory(ev, 0, Protocol.ACTION_HOVER_MOVE)
            MotionEvent.ACTION_HOVER_EXIT ->
                emit(sample(ev, 0, -1, Protocol.ACTION_HOVER_EXIT))
        }
    }

    // ---------------------------------------------------------------- 觸控筆

    private fun handleStylus(ev: MotionEvent) {
        val idx = ev.findPointerIndex(stylusId)
        if (idx < 0) {
            stylusActive = false
            return
        }
        when (ev.actionMasked) {
            MotionEvent.ACTION_MOVE -> emitWithHistory(ev, idx, Protocol.ACTION_MOVE)
            MotionEvent.ACTION_POINTER_UP -> if (ev.actionIndex == idx) {
                emit(sample(ev, idx, -1, Protocol.ACTION_UP))
                stylusActive = false
                fingerMode = FingerMode.BLOCKED // 還有手指（手掌）在螢幕上：等全部放開
            }
            MotionEvent.ACTION_UP -> {
                emit(sample(ev, idx, -1, Protocol.ACTION_UP))
                stylusActive = false
                fingerMode = FingerMode.IDLE
            }
            MotionEvent.ACTION_CANCEL -> {
                emit(sample(ev, idx, -1, Protocol.ACTION_CANCEL))
                stylusActive = false
                fingerMode = FingerMode.IDLE
            }
        }
    }

    // ---------------------------------------------------------------- 手指

    private fun handleFinger(ev: MotionEvent) {
        when (ev.actionMasked) {
            MotionEvent.ACTION_DOWN -> {
                handler.removeCallbacks(flushRunnable)
                pending.clear()
                if (isPalm(ev, 0)) {
                    fingerMode = FingerMode.BLOCKED
                    return
                }
                fingerMode = FingerMode.PENDING
                fingerId = ev.getPointerId(0)
                fingerDownTime = ev.eventTime
                pending.add(sample(ev, 0, -1, Protocol.ACTION_DOWN))
                handler.postDelayed(flushRunnable, TWO_FINGER_WINDOW_MS)
            }

            MotionEvent.ACTION_POINTER_DOWN -> when (fingerMode) {
                FingerMode.PENDING -> {
                    // 很快地放下第二指：這是捲動手勢，不是寫字
                    handler.removeCallbacks(flushRunnable)
                    pending.clear()
                    startScroll(ev)
                }
                FingerMode.SCROLLING -> fingerMode = FingerMode.BLOCKED // 第三指：停止捲動
                else -> {} // 寫字中多出來的接觸（手掌等）：忽略
            }

            MotionEvent.ACTION_MOVE -> when (fingerMode) {
                FingerMode.PENDING -> {
                    val i = ev.findPointerIndex(fingerId)
                    if (i < 0) return
                    if (isPalm(ev, i)) {
                        handler.removeCallbacks(flushRunnable)
                        pending.clear()
                        fingerMode = FingerMode.BLOCKED
                        return
                    }
                    for (k in 0 until ev.historySize) pending.add(sample(ev, i, k, Protocol.ACTION_MOVE))
                    pending.add(sample(ev, i, -1, Protocol.ACTION_MOVE))
                    if (ev.eventTime - fingerDownTime >= TWO_FINGER_WINDOW_MS) flushPending()
                }
                FingerMode.WRITING -> {
                    val i = ev.findPointerIndex(fingerId)
                    if (i >= 0) emitWithHistory(ev, i, Protocol.ACTION_MOVE)
                }
                FingerMode.SCROLLING -> doScroll(ev)
                else -> {}
            }

            MotionEvent.ACTION_POINTER_UP -> {
                val id = ev.getPointerId(ev.actionIndex)
                when (fingerMode) {
                    FingerMode.WRITING -> if (id == fingerId) {
                        emit(sample(ev, ev.actionIndex, -1, Protocol.ACTION_UP))
                        fingerMode = FingerMode.BLOCKED
                    }
                    FingerMode.SCROLLING -> fingerMode = FingerMode.BLOCKED
                    else -> {}
                }
            }

            MotionEvent.ACTION_UP -> {
                handler.removeCallbacks(flushRunnable)
                when (fingerMode) {
                    FingerMode.PENDING -> {
                        // 很短的一筆（例如小數點）：補送暫存再收筆
                        pending.add(sample(ev, 0, -1, Protocol.ACTION_UP))
                        flushPending()
                    }
                    FingerMode.WRITING -> {
                        if (ev.getPointerId(0) == fingerId) emit(sample(ev, 0, -1, Protocol.ACTION_UP))
                    }
                    else -> {}
                }
                pending.clear()
                fingerMode = FingerMode.IDLE
            }

            MotionEvent.ACTION_CANCEL -> {
                handler.removeCallbacks(flushRunnable)
                if (fingerMode == FingerMode.WRITING) {
                    val i = ev.findPointerIndex(fingerId).coerceAtLeast(0)
                    emit(sample(ev, i, -1, Protocol.ACTION_CANCEL))
                }
                pending.clear()
                fingerMode = FingerMode.IDLE
            }
        }
    }

    private fun flushPending() {
        handler.removeCallbacks(flushRunnable)
        for (s in pending) emit(s)
        pending.clear()
        fingerMode = FingerMode.WRITING
    }

    /** 觸控筆落下時，結束手指的狀態。 */
    private fun abortFinger() {
        handler.removeCallbacks(flushRunnable)
        pending.clear()
        if (fingerMode == FingerMode.WRITING) {
            out.send(Protocol.pen(Protocol.ACTION_CANCEL, Protocol.TOOL_FINGER, 0, 0f, 0f, 0f, 0, 0, 0, 0))
        }
        fingerMode = FingerMode.BLOCKED
    }

    private fun isPalm(ev: MotionEvent, i: Int): Boolean = ev.getTouchMajor(i) > palmPx

    // ---------------------------------------------------------------- 捲動

    private fun startScroll(ev: MotionEvent) {
        if (ev.pointerCount < 2) {
            fingerMode = FingerMode.BLOCKED
            return
        }
        fingerMode = FingerMode.SCROLLING
        lastCx = (ev.getX(0) + ev.getX(1)) / 2f
        lastCy = (ev.getY(0) + ev.getY(1)) / 2f
        scrollAccX = 0f
        scrollAccY = 0f
    }

    private fun doScroll(ev: MotionEvent) {
        if (ev.pointerCount < 2) return
        val cx = (ev.getX(0) + ev.getX(1)) / 2f
        val cy = (ev.getY(0) + ev.getY(1)) / 2f
        scrollAccX += (cx - lastCx) * eighthDpPerPx
        scrollAccY += (cy - lastCy) * eighthDpPerPx
        lastCx = cx
        lastCy = cy
        val ix = scrollAccX.toInt()
        val iy = scrollAccY.toInt()
        if (ix != 0 || iy != 0) {
            scrollAccX -= ix
            scrollAccY -= iy
            out.send(Protocol.scroll(ix, iy))
        }
    }

    // ---------------------------------------------------------------- 取樣

    private fun emit(s: Sample) {
        out.send(s.msg)
        out.ink(s.x, s.y, s.action)
    }

    /** 先送批次裡的歷史點，再送目前的點，線條才會平滑。 */
    private fun emitWithHistory(ev: MotionEvent, i: Int, action: Int) {
        for (k in 0 until ev.historySize) emit(sample(ev, i, k, action))
        emit(sample(ev, i, -1, action))
    }

    /** hist < 0 表示目前的點，否則是第 hist 個歷史點。 */
    private fun sample(ev: MotionEvent, i: Int, hist: Int, action: Int): Sample {
        val cur = hist < 0
        val x = if (cur) ev.getX(i) else ev.getHistoricalX(i, hist)
        val y = if (cur) ev.getY(i) else ev.getHistoricalY(i, hist)
        val time = if (cur) ev.eventTime else ev.getHistoricalEventTime(hist)

        val tool = when (ev.getToolType(i)) {
            MotionEvent.TOOL_TYPE_STYLUS -> Protocol.TOOL_STYLUS
            MotionEvent.TOOL_TYPE_ERASER -> Protocol.TOOL_ERASER
            MotionEvent.TOOL_TYPE_MOUSE -> Protocol.TOOL_MOUSE
            else -> Protocol.TOOL_FINGER
        }

        var pressure = FINGER_PRESSURE
        var tiltX = 0
        var tiltY = 0
        var rotation = 0
        var buttons = 0
        if (tool == Protocol.TOOL_STYLUS || tool == Protocol.TOOL_ERASER) {
            pressure = if (cur) ev.getPressure(i) else ev.getHistoricalPressure(i, hist)
            val tilt = if (cur) ev.getAxisValue(MotionEvent.AXIS_TILT, i)
            else ev.getHistoricalAxisValue(MotionEvent.AXIS_TILT, i, hist)
            val orient = (if (cur) ev.getOrientation(i) else ev.getHistoricalOrientation(i, hist)).toDouble()
            // Android：tilt = 與螢幕法線的夾角，orientation = 筆指向的方向（0 = 螢幕上方，順時針為正）
            // Windows：tiltX 向右為正，tiltY 向使用者（下方）為正
            val t = tan(tilt.toDouble().coerceIn(0.0, 1.55))
            tiltX = Math.toDegrees(atan(sin(orient) * t)).roundToInt()
            tiltY = Math.toDegrees(atan(-cos(orient) * t)).roundToInt()
            rotation = ((Math.toDegrees(orient).roundToInt() % 360) + 360) % 360

            val bs = ev.buttonState
            if ((bs and (MotionEvent.BUTTON_STYLUS_PRIMARY or MotionEvent.BUTTON_SECONDARY)) != 0) {
                buttons = buttons or Protocol.BTN_PRIMARY
            }
            if ((bs and (MotionEvent.BUTTON_STYLUS_SECONDARY or MotionEvent.BUTTON_TERTIARY)) != 0) {
                buttons = buttons or Protocol.BTN_SECONDARY
            }
        }

        val w = view.width.coerceAtLeast(1).toFloat()
        val h = view.height.coerceAtLeast(1).toFloat()
        val msg = Protocol.pen(action, tool, buttons, x / w, y / h, pressure, tiltX, tiltY, rotation, time)
        return Sample(msg, x, y, action)
    }

    private fun isStylusTool(toolType: Int) =
        toolType == MotionEvent.TOOL_TYPE_STYLUS || toolType == MotionEvent.TOOL_TYPE_ERASER
}
