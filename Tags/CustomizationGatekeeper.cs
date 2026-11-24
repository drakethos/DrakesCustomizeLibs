using System;
using System.Collections.Generic;
using DrakeModsLibs.API;
using DrakeModsLibs.Data;

namespace DrakeModsLibs.Tags;

public delegate bool CustomizeEditValidator(ItemDrop.ItemData? item, Player? player);

public static class CustomizationGatekeeper
{
    sealed class DeferredAuthorityRegistration
    {
        public string AuthorityId = "";
        public CustomizeOperation Operations;
        public DeferredEditHandler Handler = null!;
    }

    sealed class ValidatorRegistration
    {
        public CustomizeOperation Operation;
        public CustomizeEditValidator Validator = null!;
    }

    // All four lists are shared by every Drake mod (Runtime/LibsShared); Libs enums travel as int.
    static readonly Runtime.SharedRegistry<ValidatorRegistration> ValidatorRegistry = new(
        "gatekeeper.validators",
        v => new object?[] { (int)v.Operation, (Func<ItemDrop.ItemData?, Player?, bool>)((i, p) => v.Validator(i, p)) },
        f =>
        {
            var fn = (Func<ItemDrop.ItemData?, Player?, bool>)f[1]!;
            return new ValidatorRegistration { Operation = (CustomizeOperation)(int)f[0]!, Validator = (i, p) => fn(i, p) };
        });

    static readonly Runtime.SharedRegistry<TagBlockRule> TagRuleRegistry = new(
        "gatekeeper.tagBlockRules",
        r => new object?[] { r.TagKey, (int)r.BlockedOperations, r.SuppressRenameInventoryUi, r.HardLock },
        f => new TagBlockRule((string)f[0]!, (CustomizeOperation)(int)f[1]!, (bool)f[2]!, (bool)f[3]!));

    static readonly Runtime.SharedRegistry<ItemExclusionRule> ExclusionRegistry = new(
        "gatekeeper.itemExclusions",
        r => new object?[] { r.Match, (int)r.BlockedOperations, r.SuppressRenameInventoryUi, r.HardLock, r.DeferredAuthorityId },
        f => new ItemExclusionRule((string)f[0]!, (CustomizeOperation)(int)f[1]!, (bool)f[2]!, (bool)f[3]!, (string?)f[4]));

    static readonly Runtime.SharedRegistry<DeferredAuthorityRegistration> AuthorityRegistry = new(
        "gatekeeper.deferredAuthorities",
        a => new object?[]
        {
            a.AuthorityId, (int)a.Operations,
            (Func<ItemDrop.ItemData?, Player?, int, bool>)((i, p, op) => a.Handler(i, p, (CustomizeOperation)op)),
        },
        f =>
        {
            var fn = (Func<ItemDrop.ItemData?, Player?, int, bool>)f[2]!;
            return new DeferredAuthorityRegistration
            {
                AuthorityId = (string)f[0]!,
                Operations = (CustomizeOperation)(int)f[1]!,
                Handler = (i, p, op) => fn(i, p, (int)op),
            };
        });

    static TagBlockRule[] TagBlockRules => TagRuleRegistry.Items;
    static ItemExclusionRule[] ItemExclusions => ExclusionRegistry.Items;

    /// <summary>
    /// When this returns true for a player, soft tag/exclusion blocks are skipped —
    /// including soft <see cref="IsRenameInventorySuppressed"/> (inventory tab/tooltip handoff).
    /// RenameIt registers admin/VIP override here. Does <b>not</b> affect hard locks or deferred authority.
    /// Shared by every Drake mod.
    /// </summary>
    public static Func<Player?, bool>? TagBypass
    {
        get => Runtime.LibsShared.Get("gatekeeper.tagBypass") as Func<Player?, bool>;
        set => Runtime.LibsShared.Set("gatekeeper.tagBypass", value);
    }

