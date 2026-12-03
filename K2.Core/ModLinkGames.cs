using System;
using System.Collections.Generic;
using System.Linq;

namespace K2.Core;

/// <summary>How a mod-link tile turns the value the game's K2 mod answers into something a 102 px
/// key can show. Decided per item, never guessed from the answer.</summary>
public enum ModLinkFormat
{
    /// <summary>An on/off light: lit when the read value is true — or, with
    /// <see cref="ModLinkItem.LitWhen"/>, when it equals that text.</summary>
    Lamp,
    /// <summary>The read value against <see cref="ModLinkItem.ReadMax"/> (or <see cref="ModLinkItem.Max"/>),
    /// drawn as a dial with the value itself as the number (health 18 of 20).</summary>
    Gauge,
    /// <summary>0…1 drawn as a dial with a percentage (suit energy, battery).</summary>
    Percent,
    /// <summary>A whole number (coordinates, level, day).</summary>
    Integer,
    /// <summary>A decimal with <see cref="ModLinkItem.Unit"/>.</summary>
    Number,
    /// <summary>Metres per second.</summary>
    Speed,
    /// <summary>Metres, km past 10 000.</summary>
    Distance,
    /// <summary>A word the game already wrote (dimension, biome, ship name).</summary>
    Text,
    /// <summary>A picture the mod draws — a Minecraft hotbar slot exactly as the game shows it —
    /// fetched from <see cref="ModLinkItem.Icon"/> whenever <see cref="ModLinkItem.IconRev"/>
    /// changes, and lit like a lamp (<see cref="ModLinkItem.LitWhen"/>: the selected slot).</summary>
    Icon,
    /// <summary>Several readings on one key: an optional big number (<see cref="ModLinkItem.BigRead"/>)
    /// over one bar per <see cref="ModLinkItem.Bars"/> entry — Minecraft's health with hunger, or
    /// its level and XP bar with the armour under them.</summary>
    Bars,
}

/// <summary>One bar of a <see cref="ModLinkFormat.Bars"/> key.</summary>
/// <param name="Read">Field of the value.</param>
/// <param name="ReadMax">Field of the maximum, or null to use <paramref name="Max"/>.</param>
/// <param name="Max">Fixed maximum; with neither, the value is a 0…1 fraction shown as a percentage.</param>
/// <param name="LabelLocKey">Short label drawn on the left of the bar.</param>
/// <param name="Argb">The bar's colour — the game's own for that reading.</param>
/// <param name="ShowBar">False for a plain label/value line — a coordinate has no "full".</param>
public sealed record ModLinkBar(string Read, string? ReadMax, double? Max, string LabelLocKey, int Argb,
                                bool ShowBar = true);

/// <summary>One thing a mod-link key can be: a reading, a command, or both — Space Engineers'
/// dampeners key presses the player's own DAMPING bind and lights up while the dampeners are on.</summary>
/// <param name="Value">What the key stores as its action value. Prefixed with the game
/// (<c>mc.</c>, <c>se.</c>) so the painter knows which mod to ask without the profile id.</param>
/// <param name="LocKey">Name in the action picker, also the tile's caption.</param>
/// <param name="GroupLocKey">Family heading in the picker.</param>
/// <param name="Read">Field of the mod's <c>/state</c> JSON painted on the tile, or null for a
/// plain command (offered as an ordinary <c>keys</c> action, which needs no mod at all).</param>
/// <param name="Bind">The game's own name for the control the key presses (<c>key.inventory</c>,
/// <c>DAMPING</c>), looked up in the player's real bindings at press time.</param>
/// <param name="Keys">The game's SHIPPED default for <paramref name="Bind"/>, in K2's shortcut
/// syntax — used only when the player's bindings cannot be read.</param>
/// <param name="ReadMax">Second field for <see cref="ModLinkFormat.Gauge"/>: the maximum.</param>
/// <param name="Max">Fixed maximum for a gauge whose maximum never changes (food = 20).</param>
/// <param name="AlarmBelow">For a dial: below this fraction the tile turns to the alarm state.</param>
/// <param name="AlarmWhenLit">For a lamp that is bad news when on (burning, drowning).</param>
/// <param name="Icon">For <see cref="ModLinkFormat.Icon"/>: the mod's HTTP path of the picture.</param>
/// <param name="SizeRef">The widest value the key normally shows ("88:88" for a clock): its font
/// is sized from this, never from the current value, so it does not change size as it changes.
/// Null = the format's default.</param>
/// <param name="IconRev">For <see cref="ModLinkFormat.Icon"/>: the state field that changes when
/// the picture does (0 = no picture, e.g. an empty slot).</param>
/// <param name="Mcu">Mackie Control note the key presses (<see cref="ModLinkGame.Midi"/> games only).
/// <see cref="McuShift"/> ORed in = the same button with Shift held (Redo, Save As). The LED the
/// host lights on that same note is what <paramref name="Read"/> reports.</param>
/// <param name="Hidden">Resolvable (stored values keep working) but not offered by the pickers:
/// Studio Pro's per-track items, which the picker shows as one family item plus a track
/// number (see <see cref="ModLinkGames.StudioParse"/>).</param>
public sealed record ModLinkItem(string Value, string LocKey, string GroupLocKey, string? Read,
                                 ModLinkFormat Format, string? Bind = null, string? Keys = null,
                                 string? ReadMax = null, double? Max = null, string Unit = "",
                                 string? LitWhen = null, double? AlarmBelow = null,
                                 bool AlarmWhenLit = false, string? Icon = null,
                                 string? IconRev = null, ModLinkBar[]? Bars = null,
                                 string? BigRead = null, string? SizeRef = null, int? Mcu = null,
                                 bool Hidden = false);

