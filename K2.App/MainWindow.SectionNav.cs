// MainWindow.SectionNav.cs — partial class: per-device section navigation
// (Everest, MacroPad, DisplayPad).
//
// Manages:
//  - Sidebar RadioButton selection → shows the matching bottom panel
//  - Debug mode toggle → reveals AP controls, USB Recorder section, SDK log
//
// Everest section panels (all in the same Grid cell, one Visible at a time):
//   PnlSecKeyMapping  — "Key Binding": mapped key list + capture/remap/configure,
//                       plus the generic HW-key capture utility (dock/crown/display
//                       keys are configured directly on the device graphic — see
//                       MainWindow.DockActions.cs and MainWindow.NumpadDisplayKeys.cs)
//   PnlSecRgb         — RGB preset effects + per-key custom lighting
//   PnlSecDial        — Display Dial page/clock/screensaver settings
//   PnlSecSettings    — general Everest settings: sync-across-profiles, Game Mode
//                       key-lock checkboxes, Core indicator LEDs, keyboard layout
//                       selector, factory reset (see MainWindow.Everest.cs)
//   PnlSecUsb         — USB Recorder (debug only)
//
// Keyboard macro CRUD/record/play used to live here (PnlSecMacros) but is now
// its own top-level section (PnlMacro), reachable via the dedicated Macro
// icon button next to Settings — see BtnMacroTab_Click in MainWindow.xaml.cs.
//
// MacroPad section panels: PnlMpSecKeyBinding (keys configured on the grid above),
//   PnlMpSecLed (RGB lighting), PnlMpSecSettings (positioning/rotation + keycap
//   appearance — same color/style controls as Everest's PnlSecSettings, see
//   MainWindow.MacroKeycapAppearance.cs). Positioning used to be its own sidebar
//   section (PnlMpSecOrientation) — folded into Settings 2026-07-14, same move
//   already done for DisplayPad and for Makalu's old standalone DPI section.
// DisplayPad section panels: PnlDpSecKeyBinding (keys configured on the grid above),
//   PnlDpSecPages, PnlDpSecSettings (positioning/rotation + icon rotate — DisplayPad's
//   only device setting so far; was its own "Positioning" sidebar section until
//   2026-07-14)
//
// Brightness sliders (SldEvBrightness/SldMacroBrightness/SldDpBrightness/
// SldEv60Brightness/SldMkBrightness) live in the shared top-right brightness
// bar (BrEverest/BrMacroPad/BrDisplayPad/BrEverest60/BrMakalu in
// MainWindow.xaml), not in these per-device sections — see MainWindow.xaml.cs
// TcDevices_SelectionChanged for how that bar switches with the active tab.
// Everest 60/Makalu's sliders live in MainWindow (this partial class's
// siblings MainWindow.Everest60.cs/MainWindow.Makalu.cs) same as the other
// three, but the effect-apply logic they trigger stays inside those devices'
// own UserControls (Ev60RgbPanel/MkRgbSettings) via an internal
// Brightness/SetBrightness() property+method, since (unlike Everest/MacroPad/
// DisplayPad, which have no separate UserControl) that's where the rest of
// each device's RGB state already lives.
//
// Key-editing gate: clicking a key on the on-screen grid/keyboard only opens the
// action-configuration dialog while that device's Key Binding section is the
// active one (see EvKeyboardButton_Click, KeyButton_Click/ConfigureAction,
// DpKeyButton_Click and their context-menu equivalents). Elsewhere the click is
// a no-op (or, for DisplayPad folders, still just navigates).
//
// LED preview gate: the real-time LED color overlay (MainWindow.LedPreview.cs) is only
// meaningful while looking at "RGB & Lighting" (Everest) / "LED Lighting" (MacroPad) —
// ShowEvSection/ShowMpSection toggle _ledPoller.EverestEnabled/MacroPadEnabled accordingly
// so it isn't polled/painted elsewhere. For MacroPad this also avoids a key looking stuck
// gray after a physical press (see UpdateMpLedPreviewActive for the full explanation).

using System.Windows;
using System.Windows.Controls;
using K2.App.Services;

namespace K2.App;

public partial class MainWindow
{
    // ── Active section panel ──────────────────────────────────────────
    private FrameworkElement? _activeEvSection;

