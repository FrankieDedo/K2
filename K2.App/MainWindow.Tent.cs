using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
using K2.App.Services;
using K2.App.Services.Tent;
using K2.Core;

namespace K2.App;

/// <summary>
/// MainWindow partial: K2 Camping Tent (the phone app). A paired phone is a virtual
/// DisplayPad injected by <see cref="TentDisplayPadClient"/>, so its tab, profiles and
/// actions are the ordinary DisplayPad ones; this file only holds what is specific to the
/// link itself — the Settings switch, "forget phones" and the pairing-code window.
/// </summary>
public partial class MainWindow
{
    private Window? _tentPairWindow;

    private void InitTent()
    {
        var server = _dpClient.Server;
        server.PairingRequested += (name, code) => Dispatcher.BeginInvoke(() => ShowTentPairing(name, code));
        server.PairingEnded += () => Dispatcher.BeginInvoke(() =>
        {
            _tentPairWindow?.Close();
            _tentPairWindow = null;
            RefreshTentStatus();
        });
        server.ViewsChanged += () => Dispatcher.BeginInvoke(() =>
        {
            TentDialSync();
            RefreshTentPhones();
        });
        server.DialCommand += (c, a, d) => Dispatcher.BeginInvoke(() => TentDialCommand(c, a, d));
        server.RemoteCommand += (phone, msg) => Dispatcher.BeginInvoke(() => TentRemoteCommand(phone, msg));
        server.BlobReceived += (phone, header, data) =>
            Dispatcher.BeginInvoke(() => TentProfileReceived(phone, header, data));
        CbDpTentDevice.SelectionChanged += CbDpTentDevice_SelectionChanged;
    }

    // ---------------------------------------------------------------- virtual Display Dial
    //
    // The phone draws the dial itself; K2 only feeds it the numbers a real Display Dial shows
    // (volume, PC load, the keyboard's brightness/effect/profile) and runs what it turns.
    // Keyboard things go through the same ILightingController / SwitchProfileByKey paths as a
    // key action, so the dial can never drift from the UI.

    private DispatcherTimer? _tentDialTimer;
    private string _tentDialLast = "";