/// <summary>A game K2 talks to through a small mod of its own: the mod publishes the game's state
/// as ONE flat JSON object (see <c>K2/Mods/</c>), and K2 reads the player's key bindings from the
/// game's own config to press things.</summary>
/// <param name="Port">Where the mod serves <c>http://127.0.0.1:{Port}/state</c>, or 0 for a mod
/// that cannot open sockets and writes the same JSON to a file instead (Space Engineers: mod
/// scripts are sandboxed, and the file sits in the mod's local storage — K2.App knows where).</param>
/// <param name="Prefix">Value prefix of this game's items, dot included.</param>
/// <param name="ModName">How the mod is called where the user installs it.</param>
/// <param name="Groups">The picker's families in screen order, with their glyphs.</param>
/// <param name="DownloadUrl">Where the player gets the connector — offered as a link in the game
/// profile's settings. The connectors are released on their own (github.com/FrankieDedo/K2-Link,
/// and the Steam Workshop for Space Engineers), so a fix to one never waits for a K2 release.</param>
/// <param name="Midi">The game is a program K2 drives as a Mackie Control surface over MIDI (Fender
/// Studio Pro): no mod, no port — the transport is <c>McuClient</c>, and an item presses an
/// <see cref="ModLinkItem.Mcu"/> note instead of a shortcut.</param>
public sealed record ModLinkGame(string ProfileId, string Prefix, int Port, string ModName,
                                 (string LocKey, string Glyph)[] Groups,
                                 IReadOnlyList<ModLinkItem> Items,
                                 string DownloadUrl = "", bool Midi = false);

/// <summary>
/// The vocabulary of the games K2 reads through a mod it ships itself — Minecraft (Fabric mod) and
/// Space Engineers (ModAPI mod). One live action type (<see cref="ActionType"/>) serves both:
/// the painter, transport and press path do not care which game answered, only how each item is
/// formatted.
///
/// <para><b>Two kinds of item.</b> An item with a <see cref="ModLinkItem.Read"/> is a live tile:
/// it needs the mod to light up, and when it also names a <see cref="ModLinkItem.Bind"/> it
/// presses that control too. An item without one is a plain shortcut, offered to the picker as an
/// ordinary <c>keys</c> action — it works with no mod installed, and the game profile swaps its
/// shipped default for the player's real bind (<c>SyncedBind</c> in K2.App).</para>
/// </summary>
public static class ModLinkGames
{
    public const string ActionType = "dp_modlink";

    /// <summary>The same machinery under a tag of its own for Fender Studio Pro, so the picker can
    /// list it under "Apps and services" instead of "Games". Values are still <c>sp.*</c>.</summary>
    public const string StudioActionType = "dp_studio";

    public const string MinecraftId = "minecraft";
    public const string SpaceEngineersId = "space_engineers";

    // ------------------------------------------------------------------ Minecraft

