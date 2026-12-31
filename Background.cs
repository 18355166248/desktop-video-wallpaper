using System;
using System.Threading;
using System.Windows.Forms;

internal sealed class InstanceChannel : IDisposable
{
    private readonly EventWaitHandle show;
    internal readonly bool Primary;

    internal InstanceChannel(string name)
    {
        show = new EventWaitHandle(false, EventResetMode.AutoReset, name, out Primary);
        if (!Primary) show.Set();
    }

    internal bool Requested() { return show.WaitOne(0); }
    public void Dispose() { show.Dispose(); }
}

internal sealed partial class Controller
{
    private readonly NotifyIcon tray = new NotifyIcon();
    internal readonly ContextMenuStrip TrayMenu = new ContextMenuStrip();
    private readonly ToolStripMenuItem trayStop = new ToolStripMenuItem("停止并恢复");
    private bool quitting, background;
    private bool UsingLayer { get { return player.Active != null || player.Loading != null; } }

    private void SetupBackground(InstanceChannel instance)
    {
        var open = TrayMenu.Items.Add("打开映岚", null, delegate { OpenManager(); });
        open.Name = "open";
        trayStop.Name = "stop";
        trayStop.Click += delegate { StopPlayback(); ShowMessage("已停止，桌面已恢复。"); };
        TrayMenu.Items.Add(trayStop);
        TrayMenu.Items.Add(new ToolStripSeparator());
        TrayMenu.Items.Add("停止并退出映岚", null, delegate { Quit(); }).Name = "quit";
        tray.Icon = Icon;
        tray.Text = "映岚 · 双击打开壁纸库";
        tray.ContextMenuStrip = TrayMenu;
        tray.MouseDoubleClick += delegate(object sender, MouseEventArgs e) {
            if (e.Button == MouseButtons.Left) OpenManager();
        };
        timer.Tick += delegate {
            if (exiting) return;
            if (instance.Requested()) OpenManager();
            PaintNext(true);
        };
        FormClosed += delegate {
            tray.Visible = false;
            tray.Dispose();
            TrayMenu.Dispose();
        };
    }

    private void OpenManager()
    {
        if (quitting || exiting || IsDisposed) return;
        background = false;
        if (WindowState == FormWindowState.Minimized) WindowState = FormWindowState.Normal;
        Show();
        Activate();
        RefreshState();
    }

    private void UpdateBackground()
    {
        bool running = UsingLayer;
        tray.Visible = running || background;
        trayStop.Enabled = running && !SettingImage;
        string hint = running ? "关闭窗口后转入托盘" :
            SystemVisible ? "退出后保留系统壁纸" : "视频关闭窗口后转入托盘";
        if (reminder.Text == hint) return;
        reminder.Text = hint;
        SetCloseHint(running ? "关闭窗口，保持壁纸运行" : "关闭窗口");
    }

    internal void Quit()
    {
        if (exiting) return;
        quitting = true;
        Close();
    }

    private void ClosingManager(object sender, FormClosingEventArgs e)
    {
        bool userClose = e.CloseReason == CloseReason.UserClosing;
        if (userClose && gallery != null && !gallery.IsDisposed && gallery.Importing)
        {
            e.Cancel = true;
            gallery.FormClosed += delegate { if (!IsDisposed) BeginInvoke((Action)Close); };
            gallery.Close();
            return;
        }
        if (e.Cancel) return;
        if (setting != null) setting.Cancel();
        if (userClose && !quitting && UsingLayer)
        {
            e.Cancel = true;
            StopPreview();
            if (gallery != null && !gallery.IsDisposed) gallery.Close();
            background = true;
            tray.Visible = true;
            Hide();
            return;
        }
        exiting = true;
        timer.Stop();
        closing.Cancel();
        StopPlayback();
    }
}