    // ── Called once by InitEverestModule ─────────────────────────────
    private void InitSectionNav()
    {
        // Show the default section (Key Mapping is IsChecked=True in XAML)
        ShowEvSection(PnlSecKeyMapping);
    }

    // ── RadioButton.Checked handler (all EvSections group) ───────────
    private void EvSection_Changed(object sender, RoutedEventArgs e)
    {
        if (sender is not RadioButton rb) return;

        FrameworkElement? panel = rb.Name switch
        {
            nameof(RbSecKeyMapping) => PnlSecKeyMapping,
            nameof(RbSecRgb)        => PnlSecRgb,
            nameof(RbSecDial)       => PnlSecDial,
            nameof(RbSecAppearance) => PnlSecAppearance,
            nameof(RbSecSettings)   => PnlSecSettings,
            nameof(RbSecUsb)        => PnlSecUsb,
            _                       => null
        };

        if (panel is not null)
            ShowEvSection(panel);
    }

    private void ShowEvSection(FrameworkElement panel)
    {
        // Collapse previous section
        if (_activeEvSection is not null)
            _activeEvSection.Visibility = Visibility.Collapsed;

        // Show new section
        panel.Visibility  = Visibility.Visible;
        _activeEvSection  = panel;

        // LED color preview is only useful (and only polled) while looking at RGB & Lighting.
        UpdateEverestLedPreviewActive(panel == PnlSecRgb);

        // Custom Lighting's paint mode/border overlay/wide numpad gap must only be
        // active while BOTH "RGB & Lighting" is the visible section AND CbEvEffect is
        // set to "Custom" — re-synced on every section switch (not just derived once in
        // UpdateEvCapabilities) so leaving the section forces it off regardless of the
        // stored effect selection, and returning to it with "Custom" still selected
        // resumes correctly (user feedback 2026-07-22).
        if (panel == PnlSecRgb)
            SetCustomPaintModeActive(CbEvEffect.SelectedItem is EvEffectChoice pick && pick.Eff == Services.EverestService.Effect.Custom);
        else
            ResetCustomLightingViewState();

        UpdateDockInteractivity();
    }

    /// <summary>True while the Everest "Key Binding" section is the active one —
    /// gates whether clicking a key on the keyboard overlay opens the action dialog.</summary>
    private bool IsEvKeyBindingSectionActive => _activeEvSection == PnlSecKeyMapping;

    /// <summary>True while the Everest "Appearance" section is active — gates whether clicking a
    /// key opens KeycapCustomizeDialog (only when "Edit individual keycaps" is also checked).</summary>
    private bool IsEvAppearanceSectionActive => _activeEvSection == PnlSecAppearance;

    // ── MacroPad sidebar (Key Binding / LED Lighting / Settings) ──────
    private FrameworkElement? _activeMpSection;

    private void InitMpSectionNav() => ShowMpSection(PnlMpSecKeyBinding);

    private void MpSection_Changed(object sender, RoutedEventArgs e)
    {
        if (sender is not RadioButton rb) return;

        FrameworkElement? panel = rb.Name switch
        {
            nameof(RbMpSecKeyBinding)  => PnlMpSecKeyBinding,
            nameof(RbMpSecLed)         => PnlMpSecLed,
            nameof(RbMpSecAppearance)  => PnlMpSecAppearance,
            nameof(RbMpSecSettings)    => PnlMpSecSettings,
            _                          => null
        };

        if (panel is not null)
            ShowMpSection(panel);
    }

    private void ShowMpSection(FrameworkElement panel)
    {
        if (_activeMpSection is not null)
            _activeMpSection.Visibility = Visibility.Collapsed;

        panel.Visibility = Visibility.Visible;
        _activeMpSection = panel;

        // LED color preview is only useful (and only polled) while looking at LED Lighting —
        // mirrors ShowEvSection/UpdateEverestLedPreviewActive.
        UpdateMpLedPreviewActive(panel == PnlMpSecLed);

        // Custom Lighting's paint mode must only be active while BOTH "LED Lighting" is the
        // visible section AND CbMacroEffect is set to "Custom" — re-synced on every section
        // switch (mirrors ShowEvSection/SetCustomPaintModeActive), so leaving the section
        // forces it off regardless of the stored effect selection.
        if (panel == PnlMpSecLed)
            SetMpCustomPaintModeActive(CbMacroEffect.SelectedItem is MacroEffectChoice pick && pick.Eff == MacroPadService.Effect.Custom);
        else
            SetMpCustomPaintModeActive(false);
    }