    /// <summary>Minecraft: Java Edition. Binds are the names <c>options.txt</c> stores
    /// (<c>key_key.inventory:key.keyboard.e</c>); defaults are the shipped ones. F1 (hide HUD)
    /// and F3 (debug) became rebindable in 26.x (<c>key.toggleGui</c>, <c>key.debug.overlay</c>); on
    /// older versions those names are absent and the F-key default stands.</summary>
    public static readonly ModLinkGame Minecraft = new(
        MinecraftId, "mc.", 34874, "K2 Link (Fabric)",
        new[]
        {
            ("mcgrp_player",  "❤"),
            ("mcgrp_status",  "⚡"),
            ("mcgrp_world",   "🌍"),
            ("mcgrp_pos",     "🧭"),
            ("mcgrp_hotbar",  "🎒"),
            ("mcgrp_ui",      "🖥"),
        },
        new ModLinkItem[]
        {
            new("mc.health",     "gp_mc_health",     "mcgrp_player", "health", ModLinkFormat.Gauge, ReadMax: "maxHealth", AlarmBelow: 0.3),
            new("mc.food",       "gp_mc_food",       "mcgrp_player", "food", ModLinkFormat.Gauge, Max: 20, AlarmBelow: 0.3),
            new("mc.armor",      "gp_mc_armor",      "mcgrp_player", "armor", ModLinkFormat.Gauge, Max: 20),
            new("mc.air",        "gp_mc_air",        "mcgrp_player", "air", ModLinkFormat.Gauge, ReadMax: "maxAir", AlarmBelow: 0.3),
            new("mc.saturation", "gp_mc_saturation", "mcgrp_player", "saturation", ModLinkFormat.Number),
            new("mc.xplevel",    "gp_mc_xplevel",    "mcgrp_player", "xpLevel", ModLinkFormat.Integer),
            new("mc.xpprogress", "gp_mc_xpprogress", "mcgrp_player", "xpProgress", ModLinkFormat.Percent),
            // Two readings per key, drawn in the game's own colours: hearts red, drumsticks brown,
            // the XP bar green under the level number, armour grey.
            // Short labels and a two-digit size reference: the text is as big as the key allows.
            new("mc.vitals",     "gp_mc_vitals",     "mcgrp_player", "health", ModLinkFormat.Bars, SizeRef: "88", Bars: new[]
            {
                new ModLinkBar("health", "maxHealth", null, "gp_mc_health_short", unchecked((int)0xFFE03232)),
                new ModLinkBar("food", null, 20, "gp_mc_food_short", unchecked((int)0xFFCD8C3C)),
            }),
            // The XP bar has no text of its own: it sits under the big level number.
            new("mc.xparmor",    "gp_mc_xparmor",    "mcgrp_player", "xpLevel", ModLinkFormat.Bars, BigRead: "xpLevel", SizeRef: "88", Bars: new[]
            {
                new ModLinkBar("xpProgress", null, null, "", unchecked((int)0xFF80FF20)),
                new ModLinkBar("armor", null, 20, "gp_mc_armor_short", unchecked((int)0xFFC8C8D2)),
            }),
            new("mc.gamemode",   "gp_mc_gamemode",   "mcgrp_player", "gameMode", ModLinkFormat.Text),

            new("mc.sprint",   "gp_mc_sprint",   "mcgrp_status", "sprinting", ModLinkFormat.Lamp, "key.sprint", "Ctrl"),
            new("mc.sneak",    "gp_mc_sneak",    "mcgrp_status", "sneaking", ModLinkFormat.Lamp, "key.sneak", "Shift"),
            new("mc.flying",   "gp_mc_flying",   "mcgrp_status", "flying", ModLinkFormat.Lamp),
            new("mc.swimming", "gp_mc_swimming", "mcgrp_status", "swimming", ModLinkFormat.Lamp),
            new("mc.gliding",  "gp_mc_gliding",  "mcgrp_status", "gliding", ModLinkFormat.Lamp),
            new("mc.riding",   "gp_mc_riding",   "mcgrp_status", "riding", ModLinkFormat.Lamp),
            new("mc.onfire",   "gp_mc_onfire",   "mcgrp_status", "onFire", ModLinkFormat.Lamp, AlarmWhenLit: true),
            new("mc.hudhidden","gp_mc_hidehud",  "mcgrp_status", "hudHidden", ModLinkFormat.Lamp, "key.toggleGui", "F1"),

            new("mc.dimension", "gp_mc_dimension", "mcgrp_world", "dimension", ModLinkFormat.Text),
            new("mc.biome",     "gp_mc_biome",     "mcgrp_world", "biome", ModLinkFormat.Text),
            new("mc.time",      "gp_mc_time",      "mcgrp_world", "clock", ModLinkFormat.Text, SizeRef: "88:88"),
            new("mc.day",       "gp_mc_day",       "mcgrp_world", "day", ModLinkFormat.Integer),
            new("mc.weather",   "gp_mc_weather",   "mcgrp_world", "weather", ModLinkFormat.Text),
            new("mc.light",     "gp_mc_light",     "mcgrp_world", "light", ModLinkFormat.Integer),

            new("mc.x",      "gp_mc_x",      "mcgrp_pos", "x", ModLinkFormat.Integer),
            new("mc.y",      "gp_mc_y",      "mcgrp_pos", "y", ModLinkFormat.Integer),
            new("mc.z",      "gp_mc_z",      "mcgrp_pos", "z", ModLinkFormat.Integer),
            new("mc.facing", "gp_mc_facing", "mcgrp_pos", "facing", ModLinkFormat.Text),
            new("mc.xyz",    "gp_mc_xyz",    "mcgrp_pos", "x", ModLinkFormat.Bars, SizeRef: "-8888", Bars: new[]
            {
                new ModLinkBar("x", null, null, "gp_mc_x", 0, ShowBar: false),
                new ModLinkBar("y", null, null, "gp_mc_y", 0, ShowBar: false),
                new ModLinkBar("z", null, null, "gp_mc_z", 0, ShowBar: false),
            }),
            new("mc.speed",  "gp_mc_speed",  "mcgrp_pos", "speed", ModLinkFormat.Speed),

            new("mc.helditem", "gp_mc_helditem", "mcgrp_hotbar", "heldItem", ModLinkFormat.Text),
            new("mc.slot1", "gp_mc_slot1", "mcgrp_hotbar", "slot", ModLinkFormat.Icon, "key.hotbar.1", "1", LitWhen: "1", Icon: "hotbar/1", IconRev: "slotRev1"),
            new("mc.slot2", "gp_mc_slot2", "mcgrp_hotbar", "slot", ModLinkFormat.Icon, "key.hotbar.2", "2", LitWhen: "2", Icon: "hotbar/2", IconRev: "slotRev2"),
            new("mc.slot3", "gp_mc_slot3", "mcgrp_hotbar", "slot", ModLinkFormat.Icon, "key.hotbar.3", "3", LitWhen: "3", Icon: "hotbar/3", IconRev: "slotRev3"),
            new("mc.slot4", "gp_mc_slot4", "mcgrp_hotbar", "slot", ModLinkFormat.Icon, "key.hotbar.4", "4", LitWhen: "4", Icon: "hotbar/4", IconRev: "slotRev4"),
            new("mc.slot5", "gp_mc_slot5", "mcgrp_hotbar", "slot", ModLinkFormat.Icon, "key.hotbar.5", "5", LitWhen: "5", Icon: "hotbar/5", IconRev: "slotRev5"),
            new("mc.slot6", "gp_mc_slot6", "mcgrp_hotbar", "slot", ModLinkFormat.Icon, "key.hotbar.6", "6", LitWhen: "6", Icon: "hotbar/6", IconRev: "slotRev6"),
            new("mc.slot7", "gp_mc_slot7", "mcgrp_hotbar", "slot", ModLinkFormat.Icon, "key.hotbar.7", "7", LitWhen: "7", Icon: "hotbar/7", IconRev: "slotRev7"),
            new("mc.slot8", "gp_mc_slot8", "mcgrp_hotbar", "slot", ModLinkFormat.Icon, "key.hotbar.8", "8", LitWhen: "8", Icon: "hotbar/8", IconRev: "slotRev8"),
            new("mc.slot9", "gp_mc_slot9", "mcgrp_hotbar", "slot", ModLinkFormat.Icon, "key.hotbar.9", "9", LitWhen: "9", Icon: "hotbar/9", IconRev: "slotRev9"),
            new("mc.drop",    "gp_mc_drop",    "mcgrp_hotbar", null, ModLinkFormat.Lamp, "key.drop", "Q"),
            new("mc.swap",    "gp_mc_swap",    "mcgrp_hotbar", null, ModLinkFormat.Lamp, "key.swapOffhand", "F"),

            new("mc.inventory",    "gp_mc_inventory",    "mcgrp_ui", null, ModLinkFormat.Lamp, "key.inventory", "E"),
            new("mc.chat",         "gp_mc_chat",         "mcgrp_ui", null, ModLinkFormat.Lamp, "key.chat", "T"),
            new("mc.command",      "gp_mc_command",      "mcgrp_ui", null, ModLinkFormat.Lamp, "key.command", "/"),
            new("mc.advancements", "gp_mc_advancements", "mcgrp_ui", null, ModLinkFormat.Lamp, "key.advancements", "L"),
            new("mc.social",       "gp_mc_social",       "mcgrp_ui", null, ModLinkFormat.Lamp, "key.socialInteractions", "P"),
            new("mc.perspective",  "gp_mc_perspective",  "mcgrp_ui", "perspective", ModLinkFormat.Text, "key.togglePerspective", "F5", SizeRef: "Front"),
            new("mc.screenshot",   "gp_mc_screenshot",   "mcgrp_ui", null, ModLinkFormat.Lamp, "key.screenshot", "F2"),
            new("mc.fullscreen",   "gp_mc_fullscreen",   "mcgrp_ui", null, ModLinkFormat.Lamp, "key.fullscreen", "F11"),
            new("mc.debug",        "gp_mc_debug",        "mcgrp_ui", null, ModLinkFormat.Lamp, "key.debug.overlay", "F3"),
            new("mc.fps",          "gp_mc_fps",          "mcgrp_ui", "fps", ModLinkFormat.Integer),
        },
        DownloadUrl: "https://github.com/FrankieDedo/K2-Link/releases?q=minecraft");

