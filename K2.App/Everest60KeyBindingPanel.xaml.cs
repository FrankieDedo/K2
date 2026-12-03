using System.Collections.Generic;
using System.Collections.ObjectModel;
using System;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using K2.App.Models;
using K2.App.Services;
using K2.Core;

namespace K2.App;

/// <summary>
/// Key Binding section content for the Everest 60 tab — see
/// Everest60KeyBindingPanel.xaml for the architecture note. As of 2026-07-14
/// (second pass, on explicit user request) this is no longer a raw firmware
/// remap: it's a K2Action like Everest Max/MacroPad/DisplayPad, using the
/// SAME <see cref="ButtonActionDialog"/> and the same action catalog, routed
/// through <see cref="Ev60ActionHost"/>/<see cref="ButtonActionEngine"/>
/// (owned by MainWindow.Everest60.cs, same split as MainWindow.Everest.cs's
/// _evActionHost/_evEngine). This panel owns the key list/lookup (mirroring
/// MainWindow.Everest.cs's _evKeys/_evByMatrix) since it's the one with the
/// UI (list + Configure/Remove); MainWindow.Everest60.cs reads it via
/// <see cref="Keys"/>/<see cref="ByLed"/> to implement the IActionHost
/// delegates and to execute an action when the physical key's SDK callback
/// fires (see MainWindow.Everest60.cs's OnEv60Key).
/// </summary>
public partial class Everest60KeyBindingPanel : UserControl
{
    private Action<string> _log = _ => { };
    private IActionHost? _actionHost;

    /// <summary>Device-side push for a numpad key's binding, set once from
    /// MainWindow.Everest60.cs via <see cref="SetNumpadDevicePush"/> — kept as
    /// injected delegates (same style as <see cref="Ev60ActionHost"/>'s
    /// constructor) rather than a direct <c>Everest60Service</c> reference, so
    /// this panel stays a plain list/dialog owner. See
    /// <see cref="Everest60Protocol.NumpadKeyBinding"/> for the protocol and
    /// why the write doesn't need to carry real meaning to Base Camp.</summary>
    private Action<int, string>? _writeNumpadBinding;
    private Action<int>? _unassignNumpadBinding;

    /// <summary>Injected by MainWindow.Everest60.cs: called after any change to the key
    /// list so the firmware's disabled main-board keys can be reconciled (see
    /// <c>PushEv60DisabledKeysToDevice</c>). Main-board bindings otherwise never touch
    /// the device — "disable" is the sole exception, since nothing host-side can stop
    /// the keyboard from typing.</summary>
    private Action? _reconcileDisabledKeys;

    internal void SetMainBoardDisablePush(Action reconcile) => _reconcileDisabledKeys = reconcile;

    /// <summary>Injected by MainWindow.Everest60.cs: puts a main-board key back to its factory
    /// function in the keyboard, whoever remapped it (Base Camp included). Invoked when a key is
    /// left with no action, which is how the user asks for "A types A again".</summary>
    private Action<int>? _restoreMainKey;

    internal void SetMainKeyFactoryRestore(Action<int> restore) => _restoreMainKey = restore;

    internal void SetNumpadDevicePush(Action<int, string> writeBinding, Action<int> unassignBinding)
    {
        _writeNumpadBinding = writeBinding;
        _unassignNumpadBinding = unassignBinding;
    }

    /// <summary>Profile persistence — set once from Init, same pattern as
    /// Everest60RgbPanel._ev60Store/_ev60Slot.</summary>
    private Everest60Store? _ev60Store;
    private Func<int>? _ev60Slot;
    private Func<KeyboardLayoutType>? _ev60Layout;
    private int CurrentSlot => _ev60Slot?.Invoke() ?? 1;

    private readonly ObservableCollection<Ev60Key> _keys = new();
    private readonly Dictionary<int, Ev60Key> _byLed = new();

