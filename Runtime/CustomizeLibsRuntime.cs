using System;
using DrakeModsLibs.API;

namespace DrakeModsLibs.Runtime;

/// <summary>
/// Display and stack hooks registered by the Drake mods. Shared by every copy of Libs (see <see cref="LibsShared"/>),
/// so RenameIt's layer and ItemShop's overlay land in one list no matter which mod's copy reads it.
/// </summary>
internal static class CustomizeLibsRuntime
{
    internal static bool ShowItemStandItemNameWhenNoAccess
    {
        get => LibsShared.Get("display.itemStandNameWhenNoAccess") is not bool b || b;
        set => LibsShared.Set("display.itemStandNameWhenNoAccess", value);
    }

    // ---- stack merge policy: one slot, last registration wins (as before) ----------------------------------------
    // Shape: object[] { Assembly origin, IStackMergePolicy original, Func<bool> separate, Func<bool> hardLock,
    //                   Func<ItemDrop.ItemData?, int> force }

    sealed class SharedStackPolicy : IStackMergePolicy
    {
        readonly Func<bool> _separate, _hardLock;
        readonly Func<ItemDrop.ItemData?, int> _force;

        internal SharedStackPolicy(Func<bool> separate, Func<bool> hardLock, Func<ItemDrop.ItemData?, int> force)
        {
            _separate = separate;
            _hardLock = hardLock;
            _force = force;
        }

        public bool SeparateStacksEnabled => _separate();
        public bool SeparateStacksHardLock => _hardLock();
        public DrakeStackForce GetStackForce(ItemDrop.ItemData? item) => (DrakeStackForce)_force(item);
    }

    static int _policyRev = -1;
    static IStackMergePolicy? _policy;

    internal static IStackMergePolicy? StackMergePolicy
    {
        get
        {
            var rev = LibsShared.Revision;
            if (rev == _policyRev)
                return _policy;
            var rec = LibsShared.Get("stack.policy") as object[];
            _policy = rec == null
                ? null
                : ReferenceEquals(rec[0], LibsShared.Me)
                    ? (IStackMergePolicy)rec[1]
                    : new SharedStackPolicy((Func<bool>)rec[2], (Func<bool>)rec[3], (Func<ItemDrop.ItemData?, int>)rec[4]);
            _policyRev = rev;
            return _policy;
        }
        set
        {
            if (value == null)
            {
                LibsShared.Set("stack.policy", null);
                return;
            }
            var p = value;
            LibsShared.Set("stack.policy", new object[]
            {
                LibsShared.Me, p,
                (Func<bool>)(() => p.SeparateStacksEnabled),
                (Func<bool>)(() => p.SeparateStacksHardLock),
                (Func<ItemDrop.ItemData?, int>)(i => (int)p.GetStackForce(i)),
            });
        }
    }

    // ---- display name modifiers and layers -------------------------------------------------------------------------

    sealed class SharedModifier : IDisplayNameModifier
    {
        readonly Func<ItemDrop.ItemData?, bool> _affects;
        readonly Func<ItemDrop.ItemData?, string> _prefix;

        internal SharedModifier(Func<ItemDrop.ItemData?, bool> affects, Func<ItemDrop.ItemData?, string> prefix)
        {
            _affects = affects;
            _prefix = prefix;
        }

        public bool AffectsDisplay(ItemDrop.ItemData? item) => _affects(item);
        public string GetPrefixRaw(ItemDrop.ItemData? item) => _prefix(item);
    }

    sealed class SharedLayer : IItemDisplayNameLayer
    {
        readonly Func<ItemDrop.ItemData?, string, string?> _apply;

        internal SharedLayer(int priority, Func<ItemDrop.ItemData?, string, string?> apply)
        {
            Priority = priority;
            _apply = apply;
        }

        public int Priority { get; }

        public bool TryApply(ItemDrop.ItemData? item, ref string displayName)
        {
            var result = _apply(item, displayName);
            if (result == null)
                return false;
            displayName = result;
            return true;
        }
    }

    /// <summary>Shape: { Func&lt;ItemData?, bool&gt; affects, Func&lt;ItemData?, string&gt; prefix }</summary>
    internal static readonly SharedRegistry<IDisplayNameModifier> DisplayNameModifiers = new(
        "display.modifiers",
        m => new object?[]
        {
            (Func<ItemDrop.ItemData?, bool>)m.AffectsDisplay,
            (Func<ItemDrop.ItemData?, string>)m.GetPrefixRaw,
        },
        f => new SharedModifier((Func<ItemDrop.ItemData?, bool>)f[0]!, (Func<ItemDrop.ItemData?, string>)f[1]!));

    /// <summary>Shape: { int priority, Func&lt;ItemData?, string, string?&gt; apply (null = not applied) }</summary>
    internal static readonly SharedRegistry<IItemDisplayNameLayer> DisplayNameLayers = new(
        "display.layers",
        l => new object?[]
        {
            l.Priority,
            (Func<ItemDrop.ItemData?, string, string?>)((item, name) => l.TryApply(item, ref name) ? name : null),
        },
        f => new SharedLayer((int)f[0]!, (Func<ItemDrop.ItemData?, string, string?>)f[1]!));

    // Registered-object identity, so the same instance isn't added twice (as before).
    internal static bool Contains<T>(SharedRegistry<T> registry, T item) where T : class
    {
        foreach (var x in registry.Items)
            if (ReferenceEquals(x, item))
                return true;
        return false;
    }

    // Sorted snapshot of the layers, rebuilt only when the store changes.
    static int _sortedRev = -1;
    static IItemDisplayNameLayer[] _sorted = Array.Empty<IItemDisplayNameLayer>();

    internal static IItemDisplayNameLayer[] SortedLayers
    {
        get
        {
            var rev = LibsShared.Revision;
            if (rev != _sortedRev)
            {
                var items = DisplayNameLayers.Items;
                var copy = (IItemDisplayNameLayer[])items.Clone();
                // stable by priority, like OrderBy
                var idx = new int[copy.Length];
                for (var i = 0; i < idx.Length; i++) idx[i] = i;
                Array.Sort(idx, (a, b) =>
                {
                    var c = copy[a].Priority.CompareTo(copy[b].Priority);
                    return c != 0 ? c : a.CompareTo(b);
                });
                var sorted = new IItemDisplayNameLayer[copy.Length];
                for (var i = 0; i < idx.Length; i++) sorted[i] = copy[idx[i]];
                _sorted = sorted;
                _sortedRev = rev;
            }
            return _sorted;
        }
    }
}