    // ------------------------------------------------------------------ Space Engineers

    /// <summary>Space Engineers. Binds are the <c>MyControlsSpace</c> names the game writes to
    /// <c>SpaceEngineers.cfg</c>; defaults are the ones <c>MySandboxGame</c> registers
    /// (<c>AddDefaultGameControl</c>), read from the game's own code. The readings follow what the
    /// player CONTROLS: in a cockpit "dampeners" and "speed" are the ship's, on foot the suit's.</summary>
    public static readonly ModLinkGame SpaceEngineers = new(
        SpaceEngineersId, "se.", 0, "K2 Link (mod)",
        new[]
        {
            ("segrp_flight", "🚀"),
            ("segrp_suit",   "👨‍🚀"),
            ("segrp_ship",   "🛰"),
            ("segrp_nav",    "🧭"),
            ("segrp_toolbar","🧰"),
            ("segrp_ui",     "🖥"),
        },
        new ModLinkItem[]
        {
            new("se.dampeners",  "gp_se_dampeners",  "segrp_flight", "dampeners", ModLinkFormat.Lamp, "DAMPING", "Z"),
            new("se.reldampers", "gp_se_reldampers", "segrp_flight", "relativeDampeners", ModLinkFormat.Lamp, "DAMPING_RELATIVE", "Ctrl + Z"),
            new("se.jetpack",    "gp_se_jetpack",    "segrp_flight", "jetpack", ModLinkFormat.Lamp, "THRUSTS", "X"),
            new("se.lights",     "gp_se_lights",     "segrp_flight", "lights", ModLinkFormat.Lamp, "HEADLIGHTS", "L"),
            new("se.gear",       "gp_se_gear",       "segrp_flight", "parked", ModLinkFormat.Lamp, "LANDING_GEAR", "P"),
            new("se.power",      "gp_se_power",      "segrp_flight", "shipPower", ModLinkFormat.Lamp, "TOGGLE_REACTORS", "Y"),
            new("se.handbrake",  "gp_se_handbrake",  "segrp_flight", "handbrake", ModLinkFormat.Lamp),
            new("se.speed",      "gp_se_speed",      "segrp_flight", "speed", ModLinkFormat.Speed),

            // Pressing Energy switches the ship's power (the player's choice: the key reads the reserve,
            // and the reserve is what that switch protects).
            new("se.energy",     "gp_se_energy",     "segrp_suit", "suitEnergy", ModLinkFormat.Percent, "TOGGLE_REACTORS", "Y", AlarmBelow: 0.2),
            new("se.oxygen",     "gp_se_oxygen",     "segrp_suit", "suitOxygen", ModLinkFormat.Percent, AlarmBelow: 0.2),
            new("se.hydrogen",   "gp_se_hydrogen",   "segrp_suit", "suitHydrogen", ModLinkFormat.Percent, AlarmBelow: 0.2),
            new("se.health",     "gp_se_health",     "segrp_suit", "health", ModLinkFormat.Percent, AlarmBelow: 0.3),
            new("se.helmet",     "gp_se_helmet",     "segrp_suit", "helmet", ModLinkFormat.Lamp, "HELMET", "J"),
            new("se.broadcast",  "gp_se_broadcast",  "segrp_suit", null, ModLinkFormat.Lamp, "BROADCASTING", "O"),

            new("se.shipname",   "gp_se_shipname",   "segrp_ship", "shipName", ModLinkFormat.Text),
            new("se.battery",    "gp_se_battery",    "segrp_ship", "shipBattery", ModLinkFormat.Percent, AlarmBelow: 0.2),
            new("se.shiph2",     "gp_se_shiph2",     "segrp_ship", "shipHydrogen", ModLinkFormat.Percent, AlarmBelow: 0.2),
            new("se.shipo2",     "gp_se_shipo2",     "segrp_ship", "shipOxygen", ModLinkFormat.Percent),
            new("se.cargo",      "gp_se_cargo",      "segrp_ship", "shipCargo", ModLinkFormat.Percent),
            new("se.mass",       "gp_se_mass",       "segrp_ship", "shipMass", ModLinkFormat.Number, Unit: "t"),
            new("se.connector",  "gp_se_connector",  "segrp_ship", "connectorLocked", ModLinkFormat.Lamp),
            new("se.jump",       "gp_se_jump",       "segrp_ship", "jumpCharge", ModLinkFormat.Percent),

            new("se.altitude",   "gp_se_altitude",   "segrp_nav", "altitude", ModLinkFormat.Distance),
            new("se.gravity",    "gp_se_gravity",    "segrp_nav", "gravity", ModLinkFormat.Number, Unit: "g"),
            new("se.planet",     "gp_se_planet",     "segrp_nav", "planet", ModLinkFormat.Text),
            new("se.incockpit",  "gp_se_incockpit",  "segrp_nav", "inCockpit", ModLinkFormat.Lamp),

            new("se.slot1", "gp_se_slot1", "segrp_toolbar", null, ModLinkFormat.Lamp, "SLOT1", "1"),
            new("se.slot2", "gp_se_slot2", "segrp_toolbar", null, ModLinkFormat.Lamp, "SLOT2", "2"),
            new("se.slot3", "gp_se_slot3", "segrp_toolbar", null, ModLinkFormat.Lamp, "SLOT3", "3"),
            new("se.slot4", "gp_se_slot4", "segrp_toolbar", null, ModLinkFormat.Lamp, "SLOT4", "4"),
            new("se.slot5", "gp_se_slot5", "segrp_toolbar", null, ModLinkFormat.Lamp, "SLOT5", "5"),
            new("se.slot6", "gp_se_slot6", "segrp_toolbar", null, ModLinkFormat.Lamp, "SLOT6", "6"),
            new("se.slot7", "gp_se_slot7", "segrp_toolbar", null, ModLinkFormat.Lamp, "SLOT7", "7"),
            new("se.slot8", "gp_se_slot8", "segrp_toolbar", null, ModLinkFormat.Lamp, "SLOT8", "8"),
            new("se.slot9", "gp_se_slot9", "segrp_toolbar", null, ModLinkFormat.Lamp, "SLOT9", "9"),
            new("se.slot0", "gp_se_slot0", "segrp_toolbar", null, ModLinkFormat.Lamp, "SLOT0", "0"),
            new("se.toolbarup",   "gp_se_toolbarup",   "segrp_toolbar", null, ModLinkFormat.Lamp, "TOOLBAR_UP", "."),
            new("se.toolbardown", "gp_se_toolbardown", "segrp_toolbar", null, ModLinkFormat.Lamp, "TOOLBAR_DOWN", ","),

            new("se.terminal",   "gp_se_terminal",   "segrp_ui", null, ModLinkFormat.Lamp, "TERMINAL", "K"),
            new("se.inventory",  "gp_se_inventory",  "segrp_ui", null, ModLinkFormat.Lamp, "INVENTORY", "I"),
            new("se.build",      "gp_se_build",      "segrp_ui", null, ModLinkFormat.Lamp, "BUILD_SCREEN", "G"),
            new("se.controlmenu","gp_se_controlmenu","segrp_ui", null, ModLinkFormat.Lamp, "CONTROL_MENU", "Minus"),
            new("se.remote",     "gp_se_remote",     "segrp_ui", null, ModLinkFormat.Lamp, "REMOTE_ACCESS_MENU", "Shift + K"),
            new("se.camera",     "gp_se_camera",     "segrp_ui", null, ModLinkFormat.Lamp, "CAMERA_MODE", "V"),
            new("se.hud",        "gp_se_hud",        "segrp_ui", null, ModLinkFormat.Lamp, "TOGGLE_HUD", "Tab"),
            new("se.signals",    "gp_se_signals",    "segrp_ui", null, ModLinkFormat.Lamp, "TOGGLE_SIGNALS", "H"),
            new("se.colorpicker","gp_se_colorpicker","segrp_ui", null, ModLinkFormat.Lamp, "COLOR_PICKER", "P"),
            new("se.chat",       "gp_se_chat",       "segrp_ui", null, ModLinkFormat.Lamp, "CHAT_SCREEN", "Enter"),
            new("se.players",    "gp_se_players",    "segrp_ui", null, ModLinkFormat.Lamp, "PLAYERS_SCREEN", "F3"),
            new("se.blueprints", "gp_se_blueprints", "segrp_ui", null, ModLinkFormat.Lamp, "BLUEPRINTS_MENU", "F10"),
            new("se.screenshot", "gp_se_screenshot", "segrp_ui", null, ModLinkFormat.Lamp, "SCREENSHOT", "F4"),
            new("se.quicksave",  "gp_se_quicksave",  "segrp_ui", null, ModLinkFormat.Lamp, "QUICK_SAVE", "Shift + F5"),
        },
        DownloadUrl: "https://steamcommunity.com/sharedfiles/filedetails/?id=3808623622");

