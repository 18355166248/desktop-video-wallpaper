using System;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Windows.Forms;

internal sealed partial class Controller
{
    private readonly Sheet footer, preview, libraryCard;
    private readonly Font rowTitle;
    private int hoverRow = -1;
    private readonly ListBox rows = new ListBox {
        DrawMode = DrawMode.OwnerDrawFixed, IntegralHeight = false, BorderStyle = BorderStyle.None,
        AccessibleName = "本地壁纸", BackColor = Color.White
    };
    private readonly ArtBox picture = new ArtBox { BackColor = Color.White, AccessibleName = "选中壁纸预览" };
    private readonly ContextMenuStrip options = new ContextMenuStrip();
    private readonly Timer previewTimer = new Timer { Interval = 1000 / VideoStream.FrameRate };
    private readonly Stopwatch elapsed = new Stopwatch();
    private Label title, name, metadata, placeholder, reminder;
    private ActionControl apply, play, more, source;
    private VideoStream clip;
    private Bitmap frame;
    private Size previewResolution;
    private Wallpaper marked, pending;
    private bool refreshing;
    private Wallpaper Selected { get { return rows.SelectedItem as Wallpaper; } }

    private void SetupPreview()
    {
        MinimumSize = SizeFromClientSize(new Size(U(448), U(564)));
        rows.Font = new Font(Font.FontFamily, 13 * scale, FontStyle.Regular, GraphicsUnit.Pixel);
        picture.Radius = U(12);
        rows.DrawItem += DrawWallpaper;
        rows.Cursor = Cursors.Hand;
        rows.MouseMove += delegate(object sender, MouseEventArgs e) { Hover(rows.IndexFromPoint(e.Location)); };
        rows.MouseLeave += delegate { Hover(-1); };
        rows.SelectedIndexChanged += delegate { if (!refreshing) SelectionChanged(); };
        name = Caption("", 0, 0, 0, 0, 14.5f, true, Ink);
        metadata = Caption("", 0, 0, 0, 0, 9.5f, false, Muted);
        placeholder = Caption("读取壁纸中…", 0, 0, 0, 0, 11, false, Muted);
        placeholder.TextAlign = ContentAlignment.MiddleCenter;
        placeholder.BackColor = Paper;
        reminder = Caption("", 0, 0, 0, 0, 9, false, Muted);
        reminder.TextAlign = ContentAlignment.MiddleCenter;
        apply = ActionButton("应用到主屏", 0, 0, 138, true);
        play = ActionButton("预览 3 秒", 0, 0, 108, false);
        play.Symbol = "play";
        apply.Symbol = "screen";
        more = ActionButton("", 0, 0, 44, false);
        more.Symbol = "more";
        more.AccessibleName = "更多操作";
        tips.SetToolTip(more, "更多操作");
        source = ActionButton("", 0, 0, 148, false);
        source.Symbol = "external";
        source.ForeColor = Accent;
        source.TextAlign = ContentAlignment.MiddleRight;
        source.AutoEllipsis = true;
        source.Click += delegate {
            var item = Selected;
            if (item == null || Discovery.PageName(item.Source).Length == 0) return;
            try { Process.Start(item.Source); }
            catch (Exception error) { ShowMessage(error.Message); }
        };
        more.ContextMenuStrip = options;
        var remove = options.Items.Add("移出壁纸库", null, delegate {
            if (Selected != null) Remove(Selected);
        });
        remove.Name = "remove";
        remove.ToolTipText = "仅移除记录，保留原文件";
        more.Click += delegate { options.Show(more, new Point(0, more.Height)); };
        play.Click += delegate {
            if (Selected != null && Selected.IsImage) ApplyItem(Selected);
            else TogglePreview();
        };
        previewTimer.Tick += delegate { DrawPreview(); };
        apply.Click += async delegate {
            if (player.Loading != null)
            {
                player.CancelNext();
                ShowMessage("已取消应用。");
                return;
            }
            var item = Selected;
            if (item == null || item.Cover == null || !File.Exists(item.Path)) { Browse(); return; }
            if (item.IsImage) await SetSystemImage(item);
            else ApplyItem(item);
        };
        footer.Controls.Add(reminder);
        footer.Paint += DrawStatus;
        libraryCard.Controls.AddRange(new Control[] { title, summary, import, discover, rows });
        preview.Controls.AddRange(new Control[] { picture, placeholder, name, source, metadata, more, play, apply });
        Controls.AddRange(new Control[] { libraryCard, preview, footer });
        SizeChanged += delegate {
            if (WindowState == FormWindowState.Minimized) StopPreview();
            else LayoutPreview();
        };
        Shown += delegate { rows.Focus(); };
        LayoutPreview();
    }

