using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;

internal sealed partial class Gallery : PanelForm
{
    private readonly Acquisition storage;
    private readonly Func<string,bool> known;
    private readonly Func<Wallpaper,bool> accept;
    private readonly Panel online = new Panel();
    private readonly ComboBox feed = new ComboBox(), query = new ComboBox();
    private readonly FlowLayoutPanel grid = new FlowLayoutPanel();
    private readonly CheckBox hd = new CheckBox();
    private readonly Label status, pageInfo;
    private readonly Button search, previous, next, save, clear;
    private readonly ToolTip tips = new ToolTip();
    private readonly List<Candidate> basket = new List<Candidate>();
    private readonly Dictionary<CheckBox,Candidate> cards = new Dictionary<CheckBox,Candidate>();
    private CancellationTokenSource listing, batch;
    private int page, generation;
    private bool more, pendingClose, syncing;
    private string term;
    private Feed selected;
    public bool Importing { get { return batch != null; } }

    public Gallery(Acquisition destination, Func<string,bool> registered, Func<Wallpaper,bool> add, Feed initial) : base(984, 744)
    {
        storage = destination;
        known = registered;
        accept = add;
        Text = Application.ProductName + " · 在线壁纸";
        var bottom = new Sheet(U(14));
        status = Caption("", 22, 8, 505, 58, 10, false, Ink);
        Place(hd, 556, 0, 142, 40);
        hd.Text = "仅收 1080p+";
        hd.Checked = true;
        hd.ForeColor = Ink;
        hd.Cursor = Cursors.Hand;
        tips.SetToolTip(hd, "以下载后实测的宽和高为准，要求至少 1920 × 1080");
        clear = ActionButton("清空选择", 673, 17, 105, false);
        clear.Click += delegate { basket.Clear(); RefreshActions(); };
        save = ActionButton("导入所选", 790, 17, 168, true);
        save.Click += async delegate {
            if (Importing) { batch.Cancel(); return; }
            await DownloadSelected();
        };
        bottom.Controls.AddRange(new Control[] { status, clear, save });
        online.SetBounds(0, U(69), U(984), U(600));
        Place(feed, 24, 4, 190, 34);
        feed.AccessibleName = "在线来源";
        feed.DropDownStyle = ComboBoxStyle.DropDownList;
        feed.Items.AddRange(new object[] { "Wallhaven  ·  图片", "NASA  ·  视频", "NASA  ·  图片", "哲风  ·  动态壁纸" });
        Place(query, 225, 4, 208, 34);
        query.MaxLength = 100;
        query.AccessibleName = "搜索关键词";
        tips.SetToolTip(query, "可选择中文主题或输入英文关键词，回车搜索");
        query.KeyDown += async delegate(object sender, KeyEventArgs e) {
            if (e.KeyCode != Keys.Enter || Importing) return;
            e.SuppressKeyPress = true;
            await Search(1, true);
        };
        search = ActionButton("搜索", 444, 0, 98, true);
        search.Click += async delegate { await Search(1, true); };
        previous = ActionButton("上一页", 706, 0, 82, false);
        next = ActionButton("下一页", 876, 0, 82, false);
        pageInfo = Caption("", 790, 0, 84, 40, 10, false, Muted);
        pageInfo.TextAlign = ContentAlignment.MiddleCenter;
        previous.Click += async delegate { await Search(page - 1, false); };
        next.Click += async delegate { await Search(page + 1, false); };
        grid.SetBounds(U(24), U(58), U(960), U(541));
        grid.AutoScroll = true;
        foreach (var field in new[] { feed, query })
        {
            var surround = new Sheet(U(10));
            surround.SetBounds(field.Left, 0, field.Width, U(40));
            field.FlatStyle = FlatStyle.Flat;
            field.ForeColor = Ink;
            field.BackColor = Color.White;
            field.SetBounds(U(9), U(6), surround.Width - U(18), field.Height);
            surround.Controls.Add(field);
            online.Controls.Add(surround);
        }
        online.Controls.AddRange(new Control[] { search, hd, previous, next, pageInfo, grid });
        Controls.AddRange(new Control[] { online, bottom });
        SetupReceiver();
        SetupStage();
        Action layout = delegate {
            if (WindowState == FormWindowState.Minimized) return;
            int width = ClientSize.Width;
            int height = ClientSize.Height;
            receive.SetBounds(width - U(306), U(11), U(154), U(38));
            online.SetBounds(U(7), U(69), width-U(14), height - U(153));
            int offset = width - U(984);
            next.Left = U(876) + offset;
            previous.Left = U(706) + offset;
            pageInfo.Left = U(790) + offset;
            grid.SetBounds(U(15), U(55), width - U(29), online.Height - U(55));
            bottom.SetBounds(U(12), height - U(79), width - U(24), U(67));
            save.Location = new Point(bottom.Width - U(184), U(13));
            clear.Location = new Point(save.Left - U(118), U(13));
            status.SetBounds(U(17), U(5), clear.Left - U(30), U(57));
            receiver.Left = (width - receiver.Width)/2;
            receiver.Top = U(65) + (online.Height - receiver.Height)/2;
            ArrangeStage();
        };
        SizeChanged += delegate { layout(); };
        layout();
        feed.SelectedIndexChanged += async delegate {
            bool wall = feed.SelectedIndex == 0;
            tips.SetToolTip(query, IsHao ? "输入中文标签，或粘贴哲风详情页链接后按回车" : "可选择中文主题或输入英文关键词，回车搜索");
            string[] choices = IsHao ? new[] { HaoVideos.Topic, "动态壁纸", "海浪", "自然风景", "赛博朋克", "星空", "动漫风景" } :
                wall ? new[] { "风景", "海洋", "雪山", "森林", "夜景", "赛博朋克", "动漫", "日落", "星空" } :
                new[] { feed.SelectedIndex == 1 ? "极光" : "星云", "月球", "地球", "地球延时", "银河", "火星", "太阳" };
            query.Items.Clear();
            query.Items.AddRange(choices);
            query.SelectedIndex = 0;
            await Search(1, true);
        };
        Shown += delegate { feed.SelectedIndex = (int)initial; };
        FormClosing += delegate(object sender, FormClosingEventArgs args) {
            if (listing != null) listing.Cancel();
            StopReceiving();
            if (!Importing) return;
            args.Cancel = true;
            pendingClose = true;
            batch.Cancel();
            Report("正在取消并清理临时文件…");
        };
        FormClosed += delegate { ClearCards(); tips.Dispose(); receiverTimer.Dispose(); };
    }

