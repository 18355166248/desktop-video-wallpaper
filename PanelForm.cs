using System;
using System.Drawing;
using System.Windows.Forms;

internal class PanelForm : Form
{
    protected static readonly Color Ink = Surface.Ink, Muted = Surface.Subtle, Accent = Surface.Accent, Paper = Surface.Canvas;
    private readonly ToolTip windowTips = new ToolTip();
    private readonly Font brand;
    private readonly Bitmap mark;
    private readonly Icon appIcon;
    private readonly ActionControl minimizeWindow, maximizeWindow, closeWindow;
    private bool maximized;
    protected readonly float scale;

    protected PanelForm(int width, int height)
    {
        FormBorderStyle = FormBorderStyle.None;
        appIcon = System.Drawing.Icon.ExtractAssociatedIcon(Application.ExecutablePath);
        Icon = appIcon;
        using (var data = typeof(PanelForm).Assembly.GetManifestResourceStream("Yinglan.png"))
        using (var image = Image.FromStream(data))
            mark = new Bitmap(image);
        DoubleBuffered = true;
        ResizeRedraw = true;
        BackColor = Paper;
        Font = new Font("Microsoft YaHei UI", 10);
        AutoScaleMode = AutoScaleMode.None;
        using (Graphics g = CreateGraphics()) scale = g.DpiX / 96f;
        StartPosition = FormStartPosition.Manual;
        var area = Screen.PrimaryScreen.WorkingArea;
        scale = Math.Min(scale, Math.Min(area.Width / (width + 24f), area.Height / (height + 70f)));
        brand = new Font(Font.FontFamily, 17 * scale, FontStyle.Bold, GraphicsUnit.Pixel);
        ClientSize = new Size(U(width), U(height));
        MinimumSize = ClientSize;
        minimizeWindow = WindowButton("minimize", "最小化");
        maximizeWindow = WindowButton("maximize", "最大化");
        closeWindow = WindowButton("close", "关闭窗口");
        minimizeWindow.Click += delegate { WindowState = FormWindowState.Minimized; };
        maximizeWindow.Click += delegate { ToggleWindow(); };
        closeWindow.Click += delegate { Close(); };
        Controls.AddRange(new Control[] { minimizeWindow, maximizeWindow, closeWindow });
        LayoutControls();
        SizeChanged += delegate { if (WindowState != FormWindowState.Minimized) LayoutControls(); };
        LocationChanged += delegate {
            if (WindowState == FormWindowState.Normal) FitWorkArea();
        };
        FitWorkArea();
        Location = new Point(area.Left + (area.Width - Width) / 2, area.Top + (area.Height - Height) / 2);
    }

    private void FitWorkArea()
    {
        var screen = Screen.FromHandle(Handle);
        var area = screen.WorkingArea;
        area.Offset(-screen.Bounds.Left, -screen.Bounds.Top);
        if (MaximizedBounds != area) MaximizedBounds = area;
    }

    private ActionControl WindowButton(string icon, string label)
    {
        var button = new ActionControl(scale, false, true) { Symbol = icon, Name = icon, AccessibleName = label };
        windowTips.SetToolTip(button, label);
        return button;
    }

    protected void SetCloseHint(string hint)
    {
        closeWindow.AccessibleName = hint;
        windowTips.SetToolTip(closeWindow, hint);
    }

    private void ToggleWindow()
    {
        if (WindowState == FormWindowState.Normal) FitWorkArea();
        WindowState = WindowState == FormWindowState.Maximized ? FormWindowState.Normal : FormWindowState.Maximized;
    }

    private void LayoutControls()
    {
        int right = ClientSize.Width - U(19);
        closeWindow.SetBounds(right - U(29), U(16), U(29), U(29));
        maximizeWindow.SetBounds(right - U(65), U(16), U(29), U(29));
        minimizeWindow.SetBounds(right - U(101), U(16), U(29), U(29));
        bool full = WindowState == FormWindowState.Maximized;
        if (full == maximized) return;
        maximized = full;
        maximizeWindow.Symbol = full ? "restore" : "maximize";
        maximizeWindow.AccessibleName = full ? "还原" : "最大化";
        windowTips.SetToolTip(maximizeWindow, maximizeWindow.AccessibleName);
        maximizeWindow.Invalidate();
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        base.OnPaint(e);
        if (brand == null) return;
        e.Graphics.InterpolationMode = System.Drawing.Drawing2D.InterpolationMode.HighQualityBicubic;
        e.Graphics.DrawImage(mark, new Rectangle(U(16), U(10), U(40), U(40)));
        Surface.Write(e.Graphics, Text, brand, Ink, new Rectangle(U(64), U(10), U(205), U(40)), StringAlignment.Near);
    }

    protected override void WndProc(ref Message message)
    {
        const int hitTest = 0x84, doubleClick = 0xa3, caption = 2;
        if (message.Msg == doubleClick && message.WParam.ToInt32() == caption)
        {
            ToggleWindow();
            message.Result = IntPtr.Zero;
            return;
        }
        base.WndProc(ref message);
        if (message.Msg != hitTest || message.Result.ToInt32() != 1 || scale <= 0) return;
        int coords = unchecked((int)message.LParam.ToInt64());
        var point = PointToClient(new Point((short)coords, (short)(coords >> 16)));
        int edge = Math.Max(5, U(6));
        int code = point.Y < U(59) ? caption : 1;
        if (WindowState != FormWindowState.Maximized)
        {
            bool left = point.X < edge, right = point.X >= ClientSize.Width - edge;
            if (point.Y < edge) code = left ? 13 : right ? 14 : 12;
            else if (point.Y >= ClientSize.Height - edge) code = left ? 16 : right ? 17 : 15;
            else if (left) code = 10;
            else if (right) code = 11;
        }
        message.Result = new IntPtr(code);
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            windowTips.Dispose();
            if (brand != null) brand.Dispose();
            if (mark != null) mark.Dispose();
            if (appIcon != null) appIcon.Dispose();
        }
        base.Dispose(disposing);
    }

    protected int U(int n) { return (int)Math.Round(n * scale); }

    protected Label Caption(string text, int x, int y, int width, int height, float points, bool bold, Color color)
    {
        var label = new CaptionLabel {
            Text = text, UseMnemonic = false, AutoEllipsis = true, TextAlign = ContentAlignment.MiddleLeft,
            Font = new Font(Font.FontFamily, points * scale * 96f / 72f, bold ? FontStyle.Bold : FontStyle.Regular, GraphicsUnit.Pixel),
            ForeColor = color, BackColor = Color.Transparent
        };
        label.SetBounds(U(x), U(y), U(width), U(height));
        return label;
    }

    protected ActionControl ActionButton(string text, int x, int y, int width, bool filled)
    {
        var button = new ActionControl(scale, filled, false) {
            Text = text, Font = new Font(Font.FontFamily, 14 * scale, FontStyle.Regular, GraphicsUnit.Pixel)
        };
        button.SetBounds(U(x), U(y), U(width), U(40));
        return button;
    }

    protected void Place(Control c, int x, int y, int w, int h)
    {
        c.SetBounds(U(x), U(y), U(w), U(h));
        c.Font = new Font(Font.FontFamily, 14 * scale, FontStyle.Regular, GraphicsUnit.Pixel);
    }
}