    /// <summary>Every key currently in the profile's list (only keys with an
    /// assigned action — unmapped board keys aren't tracked), for
    /// Ev60ActionHost.GetButtons.</summary>
    internal IReadOnlyList<Ev60Key> Keys => _keys;

    internal Ev60Key? ByLed(int ledIndex) => _byLed.TryGetValue(ledIndex, out var k) ? k : null;

    /// <summary>The key list is about to be rebuilt: indices handed to the action engine (see
    /// <see cref="IndexOf"/>) stop meaning the same key.</summary>
    internal event Action? KeysReloading;

    internal int IndexOf(Ev60Key key) => _keys.IndexOf(key);

    /// <summary>Board legend for a LED index (0-63) in the current locale layout
    /// (see MainWindow.Everest60.cs's _ev60LayoutType), no hex/raw-index fallback.</summary>
    private string BoardLabelForLed(int ledIndex)
    {
        if (ledIndex >= Everest60Protocol.NumpadLedIndexBase)
        {
            int numpadIndex = ledIndex - Everest60Protocol.NumpadLedIndexBase;
            var numpad = Everest60KeyboardLayout.Numpad;
            if (numpadIndex >= 0 && numpadIndex < numpad.Length)
                return string.IsNullOrEmpty(numpad[numpadIndex].Label) ? $"Numpad {numpadIndex}" : numpad[numpadIndex].Label;
            return $"Numpad {numpadIndex}";
        }

        var layout = _ev60Layout?.Invoke() ?? KeyboardLayoutType.AnsiUs;
        foreach (var kd in Everest60KeyboardLayout.GetMainBoard(layout))
            if (kd.MatrixId == ledIndex) return string.IsNullOrEmpty(kd.Label) ? $"Key {ledIndex}" : kd.Label;
        return $"Key {ledIndex}";
    }

    public Everest60KeyBindingPanel()
    {
        InitializeComponent();
    }

    internal void Init(Everest60Store store, Func<int> currentSlot, Action<string> log, Func<KeyboardLayoutType> currentLayout)
    {
        _ev60Store = store;
        _ev60Slot = currentSlot;
        _ev60Layout = currentLayout;
        _log = log;
        LvEv60Keys.ItemsSource = _keys;
        UpdateListButtons();
    }

    /// <summary>Set once the shared Ev60ActionHost/ButtonActionEngine exist
    /// (constructed after this Init, since the host's delegates need
    /// <see cref="Keys"/> — see MainWindow.Everest60.cs's InitEverest60Module).</summary>
    internal void SetActionHost(IActionHost host) => _actionHost = host;

    /// <summary>Called by MainWindow when a key on the 64-key overlay is
    /// clicked while the Key Binding section is active — same trigger/flow as
    /// Everest Max's EvKeyboardButton_Click: get-or-create the key, open
    /// ButtonActionDialog directly (adding it to the profile list only if the
    /// dialog is actually confirmed with a real action).</summary>
    internal void SelectKey(int ledIndex, string label)
    {
        bool isNewKey = !_byLed.ContainsKey(ledIndex);
        if (!_byLed.TryGetValue(ledIndex, out var key))
        {
            key = new Ev60Key(ledIndex) { Label = label };
            _keys.Add(key);
            _byLed[ledIndex] = key;
            _log($"[KeyBind] new key led={ledIndex} added via overlay click");
        }

        LvEv60Keys.SelectedItem = key;

        var dlg = new ButtonActionDialog(ledIndex, key.ActionType, key.ActionValue, _actionHost)
                  { Owner = Window.GetWindow(this) };
        if (dlg.ShowDialog() != true)
        {
            if (isNewKey && key.ActionType is null)
            {
                _keys.Remove(key);
                _byLed.Remove(ledIndex);
            }
            return;
        }

        key.ActionType  = string.IsNullOrEmpty(dlg.ActionType) || dlg.ActionType == "none"
                          ? null : dlg.ActionType;
        key.ActionValue = key.ActionType is null ? null : dlg.ActionValue;

        PersistOrDiscardKey(key);
    }

