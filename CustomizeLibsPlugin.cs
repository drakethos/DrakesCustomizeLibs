using BepInEx;

namespace DrakeModsLibs;

/// <summary>
/// DrakeModsLibs' settings, as a tiny plugin. Every Drake mod carries a copy of this class (Libs is compiled into each
/// mod); BepInEx loads only one plugin per GUID (the highest version), and that one hands its <see cref="BaseUnityPlugin.Config"/>
/// (com.drakemods.libs.cfg) to the shared store, so the Libs settings show in configuration managers as before.
/// <para>It does nothing else: no patches, no registries. Mods call <see cref="DrakeLibs.Attach"/> for that.</para>
/// <para>Mods may keep <c>[BepInDependency(CustomizeLibsPlugin.GUID, SoftDependency)]</c> so this (and an old standalone
/// DrakeModsLibs, if a profile still has one) loads before them.</para>
/// </summary>
[BepInPlugin(GUID, ModName, Version)]
public partial class CustomizeLibsPlugin : BaseUnityPlugin
{
    private void Awake()
    {
        Runtime.LibsShared.GetOrAdd("config", () => Config);
    }
}
