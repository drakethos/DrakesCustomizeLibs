using BepInEx;

namespace DrakeModsLibs;

/// <summary>
/// Entry point for a mod that has DrakeModsLibs compiled in. Call <see cref="Attach"/> first thing in your plugin's
/// <c>Awake</c>. There is no separate DrakeModsLibs mod: every Drake mod carries its own copy, and the copies share one
/// store (<see cref="Runtime.LibsShared"/>). The copy with the newest Libs version owns the Harmony patches.
/// </summary>
public static class DrakeLibs
{
    /// <summary>Hook this mod's copy of Libs into the shared store and the patch-ownership hand-over.</summary>
    public static void Attach(BaseUnityPlugin host) => Runtime.LibsHost.Attach(host);

    /// <summary>The Libs version compiled into this mod.</summary>
    public static string Version => CustomizeLibsPlugin.Version;
}
