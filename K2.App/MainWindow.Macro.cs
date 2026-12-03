// MainWindow.Macro.cs — partial class: "Keyboard Macro" panel.
// Top-level section (PnlMacro in MainWindow.xaml), reachable via its own
// nav button next to Settings — not tied to any single device tab.
// Handles recording, playback, and persistence of macros.

using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using K2.App.Models;
using K2.App.Services;
using K2.Core;

namespace K2.App;

public partial class MainWindow
{
    private MacroStore? _macroStore;
    private MacroRecorder? _macroRecorder;
    private MacroPlayer? _macroPlayer;
    private readonly ObservableCollection<MacroDefinition> _macros = new();
    private readonly ObservableCollection<MacroInputRow> _macroInputRows = new();
    private readonly ObservableCollection<MacroAssignment> _macroAssignments = new();
    private bool _macroLoading;
    private bool _macroShowPressRelease = true;
    private MacroDefinition? _recordingMacro;

    /// <summary>-1 = the Record button's normal full-replace capture. &gt;=0 = an
    /// "insert recording here" started from a row's + menu: the captured inputs
    /// are spliced into <see cref="MacroDefinition.Inputs"/> at this index on
    /// Stop instead of replacing the list.</summary>
    private int _macroInsertAt = -1;

    /// <summary>Past this many captured steps the live INPUTS list stops updating
    /// during a recording (the running count keeps going). A mouse-movement
    /// capture produces hundreds of steps a second and keeping the ListView in
    /// sync with it costs more than the recording itself.</summary>
    private const int MacroLivePreviewLimit = 400;

    /// <summary>K2 action types offered as a macro step — write-effect only
    /// (no "none"/"disable", no DisplayPad-visual-only types, and not "macro"
    /// itself to avoid recursive playback).</summary>
    private static readonly string[] MacroK2AllowedTypes =
    {
        "url", "exec", "folder", "browser", "profile", "oscmd", "media", "mouse",
        "keys", "hotkeyswitch", "multi", "command", "text", "googlehome",
        "adobe", "davinci", "zoom", "obs", "twitch", "spotify", "discord",
        "audiodevice", "steamgame", "youtube", "pyscript"
    };

    // ─────────────────────── Init ───────────────────────

    private void InitMacroPanel()
    {
        try
        {
            _macroStore = new MacroStore();
            _macroRecorder = new MacroRecorder();
            _macroRecorder.InputRecorded += OnMacroInputRecorded;
            _macroPlayer = new MacroPlayer();
            _macroPlayer.K2ActionRequested += (t, v) => Dispatcher.BeginInvoke(new Action(() =>
            {
                try { _engine?.Execute(t, v); }
                catch (Exception ex) { LogEverest($"[MACRO] k2action '{t}' failed: {ex.Message}"); }
            }));

            _macroPlayer.PlaybackStarted += () => Dispatcher.Invoke(() =>
            {
                BtnMacroPlay.IsEnabled = false;
                BtnMacroStop.IsEnabled = true;
            });
            _macroPlayer.PlaybackStopped += () => Dispatcher.Invoke(() =>
            {
                BtnMacroPlay.IsEnabled = true;
                BtnMacroStop.IsEnabled = false;
            });

            LbMacros.ItemsSource = _macros;
            LvMacroInputs.ItemsSource = _macroInputRows;
            LvMacroAssignments.ItemsSource = _macroAssignments;
            CkMacroShowPressRelease.IsChecked = _macroShowPressRelease;
            RefreshMacroList();
            BtnMacroStop.IsEnabled = false;
        }
        catch (Exception ex)
        {
            LogEverest($"[MACRO] Init error: {ex.Message}");
        }
    }

    private void RefreshMacroList()
    {
        _macroLoading = true;
        try
        {
            _macros.Clear();
            if (_macroStore is null) return;
            foreach (var m in _macroStore.GetAll())
                _macros.Add(m);
        }
        finally
        {
            _macroLoading = false;
        }
    }

    private MacroDefinition? SelectedMacro =>
        LbMacros.SelectedItem as MacroDefinition;

    /// <summary>Called when the Macro section is opened (<c>BtnMacroTab_Click</c>) —
    /// always jumps to the first macro in the library. No-op while a recording
    /// is in progress, so opening the tab mid-capture can't yank the selection
    /// out from under the recorder.</summary>
    internal void SelectFirstMacro()
    {
        if (_macroRecorder?.IsRecording == true) return;
        if (_macros.Count > 0)
            LbMacros.SelectedIndex = 0;
    }

    // ─────────────────────── Event handlers ───────────────────────

