namespace PcHost;

/// <summary>
/// 把手機上 0~1 的座標對應到螢幕實體像素。
/// 目標區域 = 選定的螢幕或框選區域；再把手機畫面的長寬比「等比塞進」目標區域並置中，字才不會變形。
/// </summary>
sealed class ScreenMapper
{
    readonly Settings settings;
    readonly object gate = new();
    double phoneAspect = 16.0 / 9.0; // 收到手機 HELLO 前的預設值（橫式）
    Rectangle mapped;

    public ScreenMapper(Settings settings)
    {
        this.settings = settings;
        Recompute();
    }

    public double PhoneAspect { get { lock (gate) return phoneAspect; } }

    /// <summary>實際對應到的螢幕區域（已依手機比例調整）。</summary>
    public Rectangle MappedArea { get { lock (gate) return mapped; } }

    public void SetPhoneSize(int width, int height)
    {
        if (width <= 0 || height <= 0) return;
        lock (gate) phoneAspect = (double)width / height;
        Recompute();
    }

    /// <summary>以滑鼠為中心模式的中心點；null = 下次使用時取目前游標位置。</summary>
    Point? anchor;

    public bool HasAnchor { get { lock (gate) return anchor != null; } }

    public void SetAnchor(Point p)
    {
        lock (gate) anchor = p;
        Recompute();
    }

    public void Recompute()
    {
        double aspect;
        Point? a;
        lock (gate)
        {
            aspect = phoneAspect;
            a = anchor;
        }

        Rectangle r;
        if (settings.FollowCursor)
        {
            r = CursorArea(a ?? Cursor.Position, aspect);
        }
        else
        {
            Rectangle target = settings.UseRegion && settings.HasRegion ? settings.Region : SelectedScreen().Bounds;
            r = Fit(target, aspect);
        }
        lock (gate) mapped = r;
    }

    /// <summary>以 center 為中心、寬度為螢幕寬 CursorAreaPercent% 的區域；超出螢幕時往內推。</summary>
    Rectangle CursorArea(Point center, double aspect)
    {
        var sb = Screen.FromPoint(center).Bounds;
        double w = sb.Width * Math.Clamp(settings.CursorAreaPercent, 5, 100) / 100.0;
        double h = w / aspect;
        if (h > sb.Height)
        {
            h = sb.Height;
            w = h * aspect;
        }
        int iw = Math.Clamp((int)Math.Round(w), 1, sb.Width);
        int ih = Math.Clamp((int)Math.Round(h), 1, sb.Height);
        int x = Math.Clamp(center.X - iw / 2, sb.Left, sb.Right - iw);
        int y = Math.Clamp(center.Y - ih / 2, sb.Top, sb.Bottom - ih);
        return new Rectangle(x, y, iw, ih);
    }

    public Point Map(double nx, double ny)
    {
        Rectangle r;
        lock (gate) r = mapped;
        return new Point(
            r.X + (int)Math.Round(Math.Clamp(nx, 0, 1) * (r.Width - 1)),
            r.Y + (int)Math.Round(Math.Clamp(ny, 0, 1) * (r.Height - 1)));
    }

    public Screen SelectedScreen() =>
        Screen.AllScreens.FirstOrDefault(s => s.DeviceName == settings.MonitorDevice)
        ?? Screen.PrimaryScreen
        ?? Screen.AllScreens[0];

    /// <summary>在 target 裡放一個長寬比為 aspect 的最大矩形，置中。</summary>
    public static Rectangle Fit(Rectangle target, double aspect)
    {
        if (target.Width <= 0 || target.Height <= 0 || aspect <= 0) return target;
        double w = target.Width;
        double h = w / aspect;
        if (h > target.Height)
        {
            h = target.Height;
            w = h * aspect;
        }
        int iw = Math.Max(1, (int)Math.Round(w));
        int ih = Math.Max(1, (int)Math.Round(h));
        return new Rectangle(
            target.X + (target.Width - iw) / 2,
            target.Y + (target.Height - ih) / 2,
            iw, ih);
    }
}
