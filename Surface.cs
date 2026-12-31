using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Text;
using System.Windows.Forms;

internal static class Surface
{
    internal static readonly Color Ink = Color.FromArgb(25, 45, 55);
    internal static readonly Color Subtle = Color.FromArgb(89, 108, 121);
    internal static readonly Color Accent = Color.FromArgb(0, 112, 108);
    internal static readonly Color Canvas = Color.FromArgb(240, 245, 246);
    internal static readonly Color Edge = Color.FromArgb(220, 230, 233);

    internal static GraphicsPath Shape(RectangleF box, float radius)
    {
        float size = Math.Max(1, Math.Min(radius * 2, Math.Min(box.Width, box.Height)));
        var path = new GraphicsPath();
        path.AddArc(box.Left, box.Top, size, size, 180, 90);
        path.AddArc(box.Right - size, box.Top, size, size, 270, 90);
        path.AddArc(box.Right - size, box.Bottom - size, size, size, 0, 90);
        path.AddArc(box.Left, box.Bottom - size, size, size, 90, 90);
        path.CloseFigure();
        return path;
    }

    internal static void Fill(Graphics g, Rectangle bounds, float radius, Color fill, Color edge)
    {
        if (bounds.Width <= 1 || bounds.Height <= 1) return;
        var box = new RectangleF(bounds.Left + .5f, bounds.Top + .5f, bounds.Width - 1, bounds.Height - 1);
        g.SmoothingMode = SmoothingMode.AntiAlias;
        using (var path = Shape(box, radius))
        using (var brush = new SolidBrush(fill))
        using (var pen = new Pen(edge))
        {
            g.FillPath(brush, path);
            if (edge.A > 0) g.DrawPath(pen, path);
        }
    }

    internal static void Photo(Graphics g, Image image, Rectangle target, float radius)
    {
        if (target.Width < 2 || target.Height < 2 || image == null) return;
        float zoom = Math.Max((float)target.Width / image.Width, (float)target.Height / image.Height);
        float x = target.Left + (target.Width - image.Width * zoom) / 2;
        float y = target.Top + (target.Height - image.Height * zoom) / 2;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.InterpolationMode = InterpolationMode.HighQualityBilinear;
        using (var brush = new TextureBrush(image, WrapMode.TileFlipXY))
        using (var path = Shape(target, radius))
        {
            brush.TranslateTransform(x, y);
            brush.ScaleTransform(zoom, zoom);
            g.FillPath(brush, path);
        }
    }

    internal static void Write(Graphics g, string text, Font font, Color color, Rectangle box, StringAlignment align)
    {
        if (String.IsNullOrEmpty(text) || box.Width <= 0 || box.Height <= 0) return;
        g.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;
        using (var brush = new SolidBrush(color))
        using (var format = new StringFormat {
            LineAlignment = StringAlignment.Center, Alignment = align,
            Trimming = StringTrimming.EllipsisCharacter, FormatFlags = StringFormatFlags.NoWrap
        }) g.DrawString(text, font, brush, box, format);
    }

    internal static void Symbol(Graphics g, string icon, Color color, float x, float y, float scale)
    {
        var state = g.Save();
        g.TranslateTransform(x, y);
        g.ScaleTransform(scale, scale);
        g.SmoothingMode = SmoothingMode.AntiAlias;
        using (var pen = new Pen(color, 1.65f) {
            StartCap = LineCap.Round, EndCap = LineCap.Round, LineJoin = LineJoin.Round
        })
        using (var fill = new SolidBrush(color))
        {
            switch (icon)
            {
                case "minimize": g.DrawLine(pen, 3.5f,8,12.5f,8); break;
                case "maximize":
                    g.DrawLines(pen, new [] { new Point(3,7), new Point(3,3), new Point(7,3) });
                    g.DrawLines(pen, new [] { new Point(9,13), new Point(13,13), new Point(13,9) }); break;
                case "restore":
                    g.DrawLines(pen, new [] { new PointF(3,6.5f), new PointF(6.5f,6.5f), new PointF(6.5f,3) });
                    g.DrawLines(pen, new [] { new PointF(9.5f,13), new PointF(9.5f,9.5f), new PointF(13,9.5f) }); break;
                case "close": g.DrawLine(pen,4,4,12,12); g.DrawLine(pen,12,4,4,12); break;
                case "add": g.DrawLine(pen,2,8,14,8); g.DrawLine(pen,8,2,8,14); break;
                case "play": g.FillPolygon(fill, new [] { new Point(4,1),new Point(15,8),new Point(4,15) }); break;
                case "stop": Fill(g,new Rectangle(3,3,11,11),2,color,Color.Transparent); break;
                case "more":
                    for (int i=2; i<=14; i+=6) g.FillEllipse(fill,i-1.4f,6.6f,2.8f,2.8f);
                    break;
                case "globe":
                    g.DrawEllipse(pen,1,1,14,14); g.DrawEllipse(pen,5,1,6,14); g.DrawLine(pen,1,8,15,8); break;
                case "screen":
                    using (var box = Shape(new Rectangle(1,2,14,10),2)) g.DrawPath(pen,box);
                    g.DrawLine(pen,8,12,8,15); g.DrawLine(pen,5,15,11,15); break;
                case "external":
                    g.DrawLine(pen,3,13,13,3);
                    g.DrawLines(pen, new [] { new Point(5,3), new Point(13,3), new Point(13,11) }); break;
            }
        }
        g.Restore(state);
    }
}

