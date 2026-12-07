using System.Drawing.Drawing2D;

namespace PcHost;

/// <summary>
/// 全螢幕半透明遮罩，拖曳框出寫字區域。框出的區域會即時調整成手機畫面的長寬比（中間挖空顯示）。
/// </summary>
sealed class RegionPicker : Form
{
    static readonly Color HoleColor = Color.Magenta;

    readonly double aspect;
    Point? start;
    Rectangle drag;

    public Rectangle? Result { get; private set; }

    RegionPicker(double aspect)
    {
        this.aspect = aspect;
        AutoScaleMode = AutoScaleMode.None;
        FormBorderStyle = FormBorderStyle.None;
        StartPosition = FormStartPosition.Manual;
        Bounds = SystemInformation.VirtualScreen;
        TopMost = true;
        ShowInTaskbar = false;
        BackColor = Color.Black;
        Opacity = 0.55;
        TransparencyKey = HoleColor;
        DoubleBuffered = true;
        Cursor = Cursors.Cross;
        KeyPreview = true;
    }

    public static Rectangle? Pick(double aspect)
    {
        using var f = new RegionPicker(aspect);
        return f.ShowDialog() == DialogResult.OK ? f.Result : null;
    }

    protected override void OnShown(EventArgs e)
    {
        base.OnShown(e);
        Bounds = SystemInformation.VirtualScreen; // DPI 調整後再設一次，確保蓋滿整個桌面
        Activate();
    }

    Rectangle Fitted => ScreenMapper.Fit(drag, aspect);

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.SmoothingMode = SmoothingMode.None;

        // 說明文字：放在主螢幕中央上方
        var primary = Screen.PrimaryScreen?.Bounds ?? Bounds;
        var center = PointToClient(new Point(primary.X + primary.Width / 2, primary.Y + primary.Height / 6));
        using (var font = new Font("Microsoft JhengHei UI", 20, FontStyle.Bold, GraphicsUnit.Pixel))
        using (var sf = new StringFormat { Alignment = StringAlignment.Center })
        {
            g.DrawString("拖曳框出寫字區域（會自動調整成手機畫面比例）　Esc 取消",
                font, Brushes.White, center.X, center.Y, sf);
        }

        if (drag.Width <= 0 || drag.Height <= 0) return;

        var fit = Fitted;
        using (var hole = new SolidBrush(HoleColor)) g.FillRectangle(hole, fit);
        using (var dash = new Pen(Color.Gray, 1) { DashStyle = DashStyle.Dash }) g.DrawRectangle(dash, drag);
        using (var border = new Pen(Color.Gold, 3)) g.DrawRectangle(border, fit);
    }

    protected override void OnMouseDown(MouseEventArgs e)
    {
        if (e.Button != MouseButtons.Left) return;
        start = e.Location;
        drag = Rectangle.Empty;
        Invalidate();
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        if (start is not Point s) return;
        drag = Rectangle.FromLTRB(
            Math.Min(s.X, e.X), Math.Min(s.Y, e.Y),
            Math.Max(s.X, e.X), Math.Max(s.Y, e.Y));
        Invalidate();
    }

    protected override void OnMouseUp(MouseEventArgs e)
    {
        if (start == null) return;
        start = null;
        if (drag.Width < 40 || drag.Height < 40)
        {
            drag = Rectangle.Empty;
            Invalidate();
            return;
        }
        var fit = Fitted;
        var topLeft = PointToScreen(fit.Location);
        Result = new Rectangle(topLeft, fit.Size);
        DialogResult = DialogResult.OK;
        Close();
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        if (e.KeyCode == Keys.Escape)
        {
            DialogResult = DialogResult.Cancel;
            Close();
        }
    }
}

/// <summary>短暫顯示目前的寫字區域外框（不會擋到滑鼠）。</summary>
sealed class AreaFlash : Form
{
    readonly System.Windows.Forms.Timer timer = new() { Interval = 1500 };

    public AreaFlash(Rectangle area)
    {
        AutoScaleMode = AutoScaleMode.None;
        FormBorderStyle = FormBorderStyle.None;
        StartPosition = FormStartPosition.Manual;
        ShowInTaskbar = false;
        TopMost = true;
        BackColor = Color.Magenta;
        TransparencyKey = Color.Magenta;
        Bounds = Rectangle.Inflate(area, 4, 4);
        timer.Tick += (_, _) => Close();
    }

    protected override bool ShowWithoutActivation => true;

    protected override CreateParams CreateParams
    {
        get
        {
            const int WS_EX_TRANSPARENT = 0x20, WS_EX_TOOLWINDOW = 0x80, WS_EX_NOACTIVATE = 0x08000000;
            var cp = base.CreateParams;
            cp.ExStyle |= WS_EX_TRANSPARENT | WS_EX_TOOLWINDOW | WS_EX_NOACTIVATE;
            return cp;
        }
    }

    protected override void OnShown(EventArgs e)
    {
        base.OnShown(e);
        timer.Start();
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        using var pen = new Pen(Color.Gold, 6);
        e.Graphics.DrawRectangle(pen, 3, 3, Width - 7, Height - 7);
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing) timer.Dispose();
        base.Dispose(disposing);
    }
}
