using System.Linq;
using DrakeModsLibs.API;
using DrakeModsLibs.Runtime;

namespace DrakeModsLibs.Display;

internal static class DisplayNameResolutionPipeline
{
    internal static void EnsureDefaultLayers()
    {
        // Once across every Drake mod's copy of Libs: the built-in layer is shared like any other.
        if (!LibsShared.Once("display.defaultLayers"))
            return;
        RegisterLayer(new BuiltInRenameItNameLayer());
    }

    public static void RegisterLayer(IItemDisplayNameLayer layer)
    {
        if (layer == null || CustomizeLibsRuntime.Contains(CustomizeLibsRuntime.DisplayNameLayers, layer))
            return;
        CustomizeLibsRuntime.DisplayNameLayers.Add(layer);
    }

    internal static string Resolve(ItemDrop.ItemData? item, bool localize)
    {
        EnsureDefaultLayers();
        if (item?.m_shared == null)
            return "";

        string displayName = item.m_shared.m_name;
        foreach (var layer in CustomizeLibsRuntime.SortedLayers)
            layer.TryApply(item, ref displayName);

        string prefix = DisplayNameModifierHub.GetPrefixRaw(item);
        string combined = string.IsNullOrEmpty(prefix) ? displayName : prefix + " " + displayName;
        string safe = TooltipRichText.EnsureRichTextTagsClosedForTooltip(combined);
        if (!localize || Localization.instance == null)
            return safe;
        return Localization.instance.Localize(safe);
    }
}
