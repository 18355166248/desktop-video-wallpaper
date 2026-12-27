using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;

internal static class Program
{
    [STAThread]
    private static void Main(string[] args)
    {
        bool first;
        using (var instance = new Mutex(true, @"Local\Skydive.DesktopVideo.Control", out first))
        {
            if (!first) return;
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            using (var panel = new Controller(args.Length > 0 ? args[0] : null))
            {
                try { Application.Run(panel); }
                finally { panel.StopPlayback(); }
            }
        }
    }
}

internal sealed class Controller : Form
{
    private static readonly Color Ink = Color.FromArgb(23, 43, 58), Muted = Color.FromArgb(80, 102, 117),
        Accent = Color.FromArgb(0, 111, 109), Paper = Color.FromArgb(242, 246, 248);
    private readonly Library library = new Library(AppDomain.CurrentDomain.BaseDirectory);
    private readonly List<Wallpaper> items = new List<Wallpaper>();
    private readonly Dictionary<Wallpaper, Button> buttons = new Dictionary<Wallpaper, Button>();
    private readonly CancellationTokenSource closing = new CancellationTokenSource();
    private readonly FlowLayoutPanel rows = new FlowLayoutPanel();
    private readonly ToolTip tips = new ToolTip();
    private readonly Label summary, now, details;
    private readonly Button import, stop;
    private readonly System.Windows.Forms.Timer timer = new System.Windows.Forms.Timer { Interval = 400 };
    private readonly Player player;
    private bool busy, exiting;
    private string message;
    private DateTime until;
    private float scale = 1;

    public Controller(string initialPath)
    {
        Text = "桌面壁纸";
        BackColor = Paper;
        Font = new Font("Microsoft YaHei UI", 10);
        AutoScaleMode = AutoScaleMode.None;
        using (Graphics g = CreateGraphics()) scale = g.DpiX / 96f;
        FormBorderStyle = FormBorderStyle.FixedSingle;
        MaximizeBox = false;
        StartPosition = FormStartPosition.Manual;
        var area = Screen.PrimaryScreen.WorkingArea;
        scale = Math.Min(scale, Math.Min(area.Width / 880f, area.Height / 450f));
        ClientSize = new Size(U(846), U(576));
        var title = Caption("本地壁纸库", 24, 15, 330, 36, 18, true, Ink);
        summary = Caption("正在读取壁纸…", 26, 55, 620, 24, 10, false, Muted);
        import = ActionButton("＋  本地导入", 676, 25, 144, true);
        import.Click += delegate { Browse(); };
        rows.Location = new Point(U(22), U(91));
        rows.Width = U(824);
        rows.WrapContents = false;
        rows.FlowDirection = FlowDirection.TopDown;
        rows.AutoScroll = true;
        var footer = new Panel { Name = "playback", Height = U(88), Dock = DockStyle.Bottom, BackColor = Color.White };
        stop = ActionButton("停止并恢复", 676, 23, 144, false);
        stop.Click += delegate { StopPlayback(); ShowMessage("已停止，桌面已恢复。"); };
        now = Caption("", 25, 13, 640, 31, 12, true, Ink);
        details = Caption("", 26, 47, 640, 26, 9.5f, false, Muted);
        footer.Controls.AddRange(new Control[] { now, details, stop });
        Controls.AddRange(new Control[] { title, summary, import, rows, footer });
        player = new Player(Notify);
        LayoutRows(true);
        RefreshState();
        timer.Tick += delegate { PaintNext(true); };
        Shown += async delegate {
            timer.Start();
            await LoadLibrary(initialPath);
        };
        FormClosing += delegate {
            exiting = true;
            timer.Stop();
            closing.Cancel();
            StopPlayback();
        };
        FormClosed += delegate {
            timer.Dispose();
            tips.Dispose();
            foreach (var item in items) if (item.Cover != null) item.Cover.Dispose();
        };
    }

    private int U(int n) { return (int)Math.Round(n * scale); }

    private Label Caption(string text, int x, int y, int width, int height, float points, bool bold, Color color)
    {
        var label = new Label {
            Text = text, UseMnemonic = false, AutoEllipsis = true, TextAlign = ContentAlignment.MiddleLeft,
            Font = new Font(Font.FontFamily, points * scale * 96f / 72f, bold ? FontStyle.Bold : FontStyle.Regular, GraphicsUnit.Pixel),
            ForeColor = color, BackColor = Color.Transparent
        };
        label.SetBounds(U(x), U(y), U(width), U(height));
        return label;
    }

    private Button ActionButton(string text, int x, int y, int width, bool filled)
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

