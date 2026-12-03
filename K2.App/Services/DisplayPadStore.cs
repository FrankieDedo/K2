using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using K2.Core;
using Microsoft.Data.Sqlite;

namespace K2.App.Services;

/// <summary>
/// Persistence of DisplayPad key actions/images in the K2.App (x86) process.
/// Uses the same schema as <c>K2.DisplayPad.Services.StateStore</c> but on a
/// separate database (<c>K2.DisplayPad.AppSide/state.db</c>) to avoid
/// concurrent locking between the two processes.
/// </summary>
public sealed class DisplayPadStore : IDisposable
{
    private readonly SqliteConnection _conn;

    public DisplayPadStore()
    {
        var dir = K2Paths.For("K2.DisplayPad.AppSide");
        Directory.CreateDirectory(dir);
        string dbPath = Path.Combine(dir, "state.db");
        _conn = new SqliteConnection($"Data Source={dbPath};Cache=Shared");
        _conn.Open();
        EnsureSchema();
        PurgeEmptyProfileSettings();
    }

    /// <summary>One-time tidy-up (2026-08-21): before profile deletion started really
    /// deleting its rows (see the ClearProfile/DeleteProfile change of the same date), a
    /// deleted profile left its <c>profile.*</c> keys behind as empty strings — an empty
    /// value already means "not set" everywhere they are read, so the rows were pure
    /// clutter that made a wiped store look like it still had profiles in it. Drops them
    /// on open; no-ops from then on.</summary>
    private void PurgeEmptyProfileSettings()
    {
        using var cmd = _conn.CreateCommand();
        cmd.CommandText = "DELETE FROM Settings WHERE Value = '' AND substr(Key, 1, 8) = 'profile.'";
        cmd.ExecuteNonQuery();
    }

