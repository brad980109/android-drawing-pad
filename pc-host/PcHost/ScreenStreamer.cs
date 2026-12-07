using System.Buffers.Binary;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;

namespace PcHost;

/// <summary>
/// 不斷擷取目前的寫字區域，壓成 JPEG 傳給手機當背景顯示。
/// 畫面沒變就不送；寬度不超過手機畫面寬（也不超過 MaxWidth），避免浪費頻寬。
/// </summary>
sealed class ScreenStreamer
{
    const int MaxWidth = 1600;
    const int HeaderSize = 5;

    readonly Settings settings;
    readonly ScreenMapper mapper;
    readonly Action<byte[], int> send;
    Thread? thread;
    volatile bool running;

    readonly Action? beforeCapture;

    public ScreenStreamer(Settings settings, ScreenMapper mapper, Action<byte[], int> send, Action? beforeCapture = null)
    {
        this.settings = settings;
        this.mapper = mapper;
        this.send = send;
        this.beforeCapture = beforeCapture;
    }

    /// <summary>手機畫面寬（像素），用來決定縮放後的大小。</summary>
    public volatile int PhoneWidth;

    public void Start()
    {
        if (thread != null) return;
        running = true;
        thread = new Thread(Run) { IsBackground = true, Name = "ScreenStreamer", Priority = ThreadPriority.BelowNormal };
        thread.Start();
    }

    public void Stop()
    {
        running = false;
        thread?.Join(1000);
        thread = null;
    }

    void Run()
    {
        var jpeg = ImageCodecInfo.GetImageEncoders().First(c => c.FormatID == ImageFormat.Jpeg.Guid);
        var output = new MemoryStream(256 * 1024);
        Bitmap? capture = null;
        Bitmap? scaled = null;
        byte[] current = Array.Empty<byte>();
        byte[] previous = Array.Empty<byte>();
        Rectangle previousRect = Rectangle.Empty;
        int previousOutW = 0;
        bool wasEnabled = false;

        try
        {
            while (running)
            {
                long start = Environment.TickCount64;
                int interval = 1000 / Math.Clamp(settings.StreamFps, 1, 60);

                if (!settings.StreamScreen)
                {
                    if (wasEnabled)
                    {
                        SendClear(output); // 長度 0 = 清除手機上的畫面
                        wasEnabled = false;
                        previous = Array.Empty<byte>();
                    }
                    Thread.Sleep(200);
                    continue;
                }
                wasEnabled = true;

                try
                {
                    beforeCapture?.Invoke();
                    var r = mapper.MappedArea;
                    if (r.Width >= 2 && r.Height >= 2)
                    {
                        if (capture == null || capture.Size != r.Size)
                        {
                            capture?.Dispose();
                            capture = new Bitmap(r.Width, r.Height, PixelFormat.Format32bppRgb);
                        }
                        using (var g = Graphics.FromImage(capture))
                            g.CopyFromScreen(r.X, r.Y, 0, 0, r.Size, CopyPixelOperation.SourceCopy);

                        int outW = Math.Min(r.Width, Math.Min(PhoneWidth > 0 ? PhoneWidth : MaxWidth, MaxWidth));
                        int outH = Math.Max(1, (int)Math.Round(r.Height * (double)outW / r.Width));

                        ReadPixels(capture, ref current);
                        bool changed = r != previousRect || outW != previousOutW ||
                                       !current.AsSpan().SequenceEqual(previous);
                        if (changed)
                        {
                            (previous, current) = (current, previous);
                            previousRect = r;
                            previousOutW = outW;

                            Bitmap frame = capture;
                            if (outW != r.Width)
                            {
                                if (scaled == null || scaled.Width != outW || scaled.Height != outH)
                                {
                                    scaled?.Dispose();
                                    scaled = new Bitmap(outW, outH, PixelFormat.Format24bppRgb);
                                }
                                using var g = Graphics.FromImage(scaled);
                                g.InterpolationMode = InterpolationMode.HighQualityBilinear;
                                g.PixelOffsetMode = PixelOffsetMode.HighQuality;
                                g.DrawImage(capture, 0, 0, outW, outH);
                                frame = scaled;
                            }

                            output.SetLength(0);
                            output.Write(new byte[HeaderSize]); // 先佔位，等知道長度再填
                            using var ep = new EncoderParameters(1);
                            ep.Param[0] = new EncoderParameter(System.Drawing.Imaging.Encoder.Quality,
                                (long)Math.Clamp(settings.StreamQuality, 1, 100));
                            frame.Save(output, jpeg, ep);
                            int len = (int)output.Length - HeaderSize;
                            var buf = output.GetBuffer();
                            buf[0] = Protocol.MsgFrame;
                            BinaryPrimitives.WriteInt32LittleEndian(buf.AsSpan(1), len);
                            send(buf, (int)output.Length);
                        }
                    }
                }
                catch (IOException)
                {
                    return; // 連線已斷，PadServer 會處理
                }
                catch (ObjectDisposedException)
                {
                    return;
                }
                catch (Exception ex)
                {
                    // 例如鎖定畫面、UAC 安全桌面時無法擷取：稍後再試
                    Log.Info($"擷取畫面失敗：{ex.Message}");
                    Thread.Sleep(1000);
                }

                int wait = interval - (int)(Environment.TickCount64 - start);
                if (wait > 0) Thread.Sleep(wait);
            }
        }
        finally
        {
            capture?.Dispose();
            scaled?.Dispose();
        }
    }

    void SendClear(MemoryStream output)
    {
        output.SetLength(0);
        output.Write(new byte[HeaderSize]);
        var buf = output.GetBuffer();
        buf[0] = Protocol.MsgFrame;
        BinaryPrimitives.WriteInt32LittleEndian(buf.AsSpan(1), 0);
        try { send(buf, HeaderSize); } catch { }
    }

    static void ReadPixels(Bitmap bmp, ref byte[] dest)
    {
        var data = bmp.LockBits(new Rectangle(Point.Empty, bmp.Size), ImageLockMode.ReadOnly, PixelFormat.Format32bppRgb);
        try
        {
            int size = Math.Abs(data.Stride) * data.Height;
            if (dest.Length != size) dest = new byte[size];
            Marshal.Copy(data.Scan0, dest, 0, size);
        }
        finally
        {
            bmp.UnlockBits(data);
        }
    }
}
