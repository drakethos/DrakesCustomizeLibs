using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using BepInEx.Logging;
using DrakeModsLibs.Patches;
using HarmonyLib;

namespace DrakeModsLibs;

/// <summary>
/// Installs the Libs patches. Only the copy that owns the patches (<see cref="Runtime.LibsHost"/>) calls this.
/// <para>
/// Libs is compiled into each mod, so <c>PatchAll()</c> on a mod's assembly would also find the Libs
/// <c>[HarmonyPatch]</c> classes. Every such class has <c>static bool Prepare() =&gt; HarmonyPatchHub.Applying;</c>,
/// which is false except while this method runs, so a mod's own <c>PatchAll()</c> skips them.
/// </para>
/// </summary>
internal static class HarmonyPatchHub
{
    /// <summary>True only while the owner copy is applying the Libs attribute patches.</summary>
    internal static bool Applying { get; private set; }

    internal static void ApplyAll(Harmony harmony, ManualLogSource log)
    {
        InventoryStackPatches.Apply(harmony, log);
        ItemTooltipPatches.Apply(harmony, log);
        DropHudMessagePatches.ApplyDropItemPendingCapture(harmony, log);
        Applying = true;
        try
        {
            foreach (var type in LibsPatchClasses())
                harmony.CreateClassProcessor(type).Patch();
        }
        finally
        {
            Applying = false;
        }
        DropHudMessagePatches.ApplyMessageHudShowMessage(harmony, log);
        log.LogInfo("[DrakeModsLibs] Display Harmony patches applied.");
    }

    /// <summary>The Libs [HarmonyPatch] classes in this assembly (not the host mod's own patch classes).</summary>
    static IEnumerable<Type> LibsPatchClasses()
    {
        Type[] types;
        try
        {
            types = typeof(HarmonyPatchHub).Assembly.GetTypes();
        }
        catch (ReflectionTypeLoadException ex)
        {
            types = ex.Types.Where(t => t != null).ToArray()!;
        }

        return types.Where(t =>
            t.Namespace != null
            && (t.Namespace == "DrakeModsLibs" || t.Namespace.StartsWith("DrakeModsLibs.", StringComparison.Ordinal))
            && t.GetCustomAttributes(typeof(HarmonyPatch), false).Length > 0);
    }
}
