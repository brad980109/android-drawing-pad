using System.Buffers.Binary;
using System.Net;
using System.Net.Sockets;

namespace PcHost;

/// <summary>
/// 在 127.0.0.1:Port 等手機連線（adb reverse 會把手機上的同一個埠轉到這裡）。
/// 一次服務一支手機；所有輸入注入都在這條執行緒上完成。
/// </summary>
sealed class PadServer
{
    readonly int port;
    readonly Settings settings;
    readonly ScreenMapper mapper;
    readonly InputRouter router;

    Thread? thread;
    volatile bool running;
    TcpListener? listener;
    volatile TcpClient? current;

    public PadServer(Settings settings, ScreenMapper mapper, InputRouter router)
    {
        this.settings = settings;
        port = settings.Port;
        this.mapper = mapper;
        this.router = router;
    }

    public volatile bool Connected;
    public volatile string Status = "啟動中…";
    public volatile string PhoneInfo = "";

    public void Start()
    {
        running = true;
        thread = new Thread(Run) { IsBackground = true, Name = "PadServer" };
        thread.Start();
    }

    public void Stop()
    {
        running = false;
        try { listener?.Stop(); } catch { }
        try { current?.Close(); } catch { }
        thread?.Join(2000);
    }

    void Run()
    {
        while (running)
        {
            try
            {
                listener = new TcpListener(IPAddress.Loopback, port);
                listener.Start(1);
                Status = "等待手機 App 連線";
                Log.Info($"開始監聽 127.0.0.1:{port}");
                while (running)
                {
                    using var client = listener.AcceptTcpClient();
                    current = client;
                    Handle(client);
                    current = null;
                }
            }
            catch (Exception ex) when (running)
            {
                Status = $"無法監聽連接埠 {port}：{ex.Message}";
                Log.Info(Status);
                Thread.Sleep(3000);
            }
            catch
            {
                // 正在結束程式
            }
            finally
            {
                try { listener?.Stop(); } catch { }
            }
        }
    }

    void Handle(TcpClient client)
    {
        client.NoDelay = true;
        client.ReceiveTimeout = 3000; // 手機每 500ms 會送心跳
        var stream = client.GetStream();
        var input = new BufferedStream(stream, 8192);
        var buf = new byte[32];
        var status = new byte[2];
        long lastSent = 0;
        byte lastMode = 0;

        // 這條執行緒（狀態）和 ScreenStreamer（畫面）都會寫入，用鎖串行化
        var writeLock = new object();
        var streamer = new ScreenStreamer(settings, mapper, (data, len) =>
        {
            lock (writeLock) stream.Write(data, 0, len);
        }, router.RefreshAnchorIfIdle);

        router.OnConnected();
        Log.Info("手機已連線");

        try
        {
            SendStatus();
            while (running)
            {
                int type = input.ReadByte();
                if (type < 0) break;

                switch (type)
                {
                    case Protocol.MsgPen:
                        input.ReadExactly(buf, 0, Protocol.PenPayload);
                        router.OnPen(PenSample.Parse(buf.AsSpan(0, Protocol.PenPayload)));
                        break;

                    case Protocol.MsgHello:
                        input.ReadExactly(buf, 0, Protocol.HelloPayload);
                        if (buf[0] != 'D' || buf[1] != 'R' || buf[2] != 'W' || buf[3] != 'B')
                            throw new InvalidDataException("HELLO 格式錯誤");
                        if (buf[4] != Protocol.Version)
                            throw new InvalidDataException($"協定版本不符：手機 {buf[4]}，電腦 {Protocol.Version}，請更新兩端");
                        int w = BinaryPrimitives.ReadUInt16LittleEndian(buf.AsSpan(5));
                        int h = BinaryPrimitives.ReadUInt16LittleEndian(buf.AsSpan(7));
                        mapper.SetPhoneSize(w, h);
                        PhoneInfo = $"{w}×{h}";
                        streamer.PhoneWidth = w;
                        streamer.Start();
                        Connected = true;
                        Status = $"手機已連線（畫面 {w}×{h}）";
                        Log.Info($"{Status}，對應區域 {mapper.MappedArea}");
                        break;

                    case Protocol.MsgHeartbeat:
                        break;

                    case Protocol.MsgScroll:
                        input.ReadExactly(buf, 0, Protocol.ScrollPayload);
                        router.OnScroll(
                            BinaryPrimitives.ReadInt16LittleEndian(buf.AsSpan(0)),
                            BinaryPrimitives.ReadInt16LittleEndian(buf.AsSpan(2)));
                        break;

                    default:
                        throw new InvalidDataException($"未知的訊息類型 {type}");
                }

                if (router.ModeByte != lastMode || Environment.TickCount64 - lastSent >= 500)
                    SendStatus();
            }
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException or SocketException or ObjectDisposedException)
        {
            Log.Info($"連線結束：{ex.Message}");
        }
        finally
        {
            try { client.Close(); } catch { } // 讓 streamer 的寫入立刻失敗並結束
            streamer.Stop();
            router.OnDisconnected();
            Connected = false;
            PhoneInfo = "";
            Status = "等待手機 App 連線";
        }

        void SendStatus()
        {
            // 畫面正在傳送時不要等：這條執行緒還要處理筆輸入，下一個訊息再送就好
            if (!Monitor.TryEnter(writeLock)) return;
            try
            {
                byte mode = router.ModeByte;
                status[0] = Protocol.MsgStatus;
                status[1] = mode;
                stream.Write(status, 0, 2);
                lastMode = mode;
                lastSent = Environment.TickCount64;
            }
            finally
            {
                Monitor.Exit(writeLock);
            }
        }
    }
}