    private void Hover(int index)
    {
        if (index == hoverRow) return;
        int before = hoverRow;
        hoverRow = index;
        if (before >= 0 && before < rows.Items.Count) rows.Invalidate(rows.GetItemRectangle(before));
        if (index >= 0) rows.Invalidate(rows.GetItemRectangle(index));
    }

    private void DrawStatus(object sender, PaintEventArgs e)
    {
        bool active = player.Active != null || SystemVisible;
        var bounds = new Rectangle(U(17), (footer.Height - U(42)) / 2, U(42), U(42));
        Surface.Fill(e.Graphics, bounds, U(13), active ? Color.FromArgb(218,244,237) : Color.FromArgb(235,241,244), Color.Transparent);
        Surface.Symbol(e.Graphics, "screen", active ? Accent : Muted, bounds.X + U(10), bounds.Y + U(10), scale * 1.35f);
    }

    private void LayoutPreview()
    {
        int w = ClientSize.Width, h = ClientSize.Height;
        bool narrow = w < U(812);
        int pad = U(narrow ? 10 : 18), gap = U(narrow ? 10 : 16);
        int list = narrow ? w - 2 * pad : Math.Min(U(368), Math.Max(U(292), (int)(w * .31)));
        int rowHeight = U(narrow ? 64 : 85);
        if (rows.ItemHeight != rowHeight) rows.ItemHeight = rowHeight;
        int footerHeight = U(narrow ? 66 : 82);
        footer.SetBounds(pad, h - pad - footerHeight, w - 2 * pad, footerHeight);
        int bottom = footer.Top - gap;
        int count = h >= U(800) ? 3 : h >= U(644) ? 2 : 1;
        int y = U(61);
        libraryCard.SetBounds(pad, y, list, narrow ? U(62) + count * rowHeight : bottom - y);
        title.SetBounds(U(17), U(narrow ? 9 : 14), U(126), U(33));
        summary.SetBounds(U(18), U(44), list - U(34), U(26));
        summary.Visible = !narrow;
        int btnWidth = narrow ? U(108) : (list - U(44)) / 2;
        int btnY = narrow ? U(9) : libraryCard.Height - U(58);
        discover.SetBounds(list - U(16) - btnWidth, btnY, btnWidth, U(narrow ? 34 : 40));
        import.SetBounds(discover.Left - U(10) - btnWidth, btnY, btnWidth, discover.Height);
        rows.SetBounds(U(10), U(narrow ? 52 : 79), list - U(20),
            narrow ? count * rowHeight : btnY - U(88));
        if (rows.SelectedIndex >= 0)
        {
            int visible = Math.Max(1, rows.Height / rowHeight);
            if (rows.SelectedIndex < rows.TopIndex) rows.TopIndex = rows.SelectedIndex;
            if (rows.SelectedIndex >= rows.TopIndex + visible) rows.TopIndex = rows.SelectedIndex - visible + 1;
        }
        int left = narrow ? pad : libraryCard.Right + gap;
        int top = narrow ? libraryCard.Bottom + gap : y;
        preview.SetBounds(left, top, w - pad - left, bottom - top);
        int width = preview.Width, height = preview.Height;
        int margin = U(narrow ? 10 : 14);
        int available = height - U(narrow ? 114 : 144) - margin;
        int photoHeight = Math.Max(1,Math.Min(available,(width - margin*2)*9/16));
        int photoWidth = Math.Min(width - margin*2, photoHeight * 16/9);
        picture.SetBounds((width - photoWidth) / 2, margin + (available-photoHeight)/2, photoWidth, photoHeight);
        placeholder.SetBounds(margin, margin, width - 2 * margin, available);
        int headerTop = height - U(narrow ? 112 : 135);
        source.SetBounds(width - U(162), headerTop, U(146), U(34));
        name.SetBounds(U(18), headerTop, source.Left - U(20), U(34));
        metadata.SetBounds(U(18), headerTop + U(33), width - U(36), U(23));
        apply.SetBounds(width - U(159), height - U(narrow ? 49 : 60), U(141), U(narrow ? 38 : 42));
        play.SetBounds(apply.Left - U(125), apply.Top, U(114), apply.Height);
        more.SetBounds(U(18), apply.Top, U(44), apply.Height);
        stop.SetBounds(footer.Width - U(161), narrow ? U(13) : U(9), U(144), U(39));
        reminder.SetBounds(stop.Left - U(6), U(50), U(156), U(21));
        reminder.Visible = !narrow;
        now.SetBounds(U(72), narrow ? U(6) : U(11), stop.Left - U(82), U(29));
        details.SetBounds(U(72), now.Bottom, now.Width, U(23));
        rows.Invalidate();
    }