    static void EnsureDefaultTagRules()
    {
        if (!Runtime.LibsShared.Once("gatekeeper.defaultTagRules"))
            return;
        RegisterTagBlockRule(DrakeCustomDataKeys.NoRename, CustomizeOperation.RenameName, suppressRenameInventoryUi: true);
        RegisterTagBlockRule(DrakeCustomDataKeys.NoDescription, CustomizeOperation.RenameDescription);
        RegisterTagBlockRule(DrakeCustomDataKeys.NoCraftedByEdit, CustomizeOperation.EditCraftedBy);
        RegisterTagBlockRule(DrakeCustomDataKeys.QuestItem, CustomizeOperation.AllEdits, suppressRenameInventoryUi: true);
        RegisterTagBlockRule(
            DrakeCustomDataKeys.HardNoRename,
            CustomizeOperation.RenameName,
            suppressRenameInventoryUi: true,
            hardLock: true);
        // Description / crafted-by hard locks block those ops only — do not hide the whole Rename inventory tab.
        RegisterTagBlockRule(
            DrakeCustomDataKeys.HardNoDescription,
            CustomizeOperation.RenameDescription,
            suppressRenameInventoryUi: false,
            hardLock: true);
        RegisterTagBlockRule(
            DrakeCustomDataKeys.HardNoCraftedByEdit,
            CustomizeOperation.EditCraftedBy,
            suppressRenameInventoryUi: false,
            hardLock: true);
        RegisterTagBlockRule(
            DrakeCustomDataKeys.Immutable,
            CustomizeOperation.AllEdits,
            suppressRenameInventoryUi: true,
            hardLock: true);
        // Quest / immutable stacks keep their look too (ReskinIcon sits outside AllEdits).
        const CustomizeOperation reskin = CustomizeOperation.ReskinIcon | CustomizeOperation.ReskinModel | CustomizeOperation.ReskinColor;
        RegisterTagBlockRule(DrakeCustomDataKeys.QuestItem, reskin);
        RegisterTagBlockRule(DrakeCustomDataKeys.Immutable, reskin, suppressRenameInventoryUi: false, hardLock: true);
        RegisterTagBlockRule(
            DrakeCustomDataKeys.DeferSuppressUi,
            CustomizeOperation.None,
            suppressRenameInventoryUi: true);
    }

    public static void RegisterTagBlockRule(string tagKey, CustomizeOperation blockedOperations) =>
        RegisterTagBlockRule(tagKey, blockedOperations, suppressRenameInventoryUi: false, hardLock: false);

    public static void RegisterTagBlockRule(
        string tagKey,
        CustomizeOperation blockedOperations,
        bool suppressRenameInventoryUi) =>
        RegisterTagBlockRule(tagKey, blockedOperations, suppressRenameInventoryUi, hardLock: false);

    public static void RegisterTagBlockRule(
        string tagKey,
        CustomizeOperation blockedOperations,
        bool suppressRenameInventoryUi,
        bool hardLock)
    {
        if (string.IsNullOrEmpty(tagKey))
            return;
        TagRuleRegistry.Add(new TagBlockRule(tagKey, blockedOperations, suppressRenameInventoryUi, hardLock));
    }

    public static void RegisterItemExclusion(ItemExclusionRule rule)
    {
        if (string.IsNullOrWhiteSpace(rule.Match) || rule.BlockedOperations == CustomizeOperation.None)
            return;
        ExclusionRegistry.Add(rule);
    }

    public static void RegisterValidator(CustomizeOperation operation, CustomizeEditValidator validator)
    {
        if (validator == null)
            return;
        ValidatorRegistry.Add(new ValidatorRegistration { Operation = operation, Validator = validator });
    }

