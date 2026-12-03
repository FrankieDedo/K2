using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using K2.Core;

namespace K2.App.Services.Tent;

/// <summary>A phone that has been paired with this PC (K2 Camping Tent app).</summary>
internal sealed class TentPhone
{
    public string Id { get; set; } = "";
    public string Name { get; set; } = "";
    /// <summary>Shared secret (base64, 32 bytes) issued at pairing.</summary>
    public string Token { get; set; } = "";
    /// <summary>Id of the phone's FIRST virtual DisplayPad (>= <see cref="TentServer.FirstDeviceId"/>).
    /// It never goes away and doubles as the phone's own id (sessions, events).</summary>
    public int DeviceId { get; set; }
    /// <summary>Every virtual DisplayPad this phone carries. A pad can be moved to another phone
    /// or deleted, so the list may even be empty; <see cref="DeviceId"/> stays the phone's own id.</summary>
    public List<TentPad> Pads { get; set; } = new();
    /// <summary>False for a file written before pads could leave a phone: its <see cref="Pads"/>
    /// is then rebuilt from <see cref="DeviceId"/> once.</summary>
    public bool PadsMigrated { get; set; }
    /// <summary>Highest pad id ever issued on this phone, so a deleted pad's id (and the stale
    /// profiles stored under it) is never handed to a new one.</summary>
    public int LastPadId { get; set; }
    /// <summary>A tablet rather than a phone: only picks the artwork of its tile on the Home
    /// tab. Set from what the app detects, and the user can correct it in Settings.</summary>
    public bool Tablet { get; set; }
    /// <summary>What the app itself last reported. A new report only replaces
    /// <see cref="Tablet"/> when it differs from this, so the user's correction sticks.</summary>
    public bool? TabletReported { get; set; }
}

/// <summary>One virtual DisplayPad hosted by a phone: a K2 device id with its own profiles.</summary>
internal sealed class TentPad
{
    public int DeviceId { get; set; }
    /// <summary>"VirtualPad N": what K2 calls it, never the name of the phone carrying it.</summary>
    public string Name { get; set; } = "";
    /// <summary>The physical DisplayPad this one is a clone of (0 = not a clone). A physical pad
    /// has at most one clone per phone.</summary>
    public int CloneOf { get; set; }
}

/// <summary>Persisted list of paired phones: <c>%LocalAppData%\K2\K2.App\tent_phones.json</c>.</summary>
internal static class TentPhoneStore
{
    private static readonly object Gate = new();
    private static List<TentPhone>? _phones;