    private void LbMacros_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_macroLoading) return;
        _macroRecorder?.CancelCaptureSingleKey();
        _macroKeyCaptureRow = null;
        if (_macroRecorder?.IsRecording == true)
        {
            // Can't switch macros mid-recording — Stop() assigns the capture
            // to whichever macro is selected at that point. Revert silently
            // rather than disabling the list (no visual state change).
            _macroLoading = true;
            LbMacros.SelectedItem = _recordingMacro;
            _macroLoading = false;
            return;
        }
        var m = SelectedMacro;
        SpMacroSettings.Visibility = m is null ? Visibility.Collapsed : Visibility.Visible;
        if (m is null) return;

        _macroLoading = true;
        try
        {
            TxtMacroName.Text = m.Name;
            CkMacroMouse.IsChecked = m.RecordMouse;
            CkMacroMouseMovement.IsChecked = m.RecordMouseMovement;
            CkMacroMouseMovement.IsEnabled = m.RecordMouse;
            CkMacroKeyboard.IsChecked = m.RecordKeyboard;

            switch (m.DelayOption)
            {
                case MacroDelay.Custom:  RbMacroDelayCustom.IsChecked  = true; break;
                case MacroDelay.NoDelay: RbMacroDelayNone.IsChecked    = true; break;
                default:                 RbMacroDelayRecorded.IsChecked = true; break;
            }
            TxtMacroCustomDelay.Text = m.CustomDelayMs.ToString();

            switch (m.PlaybackOption)
            {
                case MacroPlayback.RepeatN:   RbMacroPlaybackRepeat.IsChecked = true; break;
                case MacroPlayback.WhileHeld: RbMacroPlaybackHold.IsChecked   = true; break;
                case MacroPlayback.Toggle:    RbMacroPlaybackToggle.IsChecked = true; break;
                default:                      RbMacroPlaybackOnce.IsChecked   = true; break;
            }
            TxtMacroRepeatN.Text = m.RepeatCount.ToString();

            TblMacroInputCount.Text = Loc.Get("macro_actions_count", m.Inputs.Count);
            RebuildInputRows();
            RefreshMacroAssignments();
        }
        finally
        {
            _macroLoading = false;
        }
    }

    private void BtnMacroNew_Click(object sender, RoutedEventArgs e)
    {
        if (_macroStore is null || _macroRecorder?.IsRecording == true) return;
        var m = new MacroDefinition
        {
            Name = $"Macro {_macros.Count + 1}",
            Order = _macros.Count
        };
        m.Id = _macroStore.Insert(m);
        _macros.Add(m);
        LbMacros.SelectedItem = m;
    }

    private void BtnMacroDuplicate_Click(object sender, RoutedEventArgs e)
    {
        var m = SelectedMacro;
        if (m is null || _macroStore is null || _macroRecorder?.IsRecording == true) return;
        var copy = m.Clone(Loc.Get("macro_duplicate_name", m.Name));
        copy.Order = _macros.Count;
        copy.Id = _macroStore.Insert(copy);
        _macros.Add(copy);
        LbMacros.SelectedItem = copy;
    }

    private void BtnMacroDelete_Click(object sender, RoutedEventArgs e)
    {
        var m = SelectedMacro;
        if (m is null || _macroStore is null || _macroRecorder?.IsRecording == true) return;
        _macroStore.Delete(m.Id);
        _macros.Remove(m);
        SpMacroSettings.Visibility = Visibility.Collapsed;
    }

    private void BtnMacroRecord_Click(object sender, RoutedEventArgs e)
    {
        if (_macroRecorder is null) return;
        _macroRecorder.CancelCaptureSingleKey();
        _macroKeyCaptureRow = null;
        var m = SelectedMacro;
        if (m is null)
        {
            MessageBox.Show(Loc.Get("macro_select_first"),
                "K2", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }

        if (_macroRecorder.IsRecording)
            StopMacroRecording();
        else
            StartMacroRecording(m, -1);
    }

    /// <summary>Starts a capture into <paramref name="m"/>. <paramref name="insertAt"/>
    /// -1 = the captured inputs replace the whole macro on Stop (Record button);
    /// &gt;=0 = they are spliced in at that index (row + menu).</summary>
    private void StartMacroRecording(MacroDefinition m, int insertAt)
    {
        if (_macroRecorder is null || _macroRecorder.IsRecording) return;
        bool mouse = CkMacroMouse.IsChecked == true;
        bool keyboard = CkMacroKeyboard.IsChecked == true;
        bool mouseMovement = CkMacroMouseMovement.IsChecked == true;

        _recordingMacro = m;
        _macroInsertAt = insertAt >= 0 ? Math.Clamp(insertAt, 0, m.Inputs.Count) : -1;
        _macroInputRows.Clear();
        if (_macroInsertAt >= 0)
            RebuildInputRows();                                   // keep existing rows visible
        TblMacroInputCount.Text = Loc.Get("macro_actions_count",
            _macroInsertAt >= 0 ? m.Inputs.Count : 0);
        _macroRecorder.SetOwnerWindow(_hWnd);
        _macroRecorder.Start(mouse, keyboard, mouseMovement);
        BtnMacroRecord.Content = Loc.Get("macro_record_stop");
        LogEverest($"[MACRO] Recording started (insertAt={_macroInsertAt})" + (mouse ? " (with mouse)" : ""));
    }

    private void StopMacroRecording()
    {
        if (_macroRecorder is null) return;
        var captured = _macroRecorder.Stop();
        // The recorder times each event against the previous one ("delay
        // before"); everything from here on works in "delay after", where a
        // keydown's delay is its hold time. Also drops the dead time between
        // clicking Record and the first keystroke.
        MacroInput.ShiftToDelayAfter(captured);
        var m = _recordingMacro ?? SelectedMacro;
        int at = _macroInsertAt;
        _macroInsertAt = -1;
        _recordingMacro = null;
        BtnMacroRecord.Content = Loc.Get("macro_start_recording");
        if (m is null) return;

        if (at >= 0 && at <= m.Inputs.Count)
            m.Inputs.InsertRange(at, captured);
        else
            m.Inputs = captured;

        TblMacroInputCount.Text = Loc.Get("macro_actions_count", m.Inputs.Count);
        RebuildInputRows();
        RefreshMacroAssignments();
        SaveCurrentMacro();
        LogEverest($"[MACRO] Recording stopped: +{captured.Count} step(s), {m.Inputs.Count} total");
    }

    /// <summary>Live feed for the INPUTS list while recording — appends each
    /// captured input as it happens. Runs on the UI thread: the low-level
    /// keyboard/mouse hooks fire on the thread that installed them, which is
    /// always the UI thread here (recording is only ever started from a
    /// button click).</summary>
    private void OnMacroInputRecorded(MacroInput input)
    {
        // Notifications are coalesced by MacroRecorder (a mouse-move recording
        // fires far too often for one row-add each), so resync the whole preview
        // from the current snapshot rather than appending a single row.
        if (_macroRecorder is null || !_macroRecorder.IsRecording) return;

        // One snapshot per tick — the Inputs property copies the list on every
        // access, so reading it three times would triple the allocation.
        var live = _macroRecorder.Inputs;
        int total = _macroInsertAt >= 0
            ? (_recordingMacro?.Inputs.Count ?? 0) + live.Count
            : live.Count;
        TblMacroInputCount.Text = Loc.Get("macro_actions_count", total);

        // Mouse-movement recordings pile up thousands of steps — past this point
        // show the running count only; the full list is rebuilt once on Stop().
        if (live.Count > MacroLivePreviewLimit) return;

        if (_macroInsertAt >= 0)
        {
            // Splice preview: the new steps land mid-list, so order changes.
            RebuildInputRows();
        }
        else
        {
            // Append only what is new. Clearing and rebuilding the whole
            // ObservableCollection on every tick is expensive and gets worse the
            // longer the recording runs — that cost is what users saw as K2
            // stuttering while recording.
            for (int i = _macroInputRows.Count; i < live.Count; i++)
                _macroInputRows.Add(BuildInputRow(live[i], i));
        }

        if (LvMacroInputs.Items.Count > 0)
            LvMacroInputs.ScrollIntoView(LvMacroInputs.Items[^1]);
    }

    private void BtnMacroPlay_Click(object sender, RoutedEventArgs e)
    {
        var m = SelectedMacro;
        if (m is null || _macroPlayer is null) return;
        if (m.Inputs.Count == 0)
        {
            MessageBox.Show(Loc.Get("macro_no_actions"),
                "K2", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }
        _macroPlayer.Play(m);
        LogEverest($"[MACRO] Playback: {m.Name} ({m.Inputs.Count} actions)");
    }

    private void BtnMacroStop_Click(object sender, RoutedEventArgs e)
    {
        _macroPlayer?.Stop();
        LogEverest("[MACRO] Playback stopped");
    }

    private void TxtMacroName_TextChanged(object sender, TextChangedEventArgs e)
    {
        if (_macroLoading) return;
        var m = SelectedMacro;
        if (m is null) return;
        m.Name = TxtMacroName.Text;
        // Update display in the list
        int idx = LbMacros.SelectedIndex;
        if (idx >= 0)
        {
            _macros[idx] = m; // trigger refresh
            LbMacros.SelectedIndex = idx;
        }
        SaveCurrentMacro();
        RefreshMacroAssignments();
    }

    private void CkMacroDevice_Click(object sender, RoutedEventArgs e)
    {
        if (_macroLoading) return;
        CkMacroMouseMovement.IsEnabled = CkMacroMouse.IsChecked == true;
        SaveCurrentMacro();
    }

    private void RbMacroDelay_Checked(object sender, RoutedEventArgs e)
    {
        if (_macroLoading) return;
        var m = SelectedMacro;
        if (m is null) return;
        if (ReferenceEquals(sender, RbMacroDelayCustom)) m.DelayOption = MacroDelay.Custom;
        else if (ReferenceEquals(sender, RbMacroDelayNone)) m.DelayOption = MacroDelay.NoDelay;
        else m.DelayOption = MacroDelay.Recorded;
        SaveCurrentMacro();
    }

    private void TxtMacroCustomDelay_TextChanged(object sender, TextChangedEventArgs e)
    {
        if (_macroLoading) return;
        SaveCurrentMacro();
    }

    /// <summary>Writes the value in the Custom-delay box into every step's
    /// per-row <see cref="MacroInput.DelayMs"/> at once (per-row delays are
    /// consumed by "Recorded" playback). Does not touch the playback mode.</summary>
    private void BtnMacroDelayApplyAll_Click(object sender, RoutedEventArgs e)
    {
        if (_macroRecorder?.IsRecording == true) return;
        var m = SelectedMacro;
        if (m is null || m.Inputs.Count == 0) return;

        if (!int.TryParse(TxtMacroCustomDelay.Text, out int ms) || ms < 0) ms = 0;
        if (ms > 600000) ms = 600000;                 // 10 min sanity cap

        foreach (var inp in m.Inputs) inp.DelayMs = ms;
        RebuildInputRows();
        SaveCurrentMacro();
        LogEverest($"[MACRO] delay {ms}ms applied to all {m.Inputs.Count} step(s)");
    }

    private void RbMacroPlayback_Checked(object sender, RoutedEventArgs e)
    {
        if (_macroLoading) return;
        var m = SelectedMacro;
        if (m is null) return;
        if (ReferenceEquals(sender, RbMacroPlaybackRepeat)) m.PlaybackOption = MacroPlayback.RepeatN;
        else if (ReferenceEquals(sender, RbMacroPlaybackHold)) m.PlaybackOption = MacroPlayback.WhileHeld;
        else if (ReferenceEquals(sender, RbMacroPlaybackToggle)) m.PlaybackOption = MacroPlayback.Toggle;
        else m.PlaybackOption = MacroPlayback.Once;
        SaveCurrentMacro();
    }

    private void TxtMacroRepeatN_TextChanged(object sender, TextChangedEventArgs e)
    {
        if (_macroLoading) return;
        SaveCurrentMacro();
    }

    private void CkMacroShowPressRelease_Click(object sender, RoutedEventArgs e)
    {
        _macroShowPressRelease = CkMacroShowPressRelease.IsChecked == true;
        RebuildInputRows();
    }

    // ─────────── Per-step delay editing (INPUTS list, column 4) ───────────

    /// <summary>Digits only — the per-step delay is a plain millisecond count.</summary>
    private void MacroInputDelay_PreviewTextInput(object sender, TextCompositionEventArgs e)
    {
        foreach (char c in e.Text)
            if (!char.IsDigit(c)) { e.Handled = true; return; }
    }

    /// <summary>Enter commits the edit (and moves focus off the box).</summary>
    private void MacroInputDelay_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key != Key.Enter || sender is not TextBox tb) return;
        var scope = FocusManager.GetFocusScope(tb);
        FocusManager.SetFocusedElement(scope, this);
        e.Handled = true;
    }

    /// <summary>Writes the edited delay back into the underlying
    /// <see cref="MacroInput"/> and persists. Recorded-delay playback is the
    /// only mode that consumes per-step delays (No delay / Custom override
    /// them), but the value is stored regardless so switching back to
    /// "Recorded" keeps the edits.</summary>
    private void MacroInputDelay_LostFocus(object sender, RoutedEventArgs e)
    {
        if (_macroLoading || _macroRecorder?.IsRecording == true) return;
        if (sender is not TextBox { DataContext: MacroInputRow row } tb) return;
        var m = SelectedMacro;
        if (m is null || row.SourceIndex < 0 || row.SourceIndex >= m.Inputs.Count) return;

        if (!int.TryParse(tb.Text, out int ms) || ms < 0) ms = 0;
        if (ms > 600000) ms = 600000;                 // 10 min sanity cap
        tb.Text = ms.ToString();
        row.DelayMs = ms;
        if (m.Inputs[row.SourceIndex].DelayMs == ms) return;
        m.Inputs[row.SourceIndex].DelayMs = ms;
        SaveCurrentMacro();
    }

    // ─────────── Per-step key re-recording (INPUTS list) ───────────

    private MacroInputRow? _macroKeyCaptureRow;

    /// <summary>Re-records a single keyboard row's key: arms a one-shot global
    /// capture and, on the next key press, overwrites ONLY that row's key
    /// identity — the row stays a press or a release exactly as before, so a
    /// "key B down" row pressed with A becomes "key A down" and nothing else
    /// changes. Click again on the armed row to cancel.</summary>
    private void BtnMacroInputRecordKey_Click(object sender, RoutedEventArgs e)
    {
        if (_macroRecorder is null || _macroRecorder.IsRecording) return;
        if (sender is not Button { CommandParameter: MacroInputRow row }) return;
        var m = SelectedMacro;
        if (m is null || row.SourceIndex < 0 || row.SourceIndex >= m.Inputs.Count) return;

        bool wasThisRow = _macroRecorder.IsCapturingSingleKey
                          && ReferenceEquals(_macroKeyCaptureRow, row);
        _macroRecorder.CancelCaptureSingleKey();
        _macroKeyCaptureRow = null;
        if (wasThisRow)
        {
            TblMacroInputCount.Text = Loc.Get("macro_actions_count", m.Inputs.Count);
            return;
        }

        _macroKeyCaptureRow = row;
        _macroRecorder.SetOwnerWindow(_hWnd);
        bool ok = _macroRecorder.BeginCaptureSingleKey(vk => Dispatcher.Invoke(() =>
        {
            if (!ReferenceEquals(_macroKeyCaptureRow, row)) return;
            _macroKeyCaptureRow = null;
            var mm = SelectedMacro;
            if (mm is null || row.SourceIndex < 0 || row.SourceIndex >= mm.Inputs.Count) return;
            if (mm.Inputs[row.SourceIndex].Key != vk)
            {
                mm.Inputs[row.SourceIndex].Key = vk;
                SaveCurrentMacro();
                LogEverest($"[MACRO] Row {row.SourceIndex + 1} key -> {KeyName(vk)}");
            }
            RebuildInputRows();
            TblMacroInputCount.Text = Loc.Get("macro_actions_count", mm.Inputs.Count);
        }));

        TblMacroInputCount.Text = ok
            ? Loc.Get("macro_capture_press_key")
            : Loc.Get("macro_actions_count", m.Inputs.Count);
        if (!ok) _macroKeyCaptureRow = null;
    }

    private void BtnMacroInputDelete_Click(object sender, RoutedEventArgs e)
    {
        if (_macroRecorder?.IsRecording == true) return;
        if (sender is not Button { CommandParameter: MacroInputRow row }) return;
        var m = SelectedMacro;
        if (m is null || row.SourceIndex < 0 || row.SourceIndex >= m.Inputs.Count) return;
        m.Inputs.RemoveAt(row.SourceIndex);
        RebuildInputRows();
        TblMacroInputCount.Text = Loc.Get("macro_actions_count", m.Inputs.Count);
        SaveCurrentMacro();
    }

    private void BtnMacroInputMoveUp_Click(object sender, RoutedEventArgs e)
    {
        if (_macroRecorder?.IsRecording == true) return;
        if (sender is not Button { CommandParameter: MacroInputRow row }) return;
        var m = SelectedMacro;
        if (m is null || row.SourceIndex <= 0 || row.SourceIndex >= m.Inputs.Count) return;
        (m.Inputs[row.SourceIndex - 1], m.Inputs[row.SourceIndex]) =
            (m.Inputs[row.SourceIndex], m.Inputs[row.SourceIndex - 1]);
        RebuildInputRows();
        SaveCurrentMacro();
    }

    private void BtnMacroInputMoveDown_Click(object sender, RoutedEventArgs e)
    {
        if (_macroRecorder?.IsRecording == true) return;
        if (sender is not Button { CommandParameter: MacroInputRow row }) return;
        var m = SelectedMacro;
        if (m is null || row.SourceIndex < 0 || row.SourceIndex >= m.Inputs.Count - 1) return;
        (m.Inputs[row.SourceIndex + 1], m.Inputs[row.SourceIndex]) =
            (m.Inputs[row.SourceIndex], m.Inputs[row.SourceIndex + 1]);
        RebuildInputRows();
        SaveCurrentMacro();
    }

    // ─────────── Drag & drop reorder (INPUTS list, Base Camp-style) ───────────

    private Point _macroDragStart;
    private MacroInputRow? _macroDragRow;

    /// <summary>Arms a possible drag. Wired to the row's grip handle only (the
    /// ⠿ icon at the far left), not to the whole row: the row body holds a
    /// delay box and five buttons, and a drag that could start anywhere on it
    /// made those fiddly to hit.</summary>
    private void MacroInputRow_PreviewMouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        _macroDragRow = null;
        if (_macroRecorder?.IsRecording == true) return;
        if (sender is not FrameworkElement { DataContext: MacroInputRow row }) return;

        _macroDragStart = e.GetPosition(null);
        _macroDragRow = row;
    }

    private void MacroInputRow_PreviewMouseMove(object sender, MouseEventArgs e)
    {
        if (_macroDragRow is null || e.LeftButton != MouseButtonState.Pressed) return;
        if (sender is not FrameworkElement grip) return;

        var pos = e.GetPosition(null);
        if (Math.Abs(pos.X - _macroDragStart.X) < SystemParameters.MinimumHorizontalDragDistance &&
            Math.Abs(pos.Y - _macroDragStart.Y) < SystemParameters.MinimumVerticalDragDistance) return;

        var row = _macroDragRow;
        _macroDragRow = null;

        // The row lifts off: a ghost copy follows the cursor and the original is
        // dimmed in place, so the drag reads as physically moving the row rather
        // than as a bare cursor change (all WPF gives on its own).
        var container = FindAncestor<ListViewItem>(grip);
        try
        {
            if (container is not null)
            {
                _macroDragAdorner = new MacroRowDragAdorner(
                    LvMacroInputs, container, e.GetPosition(container));
                AdornerLayer.GetAdornerLayer(LvMacroInputs)?.Add(_macroDragAdorner);
                _macroDragAdorner.Update(e.GetPosition(LvMacroInputs), null);
                container.Opacity = 0.35;
            }
            DragDrop.DoDragDrop(grip, row, DragDropEffects.Move);
        }
        finally
        {
            EndMacroRowDrag();
            if (container is not null) container.Opacity = 1.0;
        }
    }

    /// <summary>Ghost + insertion line shown while a row is being dragged;
    /// null when no drag is in flight.</summary>
    private MacroRowDragAdorner? _macroDragAdorner;

    private void EndMacroRowDrag()
    {
        if (_macroDragAdorner is null) return;
        AdornerLayer.GetAdornerLayer(LvMacroInputs)?.Remove(_macroDragAdorner);
        _macroDragAdorner = null;
    }

    private void LvMacroInputs_DragOver(object sender, DragEventArgs e)
    {
        bool ours = e.Data.GetDataPresent(typeof(MacroInputRow));
        e.Effects = ours ? DragDropEffects.Move : DragDropEffects.None;
        e.Handled = true;
        if (!ours || _macroDragAdorner is null) return;

        // The drop always inserts BEFORE the row under the cursor (see
        // LvMacroInputs_Drop), or at the very end when the cursor is past the
        // last one — so the line goes on that row's top edge, or the last row's
        // bottom edge.
        var over = FindAncestor<ListViewItem>(e.OriginalSource as DependencyObject);
        double? insertY = null;
        if (over is not null)
            insertY = over.TranslatePoint(new Point(0, 0), LvMacroInputs).Y;
        else if (LvMacroInputs.Items.Count > 0
                 && LvMacroInputs.ItemContainerGenerator.ContainerFromIndex(LvMacroInputs.Items.Count - 1)
                    is ListViewItem last)
            insertY = last.TranslatePoint(new Point(0, last.RenderSize.Height), LvMacroInputs).Y;

        _macroDragAdorner.Update(e.GetPosition(LvMacroInputs), insertY);
    }

    private static T? FindAncestor<T>(DependencyObject? d) where T : DependencyObject
    {
        while (d is not null and not T) d = VisualTreeHelper.GetParent(d);
        return d as T;
    }

    /// <summary>Drops the dragged row's underlying <see cref="MacroInput"/> at
    /// the target row's position (dropping past the last row moves it to the
    /// end).</summary>
    private void LvMacroInputs_Drop(object sender, DragEventArgs e)
    {
        if (_macroRecorder?.IsRecording == true) return;
        if (e.Data.GetData(typeof(MacroInputRow)) is not MacroInputRow source) return;
        var m = SelectedMacro;
        if (m is null || source.SourceIndex < 0 || source.SourceIndex >= m.Inputs.Count) return;

        var targetRow = FindAncestor<ListViewItem>(e.OriginalSource as DependencyObject)
            ?.DataContext as MacroInputRow;

        int to = targetRow is null ? m.Inputs.Count - 1 : targetRow.SourceIndex;
        int from = source.SourceIndex;
        if (to == from) return;

        var item = m.Inputs[from];
        m.Inputs.RemoveAt(from);
        if (to > from) to--;
        m.Inputs.Insert(Math.Clamp(to, 0, m.Inputs.Count), item);

        RebuildInputRows();
        SaveCurrentMacro();
    }

    // ─────────── Insert a step above / below a row (Base Camp-style) ───────────

    /// <summary>The row "+" button just opens its context menu on a left click
    /// (WPF only does that for right-click by default).</summary>
    private void BtnMacroInsertMenu_Click(object sender, RoutedEventArgs e)
    {
        if (_macroRecorder?.IsRecording == true) return;
        if (sender is not Button b || b.ContextMenu is null) return;
        b.ContextMenu.PlacementTarget = b;
        b.ContextMenu.IsOpen = true;
    }

    /// <summary>Handles all four "+ menu" items. Tag = "rec-above" | "rec-below"
    /// | "k2-above" | "k2-below".</summary>
    private void MacroInsertItem_Click(object sender, RoutedEventArgs e)
    {
        if (_macroRecorder is null || _macroRecorder.IsRecording) return;
        if (sender is not MenuItem { Tag: string what, DataContext: MacroInputRow row }) return;
        var m = SelectedMacro;
        if (m is null) return;

        int at = what.EndsWith("above") ? row.SourceIndex : row.SourceIndex + 1;
        at = Math.Clamp(at, 0, m.Inputs.Count);

        if (what.StartsWith("rec-"))
        {
            StartMacroRecording(m, at);
            return;
        }
        var step = PromptForK2Action();
        if (step is null) return;
        m.Inputs.Insert(at, step);
        RebuildInputRows();
        TblMacroInputCount.Text = Loc.Get("macro_actions_count", m.Inputs.Count);
        SaveCurrentMacro();
    }

    /// <summary>Bottom-toolbar button: append a K2 action step at the end.</summary>
    private void BtnMacroAddK2Action_Click(object sender, RoutedEventArgs e)
    {
        if (_macroRecorder?.IsRecording == true) return;
        var m = SelectedMacro;
        if (m is null) return;
        var step = PromptForK2Action();
        if (step is null) return;
        m.Inputs.Add(step);
        RebuildInputRows();
        TblMacroInputCount.Text = Loc.Get("macro_actions_count", m.Inputs.Count);
        SaveCurrentMacro();
    }

    /// <summary>Opens the shared action picker restricted to write-effect types
    /// and returns a ready <see cref="MacroInput"/> of type "k2action", or null
    /// if cancelled / left at "none".</summary>
    private MacroInput? PromptForK2Action()
    {
        var dlg = new ButtonActionDialog(0, "none", "", this, MacroK2AllowedTypes, allowTriggers: false) { Owner = this };
        if (dlg.ShowDialog() != true) return null;
        if (string.IsNullOrEmpty(dlg.ActionType) || dlg.ActionType is "none" or "disable")
            return null;
        return new MacroInput
        {
            Type = "k2action",
            K2Type = dlg.ActionType,
            Text = dlg.ActionValue,
            DelayMs = 0
        };
    }

    private void BtnMacroImportBC_Click(object sender, RoutedEventArgs e)
    {
        if (_macroRecorder?.IsRecording == true) return;
        string? dbPath = BaseCampDbImporter.FindBaseCampDb();
        if (dbPath is null)
        {
            LogEverest("[MACRO] BaseCamp.db not found.");
            MessageBox.Show(Loc.Get("dp_bc_db_not_found"), Loc.Get("error"),
                MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        try
        {
            var bcMacros = MacroStore.ReadFromBaseCampDb(dbPath);
            if (bcMacros.Count == 0)
            {
                MessageBox.Show(Loc.Get("macro_none_in_bc"),
                    "Import", MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }

            var result = MessageBox.Show(
                Loc.Get("macro_import_confirm", bcMacros.Count),
                "Import from BaseCamp", MessageBoxButton.YesNo, MessageBoxImage.Question);

            if (result != MessageBoxResult.Yes) return;

            _macroStore?.DeleteAll();
            int imported = _macroStore?.ImportAll(bcMacros) ?? 0;
            RefreshMacroList();
            LogEverest($"[MACRO] Imported {imported} macros from BaseCamp.db");
            MessageBox.Show(Loc.Get("macro_imported", imported), "Import", MessageBoxButton.OK);
        }
        catch (Exception ex)
        {
            LogEverest($"[MACRO] Import error: {ex.Message}");
            MessageBox.Show(Loc.Get("macro_import_error", ex.Message), Loc.Get("error"),
                MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    // ─────────────────────── Helpers ───────────────────────

    private void SaveCurrentMacro()
    {
        var m = SelectedMacro;
        if (m is null || _macroStore is null) return;
        if (int.TryParse(TxtMacroCustomDelay.Text, out int cd))
            m.CustomDelayMs = cd;
        if (int.TryParse(TxtMacroRepeatN.Text, out int rn))
            m.RepeatCount = rn;
        m.RecordMouse = CkMacroMouse.IsChecked == true;
        m.RecordMouseMovement = CkMacroMouseMovement.IsChecked == true;
        m.RecordKeyboard = CkMacroKeyboard.IsChecked == true;
        m.ModifiedAt = DateTime.Now;
        _macroStore.Update(m);
    }

    /// <summary>Rebuilds the recorded-inputs list shown in the INPUTS section.
    /// While recording, rebuilds from the recorder's own live capture instead
    /// of <c>SelectedMacro.Inputs</c> (which is stale until <c>Stop()</c>
    /// returns) — so toggling "Show press/release" mid-recording doesn't
    /// blank out the list that's being filled in real time.</summary>
    private void RebuildInputRows()
    {
        _macroInputRows.Clear();
        var m = SelectedMacro;
        if (_macroRecorder?.IsRecording == true)
        {
            // The recorder's own list is still in the raw "delay before"
            // convention — show it the way the finished macro will read.
            var live = MacroInput.ToDelayAfterCopy(_macroRecorder.Inputs);
            if (_macroInsertAt >= 0 && m is not null)
            {
                // Existing inputs with the live capture spliced at the target
                // index (SourceIndex is cosmetic here — row edits are disabled
                // while recording).
                int n = 0;
                int at = Math.Clamp(_macroInsertAt, 0, m.Inputs.Count);
                for (int i = 0; i < at; i++)
                    _macroInputRows.Add(BuildInputRow(m.Inputs[i], n++));
                for (int i = 0; i < live.Count; i++)
                    _macroInputRows.Add(BuildInputRow(live[i], n++));
                for (int i = at; i < m.Inputs.Count; i++)
                    _macroInputRows.Add(BuildInputRow(m.Inputs[i], n++));
            }
            else
            {
                for (int i = 0; i < live.Count; i++)
                    _macroInputRows.Add(BuildInputRow(live[i], i));
            }
            return;
        }
        if (m is null) return;
        for (int i = 0; i < m.Inputs.Count; i++)
            _macroInputRows.Add(BuildInputRow(m.Inputs[i], i));
    }

    private MacroInputRow BuildInputRow(MacroInput inp, int index)
    {
        bool isPress = inp.Type is "keydown" or "mousedown";
        string glyph = inp.Type switch
        {
            "keydown" or "keyup" => "",                        // keyboard
            "mousedown" or "mouseup" or "mousemove" => "",     // mouse
            "text" => "",                                      // text
            _ => ""
        };
        string label = inp.Type switch
        {
            "keydown" or "keyup" => KeyName(inp.Key),
            "mousedown" or "mouseup" => inp.Key switch
            {
                MacroRecorder.MouseLeft   => "Left Click",
                MacroRecorder.MouseRight  => "Right Click",
                MacroRecorder.MouseMiddle => "Middle Click",
                MacroRecorder.MouseX1     => "Mouse Button 4",
                MacroRecorder.MouseX2     => "Mouse Button 5",
                _ => $"Mouse {inp.Key}"
            },
            "mousewheel" => inp.Key >= 0 ? $"Wheel Up ({inp.Key})" : $"Wheel Down ({inp.Key})",
            "mousemove" => $"Move ({inp.X},{inp.Y})",
            "text" => $"\"{inp.Text}\"",
            "k2action" => K2ActionLabel(inp.K2Type, inp.Text),
            _ => inp.Type
        };
        return new MacroInputRow
        {
            Number = index + 1,
            Glyph = glyph,
            Label = label,
            DelayMs = inp.DelayMs,
            IsPress = isPress,
            ShowIndicator = _macroShowPressRelease,
            SourceIndex = index,
            IsKeyboard = inp.Type is "keydown" or "keyup"
        };
    }

    /// <summary>Row label for a "k2action" step: the localized action-type name
    /// plus a short slice of its payload.</summary>
    private static string K2ActionLabel(string? k2Type, string? payload)
    {
        string name = string.IsNullOrEmpty(k2Type) ? "K2" : Loc.Get("act_" + k2Type);
        if (string.IsNullOrWhiteSpace(name) || name == "act_" + k2Type) name = k2Type ?? "K2";
        payload = payload?.Replace("\r", " ").Replace("\n", " ").Trim() ?? "";
        if (payload.Length > 40) payload = payload[..40] + "…";
        return payload.Length == 0 ? $"K2: {name}" : $"K2: {name} — {payload}";
    }

    /// <summary>
    /// Friendly, keyboard-printed key names — not .NET's internal
    /// <see cref="System.Windows.Forms.Keys"/> spelling, which calls Alt
    /// "Menu"/"LMenu"/"RMenu", Ctrl "ControlKey"/"LControlKey"/"RControlKey",
    /// Enter "Return", Backspace "Back", etc. Right Alt in particular is
    /// what users know as "Alt Gr" on ISO/international keyboards, not
    /// "RMenu" — showing the system name there is what prompted this fix.
    /// </summary>
    private static string KeyName(int vk)
    {
        switch (vk)
        {
            case 0x12: case 0xA4: return "Alt";        // VK_MENU / VK_LMENU
            case 0xA5: return "Alt Gr";                // VK_RMENU
            case 0x11: case 0xA2: case 0xA3: return "Ctrl";   // VK_CONTROL/L/R
            case 0x10: case 0xA0: case 0xA1: return "Shift";  // VK_SHIFT/L/R
            case 0x5B: case 0x5C: return "Win";        // VK_LWIN / VK_RWIN
            case 0x5D: return "Menu";                  // VK_APPS (context menu key)
            case 0x0D: return "Enter";
            case 0x1B: return "Esc";
            case 0x08: return "Backspace";
            case 0x14: return "Caps Lock";
            case 0x90: return "Num Lock";
            case 0x91: return "Scroll Lock";
            case 0x2C: return "Print Screen";
            case 0x21: return "Page Up";
            case 0x22: return "Page Down";
        }

        // Character keys (digits, letters, OEM punctuation): show what the key
        // types on the user's layout — "Ü", "ß", "Z" on QWERTZ — instead of the
        // US-centric enum name ("Oem1", "OemOpenBrackets"). Issue #35.
        if ((vk >= 0x30 && vk <= 0x5A) || (vk >= 0xBA && vk <= 0xC0) || (vk >= 0xDB && vk <= 0xDF) || vk == 0xE2)
        {
            string? ch = K2.App.Services.HidKeyboardUsage.VirtualKeyToChar(vk);
            if (ch != null) return ch;
        }

        var key = (System.Windows.Forms.Keys)vk;
        string s = key.ToString();
        // "D1".."D0" -> plain digit
        if (s.Length == 2 && s[0] == 'D' && char.IsDigit(s[1])) return s[1].ToString();
        return s;
    }

    /// <summary>
    /// Scans the MacroPad, Everest and DisplayPad key stores for keys whose action is
    /// this macro (ActionType == "macro", ActionValue == macro name — the same convention
    /// <see cref="BaseCampDbImporter"/> uses when importing "Macro" bindings from
    /// BaseCamp.db, and that <see cref="ButtonActionDialog"/>'s "macro" action type now
    /// also writes when assigned directly in-app).
    /// </summary>
    private void RefreshMacroAssignments()
    {
        _macroAssignments.Clear();
        var m = SelectedMacro;
        if (m is null || string.IsNullOrWhiteSpace(m.Name)) return;

        try
        {
            foreach (var (deviceId, profile, keyIndex) in _store.GetKeysByAction("macro", m.Name))
            {
                string profileName = _store.GetProfileName(deviceId, profile) ?? Loc.Get("profile_n", profile);
                _macroAssignments.Add(new MacroAssignment
                {
                    KeyLabel = $"M{keyIndex + 1}",
                    Subtitle = $"{Loc.Get("tab_macropad")} #{deviceId} · {profileName}"
                });
            }
        }
        catch (Exception ex)
        {
            LogEverest($"[MACRO] Assignment lookup (MacroPad) failed: {ex.Message}");
        }

        try
        {
            foreach (var (profile, keyMatrix, label) in _evStore.GetKeysByAction("macro", m.Name))
            {
                string profileName = _evStore.GetProfileName(profile) ?? Loc.Get("profile_n", profile);
                string keyLabel = string.IsNullOrWhiteSpace(label) ? $"0x{keyMatrix:X2}" : label;
                _macroAssignments.Add(new MacroAssignment
                {
                    KeyLabel = keyLabel,
                    Subtitle = $"{Loc.Get("tab_everest")} · {profileName}"
                });
            }
        }
        catch (Exception ex)
        {
            LogEverest($"[MACRO] Assignment lookup (Everest) failed: {ex.Message}");
        }

        try
        {
            foreach (var (deviceId, profile, pageId, keyIndex) in _dpStore.GetKeysByAction("macro", m.Name))
            {
                string profileName = _dpStore.GetProfileName(deviceId, profile) ?? Loc.Get("profile_n", profile);
                string page = pageId == 0 ? "" : $" · {_dpStore.GetFolderName(pageId) ?? $"Page {pageId}"}";
                _macroAssignments.Add(new MacroAssignment
                {
                    KeyLabel = $"D{keyIndex + 1}",
                    Subtitle = $"{Loc.Get("tab_displaypad")} #{deviceId} · {profileName}{page}"
                });
            }
        }
        catch (Exception ex)
        {
            LogEverest($"[MACRO] Assignment lookup (DisplayPad) failed: {ex.Message}");
        }

        TblMacroNotAssigned.Visibility = _macroAssignments.Count == 0
            ? Visibility.Visible : Visibility.Collapsed;
    }

    // ─────────────────────── IActionHost bridge (macro playback) ───────────────────────

    /// <summary>Macro names available to <see cref="ButtonActionDialog"/>'s "macro" action
    /// picker — see <see cref="IActionHost.ListMacroNames"/>.</summary>
    internal IReadOnlyList<string> ListAllMacroNames() =>
        _macroStore is null
            ? Array.Empty<string>()
            : _macroStore.GetAll()
                .Select(m => m.Name)
                .Where(n => !string.IsNullOrWhiteSpace(n))
                .ToList();

    /// <summary>Plays back the macro named <paramref name="macroName"/> — see
    /// <see cref="IActionHost.PlayMacro"/>, invoked by <see cref="ButtonActionEngine"/>
    /// when a key's action is "macro".</summary>
    internal void PlayMacroByName(string macroName)
    {
        if (_macroStore is null || _macroPlayer is null)
        {
            LogEverest($"[MACRO] not ready, can't play \"{macroName}\"");
            return;
        }
        var macro = _macroStore.GetAll().FirstOrDefault(m => m.Name == macroName);
        if (macro is null)
        {
            LogEverest($"[MACRO] \"{macroName}\" not found");
            return;
        }
        if (macro.Inputs.Count == 0)
        {
            LogEverest($"[MACRO] \"{macroName}\" has no recorded actions");
            return;
        }
        _macroPlayer.Play(macro);
        LogEverest($"[MACRO] Playback: {macro.Name} ({macro.Inputs.Count} actions)");
    }
}