    private void Report(string text)
    {
        if (IsDisposed) return;
        status.Text = text;
        tips.SetToolTip(status, text);
    }

    private void RefreshActions()
    {
        if (IsDisposed) return;
        bool free = !Importing;
        search.Enabled = feed.Enabled = query.Enabled = hd.Enabled = receive.Enabled = free;
        previous.Enabled = free && page > 1;
        next.Enabled = free && more;
        pageInfo.Text = page == 0 ? "" : "第 " + page + " 页";
        clear.Enabled = free && basket.Count > 0;
        save.Text = !free ? "取消导入" : "导入所选  (" + basket.Count + ")";
        save.Enabled = !free || basket.Count > 0;
        syncing = true;
        foreach (var pair in cards)
        {
            var check = pair.Key;
            bool added = known(pair.Value.Source);
            check.Checked = basket.Any(c => c.Source == pair.Value.Source);
            check.Text = added ? "已入库" : check.Checked ? "已选" : "选择";
            check.Enabled = free && !added;
            ((Sheet)check.Parent).Tint = check.Checked ? Color.FromArgb(214, 242, 237) : Color.White;
        }
        syncing = false;
        RefreshReceiver();
        RefreshStage();
    }

    private void ClearCards()
    {
        videos.Clear();
        foreach (var photo in grid.Controls.Cast<Control>().SelectMany(p => p.Controls.OfType<PictureBox>()))
        {
            if (photo.Image != null) photo.Image.Dispose();
        }
        cards.Clear();
        while (grid.Controls.Count > 0) grid.Controls[0].Dispose();
        grid.AutoScrollPosition = Point.Empty;
    }

    private PictureBox Tile(Candidate item)
    {
        var panel = new Sheet(U(15)) { Width = U(296), Height = U(233), Margin = new Padding(0,0,U(12),U(14)),
            Cursor = Cursors.Hand };
        var image = new ArtBox { Radius = U(11), BackColor = Color.Transparent };
        image.SetBounds(U(5),U(5),U(286),U(161));
        var name = Caption(item.Title, 9, 171, 280, 28, 10, true, Ink);
        if (selected == Feed.HaoVideo)
        {
            SetupVideoCard(item, panel, image, name);
            grid.Controls.Add(panel);
            return image;
        }
        string detail = item.Video ? "视频  ·  NASA" : "图片  ·  NASA";
        if (!item.Dimensions.IsEmpty)
            detail = item.Dimensions.Width + " × " + item.Dimensions.Height + "   ·   " +
                (item.Bytes / 1048576.0).ToString("0.0") + " MiB";
        var link = Caption(detail + "  ↗", 10, 199, 207, 26, 9, false, Accent);
        tips.SetToolTip(link, item.Source);
        link.Click += delegate {
            if (Discovery.PageName(item.Source) == "") return;
            try { System.Diagnostics.Process.Start(item.Source); }
            catch (Exception error) { Report(error.Message); }
        };
        var choice = new CheckBox { ForeColor = Accent, Cursor = Cursors.Hand, BackColor = Color.Transparent };
        Place(choice, 211, 196, 83, 31);
        cards.Add(choice,item);
        choice.CheckedChanged += delegate {
            if (syncing) return;
            basket.RemoveAll(c => c.Source == item.Source);
            if (choice.Checked) basket.Add(item);
            RefreshActions();
        };
        foreach (var control in new Control[] { image, name, panel })
        {
            tips.SetToolTip(control, item.Title + "\n" + item.Source);
            control.Click += delegate { if (choice.Enabled) choice.Checked = !choice.Checked; };
        }
        panel.Controls.AddRange(new Control[] { image, name, link, choice });
        grid.Controls.Add(panel);
        return image;
    }

