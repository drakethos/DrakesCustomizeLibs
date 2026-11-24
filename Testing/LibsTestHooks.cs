using System;
using System.Collections.Generic;
using System.Linq;
using BepInEx.Bootstrap;
using DrakeModsLibs.Runtime;
using HarmonyLib;

namespace DrakeModsLibs.Testing;

/// <summary>DrakesTestLab finds static methods carrying an attribute with this name. No reference to DrakesTestLab.</summary>
[AttributeUsage(AttributeTargets.Method)]
internal sealed class TestHookAttribute : Attribute
{
    public TestHookAttribute(string name) => Name = name;
    public string Name { get; }
}

/// <summary>
/// Hooks for the embedded-Libs suite (DrakeModsLibs-Embedded). Every Drake mod carries these; DrakesTestLab keeps the
/// first copy it finds, which is fine because they only read the shared store.
/// </summary>
internal static class LibsTestHooks
{
    static List<object[]> Candidates => LibsShared.GetOrAdd("host.candidates", () => new List<object[]>());

    /// <summary>Which mod's copy owns the Libs patches ("guid@version").</summary>
    [TestHook("libs.owner")]
    static string Owner() => LibsHost.OwnerText();

    /// <summary>How many copies think they own the Libs patches (must be 1).</summary>
    [TestHook("libs.ownerCount")]
    static string OwnerCount()
    {
        var c = Candidates;
        lock (c)
            return c.Count(x => ((Func<bool>)x[2])()).ToString();
    }

    /// <summary>How many mods attached their copy of Libs.</summary>
    [TestHook("libs.copies")]
    static string Copies()
    {
        var c = Candidates;
        lock (c)
            return c.Count.ToString();
    }

    /// <summary>The mods that attached, sorted ("guid@version,...").</summary>
    [TestHook("libs.attached")]
    static string Attached()
    {
        var c = Candidates;
        lock (c)
            return string.Join(",", c.Select(x => $"{x[0]}@{x[1]}").OrderBy(s => s, StringComparer.Ordinal));
    }

    [TestHook("libs.attachLog")]
    static string AttachLog()
    {
        var log = LibsShared.GetOrAdd("host.attachLog", () => new List<string>());
        lock (log)
            return string.Join(" | ", log);
    }

    static IEnumerable<(System.Reflection.MethodBase method, string[] libsOwners)> LibsPatches() =>
        Harmony.GetAllPatchedMethods()
            .Select(m => (m, Harmony.GetPatchInfo(m)?.Owners.Where(o => o.StartsWith("drakemods.libs@", StringComparison.Ordinal)).Distinct().ToArray()
                             ?? Array.Empty<string>()))
            .Where(x => x.Item2.Length > 0);

    /// <summary>Methods patched by a copy of Libs (should be the usual Libs set, well above 0).</summary>
    [TestHook("libs.patchedMethods")]
    static string PatchedMethods() => LibsPatches().Count().ToString();

    /// <summary>The most Libs copies patching one method (must be 1: no double patches).</summary>
    [TestHook("libs.maxOwnersPerMethod")]
    static string MaxOwnersPerMethod() => LibsPatches().Select(x => x.libsOwners.Length).DefaultIfEmpty(0).Max().ToString();

    /// <summary>Methods still patched by an old standalone DrakeModsLibs plugin (must be 0).</summary>
    [TestHook("libs.oldStandalonePatches")]
    static string OldStandalonePatches() =>
        Harmony.GetAllPatchedMethods().Count(m => Harmony.GetPatchInfo(m)?.Owners.Contains(LibsHost.OldStandaloneHarmonyId) == true).ToString();

    /// <summary>"yes" when the DrakeModsLibs settings plugin loaded and its config is the shared Libs config.</summary>
    [TestHook("libs.settingsPlugin")]
    static string SettingsPlugin()
    {
        if (!Chainloader.PluginInfos.TryGetValue(CustomizeLibsPlugin.GUID, out var info) || info.Instance == null)
            return "no settings plugin";
        return ReferenceEquals(info.Instance.Config, LibsShared.Get("config")) ? "yes" : "settings plugin has a different config";
    }

    [TestHook("libs.itemTabs")]
    static string ItemTabs() =>
        string.Join(",", LibsShared.GetOrAdd("tabhost.tabs", () => new List<object?[]>()).ToArray().Select(r => (string)r[2]!).OrderBy(s => s, StringComparer.Ordinal));

    [TestHook("libs.pieceTabs")]
    static string PieceTabs() =>
        string.Join(",", LibsShared.GetOrAdd("pieceMenuTabs", () => new List<object?[]>()).ToArray().Select(r => (string)r[2]!).OrderBy(s => s, StringComparer.Ordinal));

    [TestHook("libs.claims")]
    static string Claims() =>
        string.Join(",", LibsShared.GetOrAdd("pieceClaims", () => new List<object?[]>()).ToArray().Select(r => (string)r[2]!).OrderBy(s => s, StringComparer.Ordinal));

    [TestHook("libs.menuBindings")]
    static string MenuBindings() =>
        string.Join(",", LibsShared.GetOrAdd("menuBindings", () => new List<object?[]>()).ToArray().Select(r => (string)r[2]!).OrderBy(s => s, StringComparer.Ordinal));

    [TestHook("libs.displayLayers")]
    static string DisplayLayers() => LibsShared.GetOrAdd("display.layers", () => new List<object?[]>()).Count.ToString();

    [TestHook("libs.anyWindowOpen")]
    static string AnyWindowOpen() => UI.Toolkit.UkWindow.AnyOpen ? "yes" : "no";
}
