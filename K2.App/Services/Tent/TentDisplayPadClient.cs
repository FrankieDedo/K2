using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text.Json;
using K2.Core;

namespace K2.App.Services.Tent;

/// <summary>
/// Outermost <see cref="IDisplayPadClient"/> decorator: adds the phones connected through
/// the K2 Camping Tent app (<see cref="TentServer"/>) as VIRTUAL DisplayPads, next to the
/// physical ones served by the wrapped backend. Ids from <see cref="TentServer.FirstDeviceId"/>
/// up are virtual; everything below is passed through untouched.
///
/// <para>Because the phone is injected at this level, everything K2 does with a DisplayPad —
/// profiles, pages, live tiles, GIFs, the action wheel, dedicated profiles, the action engine —
/// works on it with no dedicated code: an "upload" becomes an image pushed to the phone and a
/// tap on the phone becomes a <see cref="KeyEvent"/>.</para>
/// </summary>
internal sealed class TentDisplayPadClient : IDisplayPadClient
{
    /// <summary>Key images are sent at twice the hardware's 102 px: a phone screen is far denser.</summary>
    private const int PhoneIconSize = 204;

    // Same key-matrix codes the hardware reports (see DisplayPadNativeClient.MatrixByIndex).
    private static readonly int[] MatrixByIndex =
        { 0x08, 0x11, 0x1A, 0x23, 0x2C, 0x35, 0x3E, 0x47, 0x50, 0x59, 0x62, 0x7D };

    private static readonly JsonSerializerOptions JOpts = new()
    { PropertyNamingPolicy = JsonNamingPolicy.CamelCase };

    private static readonly ImageCodecInfo JpegCodec =
        ImageCodecInfo.GetImageEncoders().First(c => c.FormatID == ImageFormat.Jpeg.Guid);

    private readonly IDisplayPadClient _inner;
    private readonly Dictionary<int, int> _brightness = new();

    public TentDisplayPadClient(IDisplayPadClient inner)
    {
        _inner = inner;
        _inner.PlugEvent += (s, e) => PlugEvent?.Invoke(this, e);
        _inner.KeyEvent += (s, e) => KeyEvent?.Invoke(this, e);
        _inner.ProgressEvent += (s, e) => ProgressEvent?.Invoke(this, e);
        _inner.SatelliteLog += (s, msg) => SatelliteLog?.Invoke(this, msg);

        Server.Log += msg => SatelliteLog?.Invoke(this, msg);
        Server.DevicesChanged += () =>
            PlugEvent?.Invoke(this, JsonSerializer.SerializeToElement(new { arg0 = 0, arg1 = 0 }, JOpts));
        Server.KeyInput += (deviceId, index, pressed) =>
            KeyEvent?.Invoke(this, JsonSerializer.SerializeToElement(
                new { deviceId, keyMatrix = MatrixByIndex[index], pressed }, JOpts));
    }

    /// <summary>The wrapped backend (physical pads only).</summary>
    public IDisplayPadClient Inner => _inner;

    public TentServer Server { get; } = new();

    public static bool IsVirtual(int id) => id >= TentServer.FirstDeviceId;

    /// <summary>Default tab label of a virtual pad (the phone's name), null for a physical one.</summary>
    public static string? VirtualName(int id) => IsVirtual(id) ? TentPhoneStore.NameOf(id) : null;

    /// <summary>Starts/stops the LAN endpoint to match <see cref="AppSettings.TentEnabled"/>.</summary>
    public void ApplyEnabled()
    {
        if (AppSettings.TentEnabled) Server.Start();
        else Server.Stop();
    }

    public event EventHandler<JsonElement>? PlugEvent;
    public event EventHandler<JsonElement>? KeyEvent;
    public event EventHandler<JsonElement>? ProgressEvent;
    public event EventHandler<string>? SatelliteLog;

    public bool IsConnected => _inner.IsConnected;

    public bool Connect(int timeoutMs = 8000)
    {
        bool ok = _inner.Connect(timeoutMs);
        ApplyEnabled();
        return ok;
    }

    public void Disconnect() { Server.Stop(); _inner.Disconnect(); }
    public JsonElement? Open() => _inner.Open();
    public JsonElement? Close() => _inner.Close();
    public int SdkVersion() => _inner.SdkVersion();
    public bool Ping() => _inner.Ping();