    /// <summary>True while the MacroPad "Key Binding" section is the active one —
    /// gates whether clicking a key on the grid opens the action dialog.</summary>
    private bool IsMpKeyBindingSectionActive => _activeMpSection == PnlMpSecKeyBinding;

    /// <summary>True while the MacroPad "Appearance" section is active — gates whether clicking a
    /// key opens KeycapCustomizeDialog (only when "Edit individual keycaps" is also checked).</summary>
    private bool IsMpAppearanceSectionActive => _activeMpSection == PnlMpSecAppearance;

    // ── DisplayPad sidebar (Key Binding / Pages / Settings) ───────────
    private FrameworkElement? _activeDpSection;

    private void InitDpSectionNav() => ShowDpSection(PnlDpSecKeyBinding);

    private void DpSection_Changed(object sender, RoutedEventArgs e)
    {
        if (sender is not RadioButton rb) return;

        // Null-guard: the default RadioButton's IsChecked="True" fires this Checked
        // event synchronously during InitializeComponent, before the panel fields
        // (declared later in the same XAML file) have been constructed/assigned yet.
        FrameworkElement? panel = rb.Name switch
        {
            nameof(RbDpSecKeyBinding) => PnlDpSecKeyBinding,
            nameof(RbDpSecSettings)   => PnlDpSecSettings,
            nameof(RbDpSecDevice)     => PnlDpSecDevice,
            nameof(RbDpSecPages)      => PnlDpSecPages,
            _                         => null
        };

        if (panel is not null)
            ShowDpSection(panel);
    }

    private void ShowDpSection(FrameworkElement panel)
    {
        if (_activeDpSection is not null)
            _activeDpSection.Visibility = Visibility.Collapsed;

        panel.Visibility = Visibility.Visible;
        _activeDpSection = panel;

        // The page list can go stale (created/renamed from the "Page" action type in
        // ButtonActionDialog, which has no direct handle back to this list) — cheap enough
        // to just recompute it every time this section becomes the active one.
        if (panel == PnlDpSecPages)
            RefreshDpPagesList();
    }

    /// <summary>True while the DisplayPad "Key Binding" section is the active one —
    /// gates whether clicking a key on the grid opens the action dialog.</summary>
    private bool IsDpKeyBindingSectionActive => _activeDpSection == PnlDpSecKeyBinding;

    // ── Debug mode ─────────────────────────────────────────────────────
    // Driven centrally by the General Settings tab (MainWindow.Settings.cs) —
    // see AppSettings.DebugMode. No longer has its own per-device checkbox.
    private void ApplyDebugMode(bool debug)
    {
        var vis = debug ? Visibility.Visible : Visibility.Collapsed;

        // Toolbar: open/close driver + AP controls
        BtnEvOpen.Visibility    = vis;
        BtnEvClose.Visibility   = vis;
        SepEvApDbg.Visibility   = vis;
        BtnEvApOn.Visibility    = vis;
        BtnEvApOff.Visibility   = vis;

        // Key Mapping section: remap keys button (debug-only, see project rule)
        BtnEvMapKeys.Visibility    = vis;
        SepEvMapKeysDbg.Visibility = vis;

        // Sidebar: USB Recorder section
        SepSectionDbg.Visibility = vis;
        RbSecUsb.Visibility      = vis;

        // Settings panel: SDK log
        GbEvLog.Visibility = vis;

        // Common actions: Debug group (Refresh)
        PnlEvDebugGroup.Visibility = vis;

        // Display Dial: raw SDK readback (debug-only, see project rule)
        BtnDialRead.Visibility = vis;

        // Toolbar: SDK/DLL info label
        SepEvSdkDbg.Visibility = vis;
        LblEvSdk.Visibility = vis;

        // If USB section was selected while we hide it, fall back to Key Mapping
        if (!debug && RbSecUsb.IsChecked == true)
        {
            RbSecKeyMapping.IsChecked = true;
            // Checked event fires automatically and calls ShowEvSection
        }
    }
}