    private static string FilePath => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "K2", "K2.App", "tent_phones.json");

    private static List<TentPhone> Load()
    {
        if (_phones != null) return _phones;
        try
        {
            if (File.Exists(FilePath))
                _phones = JsonSerializer.Deserialize<List<TentPhone>>(File.ReadAllText(FilePath));
        }
        catch { /* corrupt file = no paired phones */ }
        _phones ??= new List<TentPhone>();
        // A file written before a phone could carry several pads: its one pad is the first.
        bool changed = false;
        foreach (var p in _phones)
        {
            if (!p.PadsMigrated)
            {
                if (p.Pads.Count == 0) p.Pads.Add(new TentPad { DeviceId = p.DeviceId, Name = p.Name });
                p.PadsMigrated = true;
                changed = true;
            }
            foreach (var pad in p.Pads)
                if (pad.DeviceId > p.LastPadId) { p.LastPadId = pad.DeviceId; changed = true; }
        }
        // Pads used to be named after their phone: they are all "VirtualPad N" now.
        foreach (var pad in _phones.SelectMany(p => p.Pads).ToList())
            if (!IsVirtualPadName(pad.Name)) { pad.Name = NextPadName(_phones); changed = true; }
        if (changed) Save();
        return _phones;
    }

    private static bool IsVirtualPadName(string name) =>
        name.StartsWith("VirtualPad ", StringComparison.Ordinal)
        && int.TryParse(name.AsSpan("VirtualPad ".Length), out int n) && n > 0;

    /// <summary>The first "VirtualPad N" no pad of any phone uses.</summary>
    private static string NextPadName(List<TentPhone> list)
    {
        var taken = list.SelectMany(p => p.Pads).Select(pad => pad.Name).ToHashSet();
        for (int n = 1; ; n++)
            if (!taken.Contains($"VirtualPad {n}")) return $"VirtualPad {n}";
    }

    private static int NextDeviceId(List<TentPhone> list)
    {
        int max = TentServer.FirstDeviceId - 1;
        foreach (var p in list)
        {
            max = Math.Max(max, Math.Max(p.DeviceId, p.LastPadId));
            foreach (var pad in p.Pads)
                if (pad.DeviceId > max) max = pad.DeviceId;
        }
        return max + 1;
    }

    /// <summary>The pads of the phone whose first pad is <paramref name="phoneDeviceId"/>.</summary>
    public static List<(int Id, string Name)> PadsOf(int phoneDeviceId)
    {
        lock (Gate)
            return Load().FirstOrDefault(p => p.DeviceId == phoneDeviceId)?.Pads
                       .Select(pad => (pad.DeviceId, pad.Name)).ToList() ?? new();
    }

    /// <summary>Adds a virtual DisplayPad ("VirtualPad N") to a phone and returns its new device
    /// id (0 = unknown phone). <paramref name="cloneOf"/> = the physical pad it is a copy of.</summary>
    public static int AddPad(int phoneDeviceId, int cloneOf = 0)
    {
        lock (Gate)
        {
            var list = Load();
            var phone = list.FirstOrDefault(p => p.DeviceId == phoneDeviceId);
            if (phone == null) return 0;
            int id = NextDeviceId(list);
            phone.Pads.Add(new TentPad { DeviceId = id, Name = NextPadName(list), CloneOf = cloneOf });
            phone.LastPadId = id;
            Save();
            return id;
        }
    }

    /// <summary>Deletes a virtual pad (any of them, the phone's first included). Its profiles
    /// stay in the store, but the id is never issued again.</summary>
    public static bool RemovePad(int padDeviceId)
    {
        lock (Gate)
        {
            foreach (var phone in Load())
                if (phone.Pads.RemoveAll(pad => pad.DeviceId == padDeviceId) > 0) { Save(); return true; }
            return false;
        }
    }

    /// <summary>The phone (by its own id) that carries pad <paramref name="padDeviceId"/>, 0 = none.</summary>
    public static int PhoneOfPad(int padDeviceId)
    {
        lock (Gate)
            return Load().FirstOrDefault(p => p.Pads.Any(pad => pad.DeviceId == padDeviceId))?.DeviceId ?? 0;
    }

    /// <summary>Moves a pad, with everything stored under its id, to another phone.</summary>
    public static bool MovePad(int padDeviceId, int toPhoneDeviceId)
    {
        lock (Gate)
        {
            var list = Load();
            var from = list.FirstOrDefault(p => p.Pads.Any(pad => pad.DeviceId == padDeviceId));
            var to = list.FirstOrDefault(p => p.DeviceId == toPhoneDeviceId);
            if (from == null || to == null || from == to) return false;
            var pad = from.Pads.First(x => x.DeviceId == padDeviceId);
            // A clone stays unique per phone: the target must not already hold a copy of the same pad.
            if (pad.CloneOf != 0 && to.Pads.Any(x => x.CloneOf == pad.CloneOf)) return false;
            from.Pads.Remove(pad);
            to.Pads.Add(pad);
            Save();
            return true;
        }
    }

    /// <summary>Phones (by own id) that already carry a clone of the physical pad <paramref name="sourcePadId"/>.</summary>
    public static HashSet<int> PhonesCloning(int sourcePadId)
    {
        lock (Gate)
            return Load().Where(p => p.Pads.Any(pad => pad.CloneOf == sourcePadId)).Select(p => p.DeviceId).ToHashSet();
    }

    /// <summary>Every clone of a physical pad: (pad id, phone's own id).</summary>
    public static List<(int PadId, int PhoneId)> ClonesOf(int sourcePadId)
    {
        lock (Gate)
            return Load().SelectMany(p => p.Pads.Where(pad => pad.CloneOf == sourcePadId)
                                                .Select(pad => (pad.DeviceId, p.DeviceId))).ToList();
    }

    private static void Save()
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(FilePath)!);
            File.WriteAllText(FilePath, JsonSerializer.Serialize(_phones));
        }
        catch { }
    }

    public static TentPhone? Find(string id)
    {
        lock (Gate) return Load().FirstOrDefault(p => p.Id == id);
    }

    public static string? NameOf(int deviceId)
    {
        lock (Gate)
            return Load().SelectMany(p => p.Pads).FirstOrDefault(pad => pad.DeviceId == deviceId)?.Name;
    }

    /// <summary>Name of the phone whose own id is <paramref name="phoneDeviceId"/>.</summary>
    public static string? PhoneName(int phoneDeviceId)
    {
        lock (Gate) return Load().FirstOrDefault(p => p.DeviceId == phoneDeviceId)?.Name;
    }

    /// <summary>True when the virtual DisplayPad <paramref name="deviceId"/> lives on a tablet.</summary>
    public static bool IsTablet(int deviceId)
    {
        lock (Gate)
            return Load().FirstOrDefault(p => p.Pads.Any(pad => pad.DeviceId == deviceId))?.Tablet == true;
    }

    /// <summary>What the app detected about its own device, at every hello.</summary>
    public static void ReportTablet(string id, bool tablet)
    {
        lock (Gate)
        {
            var phone = Load().FirstOrDefault(p => p.Id == id);
            if (phone == null || phone.TabletReported == tablet) return;
            phone.TabletReported = tablet;
            phone.Tablet = tablet;
            Save();
        }
    }

    /// <summary>The user's own choice (Settings), for the phone whose first pad is
    /// <paramref name="phoneDeviceId"/>.</summary>
    public static void SetTablet(int phoneDeviceId, bool tablet)
    {
        lock (Gate)
        {
            var phone = Load().FirstOrDefault(p => p.DeviceId == phoneDeviceId);
            if (phone == null || phone.Tablet == tablet) return;
            phone.Tablet = tablet;
            Save();
        }
    }

    public static int Count { get { lock (Gate) return Load().Count; } }

    /// <summary>Adds (or re-pairs) a phone, keeping its virtual device id when it already had one.</summary>
    public static TentPhone Upsert(string id, string name, string token)
    {
        lock (Gate)
        {
            var list = Load();
            var phone = list.FirstOrDefault(p => p.Id == id);
            if (phone == null)
            {
                int next = NextDeviceId(list);
                phone = new TentPhone { Id = id, DeviceId = next, PadsMigrated = true, LastPadId = next };
                phone.Pads.Add(new TentPad { DeviceId = next, Name = NextPadName(list) });
                list.Add(phone);
            }
            phone.Name = name;
            phone.Token = token;
            Save();
            return phone;
        }
    }

    public static void Clear()
    {
        lock (Gate) { Load().Clear(); Save(); }
    }
}