    /// <summary>Called by MainWindow when a key on the 17-key numpad accessory
    /// overlay is clicked while the Key Binding section is active — same
    /// flow as <see cref="SelectKey"/>, but stored at
    /// <c>Everest60Protocol.NumpadLedIndexBase + numpadIndex</c> so it can't
    /// collide with a main-board LedIndex in the same store table.
    /// <para><b>Fase 1 only</b> (2026-07-22): the chosen action is persisted
    /// to the profile like any other key, but nothing is written to the
    /// device yet and no physical press will execute it — that needs the
    /// device-side remap write + a press-detection poller, still pending
    /// verification of the real event protocol (see the plan/CHANGELOG).</para>
    /// </summary>
    internal void SelectNumpadKey(int numpadIndex, string label)
    {
        int ledIndex = Everest60Protocol.NumpadLedIndexBase + numpadIndex;
        bool isNewKey = !_byLed.ContainsKey(ledIndex);
        if (!_byLed.TryGetValue(ledIndex, out var key))
        {
            key = new Ev60Key(ledIndex, numpadIndex) { Label = label };
            _keys.Add(key);
            _byLed[ledIndex] = key;
            _log($"[KeyBind] new numpad key idx={numpadIndex} added via overlay click");
        }

        LvEv60Keys.SelectedItem = key;

        var dlg = new ButtonActionDialog(ledIndex, key.ActionType, key.ActionValue, _actionHost)
                  { Owner = Window.GetWindow(this) };
        if (dlg.ShowDialog() != true)
        {
            if (isNewKey && key.ActionType is null)
            {
                _keys.Remove(key);
                _byLed.Remove(ledIndex);
            }
            return;
        }

        key.ActionType  = string.IsNullOrEmpty(dlg.ActionType) || dlg.ActionType == "none"
                          ? null : dlg.ActionType;
        key.ActionValue = key.ActionType is null ? null : dlg.ActionValue;

        PersistOrDiscardKey(key);
    }

    /// <summary>Board LED index → key, creating an empty (no-action) entry if none
    /// exists yet — shared by <see cref="SwapKeys"/> so a drop onto an unmapped key
    /// still has somewhere to land the dragged action.</summary>
    private Ev60Key GetOrCreateKey(int ledIndex, string label)
    {
        if (_byLed.TryGetValue(ledIndex, out var key)) return key;
        int? numpadIndex = ledIndex >= Everest60Protocol.NumpadLedIndexBase
            ? ledIndex - Everest60Protocol.NumpadLedIndexBase : null;
        key = new Ev60Key(ledIndex, numpadIndex) { Label = label };
        _keys.Add(key);
        _byLed[ledIndex] = key;
        return key;
    }

    /// <summary>Swaps the action between two board/numpad keys (drag & drop on the
    /// keyboard overlay, MainWindow.Everest60.cs's Ev60Key*Button_Drop) — mirrors
    /// MainWindow.Keys.cs's KeyButton_Drop (MacroPad). Unlike that dense array, keys
    /// here are sparse (only mapped ones exist in <see cref="_byLed"/>), so an unmapped
    /// target is created on demand via <see cref="GetOrCreateKey"/> and left to be
    /// discarded again by <see cref="PersistOrDiscardKey"/> if it ends up empty.</summary>
    internal void SwapKeys(int ledIndexA, string labelA, int ledIndexB, string labelB)
    {
        if (ledIndexA == ledIndexB) return;
        _byLed.TryGetValue(ledIndexA, out var existingA);
        _byLed.TryGetValue(ledIndexB, out var existingB);
        if (existingA is null && existingB is null) return;

        string? aType = existingA?.ActionType, aValue = existingA?.ActionValue;
        string? bType = existingB?.ActionType, bValue = existingB?.ActionValue;

        var keyA = GetOrCreateKey(ledIndexA, labelA);
        var keyB = GetOrCreateKey(ledIndexB, labelB);

        keyA.ActionType  = bType;
        keyA.ActionValue = bValue;
        keyB.ActionType  = aType;
        keyB.ActionValue = aValue;

        PersistOrDiscardKey(keyA);
        PersistOrDiscardKey(keyB);
        _log($"[KeyBind] swapped key led={ledIndexA} <-> led={ledIndexB}");
    }

