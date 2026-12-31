using System;
using System.Collections.Generic;
using System.Drawing;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;

internal sealed partial class Gallery
{
    private readonly List<Candidate> videos = new List<Candidate>();
    private readonly ArtBox screen = new ArtBox { AccessibleName = "哲风视频画面", BackColor = Color.White };
    private readonly System.Windows.Forms.Timer playback = new System.Windows.Forms.Timer { Interval = 20 };
    private Sheet stage;
    private ActionControl back, videoPrevious, videoNext, toggle, official;
    private Label videoName, loading;
    private CancellationTokenSource requestClip;
    private PreviewFrames frames;
    private HaoClip sample;
    private string sourcePage;
    private int videoIndex = -1;
    private bool returnToReceiver;

    private bool IsHao { get { return feed.SelectedIndex == (int)Feed.HaoVideo; } }
    private bool Viewing { get { return sourcePage != null; } }

    private void SetupStage()
    {
        stage = new Sheet(U(16)) { Visible = false };
        screen.Radius = U(12);
        loading = Caption("", 0, 0, 0, 0, 11, false, Muted);
        loading.TextAlign = ContentAlignment.MiddleCenter;
        loading.BackColor = Paper;
        videoName = Caption("", 0, 0, 0, 0, 12, true, Ink);
        back = ActionButton("返回列表", 0, 0, 112, false);
        videoPrevious = ActionButton("上一条", 0, 0, 90, false);
        videoNext = ActionButton("下一条", 0, 0, 90, false);
        toggle = ActionButton("停止预览", 0, 0, 128, false);
        official = ActionButton("去官网下载并接收", 0, 0, 190, true);
        official.Symbol = "external";
        stage.Controls.AddRange(new Control[] { back, videoName, videoPrevious, videoNext, loading, screen });
        status.Parent.Controls.AddRange(new Control[] { toggle, official });
        Controls.Add(stage);
        official.Visible = toggle.Visible = false;
        back.Click += delegate { LeaveStage(); };
        videoPrevious.Click += async delegate { await PlayCard(videoIndex - 1); };
        videoNext.Click += async delegate { await PlayCard(videoIndex + 1); };
        toggle.Click += async delegate {
            if (sample == null) { await LoadClip(); return; }
            if (frames != null) StopFrames("预览已停止");
            else StartFrames();
        };
        official.Click += delegate {
            string url = sourcePage;
            LeaveStage();
            if (!receiver.Visible) ToggleReceiver();
            address.Text = url;
            StartReceiving(true);
        };
        playback.Tick += delegate { DrawClip(); };
        FormClosing += delegate { ReleaseClip(); };
        FormClosed += delegate { playback.Dispose(); };
        SizeChanged += delegate {
            if (WindowState != FormWindowState.Minimized || !Viewing) return;
            ReleaseClip();
            loading.Text = "预览已暂停，点击重新播放";
            Report("预览已暂停。");
            toggle.Enabled = true;
            toggle.Text = "重新播放";
        };
    }

    protected override bool ProcessCmdKey(ref Message message, Keys key)
    {
        if (!Viewing) return base.ProcessCmdKey(ref message, key);
        if (key == Keys.Escape) LeaveStage();
        else if (key == Keys.Left && videoPrevious.Enabled) videoPrevious.PerformClick();
        else if (key == Keys.Right && videoNext.Enabled) videoNext.PerformClick();
        else return base.ProcessCmdKey(ref message, key);
        return true;
    }

    private void ArrangeStage()
    {
        stage.SetBounds(U(18), online.Top, ClientSize.Width - U(36), online.Height);
        int width = stage.Width;
        back.SetBounds(U(14), U(10), U(112), U(37));
        videoNext.SetBounds(width - U(104), back.Top, U(90), back.Height);
        videoPrevious.SetBounds(videoNext.Left - U(100), back.Top, U(90), back.Height);
        videoName.SetBounds(U(146), back.Top, videoPrevious.Left - U(165), back.Height);
        int height = Math.Max(1, stage.Height - U(69));
        int w = Math.Min(width - U(28), height * 16 / 9), h = w * 9 / 16;
        screen.SetBounds((width - w) / 2, U(55) + (height - h) / 2, w, h);
        loading.Bounds = screen.Bounds;
        official.Location = new Point(save.Right - official.Width, save.Top);
        toggle.Location = new Point(official.Left - U(12) - toggle.Width, save.Top);
        if (Viewing) status.Width = toggle.Left - U(32);
    }

    private void RefreshStage()
    {
        clear.Visible = online.Visible && !IsHao;
        save.Visible = (online.Visible && !IsHao) || Importing;
        receive.Visible = !Viewing;
        hd.Visible = !Viewing && (receiver.Visible || !IsHao);
        official.Visible = toggle.Visible = Viewing;
        status.Width = (Viewing ? toggle.Left : clear.Left) - U(32);
        videoPrevious.Enabled = videoIndex > 0;
        videoNext.Enabled = videoIndex >= 0 && videoIndex + 1 < videos.Count;
    }

