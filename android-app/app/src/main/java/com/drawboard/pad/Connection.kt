package com.drawboard.pad

import android.graphics.Bitmap
import android.graphics.BitmapFactory
import android.os.Handler
import android.os.Looper
import java.io.BufferedInputStream
import java.io.BufferedOutputStream
import java.io.DataInputStream
import java.io.IOException
import java.net.InetSocketAddress
import java.net.Socket
import java.util.concurrent.ArrayBlockingQueue
import java.util.concurrent.TimeUnit
import java.util.concurrent.atomic.AtomicReference

/**
 * 連到 127.0.0.1:PORT（電腦端用 adb reverse 把這個埠轉回電腦）。
 * 斷線後每秒重試，所以 USB 拔掉再插回、或電腦端重開，都會自動接回。
 *
 * 注意：adb reverse 設好但電腦端程式沒開時，連線會成功然後馬上被關掉，
 * 所以要等收到電腦端的 STATUS 訊息才算「已連線」。
 */
class Connection(
    private val listener: (connected: Boolean, mode: Int) -> Unit,
    private val onFrame: (Bitmap?) -> Unit,
) {

    private val mainHandler = Handler(Looper.getMainLooper())
    private val queue = ArrayBlockingQueue<ByteArray>(8192)

    /** 只保留最新一張畫面：主執行緒來不及畫時，舊的直接丟掉。 */
    private val pendingFrame = AtomicReference<Bitmap?>(null)
    private val deliverFrame = Runnable {
        val f = pendingFrame.getAndSet(null)
        if (f != null) onFrame(f)
    }

    @Volatile private var thread: Thread? = null
    @Volatile private var socket: Socket? = null
    @Volatile private var connected = false
    @Volatile private var viewW = 0
    @Volatile private var viewH = 0

    fun start() {
        if (thread != null) return
        val t = Thread({ runLoop() }, "pad-connection")
        t.isDaemon = true
        thread = t
        t.start()
    }

    fun stop() {
        val t = thread ?: return
        thread = null
        try { socket?.close() } catch (_: Exception) {}
        t.interrupt()
    }

    /** 只有在已連線時才排入佇列；未連線時丟掉，避免重連後送出過期的筆畫。 */
    fun send(msg: ByteArray) {
        if (connected) queue.offer(msg)
    }

    fun setViewSize(w: Int, h: Int) {
        viewW = w
        viewH = h
        if (connected) queue.offer(Protocol.hello(w, h))
    }

    private fun isCurrent() = thread === Thread.currentThread()

    private fun runLoop() {
        while (isCurrent()) {
            try {
                session()
            } catch (_: Exception) {
                // 連不上或斷線：稍後重試
            }
            connected = false
            queue.clear()
            pendingFrame.set(null)
            mainHandler.post { onFrame(null) }
            notifyStatus(false, 0)
            if (!isCurrent()) break
            try {
                Thread.sleep(1000)
            } catch (_: InterruptedException) {
            }
        }
    }

    private fun session() {
        val s = Socket()
        socket = s
        try {
            s.tcpNoDelay = true
            s.connect(InetSocketAddress("127.0.0.1", Protocol.PORT), 1500)
            s.soTimeout = 3000 // 電腦端每 500ms 會送 STATUS，3 秒沒收到就當作斷線
            val input = DataInputStream(BufferedInputStream(s.getInputStream()))
            val output = BufferedOutputStream(s.getOutputStream(), 8192)

            output.write(Protocol.hello(viewW, viewH))
            output.flush()

            val reader = Thread({
                try {
                    while (true) {
                        when (input.readByte()) {
                            Protocol.MSG_STATUS -> {
                                val mode = input.readUnsignedByte()
                                connected = true
                                notifyStatus(true, mode)
                            }
                            Protocol.MSG_HEARTBEAT -> {}
                            Protocol.MSG_FRAME -> {
                                val len = Integer.reverseBytes(input.readInt()) // 小端序
                                if (len < 0 || len > Protocol.MAX_FRAME_BYTES) throw IOException("bad frame length")
                                if (len == 0) {
                                    mainHandler.post { onFrame(null) }
                                } else {
                                    val data = ByteArray(len)
                                    input.readFully(data)
                                    val bmp = BitmapFactory.decodeByteArray(data, 0, len)
                                    if (bmp != null && pendingFrame.getAndSet(bmp) == null) {
                                        mainHandler.post(deliverFrame)
                                    }
                                }
                            }
                            else -> throw IOException("unknown message")
                        }
                    }
                } catch (_: Exception) {
                } finally {
                    try { s.close() } catch (_: Exception) {}
                }
            }, "pad-reader")
            reader.isDaemon = true
            reader.start()

            try {
                while (isCurrent() && !s.isClosed) {
                    val first = queue.poll(500, TimeUnit.MILLISECONDS)
                    if (first == null) {
                        output.write(Protocol.HEARTBEAT)
                    } else {
                        // 一次把佇列裡累積的訊息全部寫出去再 flush，減少系統呼叫
                        output.write(first)
                        while (true) {
                            val next = queue.poll() ?: break
                            output.write(next)
                        }
                    }
                    output.flush()
                }
            } finally {
                try { s.close() } catch (_: Exception) {}
                reader.join(1000)
            }
        } finally {
            try { s.close() } catch (_: Exception) {}
        }
    }

    private fun notifyStatus(isConnected: Boolean, mode: Int) {
        mainHandler.post { listener(isConnected, mode) }
    }
}
