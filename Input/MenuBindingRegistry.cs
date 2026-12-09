using System;
using System.Collections.Generic;
using System.Linq;
using BepInEx.Logging;
using DrakeModsLibs.Input;

namespace DrakeModsLibs.Input;

public sealed class MenuBindingRegistration
{
    internal MenuBindingRegistration(string id, string scope, int priority, Func<string?> getBindingString, string modLabel)
    {
        Id = id;
        Scope = scope;
        Priority = priority;
        GetBindingString = getBindingString;
        ModLabel = modLabel;
    }

    public string Id { get; }
    public string Scope { get; }
    public int Priority { get; }
    public Func<string?> GetBindingString { get; }
    public string ModLabel { get; }
}

public static class MenuBindingRegistry
{
    public const string InventoryContextScope = "inventory.context";

    // Shared by every Drake mod (Runtime/LibsShared). Shape: { string id, string scope, int priority, Func<string?> binding, string modLabel }
    static readonly Runtime.SharedRegistry<MenuBindingRegistration> Registry = new(
        "menuBindings",
        r => new object?[] { r.Id, r.Scope, r.Priority, r.GetBindingString, r.ModLabel },
        f => new MenuBindingRegistration((string)f[0]!, (string)f[1]!, (int)f[2]!, (Func<string?>)f[3]!, (string)f[4]!));

    static MenuBindingRegistration[] Registrations => Registry.Items;

    static HashSet<string> LoggedConflicts =>
        Runtime.LibsShared.GetOrAdd("menuBindings.loggedConflicts", () => new HashSet<string>(StringComparer.Ordinal));

    static ManualLogSource? Log;

    internal static void SetLogger(ManualLogSource log) => Log = log;

    public static void Register(string id, string scope, int priority, Func<string?> getBindingString, string modLabel)
    {
        var reg = new MenuBindingRegistration(id, scope, priority, getBindingString, modLabel);
        Registry.Add(reg);
        WarnOnBindingConflict(reg);
    }

    static Dictionary<string, HashSet<string>> LinkedTabs =>
        Runtime.LibsShared.GetOrAdd("menuBindings.linkedTabs", () => new Dictionary<string, HashSet<string>>(StringComparer.Ordinal));

    /// <summary>
    /// Tie a mod's own menu binding to its tab(s). When the shared Libs modifier opens the tab host, a linked tab is left out
    /// unless its own binding is held (or uses the same keys as the shared one), so changing that mod's key really changes it.
    /// </summary>
    public static void LinkTab(string bindingId, string tabId)
    {
        if (string.IsNullOrEmpty(bindingId) || string.IsNullOrEmpty(tabId))
            return;
        if (!LinkedTabs.TryGetValue(bindingId, out var set))
            LinkedTabs[bindingId] = set = new HashSet<string>(StringComparer.Ordinal);
        set.Add(tabId);
    }

    /// <summary>Tabs whose own binding in <paramref name="scope"/> differs from <paramref name="sharedBindingId"/>'s keys and is not held now.</summary>
    public static HashSet<string> TabsWaitingForOwnKey(string scope, string sharedBindingId)
    {
        var result = new HashSet<string>(StringComparer.Ordinal);
        var shared = Registrations.FirstOrDefault(r => r.Scope == scope && r.Id == sharedBindingId);
        var sharedKeys = Normalize(shared?.GetBindingString());
        foreach (var reg in Registrations)
        {
            if (reg.Scope != scope || reg.Id == sharedBindingId || !LinkedTabs.TryGetValue(reg.Id, out var tabs))
                continue;
            if (Normalize(reg.GetBindingString()) == sharedKeys || MenuKeyBinding.IsHeld(reg.GetBindingString()))
                continue;
            result.UnionWith(tabs);
        }

        return result;
    }

    public static bool IsHeld(string scope, string id)
    {
        var reg = Registrations.FirstOrDefault(r => r.Scope == scope && r.Id == id);
        return reg != null && MenuKeyBinding.IsHeld(reg.GetBindingString());
    }

    public static string? GetActiveBindingId(string scope)
    {
        foreach (var reg in Registrations.Where(r => r.Scope == scope).OrderByDescending(r => r.Priority))
        {
            if (MenuKeyBinding.IsHeld(reg.GetBindingString()))
                return reg.Id;
        }
        return null;
    }

    static void WarnOnBindingConflict(MenuBindingRegistration added)
    {
        var newBinding = Normalize(added.GetBindingString());
        if (string.IsNullOrEmpty(newBinding))
            return;

        foreach (var existing in Registrations)
        {
            if (existing.Id == added.Id)
                continue;
            if (existing.Scope != added.Scope)
                continue;
            // Sharing the common context-menu key is by design (a tab opens on it); only two mod-owned bindings clash.
            if (existing.Id == global::DrakeModsLibs.Integration.InventoryContextHints.BindingId
                || added.Id == global::DrakeModsLibs.Integration.InventoryContextHints.BindingId)
                continue;
            if (Normalize(existing.GetBindingString()) != newBinding)
                continue;

            var key = existing.Id + "|" + added.Id + "|" + newBinding;
            if (!LoggedConflicts.Add(key))
                continue;
            Log?.LogWarning(
                $"[DrakeModsLibs] Menu binding conflict in scope '{added.Scope}': " +
                $"{existing.ModLabel} ({existing.Id}) and {added.ModLabel} ({added.Id}) both use '{newBinding}'.");
        }
    }

    static string Normalize(string? binding)
    {
        if (string.IsNullOrWhiteSpace(binding))
            return "";
        return binding!.Trim().ToLowerInvariant();
    }
}