    public List<int> DeviceIds()
    {
        var ids = _inner.DeviceIds();
        ids.AddRange(Server.DeviceIds());
        return ids;
    }

    public bool IsPlugged(int id) => IsVirtual(id) ? Server.IsOnline(id) : _inner.IsPlugged(id);
    public string FirmwareVersion(int id) => IsVirtual(id) ? "K2 Camping Tent" : _inner.FirmwareVersion(id);

    public int GetBrightness(int id)
    {
        if (!IsVirtual(id)) return _inner.GetBrightness(id);
        lock (_brightness) return _brightness.TryGetValue(id, out int b) ? b : -1;
    }

    public bool SetBrightness(int id, int level)
    {
        if (!IsVirtual(id)) return _inner.SetBrightness(id, level);
        if (!Server.SendJson(id, new { t = "brightness", pad = id, v = level })) return false;
        lock (_brightness) _brightness[id] = level;
        return true;
    }

    public bool SwitchProfile(int id, int profile) => IsVirtual(id) || _inner.SwitchProfile(id, profile);
    public bool APEnable(int id, bool enable) => IsVirtual(id) || _inner.APEnable(id, enable);

    public bool ResetPictures(int id) =>
        IsVirtual(id) ? Server.SendJson(id, new { t = "clear", pad = id }) : _inner.ResetPictures(id);

    // ---------------------------------------------------------------- played by the phone
    //
    // What moves is drawn by the phone, not streamed to it: an animated GIF travels once as a
    // file and the phone loops it, and the action wheel's zoom is the phone's own animation.
    // K2 only says what to play and where.

    /// <summary>Largest GIF handed to a phone as a file; anything bigger is streamed as frames.</summary>
    private const long MaxAnimBytes = 24 * 1024 * 1024;

    /// <summary>
    /// Plays an animated GIF on a phone key (<paramref name="btn"/> -1 = the whole panel) for as
    /// long as <paramref name="token"/> lives — the phone-side counterpart of the frame loops in
    /// <see cref="DpGifAnimator"/> / <see cref="DpFullscreenAnimator"/>, which call this first.
    /// False = not a phone, or not something the phone can play: the caller streams frames.
    /// </summary>
    public bool PlayOnPhone(int id, int btn, string path, System.Threading.CancellationToken token)
    {
        if (!IsVirtual(id)) return false;
        bool held = btn >= 0 && DpKeyHold.IsHeld(id, btn);
        if (!held && !TrySendAnim(id, btn, path)) return false;
        // The loop itself runs on the phone. All that is left here is to put the animation
        // back when the action wheel lets go of the key (it drew its own picture over it).
        while (!token.WaitHandle.WaitOne(150))
        {
            bool now = btn >= 0 && DpKeyHold.IsHeld(id, btn);
            if (held && !now) TrySendAnim(id, btn, path);
            held = now;
        }
        return true;
    }

    private bool TrySendAnim(int id, int btn, string path)
    {
        try
        {
            string real = path;
            float[]? crop = null;
            if (CroppedGifRef.IsCropRef(path))
            {
                if (CroppedGifRef.TryLoad(path) is not { } cref) return false;
                real = cref.Source;
                if (!cref.NoCrop) crop = new[] { cref.RectX, cref.RectY, cref.RectW, cref.RectH };
            }
            var file = new FileInfo(real);
            if (!file.Exists || file.Length > MaxAnimBytes || !DpGifAnimator.IsAnimatedGif(real)) return false;
            string animId = Convert.ToHexString(System.Security.Cryptography.SHA1.HashData(
                System.Text.Encoding.UTF8.GetBytes($"{real}|{file.LastWriteTimeUtc.Ticks}|{file.Length}")));
            return Server.SendAnim(id, btn, animId, () => File.ReadAllBytes(real), crop);
        }
        catch (Exception ex)
        {
            SatelliteLog?.Invoke(this, $"[Tent] animation dev={id} btn={btn} failed: {ex.Message}");
            return false;
        }
    }

    private static bool MayBeGif(string path) =>
        path.EndsWith(".gif", StringComparison.OrdinalIgnoreCase) || CroppedGifRef.IsCropRef(path);