    internal void BrowseHao()
    {
        if (Importing) return;
        if (Viewing) LeaveStage();
        if (receiver.Visible) ToggleReceiver();
        if (IsHao) return;
        feed.SelectedIndex = (int)Feed.HaoVideo;
    }

    private void SetupVideoCard(Candidate item, Sheet panel, ArtBox image, Label title)
    {
        int index = videos.Count;
        videos.Add(item);
        image.PlayBadge = true;
        title.Width = U(214);
        title.Top = U(172);
        string state = known(item.Source) ? "已有本地记录" : "哲风壁纸 · 视频预览";
        var prompt = Caption(state, 9, 199, 204, 25, 9, false, Accent);
        var play = ActionButton("", 236, 177, 47, false);
        play.Symbol = "play";
        play.AccessibleName = "预览 " + item.Title;
        foreach (Control c in new Control[] { panel, image, title, prompt, play })
        {
            tips.SetToolTip(c, item.Title + "\n哲风壁纸  ·  点击预览");
            c.Click += async delegate { await PlayCard(index); };
        }
        panel.Controls.AddRange(new Control[] { image, title, prompt, play });
    }

    private Task PlayCard(int index)
    {
        if (index < 0 || index >= videos.Count) return Task.CompletedTask;
        var item = videos[index];
        return ShowClip(item.Source, item.Title, index);
    }

    private async Task ShowClip(string pageUrl, string title, int index)
    {
        if (Importing) return;
        if (!Viewing) returnToReceiver = receiver.Visible;
        videoIndex = index;
        generation++;
        sourcePage = pageUrl;
        online.Visible = receiver.Visible = false;
        stage.Visible = true;
        stage.BringToFront();
        back.Text = returnToReceiver ? "返回接收" : "返回列表";
        videoName.Text = title;
        tips.SetToolTip(videoName, pageUrl);
        RefreshActions();
        await LoadClip();
    }

    private async Task LoadClip()
    {
        ReleaseClip();
        string url = sourcePage;
        var request = new CancellationTokenSource();
        requestClip = request;
        var cancel = request.Token;
        toggle.Text = "加载中…";
        toggle.Enabled = false;
        loading.Text = "正在获取网站视频预览…";
        Report("哲风壁纸    ·    仅播放网站提供的预览片段");
        try
        {
            var data = await HaoVideos.Open(url, cancel);
            if (cancel.IsCancellationRequested || requestClip != request || IsDisposed)
            {
                data.Dispose();
                return;
            }
            sample = data;
            if (sample.Title.Length != 0) videoName.Text = sample.Title;
            tips.SetToolTip(videoName, videoName.Text + "\n" + url);
            StartFrames();
        }
        catch (Exception error)
        {
            if (cancel.IsCancellationRequested || IsDisposed) return;
            loading.Text = "无法预览    ·    " + error.GetBaseException().Message;
            toggle.Enabled = true;
            toggle.Text = "重试预览";
            Report("预览不可用，可返回列表或在官网查看。");
        }
        finally
        {
            if (requestClip == request) requestClip = null;
            request.Dispose();
        }
    }

    private void StartFrames()
    {
        toggle.Enabled = true;
        try
        {
            frames = new PreviewFrames(sample.FileName, new Size(960, 540));
            loading.Text = "正在解码…";
            toggle.Text = "停止预览";
            toggle.Symbol = "stop";
            playback.Start();
            Report(String.Format("哲风壁纸  ·  网站预览  {0} × {1}  ·  {2:0.#} 秒  ·  静音循环",
                sample.Resolution.Width, sample.Resolution.Height, sample.Duration));
        }
        catch (Exception error) { StopFrames(error.Message); }
    }

    private void DrawClip()
    {
        if (frames == null) return;
        try
        {
            var frame = frames.Next();
            if (frame == null) return;
            if (screen.Image == frame) { screen.Invalidate(); return; }
            screen.Image = frame;
            loading.Visible = false;
            screen.Visible = true;
        }
        catch (Exception error) { StopFrames(error.Message); }
    }

    private void StopFrames(string text)
    {
        playback.Stop();
        screen.Visible = false;
        screen.Image = null;
        if (frames != null) frames.Dispose();
        frames = null;
        loading.Text = text;
        if (text.Length > 0) Report(text);
        loading.Visible = true;
        toggle.Text = "重新播放";
        toggle.Symbol = "play";
    }

    private void ReleaseClip()
    {
        if (requestClip != null) requestClip.Cancel();
        StopFrames("");
        if (sample != null) sample.Dispose();
        sample = null;
    }

    private void LeaveStage()
    {
        ReleaseClip();
        stage.Visible = false;
        sourcePage = null;
        videoIndex = -1;
        receiver.Visible = returnToReceiver;
        online.Visible = !returnToReceiver;
        RefreshActions();
        Report(returnToReceiver ? "可继续接收哲风官网下载的原片。" : "点击视频封面预览，使用左右方向键切换。");
    }
}