    // ------------------------------------------------------------------ Fender Studio Pro

    public const string StudioProId = "studio_pro";

    /// <summary>ORed into <see cref="ModLinkItem.Mcu"/>: press the note with the MCU Shift button held.</summary>
    public const int McuShift = 0x100;

    /// <summary>ORed into <see cref="ModLinkItem.Mcu"/>: not a button but one detent of a Mackie
    /// Control encoder, whose CC number is the low byte (V-Pot 1-8 = 0x10-0x17, Jog wheel = 0x3C).
    /// Sent as a relative step (0x01 clockwise, 0x41 counter-clockwise), so the program stays the
    /// owner of the value and nothing jumps when it was moved elsewhere.</summary>
    public const int McuRotate = 0x200;

    /// <summary>ORed in with <see cref="McuRotate"/>: the counter-clockwise detent.</summary>
    public const int McuCcw = 0x400;

    /// <summary>Presses a <c>dp_studio</c> value from a host other than the DisplayPad (the Everest
    /// crown, a MacroPad key). Set by K2.App, where the MIDI transport lives.</summary>
    public static Action<string, Action<string>>? StudioPress;

    /// <summary>Not a Mackie Control button at all: the key that hands the pad back to the profile it
    /// was on (see <c>MainWindow.DpStudioLeave</c>). Kept in the vocabulary so it is picked, drawn
    /// and stored like every other Studio Pro key.</summary>
    public const int McuBack = -1;

