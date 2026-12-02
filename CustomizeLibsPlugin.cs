using BepInEx;

namespace DrakeModsLibs;

/// <summary>
/// DrakeModsLibs' settings, as a tiny plugin. Every Drake mod carries a copy of this class (Libs is compiled into each
/// mod); BepInEx loads only one plugin per GUID (the highest version), and that one hands its <see cref="BaseUnityPlugin.Config"/>
/// (com.drakemods.libs.cfg) to the shared store, so the Libs settings show in configuration managers as before.
/// <para>Compiled into a mod it does nothing else: mods call <see cref="DrakeLibs.Attach"/> for that. As the DrakeModsLibs
/// package it also attaches itself (see Awake).</para>
/// <para>Mods may keep <c>[BepInDependency(CustomizeLibsPlugin.GUID, SoftDependency)]</c> so this (and an old standalone
/// DrakeModsLibs, if a profile still has one) loads before them.</para>
/// </summary>
[BepInPlugin(GUID, ModName, Version)]
public partial class CustomizeLibsPlugin : BaseUnityPlugin
{
    private void Awake()
    {
        Runtime.LibsShared.GetOrAdd("config", () => Config);

        // The DrakeModsLibs package (this class in DrakeModsLibs.dll, not compiled into a mod): it is a copy of Libs like
        // any other, so it attaches itself. Mods that depend on the package predate DrakeLibs.Use(), so it asks for every
        // patch group on their behalf.
        if (GetType().Assembly.GetName().Name == "DrakeModsLibs")
        {
            DrakeLibs.Attach(this);
            DrakeLibs.Use(LibsFeature.All);
        }
    }
}