internal sealed class ActionControl : Button
{
    private readonly float scale;
    private readonly bool primary;
    private readonly bool circular;
    private bool hover, down;
    internal string Symbol { get; set; }

    internal ActionControl(float ratio, bool filled, bool circle)
    {
        scale = ratio;
        primary = filled;
        circular = circle;
        FlatStyle = FlatStyle.Flat;
        FlatAppearance.BorderSize = 0;
        BackColor = Color.Transparent;
        ForeColor = filled ? Color.White : Surface.Ink;
        UseVisualStyleBackColor = false;
        Cursor = Cursors.Hand;
        DoubleBuffered = true;
        SetStyle(ControlStyles.ResizeRedraw, true);
    }

    protected override void OnMouseEnter(EventArgs e) { base.OnMouseEnter(e); hover = true; Invalidate(); }
    protected override void OnMouseLeave(EventArgs e) { base.OnMouseLeave(e); hover = down = false; Invalidate(); }
    protected override void OnMouseDown(MouseEventArgs e) { base.OnMouseDown(e); down = true; Invalidate(); }
    protected override void OnMouseUp(MouseEventArgs e) { down = false; base.OnMouseUp(e); Invalidate(); }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        // 透明按钮的缓冲区会被不同控件复用，圆角外侧也要绘制父级底色。
        var sheet = Parent as Sheet;
        g.Clear(sheet != null ? sheet.Tint : Parent == null ? Surface.Canvas : Parent.BackColor);
        var color = ForeColor;
        var fill = primary ? Surface.Accent : Color.White;
        var line = primary ? Color.Transparent : Surface.Edge;
        if (circular)
        {
            fill = Color.FromArgb(226, 233, 236);
            line = Color.Transparent;
            color = Color.FromArgb(67, 86, 99);
        }
        if (TextAlign == ContentAlignment.MiddleRight) fill = line = Color.Transparent;
        if (!Enabled)
        {
            fill = Color.FromArgb(239,243,245);
            line = Color.Transparent;
            color = Color.FromArgb(125,143,151);
        }
        else if (hover)
        {
            bool closing = Symbol == "close";
            color = closing || primary ? Color.White : Surface.Accent;
            fill = closing ? Color.FromArgb(216,57,70) : primary ? Color.FromArgb(0,94,92) : Color.FromArgb(217,239,235);
            line = Color.Transparent;
        }
        if (down) fill = ControlPaint.Dark(fill,.08f);
        if (Focused && ShowFocusCues) line = Color.FromArgb(23,143,135);
        Surface.Fill(g, ClientRectangle, circular ? Height / 2f : 11 * scale, fill, line);
        bool hasIcon = !String.IsNullOrEmpty(Symbol);
        float space = hasIcon ? 23 * scale : 0;
        float textWidth = String.IsNullOrEmpty(Text) ? 0 : g.MeasureString(Text, Font).Width;
        float start = (Width - textWidth - space) / 2;
        if (hasIcon)
        {
            float left = String.IsNullOrEmpty(Text) ? (Width - 16*scale)/2 : Math.Max(4*scale,start);
            Surface.Symbol(g, Symbol, color, left, (Height - 16*scale)/2, scale);
        }
        var bounds = new Rectangle((int)space,0,Width-(int)space,Height);
        Surface.Write(g, Text, Font, color, bounds, StringAlignment.Center);
    }
}

internal sealed class CaptionLabel : Label
{
    protected override void OnPaint(PaintEventArgs e)
    {
        Surface.Write(e.Graphics, Text, Font, ForeColor, ClientRectangle,
            TextAlign == ContentAlignment.MiddleCenter ? StringAlignment.Center : StringAlignment.Near);
    }
}

internal sealed class ArtBox : PictureBox
{
    internal float Radius { get; set; }
    internal bool PlayBadge { get; set; }

    protected override void OnPaint(PaintEventArgs e)
    {
        Surface.Photo(e.Graphics, Image, ClientRectangle, Radius);
        if (!PlayBadge) return;
        int diameter = Math.Max(22, Height / 4);
        int left = (Width - diameter) / 2, top = (Height - diameter) / 2;
        Surface.Fill(e.Graphics, new Rectangle(left, top, diameter, diameter), diameter / 2f,
            Color.FromArgb(164, 16, 37, 47), Color.FromArgb(184, Color.White));
        Surface.Symbol(e.Graphics, "play", Color.White, left + diameter * .29f, top + diameter * .25f, diameter / 32f);
    }
}

internal sealed class Sheet : Panel
{
    private readonly float radius;
    private Color tint = Color.White;
    internal Color Tint
    {
        get { return tint; }
        set { if (tint != value) { tint = value; Invalidate(true); } }
    }
    internal Sheet(float size)
    {
        radius = size;
        BackColor = Color.Transparent;
        DoubleBuffered = true;
        SetStyle(ControlStyles.ResizeRedraw, true);
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        Surface.Fill(e.Graphics, ClientRectangle, radius, tint, tint == Color.White ? Surface.Edge : Surface.Accent);
        base.OnPaint(e);
    }
}