    private static string Quality(Wallpaper item)
    {
        Size r = item.Resolution;
        if (item.Cover == null) return "文件不可用";
        if (r.Width == 3840 && r.Height == 2160) return "4K";
        if (r.Width > 3840 && r.Height >= 2160) return "4K+";
        return r.Height + "p" + (r.Height < 1080 && !item.IsImage ? " · 低清" : "");
    }

    private void DrawWallpaper(object sender, DrawItemEventArgs e)
    {
        if (e.Index < 0 || e.Index >= rows.Items.Count) return;
        Wallpaper item = (Wallpaper)rows.Items[e.Index];
        bool selected = (e.State & DrawItemState.Selected) != 0;
        Rectangle b = e.Bounds;
        var g = e.Graphics;
        g.FillRectangle(Brushes.White,b);
        bool compact = b.Height < U(75);
        var tile = Rectangle.Inflate(b, -U(1), -U(3));
        if (selected || e.Index == hoverRow)
            Surface.Fill(g, tile, U(12), selected ? Color.FromArgb(222,244,239) : Color.FromArgb(243,247,249),
                selected ? Color.FromArgb(162,217,205) : Color.Transparent);
        int imgHeight = U(compact ? 43 : 55);
        var thumb = new Rectangle(U(12), b.Top + (b.Height-imgHeight)/2, imgHeight*16/9,imgHeight);
        if (item.Cover != null) Surface.Photo(g, item.Cover, thumb, U(8));
        else Surface.Fill(g,thumb,U(8),Surface.Edge,Color.Transparent);
        string state = CurrentImage(item) ? "系统壁纸" : item == player.Active ? (item.IsImage ? "临时显示" : "已应用") :
            item == player.Loading ? "加载中" : item.IsImage ? "图片" : "视频";
        int start = thumb.Right + U(11);
        var line = new Rectangle(start, b.Top + (b.Height - U(46))/2, b.Width - start - U(11), U(23));
        Surface.Write(g,item.Name,rowTitle,selected ? Accent : Ink,line,StringAlignment.Near);
        line.Y += U(24);
        Surface.Write(g,state + "   ·   " + Quality(item),rows.Font,item == player.Active || CurrentImage(item) ? Accent : Muted,line,StringAlignment.Near);
        if (selected && (e.State & DrawItemState.Focus) != 0 && rows.Focused)
            Surface.Fill(g,tile,U(12),Color.Transparent,Accent);
    }

    private void Rebuild(Wallpaper choice)
    {
        refreshing = true;
        rows.BeginUpdate();
        rows.Items.Clear();
        foreach (Wallpaper item in items) rows.Items.Add(item);
        rows.SelectedItem = choice ?? items.FirstOrDefault();
        rows.EndUpdate();
        refreshing = false;
        int images = items.Count(i => i.IsImage);
        summary.Text = String.Format("{0} 张图片   ·   {1} 个视频", images, items.Count - images);
        SelectionChanged();
    }