/// <summary>
/// LAN endpoint for the K2 Camping Tent phone app. A paired phone shows up in K2 as a
/// virtual DisplayPad (see <see cref="TentDisplayPadClient"/>): K2 pushes the key images
/// to it and it sends key presses back.
///
/// <para><b>Transport.</b> One TCP connection per phone, the same framing on every link
/// (Wi-Fi, USB tethering, later Bluetooth RFCOMM):
/// <c>[u32 BE length][u8 type][payload]</c>, length = 1 + payload. Types: 1 = UTF-8 JSON,
/// 2 = key image (<c>[u8 button][PNG/JPEG]</c>), 3 = whole-panel image (JPEG).</para>
///
/// <para><b>Discovery.</b> UDP <see cref="DiscoveryPort"/>: the phone broadcasts
/// <c>K2TENT?</c>, K2 answers with <c>{"k2tent":1,"name":…,"port":…}</c>.</para>
///
/// <para><b>Pairing.</b> A phone K2 doesn't know gets a 6-digit code shown on the PC; typing
/// it on the phone earns a random token, and later connections prove knowledge of it with an
/// HMAC over a per-connection nonce. The link itself is NOT encrypted — it is meant for a
/// trusted home network.</para>
/// </summary>
internal sealed class TentServer : IDisposable
{
    public const int DiscoveryPort = 34877;
    public const int TcpPort = 34878;
    public const int FirstDeviceId = 901;
    public const int Protocol = 1;

    // 4 = blob: [u16 BE header length][header JSON][data] — a file in either direction
    // (today: a DisplayPad profile carried on the phone, see MainWindow.Tent.cs).
    private const byte FrameJson = 1, FrameKeyImage = 2, FramePanel = 3, FrameBlob = 4;
    private const int MaxIncomingFrame = 64 * 1024;
    private const int MaxIncomingBlob = 32 * 1024 * 1024;

    /// <summary>A file sent by a phone showing the mini K2: (its device id, header, data).</summary>
    public event Action<int, JsonElement, byte[]>? BlobReceived;

    /// <summary>Sends a file to one phone.</summary>
    public bool SendBlob(int deviceId, object header, byte[] data)
    {
        var s = Get(deviceId);
        if (s == null) return false;
        s.Post(FrameBlob, BuildBlob(header, data));
        return true;
    }

    private static byte[] BuildBlob(object header, byte[] data)
    {
        byte[] head = JsonSerializer.SerializeToUtf8Bytes(header);
        var payload = new byte[2 + head.Length + data.Length];
        payload[0] = (byte)(head.Length >> 8); payload[1] = (byte)head.Length;
        Buffer.BlockCopy(head, 0, payload, 2, head.Length);
        Buffer.BlockCopy(data, 0, payload, 2 + head.Length, data.Length);
        return payload;
    }

    /// <summary>
    /// Makes the phone PLAY an animation (a GIF file) by itself on one key of a pad —
    /// <paramref name="button"/> -1 = across the whole panel — instead of receiving it frame by
    /// frame. The file travels once per connection (blob "anim", keyed by <paramref name="animId"/>);
    /// after that only the small "anim" command does. <paramref name="crop"/> is the source
    /// rectangle to show (x, y, w, h in the GIF's pixels), null = all of it. Whatever K2 sends
    /// to that key afterwards (a picture, a clear) replaces the animation.
    /// </summary>
    public bool SendAnim(int padId, int button, string animId, Func<byte[]> data, float[]? crop)
    {
        var s = Get(padId);
        if (s == null) return false;
        if (s.MarkAnimSent(animId)) s.Post(FrameBlob, BuildBlob(new { kind = "anim", id = animId }, data()));
        s.DropPending(padId, button);
        s.PostControl(JsonSerializer.SerializeToUtf8Bytes(new { t = "anim", pad = padId, btn = button, id = animId, crop }));
        return true;
    }

    /// <summary>The pad list of a phone changed (pad added / removed on the PC): tells the
    /// phone, if connected, and lets K2 add or drop the matching tabs.</summary>
    public void PadsChanged(int phoneDeviceId)
    {
        Session? s;
        lock (_gate) _sessions.TryGetValue(phoneDeviceId, out s);
        if (s == null) return;
        var pads = TentPhoneStore.PadsOf(phoneDeviceId);
        s.Pads = pads.Select(p => p.Id).ToArray();
        if (Array.IndexOf(s.Pads, s.Pad) < 0) s.Pad = s.Pads.FirstOrDefault();
        s.PostControl(JsonSerializer.SerializeToUtf8Bytes(new { t = "pads", pads = PadList(pads) }));
        DevicesChanged?.Invoke();
        ViewsChanged?.Invoke();
    }

    /// <summary>Tells every connected phone whether it may offer the Virtual Dial; a phone that was
    /// showing it is moved to its pad (or to the device list when it has none).</summary>
    public void DialAvailabilityChanged()
    {
        bool on = AppSettings.TentShowDial;
        Broadcast(null, JsonSerializer.SerializeToUtf8Bytes(new { t = "opts", dial = on }));
        if (on) return;
        foreach (var (id, _, view, _) in Phones())
            if (view == ViewDial) SetView(id, ViewPad);
    }

    private static object[] PadList(List<(int Id, string Name)> pads) =>
        pads.Select(p => (object)new { id = p.Id, name = p.Name }).ToArray();

    private readonly object _gate = new();
    private readonly Dictionary<int, Session> _sessions = new();
    private CancellationTokenSource? _cts;
    private TcpListener? _listener;
    private UdpClient? _udp;