    private void LayoutRows(bool center)
    {
        var area = Screen.PrimaryScreen.WorkingArea;
        int count = Math.Min(4, Math.Max(1, items.Count));
        rows.Height = Math.Min(U(134 * count), area.Height - U(260));
        ClientSize = new Size(U(846), rows.Bottom + U(99));
        if (center) Location = new Point(area.Left + (area.Width - Width)/2, area.Top + (area.Height - Height)/2);
        else if (Bottom > area.Bottom) Top = Math.Max(area.Top, area.Bottom - Height);
    }

    private void Rebuild(bool center)
    {
        rows.SuspendLayout();
        buttons.Clear();
        while (rows.Controls.Count != 0) rows.Controls[0].Dispose();
        int hd = items.Count(i => i.Resolution.Width >= 1920 && i.Resolution.Height >= 1080);
        int images = items.Count(i => i.IsImage);
        summary.Text = String.Format("{0} 张图片   ·   {1} 个视频   ·   {2} 项达到 1080p   ·   点击缩略图切换", images, items.Count - images, hd);
        foreach (Wallpaper item in items) BuildRow(item);
        if (items.Count == 0) rows.Controls.Add(Caption("导入图片或视频后，点击缩略图即可应用到主屏。", 0, 0, 720, 110, 11, false, Muted));
        LayoutRows(center);
        rows.ResumeLayout(true);
        RefreshState();
    }

    private void BuildRow(Wallpaper item)
    {
        var row = new Panel { Width = U(798), Height = U(124), BackColor = Color.White,
            Margin = new Padding(0,0,0,U(10)), Cursor = Cursors.Hand };
        var image = new PictureBox { Image = item.Cover, SizeMode = PictureBoxSizeMode.Zoom, BackColor = Paper };
        image.SetBounds(U(10), U(10), U(184), U(104));
        string type = item.IsImage ? "图片" : "视频    ·    " + item.Duration.ToString("0.#") + " 秒";
        string info = item.Cover == null ? "文件不可用" : String.Format("{0} × {1}     ·     {2}",
            item.Resolution.Width, item.Resolution.Height, type);
        var label = Caption(item.Name, 214, 15, 415, 33, 13, true, Ink);
        var metadata = Caption(info, 215, 50, 417, 26, 10.5f, false, Muted);
        var source = Caption(item.Source.Length == 0 ? "本地文件" : "哲风壁纸  ·  查看来源 ↗", 215, 81, 420, 26, 9.5f, false,
            item.Source.Length == 0 ? Muted : Accent);
        var apply = ActionButton("应用壁纸", 655, 24, 122, false);
        var remove = ActionButton("移出壁纸库", 655, 70, 122, false);
        remove.FlatAppearance.BorderSize = 0;
        remove.ForeColor = Muted;
        buttons.Add(item, apply);
        foreach (Control c in new Control[] { row, image, label, metadata, apply })
        {
            c.Click += delegate { SelectItem(item); };
            tips.SetToolTip(c, item.Path);
        }
        if (item.Source.StartsWith("https://haowallpaper.com/homeViewLook/", StringComparison.Ordinal))
        {
            tips.SetToolTip(source, item.Source);
            source.Click += delegate {
                try { System.Diagnostics.Process.Start(item.Source); }
                catch (Exception error) { ShowMessage(error.Message); }
            };
        }
        else { tips.SetToolTip(source, item.Path); source.Click += delegate { SelectItem(item); }; }
        remove.Click += delegate { Remove(item); };
        tips.SetToolTip(remove, "仅移除记录，保留本地文件");
        row.Controls.AddRange(new Control[] { image, label, metadata, source, apply, remove });
        rows.Controls.Add(row);
    }

    private async Task LoadLibrary(string initialPath)
    {
        busy = true;
        RefreshState();
        try
        {
            foreach (string[] fields in library.Entries())
            {
                try { items.Add(await ReadItem(fields[0], fields[1], fields[2])); }
                catch (OperationCanceledException) { return; }
                catch (Exception error)
                {
                    items.Add(new Wallpaper(fields[0], fields[1], fields[2], Size.Empty, 0, null));
                    ShowMessage(error.Message);
                }
                if (exiting) return;
            }
        }
        catch (Exception error) { ShowMessage(error.Message); }
        finally { busy = false; }
        if (exiting) return;
        Rebuild(true);
        if (!String.IsNullOrWhiteSpace(initialPath)) await ImportFiles(new[] { initialPath });
    }

    private Task<Wallpaper> ReadItem(string path, string title, string source)
    {
        return Task.Run(() => MediaTools.Inspect(path, title, source, closing.Token), closing.Token);
    }