    /// <summary>Fender Studio Pro (the former Studio One), driven as a Mackie Control surface: a key
    /// presses an MCU button (note on/off), and the LED the program lights on that note is the
    /// state the tile shows — recording, playing, looping, a track armed. Note numbers are the
    /// standard Mackie Control table; the program's manual lists which functions it implements but
    /// not the numbers, so every item here is UNVERIFIED against a running Studio Pro until a
    /// hardware pass (Loop and Click are the two the manual does not list).</summary>
    public static readonly ModLinkGame StudioPro = new(
        StudioProId, "sp.", 0, "Mackie Control (MIDI)",
        new[]
        {
            ("spgrp_transport", "▶"),
            ("spgrp_edit",      "✂"),
            ("spgrp_tracks",    "🎚"),
            ("spgrp_nav",       "🧭"),
            ("spgrp_knobs",     "◎"),
        },
        new[]
        {
            new ModLinkItem("sp.play",    "gp_sp_play",    "spgrp_transport", "play",    ModLinkFormat.Lamp, Mcu: 0x5E),
            new ModLinkItem("sp.stop",    "gp_sp_stop",    "spgrp_transport", "stop",    ModLinkFormat.Lamp, Mcu: 0x5D),
            new ModLinkItem("sp.record",  "gp_sp_record",  "spgrp_transport", "record",  ModLinkFormat.Lamp, Mcu: 0x5F, AlarmWhenLit: true),
            new ModLinkItem("sp.rewind",  "gp_sp_rewind",  "spgrp_transport", "rewind",  ModLinkFormat.Lamp, Mcu: 0x5B),
            new ModLinkItem("sp.forward", "gp_sp_forward", "spgrp_transport", "forward", ModLinkFormat.Lamp, Mcu: 0x5C),
            new ModLinkItem("sp.loop",    "gp_sp_loop",    "spgrp_transport", "loop",    ModLinkFormat.Lamp, Mcu: 0x56),
            new ModLinkItem("sp.click",   "gp_sp_click",   "spgrp_transport", "click",   ModLinkFormat.Lamp, Mcu: 0x59),
            new ModLinkItem("sp.marker",  "gp_sp_marker",  "spgrp_transport", null,      ModLinkFormat.Lamp, Mcu: 0x54),

            new ModLinkItem("sp.save",   "gp_sp_save",   "spgrp_edit", null, ModLinkFormat.Lamp, Mcu: 0x50),
            new ModLinkItem("sp.saveas", "gp_sp_saveas", "spgrp_edit", null, ModLinkFormat.Lamp, Mcu: 0x50 | McuShift),
            new ModLinkItem("sp.undo",   "gp_sp_undo",   "spgrp_edit", null, ModLinkFormat.Lamp, Mcu: 0x51),
            new ModLinkItem("sp.redo",   "gp_sp_redo",   "spgrp_edit", null, ModLinkFormat.Lamp, Mcu: 0x51 | McuShift),
            new ModLinkItem("sp.zoom",   "gp_sp_zoom",   "spgrp_edit", "zoom", ModLinkFormat.Lamp, Mcu: 0x64),
            new ModLinkItem("sp.up",     "gp_sp_up",     "spgrp_edit", null, ModLinkFormat.Lamp, Mcu: 0x60),
            new ModLinkItem("sp.down",   "gp_sp_down",   "spgrp_edit", null, ModLinkFormat.Lamp, Mcu: 0x61),
            new ModLinkItem("sp.left",   "gp_sp_left",   "spgrp_edit", null, ModLinkFormat.Lamp, Mcu: 0x62),
            new ModLinkItem("sp.right",  "gp_sp_right",  "spgrp_edit", null, ModLinkFormat.Lamp, Mcu: 0x63),
            new ModLinkItem("sp.timemode", "gp_sp_timemode", "spgrp_edit", null, ModLinkFormat.Lamp, Mcu: 0x35),

            new ModLinkItem("sp.anysolo", "gp_sp_anysolo", "spgrp_tracks", "anysolo", ModLinkFormat.Lamp, Mcu: 0x5A),
        }
        // One arm / solo / mute / select per fader strip: the eight tracks of the bank the program
        // currently shows (the nav keys below move that bank).
        .Concat(Enumerable.Range(1, 8).SelectMany(n => new[]
        {
            new ModLinkItem($"sp.arm{n}",    $"gp_sp_arm{n}",    "spgrp_tracks", $"arm{n}",    ModLinkFormat.Lamp, Mcu: 0x00 + n - 1, AlarmWhenLit: true, Hidden: true),
            new ModLinkItem($"sp.solo{n}",   $"gp_sp_solo{n}",   "spgrp_tracks", $"solo{n}",   ModLinkFormat.Lamp, Mcu: 0x08 + n - 1, Hidden: true),
            new ModLinkItem($"sp.mute{n}",   $"gp_sp_mute{n}",   "spgrp_tracks", $"mute{n}",   ModLinkFormat.Lamp, Mcu: 0x10 + n - 1, Hidden: true),
            new ModLinkItem($"sp.select{n}", $"gp_sp_select{n}", "spgrp_tracks", $"select{n}", ModLinkFormat.Lamp, Mcu: 0x18 + n - 1, Hidden: true),
        }))
        .Concat(new[]
        {
            new ModLinkItem("sp.bankprev", "gp_sp_bankprev", "spgrp_nav", null, ModLinkFormat.Lamp, Mcu: 0x2E),
            new ModLinkItem("sp.banknext", "gp_sp_banknext", "spgrp_nav", null, ModLinkFormat.Lamp, Mcu: 0x2F),
            new ModLinkItem("sp.trackprev", "gp_sp_trackprev", "spgrp_nav", null, ModLinkFormat.Lamp, Mcu: 0x30),
            new ModLinkItem("sp.tracknext", "gp_sp_tracknext", "spgrp_nav", null, ModLinkFormat.Lamp, Mcu: 0x31),
            new ModLinkItem("sp.flip",     "gp_sp_flip",     "spgrp_nav", "flip", ModLinkFormat.Lamp, Mcu: 0x32),
            new ModLinkItem("sp.globalview", "gp_sp_globalview", "spgrp_nav", "globalview", ModLinkFormat.Lamp, Mcu: 0x33),
            new ModLinkItem("sp.back", "gp_sp_back", "spgrp_nav", null, ModLinkFormat.Lamp, Mcu: McuBack),
        })
        // The encoders, one detent per press: meant for a dial's two rotation slots (the Everest
        // Max crown), or a pair of keys. V-Pot n follows what Studio Pro assigns to the strips
        // (pan by default); the Jog wheel moves the playhead.
        .Concat(Enumerable.Range(1, 8).SelectMany(n => new[]
        {
            new ModLinkItem($"sp.vpot{n}.cw",   $"gp_sp_vpot{n}_cw",   "spgrp_knobs", null, ModLinkFormat.Lamp, Mcu: McuRotate | (0x10 + n - 1), Hidden: true),
            new ModLinkItem($"sp.vpot{n}.ccw",  $"gp_sp_vpot{n}_ccw",  "spgrp_knobs", null, ModLinkFormat.Lamp, Mcu: McuRotate | McuCcw | (0x10 + n - 1), Hidden: true),
            new ModLinkItem($"sp.vpot{n}.push", $"gp_sp_vpot{n}_push", "spgrp_knobs", null, ModLinkFormat.Lamp, Mcu: 0x20 + n - 1, Hidden: true),
        }))
        .Concat(new[]
        {
            new ModLinkItem("sp.jog.cw",  "gp_sp_jog_cw",  "spgrp_knobs", null, ModLinkFormat.Lamp, Mcu: McuRotate | 0x3C, Hidden: true),
            new ModLinkItem("sp.jog.ccw", "gp_sp_jog_ccw", "spgrp_knobs", null, ModLinkFormat.Lamp, Mcu: McuRotate | McuCcw | 0x3C, Hidden: true),
        })
        // What the pickers offer for the hidden per-track / per-direction items above: one item
        // per function, completed in the action's configuration (track, direction, steps) —
        // see StudioFamilies / StudioCompose. No Mcu of their own: a bare family value presses
        // its first track / clockwise (StudioParse).
        .Concat(new[]
        {
            new ModLinkItem("sp.arm",    "gp_sp_arm",    "spgrp_tracks", null, ModLinkFormat.Lamp),
            new ModLinkItem("sp.solo",   "gp_sp_solo",   "spgrp_tracks", null, ModLinkFormat.Lamp),
            new ModLinkItem("sp.mute",   "gp_sp_mute",   "spgrp_tracks", null, ModLinkFormat.Lamp),
            new ModLinkItem("sp.select", "gp_sp_select", "spgrp_tracks", null, ModLinkFormat.Lamp),
            new ModLinkItem("sp.vpot",   "gp_sp_vpot",   "spgrp_knobs",  null, ModLinkFormat.Lamp),
            new ModLinkItem("sp.jog",    "gp_sp_jog",    "spgrp_knobs",  null, ModLinkFormat.Lamp),
        })
        .ToArray(),
        DownloadUrl: "https://www.tobias-erichsen.de/software/loopmidi.html", Midi: true);

