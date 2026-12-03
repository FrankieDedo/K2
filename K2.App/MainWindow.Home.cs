using System.Linq;
using System.Windows;
using System.Windows.Controls;
using K2.App.Models;
using K2.App.Services;
using K2.Core;

namespace K2.App;

/// <summary>
/// MainWindow partial: Home tab — a grid of cards, one per currently connected
/// device (mirrors Base Camp's own device-picker screen), each linking to its
/// top-level tab, in the same order as the tab strip. Rebuilt from scratch on every call (cheap: a handful of items)
/// rather than diffed, whenever ANY device's connection state — or, for Everest
/// Max/60, its attached accessories — changes. See call sites: SetDeviceTabVisible
/// (MainWindow.xaml.cs), DpRefreshDevices (MainWindow.DisplayPad.cs),
/// UpdateKeyboardLayout (MainWindow.Layout.cs), ApplyEv60NumpadPosition
/// (MainWindow.Everest60.cs).
/// </summary>
public partial class MainWindow
{
    private readonly System.Collections.ObjectModel.ObservableCollection<HomeDeviceTile> _homeTiles = new();

    /// <summary>Rebuilds the Home tab's tile grid by walking the top-level tab strip
    /// in its CURRENT order — so the cards always match the tabs, including the
    /// user-defined device order (see MainWindow.DeviceOrder.cs, applied first here).
    /// Only tabs that are actually Visible (i.e. connected — see SetDeviceTabVisible)
    /// get a tile.</summary>
    private void RefreshHomeTiles()
    {
        ApplyDeviceOrder();
        _homeTiles.Clear();

        foreach (var tab in TcDevices.Items.OfType<TabItem>())
        {
            if (ReferenceEquals(tab, TabHome) || tab.Visibility != Visibility.Visible) continue;
            string tag = tab.Tag as string ?? "";

            if (ReferenceEquals(tab, TabEverest))
                _homeTiles.Add(new HomeDeviceTile(
                    tab.Header as string ?? Loc.Get("tab_everest"),
                    HomeImage(EvHomeImageFile()), tab,
                    imageWidth: 330, imageHeight: 225)); // enlarged artwork per user request
            else if (ReferenceEquals(tab, TabEverest60))
                _homeTiles.Add(new HomeDeviceTile(
                    tab.Header as string ?? Loc.Get("tab_everest60"),
                    HomeImage(Ev60HomeImageFile()), tab));
            else if (ReferenceEquals(tab, TabMakalu))
                _homeTiles.Add(new HomeDeviceTile(
                    tab.Header as string ?? Loc.Get("tab_makalu"),
                    HomeImage(MkHomeImageFile()), tab));
            // DisplayPad: one tile per connected unit (its tabs are added/removed
            // outright by DpRefreshDevices, not toggled via SetDeviceTabVisible).
            else if (tag.StartsWith("dp_"))
            {
                string name = tab.Header as string ?? Loc.Get("tab_displaypad");
                _homeTiles.Add(DpHomeImageFile(tag) switch
                {
                    // The phone is an upright picture: pulled in from the right edge.
                    "tent_phone.png" => new HomeDeviceTile(name, HomeImage("tent_phone.png"), tab, imageRight: 80),
                    // The tablet fills its picture edge to edge: smaller than the others and
                    // kept inside the card instead of bleeding past its corner.
                    "tent_tablet.png" => new HomeDeviceTile(name, HomeImage("tent_tablet.png"), tab,
                        imageWidth: 220, imageHeight: 164, imageRight: 10, imageBottom: 0),
                    var file => new HomeDeviceTile(name, HomeImage(file), tab),
                });
            }
            else if (ReferenceEquals(tab, TabMacroPad))
                _homeTiles.Add(new HomeDeviceTile(
                    tab.Header as string ?? Loc.Get("tab_macropad"),
                    HomeImage("macropad.png"), tab));
        }

        PnlHomeEmpty.Visibility  = _homeTiles.Count == 0 ? Visibility.Visible   : Visibility.Collapsed;
        ScrHomeTiles.Visibility  = _homeTiles.Count == 0 ? Visibility.Collapsed : Visibility.Visible;
    }

    private static string HomeImage(string file) => $"pack://application:,,,/Assets/Home/{file}";

    /// <summary>See the user's naming rules: both accessories -> Max artwork, one
    /// of the two -> that accessory's artwork, neither -> the bare keyboard.
    /// Reads the cached _evDockConnected/_evNumpadConnected (MainWindow.Layout.cs)
    /// rather than re-querying the SDK — see that field's doc comment for why.</summary>
    private string EvHomeImageFile() => (_evDockConnected, _evNumpadConnected) switch
    {
        (true, true)   => "everest_max.png",
        (true, false)  => "everest_mediadock.png",
        (false, true)  => "everest_numpad.png",
        (false, false) => "everest.png",
    };

    /// <summary>No numpad -> bare board; numpad attached -> side-specific artwork
    /// (no generic "numpad attached, side unknown" case: _ev60NumpadPosition is
    /// only ever None/Left/Right).</summary>
    private string Ev60HomeImageFile() => _ev60NumpadPosition switch
    {
        Ev60NumpadPosition.Left  => "everest60_left.png",
        Ev60NumpadPosition.Right => "everest60_right.png",
        _                        => "everest60.png",
    };

    /// <summary>A DisplayPad hosted by the K2 Camping Tent app shows the device it really
    /// is — a phone or a tablet — instead of the DisplayPad artwork.</summary>
    private static string DpHomeImageFile(string tag)
    {
        if (!int.TryParse(tag[3..], out int id) || !Services.Tent.TentDisplayPadClient.IsVirtual(id))
            return "displaypad.png";
        return Services.Tent.TentPhoneStore.IsTablet(id) ? "tent_tablet.png" : "tent_phone.png";
    }

    private string MkHomeImageFile() =>
        _mkInfo.Model == MakaluService.Model.MakaluMax ? "makalu_max.png" : "makalu67.png";

    /// <summary>Click anywhere on a tile — the whole card is a Button (see its
    /// ControlTemplate in MainWindow.xaml) — jumps to the matching device tab.</summary>
    private void HomeTile_Click(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { DataContext: HomeDeviceTile tile })
            TcDevices.SelectedItem = tile.Target;
    }
}
