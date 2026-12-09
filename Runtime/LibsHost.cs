using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using BepInEx;
using BepInEx.Configuration;
using BepInEx.Logging;
using DrakeModsLibs.Input;
using DrakeModsLibs.Integration;
using HarmonyLib;
using Jotunn.Managers;

namespace DrakeModsLibs.Runtime;

/// <summary>
/// Patch ownership across the copies of Libs. At most one copy's Libs patches are installed at a time; when a copy
/// with a newer Libs attaches, the current owner removes its patches and the newer copy installs its own.
/// </summary>
internal static class LibsHost
{
    /// <summary>Harmony ID the old standalone DrakeModsLibs plugin (1.0.x) patched under.</summary>
    internal const string OldStandaloneHarmonyId = "drakemods.DrakeModsLibs";

    static bool _attached;
    static bool _isOwner;
    static LibsFeature _applied;
    static Harmony? _harmony;
    static Defense.ModGuard? _guard;
    static ManualLogSource? _log;

    internal static bool IsAttached => _attached;
    internal static bool IsOwner => _isOwner;
    internal static ManualLogSource Log => _log ??= Logger.CreateLogSource("DrakeModsLibs");

    /// <summary>
    /// The Libs settings file (BepInEx/config/com.drakemods.libs.cfg), shared by every copy. When the DrakeModsLibs
    /// settings plugin loaded (<see cref="CustomizeLibsPlugin"/>), it's that plugin's Config, so it shows in
    /// configuration managers; otherwise a ConfigFile on the same path.
    /// </summary>
    internal static ConfigFile Config => LibsShared.GetOrAdd("config",
        () => new ConfigFile(Path.Combine(Paths.ConfigPath, CustomizeLibsPlugin.GUID + ".cfg"), true));

    internal static void Attach(BaseUnityPlugin host)
    {
        if (_attached)
            return;
        _attached = true;
        var guid = host.Info?.Metadata?.GUID ?? host.GetType().FullName ?? "unknown";
        _log = Logger.CreateLogSource("DrakeModsLibs@" + (host.Info?.Metadata?.Name ?? guid));

        // This copy's own statics, against the shared settings file.
        DrakeIntegrationConfig.Bind(Config);
        MenuBindingRegistry.SetLogger(Log);

        // Shared one-time setup (whichever copy attaches first).
        if (LibsShared.Once("libs.init"))
        {
            MenuBindingRegistry.Register(
                InventoryContextHints.BindingId,
                MenuBindingRegistry.InventoryContextScope,
                priority: 0,
                () => DrakeIntegrationConfig.InventoryOpenModifier,
                CustomizeLibsPlugin.ModName);
            PrefabManager.OnVanillaPrefabsAvailable += OnVanillaPrefabs;
        }

        var me = $"{guid}@{CustomizeLibsPlugin.Version}";
        var store = LibsShared.Store;
        lock (store)
        {
            var candidates = LibsShared.GetOrAdd("host.candidates", () => new List<object[]>());
            // [3] marks a copy that asks for patch groups with Use(); a copy without it predates that and needs them all.
            candidates.Add(new object[] { guid, CustomizeLibsPlugin.Version, (Func<bool>)(() => _isOwner), "features" });
            var log = LibsShared.GetOrAdd("host.attachLog", () => new List<string>());

            var owner = store.TryGetValue("host.owner", out var o) ? (object[])o : null;
            if (owner == null)
            {
                BecomeOwner(guid);
                log.Add($"{me}:owner");
            }
            else if (CompareVersions((string)owner[0], CustomizeLibsPlugin.Version) < 0)
            {
                ((Action)owner[2])();
                BecomeOwner(guid);
                log.Add($"{me}:took-over-from-{owner[1]}@{owner[0]}");
            }
            else
            {
                log.Add($"{me}:guest");
            }
        }

        Log.LogInfo($"DrakeModsLibs {CustomizeLibsPlugin.Version} attached to {guid}; patches owned by {OwnerText()}.");
    }

    static void BecomeOwner(string hostGuid)
    {
        _harmony = new Harmony("drakemods.libs@" + hostGuid);
        // Libs' patches go through ModGuard (one class at a time, errors attributed to the mod that caused them).
        _guard = Defense.ModGuard.Create(CustomizeLibsPlugin.ModName, CustomizeLibsPlugin.GUID, CustomizeLibsPlugin.Version,
            typeof(LibsHost).Assembly, _harmony, Log);
        _guard.ReportTo = "the mod's Hexium page (https://valheim.hexium.gg/mods/DrakeMods/DrakeModsLibs, Threads tab) or drakethos@gmail.com";
        _applied = LibsFeature.None;
        _isOwner = true;
        SyncFeatures();
        UI.DrakeTabHost.PublishOwnerOps();
        LibsShared.PublishOwnerOp("features.sync", (Action)SyncFeatures);
        LibsShared.Store["host.owner"] = new object[] { CustomizeLibsPlugin.Version, hostGuid, (Action)HandOver };
        LibsShared.Bump();
        RemoveOldStandalonePatches();
    }

