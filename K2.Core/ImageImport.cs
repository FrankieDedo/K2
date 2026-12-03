using System;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Windows;
using System.Windows.Media.Imaging;

namespace K2.Core;

/// <summary>
/// Shared entry point for user-picked images. GDI+ (System.Drawing), used by most of the
/// icon/crop/upload pipeline, can't read WebP: a picked .webp is decoded once through WIC
/// (Windows' WebP codec) into a PNG in %LocalAppData%\K2\webp_cache, and that PNG's path is
/// what the rest of K2 sees. Animated WebP keeps only its first frame.
/// </summary>
public static class ImageImport
{
    /// <summary>OpenFileDialog filter for images; <paramref name="gif"/> adds animated GIFs.</summary>
    public static string DialogFilter(bool gif = false, string label = "Images")
    {
        string exts = "*.png;*.jpg;*.jpeg;*.bmp;*.webp" + (gif ? ";*.gif" : "");
        return $"{label} ({exts})|{exts}|All files|*.*";
    }

    /// <summary>The whole "choose a picture" step: file dialog + <see cref="Prepare"/>. Null when
    /// the user cancels or the file can't be decoded.</summary>
    public static string? Pick(Window? owner, string? title = null, bool gif = false, string label = "Images")
    {
        var dlg = new Microsoft.Win32.OpenFileDialog { Filter = DialogFilter(gif, label) };
        if (title is not null) dlg.Title = title;
        if ((owner is null ? dlg.ShowDialog() : dlg.ShowDialog(owner)) != true) return null;
        return Prepare(dlg.FileName, owner);
    }

    /// <summary>
    /// Returns a path every K2 image loader can read: the file itself, or for WebP a cached
    /// PNG conversion. Null when the WebP can't be decoded (an error box is shown).
    /// The converted PNG is NOT a throwaway: a key that uses the picture uncropped stores this
    /// very path, so webp_cache must never be pruned by age (one small file per distinct WebP).
    /// </summary>
    public static string? Prepare(string path, Window? owner = null)
    {
        if (!IsWebP(path)) return path;
        try
        {
            var fi = new FileInfo(path);
            string key = $"{fi.FullName}|{fi.Length}|{fi.LastWriteTimeUtc.Ticks}";
            string dir = Path.Combine(K2Paths.Root, "webp_cache");
            Directory.CreateDirectory(dir);
            string dest = Path.Combine(dir,
                Convert.ToHexString(SHA1.HashData(Encoding.UTF8.GetBytes(key))).ToLowerInvariant() + ".png");
            if (File.Exists(dest)) return dest;

            BitmapFrame frame;
            using (var fs = File.OpenRead(path))
            {
                var dec = BitmapDecoder.Create(fs, BitmapCreateOptions.None, BitmapCacheOption.OnLoad);
                frame = dec.Frames[0];
            }
            var enc = new PngBitmapEncoder();
            enc.Frames.Add(BitmapFrame.Create(frame));
            string tmp = dest + ".tmp";
            using (var outFs = File.Create(tmp)) enc.Save(outFs);
            File.Move(tmp, dest, overwrite: true);
            return dest;
        }
        catch (Exception ex)
        {
            string msg = Loc.Get("webp_decode_failed") + "\n\n" + ex.Message;
            if (owner is not null) MessageBox.Show(owner, msg, "K2", MessageBoxButton.OK, MessageBoxImage.Warning);
            else MessageBox.Show(msg, "K2", MessageBoxButton.OK, MessageBoxImage.Warning);
            return null;
        }
    }

    /// <summary>True for a WebP file, by extension or by its RIFF....WEBP header.</summary>
    public static bool IsWebP(string path)
    {
        if (path.EndsWith(".webp", StringComparison.OrdinalIgnoreCase)) return true;
        try
        {
            using var fs = File.OpenRead(path);
            Span<byte> h = stackalloc byte[12];
            if (fs.Read(h) < 12) return false;
            return h[0] == 'R' && h[1] == 'I' && h[2] == 'F' && h[3] == 'F'
                && h[8] == 'W' && h[9] == 'E' && h[10] == 'B' && h[11] == 'P';
        }
        catch { return false; }
    }
}