    /// <summary>
    /// The action wheel opens (or closes) on a pad: on a phone the zoom of its keys out of the
    /// opening key is the phone's own animation, so K2 skips the in-between frames it would
    /// upload to hardware. False = a physical pad, nothing sent.
    /// </summary>
    public bool WheelFx(int id, int anchor, IEnumerable<int> keys, bool open) =>
        IsVirtual(id) && Server.SendJson(id, new { t = "wheel", pad = id, anchor, keys = keys.ToArray(), open });

    public bool UploadImage(int id, string path, int btn, int rotation = 0, bool pressed = false)
    {
        if (!IsVirtual(id)) return _inner.UploadImage(id, path, btn, rotation, pressed);
        if (btn is < 0 or > 11) return false;
        // The hardware's press-bounce is a re-upload of a shrunk icon; the phone animates the
        // press by itself, so that frame would only arrive late and fight the local animation.
        if (pressed) return Server.IsOnline(id);
        // A GIF put on a key outside the animator (a wheel item, a first frame): played, not flattened.
        if (MayBeGif(path) && TrySendAnim(id, btn, path)) return true;
        try { return Server.SendKeyImage(id, btn, EncodeFile(path)); }
        catch (Exception ex)
        {
            SatelliteLog?.Invoke(this, $"[Tent] upload dev={id} btn={btn} failed: {ex.Message}");
            return false;
        }
    }

    public bool UploadImageToProfile(int id, string path, int btn, int profile, int rotation = 0) =>
        IsVirtual(id) ? UploadImage(id, path, btn, rotation) : _inner.UploadImageToProfile(id, path, btn, profile, rotation);

    public bool TryUploadRawBgr(int id, byte[] bgr, int btn)
    {
        if (!IsVirtual(id)) return _inner.TryUploadRawBgr(id, bgr, btn);
        if (btn is < 0 or > 11 || bgr.Length != DpHidNative.IconBytes) return false;
        return Server.SendKeyImage(id, btn, EncodeBgr(bgr, DpHidNative.IconSize, DpHidNative.IconSize));
    }

    public bool SupportsRawPanel => _inner.SupportsRawPanel;

    public bool TryUploadRawPanel(int id, byte[] bgr)
    {
        if (!IsVirtual(id)) return _inner.TryUploadRawPanel(id, bgr);
        if (bgr.Length != DpHidNative.PanelBytes) return false;
        return Server.SendPanel(id, EncodeBgr(bgr, DpHidNative.PanelW, DpHidNative.PanelH));
    }

    public void Dispose()
    {
        Server.Dispose();
        _inner.Dispose();
    }

    // ---------------------------------------------------------------- encoding

    /// <summary>Image file → upright square PNG. The device-mount rotation is ignored on
    /// purpose: the phone lays the grid out for its own orientation.</summary>
    private static byte[] EncodeFile(string path)
    {
        byte[] fileBytes = File.ReadAllBytes(path);   // avoid GDI+ file locks
        using var ms = new MemoryStream(fileBytes);
        using var src = new Bitmap(ms);
        using var bmp = new Bitmap(PhoneIconSize, PhoneIconSize, PixelFormat.Format24bppRgb);
        using (var g = Graphics.FromImage(bmp))
        {
            g.InterpolationMode = InterpolationMode.HighQualityBicubic;
            g.PixelOffsetMode = PixelOffsetMode.HighQuality;
            g.Clear(Color.Black);
            g.DrawImage(src, 0, 0, PhoneIconSize, PhoneIconSize);
        }
        using var output = new MemoryStream();
        bmp.Save(output, ImageFormat.Png);
        return output.ToArray();
    }

    /// <summary>Tightly packed 24bpp BGR buffer (animation fast path) → JPEG.</summary>
    private static byte[] EncodeBgr(byte[] bgr, int width, int height)
    {
        using var bmp = new Bitmap(width, height, PixelFormat.Format24bppRgb);
        var data = bmp.LockBits(new Rectangle(0, 0, width, height), ImageLockMode.WriteOnly,
                                PixelFormat.Format24bppRgb);
        try
        {
            int rowBytes = width * 3;
            for (int y = 0; y < height; y++)
                Marshal.Copy(bgr, y * rowBytes, data.Scan0 + y * data.Stride, rowBytes);
        }
        finally { bmp.UnlockBits(data); }

        using var output = new MemoryStream();
        using var parameters = new EncoderParameters(1);
        parameters.Param[0] = new EncoderParameter(Encoder.Quality, 88L);
        bmp.Save(output, JpegCodec, parameters);
        return output.ToArray();
    }
}
