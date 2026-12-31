using System;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;

internal sealed partial class Controller
{
    private readonly SystemWallpaper windows = new SystemWallpaper(Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Yinglan", "Desktop"));
    private WallpaperRecord pinned;
    private CancellationTokenSource setting;
    private bool SettingImage { get { return setting != null; } }
    private bool SystemVisible { get { return !UsingLayer && pinned != null; } }

    private bool CurrentImage(Wallpaper item)
    {
        return SystemVisible && item != null && item.IsImage &&
            String.Equals(pinned.Source, item.Path, StringComparison.OrdinalIgnoreCase);
    }

    private void ReadSystemWallpaper()
    {
        if (!windows.HasStorage || SettingImage || exiting) return;
        try
        {
            using (var desktop = new WindowsDesktop())
                pinned = windows.Read(desktop.Primary, desktop.CurrentPath());
        }
        catch (Exception error) { pinned = null; ShowMessage("无法读取系统壁纸。" + error.Message); }
        rows.Invalidate();
        RefreshState();
    }

    private bool ConfirmSlideshow(bool restore)
    {
        string message = restore ?
            "恢复 Windows 原来的壁纸轮播、切换间隔和随机顺序？轮播设置由所有显示器共用。" :
            "Windows 正在轮播壁纸。把主屏设为固定图片可能暂停其他屏幕的轮播。是否继续？\n\n" +
            "选择“否”后可用“临时显示”保留当前轮播。";
        return MessageBox.Show(this, message, "映岚 · 系统壁纸", MessageBoxButtons.YesNo,
            MessageBoxIcon.Information, MessageBoxDefaultButton.Button2) == DialogResult.Yes;
    }

    private async Task SetSystemImage(Wallpaper item)
    {
        if (SettingImage || busy || !item.IsImage || player.Loading != null) return;
        StopPreview();
        try
        {
            DesktopState current;
            System.Drawing.Rectangle bounds;
            using (var desktop = new WindowsDesktop())
            {
                bounds = desktop.Bounds;
                current = desktop.Capture();
            }
            if (current.Span && Screen.AllScreens.Length > 1)
                throw new InvalidOperationException("系统正在跨屏显示壁纸。为保留副屏，请使用“临时显示”。");
            var previous = windows.Read(current.Monitor, current.Image);
            if (current.HasSlides && !ConfirmSlideshow(false)) return;
            if (!current.HasSlides && previous == null && String.IsNullOrEmpty(current.Image))
                throw new InvalidOperationException("当前系统背景没有可恢复的图片，请使用“临时显示”。");

            setting = CancellationTokenSource.CreateLinkedTokenSource(closing.Token);
            var cancel = setting.Token;
            RefreshState();
            var original = previous == null ? current : previous.Previous;
            string copy = await Task.Run(() => windows.Prepare(item, bounds.Size, original, cancel), cancel);
            cancel.ThrowIfCancellationRequested();
            using (var desktop = new WindowsDesktop())
            {
                if (desktop.Primary != current.Monitor || desktop.Bounds != bounds ||
                    !String.Equals(desktop.CurrentPath(), current.Image, StringComparison.OrdinalIgnoreCase))
                    throw new InvalidOperationException("屏幕或桌面背景已变化，请重新应用。");
                desktop.SetImage(copy);
                pinned = windows.Read(desktop.Primary, desktop.CurrentPath());
                if (pinned == null || !String.Equals(pinned.Source, item.Path, StringComparison.OrdinalIgnoreCase))
                    throw new IOException("Windows 未确认此次更换，请检查系统背景设置。");
            }
            StopPlayback();
            rows.Invalidate();
            ShowMessage("已设为主屏系统壁纸，退出映岚后仍保留。");
        }
        catch (OperationCanceledException) { if (!exiting) ShowMessage("已取消设置。"); }
        catch (Exception error) { if (!exiting) ShowMessage("设置未完成。" + error.Message); }
        finally
        {
            if (setting != null) setting.Dispose();
            setting = null;
            if (!exiting) RefreshState();
        }
    }

    private void StopOrRestore()
    {
        if (SettingImage) return;
        if (UsingLayer)
        {
            StopPlayback();
            ReadSystemWallpaper();
            ShowMessage("已停止，桌面已恢复。");
            return;
        }
        if (pinned == null) return;
        try
        {
            using (var desktop = new WindowsDesktop())
            {
                var before = windows.Read(desktop.Primary, desktop.CurrentPath());
                if (before == null || before.Source != pinned.Source)
                    throw new InvalidOperationException("系统背景已变化，保留当前设置。");
                if (before.Previous.HasSlides && !ConfirmSlideshow(true)) return;
                desktop.Restore(before.Previous);
            }
            pinned = null;
            ShowMessage("已恢复原系统壁纸。");
        }
        catch (Exception error) { ShowMessage(error.Message); }
        finally { ReadSystemWallpaper(); }
    }
}