    private async void Browse()
    {
        using (var dialog = new OpenFileDialog {
            Title = "导入图片或视频", InitialDirectory = Directory.Exists(library.Folder) ? library.Folder : "",
            Multiselect = true, RestoreDirectory = true,
            Filter = "图片和视频|" + MediaTools.Pictures + ";" + MediaTools.Videos +
                     "|静态图片|" + MediaTools.Pictures + "|视频|" + MediaTools.Videos
        })
        {
            if (dialog.ShowDialog(this) == DialogResult.OK) await ImportFiles(dialog.FileNames);
        }
    }

    internal async Task ImportFiles(string[] files)
    {
        busy = true;
        RefreshState();
        string failure = null;
        Wallpaper first = null;
        foreach (string file in files)
        {
            try
            {
                string path = MediaTools.LocalFile(file);
                var item = items.Find(i => String.Equals(i.Path, path, StringComparison.OrdinalIgnoreCase));
                if (item == null || item.Cover == null)
                {
                    var fresh = await ReadItem(path, item == null ? Path.GetFileNameWithoutExtension(path) : item.Name,
                        item == null ? "" : item.Source);
                    if (exiting) { fresh.Cover.Dispose(); return; }
                    var updated = items.Where(i => i != item).Concat(new[] { fresh }).ToList();
                    try { library.Save(updated); }
                    catch { fresh.Cover.Dispose(); throw; }
                    items.Remove(item);
                    items.Add(fresh);
                    item = fresh;
                }
                if (first == null) first = item;
            }
            catch (OperationCanceledException) { return; }
            catch (Exception error) { failure = error.Message; }
        }
        if (exiting) return;
        busy = false;
        Rebuild(false);
        if (first != null) SelectItem(first);
        if (failure != null) ShowMessage(failure);
    }

    private void Remove(Wallpaper item)
    {
        if (busy) return;
        try { library.Save(items.Where(i => i != item)); }
        catch (Exception error) { ShowMessage(error.Message); return; }
        if (item == player.Active || item == player.Loading) StopPlayback();
        items.Remove(item);
        Rebuild(false);
        if (item.Cover != null) item.Cover.Dispose();
        ShowMessage("已移出壁纸库，原文件保留在本地。");
    }

    private void SelectItem(Wallpaper item)
    {
        if (busy) return;
        if (item.Cover == null) { ShowMessage("请重新导入此文件。"); return; }
        until = DateTime.MinValue;
        try { player.Select(item); }
        catch (Exception error) { ShowMessage(error.Message); }
        RefreshState();
    }

    private void Notify()
    {
        if (exiting) return;
        try { BeginInvoke((Action)(() => PaintNext(false))); }
        catch (InvalidOperationException) { if (!exiting) throw; }
    }

    private void PaintNext(bool check)
    {
        if (exiting) return;
        var before = player.Active;
        try { player.Update(check); }
        catch (Exception error) { ShowMessage(error.Message); }
        if (check || before != player.Active) RefreshState();
    }

    private void ShowMessage(string text)
    {
        message = text;
        until = DateTime.UtcNow.AddSeconds(6);
        if (!exiting) RefreshState();
    }

    private void RefreshState()
    {
        import.Enabled = !busy;
        stop.Enabled = player.Active != null || player.Loading != null;
        now.Text = player.Loading != null ? "正在加载    " + player.Loading.Name :
            player.Active == null ? "未应用壁纸" : (player.Active.IsImage ? "正在显示    " : "正在播放    ") + player.Active.Name;
        string output = player.Active == null ? "仅用于主屏   ·   视频静音循环   ·   关闭窗口后恢复桌面" :
            player.Active.IsImage ? String.Format("主屏输出  {0} × {1}    ·    静态图片", player.Output.Width, player.Output.Height) :
            String.Format("主屏输出  {0} × {1}    ·    {2}    ·    静音循环", player.Output.Width, player.Output.Height,
                player.Rate > 0 ? player.Rate.ToString("0.0") + " 帧/秒" : "正在统计帧率");
        details.Text = busy ? "正在读取壁纸信息…" : DateTime.UtcNow < until ? message : output;
        foreach (var pair in buttons)
        {
            bool active = pair.Key == player.Active;
            var button = pair.Value;
            button.Text = active ? (pair.Key.IsImage ? "显示中" : "播放中") : pair.Key == player.Loading ? "加载中" : "应用壁纸";
            button.BackColor = active ? Accent : Color.White;
            button.ForeColor = active ? Color.White : Accent;
            button.FlatAppearance.BorderColor = active ? Accent : Color.FromArgb(197, 210, 216);
        }
    }

    public void StopPlayback()
    {
        player.Stop();
        if (!exiting && !IsDisposed) RefreshState();
    }
}