    /// <summary>A virtual pad appeared or went away.</summary>
    public event Action? DevicesChanged;
    /// <summary>(deviceId, buttonIndex 0..11, pressed).</summary>
    public event Action<int, int, bool>? KeyInput;
    /// <summary>An unknown phone asked to pair: (phone name, code to show).</summary>
    public event Action<string, string>? PairingRequested;
    /// <summary>The pairing attempt is over (success, failure or disconnect).</summary>
    public event Action? PairingEnded;
    public event Action<string>? Log;

    // What a connected phone SHOWS is a view, not a different device: it is always a virtual
    // DisplayPad to K2 (tab, profiles, images keep flowing), and on top of that it can display
    // the virtual Display Dial instead, fed by MainWindow.Tent.cs. Either side can switch the
    // view at any time with a {"t":"view"} message — no reconnection.
    public const string ViewPad = "pad";
    public const string ViewDial = "dial";
    /// <summary>"Mini K2": a remote for the physical devices (brightness, effect, profile, key swap).</summary>
    public const string ViewRemote = "k2";

    private static bool IsView(string v) => v is ViewPad or ViewDial or ViewRemote;

    /// <summary>A command from a phone showing the mini K2 (the whole message, cloned).</summary>
    public event Action<int, JsonElement>? RemoteCommand;

    public bool HasView(string view) { lock (_gate) return _sessions.Values.Any(s => s.View == view); }

    public bool HasPhones { get { lock (_gate) return _sessions.Count > 0; } }

    /// <summary>Sends a JSON message to every phone currently showing <paramref name="view"/>
    /// (null = every connected phone).</summary>
    public void Broadcast(string? view, byte[] json)
    {
        Session[] targets;
        lock (_gate) targets = _sessions.Values.Where(s => view == null || s.View == view).ToArray();
        foreach (var s in targets) s.PostControl(json);
    }

    /// <summary>A phone changed view (or a phone came/went): the dial feed and the Settings
    /// list need a refresh.</summary>
    public event Action? ViewsChanged;
    /// <summary>(command, text argument, signed step count) from a phone showing the dial.</summary>
    public event Action<string, string, int>? DialCommand;


    /// <summary>Connected phones, by the id of their first pad: (id, name, current view, the
    /// pad shown when the view is <see cref="ViewPad"/>).</summary>
    public List<(int Id, string Name, string View, int Pad)> Phones()
    {
        lock (_gate)
            return _sessions.OrderBy(kv => kv.Key)
                .Select(kv => (kv.Key, kv.Value.Name, kv.Value.View, kv.Value.Pad)).ToList();
    }

    /// <summary>Makes the phone show <paramref name="view"/> (chosen on the PC); for
    /// <see cref="ViewPad"/>, <paramref name="pad"/> says which of its pads.</summary>
    public void SetView(int phoneDeviceId, string view, int pad = 0)
    {
        if (!IsView(view)) return;
        Session? s;
        lock (_gate) _sessions.TryGetValue(phoneDeviceId, out s);
        if (s == null) return;
        if (Array.IndexOf(s.Pads, pad) < 0) pad = s.Pad;
        if (s.View == view && s.Pad == pad) return;
        s.View = view;
        s.Pad = pad;
        s.PostControl(JsonSerializer.SerializeToUtf8Bytes(new { t = "view", v = view, pad }));
        ViewsChanged?.Invoke();
    }

    public bool IsRunning => _cts != null;

    public void Start()
    {
        if (_cts != null) return;
        var cts = new CancellationTokenSource();
        try
        {
            _listener = new TcpListener(IPAddress.Any, TcpPort);
            _listener.Start();
            _udp = new UdpClient(new IPEndPoint(IPAddress.Any, DiscoveryPort));
        }
        catch (Exception ex)
        {
            Log?.Invoke($"[Tent] cannot listen: {ex.Message}");
            try { _listener?.Stop(); } catch { }
            _udp?.Dispose();
            _listener = null; _udp = null;
            cts.Dispose();
            return;
        }
        _cts = cts;
        _ = Task.Run(() => AcceptLoop(_listener, cts.Token));
        _ = Task.Run(() => DiscoveryLoop(_udp, cts.Token));
        _ = Task.Run(() => StartBluetooth(cts.Token));
        Log?.Invoke($"[Tent] listening tcp={TcpPort} udp={DiscoveryPort}");
    }

    // ---------------------------------------------------------------- Bluetooth
    //
    // Same protocol over a Bluetooth serial (RFCOMM) channel, published under our own service
    // id so the phone finds it by UUID on a PC it is already paired with in Windows. Done with
    // the WinRT API (no Winsock P/Invoke); a PC with no Bluetooth radio just logs and moves on.

    /// <summary>RFCOMM service id — must match TentProtocol.BLUETOOTH_UUID in the phone app.</summary>
    public static readonly Guid BluetoothServiceId = new("6b32f4d2-7a51-4c0e-9d3b-4b3243544e54");

    private Windows.Devices.Bluetooth.Rfcomm.RfcommServiceProvider? _btProvider;
    private Windows.Networking.Sockets.StreamSocketListener? _btListener;

