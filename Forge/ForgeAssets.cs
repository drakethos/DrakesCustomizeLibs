using System;
using System.Collections.Generic;
using System.Reflection;
using BepInEx.Logging;
using HarmonyLib;
using SoftReferenceableAssets;
using UnityEngine;
using Object = UnityEngine.Object;

namespace DrakeModsLibs.Forge;

/// <summary>
/// How the Forge helpers find game assets, without Jotunn (same approach as Forge Runtime 0.5's ForgeGame):
/// prefabs from ZNetScene, then ObjectDB, then Valheim's soft-referenced asset catalog (creatures and many props aren't
/// loaded at the main menu), then any loaded top-level object; materials, shaders and other assets from what's loaded.
/// Same order Jotunn's PrefabManager used, so results match.
/// </summary>
internal static class ForgeAssets
{
    internal static readonly ManualLogSource Log = BepInEx.Logging.Logger.CreateLogSource("DrakeModsLibs.Forge");

    // Private game fields, through Harmony: a direct access compiles against the publicized assembly but throws in game.
    private static readonly AccessTools.FieldRef<ZNetScene, Dictionary<int, GameObject>> NamedPrefabs =
        AccessTools.FieldRefAccess<ZNetScene, Dictionary<int, GameObject>>("m_namedPrefabs");
    private static readonly AccessTools.FieldRef<ObjectDB, Dictionary<int, GameObject>> ItemByHash =
        AccessTools.FieldRefAccess<ObjectDB, Dictionary<int, GameObject>>("m_itemByHash");
    // AssetBundleLoader is internal to Valheim: by name.
    private static readonly MethodInfo? LoaderInitialized =
        AccessTools.PropertyGetter(AccessTools.TypeByName("SoftReferenceableAssets.AssetBundleLoader"), "Initialized");
    private static readonly FieldInfo? SoftAssetLoader = AccessTools.Field(typeof(SoftReferenceableAssets.Runtime), "s_assetLoader");

    private static Dictionary<string, AssetID>? _softPrefabs;
    private static readonly Dictionary<string, GameObject> SoftLoaded = new(StringComparer.Ordinal);
    private static readonly Dictionary<Type, Dictionary<string, Object>> AssetCache = new();

    /// <summary>A prefab by name: ZNetScene, ObjectDB, Valheim's soft-referenced assets, then any loaded top-level object.</summary>
    internal static GameObject? GetPrefab(string? name)
    {
        if (string.IsNullOrEmpty(name))
            return null;
        var hash = name!.GetStableHashCode();
        if (ZNetScene.instance != null && NamedPrefabs(ZNetScene.instance) is { } named && named.TryGetValue(hash, out var fromScene) && fromScene != null)
            return fromScene;
        if (ObjectDB.instance != null && ItemByHash(ObjectDB.instance) is { } items && items.TryGetValue(hash, out var fromDb) && fromDb != null)
            return fromDb;
        // Only a top-level object can be a prefab: a child that happens to share the name isn't.
        return FromSoftReference(name!) ?? (Find<GameObject>(name) is { } found && found.transform.parent == null ? found : null);
    }

    /// <summary>Any loaded asset of type <typeparamref name="T"/> by name (a material to borrow, a shader...).</summary>
    internal static T? Find<T>(string? name) where T : Object
    {
        if (string.IsNullOrEmpty(name))
            return null;
        if (!AssetCache.TryGetValue(typeof(T), out var map) || (map.TryGetValue(name!, out var stale) && stale == null))
        {
            map = new Dictionary<string, Object>(StringComparer.Ordinal);
            foreach (var asset in Resources.FindObjectsOfTypeAll(typeof(T)))
                if (asset != null && (!map.TryGetValue(asset.name, out var existing) || Better(asset, existing)))
                    map[asset.name] = asset;
            AssetCache[typeof(T)] = map;
        }

        return map.TryGetValue(name!, out var found) && found != null ? (T)found : null;
    }

    private static bool SoftReferencesReady()
    {
        try
        {
            return SoftAssetLoader?.GetValue(null) is { } loader && LoaderInitialized != null &&
                   LoaderInitialized.DeclaringType!.IsInstanceOfType(loader) && LoaderInitialized.Invoke(loader, null) is true;
        }
        catch (Exception)
        {
            return false;
        }
    }

    /// <summary>A prefab from Valheim's soft-reference catalog, loaded and held (clones share its meshes and materials).</summary>
    private static GameObject? FromSoftReference(string name)
    {
        if (SoftLoaded.TryGetValue(name, out var loaded) && loaded != null)
            return loaded;
        if (!SoftReferencesReady())
            return null;
        if (_softPrefabs == null)
        {
            _softPrefabs = new Dictionary<string, AssetID>(StringComparer.Ordinal);
            var paths = new Dictionary<string, string>(StringComparer.Ordinal);
            foreach (var kv in SoftReferenceableAssets.Runtime.GetAllAssetPathsInBundleMappedToAssetID())
            {
                if (!kv.Key.EndsWith(".prefab", StringComparison.OrdinalIgnoreCase) || kv.Key.StartsWith("Assets/UI/", StringComparison.OrdinalIgnoreCase))
                    continue;
                var key = System.IO.Path.GetFileNameWithoutExtension(kv.Key);
                if (paths.TryGetValue(key, out var old) && !Secondary(old))
                    continue;
                paths[key] = kv.Key;
                _softPrefabs[key] = kv.Value;
            }
        }

        if (!_softPrefabs.TryGetValue(name, out var id))
            return null;
        try
        {
            var reference = new SoftReference<GameObject>(id);
            reference.Load();
            var asset = reference.Asset;
            if (asset != null)
                SoftLoaded[name] = asset;
            return asset;
        }
        catch (Exception ex)
        {
            Log.LogWarning($"Couldn't load '{name}' from Valheim's assets: {ex.Message}");
            return null;
        }
    }

    /// <summary>Where a name appears more than once, a location or Deep North prop copy loses to the other (as Jotunn chose).</summary>
    private static bool Secondary(string path) =>
        path.StartsWith("Assets/world/Locations", StringComparison.OrdinalIgnoreCase) ||
        path.StartsWith("Assets/world/Props/DeepNorth", StringComparison.OrdinalIgnoreCase);

    /// <summary>Between two loaded objects with one name: a prefab (no parent) over a child, a working shader over the error one.</summary>
    private static bool Better(Object candidate, Object existing)
    {
        if (existing == null)
            return true;
        if (candidate is GameObject c && existing is GameObject e)
            return c.transform.parent == null && e.transform.parent != null;
        if (candidate is Material cm && existing is Material em)
            return IsError(em) && !IsError(cm);
        return false;
    }

    private static bool IsError(Material m) => m.shader == null || m.shader.name == "Hidden/InternalErrorShader";
}
