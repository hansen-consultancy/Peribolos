using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;

namespace Peribolos;

/// <summary>The green dot: on its own for the tray, or on a program's icon for its contained windows.</summary>
static class Badges
{
    static readonly Color Green = Color.FromArgb(0x22, 0xC5, 0x5E);
    static Icon? dot;
    static readonly Dictionary<string, Icon> byExe = new(StringComparer.OrdinalIgnoreCase);

    public static Icon Dot()
    {
        if (dot is not null) return dot;
        using var bmp = DrawDot();
        return dot = Icon.FromHandle(bmp.GetHicon());
    }

    /// <summary>The program's own icon with a green dot in the corner, for its window and taskbar button.</summary>
    public static Icon ForExe(string? exe)
    {
        if (exe is null) return Dot();
        if (byExe.TryGetValue(exe, out var cached)) return cached;
        using var bmp = DrawForExe(exe);
        return byExe[exe] = Icon.FromHandle(bmp.GetHicon());
    }

    /// <summary>
    /// The same icon saved as .ico in Peribolos's host-only icons folder, for the shortcut and the
    /// pinned button's relaunch. No policy can grant that folder, so a contained app can't swap it.
    /// When the app isn't installed yet, a shared fallback icon is used so the app's own icon file is
    /// still created once it is installed.
    /// </summary>
    public static string EnsureIcon(AppDefinition app)
    {
        var exe = Program.ExePath(app);
        var path = Path.Combine(Program.Icons, (exe is null ? "_default" : app.Id) + ".ico");
        if (File.Exists(path)) return path;
        Directory.CreateDirectory(Program.Icons);
        using var bmp = exe is null ? DrawDot() : DrawForExe(exe);
        SavePngIco(bmp, path);
        return path;
    }

    static Bitmap DrawDot()
    {
        var bmp = new Bitmap(32, 32, PixelFormat.Format32bppArgb);
        using var g = Graphics.FromImage(bmp);
        g.SmoothingMode = SmoothingMode.AntiAlias;
        using var fill = new SolidBrush(Green);
        using var ring = new Pen(Color.White, 3);
        g.FillEllipse(fill, 2, 2, 28, 28);
        g.DrawEllipse(ring, 9, 9, 14, 14);
        return bmp;
    }

    static Bitmap DrawForExe(string exe)
    {
        Icon? extracted = null;
        try { extracted = Icon.ExtractAssociatedIcon(exe); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException or ExternalException) { }
        using (extracted)
        using (var src = extracted is not null ? extracted.ToBitmap() : DrawDot())
        {
            var big = new Bitmap(src, 32, 32);
            using var g = Graphics.FromImage(big);
            g.SmoothingMode = SmoothingMode.AntiAlias;
            using var fill = new SolidBrush(Green);
            using var ring = new Pen(Color.White, 2);
            g.FillEllipse(fill, 17, 17, 14, 14);
            g.DrawEllipse(ring, 17, 17, 14, 14);
            return big;
        }
    }

    /// <summary>Writes a 32-bit PNG-framed .ico so transparency and color depth are preserved.</summary>
    static void SavePngIco(Bitmap bmp, string path)
    {
        using var png = new MemoryStream();
        bmp.Save(png, ImageFormat.Png);
        var bytes = png.ToArray();
        using var fs = File.Create(path);
        using var w = new BinaryWriter(fs);
        w.Write((ushort)0);
        w.Write((ushort)1);
        w.Write((ushort)1);
        w.Write((byte)(bmp.Width % 256));
        w.Write((byte)(bmp.Height % 256));
        w.Write((byte)0);
        w.Write((byte)0);
        w.Write((ushort)1);
        w.Write((ushort)32);
        w.Write((uint)bytes.Length);
        w.Write((uint)22);
        w.Write(bytes);
    }
}