    private async Task StartBluetooth(CancellationToken ct)
    {
        try
        {
            var provider = await Windows.Devices.Bluetooth.Rfcomm.RfcommServiceProvider.CreateAsync(
                Windows.Devices.Bluetooth.Rfcomm.RfcommServiceId.FromUuid(BluetoothServiceId));
            var listener = new Windows.Networking.Sockets.StreamSocketListener();
            listener.ConnectionReceived += (sender, args) =>
            {
                var socket = args.Socket;
                Log?.Invoke($"[Tent] Bluetooth connection from {socket.Information.RemoteHostName?.DisplayName}");
                var stream = new DuplexStream(
                    socket.InputStream.AsStreamForRead(0), socket.OutputStream.AsStreamForWrite());
                Task.Run(() => RunSession(stream, socket.Dispose, ct));
            };
            await listener.BindServiceNameAsync(provider.ServiceId.AsString(),
                Windows.Networking.Sockets.SocketProtectionLevel.BluetoothEncryptionAllowNullAuthentication);
            provider.StartAdvertising(listener, true);

            if (ct.IsCancellationRequested)     // Stop() ran while we were starting
            {
                try { provider.StopAdvertising(); } catch { }
                listener.Dispose();
                return;
            }
            _btProvider = provider;
            _btListener = listener;
            Log?.Invoke("[Tent] listening on Bluetooth");
        }
        catch (Exception ex)
        {
            Log?.Invoke($"[Tent] Bluetooth not available: {ex.Message}");
        }
    }

    private void StopBluetooth()
    {
        try { _btProvider?.StopAdvertising(); } catch { }
        try { _btListener?.Dispose(); } catch { }
        _btProvider = null;
        _btListener = null;
    }

    /// <summary>Glues a WinRT socket's separate input and output streams into the one duplex
    /// <see cref="Stream"/> a session reads and writes.</summary>
    private sealed class DuplexStream : Stream
    {
        private readonly Stream _read, _write;
        public DuplexStream(Stream read, Stream write) { _read = read; _write = write; }

        public override bool CanRead => true;
        public override bool CanWrite => true;
        public override bool CanSeek => false;
        public override long Length => throw new NotSupportedException();
        public override long Position
        {
            get => throw new NotSupportedException();
            set => throw new NotSupportedException();
        }

        public override int Read(byte[] buffer, int offset, int count) => _read.Read(buffer, offset, count);
        public override void Write(byte[] buffer, int offset, int count) => _write.Write(buffer, offset, count);
        public override ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken ct = default) =>
            _read.ReadAsync(buffer, ct);
        public override ValueTask WriteAsync(ReadOnlyMemory<byte> buffer, CancellationToken ct = default) =>
            _write.WriteAsync(buffer, ct);
        public override void Flush() => _write.Flush();
        public override Task FlushAsync(CancellationToken ct) => _write.FlushAsync(ct);
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();

