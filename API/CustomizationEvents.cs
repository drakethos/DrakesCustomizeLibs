using System;
using System.Collections.Generic;
using DrakeModsLibs.Runtime;

namespace DrakeModsLibs.API;

/// <summary>
/// Customization events. Subscribers are shared by every Drake mod (see <see cref="LibsShared"/>), so a rename made
/// through RenameIt's copy of Libs reaches a subscriber that registered through ItemShop's copy.
/// </summary>
public static class CustomizationEvents
{
    static List<Delegate> Subs(string key) => LibsShared.GetOrAdd("events." + key, () => new List<Delegate>());

    static void Add(string key, Delegate? d)
    {
        if (d == null) return;
        var list = Subs(key);
        lock (list) list.Add(d);
    }

    static void Remove(string key, Delegate? d)
    {
        if (d == null) return;
        var list = Subs(key);
        lock (list) list.Remove(d);
    }

    static Delegate[] Snapshot(string key)
    {
        var list = Subs(key);
        lock (list) return list.ToArray();
    }

    public static event Action<Player, ItemDrop.ItemData, string, string>? OnItemNameChanged
    {
        add => Add("nameChanged", value);
        remove => Remove("nameChanged", value);
    }

    public static event Action<Player, ItemDrop.ItemData, string, string>? OnItemDescriptionChanged
    {
        add => Add("descriptionChanged", value);
        remove => Remove("descriptionChanged", value);
    }

    public static event Action<Player, ItemDrop.ItemData, string, string, string>? OnCraftedByDisplayChanged
    {
        add => Add("craftedByChanged", value);
        remove => Remove("craftedByChanged", value);
    }

    public static void RaiseNameChanged(Player player, ItemDrop.ItemData item, string oldName, string newName)
    {
        foreach (var d in Snapshot("nameChanged"))
            ((Action<Player, ItemDrop.ItemData, string, string>)d)(player, item, oldName, newName);
    }

    public static void RaiseDescriptionChanged(Player player, ItemDrop.ItemData item, string oldDesc, string newDesc)
    {
        foreach (var d in Snapshot("descriptionChanged"))
            ((Action<Player, ItemDrop.ItemData, string, string>)d)(player, item, oldDesc, newDesc);
    }

    public static void RaiseCraftedByDisplayChanged(Player player, ItemDrop.ItemData item, string itemPrefabName, string oldDisplay, string newDisplay)
    {
        foreach (var d in Snapshot("craftedByChanged"))
            ((Action<Player, ItemDrop.ItemData, string, string, string>)d)(player, item, itemPrefabName, oldDisplay, newDisplay);
    }
}
