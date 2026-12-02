using System;
using BepInEx;

namespace DrakeModsLibs;

/// <summary>
/// The groups of Libs Harmony patches. A group is patched into the game only once some loaded mod asks for it
/// (<see cref="DrakeLibs.Use"/>), so a mod that only needs the UI, sync or piece tabs (LockSmith, ServerTeams) adds no
/// item patches.
/// </summary>
[Flags]
public enum LibsFeature
{
    None = 0,

    /// <summary>Item names everywhere: tooltips, hover text, pickup/drop messages, item stands, the upgrade list.</summary>
    ItemDisplay = 1 << 0,

    /// <summary>Item icons and models: inventory/hotbar icons, equipped models, dropped items, item-stand models.</summary>
    ItemLook = 1 << 1,

    /// <summary>Inventory stacking that respects custom item data (customised items don't merge).</summary>
    Stacks = 1 << 2,

    /// <summary>The shared inventory right-click menu (<see cref="UI.DrakeTabHost"/>) and its tooltip hint.</summary>
    InventoryMenu = 1 << 3,

    /// <summary>Craft tracking for <see cref="Progression.DrakeDiscovery"/>.</summary>
    Discovery = 1 << 4,

    All = ItemDisplay | ItemLook | Stacks | InventoryMenu | Discovery,
}

/// <summary>
/// Entry point for a mod that has DrakeModsLibs compiled in. Call <see cref="Attach"/> first thing in your plugin's
/// <c>Awake</c>, then <see cref="Use"/> with the patch groups the mod needs. There is no separate DrakeModsLibs mod:
/// every Drake mod carries its own copy, and the copies share one store (<see cref="Runtime.LibsShared"/>). The copy
/// with the newest Libs version owns the Harmony patches.
/// </summary>
public static class DrakeLibs
{
    /// <summary>Hook this mod's copy of Libs into the shared store and the patch-ownership hand-over.</summary>
    public static void Attach(BaseUnityPlugin host) => Runtime.LibsHost.Attach(host);

    /// <summary>
    /// Ask for patch groups. Call it in <c>Awake</c> (after <see cref="Attach"/>), before the game builds its UI:
    /// some groups hook objects as they are created. Groups add up across mods and are never removed.
    /// </summary>
    public static void Use(LibsFeature features) => Runtime.LibsHost.Use(features);

    /// <summary>The Libs version compiled into this mod.</summary>
    public static string Version => CustomizeLibsPlugin.Version;
}