    private void EnsureSchema()
    {
        // Migrate: if Buttons exists without PageId, recreate with new PK
        if (TableExists("Buttons") && !ColumnExists("Buttons", "PageId"))
        {
            Exec("ALTER TABLE Buttons RENAME TO Buttons_old");
            Exec(@"CREATE TABLE Buttons (
                DeviceId     INTEGER NOT NULL,
                Profile      INTEGER NOT NULL,
                PageId       INTEGER NOT NULL DEFAULT 0,
                ButtonIndex  INTEGER NOT NULL,
                ImagePath    TEXT,
                ActionType   TEXT,
                ActionValue  TEXT,
                IconSpec     TEXT,
                PRIMARY KEY (DeviceId, Profile, PageId, ButtonIndex)
            )");
            Exec(@"INSERT INTO Buttons (DeviceId, Profile, PageId, ButtonIndex, ImagePath, ActionType, ActionValue)
                   SELECT DeviceId, Profile, 0, ButtonIndex, ImagePath, ActionType, ActionValue FROM Buttons_old");
            Exec("DROP TABLE Buttons_old");
        }

        Exec(@"CREATE TABLE IF NOT EXISTS Buttons (
            DeviceId     INTEGER NOT NULL,
            Profile      INTEGER NOT NULL,
            PageId       INTEGER NOT NULL DEFAULT 0,
            ButtonIndex  INTEGER NOT NULL,
            ImagePath    TEXT,
            ActionType   TEXT,
            ActionValue  TEXT,
            IconSpec     TEXT,
            PRIMARY KEY (DeviceId, Profile, PageId, ButtonIndex)
        )");
        // Per-key icon settings (KeyIconSpec JSON — "default icon" flag, caption text, font,
        // colors, rotation). Added 2026-08-24 as a plain nullable column so existing rows keep
        // working: a NULL spec means "legacy key, infer from whether it has a picture".
        if (!ColumnExists("Buttons", "IconSpec"))
            Exec("ALTER TABLE Buttons ADD COLUMN IconSpec TEXT");

        Exec(@"CREATE TABLE IF NOT EXISTS Settings (
            Key   TEXT PRIMARY KEY,
            Value TEXT
        )");
    }

    private bool TableExists(string name)
    {
        using var cmd = _conn.CreateCommand();
        cmd.CommandText = "SELECT COUNT(*) FROM sqlite_master WHERE type='table' AND name=$n";
        cmd.Parameters.AddWithValue("$n", name);
        return (long)(cmd.ExecuteScalar() ?? 0L) > 0;
    }

    private bool ColumnExists(string table, string column)
    {
        using var cmd = _conn.CreateCommand();
        cmd.CommandText = $"PRAGMA table_info({table})";
        using var r = cmd.ExecuteReader();
        while (r.Read())
            if (r.GetString(1) == column) return true;
        return false;
    }

    private void Exec(string sql)
    {
        using var cmd = _conn.CreateCommand();
        cmd.CommandText = sql;
        cmd.ExecuteNonQuery();
    }

    /// <summary>Saves a button on a specific page (pageId=0 = root page).</summary>
    public void SaveButton(int deviceId, int profile, int pageId, int btn,
        string? imagePath, string? actionType, string? actionValue)
    {
        using var cmd = _conn.CreateCommand();
        cmd.CommandText = @"
INSERT INTO Buttons(DeviceId, Profile, PageId, ButtonIndex, ImagePath, ActionType, ActionValue)
VALUES ($d, $p, $pg, $b, $img, $at, $av)
ON CONFLICT(DeviceId, Profile, PageId, ButtonIndex) DO UPDATE SET
  ImagePath=excluded.ImagePath, ActionType=excluded.ActionType, ActionValue=excluded.ActionValue";
        cmd.Parameters.AddWithValue("$d",   deviceId);
        cmd.Parameters.AddWithValue("$p",   profile);
        cmd.Parameters.AddWithValue("$pg",  pageId);
        cmd.Parameters.AddWithValue("$b",   btn);
        cmd.Parameters.AddWithValue("$img", (object?)imagePath   ?? DBNull.Value);
        cmd.Parameters.AddWithValue("$at",  (object?)actionType  ?? DBNull.Value);
        cmd.Parameters.AddWithValue("$av",  (object?)actionValue ?? DBNull.Value);
        cmd.ExecuteNonQuery();
    }

    /// <summary>Removes a button's row from a page entirely (the key goes back to never-touched).</summary>
    public void DeleteButton(int deviceId, int profile, int pageId, int btn)
    {
        using var cmd = _conn.CreateCommand();
        cmd.CommandText = "DELETE FROM Buttons WHERE DeviceId=$d AND Profile=$p AND PageId=$pg AND ButtonIndex=$b";
        cmd.Parameters.AddWithValue("$d",  deviceId);
        cmd.Parameters.AddWithValue("$p",  profile);
        cmd.Parameters.AddWithValue("$pg", pageId);
        cmd.Parameters.AddWithValue("$b",  btn);
        cmd.ExecuteNonQuery();
    }

    /// <summary>Moves rows of one page to new key positions in one go (<paramref name="moves"/>:
    /// from → to; every target must be free or itself moved away). Done through temporary indices
    /// so overlapping shifts (1→2, 2→3) don't collide on the primary key.</summary>
    public void MoveButtons(int deviceId, int profile, int pageId, IReadOnlyList<(int From, int To)> moves)
    {
        if (moves.Count == 0) return;
        using var tx = _conn.BeginTransaction();
        void Move(int from, int to)
        {
            using var cmd = _conn.CreateCommand();
            cmd.Transaction = tx;
            cmd.CommandText = "UPDATE Buttons SET ButtonIndex=$to WHERE DeviceId=$d AND Profile=$p AND PageId=$pg AND ButtonIndex=$from";
            cmd.Parameters.AddWithValue("$d",  deviceId);
            cmd.Parameters.AddWithValue("$p",  profile);
            cmd.Parameters.AddWithValue("$pg", pageId);
            cmd.Parameters.AddWithValue("$from", from);
            cmd.Parameters.AddWithValue("$to",   to);
            cmd.ExecuteNonQuery();
        }
        foreach (var (from, to) in moves) Move(from, 1000 + to);
        foreach (var (_, to) in moves) Move(1000 + to, to);
        tx.Commit();
    }

    /// <summary>Backward-compat overload — saves to root page (pageId=0).</summary>
    public void SaveButton(int deviceId, int profile, int btn,
        string? imagePath, string? actionType, string? actionValue)
        => SaveButton(deviceId, profile, 0, btn, imagePath, actionType, actionValue);

    /// <summary>
    /// Stores the key's icon settings (<see cref="K2.Core.KeyIconSpec"/> JSON, null to clear).
    /// Deliberately separate from <see cref="SaveButton"/>: that one is called from a dozen
    /// places that know nothing about icon styling (swap, import, media dock, screensaver…),
    /// and its UPSERT leaves this column untouched so those paths preserve whatever the key
    /// already had. Call it right AFTER a SaveButton for the same key, so the row exists.
    /// </summary>
    public void SaveIconSpec(int deviceId, int profile, int pageId, int btn, string? specJson)
    {
        using var cmd = _conn.CreateCommand();
        cmd.CommandText = @"
INSERT INTO Buttons(DeviceId, Profile, PageId, ButtonIndex, IconSpec)
VALUES ($d, $p, $pg, $b, $s)
ON CONFLICT(DeviceId, Profile, PageId, ButtonIndex) DO UPDATE SET IconSpec=excluded.IconSpec";
        cmd.Parameters.AddWithValue("$d",  deviceId);
        cmd.Parameters.AddWithValue("$p",  profile);
        cmd.Parameters.AddWithValue("$pg", pageId);
        cmd.Parameters.AddWithValue("$b",  btn);
        cmd.Parameters.AddWithValue("$s",  (object?)specJson ?? DBNull.Value);
        cmd.ExecuteNonQuery();
    }

    /// <summary>Loads buttons for a specific page within a profile.</summary>
    public IReadOnlyList<DpButtonRecord> LoadPage(int deviceId, int profile, int pageId)
    {
        var result = new List<DpButtonRecord>();
        using var cmd = _conn.CreateCommand();
        cmd.CommandText = @"SELECT PageId, ButtonIndex, ImagePath, ActionType, ActionValue, IconSpec
                            FROM Buttons WHERE DeviceId=$d AND Profile=$p AND PageId=$pg
                            ORDER BY ButtonIndex";
        cmd.Parameters.AddWithValue("$d",  deviceId);
        cmd.Parameters.AddWithValue("$p",  profile);
        cmd.Parameters.AddWithValue("$pg", pageId);
        using var r = cmd.ExecuteReader();
        while (r.Read())
            AddButtonRow(result, deviceId, profile, r);
        return result;
    }

    /// <summary>Loads ALL buttons across all pages for a profile (used by import/upload flows).</summary>
    public IReadOnlyList<DpButtonRecord> LoadAllButtons(int deviceId, int profile)
    {
        var result = new List<DpButtonRecord>();
        using var cmd = _conn.CreateCommand();
        cmd.CommandText = @"SELECT PageId, ButtonIndex, ImagePath, ActionType, ActionValue, IconSpec
                            FROM Buttons WHERE DeviceId=$d AND Profile=$p
                            ORDER BY PageId, ButtonIndex";
        cmd.Parameters.AddWithValue("$d", deviceId);
        cmd.Parameters.AddWithValue("$p", profile);
        using var r = cmd.ExecuteReader();
        while (r.Read())
            AddButtonRow(result, deviceId, profile, r);
        return result;
    }

    /// <summary>
    /// Materializes one Buttons row (PageId, ButtonIndex, ImagePath, ActionType, ActionValue
    /// in that SELECT order). A leftover <c>bc:Default</c> action from an old BC import is
    /// no mapping at all: the row is dropped outright, unless it carries an icon — then the
    /// icon is kept and only the action is discarded.
    /// </summary>
    private static void AddButtonRow(List<DpButtonRecord> result, int deviceId, int profile,
        SqliteDataReader r)
    {
        string? img = r.IsDBNull(2) ? null : r.GetString(2);
        string? at  = r.IsDBNull(3) ? null : r.GetString(3);
        string? av  = r.IsDBNull(4) ? null : r.GetString(4);
        if (BaseCampDbImporter.IsBcDefaultAction(at))
        {
            if (img is null) return;
            at = null; av = null;
        }
        string? spec = r.FieldCount > 5 && !r.IsDBNull(5) ? r.GetString(5) : null;
        result.Add(new DpButtonRecord(deviceId, profile, r.GetInt32(0), r.GetInt32(1), img, at, av, spec));
    }

    /// <summary>Legacy alias — loads root page (pageId=0) only.</summary>
    public IReadOnlyList<DpButtonRecord> LoadProfile(int deviceId, int profile)
        => LoadPage(deviceId, profile, 0);

    /// <summary>
    /// Allocates a fresh, unused page ID for a new folder sub-page on this device/profile
    /// (0 is always the root page). Computed fresh from the current DB state — the max of
    /// any page a button already lives on, and the max "dp_folder" ActionValue pointing at
    /// a page (which may still be completely empty, e.g. right after creation) — rather than
    /// a persisted counter, so it can never collide with page IDs brought in by a BaseCamp.db
    /// import (which uses BC's own arbitrary page IDs).
    /// </summary>
    public int AllocatePageId(int deviceId, int profile)
    {
        int max = 0;
        using (var cmd = _conn.CreateCommand())
        {
            cmd.CommandText = "SELECT MAX(PageId) FROM Buttons WHERE DeviceId=$d AND Profile=$p";
            cmd.Parameters.AddWithValue("$d", deviceId);
            cmd.Parameters.AddWithValue("$p", profile);
            if (cmd.ExecuteScalar() is long l) max = (int)l;
        }
        using (var cmd = _conn.CreateCommand())
        {
            cmd.CommandText = @"SELECT MAX(CAST(ActionValue AS INTEGER)) FROM Buttons
                                WHERE DeviceId=$d AND Profile=$p AND ActionType IN ('dp_folder','dp_wheel')";
            cmd.Parameters.AddWithValue("$d", deviceId);
            cmd.Parameters.AddWithValue("$p", profile);
            if (cmd.ExecuteScalar() is long l && l > max) max = (int)l;
        }
        return max + 1;
    }

    /// <summary>Every key currently configured with the given action (e.g. macro assignment lookup).</summary>
    public List<(int DeviceId, int Profile, int PageId, int ButtonIndex)> GetKeysByAction(string actionType, string actionValue)
    {
        var result = new List<(int, int, int, int)>();
        using var cmd = _conn.CreateCommand();
        cmd.CommandText = @"SELECT DeviceId, Profile, PageId, ButtonIndex FROM Buttons
                            WHERE ActionType=$t AND ActionValue=$v
                            ORDER BY DeviceId, Profile, PageId, ButtonIndex";
        cmd.Parameters.AddWithValue("$t", actionType);
        cmd.Parameters.AddWithValue("$v", actionValue);
        using var r = cmd.ExecuteReader();
        while (r.Read())
            result.Add((r.GetInt32(0), r.GetInt32(1), r.GetInt32(2), r.GetInt32(3)));
        return result;
    }

    /// <summary>
    /// Makes <paramref name="toId"/> a copy of <paramref name="fromId"/>: every profile and page
    /// (keys, actions, icons — the picture FILES are shared, not copied) and every per-device /
    /// per-profile setting, replacing whatever <paramref name="toId"/> had. The mounting
    /// rotation and the pad's own name are left out: they belong to the source pad. Used to load a
    /// physical DisplayPad onto a virtual one (K2 Camping Tent).
    /// </summary>
    public void CopyDevice(int fromId, int toId)
    {
        if (fromId == toId) return;
        using var tx = _conn.BeginTransaction();
        using (var cmd = _conn.CreateCommand())
        {
            cmd.Transaction = tx;
            cmd.CommandText = @"DELETE FROM Buttons WHERE DeviceId=$to;
                INSERT INTO Buttons (DeviceId, Profile, PageId, ButtonIndex, ImagePath, ActionType, ActionValue, IconSpec)
                SELECT $to, Profile, PageId, ButtonIndex, ImagePath, ActionType, ActionValue, IconSpec
                FROM Buttons WHERE DeviceId=$from";
            cmd.Parameters.AddWithValue("$from", fromId);
            cmd.Parameters.AddWithValue("$to", toId);
            cmd.ExecuteNonQuery();
        }
        foreach (string ns in new[] { "device", "profile", "dp.fullscreen", "spotify" })
        {
            string from = $"{ns}.{fromId}.", to = $"{ns}.{toId}.";
            using var cmd = _conn.CreateCommand();
            cmd.Transaction = tx;
            cmd.CommandText = @"DELETE FROM Settings WHERE substr(Key, 1, length($to)) = $to;
                INSERT INTO Settings (Key, Value)
                SELECT $to || substr(Key, length($from) + 1), Value FROM Settings
                WHERE substr(Key, 1, length($from)) = $from
                  AND Key NOT LIKE '%rotation%' AND Key <> $from || 'name'";
            cmd.Parameters.AddWithValue("$from", from);
            cmd.Parameters.AddWithValue("$to", to);
            cmd.ExecuteNonQuery();
        }
        tx.Commit();
    }

    public void ClearProfile(int deviceId, int profile)
    {
        using var cmd = _conn.CreateCommand();
        cmd.CommandText = "DELETE FROM Buttons WHERE DeviceId=$d AND Profile=$p";
        cmd.Parameters.AddWithValue("$d", deviceId);
        cmd.Parameters.AddWithValue("$p", profile);
        cmd.ExecuteNonQuery();
    }

    /// <summary>Deletes a profile completely: its buttons (every page) plus EVERY Settings
    /// row it owns — <c>profile.{deviceId}.{slot}.*</c> (name/launchExe) and the per-page
    /// fullscreen image/screensaver state under <c>dp.fullscreen.{deviceId}.{slot}.*</c>.
    /// ADDED 2026-08-21: DpDeleteProfileSlot used to call <see cref="ClearProfile"/> and
    /// then blank name/launchExe with an empty string, leaving the deleted profile's rows
    /// in the Settings table for good.</summary>
    public void DeleteProfile(int deviceId, int profile)
    {
        ClearProfile(deviceId, profile);
        DeleteSettingsWithPrefix(
            $"profile.{deviceId}.{profile}.", $"dp.fullscreen.{deviceId}.{profile}.");
    }

    /// <summary>Deletes every Settings row whose Key starts with one of
    /// <paramref name="prefixes"/> — the per-profile namespaces are all
    /// <c>&lt;something&gt;.{slot}.</c>-shaped, so an exact prefix match (no LIKE/GLOB
    /// wildcards to escape) is enough. Used by profile deletion, which must remove the
    /// rows rather than blank them.</summary>
    public void DeleteSettingsWithPrefix(params string[] prefixes)
    {
        foreach (var prefix in prefixes)
        {
            using var cmd = _conn.CreateCommand();
            cmd.CommandText = "DELETE FROM Settings WHERE substr(Key, 1, length($p)) = $p";
            cmd.Parameters.AddWithValue("$p", prefix);
            cmd.ExecuteNonQuery();
        }
    }

    /// <summary>
    /// Every Settings row whose Key starts with <paramref name="prefix"/>, keyed by what
    /// FOLLOWS the prefix (<c>settings.p3.game_mode</c> under prefix <c>settings.p3.</c>
    /// comes back as <c>game_mode</c>). Exact prefix match, no LIKE/GLOB wildcards to
    /// escape — same shape as <see cref="DeleteSettingsWithPrefix"/>.
    /// <para>Added 2026-08-22 for the profile exporters: a K2-format export carries the
    /// whole per-profile settings namespace verbatim (see <c>K2ProfileSettingsXml</c>),
    /// so panels can gain settings without every exporter needing a new hand-written
    /// field.</para>
    /// </summary>
    public IReadOnlyDictionary<string, string> GetSettingsWithPrefix(string prefix)
    {
        var result = new Dictionary<string, string>(StringComparer.Ordinal);
        using var cmd = _conn.CreateCommand();
        cmd.CommandText = "SELECT Key, Value FROM Settings WHERE substr(Key, 1, length($p)) = $p";
        cmd.Parameters.AddWithValue("$p", prefix);
        using var r = cmd.ExecuteReader();
        while (r.Read())
        {
            string key = r.GetString(0);
            result[key[prefix.Length..]] = r.IsDBNull(1) ? "" : r.GetString(1);
        }
        return result;
    }


    /// <summary>Wipes every device's buttons/settings (profiles, pages, fullscreen images,
    /// folder names, rotation) — used by the app-wide "Restore all defaults" (Settings tab).
    /// Per-device "Restore defaults" instead reuses <see cref="ClearProfile"/> directly.</summary>
    public void ResetAllData()
    {
        using var cmd = _conn.CreateCommand();
        cmd.CommandText = "DELETE FROM Buttons; DELETE FROM Settings;";
        cmd.ExecuteNonQuery();
    }

    // ---- Settings ----

    public string? GetSetting(string key)
    {
        using var cmd = _conn.CreateCommand();
        cmd.CommandText = "SELECT Value FROM Settings WHERE Key=$k";
        cmd.Parameters.AddWithValue("$k", key);
        var o = cmd.ExecuteScalar();
        return o is null or DBNull ? null : o.ToString();
    }

    public void SetSetting(string key, string value)
    {
        using var cmd = _conn.CreateCommand();
        cmd.CommandText = @"INSERT INTO Settings(Key, Value) VALUES ($k, $v)
ON CONFLICT(Key) DO UPDATE SET Value=excluded.Value";
        cmd.Parameters.AddWithValue("$k", key);
        cmd.Parameters.AddWithValue("$v", value);
        cmd.ExecuteNonQuery();
    }

    /// <summary>Every device id this store has ever saved keys for — including pads that are not
    /// plugged in right now.
    ///
    /// <para>A DisplayPad's id is not stable across sessions: unplug one, or change the order they
    /// enumerate in, and the same physical pad comes back under a different id, leaving its old
    /// rows behind. Anything that has to CLEAN UP after itself must therefore walk this list and
    /// not the set of connected devices, or it will keep tidying the pad in front of it while the
    /// mess accumulates on the ids nobody looks at any more.</para></summary>
    public List<int> GetKnownDeviceIds()
    {
        var result = new List<int>();
        using var cmd = _conn.CreateCommand();
        cmd.CommandText = "SELECT DISTINCT DeviceId FROM Buttons ORDER BY DeviceId";
        using var r = cmd.ExecuteReader();
        while (r.Read()) result.Add(r.GetInt32(0));
        return result;
    }

    /// <summary>Returns the profile slots that have at least one saved key for the device.</summary>
    public List<int> GetExistingProfiles(int deviceId)
    {
        var result = new List<int>();
        using var cmd = _conn.CreateCommand();
        cmd.CommandText = "SELECT DISTINCT Profile FROM Buttons WHERE DeviceId=$d ORDER BY Profile";
        cmd.Parameters.AddWithValue("$d", deviceId);
        using var r = cmd.ExecuteReader();
        while (r.Read()) result.Add(r.GetInt32(0));
        return result;
    }

    public int GetCurrentProfile(int deviceId, int fallback = 1)
    {
        // No upper bound: DisplayPad profiles are pure K2-side bookkeeping (no firmware
        // slot cap, unlike Everest/MacroPad's real 5-slot FW_NUM_PROFILE) — see
        // MainWindow.DisplayPad.cs's DpSwitchProfile doc comment.
        var s = GetSetting($"device.{deviceId}.currentProfile");
        return int.TryParse(s, out var v) && v >= 1 ? v : fallback;
    }

    public void SetCurrentProfile(int deviceId, int profile) =>
        SetSetting($"device.{deviceId}.currentProfile", profile.ToString());

    public int GetRotation(int deviceId)
    {
        var s = GetSetting($"device.{deviceId}.rotation");
        return s switch { "90" => 90, "270" => 270, _ => 0 };
    }

    public void SetRotation(int deviceId, int rotation) =>
        SetSetting($"device.{deviceId}.rotation", rotation.ToString());

    /// <summary>Last brightness the user picked for this pad (0..100), or null if never set.
    /// Per device: each DisplayPad keeps its own level.</summary>
    public int? GetBrightness(int deviceId) =>
        int.TryParse(GetSetting($"device.{deviceId}.brightness"), out var v) && v is >= 0 and <= 100 ? v : null;

    public void SetBrightness(int deviceId, int level) =>
        SetSetting($"device.{deviceId}.brightness", level.ToString());

    // ---------- default icon background (device-scoped, all profiles/pages) ----------

    /// <summary>Absolute path of the pad's "default icon background" PNG (Settings tab), or
    /// null if none is set or the file no longer exists. Painted behind every auto-generated
    /// default icon on this device in place of the background colour — see
    /// <c>IconStyleScope.OverrideBgImage</c> / <c>MainWindow.DisplayPad.cs</c>'s
    /// <c>DpWithDefaultBg</c> / <c>DpRerenderDefaultIcons</c>.</summary>
    public string? GetDefaultBgImage(int deviceId)
    {
        var p = GetSetting($"device.{deviceId}.defaultBgImage");
        return !string.IsNullOrEmpty(p) && File.Exists(p) ? p : null;
    }

    public void SetDefaultBgImage(int deviceId, string path) =>
        SetSetting($"device.{deviceId}.defaultBgImage", path);

    public void ClearDefaultBgImage(int deviceId) =>
        SetSetting($"device.{deviceId}.defaultBgImage", "");

    // ---------- profile names ----------

    public string? GetProfileName(int deviceId, int slot)
    {
        var v = GetSetting($"profile.{deviceId}.{slot}.name");
        return string.IsNullOrWhiteSpace(v) ? null : v;
    }

    public void SetProfileName(int deviceId, int slot, string name) =>
        SetSetting($"profile.{deviceId}.{slot}.name", name.Trim());

    // ---------- folder (sub-page) names ----------

    public string? GetFolderName(int pageId)
    {
        var v = GetSetting($"folder.{pageId}.name");
        return string.IsNullOrWhiteSpace(v) ? null : v;
    }

    public void SetFolderName(int pageId, string name) =>
        SetSetting($"folder.{pageId}.name", name.Trim());

    /// <summary>Renames an existing page — thin, named wrapper over <see cref="SetFolderName"/>
    /// used by the "Page" action type's rename flow in <c>ButtonActionDialog</c>.</summary>
    public void RenamePage(int pageId, string name) => SetFolderName(pageId, name);

    /// <summary>Clears ActionType/ActionValue (keeping ImagePath — only the navigation
    /// target goes away, not the tile's picture) on every key across this device+profile
    /// currently configured with the given action. Used by <see cref="DeletePage"/> so a
    /// deleted page's "dp_folder" references don't turn into dead links.</summary>
    private void ClearActionEverywhere(int deviceId, int profile, string actionType, string actionValue)
    {
        using var cmd = _conn.CreateCommand();
        cmd.CommandText = @"UPDATE Buttons SET ActionType=NULL, ActionValue=NULL
                            WHERE DeviceId=$d AND Profile=$p AND ActionType=$t AND ActionValue=$v";
        cmd.Parameters.AddWithValue("$d", deviceId);
        cmd.Parameters.AddWithValue("$p", profile);
        cmd.Parameters.AddWithValue("$t", actionType);
        cmd.Parameters.AddWithValue("$v", actionValue);
        cmd.ExecuteNonQuery();
    }

    /// <summary>
    /// Deletes a folder sub-page entirely: its own button rows (the page's contents), its
    /// stored name, and clears (without touching the tile picture of) every key elsewhere on
    /// this device+profile that navigated into it — otherwise that key would become a dead
    /// link. Pages nested INSIDE the deleted page (a "dp_folder" key living on one of its
    /// buttons, pointing at yet another page) are NOT recursively deleted — they become
    /// unreachable but their rows stay in the DB; out of scope for a first cut of deletion.
    /// </summary>
    public void DeletePage(int deviceId, int profile, int pageId)
    {
        ClearActionEverywhere(deviceId, profile, "dp_folder", pageId.ToString());
        ClearActionEverywhere(deviceId, profile, "dp_wheel", pageId.ToString());   // an action wheel is a page too

        using (var cmd = _conn.CreateCommand())
        {
            cmd.CommandText = "DELETE FROM Buttons WHERE DeviceId=$d AND Profile=$p AND PageId=$pg";
            cmd.Parameters.AddWithValue("$d", deviceId);
            cmd.Parameters.AddWithValue("$p", profile);
            cmd.Parameters.AddWithValue("$pg", pageId);
            cmd.ExecuteNonQuery();
        }
        SetSetting($"folder.{pageId}.name", "");
        SetWheelColor(pageId, null);
    }

    /// <summary>One key that opens a sub-page: where it lives (profile, page, button), how it
    /// opens it (<c>dp_folder</c> or <c>dp_wheel</c>) and which page it opens.</summary>
    public readonly record struct PageRef(int Profile, int ParentPageId, int ButtonIndex, string Type, int ChildPageId);

    /// <summary>Every key on this device that opens a sub-page — the plain <c>dp_folder</c>/
    /// <c>dp_wheel</c> keys AND the ones that open it from a long-press or modifier variant
    /// (the page action is then stored inside the <see cref="TriggerPayload"/> JSON). Missing
    /// the trigger ones is what made a wheel opened by a long press look like an ordinary page
    /// (no key lock, no "wheel" marker, not even listed under Pages).</summary>
    public List<PageRef> ListPageRefs(int deviceId)
    {
        var refs = new List<PageRef>();
        using var cmd = _conn.CreateCommand();
        cmd.CommandText = @"SELECT Profile, PageId, ButtonIndex, ActionType, ActionValue FROM Buttons
                            WHERE DeviceId=$d AND ActionType IN ('dp_folder','dp_wheel',$trig)";
        cmd.Parameters.AddWithValue("$d", deviceId);
        cmd.Parameters.AddWithValue("$trig", TriggerPayload.Tag);
        using var r = cmd.ExecuteReader();
        while (r.Read())
        {
            int profile = r.GetInt32(0), parent = r.IsDBNull(1) ? 0 : r.GetInt32(1), btn = r.GetInt32(2);
            string type = r.GetString(3);
            string? value = r.IsDBNull(4) ? null : r.GetString(4);

            void Add(string? t, string? v)
            {
                if (t is "dp_folder" or "dp_wheel" && int.TryParse(v, out int child))
                    refs.Add(new PageRef(profile, parent, btn, t, child));
            }

            if (type != TriggerPayload.Tag) { Add(type, value); continue; }
            if (TriggerPayload.Parse(value) is not { } trig) continue;
            Add(trig.Type, trig.Value);
            if (trig.Hold == TriggerPayload.HoldMode.Long) Add(trig.LongType, trig.LongValue);
            foreach (var m in trig.Mods) Add(m.Type, m.Value);
        }
        return refs;
    }

    /// <summary>The key a wheel page opens from on this device+profile, or null when the page
    /// is not a wheel (no key opens it as one).</summary>
    public int? WheelAnchor(int deviceId, int profile, int pageId)
    {
        foreach (var pr in ListPageRefs(deviceId))
            if (pr.Type == "dp_wheel" && pr.Profile == profile && pr.ChildPageId == pageId)
                return pr.ButtonIndex;
        return null;
    }

    /// <summary>All DisplayPad sub-pages reachable from this device+profile (see
    /// <see cref="ListPageRefs"/>) — used to populate the "assign existing page" picker in
    /// <c>ButtonActionDialog</c>. Falls back to "Page {id}" for a page whose name was never set.</summary>
    public List<(int PageId, string Name)> ListPages(int deviceId, int profile)
    {
        var result = new List<(int, string)>();
        foreach (int pageId in ListPageRefs(deviceId).Where(r => r.Profile == profile).Select(r => r.ChildPageId).Distinct())
            result.Add((pageId, GetFolderName(pageId) ?? $"Page {pageId}"));
        result.Sort((a, b) => string.Compare(a.Item2, b.Item2, StringComparison.CurrentCultureIgnoreCase));
        return result;
    }

    /// <summary>Every DisplayPad sub-page on this device, across ALL profiles (each row
    /// carries the profile that owns it, needed to delete it from the right slot) — used by
    /// the "Pages" sidebar section. Same name fallback as <see cref="ListPages"/>.</summary>
    public List<(int PageId, string Name, int Profile)> ListAllPages(int deviceId)
    {
        var result = new List<(int, string, int)>();
        foreach (var (profile, pageId) in ListPageRefs(deviceId).Select(r => (r.Profile, r.ChildPageId)).Distinct())
            result.Add((pageId, GetFolderName(pageId) ?? $"Page {pageId}", profile));
        result.Sort((a, b) => string.Compare(a.Item2, b.Item2, StringComparison.CurrentCultureIgnoreCase));
        return result;
    }

    /// <summary>Every parent→child page link on this device (see <see cref="ListPageRefs"/>) —
    /// the page the button lives on is <c>ParentPageId</c> (0 = that profile's root), the page
    /// it opens is <c>ChildPageId</c>. Not de-duplicated: a page reachable from two parents
    /// legitimately appears under both.</summary>
    public List<(int Profile, int ParentPageId, int ChildPageId)> ListPageLinks(int deviceId) =>
        ListPageRefs(deviceId).Select(r => (r.Profile, r.ParentPageId, r.ChildPageId)).ToList();

    // ---------- action wheel border colour (per page) ----------

    /// <summary>Border colour drawn around a wheel's icons (0xRRGGBB), or null = the app's
    /// accent colour.</summary>
    public int? GetWheelColor(int pageId) =>
        int.TryParse(GetSetting($"folder.{pageId}.wheelColor"), System.Globalization.NumberStyles.HexNumber, null, out int rgb)
            ? rgb : null;

    public void SetWheelColor(int pageId, int? rgb) =>
        SetSetting($"folder.{pageId}.wheelColor", rgb is int v ? v.ToString("X6") : "");

    // ---------- fullscreen image (whole 2×6 panel, per device+profile+page) ----------

    /// <summary>Fullscreen image assigned to a page, if any. Null if none or the file no
    /// longer exists on disk (caller treats that the same as "not assigned").</summary>
    public (string Path, int Rotation)? GetFullscreenImage(int deviceId, int profile, int pageId)
    {
        string key = $"dp.fullscreen.{deviceId}.{profile}.{pageId}";
        var path = GetSetting($"{key}.path");
        if (string.IsNullOrEmpty(path)) return null;
        int rotation = int.TryParse(GetSetting($"{key}.rot"), out var r) ? r : 0;
        return (path, rotation);
    }

    public void SetFullscreenImage(int deviceId, int profile, int pageId, string path, int rotation)
    {
        string key = $"dp.fullscreen.{deviceId}.{profile}.{pageId}";
        SetSetting($"{key}.path", path);
        SetSetting($"{key}.rot", rotation.ToString());
    }

    public void ClearFullscreenImage(int deviceId, int profile, int pageId) =>
        SetSetting($"dp.fullscreen.{deviceId}.{profile}.{pageId}.path", "");

    /// <summary>
    /// "Screensaver" mode for the page's fullscreen image (2026-07-28): when enabled, the
    /// image is NOT painted as soon as the page is shown — it only takes over the panel
    /// after <c>Seconds</c> without a physical key press, and the profile's own per-key
    /// icons come back on the first press (see <c>MainWindow.DisplayPad.cs</c>'s
    /// <c>DpScreensaverTimeout</c>/<c>DpScreensaverWake</c>). Disabled = the historical
    /// always-on fullscreen behaviour. Stored next to the image itself, same
    /// device+profile+page scope.
    /// </summary>
    public (bool Enabled, int Seconds) GetScreensaverDelay(int deviceId, int profile, int pageId)
    {
        string key = $"dp.fullscreen.{deviceId}.{profile}.{pageId}";
        bool enabled = GetSetting($"{key}.ssOn") == "1";
        int seconds = int.TryParse(GetSetting($"{key}.ssSec"), out var s) && s > 0 ? s : DefaultScreensaverSeconds;
        return (enabled, seconds);
    }

    public void SetScreensaverDelay(int deviceId, int profile, int pageId, bool enabled, int seconds)
    {
        string key = $"dp.fullscreen.{deviceId}.{profile}.{pageId}";
        SetSetting($"{key}.ssOn", enabled ? "1" : "0");
        SetSetting($"{key}.ssSec", (seconds > 0 ? seconds : DefaultScreensaverSeconds).ToString());
    }

    public const int DefaultScreensaverSeconds = 60;

    public void Dispose() => _conn.Dispose();
}

public sealed record DpButtonRecord(
    int DeviceId, int Profile, int PageId, int ButtonIndex,
    string? ImagePath, string? ActionType, string? ActionValue,
    string? IconSpec = null);