    private static async Task<bool> ShowPreview(Candidate item, PictureBox box, SemaphoreSlim slots, CancellationToken cancel)
    {
        await slots.WaitAsync(cancel);
        try
        {
            var bitmap = await CatalogWeb.Preview(item, cancel);
            if (box.IsDisposed || cancel.IsCancellationRequested) { bitmap.Dispose(); return false; }
            box.Image = bitmap;
            return true;
        }
        catch (OperationCanceledException) { throw; }
        catch (Exception)
        {
            if (!box.IsDisposed) box.BackColor = Color.LightGray;
            return false;
        }
        finally { slots.Release(); }
    }

    private async Task Search(int number, bool restart)
    {
        if (Importing || Viewing || number < 1) return;
        if (restart && IsHao && query.Text.Trim().StartsWith("https://", StringComparison.OrdinalIgnoreCase))
        {
            try { await ShowClip(HaoInbox.Page(query.Text), "哲风视频", -1); }
            catch (Exception error) { Report(error.Message); }
            return;
        }
        if (listing != null) listing.Cancel();
        var request = new CancellationTokenSource();
        listing = request;
        var cancel = request.Token;
        if (restart)
        {
            term = query.Text;
            selected = (Feed)feed.SelectedIndex;
        }
        ClearCards();
        more = false;
        page = 0;
        RefreshActions();
        int view = ++generation;
        Report("正在检索在线壁纸…");
        try
        {
            var result = await Discovery.Search(selected, term, number, cancel);
            cancel.ThrowIfCancellationRequested();
            page = number;
            more = result.HasNext;
            var thumbs = new List<Task<bool>>();
            using (var slots = new SemaphoreSlim(selected == Feed.HaoVideo ? 2 : 4))
            {
                grid.SuspendLayout();
                try
                {
                    foreach (var item in result.Items)
                        thumbs.Add(ShowPreview(item, Tile(item), slots, cancel));
                }
                finally { grid.ResumeLayout(true); }
                RefreshActions();
                if (online.Visible && !Importing) Report("已找到 " + thumbs.Count + " 项，正在加载缩略图…");
                var complete = await Task.WhenAll(thumbs);
                if (cancel.IsCancellationRequested || Importing || !online.Visible || view != generation) return;
                int missing = complete.Count(ok => !ok);
                string instruction = IsHao ? "点击封面播放视频，或粘贴哲风详情页链接搜索" : "点击图片多选，支持跨页选择";
                Report(complete.Length == 0 ? (IsHao ? "本页没有可预览的视频，可翻页或切换标签。" : "没有匹配结果，请换一个关键词。") :
                    "本页 " + complete.Length + " 项   ·   " + instruction +
                    (missing == 0 ? "" : "   ·   " + missing + " 张预览加载失败"));
            }
        }
        catch (Exception error)
        {
            if (!cancel.IsCancellationRequested && online.Visible && !Importing) Report("获取失败，请重试。" + error.GetBaseException().Message);
        }
        finally
        {
            if (listing == request) listing = null;
            request.Dispose();
        }
    }

    private async Task DownloadSelected()
    {
        generation++;
        var jobs = basket.ToArray();
        if (jobs.Length == 0 || Importing) return;
        var failures = new List<string>();
        int count = 0, skipped = 0;
        bool filter = hd.Checked;
        batch = new CancellationTokenSource();
        var token = batch.Token;
        RefreshActions();
        try
        {
            for (int index = 0; index < jobs.Length; index++)
            {
                Candidate job = jobs[index];
                string prefix = (index + 1) + " / " + jobs.Length + "    ";
                var progress = new Progress<string>(s => { if (Importing && !token.IsCancellationRequested) Report(prefix + s); });
                Report(prefix + "正在获取源文件…");
                try
                {
                    token.ThrowIfCancellationRequested();
                    if (known(job.Source)) skipped++;
                    else
                    {
                        var item = await Task.Run(() => storage.Fetch(job, filter, progress, token), token);
                        if (accept(item)) count++; else skipped++;
                    }
                    basket.Remove(job);
                }
                catch (OperationCanceledException) { break; }
                catch (Exception error) { failures.Add(job.Title + "  " + error.GetBaseException().Message); }
            }
            string result = (token.IsCancellationRequested ? "已取消。 " : "") + "已入库 " + count + " 项";
            if (skipped > 0) result += "，重复 " + skipped + " 项";
            if (failures.Count > 0) result += "，失败 " + failures.Count + " 项，保留选择可重试。\n" + String.Join("\n", failures);
            Report(result);
        }
        finally { FinishBatch(); }
    }

    private void FinishBatch()
    {
        batch.Dispose();
        batch = null;
        RefreshActions();
        if (pendingClose) Close();
    }
}