    private void UpdateListButtons()
    {
        bool hasSelection = LvEv60Keys.SelectedItem is not null;
        BtnEv60Configure.IsEnabled = hasSelection;
        BtnEv60Remove.IsEnabled = hasSelection;
        BtnEv60Copy.IsEnabled  = hasSelection;
        BtnEv60Cut.IsEnabled   = hasSelection;
        BtnEv60Paste.IsEnabled = hasSelection;
    }

    /// <summary>Copies the selected key's action to the app-wide clipboard (see
    /// <see cref="K2.Core.Services.ActionClipboard"/>) — Everest 60 keys have no picture, so
    /// there's nothing else to copy.</summary>
    private void BtnEv60Copy_Click(object sender, RoutedEventArgs e)
    {
        if (LvEv60Keys.SelectedItem is not Ev60Key key) return;
        K2.Core.Services.ActionClipboard.Copy(key.ActionType, key.ActionValue);
    }

    private void BtnEv60Cut_Click(object sender, RoutedEventArgs e)
    {
        if (LvEv60Keys.SelectedItem is not Ev60Key key) return;
        K2.Core.Services.ActionClipboard.Copy(key.ActionType, key.ActionValue);
        BtnEv60Remove_Click(sender, e);
    }

    /// <summary>Pastes the clipboard's action onto the selected key — rejected (with an error)
    /// for a DisplayPad-page action, which makes no sense here (see
    /// <see cref="K2.Core.Services.ActionClipboard.CanPasteOn"/>).</summary>
    private void BtnEv60Paste_Click(object sender, RoutedEventArgs e)
    {
        if (LvEv60Keys.SelectedItem is not Ev60Key key) return;
        if (!K2.Core.Services.ActionClipboard.HasContent) return;
        if (!K2.Core.Services.ActionClipboard.CanPasteOn(_actionHost))
        {
            K2.Core.Services.ActionClipboard.ShowPasteUnsupportedError(Window.GetWindow(this));
            return;
        }
        key.ActionType  = K2.Core.Services.ActionClipboard.ActionType;
        key.ActionValue = K2.Core.Services.ActionClipboard.ActionValue;
        PersistOrDiscardKey(key);
    }

    private void LvEv60Keys_SelectionChanged(object sender, SelectionChangedEventArgs e) => UpdateListButtons();

    private void BtnEv60Configure_Click(object sender, RoutedEventArgs e)
    {
        if (LvEv60Keys.SelectedItem is not Ev60Key key) return;

        var dlg = new ButtonActionDialog(key.LedIndex, key.ActionType, key.ActionValue, _actionHost)
                  { Owner = Window.GetWindow(this) };
        if (dlg.ShowDialog() != true) return;

        key.ActionType  = string.IsNullOrEmpty(dlg.ActionType) || dlg.ActionType == "none"
                          ? null : dlg.ActionType;
        key.ActionValue = key.ActionType is null ? null : dlg.ActionValue;

        PersistOrDiscardKey(key);
    }

    private void BtnEv60Remove_Click(object sender, RoutedEventArgs e)
    {
        if (LvEv60Keys.SelectedItem is not Ev60Key key) return;
        _keys.Remove(key);
        _byLed.Remove(key.LedIndex);
        _ev60Store?.RemoveKey(CurrentSlot, key.LedIndex);
        _log($"[KeyBind] key led={key.LedIndex} removed");
        if (key.NumpadIndex is int npi)
            _unassignNumpadBinding?.Invoke(Everest60RemapData.NumpadDllKeyId[npi]);
        else
            _restoreMainKey?.Invoke(key.LedIndex);
        _reconcileDisabledKeys?.Invoke();
    }

