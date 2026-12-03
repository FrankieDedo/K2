// MainWindow.NumpadDisplayKeys.cs — partial class: 4 Everest numpad display keys.
// Unified interface (matches DisplayPad): a single click opens NdkKeyConfigDialog,
// which combines image + action in one window. Right-click keeps quick "remove"
// shortcuts only. Images are uploaded via EverestImageUploader (72×72 RGB565) and
// actions are saved in EverestStore as "ndk.{profile}.{keyIndex}.imagePath"/"actionType"
// etc. — PER PROFILE (see UploadNdkImage's doc comment: confirmed via USB capture
// 2026-07-16 that the firmware itself stores each profile's 4 NDK pictures separately,
// which is also why switching the active firmware profile is instant on real hardware —
// no image re-transfer needed, just EverestService.SwitchProfile).

using System;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using K2.Core;

namespace K2.App;

public partial class MainWindow
{
    /// <summary>Number of display keys on the numpad.</summary>
    private const int NdkCount = 4;

    /// <summary>Square size of each key in the canvas (logical px, = 1U).</summary>
    private const double NdkBtnSize = 30;

    /// <summary>UI buttons for the 4 display keys.</summary>
    private readonly Button[] _ndkButtons = new Button[NdkCount];

    /// <summary>Current image path for each display key.</summary>
    private readonly string?[] _ndkImagePaths = new string?[NdkCount];

    /// <summary>Action associated with each display key (type, value).</summary>
    private readonly (string? Type, string? Value)[] _ndkActions = new (string?, string?)[NdkCount];

    /// <summary>Persisted icon settings per display key (<c>KeyIconSpec</c> JSON) — the
    /// "default icon" flag, caption, font, colors and rotation chosen in
    /// <see cref="NdkKeyConfigDialog"/>, so reopening it resumes from the same settings
    /// instead of only inheriting the rendered PNG. Mirrors the DisplayPad's
    /// <c>DisplayPadKey.IconSpecJson</c>.</summary>
    private readonly string?[] _ndkIconSpecs = new string?[NdkCount];

    /// <summary>Resting border accent (teal) — also the "un-pressed" target for
    /// <see cref="NdkHighlightButton"/>.</summary>
    private static readonly SolidColorBrush s_ndkBorderBrush = new(Color.FromRgb(0x5B, 0xBE, 0xC3));

    /// <summary>Press-flash border color — same red as the regular keyboard's press
    /// highlight (MainWindow.Everest.cs's EvHighlightKeyboardButton). Only the frame
    /// glows (border + a soft outer shadow), never the Background: these buttons show
    /// the user's own uploaded picture, which a background fill would obscure.</summary>
    private static readonly SolidColorBrush s_ndkPressBorderBrush = new(Color.FromRgb(0x90, 0x00, 0x00));

    // ---- Drag & drop (swap two display keys' action + image) ----
    private const string NdkDragFormat = "K2.NdkIndex";
    private Point _ndkDragStartPoint;
    private int? _ndkDragCandidate;

    // ─────────────────────── Init ───────────────────────

    /// <summary>
    /// Creates the 4 display key buttons and positions them at the top of
    /// the numpad Canvas (above the regular keys).
    /// </summary>
    private void InitNumpadDisplayKeys()
    {
        // Aligned to the numpad grid (same constants as KeyboardLayout):
        // npL=20, U=30, G=2. NumLock row is at y≈85, display keys sit
        // in the row above (y=53), same size as regular keys.
        const double startX = 20;
        const double startY = 27;
        const double gap = 2;

        var bgBrush = new SolidColorBrush(Color.FromRgb(0x2A, 0x2A, 0x2E));

        for (int i = 0; i < NdkCount; i++)
        {
            int keyIndex = i; // capture

            var img = new Image
            {
                Stretch = Stretch.UniformToFill,
            };

            // Icon clipped to a rounded rect (same technique as DpKeyButtonStyle's 52×52
            // icon Border in MainWindow.xaml) so the picture's corners follow the physical
            // display key's curved bezel instead of poking out square underneath it.
            // NOTE: ClipToBounds only clips to the plain rectangular bounds, NOT to
            // CornerRadius (that only shapes a Border's own Background/BorderBrush painting,
            // never its children) — an explicit Clip geometry is what actually rounds the
            // Image underneath.
            double ndkIconSize = NdkBtnSize - 4;
            var iconBorder = new Border
            {
                Width = ndkIconSize,
                Height = ndkIconSize,
                Clip = new RectangleGeometry(new Rect(0, 0, ndkIconSize, ndkIconSize), 5, 5),
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center,
                Child = img,
            };

            var label = new TextBlock
            {
                Text = $"D{i + 1}",
                Foreground = Brushes.White,
                FontSize = 8,
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Bottom,
                Opacity = 0.5,
            };

            var grid = new Grid();
            grid.Children.Add(iconBorder);
            grid.Children.Add(label);

            var btn = new Button
            {
                Width = NdkBtnSize,
                Height = NdkBtnSize,
                Content = grid,
                Background = bgBrush,
                BorderBrush = s_ndkBorderBrush,
                BorderThickness = new Thickness(1),
                Padding = new Thickness(2),
                Cursor = Cursors.Hand,
                Tag = keyIndex,
                ToolTip = $"Display Key {i + 1} (click: configure image + action)",
                ContextMenu = BuildNdkContextMenu(),
            };

            btn.Click += NdkButton_Click;
            btn.AllowDrop = true;
            btn.PreviewMouseLeftButtonDown += NdkButton_PreviewMouseLeftButtonDown;
            btn.PreviewMouseMove += NdkButton_PreviewMouseMove;
            btn.DragEnter += NdkButton_DragEnter;
            btn.DragLeave += NdkButton_DragLeave;
            btn.Drop += NdkButton_Drop;

            Canvas.SetLeft(btn, startX + i * (NdkBtnSize + gap));
            Canvas.SetTop(btn, startY);
            CvsEvNumpad.Children.Add(btn);
            _ndkButtons[i] = btn;
        }

        // Load saved state
        LoadNdkState();
    }

