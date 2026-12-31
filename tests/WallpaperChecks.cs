using System;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;

internal static class WallpaperChecks
{
    internal static async Task PrepareOnly(Wallpaper image)
    {
        var store = new SystemWallpaper(Path.Combine(Environment.CurrentDirectory, "Prepared"));
        DesktopState before;
        var bounds = Screen.PrimaryScreen.Bounds;
        using (var session = new WindowsDesktop())
        {
            Integration.Require(session.Bounds == bounds && !String.IsNullOrWhiteSpace(session.Primary),
                "primary monitor identification");
            before = session.Capture();
        }
        string file = await Task.Run(() => store.Prepare(image, bounds.Size, before, CancellationToken.None));
        using (var copy = new Bitmap(file))
        {
            var center = copy.GetPixel(copy.Width / 2, copy.Height / 2);
            Integration.Require(copy.Size == bounds.Size && center.B > 100 && center.R < 50, "primary image render");
        }
        var loaded = new SystemWallpaper(Path.GetDirectoryName(file)).Read(before.Monitor, file);
        Integration.Require(loaded != null && loaded.Source == image.Path && loaded.Previous.Image == before.Image &&
            loaded.Previous.Monitor == before.Monitor && loaded.Previous.HasSlides == before.HasSlides,
            "persistent restore record");
        Integration.Require(store.Read("different display", file) == null && store.Read(before.Monitor, image.Path) == null,
            "external wallpaper or secondary display matched");
        if (before.HasSlides)
        {
            var saved = loaded.Previous;
            Integration.Require(saved.Slides.SequenceEqual(before.Slides) && saved.Options == before.Options &&
                saved.Interval == before.Interval, "slideshow backup");
            var array = WindowsDesktop.OpenSlides(saved.Slides);
            try
            {
                uint count;
                array.GetCount(out count);
                Integration.Require(count == before.Slides.Length, "restore source list");
            }
            finally { Marshal.ReleaseComObject(array); }
        }
        using (var current = new WindowsDesktop())
        {
            var after = current.Capture();
            Integration.Require(before.Monitor == after.Monitor && (before.HasSlides ?
                after.HasSlides && before.Slides.SequenceEqual(after.Slides) : before.Image == after.Image),
                "preparation changed Windows background");
        }
        Console.WriteLine("PASS native monitor, PNG, restart record, slideshow={0}, no Windows wallpaper writes", before.HasSlides);
    }
}