    private void SelectionChanged()
    {
        StopPreview();
        var item = Selected;
        string provider = item == null ? "" : Discovery.PageName(item.Source);
        source.Visible = provider.Length > 0;
        source.Text = provider;
        tips.SetToolTip(source, item == null ? "" : item.Source);
        name.Text = item == null ? "本地壁纸库为空" : item.Name;
        tips.SetToolTip(name, item == null ? "" : item.Path);
        picture.Visible = item != null && item.Cover != null;
        placeholder.Visible = !picture.Visible;
        placeholder.Text = item == null ? "导入本地文件，或从在线壁纸中选择" : "文件无法读取，请重新导入";
        metadata.Text = item == null ? "支持图片和视频" : item.Cover == null ? item.Path :
            String.Format("{0} × {1}    ·    {2}    ·    {3}", item.Resolution.Width, item.Resolution.Height,
                item.IsImage ? "图片" : "视频   " + item.Duration.ToString("0.#") + " 秒", Quality(item));
        RefreshState();
    }

    private void UpdateSelection()
    {
        if (marked != player.Active || pending != player.Loading)
        {
            marked = player.Active;
            pending = player.Loading;
            rows.Invalidate();
        }
        var item = Selected;
        bool available = item != null && item.Cover != null && File.Exists(item.Path);
        bool loading = player.Loading != null;
        bool image = item != null && item.IsImage;
        bool wait = busy || SettingImage;
        apply.Enabled = !wait && (loading || !available || (image ? !CurrentImage(item) : item != player.Active));
        apply.Text = loading ? "取消应用" : item == null ? "导入壁纸" : !available ? "重新导入" :
            image ? (CurrentImage(item) ? "系统壁纸" : "设为系统壁纸") :
            item == player.Active ? "已应用" : "应用到主屏";
        more.Enabled = !wait && item != null && !loading;
        play.Visible = available;
        play.Enabled = !wait && !loading && !(image && (item == player.Active || CurrentImage(item)));
        if (clip == null)
        {
            play.Symbol = image ? "screen" : "play";
            play.Text = image ? (item == player.Active ? "临时显示中" : "临时显示") : "预览 3 秒";
        }
    }

    private void TogglePreview()
    {
        if (clip != null) { StopPreview(); return; }
        var item = Selected;
        if (item == null || item.IsImage) return;
        try
        {
            int units = Math.Max(40, Math.Min(80, (picture.Width + 15) / 16));
            previewResolution = new Size(units * 16, units * 9);
            clip = new VideoStream(MediaTools.LocalFile(item.Path), previewResolution, false, delegate {});
            elapsed.Restart();
            previewTimer.Start();
            play.Symbol = "stop";
            play.Text = "停止预览";
        }
        catch (Exception error) { StopPreview(); ShowMessage(error.Message); }
    }

    private void DrawPreview()
    {
        if (clip == null) return;
        try
        {
            if (frame == null && elapsed.Elapsed.TotalSeconds >= 12) throw new TimeoutException("预览超时。");
            if (frame != null && elapsed.Elapsed.TotalSeconds >= 3) { StopPreview(); return; }
            byte[] data = clip.NextFrame();
            if (data == null) return;
            if (frame == null)
            {
                frame = new Bitmap(previewResolution.Width, previewResolution.Height, PixelFormat.Format32bppRgb);
                elapsed.Restart();
            }
            var bits = frame.LockBits(new Rectangle(Point.Empty, frame.Size), ImageLockMode.WriteOnly, frame.PixelFormat);
            try { Marshal.Copy(data, 0, bits.Scan0, data.Length); }
            finally { frame.UnlockBits(bits); }
            if (picture.Image != frame) picture.Image = frame;
            else picture.Invalidate();
        }
        catch (Exception error) { StopPreview(); ShowMessage(error.Message); }
    }

    private void StopPreview()
    {
        previewTimer.Stop();
        if (clip != null) clip.Dispose();
        clip = null;
        picture.Image = Selected == null ? null : Selected.Cover;
        if (frame != null) frame.Dispose();
        frame = null;
        bool image = Selected != null && Selected.IsImage;
        play.Symbol = image ? "screen" : "play";
        play.Text = image ? "临时显示" : "预览 3 秒";
    }

    private void DisposePreview()
    {
        rowTitle.Dispose();
        previewTimer.Dispose();
        options.Dispose();
        picture.Image = null;
    }
}
