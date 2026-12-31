using System;
using System.Diagnostics;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;

internal sealed partial class Gallery
{
    private readonly Panel receiver = new Panel();
    private readonly TextBox downloadFolder = new TextBox(), address = new TextBox();
    private readonly CheckBox exported = new CheckBox();
    private readonly System.Windows.Forms.Timer receiverTimer = new System.Windows.Forms.Timer { Interval = 1600 };
    private Button receive, browseFolder, openSite, listen, pick;
    private ActionControl previewSite;
    private Label reception, latest;
    private HaoInbox inbox;

    private void SetupReceiver()
    {
        receive = ActionButton("哲风壁纸接收", 804, 14, 154, false);
        receive.Click += delegate { ToggleReceiver(); };
        receiver.SetBounds(U(24), U(80), U(934), U(563));
        receiver.BackColor = System.Drawing.Color.White;
        receiver.Visible = false;
        var title = Caption("接收哲风壁纸", 30, 18, 460, 35, 15, true, Ink);
        reception = Caption("接收已关闭", 634, 19, 270, 34, 11, true, Muted);
        reception.TextAlign = System.Drawing.ContentAlignment.MiddleRight;
        var hint = Caption("在网站选择喜欢的壁纸，按正常流程下载。保留默认文件名，保存完成后程序会校验并复制到本地库。",
            31, 60, 871, 41, 10, false, Muted);
        var path = Caption("浏览器下载文件夹", 31, 115, 560, 28, 10, true, Ink);
        Place(downloadFolder, 34, 154, 724, 30);
        downloadFolder.ReadOnly = true;
        downloadFolder.Text = HaoInbox.Downloads();
        browseFolder = ActionButton("选择文件夹", 774, 147, 128, false);
        browseFolder.Click += delegate {
            using (var dialog = new FolderBrowserDialog {
                Description = "选择哲风壁纸的保存目录", SelectedPath = downloadFolder.Text, ShowNewFolderButton = false })
                if (dialog.ShowDialog(this) == DialogResult.OK) downloadFolder.Text = dialog.SelectedPath;
        };
        var link = Caption("详情页网址（可选，仅关联下一个文件）", 31, 209, 820, 28, 10, true, Ink);
        Place(address, 34, 244, 709, 31);
        previewSite = ActionButton("视频预览", 758, 237, 144, true);
        previewSite.Symbol = "play";
        previewSite.Click += async delegate {
            if (String.IsNullOrWhiteSpace(address.Text)) { BrowseHao(); return; }
            try { await ShowClip(HaoInbox.Page(address.Text), "哲风视频", -1); }
            catch (Exception error) { Report(error.Message); }
        };
        var note = Caption("粘贴动态壁纸详情页后可直接预览。留空点击“视频预览”可浏览视频列表。",
            31, 276, 873, 39, 9.5f, false, Muted);
        Place(exported, 33, 324, 800, 30);
        exported.Text = "下一个文件来自网站编辑器，标注为「网站导出版」";
        openSite = ActionButton("打开网站并接收", 33, 382, 211, true);
        listen = ActionButton("仅开启接收", 258, 382, 174, false);
        pick = ActionButton("选择已下载文件", 447, 382, 187, false);
        var scope = Caption("仅接收启用后当前文件夹中新保存的「【哲风壁纸】」开头的图片和视频。返回在线列表或关闭窗口即停止接收。",
            31, 439, 872, 45, 9.5f, false, Muted);
        latest = Caption("", 31, 497, 872, 40, 10, true, Accent);
        openSite.Click += delegate { StartReceiving(true); };
        listen.Click += delegate {
            if (inbox == null) StartReceiving(false);
            else { StopReceiving(); Report("已停止接收。"); }
        };
        pick.Click += async delegate {
            using (var dialog = new OpenFileDialog {
                Title = "选择已从哲风壁纸下载的图片或视频", InitialDirectory = downloadFolder.Text,
                RestoreDirectory = true, Filter = "壁纸文件|" + MediaTools.Pictures + ";" + MediaTools.Videos })
                if (dialog.ShowDialog(this) == DialogResult.OK) await ReceiveFile(dialog.FileName);
        };
        receiver.Controls.AddRange(new Control[] { title, reception, hint, path, downloadFolder, browseFolder, link, address, previewSite,
            note, exported, openSite, listen, pick, scope, latest });
        Controls.AddRange(new Control[] { receive, receiver });
        receiverTimer.Tick += async delegate {
            if (Importing || Viewing || inbox == null) return;
            try
            {
                string ready = inbox.TakeReady();
                if (ready != null) await ReceiveFile(ready);
            }
            catch (Exception error) { StopReceiving(); Report(error.Message); }
        };
    }

