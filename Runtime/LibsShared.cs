using System;
using System.Collections.Generic;
using System.Reflection;
using System.Threading;

namespace DrakeModsLibs.Runtime;

/// <summary>
/// The one store every copy of Libs shares. Libs is compiled into each Drake mod, so a game with three Drake mods has
/// three copies of every Libs type, each with its own static fields. Anything that must be the same for all of them
/// (registries, the Libs config, which copy owns the patches) lives here instead, in AppDomain data.
/// <para>
/// <b>Contract:</b> values hold only types every copy shares — BCL, BepInEx, Unity, Valheim, Jotunn — never a Libs
/// type (each copy's Libs types are different types). Libs enums travel as <c>int</c>; Libs delegates and interfaces
/// are wrapped into <c>Func</c>/<c>Action</c>. Keys and value shapes are additive only: never change an existing
/// shape, add a new key.
/// </para>
/// </summary>
internal static class LibsShared
{
    internal const string StoreKey = "DrakeModsLibs.Store.v1";

    /// <summary>This copy's assembly (the mod it's compiled into).</summary>
    internal static readonly Assembly Me = typeof(LibsShared).Assembly;

    static Dictionary<string, object>? _store;

    internal static Dictionary<string, object> Store
    {
        get
        {
            if (_store != null)
                return _store;
            // The AppDomain object is the same for every copy, so every copy agrees on this lock.
            lock (AppDomain.CurrentDomain)
            {
                if (AppDomain.CurrentDomain.GetData(StoreKey) is not Dictionary<string, object> d)
                {
                    d = new Dictionary<string, object>(StringComparer.Ordinal);
                    AppDomain.CurrentDomain.SetData(StoreKey, d);
                }
                return _store = d;
            }
        }
    }

    internal static T GetOrAdd<T>(string key, Func<T> create) where T : class
    {
        var d = Store;
        lock (d)
        {
            if (!d.TryGetValue(key, out var v))
            {
                v = create();
                d[key] = v;
            }
            return (T)v;
        }
    }

    internal static object? Get(string key)
    {
        var d = Store;
        lock (d)
            return d.TryGetValue(key, out var v) ? v : null;
    }

    internal static void Set(string key, object? value)
    {
        var d = Store;
        lock (d)
        {
            if (value == null)
                d.Remove(key);
            else
                d[key] = value;
        }
        Bump();
    }

    /// <summary>True the first time any copy asks for <paramref name="key"/>; false for every later ask, in any copy.</summary>
    internal static bool Once(string key)
    {
        var d = Store;
        lock (d)
        {
            if (d.ContainsKey(key))
                return false;
            d[key] = true;
            return true;
        }
    }

    // One shared int (an int[1] in the store), read lock-free on hot paths.
    static int[]? _revCell;
    static int[] RevCell => _revCell ??= GetOrAdd("rev", () => new int[1]);

    /// <summary>Changes whenever any shared registry changes, so each copy can cache typed views cheaply.</summary>
    internal static int Revision => Volatile.Read(ref RevCell[0]);

    internal static void Bump() => Interlocked.Increment(ref RevCell[0]);

    /// <summary>A shared operation published by the owner copy (see <see cref="LibsHost"/>), or null.</summary>
    internal static T? OwnerOp<T>(string name) where T : Delegate => Get("op." + name) as T;

    internal static void PublishOwnerOp(string name, Delegate op) => Set("op." + name, op);
}

/// <summary>
/// A registry kept in <see cref="LibsShared"/> and seen by every copy. Each entry is stored as
/// <c>object[] { Assembly origin, object original, shared fields... }</c>. The copy that registered an entry gets its
/// own object back; other copies get one rebuilt from the shared fields.
/// </summary>
internal sealed class SharedRegistry<T>
{
    readonly string _key;
    readonly Func<T, object?[]> _toShared;
    readonly Func<object?[], T> _fromShared;
    int _rev = -1;
    T[] _items = Array.Empty<T>();

    internal SharedRegistry(string key, Func<T, object?[]> toShared, Func<object?[], T> fromShared)
    {
        _key = key;
        _toShared = toShared;
        _fromShared = fromShared;
    }

    List<object?[]> Records => LibsShared.GetOrAdd(_key, () => new List<object?[]>());

    internal void Add(T item)
    {
        var fields = _toShared(item);
        var rec = new object?[fields.Length + 2];
        rec[0] = LibsShared.Me;
        rec[1] = item;
        Array.Copy(fields, 0, rec, 2, fields.Length);
        var list = Records;
        lock (list)
            list.Add(rec);
        LibsShared.Bump();
    }

    /// <summary>Removes entries whose shared fields match.</summary>
    internal void RemoveWhere(Func<object?[], bool> match)
    {
        var list = Records;
        int removed;
        lock (list)
            removed = list.RemoveAll(r => match(Fields(r)));
        if (removed > 0)
            LibsShared.Bump();
    }

    internal bool Any(Func<object?[], bool> match)
    {
        var list = Records;
        lock (list)
        {
            foreach (var r in list)
                if (match(Fields(r)))
                    return true;
        }
        return false;
    }

    /// <summary>All entries as this copy's own type, in registration order. Rebuilt only when the store changes.</summary>
    internal T[] Items
    {
        get
        {
            var rev = LibsShared.Revision;
            if (rev == _rev)
                return _items;
            var list = Records;
            T[] items;
            lock (list)
            {
                items = new T[list.Count];
                for (var i = 0; i < list.Count; i++)
                    items[i] = Rehydrate(list[i]);
            }
            _items = items;
            _rev = rev;
            return items;
        }
    }

    T Rehydrate(object?[] rec) =>
        ReferenceEquals(rec[0], LibsShared.Me) ? (T)rec[1]! : _fromShared(Fields(rec));

    static object?[] Fields(object?[] rec)
    {
        var f = new object?[rec.Length - 2];
        Array.Copy(rec, 2, f, 0, f.Length);
        return f;
    }
}
