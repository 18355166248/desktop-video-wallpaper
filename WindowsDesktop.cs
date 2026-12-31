using System;
using System.Drawing;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows.Forms;

internal sealed class DesktopState
{
    public string Monitor { get; set; }
    public string Image { get; set; }
    public string[] Slides { get; set; }
    public uint Options { get; set; }
    public uint Interval { get; set; }
    public bool Span { get; set; }
    public bool HasSlides { get { return Slides != null && Slides.Length > 0; } }
}

internal sealed class WindowsDesktop : IDisposable
{
    private readonly IDesktopWallpaper desktop;
    internal readonly string Primary;
    internal readonly Rectangle Bounds;

    internal WindowsDesktop()
    {
        var cls = Type.GetTypeFromCLSID(new Guid("C2CF3110-460E-4FC1-B9D0-8A1C0C9CC4BD"));
        desktop = (IDesktopWallpaper)Activator.CreateInstance(cls);
        try
        {
            Bounds = Screen.PrimaryScreen.Bounds;
            uint count;
            desktop.GetMonitorDevicePathCount(out count);
            for (uint i = 0; i < count; i++)
            {
                string id;
                Rect rect;
                desktop.GetMonitorDevicePathAt(i, out id);
                if (desktop.GetMonitorRECT(id, out rect) != 0) continue;
                if (Rectangle.FromLTRB(rect.Left, rect.Top, rect.Right, rect.Bottom) != Bounds) continue;
                if (Primary != null) throw new InvalidOperationException("无法区分镜像屏幕，请使用临时显示。");
                Primary = id;
            }
            if (String.IsNullOrEmpty(Primary)) throw new InvalidOperationException("无法确定主屏，未更改系统壁纸。");
        }
        catch { Dispose(); throw; }
    }

    internal string CurrentPath()
    {
        string file;
        desktop.GetWallpaper(Primary, out file);
        return file ?? "";
    }

    internal DesktopState Capture()
    {
        int position, status;
        desktop.GetPosition(out position);
        desktop.GetStatus(out status);
        var snapshot = new DesktopState { Monitor = Primary, Image = CurrentPath(), Span = position == 5 };
        if ((status & 3) != 3) return snapshot;
        uint flags, delay;
        desktop.GetSlideshowOptions(out flags, out delay);
        snapshot.Options = flags;
        snapshot.Interval = delay;
        IShellItemArray entries;
        desktop.GetSlideshow(out entries);
        if (entries == null) throw new InvalidOperationException("无法保存当前轮播设置，请使用临时显示。");
        try
        {
            uint count;
            entries.GetCount(out count);
            if (count == 0) throw new InvalidOperationException("未找到当前轮播来源，请使用临时显示。");
            snapshot.Slides = new string[count];
            for (uint i = 0; i < count; i++)
            {
                IShellItem item;
                entries.GetItemAt(i, out item);
                try { item.GetDisplayName(0x80058000, out snapshot.Slides[i]); }
                finally { Marshal.ReleaseComObject(item); }
            }
        }
        finally { Marshal.ReleaseComObject(entries); }
        return snapshot;
    }

    internal void SetImage(string file)
    {
        if (!File.Exists(file)) throw new FileNotFoundException("壁纸文件已移动或不可用。");
        desktop.SetWallpaper(Primary, file);
    }

    internal static IShellItemArray OpenSlides(string[] paths)
    {
        var ids = new IntPtr[paths.Length];
        try
        {
            for (int i = 0; i < paths.Length; i++)
                SHParseDisplayName(paths[i], IntPtr.Zero, out ids[i], 0, IntPtr.Zero);
            IShellItemArray array;
            SHCreateShellItemArrayFromIDLists((uint)ids.Length, ids, out array);
            return array;
        }
        finally
        {
            foreach (IntPtr id in ids) if (id != IntPtr.Zero) Marshal.FreeCoTaskMem(id);
        }
    }

    internal void Restore(DesktopState before)
    {
        if (Primary != before.Monitor) throw new InvalidOperationException("主屏已更换，未改动壁纸。");
        if (!before.HasSlides)
        {
            SetImage(before.Image);
            return;
        }
        var items = OpenSlides(before.Slides);
        try
        {
            desktop.SetSlideshow(items);
            desktop.SetSlideshowOptions(before.Options, before.Interval);
        }
        finally { Marshal.ReleaseComObject(items); }
    }

    public void Dispose() { Marshal.ReleaseComObject(desktop); }

    [StructLayout(LayoutKind.Sequential)]
    private struct Rect { public int Left, Top, Right, Bottom; }

    // COM 接口按 Windows SDK 的虚表顺序声明，保留未调用的方法槽位。
    [ComImport, Guid("B92B56A9-8B55-4E14-9A89-0199BBB6F93B"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IDesktopWallpaper
    {
        void SetWallpaper([MarshalAs(UnmanagedType.LPWStr)] string id, [MarshalAs(UnmanagedType.LPWStr)] string file);
        void GetWallpaper([MarshalAs(UnmanagedType.LPWStr)] string id, [MarshalAs(UnmanagedType.LPWStr)] out string file);
        void GetMonitorDevicePathAt(uint index, [MarshalAs(UnmanagedType.LPWStr)] out string id);
        void GetMonitorDevicePathCount(out uint count);
        [PreserveSig] int GetMonitorRECT([MarshalAs(UnmanagedType.LPWStr)] string id, out Rect rect);
        void SetBackgroundColor(uint color);
        void GetBackgroundColor(out uint color);
        void SetPosition(int position);
        void GetPosition(out int position);
        void SetSlideshow(IShellItemArray items);
        void GetSlideshow(out IShellItemArray items);
        void SetSlideshowOptions(uint options, uint milliseconds);
        void GetSlideshowOptions(out uint options, out uint milliseconds);
        void AdvanceSlideshow([MarshalAs(UnmanagedType.LPWStr)] string id, int direction);
        void GetStatus(out int state);
    }

    [ComImport, Guid("B63EA76D-1F85-456F-A19C-48159EFA858B"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    internal interface IShellItemArray
    {
        void BindToHandler();
        void GetPropertyStore();
        void GetPropertyDescriptionList();
        void GetAttributes();
        void GetCount(out uint count);
        void GetItemAt(uint index, out IShellItem item);
    }

    [ComImport, Guid("43826D1E-E718-42EE-BC55-A1E261C37BFE"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    internal interface IShellItem
    {
        void BindToHandler();
        void GetParent();
        void GetDisplayName(uint format, [MarshalAs(UnmanagedType.LPWStr)] out string name);
    }

    [DllImport("shell32.dll", CharSet = CharSet.Unicode, PreserveSig = false, ExactSpelling = true)]
    private static extern void SHParseDisplayName(string path, IntPtr context, out IntPtr id, uint flags, IntPtr attributes);
    [DllImport("shell32.dll", PreserveSig = false)]
    private static extern void SHCreateShellItemArrayFromIDLists(uint count, [In] IntPtr[] ids, out IShellItemArray items);
}