    // ─────────────────────── Persistence ───────────────────────

    /// <summary>(Re)loads the 4 NDK buttons' thumbnails/actions for the CURRENT Everest
    /// profile (<see cref="EvCurrentProfile"/>) — called at startup and every time
    /// <see cref="ReloadEverestProfile"/> switches profile. No hardware I/O: the pictures
    /// were already pushed to that profile's firmware slot whenever they were assigned
    /// (see <see cref="UploadNdkImage"/>), so a profile switch only needs to refresh what
    /// the on-screen buttons display, matching what's actually resident on the device.
    /// Guarded for the one call before <see cref="InitNumpadDisplayKeys"/> has built the
    /// buttons yet (InitEverestModule's ReloadEverestProfile runs first).</summary>
    private void LoadNdkState()
    {
        if (_ndkButtons[0] is null) return;
        int profile = EvCurrentProfile();
        for (int i = 0; i < NdkCount; i++)
        {
            _ndkImagePaths[i] = _evStore.GetSetting($"ndk.{profile}.{i}.imagePath");
            _ndkActions[i] = (
                _evStore.GetSetting($"ndk.{profile}.{i}.actionType"),
                _evStore.GetSetting($"ndk.{profile}.{i}.actionValue")
            );
            _ndkIconSpecs[i] = _evStore.GetSetting($"ndk.{profile}.{i}.iconSpec");

            if (!string.IsNullOrEmpty(_ndkImagePaths[i]) && File.Exists(_ndkImagePaths[i]))
                NdkSetThumbnail(i, _ndkImagePaths[i]!);
            else
                NdkClearThumbnail(i);
        }
    }

    /// <summary>Persists display key <paramref name="index"/>'s image/action for the
    /// CURRENT Everest profile.</summary>
    private void SaveNdkKey(int index)
    {
        int profile = EvCurrentProfile();
        _evStore.SetSetting($"ndk.{profile}.{index}.imagePath", _ndkImagePaths[index] ?? "");
        _evStore.SetSetting($"ndk.{profile}.{index}.actionType", _ndkActions[index].Type ?? "");
        _evStore.SetSetting($"ndk.{profile}.{index}.actionValue", _ndkActions[index].Value ?? "");
        _evStore.SetSetting($"ndk.{profile}.{index}.iconSpec", _ndkIconSpecs[index] ?? "");
    }

    // ─────────────────────── Thumbnail ───────────────────────

    private void NdkSetThumbnail(int index, string imagePath)
    {
        try
        {
            // Load from bytes into a MemoryStream, NOT BitmapImage.UriSource: every NDK
            // slot always reuses the same fixed filename (ndk_{index}.png, whether written
            // by XML import, BC-DB import, or NdkApplyImage), and WPF's imaging pipeline
            // caches a UriSource-loaded BitmapImage by that URI — re-importing/overwriting
            // the same file left the canvas thumbnail showing the stale (or, after a prior
            // failed load, blank) cached bitmap instead of the new content, even though
            // NdkKeyConfigDialog's own preview (RefreshImagePreview, same byte-stream
            // approach) showed the correct new icon from the very same path. Mirrors that
            // dialog's loading code exactly so both stay in sync.
            byte[] bytes = File.ReadAllBytes(imagePath);
            using var ms = new MemoryStream(bytes);
            var bi = new BitmapImage();
            bi.BeginInit();
            bi.StreamSource = ms;
            bi.DecodePixelWidth = 72;
            bi.CacheOption = BitmapCacheOption.OnLoad;
            bi.EndInit();
            bi.Freeze();

            if (_ndkButtons[index].Content is Grid g && g.Children[0] is Border { Child: Image img })
            {
                img.Source = bi;
                // Hide the "D1" label
                if (g.Children[1] is TextBlock tb)
                    tb.Visibility = Visibility.Collapsed;
            }
        }
        catch { /* invalid image */ }
    }