    /// <summary>Runs the state feed only while at least one dial phone is connected.</summary>
    private void TentDialSync()
    {
        var server = _dpClient.Server;
        // Every phone lists the PC's devices as tabs, whatever it is showing: the feed runs
        // as long as one is connected.
        bool wanted = server.HasPhones;
        if (wanted && _tentDialTimer == null)
        {
            _tentDialTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(500) };
            _tentDialTimer.Tick += (_, _) => TentFeedTick();
            _tentDialTimer.Start();
        }
        else if (!wanted && _tentDialTimer != null)
        {
            _tentDialTimer.Stop();
            _tentDialTimer = null;
        }
        _tentDialLast = "";      // a phone that just joined needs the full state
        _tentRemoteLast = "";
        if (wanted) TentFeedTick();
    }

    private void TentFeedTick()
    {
        if (_dpClient.Server.HasView(TentServer.ViewDial)) TentDialPush();
        if (_dpClient.Server.HasPhones) TentRemotePush();
    }

    // ---------------------------------------------------------------- mini K2 (remote)
    //
    // The phone as a small K2: brightness, effect and profile of every connected device, and
    // swapping two keys of the pad K2 is showing. Nothing here creates a mapping; it only
    // drives what the desktop UI already has, through the same code paths.

    private string _tentRemoteLast = "";

    private void TentRemotePush()
    {
        if (_dpTornDown) return;
        var devices = new List<object>();
        try
        {
            var profileTargets = ListAllProfileTargets();
            foreach (var target in ((ILightingController)this).ListLightingTargets().Where(t => t.Connected))
            {
                if (!TryParseLightingKey(target.Key, out string kind, out int id)) continue;

                int bright;
                if (_lightPendingBrightness.TryGetValue(target.Key, out int pending)) bright = pending;
                else if (kind == "displaypad") bright = DpBrightnessOf(id);
                else bright = LightingSliderFor(kind, id, target.Key) is { } slider ? (int)slider.Value : -1;

                int effect = -1;
                if (LightingEffectAccess(kind) is { } fx)
                    effect = _lightPendingEffect.TryGetValue(target.Key, out int pe) ? pe : fx.Get();

                int profile = kind switch
                {
                    "everest" => EvCurrentProfile(),
                    "everest60" => Ev60CurrentProfile(),
                    "macropad" => CurrentProfile(),
                    "displaypad" => DpSelectedDeviceId() == id ? DpCurrentProfile() : _dpStore.GetCurrentProfile(id),
                    _ => 0,
                };
                var profiles = profileTargets.FirstOrDefault(p => p.Key == target.Key)?.Profiles
                               ?? (IReadOnlyList<ProfileChoice>)Array.Empty<ProfileChoice>();

                // Keys can only be swapped on the pad whose page K2 has loaded right now.
                object? keys = null;
                if (kind == "displaypad" && DpSelectedDeviceId() == id)
                    keys = _dpKeys.Select(k => k.HasAction ? ActionTypeHelper.Summary(k.ActionType, k.ActionValue) : "").ToArray();
                else if (kind == "macropad" && CurrentDeviceId() == id)
                    keys = _keys.Select(k => k.HasAction ? ActionTypeHelper.Summary(k.ActionType, k.ActionValue) : "").ToArray();

                devices.Add(new
                {
                    key = target.Key,
                    label = target.Label,
                    // The DisplayPad's device id: a phone leaves its own pads out of this list.
                    id = kind == "displaypad" ? id : 0,
                    // A DisplayPad's profiles can be saved to / loaded from the phone.
                    pad = kind == "displaypad",
                    step = kind == "displaypad" ? 5 : BrightnessActionPayload.Step,
                    bright,
                    effect,
                    effects = target.Effects.Select(e => e.Name).ToArray(),
                    profile,
                    profiles = profiles.Select(p => new { s = p.Slot, n = p.Name }).ToArray(),
                    keys,
                });
            }
        }
        catch (Exception ex) { Log($"[Tent] remote state: {ex.Message}"); }

        string json = System.Text.Json.JsonSerializer.Serialize(new { t = "k2", devices });
        if (json == _tentRemoteLast) return;
        _tentRemoteLast = json;
        _dpClient.Server.Broadcast(null, System.Text.Encoding.UTF8.GetBytes(json));
    }

    // ---------------------------------------------------------------- profiles on the phone
    //
    // A DisplayPad profile travels as the K2-format XML the Export button writes (lossless,
    // icons embedded), gzipped. The phone keeps it as an opaque file and can hand it to any
    // K2 it connects to — which is how a profile follows the phone to another PC. Receiving
    // one brings actions (programs to run) onto this PC, so it always asks first.

    private const int MaxProfileXmlBytes = 64 * 1024 * 1024;

    private void TentSendProfile(int phoneId, int padId, string padLabel, int slot)
    {
        if (!_dpStore.GetExistingProfiles(padId).Contains(slot)) return;
        string name = _dpStore.GetProfileName(padId, slot) ?? Loc.Get("profile_n", slot);
        string temp = System.IO.Path.Combine(System.IO.Path.GetTempPath(), $"k2tent_{Guid.NewGuid():N}.xml");
        try
        {
            DpProfileExporter.ExportK2(_dpStore, padId, slot, name, temp);
            using var packed = new System.IO.MemoryStream();
            using (var gzip = new System.IO.Compression.GZipStream(packed, System.IO.Compression.CompressionLevel.Optimal, leaveOpen: true))
            using (var file = System.IO.File.OpenRead(temp))
                file.CopyTo(gzip);
            _dpClient.Server.SendBlob(phoneId, new { kind = "profile", name, source = padLabel }, packed.ToArray());
            Log($"[Tent] profile '{name}' sent to phone {phoneId} ({packed.Length / 1024} kB)");
        }
        catch (Exception ex) { Log($"[Tent] profile export: {ex.Message}"); }
        finally { try { System.IO.File.Delete(temp); } catch { } }
    }

    private void TentProfileReceived(int phoneId, System.Text.Json.JsonElement header, byte[] data)
    {
        if (_dpTornDown) return;
        string Text(string prop) => header.TryGetProperty(prop, out var v)
            && v.ValueKind == System.Text.Json.JsonValueKind.String ? v.GetString() ?? "" : "";
        if (Text("kind") != "profile") return;

        string key = Text("key");
        if (!TryParseLightingKey(key, out string kind, out int padId) || kind != "displaypad"
            || !_dpClient.IsPlugged(padId) || !_dpDeviceLabels.TryGetValue(padId, out string? padLabel))
            return;

        try
        {
            using var unpacked = new System.IO.MemoryStream();
            using (var gzip = new System.IO.Compression.GZipStream(
                       new System.IO.MemoryStream(data), System.IO.Compression.CompressionMode.Decompress))
            {
                var buffer = new byte[81920];
                int n;
                while ((n = gzip.Read(buffer, 0, buffer.Length)) > 0)
                {
                    unpacked.Write(buffer, 0, n);
                    if (unpacked.Length > MaxProfileXmlBytes) throw new System.IO.InvalidDataException("profile too large");
                }
            }
            unpacked.Position = 0;
            var doc = System.Xml.Linq.XDocument.Load(unpacked);
            string name = doc.Root?.Element("ProfileName")?.Value ?? Text("name");

            string phone = _dpClient.Server.Phones().FirstOrDefault(p => p.Id == phoneId).Name ?? "Phone";
            if (MessageBox.Show(this, Loc.Get("tent_import_confirm_fmt", phone, name, padLabel),
                    Loc.Get("tent_import_title"), MessageBoxButton.YesNo, MessageBoxImage.Question)
                != MessageBoxResult.Yes) return;

            // The import works on the pad K2 is showing: bring its tab forward first.
            var tab = TcDevices.Items.OfType<TabItem>().FirstOrDefault(t => (t.Tag as string) == $"dp_{padId}");
            if (tab != null) TcDevices.SelectedItem = tab;
            if (DpSelectedDeviceId() != padId) { Log($"[Tent] profile import: cannot select pad {padId}"); return; }

            DpImportProfileXml(padId, doc, name);
            _tentRemoteLast = "";
            TentRemotePush();
        }
        catch (Exception ex) { Log($"[Tent] profile import: {ex.Message}"); }
    }

    private void TentRemoteCommand(int phoneId, System.Text.Json.JsonElement msg)
    {
        if (_dpTornDown) return;
        string Text(string prop) => msg.TryGetProperty(prop, out var v)
            && v.ValueKind == System.Text.Json.JsonValueKind.String ? v.GetString() ?? "" : "";
        int Number(string prop) => msg.TryGetProperty(prop, out var v) && v.TryGetInt32(out int n) ? n : -1;

        string key = Text("key");
        // Only devices the phone was actually offered: a key is never trusted as typed.
        var target = ((ILightingController)this).ListLightingTargets()
            .FirstOrDefault(t => t.Connected && t.Key == key);
        if (target == null || !TryParseLightingKey(key, out string kind, out int id)) return;

        try
        {
            switch (Text("c"))
            {
                case "bright":
                    if (Number("v") >= 0) SetLightingBrightness(key, Number("v"));
                    break;
                case "effect":
                    int index = Number("v");
                    if (index >= 0 && index < target.Effects.Count)
                        ((ILightingController)this).SwitchEffect(key, target.Effects[index].Id);
                    break;
                case "profile":
                    if (Number("v") > 0) SwitchProfileByKey(key, Number("v").ToString());
                    break;
                case "save" when kind == "displaypad":
                    TentSendProfile(phoneId, id, target.Label, Number("v"));
                    break;
                case "swap":
                    int a = Number("a"), b = Number("b");
                    if (a == b) break;
                    if (kind == "displaypad" && DpSelectedDeviceId() == id
                        && a >= 0 && b >= 0 && a < _dpKeys.Length && b < _dpKeys.Length)
                        DpSwapKeys(id, DpCurrentProfile(), _dpKeys[a], _dpKeys[b]);
                    else if (kind == "macropad" && CurrentDeviceId() == id
                             && a >= 0 && b >= 0 && a < _keys.Length && b < _keys.Length)
                        MpSwapKeys(id, _keys[a], _keys[b]);
                    break;
            }
        }
        catch (Exception ex) { Log($"[Tent] remote command: {ex.Message}"); }
        TentRemotePush();
    }

    /// <summary>The device the dial's brightness / effect / profile pages act on: the first
    /// connected one that has lighting effects, in tab order (so a keyboard before the mouse).</summary>
    private LightingTargetOption? TentDialTarget() =>
        ((ILightingController)this).ListLightingTargets()
            .FirstOrDefault(t => t.Connected && t.Effects.Count > 0);

    private void TentDialPush()
    {
        if (_dpTornDown) return;
        string? dev = null, effect = null, profile = null;
        int bright = -1;
        try
        {
            if (TentDialTarget() is { } target && TryParseLightingKey(target.Key, out string kind, out int id))
            {
                dev = target.Label;
                if (_lightPendingBrightness.TryGetValue(target.Key, out int pending)) bright = pending;
                else if (LightingSliderFor(kind, id, target.Key) is { } slider) bright = (int)slider.Value;

                if (LightingEffectAccess(kind) is { } fx)
                {
                    int idx = _lightPendingEffect.TryGetValue(target.Key, out int pe) ? pe : fx.Get();
                    if (idx >= 0 && idx < target.Effects.Count) effect = target.Effects[idx].Name;
                }

                int slot = kind switch
                {
                    "everest" => EvCurrentProfile(),
                    "everest60" => Ev60CurrentProfile(),
                    "macropad" => CurrentProfile(),
                    _ => 0,
                };
                if (slot > 0)
                    profile = ListAllProfileTargets().FirstOrDefault(p => p.Key == target.Key)
                                  ?.Profiles.FirstOrDefault(p => p.Slot == slot)?.Name
                              ?? Loc.Get("profile_n", slot);
            }
        }
        catch (Exception ex) { Log($"[Tent] dial state: {ex.Message}"); }

        string json = System.Text.Json.JsonSerializer.Serialize(new
        {
            t = "dial",
            vol = SystemMonitor.VolumePercentFresh(),
            cpu = SystemMonitor.CpuPercent(),
            ram = SystemMonitor.RamPercent(),
            gpu = SystemMonitor.GpuPercent(),
            disk = SystemMonitor.DiskPercent(),
            down = SystemMonitor.DownloadBytesPerSec(),
            up = SystemMonitor.UploadBytesPerSec(),
            dev, bright, effect, profile,
        });
        if (json == _tentDialLast) return;
        _tentDialLast = json;
        _dpClient.Server.Broadcast(TentServer.ViewDial, System.Text.Encoding.UTF8.GetBytes(json));
    }

    private void TentDialCommand(string command, string arg, int steps)
    {
        if (_dpTornDown) return;
        static void NoLog(string _) { }
        int count = Math.Abs(steps);
        switch (command)
        {
            case "vol":
                for (int i = 0; i < Math.Min(count, 10); i++)
                    ActionExecutor.SendMediaKey(steps > 0 ? "volume up" : "volume down", NoLog);
                break;
            case "media" when arg is "play/pause" or "next" or "prev" or "mute":
                ActionExecutor.SendMediaKey(arg, NoLog);
                break;
            case "bright" when steps != 0 && TentDialTarget() is { } t:
                for (int i = 0; i < Math.Min(count, 4); i++)
                    ((ILightingController)this).StepBrightness(t.Key,
                        steps > 0 ? BrightnessActionPayload.Up : BrightnessActionPayload.Down);
                break;
            case "effect" when steps != 0 && TentDialTarget() is { } t:
                ((ILightingController)this).SwitchEffect(t.Key,
                    steps > 0 ? LightEffectPayload.NextEffect : LightEffectPayload.PreviousEffect);
                break;
            case "profile" when steps != 0 && TentDialTarget() is { } t:
                SwitchProfileByKey(t.Key, steps > 0 ? "Next" : "Previous");
                break;
        }
        TentDialPush();
    }

    private void RefreshTentStatus()
    {
        if (TxtTentStatus == null) return;
        int count = TentPhoneStore.Count;
        TxtTentStatus.Text = Loc.Get("settings_tent_paired_fmt", count);
        BtnTentForget.IsEnabled = count > 0;
        RefreshTentPhones();
    }

    /// <summary>Settings list of the phones connected right now, each with the choice of what
    /// it shows. Built in code (and only ever from the dispatcher) so no XAML-wired handler can
    /// fire during InitializeComponent.</summary>
    private void RefreshTentPhones()
    {
        RefreshTentAddButton();
        UpdateDpTentSections();
        if (SpTentPhones == null || _dpTornDown) return;
        SpTentPhones.Children.Clear();
        var server = _dpClient.Server;

        foreach (var (id, name, view, shownPad) in server.Phones())
        {
            var pads = TentPhoneStore.PadsOf(id);

            var row = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 10, 0, 0) };
            row.Children.Add(new TextBlock
            {
                Text = Loc.Get("settings_tent_phone_shows_fmt", name),
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(0, 0, 10, 0),
            });
            // One entry per thing the phone can show: each of its pads, the dial, the devices.
            var choices = pads.Select(p => (View: TentServer.ViewPad, Pad: p.Id, Label: p.Name)).ToList();
            if (AppSettings.TentShowDial) choices.Add((TentServer.ViewDial, 0, "Virtual Dial"));
            choices.Add((TentServer.ViewRemote, 0, Loc.Get("settings_tent_view_devices")));
            var combo = new ComboBox { MinWidth = 190, VerticalAlignment = VerticalAlignment.Center };
            foreach (var c in choices) combo.Items.Add(c.Label);
            combo.SelectedIndex = Math.Max(0, choices.FindIndex(c =>
                c.View == view && (view != TentServer.ViewPad || c.Pad == shownPad)));
            // Subscribed AFTER the initial selection: only a real user choice reaches the phone.
            combo.SelectionChanged += (_, _) =>
            {
                if (combo.SelectedIndex < 0) return;
                var c = choices[combo.SelectedIndex];
                server.SetView(id, c.View, c.Pad);
            };
            row.Children.Add(combo);
            // Phone or tablet: the app says what it runs on, this is where it gets corrected.
            var tablet = new CheckBox
            {
                Content = Loc.Get("settings_tent_is_tablet"),
                IsChecked = TentPhoneStore.IsTablet(id),
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(14, 0, 0, 0),
            };
            tablet.Click += (_, _) =>
            {
                TentPhoneStore.SetTablet(id, tablet.IsChecked == true);
                RefreshHomeTiles();
            };
            row.Children.Add(tablet);
            SpTentPhones.Children.Add(row);
        }
    }

    // ---------------------------------------------------------------- VirtualPads
    //
    // A virtual pad belongs to one phone but is a plain DisplayPad to everything else. Adding,
    // moving, cloning and deleting only change which phone carries it (TentPhoneStore) and then
    // tell the phones and the DisplayPad tab list (TentServer.PadsChanged).

    /// <summary>Gives a phone one more empty VirtualPad ("VirtualPad N"), or a copy (profiles,
    /// pages, icons, settings) of the physical pad <paramref name="copyFrom"/>. The copy is made in
    /// the store BEFORE the pad shows up, so its tab opens already loaded.</summary>
    private void TentAddPad(int phoneId, int? copyFrom = null)
    {
        int padId = TentPhoneStore.AddPad(phoneId, copyFrom ?? 0);
        if (padId == 0) return;
        try
        {
            if (copyFrom is int source) _dpStore.CopyDevice(source, padId);
        }
        catch (Exception ex) { Log($"[Tent] copy of pad {copyFrom} failed: {ex.Message}"); }
        Log($"[Tent] virtual pad {padId} added to phone {phoneId}" + (copyFrom is int s ? $" (clone of {s})" : ""));
        _dpClient.Server.PadsChanged(phoneId);
        RefreshTentPhones();
    }

    /// <summary>Deletes a VirtualPad from the phone carrying it (and from K2's tab list).</summary>
    private void TentDeletePad(int padId)
    {
        int phone = TentPhoneStore.PhoneOfPad(padId);
        if (!TentPhoneStore.RemovePad(padId)) return;
        Log($"[Tent] virtual pad {padId} deleted");
        _dpClient.Server.PadsChanged(phone);
        RefreshTentPhones();
    }

    /// <summary>Moves a VirtualPad, with everything in it, to another phone. The pad must be
    /// painted again from scratch there, so K2 forgets what it knew of it first.</summary>
    private bool TentMovePad(int padId, int toPhoneId)
    {
        int from = TentPhoneStore.PhoneOfPad(padId);
        if (from == 0 || from == toPhoneId) return false;
        if (!TentPhoneStore.MovePad(padId, toPhoneId)) return false;
        DpForgetDevice(padId);
        Log($"[Tent] virtual pad {padId} moved from phone {from} to {toPhoneId}");
        _dpClient.Server.PadsChanged(from);
        _dpClient.Server.PadsChanged(toPhoneId);
        RefreshTentPhones();
        return true;
    }

    private bool _tentDevSuppress;
    private List<int> _tentDevChoices = new();

    /// <summary>Shows or hides what only makes sense next to a phone: the sidebar "Device" section
    /// and the "Virtual device" group of the DisplayPad panel. Re-run whenever the selected pad or
    /// the connected phones change.</summary>
    private void UpdateDpTentSections()
    {
        if (RbDpSecDevice == null || PnlDpTentGroup == null || CbDpTentDevice == null || _dpTornDown) return;
        int? selected = DpSelectedDeviceId();
        bool virt = selected is int v && TentDisplayPadClient.IsVirtual(v);
        bool physical = selected is int ph && !TentDisplayPadClient.IsVirtual(ph);
        var phones = _dpClient.Server.Phones();

        RbDpSecDevice.Visibility = virt ? Visibility.Visible : Visibility.Collapsed;
        if (!virt && RbDpSecDevice.IsChecked == true)
            RbDpSecKeyBinding.IsChecked = true;   // fires DpSection_Changed -> ShowDpSection

        PnlDpTentGroup.Visibility = virt || (physical && phones.Count > 0) ? Visibility.Visible : Visibility.Collapsed;
        BtnDpTentSend.Visibility = physical ? Visibility.Visible : Visibility.Collapsed;
        BtnDpTentRemoveAll.Visibility = physical ? Visibility.Visible : Visibility.Collapsed;
        BtnDpTentDelete.Visibility = virt ? Visibility.Visible : Visibility.Collapsed;
        if (physical && selected is int src)
            BtnDpTentRemoveAll.IsEnabled = TentPhoneStore.ClonesOf(src).Count > 0;

        if (!virt || selected is not int padId) return;
        // The phones the pad can live on: the connected ones.
        _tentDevSuppress = true;
        try
        {
            _tentDevChoices = phones.Select(p => p.Id).ToList();
            CbDpTentDevice.Items.Clear();
            foreach (var p in phones) CbDpTentDevice.Items.Add(p.Name);
            CbDpTentDevice.SelectedIndex = _tentDevChoices.IndexOf(TentPhoneStore.PhoneOfPad(padId));
        }
        finally { _tentDevSuppress = false; }
    }

    private void CbDpTentDevice_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_tentDevSuppress || CbDpTentDevice.SelectedIndex < 0) return;
        if (DpSelectedDeviceId() is not int padId || !TentDisplayPadClient.IsVirtual(padId)) return;
        int target = _tentDevChoices[CbDpTentDevice.SelectedIndex];
        if (TentPhoneStore.PhoneOfPad(padId) == target) return;
        if (!TentMovePad(padId, target))
        {
            MessageBox.Show(this, Loc.Get("tent_already_there"), Loc.Get("tent_virtual_device"),
                MessageBoxButton.OK, MessageBoxImage.Information);
            UpdateDpTentSections();     // put the box back on the phone that still has the pad
        }
    }

    /// <summary>"Send to a device": clones the selected physical pad onto a phone or tablet — at most
    /// one copy per device.</summary>
    private void BtnDpTentSend_Click(object sender, RoutedEventArgs e)
    {
        if (DpSelectedDeviceId() is not int src || TentDisplayPadClient.IsVirtual(src)) return;
        var phones = _dpClient.Server.Phones();
        var has = TentPhoneStore.PhonesCloning(src);

        var menu = new ContextMenu { PlacementTarget = BtnDpTentSend, Placement = System.Windows.Controls.Primitives.PlacementMode.Bottom };
        foreach (var (phoneId, name, _, _) in phones)
        {
            int target = phoneId;
            var item = new MenuItem { Header = has.Contains(phoneId) ? $"{name}  ✓" : name, IsEnabled = !has.Contains(phoneId) };
            item.Click += (_, _) => { TentAddPad(target, copyFrom: src); UpdateDpTentSections(); };
            menu.Items.Add(item);
        }
        if (phones.Count > 1)
        {
            menu.Items.Add(new Separator());
            var all = new MenuItem { Header = Loc.Get("tent_send_all"), IsEnabled = phones.Any(p => !has.Contains(p.Id)) };
            all.Click += (_, _) =>
            {
                foreach (var p in phones.Where(p => !has.Contains(p.Id))) TentAddPad(p.Id, copyFrom: src);
                UpdateDpTentSections();
            };
            menu.Items.Add(all);
        }
        menu.IsOpen = true;
    }

    private void BtnDpTentRemoveAll_Click(object sender, RoutedEventArgs e)
    {
        if (DpSelectedDeviceId() is not int src || TentDisplayPadClient.IsVirtual(src)) return;
        var clones = TentPhoneStore.ClonesOf(src);
        if (clones.Count == 0) return;
        string label = _dpDeviceLabels.GetValueOrDefault(src, $"DisplayPad {src}");
        if (MessageBox.Show(this, Loc.Get("tent_remove_all_confirm_fmt", label), Loc.Get("tent_virtual_device"),
                MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes) return;
        foreach (var (padId, phoneId) in clones)
            if (TentPhoneStore.RemovePad(padId)) _dpClient.Server.PadsChanged(phoneId);
        RefreshTentPhones();
    }

    private void BtnDpTentDelete_Click(object sender, RoutedEventArgs e)
    {
        if (DpSelectedDeviceId() is not int padId || !TentDisplayPadClient.IsVirtual(padId)) return;
        string label = _dpDeviceLabels.GetValueOrDefault(padId, TentPhoneStore.NameOf(padId) ?? "VirtualPad");
        if (MessageBox.Show(this, Loc.Get("tent_delete_confirm_fmt", label), Loc.Get("tent_virtual_device"),
                MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes) return;
        TentDeletePad(padId);
    }

    /// <summary>The "+" in the top bar: only while a phone or tablet is connected and Settings
    /// allows it.</summary>
    private void RefreshTentAddButton()
    {
        if (BtnTentAddPad == null || _dpTornDown) return;
        BtnTentAddPad.Visibility = AppSettings.TentShowAddButton && _dpClient.Server.HasPhones
            ? Visibility.Visible : Visibility.Collapsed;
    }

    private void BtnTentAddPad_Click(object sender, RoutedEventArgs e)
    {
        var phones = _dpClient.Server.Phones();
        if (phones.Count == 0) return;
        if (phones.Count == 1) { TentAddPad(phones[0].Id); return; }

        var menu = new ContextMenu { PlacementTarget = BtnTentAddPad, Placement = System.Windows.Controls.Primitives.PlacementMode.Bottom };
        foreach (var (phoneId, name, _, _) in phones)
        {
            int target = phoneId;
            var item = new MenuItem { Header = name };
            item.Click += (_, _) => TentAddPad(target);
            menu.Items.Add(item);
        }
        menu.IsOpen = true;
    }

    private void CkTentShowDial_Click(object sender, RoutedEventArgs e)
    {
        AppSettings.SetTentShowDial(CkTentShowDial.IsChecked == true);
        _dpClient.Server.DialAvailabilityChanged();
        RefreshTentPhones();
    }

    private void CkTentShowAddButton_Click(object sender, RoutedEventArgs e)
    {
        AppSettings.SetTentShowAddButton(CkTentShowAddButton.IsChecked == true);
        RefreshTentAddButton();
    }

    private void LnkTentGetApp_RequestNavigate(object sender, System.Windows.Navigation.RequestNavigateEventArgs e)
    {
        try { System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(e.Uri.AbsoluteUri) { UseShellExecute = true }); }
        catch { }
        e.Handled = true;
    }

    private void CkTentEnabled_Click(object sender, RoutedEventArgs e)
    {
        AppSettings.SetTentEnabled(CkTentEnabled.IsChecked == true);
        _dpClient.ApplyEnabled();
    }

    private void BtnTentForget_Click(object sender, RoutedEventArgs e)
    {
        TentPhoneStore.Clear();
        _dpClient.Server.DisconnectAll();
        RefreshTentStatus();
    }

    /// <summary>Shows the 6-digit code an unknown phone has to type to be paired.</summary>
    private void ShowTentPairing(string phoneName, string code)
    {
        _tentPairWindow?.Close();

        var panel = new StackPanel { Margin = new Thickness(20) };
        panel.Children.Add(new TextBlock
        {
            Text = Loc.Get("tent_pair_prompt_fmt", phoneName),
            Foreground = new SolidColorBrush(Color.FromRgb(0xCC, 0xCC, 0xCC)),
            TextWrapping = TextWrapping.Wrap,
        });
        panel.Children.Add(new TextBlock
        {
            Text = code.Insert(3, " "),
            FontSize = 40,
            FontWeight = FontWeights.Bold,
            Foreground = new SolidColorBrush(Color.FromRgb(0xE8, 0xE8, 0xEA)),
            HorizontalAlignment = HorizontalAlignment.Center,
            Margin = new Thickness(0, 14, 0, 6),
        });

        _tentPairWindow = new Window
        {
            Title = Loc.Get("tent_pair_title"),
            Content = panel,
            Width = 380,
            SizeToContent = SizeToContent.Height,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
            Owner = this,
            ResizeMode = ResizeMode.NoResize,
            WindowStyle = WindowStyle.ToolWindow,
            Background = new SolidColorBrush(Color.FromRgb(0x1A, 0x1A, 0x1E)),
            Topmost = true,
        };
        _tentPairWindow.Show();
    }
}