    static void HandOver()
    {
        _harmony?.UnpatchSelf();
        _isOwner = false;
        _applied = LibsFeature.None;
        Log.LogInfo("a mod with a newer DrakeModsLibs loaded; it owns the Libs patches now.");
    }

    static void OnVanillaPrefabs()
    {
        PrefabManager.OnVanillaPrefabsAvailable -= OnVanillaPrefabs;
        InventoryContextLocalization.Register();
        // Every plugin has run Awake by now: pick up a copy that attached without asking for groups.
        if (_isOwner)
            SyncFeatures();
        // An old standalone plugin that loaded after the owner attached: remove its patches now.
        RemoveOldStandalonePatches();
    }

    /// <summary>The patch groups loaded mods asked for (shared by every copy).</summary>
    static int[] RequestedCell => LibsShared.GetOrAdd("features.requested", () => new int[1]);

    internal static LibsFeature Requested => (LibsFeature)System.Threading.Volatile.Read(ref RequestedCell[0]);

    /// <summary>The groups the owner has patched in (read through the store, so any copy can answer).</summary>
    internal static LibsFeature Applied => LibsShared.OwnerOp<Func<int>>("features.applied") is { } f ? (LibsFeature)f() : LibsFeature.None;

    internal static void Use(LibsFeature features)
    {
        if (features == LibsFeature.None)
            return;
        var cell = RequestedCell;
        int old, now;
        do
        {
            old = System.Threading.Volatile.Read(ref cell[0]);
            now = old | (int)features;
        } while (old != now && System.Threading.Interlocked.CompareExchange(ref cell[0], now, old) != old);

        LibsShared.GetOrAdd("features.log", () => new List<string>()).Add($"{_log?.SourceName ?? "?"}:{features}");
        if (_isOwner)
            SyncFeatures();
        else
            LibsShared.OwnerOp<Action>("features.sync")?.Invoke(); // an owner without groups patched everything already
    }

    /// <summary>Owner only: patch in the requested groups that aren't patched yet.</summary>
    static void SyncFeatures()
    {
        if (!_isOwner || _harmony == null || _guard == null)
            return;
        LibsShared.PublishOwnerOp("features.applied", (Func<int>)(() => (int)_applied));
        var want = Requested;
        var candidates = LibsShared.GetOrAdd("host.candidates", () => new List<object[]>());
        lock (candidates)
            if (candidates.Any(c => c.Length < 4))
                want |= LibsFeature.All;
        var missing = want & ~_applied;
        if (missing == LibsFeature.None)
            return;
        _applied |= missing;
        HarmonyPatchHub.Apply(_harmony, Log, missing, _guard);
    }

    internal static void RemoveOldStandalonePatches()
    {
        int n;
        try
        {
            n = Harmony.GetAllPatchedMethods().Count(m =>
            {
                var info = Harmony.GetPatchInfo(m);
                return info != null && info.Owners.Contains(OldStandaloneHarmonyId);
            });
        }
        catch
        {
            return;
        }
        if (n == 0)
            return;
        Harmony.UnpatchID(OldStandaloneHarmonyId);
        Log.LogWarning($"Removed {n} patched methods from the old standalone DrakeModsLibs mod. Drake mods carry Libs themselves now; that mod can be uninstalled.");
    }

    internal static string OwnerText()
    {
        var o = LibsShared.Get("host.owner") as object[];
        return o == null ? "none" : $"{o[1]}@{o[0]}";
    }

    /// <summary>Semver-ish compare: numeric parts, then a release sorts after its pre-releases (1.2.0-beta.1 &lt; 1.2.0).</summary>
    internal static int CompareVersions(string a, string b)
    {
        static (int[] nums, string pre) Parse(string v)
        {
            v = (v ?? "").Trim();
            var dash = v.IndexOf('-');
            var core = dash >= 0 ? v.Substring(0, dash) : v;
            var pre = dash >= 0 ? v.Substring(dash + 1) : "";
            var nums = core.Split('.').Select(p => int.TryParse(p, out var n) ? n : 0).ToArray();
            return (nums, pre);
        }

        var (na, pa) = Parse(a);
        var (nb, pb) = Parse(b);
        for (var i = 0; i < Math.Max(na.Length, nb.Length); i++)
        {
            var x = i < na.Length ? na[i] : 0;
            var y = i < nb.Length ? nb[i] : 0;
            if (x != y)
                return x.CompareTo(y);
        }
        if (pa.Length == 0 && pb.Length == 0) return 0;
        if (pa.Length == 0) return 1;
        if (pb.Length == 0) return -1;
        return string.CompareOrdinal(pa, pb);
    }
}