        protected override void Dispose(bool disposing)
        {
            if (disposing) { try { _read.Dispose(); } catch { } try { _write.Dispose(); } catch { } }
            base.Dispose(disposing);
        }
    }

    public void Stop()
    {
        var cts = _cts;
        if (cts == null) return;
        _cts = null;
        cts.Cancel();
        try { _listener?.Stop(); } catch { }
        try { _udp?.Dispose(); } catch { }
        _listener = null; _udp = null;
        StopBluetooth();
        DisconnectAll();
        cts.Dispose();
    }

    public void Dispose() => Stop();

    /// <summary>Drops every live session (used after "forget all phones").</summary>
    public void DisconnectAll()
    {
        Session[] open;
        lock (_gate) open = _sessions.Values.ToArray();
        foreach (var s in open) s.Close();
    }

    /// <summary>Every virtual pad of every connected phone.</summary>
    public List<int> DeviceIds()
    {
        lock (_gate) return _sessions.Values.SelectMany(s => s.Pads).OrderBy(k => k).ToList();
    }

    public bool IsOnline(int deviceId) => Get(deviceId) != null;

    /// <summary>The session of the phone that carries pad <paramref name="deviceId"/>.</summary>
    private Session? Get(int deviceId)
    {
        lock (_gate)
        {
            foreach (var s in _sessions.Values)
                if (Array.IndexOf(s.Pads, deviceId) >= 0) return s;
            return null;
        }
    }

    public bool SendKeyImage(int deviceId, int button, byte[] image)
    {
        var s = Get(deviceId);
        if (s == null) return false;
        var payload = new byte[image.Length + 3];
        payload[0] = (byte)(deviceId >> 8); payload[1] = (byte)deviceId;
        payload[2] = (byte)button;
        Buffer.BlockCopy(image, 0, payload, 3, image.Length);
        s.PostKeyImage(deviceId, button, payload);
        return true;
    }

    public bool SendPanel(int deviceId, byte[] jpeg)
    {
        var s = Get(deviceId);
        if (s == null) return false;
        var payload = new byte[jpeg.Length + 2];
        payload[0] = (byte)(deviceId >> 8); payload[1] = (byte)deviceId;
        Buffer.BlockCopy(jpeg, 0, payload, 2, jpeg.Length);
        s.PostPanel(deviceId, payload);
        return true;
    }

    public bool SendJson(int deviceId, object message)
    {
        var s = Get(deviceId);
        if (s == null) return false;
        s.PostControl(JsonSerializer.SerializeToUtf8Bytes(message));
        return true;
    }

    // ---------------------------------------------------------------- discovery

    private async Task DiscoveryLoop(UdpClient udp, CancellationToken ct)
    {
        byte[] reply = JsonSerializer.SerializeToUtf8Bytes(
            new { k2tent = Protocol, name = Environment.MachineName, port = TcpPort });
        while (!ct.IsCancellationRequested)
        {
            try
            {
                var req = await udp.ReceiveAsync(ct);
                if (Encoding.ASCII.GetString(req.Buffer).StartsWith("K2TENT?", StringComparison.Ordinal))
                    await udp.SendAsync(reply, req.RemoteEndPoint, ct);
            }
            catch (OperationCanceledException) { break; }
            catch (ObjectDisposedException) { break; }
            catch (SocketException) { /* e.g. ICMP port unreachable from a previous reply */ }
        }
    }

    // ---------------------------------------------------------------- sessions

    private async Task AcceptLoop(TcpListener listener, CancellationToken ct)
    {
        while (!ct.IsCancellationRequested)
        {
            TcpClient client;
            try { client = await listener.AcceptTcpClientAsync(ct); }
            catch { break; }
            try { client.NoDelay = true; } catch { }
            _ = Task.Run(() => RunSession(client.GetStream(), client.Close, ct));
        }
    }

    /// <summary>One phone, on any link: <paramref name="stream"/> is the duplex byte stream
    /// (TCP or Bluetooth RFCOMM), <paramref name="close"/> tears the link down.</summary>
    private async Task RunSession(Stream stream, Action close, CancellationToken ct)
    {
        var session = new Session(stream, close);
        int deviceId = 0;
        bool pairingShown = false;
        try
        {
            byte[] nonce = RandomNumberGenerator.GetBytes(24);
            await session.WriteJsonNow(new
            {
                t = "welcome", proto = Protocol, pc = Environment.MachineName,
                nonce = Convert.ToBase64String(nonce),
            }, ct);

            using var hello = await session.ReadJson(TimeSpan.FromSeconds(10), ct);
            if (hello == null || Str(hello, "t") != "hello")
            {
                Log?.Invoke("[Tent] connection dropped: no hello from the phone");
                return;
            }
            string phoneId = Str(hello, "id");
            string phoneName = Str(hello, "name");
            if (phoneId.Length is < 8 or > 64) return;
            if (phoneName.Length == 0) phoneName = "Phone";
            if (phoneName.Length > 40) phoneName = phoneName[..40];

            var phone = TentPhoneStore.Find(phoneId);
            if (phone == null || !MacMatches(phone.Token, nonce, Str(hello, "mac")))
            {
                string code = RandomNumberGenerator.GetInt32(0, 1_000_000).ToString("D6");
                pairingShown = true;
                PairingRequested?.Invoke(phoneName, code);
                await session.WriteJsonNow(new { t = "pair_required" }, ct);

                phone = null;
                for (int attempt = 0; attempt < 3 && phone == null; attempt++)
                {
                    using var pair = await session.ReadJson(TimeSpan.FromMinutes(2), ct);
                    if (pair == null || Str(pair, "t") != "pair") return;
                    if (CryptographicOperations.FixedTimeEquals(
                            Encoding.ASCII.GetBytes(Str(pair, "code").PadRight(6)[..6]),
                            Encoding.ASCII.GetBytes(code)))
                    {
                        string token = Convert.ToBase64String(RandomNumberGenerator.GetBytes(32));
                        phone = TentPhoneStore.Upsert(phoneId, phoneName, token);
                        await session.WriteJsonNow(new { t = "paired", token }, ct);
                    }
                    else
                    {
                        await session.WriteJsonNow(new { t = "pair_failed" }, ct);
                    }
                }
                pairingShown = false;
                PairingEnded?.Invoke();
                if (phone == null) return;
                Log?.Invoke($"[Tent] paired phone '{phoneName}' as device {phone.DeviceId}");
            }

            TentPhoneStore.ReportTablet(phoneId,
                hello.RootElement.TryGetProperty("tablet", out var tablet) && tablet.ValueKind == JsonValueKind.True);

            // The phone opens on the view it was last showing (it remembers; K2 doesn't).
            session.Name = phone.Name;
            session.View = IsView(Str(hello, "mode")) ? Str(hello, "mode") : ViewPad;
            deviceId = phone.DeviceId;
            var pads = TentPhoneStore.PadsOf(deviceId);
            session.Pads = pads.Select(p => p.Id).ToArray();
            int helloPad = Int(hello.RootElement, "pad");
            session.Pad = Array.IndexOf(session.Pads, helloPad) >= 0 ? helloPad : session.Pads.FirstOrDefault();
            Session? previous;
            lock (_gate)
            {
                _sessions.TryGetValue(deviceId, out previous);
                _sessions[deviceId] = session;
            }
            previous?.Close();

            await session.WriteJsonNow(new
            {
                t = "ready",
                device = new { id = deviceId, kind = "displaypad", rows = 2, cols = 6 },
                view = session.View,
                pad = session.Pad,
                pads = PadList(pads),
                dial = AppSettings.TentShowDial,
            }, ct);
            session.StartWriter(ct);
            Log?.Invoke($"[Tent] phone '{phone.Name}' online as device {deviceId} (view {session.View})");
            DevicesChanged?.Invoke();
            ViewsChanged?.Invoke();

            while (!ct.IsCancellationRequested)
            {
                var frame = await session.ReadFrame(TimeSpan.FromSeconds(20), MaxIncomingBlob, ct);
                if (frame == null) break;
                if (frame.Value.Type == FrameBlob)
                {
                    byte[] p = frame.Value.Payload;
                    int headLen = p.Length >= 2 ? (p[0] << 8) | p[1] : -1;
                    if (session.View == ViewRemote && headLen >= 0 && 2 + headLen <= p.Length)
                    {
                        using var head = JsonDocument.Parse(p.AsMemory(2, headLen));
                        BlobReceived?.Invoke(deviceId, head.RootElement.Clone(), p[(2 + headLen)..]);
                    }
                    continue;
                }
                if (frame.Value.Type != FrameJson || frame.Value.Payload.Length > MaxIncomingFrame) continue;
                using var msg = JsonDocument.Parse(frame.Value.Payload);
                switch (Str(msg, "t"))
                {
                    case "key":
                        if (msg.RootElement.TryGetProperty("i", out var i) && i.TryGetInt32(out int idx)
                            && idx is >= 0 and <= 11
                            && msg.RootElement.TryGetProperty("down", out var d)
                            && d.ValueKind is JsonValueKind.True or JsonValueKind.False)
                        {
                            // Which of the phone's pads was touched (none given = its first).
                            int keyPad = Int(msg.RootElement, "pad");
                            if (keyPad <= 0) keyPad = session.Pads.FirstOrDefault();
                            if (Array.IndexOf(session.Pads, keyPad) >= 0)
                                KeyInput?.Invoke(keyPad, idx, d.GetBoolean());
                        }
                        break;
                    case "view":
                        string v = Str(msg, "v");
                        int viewPad = Int(msg.RootElement, "pad");
                        if (Array.IndexOf(session.Pads, viewPad) < 0) viewPad = session.Pad;
                        if (IsView(v) && (v != session.View || viewPad != session.Pad))
                        {
                            session.View = v;
                            session.Pad = viewPad;
                            ViewsChanged?.Invoke();
                        }
                        break;
                    case "k2":
                        if (session.View == ViewRemote) RemoteCommand?.Invoke(deviceId, msg.RootElement.Clone());
                        break;
                    case "dial":
                        if (session.View != ViewDial) break;
                        int steps = msg.RootElement.TryGetProperty("d", out var dv)
                                    && dv.TryGetInt32(out int n) ? Math.Clamp(n, -20, 20) : 0;
                        DialCommand?.Invoke(Str(msg, "c"), Str(msg, "a"), steps);
                        break;
                    case "ping":
                        session.PostControl(JsonSerializer.SerializeToUtf8Bytes(new { t = "pong" }));
                        break;
                }
            }
        }
        catch (Exception ex) when (ex is IOException or SocketException or OperationCanceledException
                                       or ObjectDisposedException or JsonException)
        {
            // link dropped / garbage on the wire: just end the session
        }
        catch (Exception ex)
        {
            Log?.Invoke($"[Tent] session error: {ex.Message}");
        }
        finally
        {
            if (pairingShown) PairingEnded?.Invoke();
            bool removed = false;
            if (deviceId != 0)
            {
                lock (_gate)
                {
                    if (_sessions.TryGetValue(deviceId, out var cur) && ReferenceEquals(cur, session))
                    {
                        _sessions.Remove(deviceId);
                        removed = true;
                    }
                }
            }
            session.Close();
            if (removed)
            {
                Log?.Invoke($"[Tent] device {deviceId} offline");
                DevicesChanged?.Invoke();
                ViewsChanged?.Invoke();
            }
        }
    }

    private static string Str(JsonDocument doc, string prop) =>
        doc.RootElement.ValueKind == JsonValueKind.Object
        && doc.RootElement.TryGetProperty(prop, out var v) && v.ValueKind == JsonValueKind.String
            ? v.GetString() ?? "" : "";

    private static int Int(JsonElement root, string prop) =>
        root.ValueKind == JsonValueKind.Object && root.TryGetProperty(prop, out var v)
        && v.ValueKind == JsonValueKind.Number && v.TryGetInt32(out int n) ? n : 0;

    private static bool MacMatches(string tokenB64, byte[] nonce, string macB64)
    {
        if (macB64.Length == 0) return false;
        try
        {
            byte[] expected = HMACSHA256.HashData(Convert.FromBase64String(tokenB64), nonce);
            return CryptographicOperations.FixedTimeEquals(expected, Convert.FromBase64String(macB64));
        }
        catch (FormatException) { return false; }
    }

    /// <summary>
    /// One phone connection. Outgoing traffic is coalesced: control messages are queued in
    /// order, but only the LATEST image per key (and the latest panel) is kept, so an
    /// animation that produces frames faster than the link drains never builds a backlog.
    /// </summary>
    private sealed class Session
    {
        private readonly Action _closeLink;
        private readonly Stream _stream;
        private readonly object _outGate = new();
        private readonly Queue<(byte Type, byte[] Payload)> _control = new();
        // Pending pictures, latest only: one per key (slot = pad * 16 + button) and one whole
        // panel per pad. The queues give the sending order; an entry whose picture was
        // dropped meanwhile is simply skipped.
        private readonly Dictionary<int, byte[]> _keyImages = new();
        private readonly Queue<int> _keyOrder = new();
        private readonly Dictionary<int, byte[]> _panels = new();
        private readonly Queue<int> _panelOrder = new();
        private readonly HashSet<string> _sentAnims = new();
        private readonly SemaphoreSlim _signal = new(0);
        private readonly SemaphoreSlim _writeLock = new(1, 1);
        private int _closed;

        public string Name = "";
        /// <summary>What the phone is showing: <see cref="ViewPad"/>, <see cref="ViewDial"/> or <see cref="ViewRemote"/>.</summary>
        public volatile string View = ViewPad;
        /// <summary>Device ids of the phone's virtual pads (replaced as a whole, never edited).</summary>
        public volatile int[] Pads = Array.Empty<int>();
        /// <summary>The pad on screen while <see cref="View"/> is <see cref="ViewPad"/>.</summary>
        public volatile int Pad;

        /// <summary>True the first time an animation id is seen on this connection (= send its file).</summary>
        public bool MarkAnimSent(string animId) { lock (_outGate) return _sentAnims.Add(animId); }

        /// <summary>Forgets the pictures still waiting for one key (button -1 = the whole pad):
        /// what is about to be sent replaces them.</summary>
        public void DropPending(int pad, int button)
        {
            lock (_outGate)
            {
                if (button >= 0) { _keyImages.Remove(pad * 16 + button); return; }
                _panels.Remove(pad);
                for (int b = 0; b < 12; b++) _keyImages.Remove(pad * 16 + b);
            }
        }

        public Session(Stream stream, Action closeLink)
        {
            _stream = stream;
            _closeLink = closeLink;
        }

        public void Close()
        {
            if (Interlocked.Exchange(ref _closed, 1) != 0) return;
            try { _closeLink(); } catch { }
            try { _signal.Release(); } catch { }
        }

        public void PostControl(byte[] json) => Post(FrameJson, json);

        /// <summary>Queues a frame that must arrive, in order (never coalesced).</summary>
        public void Post(byte type, byte[] payload)
        {
            lock (_outGate) _control.Enqueue((type, payload));
            _signal.Release();
        }

        public void PostKeyImage(int pad, int button, byte[] payload)
        {
            int slot = pad * 16 + button;
            lock (_outGate)
            {
                if (!_keyImages.ContainsKey(slot)) _keyOrder.Enqueue(slot);
                _keyImages[slot] = payload;
                _panels.Remove(pad);    // a key image supersedes a pending full-panel frame
            }
            _signal.Release();
        }

        public void PostPanel(int pad, byte[] payload)
        {
            lock (_outGate)
            {
                if (!_panels.ContainsKey(pad)) _panelOrder.Enqueue(pad);
                _panels[pad] = payload;
            }
            _signal.Release();
        }

        public void StartWriter(CancellationToken ct) => _ = Task.Run(() => WriterLoop(ct));

        private async Task WriterLoop(CancellationToken ct)
        {
            try
            {
                while (_closed == 0 && !ct.IsCancellationRequested)
                {
                    await _signal.WaitAsync(ct);
                    while (true)
                    {
                        byte type; byte[]? payload = null;
                        lock (_outGate)
                        {
                            if (_control.Count > 0) (type, payload) = _control.Dequeue();
                            else if (_keyOrder.Count > 0)
                            {
                                int slot = _keyOrder.Dequeue();
                                type = FrameKeyImage;
                                _keyImages.Remove(slot, out payload);
                            }
                            else if (_panelOrder.Count > 0)
                            {
                                int pad = _panelOrder.Dequeue();
                                type = FramePanel;
                                _panels.Remove(pad, out payload);
                            }
                            else break;
                        }
                        if (payload != null) await WriteFrame(type, payload, ct);
                    }
                }
            }
            catch { /* the read loop notices the dead socket and cleans up */ }
            finally { Close(); }
        }

        public Task WriteJsonNow(object message, CancellationToken ct) =>
            WriteFrame(FrameJson, JsonSerializer.SerializeToUtf8Bytes(message), ct);

        private async Task WriteFrame(byte type, byte[] payload, CancellationToken ct)
        {
            var frame = new byte[5 + payload.Length];
            int len = payload.Length + 1;
            frame[0] = (byte)(len >> 24); frame[1] = (byte)(len >> 16);
            frame[2] = (byte)(len >> 8); frame[3] = (byte)len;
            frame[4] = type;
            Buffer.BlockCopy(payload, 0, frame, 5, payload.Length);
            await _writeLock.WaitAsync(ct);
            // Flush: a Bluetooth stream buffers, a TCP one ignores it.
            try { await _stream.WriteAsync(frame, ct); await _stream.FlushAsync(ct); }
            finally { _writeLock.Release(); }
        }

        /// <summary>Next JSON frame, or null on a clean close / timeout. Non-JSON frames are skipped.</summary>
        public async Task<JsonDocument?> ReadJson(TimeSpan timeout, CancellationToken ct)
        {
            while (true)
            {
                var frame = await ReadFrame(timeout, MaxIncomingFrame, ct);
                if (frame == null) return null;
                if (frame.Value.Type == FrameJson) return JsonDocument.Parse(frame.Value.Payload);
            }
        }

        /// <summary>Next frame of any type, or null on a clean close / oversized frame. The
        /// timeout is for the frame to START: once its header is in, a large body gets two
        /// minutes, so a profile upload over a slow link isn't cut off.</summary>
        public async Task<(byte Type, byte[] Payload)?> ReadFrame(TimeSpan timeout, int maxLength, CancellationToken ct)
        {
            using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            cts.CancelAfter(timeout);
            var header = new byte[5];
            if (!await ReadExact(header, cts.Token)) return null;
            int len = (header[0] << 24) | (header[1] << 16) | (header[2] << 8) | header[3];
            if (len < 1 || len > maxLength) return null;
            cts.CancelAfter(TimeSpan.FromMinutes(2));
            var payload = new byte[len - 1];
            if (!await ReadExact(payload, cts.Token)) return null;
            return (header[4], payload);
        }

        private async Task<bool> ReadExact(byte[] buffer, CancellationToken ct)
        {
            int read = 0;
            while (read < buffer.Length)
            {
                int n = await _stream.ReadAsync(buffer.AsMemory(read), ct);
                if (n == 0) return false;
                read += n;
            }
            return true;
        }
    }
}