    public static IReadOnlyList<ModLinkGame> Games { get; } = new[] { Minecraft, SpaceEngineers, StudioPro };

    private static readonly Dictionary<string, (ModLinkGame Game, ModLinkItem Item)> ByValue =
        Games.SelectMany(g => g.Items.Select(i => (g, i)))
             .ToDictionary(p => p.i.Value, p => (p.g, p.i), StringComparer.Ordinal);

    private static readonly Dictionary<string, (ModLinkGame Game, ModLinkItem Item)> ByLocKey =
        Games.SelectMany(g => g.Items.Select(i => (g, i)))
             .ToDictionary(p => p.i.LocKey, p => (p.g, p.i), StringComparer.Ordinal);

    /// <summary>Splits a stored value into the item and the OPTIONAL shortcut the user pinned by
    /// hand after a bar (<c>"se.dampeners|Ctrl + D"</c>), which outranks the game's bindings.</summary>
    public static (string Item, string? Keys) Split(string? value)
    {
        string v = (value ?? "").Trim();
        int bar = v.IndexOf('|');
        if (bar < 0) return (v, null);
        string keys = v[(bar + 1)..].Trim();
        return (v[..bar].Trim(), keys.Length > 0 ? keys : null);
    }

    /// <summary>The item a key stores, or null for a value no game knows. A Studio Pro value
    /// resolves to the concrete item it presses: the steps suffix is ignored and a bare family
    /// value is its default (track 1, clockwise) — see <see cref="StudioParse"/>.</summary>
    public static (ModLinkGame Game, ModLinkItem Item)? Find(string? value)
    {
        string item = Split(value).Item;
        if (StudioParse(item) is { } sp) item = StudioCompose(sp.Family, sp.Track, sp.Direction, 1);
        return ByValue.TryGetValue(item, out var hit) ? hit : null;
    }

    // ------------------------------------------------------------------ Studio Pro families

