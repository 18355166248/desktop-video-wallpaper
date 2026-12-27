using System;
using System.Drawing;
using System.Windows.Forms;

internal class PanelForm : Form
{
    protected static readonly Color Ink = Color.FromArgb(23, 43, 58), Muted = Color.FromArgb(80, 102, 117),
        Accent = Color.FromArgb(0, 111, 109), Paper = Color.FromArgb(242, 246, 248);
    protected readonly float scale;

    protected PanelForm(int width, int height)
    {
        BackColor = Paper;
        Font = new Font("Microsoft YaHei UI", 10);
        AutoScaleMode = AutoScaleMode.None;
        using (Graphics g = CreateGraphics()) scale = g.DpiX / 96f;
        FormBorderStyle = FormBorderStyle.FixedSingle;
        MaximizeBox = false;
        StartPosition = FormStartPosition.Manual;
        var area = Screen.PrimaryScreen.WorkingArea;
        scale = Math.Min(scale, Math.Min(area.Width / (width + 24f), area.Height / (height + 70f)));
        ClientSize = new Size(U(width), U(height));
        Location = new Point(area.Left + (area.Width - Width) / 2, area.Top + (area.Height - Height) / 2);
    }

    protected int U(int n) { return (int)Math.Round(n * scale); }

    protected Label Caption(string text, int x, int y, int width, int height, float points, bool bold, Color color)
    {
        var label = new Label {
            Text = text, UseMnemonic = false, AutoEllipsis = true, TextAlign = ContentAlignment.MiddleLeft,
            Font = new Font(Font.FontFamily, points * scale * 96f / 72f, bold ? FontStyle.Bold : FontStyle.Regular, GraphicsUnit.Pixel),
            ForeColor = color, BackColor = Color.Transparent
        };
        label.SetBounds(U(x), U(y), U(width), U(height));
        return label;
    }

    protected Button ActionButton(string text, int x, int y, int width, bool filled)
    {
        var button = new Button {
            Text = text, FlatStyle = FlatStyle.Flat, Cursor = Cursors.Hand,
            Font = new Font(Font.FontFamily, 14 * scale, FontStyle.Regular, GraphicsUnit.Pixel),
            ForeColor = filled ? Color.White : Ink, BackColor = filled ? Accent : Color.White
        };
        button.SetBounds(U(x), U(y), U(width), U(40));
        button.FlatAppearance.BorderColor = filled ? Accent : Color.FromArgb(197, 210, 216);
        return button;
    }


    protected void Place(Control c, int x, int y, int w, int h)
    {
        c.SetBounds(U(x), U(y), U(w), U(h));
        c.Font = new Font(Font.FontFamily, 14 * scale, FontStyle.Regular, GraphicsUnit.Pixel);
    }
}