    public static void RegisterDeferredEditAuthority(
        string authorityId,
        CustomizeOperation operations,
        DeferredEditHandler handler)
    {
        if (string.IsNullOrEmpty(authorityId) || handler == null || operations == CustomizeOperation.None)
            return;
        // Last registration for an id wins, as before.
        AuthorityRegistry.RemoveWhere(f => string.Equals((string?)f[0], authorityId, StringComparison.OrdinalIgnoreCase));
        AuthorityRegistry.Add(new DeferredAuthorityRegistration
        {
            AuthorityId = authorityId,
            Operations = operations,
            Handler = handler,
        });
    }

    static bool TryGetAuthority(string authorityId, out DeferredAuthorityRegistration reg)
    {
        foreach (var a in AuthorityRegistry.Items)
        {
            if (string.Equals(a.AuthorityId, authorityId, StringComparison.OrdinalIgnoreCase))
            {
                reg = a;
                return true;
            }
        }
        reg = null!;
        return false;
    }

    public static bool IsBlockedByTag(CustomizeOperation operation, ItemDrop.ItemData? item)
    {
        if (item == null)
            return true;
        EnsureDefaultTagRules();
        foreach (var rule in TagBlockRules)
        {
            if ((rule.BlockedOperations & operation) == 0)
                continue;
            if (DrakeTagManager.HasTag(item, rule.TagKey))
                return true;
        }
        return IsSoftOrHardExcluded(operation, item);
    }

    public static bool IsHardBlockedByTag(CustomizeOperation operation, ItemDrop.ItemData? item)
    {
        if (item == null)
            return true;
        EnsureDefaultTagRules();
        foreach (var rule in TagBlockRules)
        {
            if (!rule.HardLock)
                continue;
            if ((rule.BlockedOperations & operation) == 0)
                continue;
            if (DrakeTagManager.HasTag(item, rule.TagKey))
                return true;
        }
        return IsHardExcluded(operation, item);
    }

    public static bool IsDeferredFor(CustomizeOperation operation, ItemDrop.ItemData? item)
    {
        if (item == null || operation == CustomizeOperation.None)
            return false;
        if (DrakeTagManager.HasTag(item, DrakeCustomDataKeys.DeferEdits) &&
            (operation & CustomizeOperation.AllEdits) != 0)
            return true;
        if ((operation & CustomizeOperation.RenameName) != 0 &&
            DrakeTagManager.HasTag(item, DrakeCustomDataKeys.DeferRename))
            return true;
        if ((operation & CustomizeOperation.RenameDescription) != 0 &&
            DrakeTagManager.HasTag(item, DrakeCustomDataKeys.DeferDescription))
            return true;
        if ((operation & CustomizeOperation.EditCraftedBy) != 0 &&
            DrakeTagManager.HasTag(item, DrakeCustomDataKeys.DeferCraftedBy))
            return true;
        return TryGetDeferredExclusionAuthority(operation, item, out _);
    }

    public static string? GetEditAuthorityId(ItemDrop.ItemData? item)
    {
        if (item?.m_customData == null)
            return null;
        if (!item.m_customData.TryGetValue(DrakeCustomDataKeys.EditAuthority, out var id))
            return null;
        return string.IsNullOrWhiteSpace(id) ? null : id.Trim();
    }

    public static bool TryEvaluateDeferred(
        CustomizeOperation operation,
        ItemDrop.ItemData? item,
        Player? player,
        out bool allowed)
    {
        allowed = false;
        if (!IsDeferredFor(operation, item))
            return false;

        string? authorityId = GetEditAuthorityId(item);
        if (authorityId == null)
            TryGetDeferredExclusionAuthority(operation, item, out authorityId);

        if (authorityId == null ||
            !TryGetAuthority(authorityId, out var reg) ||
            (reg.Operations & operation) == 0)
        {
            allowed = false;
            return true;
        }

        try
        {
            allowed = reg.Handler(item, player, operation);
        }
        catch (Exception)
        {
            allowed = false;
        }

        return true;
    }

    public static bool IsRenameInventorySuppressed(ItemDrop.ItemData? item) =>
        IsRenameInventorySuppressed(item, Player.m_localPlayer);