    /// <summary>Encoder direction of a Studio Pro V-Pot / Jog item.</summary>
    public const string DirCw = "cw", DirCcw = "ccw", DirPush = "push";

    /// <summary>The Studio Pro functions the picker shows as ONE item and completes in the
    /// action's configuration: whether it takes a track (1-8), a direction (and whether Push is
    /// one of them), and a number of encoder steps per press.</summary>
    public sealed record StudioFamily(string Value, bool Track, bool Direction, bool Push);

    public static readonly IReadOnlyList<StudioFamily> StudioFamilies = new[]
    {
        new StudioFamily("sp.arm",    Track: true,  Direction: false, Push: false),
        new StudioFamily("sp.solo",   Track: true,  Direction: false, Push: false),
        new StudioFamily("sp.mute",   Track: true,  Direction: false, Push: false),
        new StudioFamily("sp.select", Track: true,  Direction: false, Push: false),
        new StudioFamily("sp.vpot",   Track: true,  Direction: true,  Push: true),
        new StudioFamily("sp.jog",    Track: false, Direction: true,  Push: false),
    };

    public static StudioFamily? StudioFamilyOf(string? familyValue) =>
        StudioFamilies.FirstOrDefault(f => f.Value == familyValue);

    /// <summary>Most encoder steps one press can send. One Mackie Control relative value carries
    /// at most <see cref="McuStepsPerMessage"/> (4 bits); more are sent as several messages.</summary>
    public const int StudioMaxSteps = 64;

    /// <summary>Detents one relative encoder message can carry (its low 4 bits).</summary>
    public const int McuStepsPerMessage = 15;

    private static readonly System.Text.RegularExpressions.Regex StudioValueRx = new(
        @"^sp\.(?:(?<f>arm|solo|mute|select)(?<n>[1-8])?|(?<f>vpot)(?:(?<n>[1-8])\.(?<d>cw|ccw|push))?|(?<f>jog)(?:\.(?<d>cw|ccw))?)(?:\*(?<s>\d+))?$",
        System.Text.RegularExpressions.RegexOptions.CultureInvariant);

    /// <summary>Splits a Studio Pro value (<c>sp.solo3</c>, <c>sp.vpot2.ccw*4</c>, a bare family
    /// <c>sp.vpot</c>) into family, track, direction and steps; null for every other value
    /// (transport, edit, navigation keys).</summary>
    public static (string Family, int Track, string Direction, int Steps)? StudioParse(string? value)
    {
        var m = StudioValueRx.Match(Split(value).Item);
        if (!m.Success) return null;
        int track = m.Groups["n"].Success ? m.Groups["n"].Value[0] - '0' : 1;
        string dir = m.Groups["d"].Success ? m.Groups["d"].Value : DirCw;
        int steps = m.Groups["s"].Success && int.TryParse(m.Groups["s"].Value, out int s) ? s : 1;
        return ("sp." + m.Groups["f"].Value, track, dir, Math.Clamp(steps, 1, StudioMaxSteps));
    }

    /// <summary>The stored value for a family with its parameters — the hidden concrete item
    /// (<c>sp.solo3</c>, <c>sp.vpot2.ccw</c>) plus <c>*steps</c> when a turn sends more than one.</summary>
    public static string StudioCompose(string family, int track, string direction, int steps)
    {
        track = Math.Clamp(track, 1, 8);
        steps = Math.Clamp(steps, 1, StudioMaxSteps);
        string item = family switch
        {
            "sp.vpot" => $"sp.vpot{track}.{direction}",
            "sp.jog"  => $"sp.jog.{(direction == DirCcw ? DirCcw : DirCw)}",
            _         => family + track,
        };
        bool turns = family is "sp.vpot" or "sp.jog" && direction != DirPush;
        return turns && steps > 1 ? $"{item}*{steps}" : item;
    }

    /// <summary>The item behind a catalogue tile's caption loc key — how a plain <c>keys</c> tile
    /// is matched to the control it presses, the same identity Deadside's tiles use.</summary>
    public static (ModLinkGame Game, ModLinkItem Item)? FindByLocKey(string? locKey) =>
        locKey is not null && ByLocKey.TryGetValue(locKey, out var hit) ? hit : null;

    public static ModLinkGame? GameFor(string? profileId) =>
        Games.FirstOrDefault(g => string.Equals(g.ProfileId, profileId, StringComparison.Ordinal));

    /// <summary>Every item a <c>dp_modlink</c> key can hold (the live ones), for the value combos.</summary>
    public static IEnumerable<ModLinkItem> LiveItems() =>
        Games.Where(g => !g.Midi).SelectMany(g => g.Items).Where(i => i.Read is not null);

    /// <summary>What a <c>dp_studio</c> picker offers: every item but the hidden per-track ones,
    /// which are reached through their family (see <see cref="StudioFamilies"/>).</summary>
    public static IEnumerable<ModLinkItem> StudioItems() => StudioPro.Items.Where(i => !i.Hidden);

    /// <summary>The picker's families for one game: live items as <see cref="ActionType"/>,
    /// plain commands as ordinary <c>keys</c> actions carrying the shipped default.</summary>
    public static (string LocKey, string Glyph, ActionTypeHelper.GameCommand[] Items)[] Families(ModLinkGame game) =>
        game.Groups
            .Select(g => (g.LocKey, g.Glyph, game.Items
                .Where(i => i.GroupLocKey == g.LocKey)
                .Select(i => i.Read is null && i.Mcu is null
                    ? new ActionTypeHelper.GameCommand("keys", i.Keys ?? "", i.LocKey)
                    : new ActionTypeHelper.GameCommand(game.Midi ? StudioActionType : ActionType, i.Value, i.LocKey))
                .ToArray()))
            .Where(f => f.Item3.Length > 0)
            .ToArray();
}