    private void ToggleReceiver()
    {
        if (Importing) return;
        bool show = online.Visible;
        if (!show) StopReceiving();
        generation++;
        online.Visible = !show;
        receiver.Visible = show;
        hd.Parent = show ? (Control)this : online;
        hd.Location = show ? new System.Drawing.Point(U(454), U(10)) : new System.Drawing.Point(U(556), 0);
        hd.BringToFront();
        receive.Text = show ? "返回在线列表" : "哲风壁纸接收";
        RefreshActions();
        Report(show ? "接收前请确认浏览器下载位置。" : IsHao ? "点击视频封面预览，使用左右方向键切换。" : "勾选缩略图后点击「导入所选」。");
    }

    private void RefreshReceiver()
    {
        bool listening = inbox != null;
        bool free = !Importing;
        browseFolder.Enabled = free && !listening;
        previewSite.Enabled = address.Enabled = exported.Enabled = listen.Enabled = pick.Enabled = openSite.Enabled = free;
        listen.Text = listening ? "停止接收" : "仅开启接收";
        openSite.Text = listening ? "打开哲风壁纸" : "打开网站并接收";
        reception.Text = listening ? "正在接收新文件" : "接收已关闭";
        reception.ForeColor = listening ? Accent : Muted;
    }

    private void StopReceiving()
    {
        receiverTimer.Stop();
        inbox = null;
        RefreshReceiver();
    }

    private void StartReceiving(bool open)
    {
        try
        {
            string url = HaoInbox.Page(address.Text);
            if (inbox == null) inbox = new HaoInbox(downloadFolder.Text);
            receiverTimer.Start();
            RefreshReceiver();
            Report("等待下载完成，原文件会保留。");
            if (open) Process.Start(url);
        }
        catch (Exception error) { Report(error.Message); }
    }

    private async Task ReceiveFile(string file)
    {
        if (Importing) return;
        batch = new CancellationTokenSource();
        var cancel = batch.Token;
        RefreshActions();
        try
        {
            string source = HaoInbox.Page(address.Text);
            string name = Path.GetFileNameWithoutExtension(file);
            if (name.StartsWith(HaoInbox.Prefix, StringComparison.Ordinal)) name = name.Substring(HaoInbox.Prefix.Length);
            if (String.IsNullOrWhiteSpace(name)) name = "哲风壁纸";
            if (exported.Checked) name += " · 网站导出版";
            bool filter = hd.Checked;
            var progress = new Progress<string>(s => { if (Importing && !cancel.IsCancellationRequested) Report(s); });
            Report("正在接收 " + name);
            var data = await Task.Run(() => storage.Receive(file, name, source, filter, progress, cancel), cancel);
            bool added = accept(data);
            latest.Text = (added ? "已入库    " : "已在库中    ") + name + "    ·    " +
                data.Resolution.Width + " × " + data.Resolution.Height;
            address.Clear();
            exported.Checked = false;
            Report(inbox == null ? "文件已核验。" : "文件已核验，继续等待新下载。");
        }
        catch (OperationCanceledException) { Report("已取消本次导入。"); }
        catch (Exception error) { Report(error.GetBaseException().Message + "  可选择已下载文件重试。"); }
        finally { FinishBatch(); }
    }
}
