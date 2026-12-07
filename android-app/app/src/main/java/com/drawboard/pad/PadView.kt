package com.drawboard.pad

import android.annotation.SuppressLint
import android.content.Context
import android.graphics.Canvas
import android.graphics.Color
import android.graphics.Bitmap
import android.graphics.Paint
import android.graphics.RectF
import android.os.SystemClock
import android.view.MotionEvent
import android.view.View

/**
 * 全螢幕的寫字面板：把觸控交給 InputProcessor，畫出連線狀態和一段會淡出的筆跡（確認手機有收到觸控）。
 */
@SuppressLint("ViewConstructor")
class PadView(context: Context, private val connection: Connection) : View(context) {

    private class Ink(val x: Float, val y: Float, val time: Long, val startsStroke: Boolean)

    private val density = resources.displayMetrics.density

    private val processor = InputProcessor(this, object : InputProcessor.Output {
        override fun send(msg: ByteArray) = connection.send(msg)
        override fun ink(x: Float, y: Float, action: Int) = addInk(x, y, action)
    })

    private var connected = false
    private var mode = 0

    /** 電腦傳來的寫字區域畫面；null = 沒有畫面。 */
    private var frame: Bitmap? = null
    private val frameRect = RectF()
    private val framePaintBmp = Paint(Paint.FILTER_BITMAP_FLAG or Paint.ANTI_ALIAS_FLAG)
    private val pillPaint = Paint(Paint.ANTI_ALIAS_FLAG).apply { color = Color.argb(170, 20, 22, 28) }

    fun setFrame(bmp: Bitmap?) {
        if (bmp === frame) return
        frame = bmp
        invalidate()
    }

    private val trail = ArrayList<Ink>()
    private var nextStartsStroke = true

    private val titlePaint = Paint(Paint.ANTI_ALIAS_FLAG).apply {
        color = Color.rgb(220, 222, 228)
        textSize = 22f * density
        textAlign = Paint.Align.CENTER
    }
    private val hintPaint = Paint(Paint.ANTI_ALIAS_FLAG).apply {
        color = Color.rgb(140, 144, 156)
        textSize = 15f * density
        textAlign = Paint.Align.CENTER
    }
    private val badgePaint = Paint(Paint.ANTI_ALIAS_FLAG).apply {
        textSize = 13f * density
        textAlign = Paint.Align.LEFT
    }
    private val dotPaint = Paint(Paint.ANTI_ALIAS_FLAG)
    private val framePaint = Paint().apply {
        style = Paint.Style.STROKE
        strokeWidth = 2f * density
    }
    private val inkPaint = Paint(Paint.ANTI_ALIAS_FLAG).apply {
        style = Paint.Style.STROKE
        strokeWidth = 3f * density
        strokeCap = Paint.Cap.ROUND
        color = Color.WHITE
    }

    fun setStatus(isConnected: Boolean, newMode: Int) {
        if (isConnected == connected && newMode == mode) return
        connected = isConnected
        mode = newMode
        invalidate()
    }

    override fun onSizeChanged(w: Int, h: Int, oldw: Int, oldh: Int) {
        super.onSizeChanged(w, h, oldw, oldh)
        connection.setViewSize(w, h)
    }

    @SuppressLint("ClickableViewAccessibility")
    override fun onTouchEvent(event: MotionEvent): Boolean {
        if (event.actionMasked == MotionEvent.ACTION_DOWN) {
            // 不等 vsync 批次，觸控一到就送，降低延遲
            requestUnbufferedDispatch(event)
        }
        processor.onTouch(event)
        return true
    }

    override fun onHoverEvent(event: MotionEvent): Boolean {
        processor.onHover(event)
        return true
    }

    private fun addInk(x: Float, y: Float, action: Int) {
        when (action) {
            Protocol.ACTION_DOWN -> {
                trail.add(Ink(x, y, SystemClock.uptimeMillis(), true))
                nextStartsStroke = false
            }
            Protocol.ACTION_MOVE -> {
                trail.add(Ink(x, y, SystemClock.uptimeMillis(), nextStartsStroke))
                nextStartsStroke = false
            }
            Protocol.ACTION_UP, Protocol.ACTION_CANCEL -> nextStartsStroke = true
            else -> return
        }
        invalidate()
    }

    override fun onDraw(canvas: Canvas) {
        canvas.drawColor(Color.rgb(18, 20, 24))
        val w = width.toFloat()
        val h = height.toFloat()

        // 電腦畫面鋪滿（寫字區域本來就是手機的長寬比）
        val f = frame
        if (f != null) {
            frameRect.set(0f, 0f, w, h)
            canvas.drawBitmap(f, null, frameRect, framePaintBmp)
        }
        // 有電腦畫面時，手機上的即時筆跡改成橘色才看得到
        inkPaint.color = if (f != null) Color.rgb(255, 120, 0) else Color.WHITE

        // 外框：顏色代表狀態
        framePaint.color = if (connected) Color.rgb(60, 160, 100) else Color.rgb(90, 90, 100)
        val inset = framePaint.strokeWidth / 2
        canvas.drawRect(inset, inset, w - inset, h - inset, framePaint)

        // 狀態標籤
        val pad = 14f * density
        dotPaint.color = when {
            !connected -> Color.rgb(200, 120, 60)
            mode == Protocol.MODE_MOUSE -> Color.rgb(80, 150, 230)
            else -> Color.rgb(60, 190, 110)
        }
        val label = when {
            !connected -> "等待電腦端連線…"
            mode == Protocol.MODE_MOUSE -> "已連線 · 滑鼠模式"
            else -> "已連線 · 筆模式"
        }
        // 半透明底，疊在電腦畫面上也看得清楚
        val labelRight = pad + 16f * density + badgePaint.measureText(label) + 8f * density
        canvas.drawRoundRect(pad - 6f * density, pad - 4f * density, labelRight, pad + 16f * density,
            10f * density, 10f * density, pillPaint)
        canvas.drawCircle(pad + 5f * density, pad + 6f * density, 5f * density, dotPaint)
        badgePaint.color = Color.rgb(200, 204, 214)
        canvas.drawText(label, pad + 16f * density, pad + 11f * density, badgePaint)

        if (!connected) {
            canvas.drawText("等待電腦端連線", w / 2, h / 2 - 20f * density, titlePaint)
            canvas.drawText("用 USB 連接電腦，並在電腦上啟動 DrawBoardHost", w / 2, h / 2 + 14f * density, hintPaint)
        } else if (f == null && trail.isEmpty()) {
            canvas.drawText("一指寫字 · 兩指拖曳捲動", w / 2, h / 2, hintPaint)
        }

        drawTrail(canvas)
    }

    private fun drawTrail(canvas: Canvas) {
        if (trail.isEmpty()) return
        val now = SystemClock.uptimeMillis()
        val life = 900L
        trail.removeAll { now - it.time > life }
        for (i in 1 until trail.size) {
            val p = trail[i]
            if (p.startsStroke) continue
            val q = trail[i - 1]
            val age = (now - p.time).coerceIn(0, life)
            inkPaint.alpha = (255 * (1f - age.toFloat() / life)).toInt()
            canvas.drawLine(q.x, q.y, p.x, p.y, inkPaint)
        }
        if (trail.isNotEmpty()) postInvalidateOnAnimation()
    }
}
