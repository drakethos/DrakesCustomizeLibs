using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using BepInEx.Logging;
using DrakeModsLibs.Defense;
using DrakeModsLibs.Patches;
using HarmonyLib;

namespace DrakeModsLibs;

/// <summary>
/// Installs the Libs patches, one <see cref="LibsFeature"/> group at a time. Only the copy that owns the patches
/// (<see cref="Runtime.LibsHost"/>) calls this, and only for the groups some loaded mod asked for.
/// <para>
/// Libs is compiled into each mod, so <c>PatchAll()</c> on a mod's assembly would also find the Libs
/// <c>[HarmonyPatch]</c> classes. Every such class has <c>static bool Prepare() =&gt; HarmonyPatchHub.Applying;</c>,
/// which is false except while this hub runs, so a mod's own <c>PatchAll()</c> skips them.
/// </para>
/// </summary>
internal static class HarmonyPatchHub
{
    /// <summary>True only while the owner copy is applying the Libs attribute patches.</summary>
    internal static bool Applying { get; private set; }

    /// <summary>Which group each Libs [HarmonyPatch] class belongs to, by its outermost type's name.</summary>
    static readonly Dictionary<string, LibsFeature> GroupOf = new(StringComparer.Ordinal)
    {
        ["CharacterShowPickupMessagePatch"] = LibsFeature.ItemDisplay,
        ["CharacterShowRemovedMessagePatch"] = LibsFeature.ItemDisplay,
        ["Patches"] = LibsFeature.ItemDisplay, // Patches.HoverTextPatch (ItemDrop hover text / name)
        ["ItemStandPatch"] = LibsFeature.ItemDisplay,
        ["DropHudMessagePatches"] = LibsFeature.ItemDisplay,
        ["ItemDataDecoratedNameLikePatch"] = LibsFeature.ItemDisplay,
        ["InventoryGridDisplayTooltipPatch"] = LibsFeature.ItemDisplay,

        ["ItemLookPatches"] = LibsFeature.ItemLook,
        ["ItemWorldLookPatches"] = LibsFeature.ItemLook,
        ["ItemIconPatches"] = LibsFeature.ItemLook,

        ["InventoryContextHintPatch"] = LibsFeature.InventoryMenu,
        ["InventoryContextOpenPatch"] = LibsFeature.InventoryMenu,

        ["DrakeDiscovery"] = LibsFeature.Discovery,
    };

    /// <summary>
    /// Apply the given groups (the caller passes only groups not applied yet). Each step and patch class goes through
    /// <paramref name="guard"/> (ModGuard): one that cannot be applied (game update, another mod's transpiler) is skipped
    /// and named in the log instead of leaving the rest unpatched.
    /// </summary>
    internal static void Apply(Harmony harmony, ManualLogSource log, LibsFeature groups, ModGuard guard)
    {
        if (groups == LibsFeature.None)
            return;

        if ((groups & LibsFeature.Stacks) != 0)
            guard.Try("inventory stack patches", () => InventoryStackPatches.Apply(harmony, log));
        if ((groups & LibsFeature.ItemDisplay) != 0)
        {
            guard.Try("item tooltip patches", () => ItemTooltipPatches.Apply(harmony, log));
            guard.Try("drop HUD pending-capture patch", () => DropHudMessagePatches.ApplyDropItemPendingCapture(harmony, log));
        }

        Applying = true;
        try
        {
            foreach (var type in LibsPatchClasses())
                if ((GroupFor(type, log) & groups) != 0)
                    guard.PatchClass(type);
        }
        finally
        {
            Applying = false;
        }

        if ((groups & LibsFeature.ItemDisplay) != 0)
            guard.Try("HUD show-message patch", () => DropHudMessagePatches.ApplyMessageHudShowMessage(harmony, log));
        guard.Arm();
        log.LogInfo($"[DrakeModsLibs] Harmony patches applied: {groups}.");
    }

    static LibsFeature GroupFor(Type type, ManualLogSource log)
    {
        var outer = type;
        while (outer.DeclaringType != null)
            outer = outer.DeclaringType;
        if (GroupOf.TryGetValue(outer.Name, out var g))
            return g;
        // A new patch class nobody mapped: patch it with any group rather than lose it, and say so.
        log.LogWarning($"[DrakeModsLibs] Patch class {type.FullName} has no feature group in HarmonyPatchHub; applying it with every group.");
        return LibsFeature.All;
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