    /// <summary>Persists a key's current action, or — if it has no action assigned —
    /// discards it entirely (list + DB) instead of keeping an empty entry. Mirrors
    /// MainWindow.Everest.cs's EvPersistOrDiscardKey. For a numpad key
    /// (<see cref="Ev60Key.NumpadIndex"/> set) this ALSO pushes the binding to
    /// the physical device (write on save, unassign on empty) — see
    /// <see cref="SetNumpadDevicePush"/>/<c>Everest60Protocol.NumpadKeyBinding</c>.
    /// The main board never needs this: its bindings execute purely in K2
    /// software off the SDK's existing key callback.</summary>
    private void PersistOrDiscardKey(Ev60Key key)
    {
        if (key.ActionType is null)
        {
            _keys.Remove(key);
            _byLed.Remove(key.LedIndex);
            _ev60Store?.RemoveKey(CurrentSlot, key.LedIndex);
            _log($"[KeyBind] key led={key.LedIndex} emptied, removed");
            if (key.NumpadIndex is int npi1)
                _unassignNumpadBinding?.Invoke(Everest60RemapData.NumpadDllKeyId[npi1]);
            else
                _restoreMainKey?.Invoke(key.LedIndex);
        }
        else
        {
            _ev60Store?.SaveKey(new Ev60KeyRecord(CurrentSlot, key.LedIndex, key.Label, key.ActionType, key.ActionValue));
            _log($"[KeyBind] key led={key.LedIndex} <- type={key.ActionType}");
            if (key.NumpadIndex is int npi2)
                _writeNumpadBinding?.Invoke(Everest60RemapData.NumpadDllKeyId[npi2], key.Label);
        }

        _reconcileDisabledKeys?.Invoke();
    }

    /// <summary>Clears every key of this profile (no firmware to reset —
    /// see class doc comment, actions are now software-only). Called by
    /// MainWindow.Everest60.cs's "Restore defaults" button.</summary>
    internal void RestoreDefaults()
    {
        KeysReloading?.Invoke();
        _keys.Clear();
        _byLed.Clear();
        _ev60Store?.ResetProfileToDefaults(CurrentSlot);
        _log("[KeyBind] restore defaults: all keys cleared");
        _reconcileDisabledKeys?.Invoke();
    }

    /// <summary>Reloads this profile's keys from the store. No firmware
    /// replay needed anymore (unlike the pre-K2Action design): actions
    /// execute in K2 software when the SDK reports a key press, not via a
    /// live firmware remap table — see MainWindow.Everest60.cs's OnEv60Key.</summary>
    internal void Ev60ReloadKeyBindings(int slot)
    {
        KeysReloading?.Invoke();
        _keys.Clear();
        _byLed.Clear();
        if (_ev60Store is null) return;

        foreach (var r in _ev60Store.LoadProfile(slot))
        {
            int? numpadIndex = r.LedIndex >= Everest60Protocol.NumpadLedIndexBase
                              ? r.LedIndex - Everest60Protocol.NumpadLedIndexBase
                              : null;
            var k = new Ev60Key(r.LedIndex, numpadIndex)
            {
                Label       = string.IsNullOrEmpty(r.Label) ? BoardLabelForLed(r.LedIndex) : r.Label,
                ActionType  = r.ActionType,
                ActionValue = r.ActionValue,
            };
            _keys.Add(k);
            _byLed[r.LedIndex] = k;
        }
        _log($"[PROFILE] Ev60 reload keys slot={slot}: {_keys.Count} loaded");
        // Also covers the three "SDK just opened" call sites in MainWindow.Everest60.cs,
        // which reach this method directly: at startup the profile is loaded before the
        // device is open, so the disable has to be (re)pushed once it is.
        _reconcileDisabledKeys?.Invoke();
    }
}