    /// <summary>
    /// Soft inventory-UI suppress respects <see cref="TagBypass"/>; hard suppress does not.
    /// </summary>
    public static bool IsRenameInventorySuppressed(ItemDrop.ItemData? item, Player? player)
    {
        if (item == null)
            return false;
        EnsureDefaultTagRules();

        var bypass = false;
        try
        {
            bypass = TagBypass?.Invoke(player) == true;
        }
        catch
        {
            bypass = false;
        }

        foreach (var rule in TagBlockRules)
        {
            if (!rule.SuppressRenameInventoryUi)
                continue;
            if (!DrakeTagManager.HasTag(item, rule.TagKey))
                continue;
            if (rule.HardLock)
                return true;
            if (bypass)
                continue;
            return true;
        }

        foreach (var ex in ItemExclusions)
        {
            if (!ex.SuppressRenameInventoryUi)
                continue;
            if (!ItemNameMatch.Matches(item, ex.Match))
                continue;
            if (ex.HardLock)
                return true;
            if (bypass)
                continue;
            return true;
        }

        return false;
    }

    public static bool CanPerform(CustomizeOperation operation, ItemDrop.ItemData? item, Player? player)
    {
        if (item == null)
            return false;

        EnsureDefaultTagRules();

        if (IsHardBlockedByTag(operation, item))
            return false;

        if (TryEvaluateDeferred(operation, item, player, out var deferredAllowed))
        {
            if (!deferredAllowed)
                return false;
            return RunValidators(operation, item, player);
        }

        if (IsSoftBlocked(operation, item) && TagBypass?.Invoke(player) != true)
            return false;

        return RunValidators(operation, item, player);
    }

    static bool IsSoftBlocked(CustomizeOperation operation, ItemDrop.ItemData? item)
    {
        foreach (var rule in TagBlockRules)
        {
            if (rule.HardLock)
                continue;
            if ((rule.BlockedOperations & operation) == 0)
                continue;
            if (DrakeTagManager.HasTag(item, rule.TagKey))
                return true;
        }

        foreach (var ex in ItemExclusions)
        {
            if (ex.IsDeferred || ex.HardLock)
                continue;
            if ((ex.BlockedOperations & operation) == 0)
                continue;
            if (ItemNameMatch.Matches(item, ex.Match))
                return true;
        }

        return false;
    }

    static bool IsHardExcluded(CustomizeOperation operation, ItemDrop.ItemData? item)
    {
        foreach (var ex in ItemExclusions)
        {
            if (!ex.HardLock || ex.IsDeferred)
                continue;
            if ((ex.BlockedOperations & operation) == 0)
                continue;
            if (ItemNameMatch.Matches(item, ex.Match))
                return true;
        }
        return false;
    }

    static bool IsSoftOrHardExcluded(CustomizeOperation operation, ItemDrop.ItemData? item)
    {
        foreach (var ex in ItemExclusions)
        {
            if (ex.IsDeferred)
                continue;
            if ((ex.BlockedOperations & operation) == 0)
                continue;
            if (ItemNameMatch.Matches(item, ex.Match))
                return true;
        }
        return false;
    }

    static bool TryGetDeferredExclusionAuthority(
        CustomizeOperation operation,
        ItemDrop.ItemData? item,
        out string? authorityId)
    {
        authorityId = null;
        foreach (var ex in ItemExclusions)
        {
            if (!ex.IsDeferred)
                continue;
            if ((ex.BlockedOperations & operation) == 0)
                continue;
            if (!ItemNameMatch.Matches(item, ex.Match))
                continue;
            authorityId = ex.DeferredAuthorityId;
            return true;
        }
        return false;
    }

    static bool RunValidators(CustomizeOperation operation, ItemDrop.ItemData? item, Player? player)
    {
        foreach (var v in ValidatorRegistry.Items)
        {
            if (v.Operation != operation)
                continue;
            if (!v.Validator(item, player))
                return false;
        }
        return true;
    }
}