    private void NdkClearThumbnail(int index)
    {
        if (_ndkButtons[index].Content is Grid g && g.Children[0] is Border { Child: Image img })
        {
            img.Source = null;
            if (g.Children[1] is TextBlock tb)
            {
                tb.Visibility = Visibility.Visible;
                tb.Text = $"D{index + 1}";
            }
        }
    }

    // ─────────────────────── Click: unified image + action dialog ───────────────────────

    private void NdkButton_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button { Tag: int keyIndex }) return;
        ConfigureNdkKey(keyIndex);
    }

    /// <summary>
    /// Opens the unified image+action dialog for display key <paramref name="keyIndex"/>
    /// and applies the result. Shared by the canvas display-key button (above) and by
    /// LvEvKeys's "Configure" button once an NDK entry appears in that same mapped-keys
    /// list (see MainWindow.Everest.cs's EvAddNdkEntriesToKeyList/BtnEvConfig_Click) —
    /// both surfaces edit the same underlying state, so both must refresh the list.
    /// </summary>
    private void ConfigureNdkKey(int keyIndex)
    {
        var dlg = new NdkKeyConfigDialog(
            keyIndex, _ndkImagePaths[keyIndex], _ndkActions[keyIndex].Type, _ndkActions[keyIndex].Value,
            _evActionHost, _ndkIconSpecs[keyIndex])
        { Owner = this };
        if (dlg.ShowDialog() != true) return;

        _ndkActions[keyIndex] = (dlg.ActionType, dlg.ActionValue);
        _ndkIconSpecs[keyIndex] = dlg.IconSpecJson;

        if (dlg.ImageChanged)
        {
            if (!string.IsNullOrEmpty(dlg.NewImagePath) && File.Exists(dlg.NewImagePath))
            {
                NdkApplyImage(keyIndex, dlg.NewImagePath!);
            }
            else if (dlg.NewImagePath is null)
            {
                _ndkImagePaths[keyIndex] = null;
                NdkClearThumbnail(keyIndex);
                NdkClearDeviceImage(keyIndex);   // blank the physical key too, not just the UI
            }
        }

        SaveNdkKey(keyIndex);
        EvRefreshNdkInKeyList();
        // Push the (possibly changed) action binding into the firmware so its default
        // action stops firing on this key — see EvSyncNdkBindingsToFw (MainWindow.Everest.cs).
        // Explicit assignment: always re-write this key's binding, even if the marker says
        // it is unchanged (the firmware may have been reset behind K2's back).
        // Always written right away behind the wait overlay — also when only the icon
        // changed (it used to be deferred silently in the background), so the user sees
        // a consistent "please wait" for every display-key edit.
        _ndkBindWrittenThisSession.Remove((EvCurrentProfile(), keyIndex));
        EvSyncNdkBindingsToFw(EvCurrentProfile(), Loc.Get("hw_busy_ndk_saving"));
        LogEverest($"[NDK] key={keyIndex} <- action={dlg.ActionType ?? "none"}, image {(dlg.ImageChanged ? "changed" : "unchanged")}");
    }

    // ─────────────────────── Drag & drop: swap two display keys ───────────────────────

    private void NdkButton_PreviewMouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        _ndkDragStartPoint = e.GetPosition(null);
        _ndkDragCandidate = (sender as Button)?.Tag as int?;
    }

    private void NdkButton_PreviewMouseMove(object sender, MouseEventArgs e)
    {
        if (e.LeftButton != MouseButtonState.Pressed || _ndkDragCandidate is not int keyIndex) return;
        bool hasContent = _ndkActions[keyIndex].Type is not null || !string.IsNullOrEmpty(_ndkImagePaths[keyIndex]);
        if (!hasContent)
        {
            _ndkDragCandidate = null;
            return;
        }
        if (!DragDropHelper.ExceedsDragThreshold(_ndkDragStartPoint, e.GetPosition(null))) return;

        _ndkDragCandidate = null;
        DragDrop.DoDragDrop((Button)sender, new DataObject(NdkDragFormat, keyIndex), DragDropEffects.Move);
    }

    private void NdkButton_DragEnter(object sender, DragEventArgs e)
    {
        bool ok = e.Data.GetDataPresent(NdkDragFormat);
        e.Effects = ok ? DragDropEffects.Move : DragDropEffects.None;
        if (ok && sender is Button btn) DragDropHelper.SetDropTargetHighlight(btn, true);
    }

    private void NdkButton_DragLeave(object sender, DragEventArgs e)
    {
        if (sender is Button btn) DragDropHelper.SetDropTargetHighlight(btn, false);
    }

    private void NdkButton_Drop(object sender, DragEventArgs e)
    {
        if (sender is Button btn) DragDropHelper.SetDropTargetHighlight(btn, false);
        if (sender is not Button { Tag: int targetIndex }) return;
        if (!e.Data.GetDataPresent(NdkDragFormat)) return;

        int sourceIndex = (int)e.Data.GetData(NdkDragFormat);
        if (sourceIndex == targetIndex) return;

        (_ndkActions[sourceIndex], _ndkActions[targetIndex])       = (_ndkActions[targetIndex], _ndkActions[sourceIndex]);
        (_ndkImagePaths[sourceIndex], _ndkImagePaths[targetIndex]) = (_ndkImagePaths[targetIndex], _ndkImagePaths[sourceIndex]);
        (_ndkIconSpecs[sourceIndex], _ndkIconSpecs[targetIndex])   = (_ndkIconSpecs[targetIndex], _ndkIconSpecs[sourceIndex]);

        NdkRefreshAfterSwap(sourceIndex);
        NdkRefreshAfterSwap(targetIndex);
        EvRefreshNdkInKeyList();
        EvSyncNdkBindingsToFw();

        LogEverest($"[NDK] swapped key={sourceIndex} <-> key={targetIndex}");
    }

    /// <summary>Refreshes the on-screen thumbnail and persists a display key after its
    /// entry in <see cref="_ndkImagePaths"/>/<see cref="_ndkActions"/> was swapped
    /// locally. Re-uploads the image to hardware (if any and the device is connected)
    /// since each display key's picture actually lives in the keyboard's firmware,
    /// keyed by key index — a local-only swap would leave the physical device showing
    /// the pre-swap pictures.</summary>
    private void NdkRefreshAfterSwap(int index)
    {
        string? path = _ndkImagePaths[index];
        if (!string.IsNullOrEmpty(path) && File.Exists(path))
        {
            if (_everest.IsOpen)
                NdkApplyImage(index, path); // re-uploads, sets thumbnail + persists on success
            else
            {
                NdkSetThumbnail(index, path);
                SaveNdkKey(index);
            }
        }
        else
        {
            NdkClearThumbnail(index);
            SaveNdkKey(index);
            // The swap left this key EMPTY: restore the physical key's default artwork
            // and mode too — a local-only clear would leave the pre-swap picture (and a
            // stale firmware binding) on the device.
            NdkClearDeviceImage(index);
        }
    }

    /// <summary>
    /// Retries a single NDK hardware write (picture upload or reset) up to
    /// <paramref name="maxAttempts"/> times, <paramref name="delayMs"/> apart — the
    /// firmware rejects a new StartPicUpdate/reset for several seconds after the
    /// previous one (see <see cref="UploadNdkImage"/>). Originally only the bulk push
    /// (<see cref="EvUploadNdkImages"/>) retried; a single manual edit
    /// (<see cref="NdkApplyImage"/>/<see cref="NdkClearDeviceImage"/>) assumed "human
    /// actions are naturally paced" and never did, which silently failed with no
    /// error shown whenever the user touched more than one display key in a short
    /// session, or edited one right after an import/reconnect that was still busy
    /// pushing pictures (user report 2026-07-29: "carica icona, sulla tastiera non
    /// carica" / "remove image, non rimuove nulla").
    /// </summary>
    private static bool RetryNdkWrite(Func<bool> attempt, int maxAttempts = 10, int delayMs = 2000)
    {
        bool ok = false;
        for (int i = 0; i < maxAttempts && !ok; i++)
        {
            if (i > 0) System.Threading.Thread.Sleep(delayMs);
            ok = attempt();
        }
        return ok;
    }

    /// <summary>
    /// Uploads <paramref name="imagePath"/> (already 72×72 — either user-cropped or
    /// auto-generated, both via <see cref="NdkKeyConfigDialog"/>) to display key
    /// <paramref name="keyIndex"/> of the CURRENT Everest profile, persists it, and
    /// refreshes the thumbnail. <see cref="EverestSdkNative.StartPicUpdate"/> is
    /// synchronous and takes ~2s (confirmed via USB capture, K2/_reference/usb_dumps,
    /// 2026-07-16), so a full-window "please wait" overlay (<see cref="RunHwBusy"/>) is
    /// shown for the duration — mirrors Base Camp, which blocks its own UI the same way
    /// while pushing NDK/Display Dial pictures. Retried via <see cref="RetryNdkWrite"/>:
    /// see that method's doc comment for why a single attempt isn't reliable.
    /// </summary>
    private void NdkApplyImage(int keyIndex, string imagePath)
    {
        if (_everest is null || !_everest.IsOpen)
        {
            LogEverest("[NDK] Everest not connected.");
            return;
        }

        int profile = EvCurrentProfile();
        NdkSetButtonsEnabled(false);
        _ndkUploadBusy = true;
        try
        {
            bool ok = RunHwBusy(Loc.Get("hw_busy_ndk_saving"), () =>
            {
                // Never start a picture transfer on top of a pending debounced SaveFlash —
                // the firmware answers nothing while it writes flash (see
                // EverestService.FlushSaveFlash).
                _everest.FlushSaveFlash();
                return RetryNdkWrite(() => UploadNdkImage(keyIndex, imagePath, profile));
            });
            if (ok)
            {
                _ndkImagePaths[keyIndex] = imagePath;
                NdkSetThumbnail(keyIndex, imagePath);
                SaveNdkKey(keyIndex);
                // Flash now holds a custom picture: clear the "flashOk" reset marker
                // (see MainWindow.Everest.cs's EvResetEmptyNdkSlots).
                _evStore.SetSetting($"ndk.{profile}.{keyIndex}.flashOk", "");

                // Update SetDisplayKeyPic to show the new image
                NdkRefreshDevicePicSlots();
            }
        }
        finally
        {
            NdkSetButtonsEnabled(true);
            // The firmware reports the numpad/dock as unplugged (byNumpadPlug/byMMDockPlug
            // == 0) while it's busy writing the new NDK picture to flash — UpdateKeyboardLayout
            // (MainWindow.Layout.cs) was suppressed for the duration (_ndkUploadBusy), so it
            // never acted on that transient reading. Run it once now that the write settled to
            // pick up the real state (also catches an actual unplug that happened meanwhile).
            _ndkUploadBusy = false;
            UpdateKeyboardLayout();
            // The flash write appears to leave color streaming off (see doc comment on
            // EvReArmColorStreamAfterFlashWrite) — without this the on-screen LED preview
            // freezes at whatever it last showed before the upload started.
            EvReArmColorStreamAfterFlashWrite();
        }
    }

    /// <summary>
    /// Uploads <paramref name="imagePath"/> to display key <paramref name="keyIndex"/> of
    /// firmware profile <paramref name="profile"/> (1..5). Wire mapping confirmed via USB
    /// capture while sniffing real Base Camp (K2/_reference/usb_dumps/evicone.pcapng,
    /// 2026-07-16): the SDK's <c>StartPicUpdate</c> header encodes
    /// <c>byTargetPic = firmware profile number</c>, NOT the key index as originally
    /// guessed — a single manual D1 upload used targetPic=01 (profile 1 was active), while
    /// loading profile 2's 4 icons used targetPic=02 constant with byTargetSubItem=0..3 as
    /// the key index. This is also why switching the active firmware profile is instant on
    /// real hardware: each profile's 4 pictures live in its own flash slot, so nothing needs
    /// re-transferring on switch — only on an actual edit, which is what this method is for.
    /// Shared by <see cref="NdkApplyImage"/> (single-key edit, current profile) and
    /// <see cref="EvUploadNdkImages"/> (re-sync on fresh device connect, see
    /// MainWindow.Everest.cs). Does not touch <see cref="_ndkImagePaths"/>/UI state; the
    /// caller decides what to do with the result. Runs off the UI thread (see
    /// <see cref="RunHwBusy"/>), so logging goes through <see cref="LogEverestSafe"/>.
    /// </summary>
    private bool UploadNdkImage(int keyIndex, string imagePath, int profile)
    {
        bool ok = _everest.UploadNumpadImage(imagePath, keyIndex, picSlot: (byte)profile);
        // Remember when the flash was last written: StartPicUpdate returns instantly but
        // the firmware keeps writing for several seconds, silently dropping commands it
        // acks in that window — EvResetEmptyNdkSlots (MainWindow.Everest.cs) uses this to
        // avoid trusting (and caching) reset outcomes issued too close to an upload.
        if (ok) System.Threading.Interlocked.Exchange(ref _evNdkFlashWriteTicks, DateTime.UtcNow.Ticks);
        LogEverestSafe($"[NDK] Upload profile={profile} key={keyIndex} -> {(ok ? "OK" : "FAIL")}");
        return ok;
    }

    /// <summary>UTC ticks of the last successful NDK picture flash write — written from
    /// RunHwBusy's background thread, hence Interlocked (see <see cref="UploadNdkImage"/>).</summary>
    private long _evNdkFlashWriteTicks;

    /// <summary>Set while <see cref="NdkApplyImage"/> is writing a picture to the device —
    /// <see cref="UpdateKeyboardLayout"/> (MainWindow.Layout.cs) skips its poll-driven
    /// numpad/dock visibility update during this window, since the firmware transiently
    /// reports both as unplugged while busy with the flash write, which would otherwise
    /// flicker them out of the UI until the next successful poll.</summary>
    private bool _ndkUploadBusy;

    /// <summary>Enables/disables all 4 NDK buttons while a hardware reload is in flight,
    /// so the user can't queue up another upload before the previous one (and its
    /// device-side pic-slot refresh) has actually settled.</summary>
    private void NdkSetButtonsEnabled(bool enabled)
    {
        foreach (var btn in _ndkButtons)
            if (btn is not null) btn.IsEnabled = enabled;
    }

    /// <summary>Sends SetDisplayKeyPic with the current slots.</summary>
    private void NdkRefreshDevicePicSlots()
    {
        if (_everest is null || !_everest.IsOpen) return;
        // Simple slot mapping: key index = pic index
        _everest.SetDisplayKeyPic(0, 1, 2, 3);
    }

    // ─────────────────────── Context menu ───────────────────────

    private ContextMenu BuildNdkContextMenu()
    {
        var menu = new ContextMenu();

        var miRa = new MenuItem { Header = Loc.Get("dp_remove_action") };
        miRa.Click += NdkMnuRemoveAction_Click;
        var miCopy = new MenuItem { Header = Loc.Get("act_copy_action") };
        miCopy.Click += NdkMnuCopyAction_Click;
        var miCut = new MenuItem { Header = Loc.Get("act_cut_action") };
        miCut.Click += NdkMnuCutAction_Click;
        var miPaste = new MenuItem { Header = Loc.Get("act_paste_action") };
        miPaste.Click += NdkMnuPasteAction_Click;

        menu.Items.Add(miRa);
        menu.Items.Add(new Separator());
        menu.Items.Add(miCopy);
        menu.Items.Add(miCut);
        menu.Items.Add(miPaste);
        return menu;
    }

    /// <summary>Icon size for a numpad display key (72×72 — matches <c>NdkKeyConfigDialog</c>'s
    /// own constant) and the cache folder for a default icon generated at paste time — same
    /// root <see cref="NdkKeyConfigDialog"/>'s own auto-icon cache uses, just a simpler
    /// (unstyled) cache key, so the two never collide.</summary>
    private const int NdkIconSize = 72;

    private static string NdkAutoIconCachePath(string kind, string sourceValue)
    {
        string cacheRoot = Path.Combine(K2Paths.For("K2.App"), "auto_icons");
        Directory.CreateDirectory(cacheRoot);
        byte[] hash = System.Security.Cryptography.SHA1.HashData(
            System.Text.Encoding.UTF8.GetBytes($"{kind}|{sourceValue}|{NdkIconSize}"));
        return Path.Combine(cacheRoot, Convert.ToHexString(hash).ToLowerInvariant() + $"_{kind}_paste.png");
    }

    /// <summary>Copies this display key's action — plus its picture (see
    /// <see cref="K2.Core.Services.ActionClipboard"/>) — to the app-wide clipboard; a target
    /// key with no picture of its own adopts a copy of it at paste time, or falls back to a
    /// fresh default icon (see <see cref="NdkMnuPasteAction_Click"/>).</summary>
    private void NdkMnuCopyAction_Click(object sender, RoutedEventArgs e)
    {
        int index = NdkIndexFromMenu(sender);
        if (index < 0) return;
        K2.Core.Services.ActionClipboard.Copy(_ndkActions[index].Type, _ndkActions[index].Value,
            _ndkImagePaths[index], _ndkIconSpecs[index]);
    }

    private void NdkMnuCutAction_Click(object sender, RoutedEventArgs e)
    {
        int index = NdkIndexFromMenu(sender);
        if (index < 0) return;
        K2.Core.Services.ActionClipboard.Copy(_ndkActions[index].Type, _ndkActions[index].Value,
            _ndkImagePaths[index], _ndkIconSpecs[index]);
        ClearNdkKey(index);
    }

    /// <summary>Pastes the clipboard's action onto this display key — rejected (with an error)
    /// for a DisplayPad-page action (see <see cref="K2.Core.Services.ActionClipboard.CanPasteOn"/>).
    /// When the key has no picture yet, generates the action's default icon
    /// (<see cref="K2.Core.Services.ActionIconFallback"/>) and uploads it, same as a freshly
    /// configured key gets from <see cref="NdkKeyConfigDialog"/>.</summary>
    private void NdkMnuPasteAction_Click(object sender, RoutedEventArgs e)
    {
        int index = NdkIndexFromMenu(sender);
        if (index < 0) return;
        NdkPasteActionByIndex(index);
    }

    /// <summary>Shared tail of <see cref="NdkMnuPasteAction_Click"/> (from the display key's
    /// own context menu) and <c>MainWindow.Everest.cs</c>'s <c>BtnEvPaste_Click</c> (from the
    /// mapped-keys list, which mixes NDK entries in alongside regular keys — see
    /// <see cref="EverestKey.NdkIndex"/>).</summary>
    private void NdkPasteActionByIndex(int index)
    {
        if (!K2.Core.Services.ActionClipboard.HasContent) return;
        if (!K2.Core.Services.ActionClipboard.CanPasteOn(_evActionHost))
        {
            K2.Core.Services.ActionClipboard.ShowPasteUnsupportedError(this);
            return;
        }

        _ndkActions[index] = (K2.Core.Services.ActionClipboard.ActionType, K2.Core.Services.ActionClipboard.ActionValue);

        bool hasImage = !string.IsNullOrEmpty(_ndkImagePaths[index]) && File.Exists(_ndkImagePaths[index]);
        if (!hasImage)
        {
            // Prefer a private copy of the source key's own picture (custom image, or a
            // default icon ActionIconFallback can't regenerate — e.g. dp_emojibrowser);
            // fall back to generating the action's default icon. New filename per paste,
            // original extension preserved.
            string? adopted = null;
            if (K2.Core.Services.ActionClipboard.HasImage)
            {
                try
                {
                    string cacheRoot = Path.Combine(K2Paths.For("K2.App"), "auto_icons");
                    Directory.CreateDirectory(cacheRoot);
                    string ext = Path.GetExtension(K2.Core.Services.ActionClipboard.ImagePath!);
                    if (string.IsNullOrEmpty(ext)) ext = ".png";
                    adopted = Path.Combine(cacheRoot, $"ndk_paste_{Guid.NewGuid():N}{ext}");
                    File.Copy(K2.Core.Services.ActionClipboard.ImagePath!, adopted);
                    _ndkIconSpecs[index] = K2.Core.Services.ActionClipboard.IconSpecJson;
                }
                catch (Exception ex) { LogEverest($"[NDK] paste picture copy failed: {ex.Message}"); adopted = null; }
            }

            string dest = adopted ?? NdkAutoIconCachePath(K2.Core.Services.ActionClipboard.ActionType!, K2.Core.Services.ActionClipboard.ActionValue ?? "");
            if (adopted is not null || K2.Core.Services.ActionIconFallback.TryGenerate(
                    K2.Core.Services.ActionClipboard.ActionType, K2.Core.Services.ActionClipboard.ActionValue, NdkIconSize, dest))
            {
                if (_everest.IsOpen)
                    NdkApplyImage(index, dest);
                else
                {
                    // Offline: no upload possible (NdkApplyImage bails without one), but still
                    // adopt the picture locally so the thumbnail/state aren't left out of sync
                    // with the action — a reconnect resyncs it like any other pending change
                    // (see EvUploadNdkImages).
                    _ndkImagePaths[index] = dest;
                    NdkSetThumbnail(index, dest);
                }
            }
        }

        SaveNdkKey(index);
        EvRefreshNdkInKeyList();
        EvSyncNdkBindingsToFw();
        LogEverest($"[NDK] key={index} <- pasted action");
    }

    private static int NdkIndexFromMenu(object sender) =>
        sender is MenuItem mi && mi.Parent is ContextMenu cm
            && cm.PlacementTarget is Button { Tag: int idx } ? idx : -1;

    // ─────────────────────── Physical press → execution ───────────────────────

    /// <summary>Wired from InitEverestModule to EverestService.NumpadButtonEvent — the 4
    /// display buttons (D1-D4) are decoded straight off the native HID wire (wire byte 42,
    /// see EverestHidNative.Pad.DecodeNumpadButtons), giving an already-resolved 0-3 button
    /// index with no matrixId translation needed. An earlier attempt routed this through the
    /// SDKDLL KEY_CALLBACK/wMatrix path (matrixId capture, mirroring the dock/crown slots)
    /// but that event never fires: AppSettings.EverestNativeEngine is hardcoded true, so
    /// EverestService.Open() always takes the native-HID branch and never calls
    /// SetKeyCallBack at all (confirmed by user report 2026-07-19: capture never triggered).</summary>
    private void OnEverestNumpadButton(object? sender, (int Button, bool Pressed) e)
    {
        Dispatcher.BeginInvoke(() =>
        {
            NdkHighlightButton(e.Button, e.Pressed);
            if (e.Pressed) HandleNumpadDisplayKeyPress(e.Button);
        });
    }

    /// <summary>Physical-press highlight for a display key — user request 2026-07-27,
    /// mirroring the regular keyboard's press flash but as a glowing FRAME only (border +
    /// outer glow), never the Background: unlike a plain keyboard key, D1-D4 show the
    /// user's own uploaded picture, and filling Background would cover it. Safe to touch
    /// BorderBrush/Effect directly (real local values, no SetCurrentValue dance needed):
    /// nothing else in the NDK system (keycap appearance, LED preview) ever writes to
    /// these buttons' Border/Effect properties, so there's no MacroPad-style "stuck"
    /// hazard here.</summary>
    private void NdkHighlightButton(int keyIndex, bool pressed)
    {
        if (keyIndex < 0 || keyIndex >= NdkCount) return;
        var btn = _ndkButtons[keyIndex];
        if (btn is null) return;

        if (pressed)
        {
            btn.BorderBrush = s_ndkPressBorderBrush;
            btn.BorderThickness = new Thickness(2);
            btn.Effect = new System.Windows.Media.Effects.DropShadowEffect
            {
                Color = Color.FromRgb(0x90, 0x00, 0x00),
                BlurRadius = 10,
                ShadowDepth = 0,
                Opacity = 0.9,
            };
        }
        else
        {
            btn.BorderBrush = s_ndkBorderBrush;
            btn.BorderThickness = new Thickness(1);
            btn.Effect = null;
        }
    }

    /// <summary>Removing the action also clears the key's picture — same behavior as
    /// the unified config dialog's "Remove action" button.</summary>
    private void NdkMnuRemoveAction_Click(object sender, RoutedEventArgs e)
    {
        int idx = NdkIndexFromMenu(sender);
        if (idx < 0) return;
        ClearNdkKey(idx);
    }

    /// <summary>Clears display key <paramref name="idx"/>'s action and icon. Shared by
    /// the canvas context menu (above) and LvEvKeys's "Remove" button for an NDK entry
    /// (see BtnEvRemove_Click in MainWindow.Everest.cs).</summary>
    private void ClearNdkKey(int idx)
    {
        _ndkActions[idx] = (null, null);
        _ndkImagePaths[idx] = null;
        _ndkIconSpecs[idx] = null;
        NdkClearThumbnail(idx);
        SaveNdkKey(idx);
        EvRefreshNdkInKeyList();
        NdkClearDeviceImage(idx);
        LogEverest($"[NDK] key={idx} action removed");
    }

    /// <summary>Blanks display key <paramref name="idx"/> on the PHYSICAL device (solid
    /// black — see EverestService.ClearNumpadImage for why not the factory artwork) so a
    /// removed icon doesn't stay visible on the keyboard forever (user report 2026-07-19).
    /// Same busy-overlay/flag dance as <see cref="NdkApplyImage"/> — this is a flash write
    /// like any other picture upload.</summary>
    private void NdkClearDeviceImage(int idx)
    {
        if (_everest is null || !_everest.IsOpen) return;

        int profile = EvCurrentProfile();
        NdkSetButtonsEnabled(false);
        _ndkUploadBusy = true;
        try
        {
            bool ok = RunHwBusy(Loc.Get("hw_busy_clearing_image"), () =>
            {
                _everest.FlushSaveFlash();   // see NdkApplyImage
                return RetryNdkWrite(() => _everest.ClearNumpadImage(idx, (byte)profile));
            });
            // Successful reset = flash back to factory artwork for this key: remember it
            // so EvResetEmptyNdkSlots (MainWindow.Everest.cs) doesn't redo it on the next
            // profile switch. Only cache the marker outside the post-upload busy window,
            // where an acked reset may have been silently dropped (see that method's
            // calm-window comment).
            long last = System.Threading.Interlocked.Read(ref _evNdkFlashWriteTicks);
            bool calm = (DateTime.UtcNow - new DateTime(last, DateTimeKind.Utc)) > TimeSpan.FromSeconds(15);
            if (ok && calm) _evStore.SetSetting($"ndk.{profile}.{idx}.flashOk", "1");
            // The reset's 14 20 FF framing also puts the key back in DEFAULT mode,
            // wiping any firmware action binding: forget what we last wrote so a future
            // re-assign rewrites it (see EvSyncNdkBindingsToFw).
            if (ok) _evStore.SetSetting($"ndk.{profile}.{idx}.fwBind", "");
        }
        finally
        {
            NdkSetButtonsEnabled(true);
            _ndkUploadBusy = false;
            UpdateKeyboardLayout();
            EvReArmColorStreamAfterFlashWrite();
        }
    }

    // ─────────────────────── Display key action execution ───────────────────────

    /// <summary>
    /// Called from the SDK callback when a numpad display key is pressed.
    /// The matrixId for display keys is typically 0xF0-0xF3 (to be verified).
    /// </summary>
    internal void HandleNumpadDisplayKeyPress(int keyIndex)
    {
        if (keyIndex < 0 || keyIndex >= NdkCount) return;

        var (aType, aValue) = _ndkActions[keyIndex];
        if (aType is null) return;

        // Execute via the same action engine used for keyboard/DisplayPad
        if (_evEngine is not null)
        {
            LogEverest($"[NDK] executing action key={keyIndex}: {aType}");
            _evEngine.Execute(aType, aValue, buttonIndex: keyIndex);
        }
    }
}
