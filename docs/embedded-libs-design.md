# Embedded Libs: one source, no Libs mod, full compatibility

> **Current direction (2026-12-02):** the DrakeModsLibs **package stays** for the mods built around it (RenameIt, ReskinIt,
> ItemShop, LockSmith). Other mods graft only the modules they use (`Modules/`, e.g. ServerTeams: UI). The shared store,
> patch ownership and hand-over below are what lets the package and grafted copies cooperate. "Every mod embeds all of
> Libs" (below) was the first plan and is superseded; the machinery is reused for grafting.

Status: **implemented on `feature/embedded-libs`** (2026-11-24) in DrakeModsLibs, RenameIt, ReskinIt, ItemShop, LockSmith, DrakesServerTeams, DrakesTestLab and DrakesOmniConfig. Not merged or released. See "Implementation" right below for where the build differs from the plan, and the spike results under section 7.

## Implementation (2026-11-24)

What shipped on the branch, and where it differs from the plan below:

- **Shared store**: `Runtime/LibsShared.cs` (`LibsShared` + `SharedRegistry<T>`). A registry entry is `object[] { origin assembly, original object, shared fields... }`; the registering copy gets its own object back, other copies get one rebuilt from the fields. Typed views are cached per copy and rebuilt only when the store's revision changes.
- **Moved into the store**: display layers/modifiers, stack policy, item-stand flag (`CustomizeLibsRuntime`); gatekeeper validators, tag rules, exclusions, deferred authorities, `TagBypass`; piece claims; category aliases; permission profiles (ReskinIt links to RenameIt's across copies); piece-menu tabs; menu bindings (+ linked tabs, logged conflicts); customization events; inventory tab registrations and priority changes.
- **Stateful services go to the owner copy**: the inventory tab window (`DrakeTabHost`) is one session; non-owner copies forward open/close/notify/state through owner ops (`op.tabhost.*` in the store). `UkWindow`'s open list, open order, input block count and the single Esc runner are in the store, so `UkWindow.AnyOpen` and Esc work across mods.
- **Patch ownership**: `Runtime/LibsHost.cs`, `DrakeLibs.Attach(this)` (public entry, `DrakeLibs.cs`). Versions compare semver-style (a release beats its pre-releases).
- **Patch collisions** (differs from §4): instead of converting the attribute patch classes to manual `Patch` calls, each Libs `[HarmonyPatch]` class got `static bool Prepare() => HarmonyPatchHub.Applying;`. That flag is only true while the owner applies the Libs patches (`HarmonyPatchHub` now lists the Libs patch classes explicitly by namespace), so a mod's own `PatchAll()` skips them.
- **Config** (differs from §2): `CustomizeLibsPlugin` stays as a tiny `[BepInPlugin("com.drakemods.libs")]` in every mod. BepInEx loads one (it logs "Skipping ... duplicate" for the rest), and its `Config` becomes the shared `ConfigFile`, so `com.drakemods.libs.cfg` still shows in configuration managers and `setConfig guid=com.drakemods.libs` in tests still works. Mods keep a **soft** dependency on that GUID so it (and an old standalone Libs) loads first.
- **Build**: `Embed/DrakeModsLibs.Embed.targets` (imported from each mod's `Directory.Build.targets` when `EmbedDrakeModsLibs=true`) ILRepacks Libs into the mod right after `CoreCompile`, internalizing everything except `CustomizeLibsPlugin`, and replaces the "no ServerSync in a mod DLL" check with one that only refuses a loose `ServerSync.dll`.
- **Unchanged, per copy**: UI controls/Toolkit, Forge loaders, `CompatHost`, `DrakeConfigSync`, `DrakeProgression`/`DrakeDiscovery`, custom-data catalog (built-ins only, identical in every copy).
- **Consumers**: RenameIt, ReskinIt, ItemShop, LockSmith, ServerTeams: `EmbedDrakeModsLibs`, no `DrakeMods-DrakeModsLibs` package dependency, soft Libs dependency, `Attach` first in `Awake`. ServerTeams registers its Team Ward claim directly. DrakesTestLab patches every copy of `MenuKeyBinding.IsTokenHeld` (after all mods load). DrakesOmniConfig uses the Libs dialog only when the standalone `DrakeModsLibs.dll` is loaded.
- **Test**: suite `DrakeModsLibs-Embedded` (hooks in `Testing/LibsTestHooks.cs`): all copies attached, one owner, no method patched twice, no old-Libs patches, settings plugin owns the shared config, every mod's tabs/claims/bindings in the store.

Known gaps:
- DrakesOmniConfig no longer gets the Libs-styled dialog (it isn't a Jotunn mod, so it can't embed Libs); it uses its built-in dialog. A store-published dialog op could bring it back.
- DrakesAssetForge's code generator still emits a `DrakeMods-DrakeModsLibs` dependency for generated mods.
- CI: a mod repo checked out alone has no `../DrakeModsLibs/Embed`; CI needs the Libs repo (or the targets file and DLL) to embed.
- Libs version is still 1.0.6 (no version bumps without the user). Bump before release so the newest-copy rule is meaningful.

## The goal

- Libs stays **one git repo** (the single source of truth), versioned as today.
- Each mod **compiles a pinned Libs version into its own DLL** at release.
- **No Libs plugin and no Libs package.** There is no `com.drakemods.libs` plugin running; players install only the mods they want.
- Drake mods installed together **still cooperate exactly as today**: shared display layers, edit rules, stack policy, tabs, key bindings, events, and no duplicated patches.

## 1. What actually needs sharing

Compiling Libs into each mod gives each copy its own static fields, so without extra work each copy has its own registries and applies its own patches.

| Shared thing | Where today | What breaks with N independent copies |
|---|---|---|
| Display/tooltip/stack/look patches | `Patches/*` | Every copy patches `InventoryGrid.CreateItemTooltip`, `VisEquipment.*`, stack merge etc.: double prefixes, double tints. |
| Display layers and modifiers | `Runtime/CustomizeLibsRuntime` | RenameIt's layer and ItemShop's overlay land in different lists, so there's no ordering between them. |
| Stack merge policy | `CustomizeLibsRuntime.StackMergePolicy` | The patching copy doesn't see a policy set in another copy. |
| Edit rules | `Tags/CustomizationGatekeeper` | LockSmith's "locked" rule is invisible to RenameIt's copy. |
| Piece claims | `API/PieceInteractionClaims` | ServerTeams' Team Ward claim is invisible to RenameIt's Shift+Use. |
| Shared menus and keys | `UI/DrakeTabHost`, `Integration/PieceMenuTabs`, `Input/MenuBindingRegistry` | Each mod gets its own tab window and its own key-conflict list. |
| Events | `API/CustomizationEvents` | A rename in RenameIt doesn't fire ItemShop's subscriber. |
| Categories, permission sources, custom-data catalog | `Permissions/*`, `Data/DrakeCustomDataCatalog` | Entries registered by one mod are missing in the others. |
| Libs config | `Integration/DrakeIntegrationConfig` (bound to the Libs plugin's config) | No plugin means no `Config`; two copies binding the same file would overwrite each other. |

**Already shared, no work needed:** custom names, descriptions, tags, icon/model overrides and tints live in the item's `m_customData`, which every copy reads the same way.

**Fine to duplicate, no change:** UI controls and the UI Toolkit kit, `Forge/*` caches (keyed by the caller's assembly), `CompatHost` (per-owner by design), `DrakeConfigSync` with its internalized ServerSync (per mod by design), `Progression/*`, `ItemCustomDataReader`, tag and name get/set, HUD messages.

So two things need one owner: **the registries** and **the patches**. They're solved separately.

## 2. Registries: one shared store, no owner needed

Copies can't share Libs' own types (each copy's `IItemDisplayNameLayer` is a different type), but they **can** share anything from the BCL, Valheim, Unity, Jotunn and BepInEx, because those assemblies exist once.

So the registries move out of per-copy statics into **one shared store**, created by whichever copy gets there first and reused by everyone:

```csharp
// Inside Libs, compiled into every mod.
static Dictionary<string, object> Store =>
    (Dictionary<string, object>)(AppDomain.CurrentDomain.GetData("DrakeModsLibs.Store.v1")
        ?? CreateUnderLock());   // first copy creates it; later copies get the same object
```

Entries use only shared types, for example:

| Key | Value type |
|---|---|
| `displayLayers` | `List<KeyValuePair<int, Func<ItemDrop.ItemData, string, string>>>` (priority, apply) |
| `editValidators` | `List<object[]>` of `{ int operation, Func<ItemDrop.ItemData, Player, bool> }` |
| `pieceClaims` | `List<KeyValuePair<string, Func<Piece, bool>>>` |
| `tabs` | `List<object[]>` of `{ string id, Func<ItemDrop.ItemData,bool> available, Action<ItemDrop.ItemData,string,Transform> show, ... }` |
| `events` | `Dictionary<string, List<Delegate>>` (`Action<Player, ItemDrop.ItemData, string, string>` etc.) |
| `config` | the one `BepInEx.Configuration.ConfigFile` for `com.drakemods.libs.cfg` |

Libs' public API keeps its current signatures; consumer code doesn't change. Internally each `Register...` call wraps the Libs type into a shared-type delegate and adds it to the store:

```csharp
public static void RegisterDisplayNameLayer(IItemDisplayNameLayer layer) =>
    SharedStore.DisplayLayers.Add(new(layer.Priority,
        (item, name) => layer.TryApply(item, ref name) ? name : null));
```

Every copy reads the same lists, so `CanPerform`, `GetDisplayNameForUi`, tab lookup and so on give the same answer in every mod. There's nothing to forward and no load-order dependency: a mod that registers in its `Awake` is visible to every copy immediately.

**The store layout is the compatibility contract.** Keys and value shapes are additive only: never change an existing entry's shape, add a new key instead (`displayLayers2`). Libs' C# API itself can change freely, since it only matters when a mod is built.

## 3. Patches: one owner, handed over to the newest

Each mod calls one line in its `Awake` (a static entry point compiled into the mod):

```csharp
DrakeLibs.Attach(this);   // this = the host plugin
```

`Attach` does the following, under a lock stored in the shared store:

1. Record this copy as a candidate: Libs version, host GUID, and two delegates, `Action Patch` and `Action Unpatch`.
2. If there's no owner yet, **this copy becomes the owner** and applies the Libs patches under its own Harmony ID (`drakemods.libs@<hostGuid>`).
3. If there's an owner with a **lower** Libs version, the old owner runs `Unpatch` (`Harmony.UnpatchID` on its own ID) and **this copy patches instead**. Equal versions keep the current owner (same code).
4. Otherwise do nothing: this copy is a guest.

Result: **at any moment exactly one copy's patches are installed**, and once all mods have loaded it's the newest Libs present, whatever the load order. Handovers only happen during plugin loading, before a world is entered, and patches read their data from the shared store, so nothing needs migrating.

Patches also follow the existing "dormant until used" rule (architecture review G6/G7b): the owner installs a feature's patches only when some mod has registered for that feature in the store.

**Why handover and not "everyone patches, guard inside":** with handover, other mods' authors and `ModGuard`'s overlap report see one Drake patch per method, not one per installed Drake mod. Libs has bool prefixes (`Character.ShowPickupMessage`, the stack prefixes) that must run only once anyway. Libs has no transpilers, so unpatching is clean.

### Who works with whom (from the code, 2026-11-24)

| Pair | What they share through Libs | Libs feature |
|---|---|---|
| RenameIt ↔ ReskinIt | The item tab window (`DrakeTabHost`, ReskinIt priority 50, RenameIt 100); display names (ReskinIt reads `GetDisplayNameForUi`); edit permissions and validators | Item tabs, Display, Edit rules |
| RenameIt ↔ LockSmith | Piece claims (LockSmith claims a piece, so RenameIt's Shift+Use rename stands aside); RenameIt's "Name" tab inside LockSmith's piece menu; RenameIt soft-depends on LockSmith for ward hover | Piece claims, Piece tabs |
| LockSmith ↔ ItemShop | Shop, Buy, Layout and Mail tabs inside LockSmith's piece menu, ordered by `PieceTabOrder`; ItemShop checks for LockSmith in the mailbox settings | Piece tabs |
| ServerTeams ↔ RenameIt / LockSmith | Team Ward registers a piece claim (today by reflection), so other Shift+Use menus stand aside | Piece claims |
| ItemShop ↔ ReskinIt | Item racks show ReskinIt's model overrides and tints (read from item data) | Looks (data only) |
| AssetForge, OmniConfig | Only the UI kit or Forge loaders; nothing shared with other mods | None (per-copy) |

(DrakesForgeBench is unfinished and left out of this plan for now.)

What each shared feature needs, and who turns it on:

| Feature | Patches | Turned on by |
|---|---|---|
| Display (names, tooltips, pickup messages) | yes | RenameIt registering layers/modifiers |
| Stacks | yes | RenameIt's stack policy |
| Looks (icon/model override, tints) | yes | ReskinIt |
| Item tabs (Shift+RMB inventory) | yes | RenameIt, ReskinIt registering tabs |
| Piece tabs, piece claims | no (data only) | RenameIt, LockSmith, ItemShop, ServerTeams |
| Edit rules, categories, permission sources | no (data only) | RenameIt, ReskinIt |

So **"don't run what nobody needs" already falls out of the design**: the owner installs a feature's patches only when that feature has a registrant in the store. A LockSmith-only install patches nothing from Libs; LockSmith + ItemShop only fill the piece-tab list; Display patches appear only once RenameIt registers.

### Why the owner is "newest Libs", not "highest-ranked mod"

A fixed mod ranking (RenameIt > ReskinIt, LockSmith > ItemShop, ...) is tempting, but it decides the wrong thing:

- **Which copy patches** must be the newest Libs. If RenameIt ships Libs 1.2 and ReskinIt ships 1.4 with a fixed look patch, ranking RenameIt first would run the old patch and lose ReskinIt's fix. That's the feature loss you want to avoid.
- **Whose behaviour wins** when mods overlap is a separate question, and the code **already has a hierarchy for it**, stored with each registration: display layer priority (`RenameItBase 100`, `CosmeticPrefix 150`, `LootOverlay 200`, `ShopOverlay 300`), item tab priority (ReskinIt 50, RenameIt 100, features 200), piece tab order (`PieceTabOrder` config), and piece claims. These live in the shared store, so they keep working no matter which copy patches.

The pair links above stay exactly as they are; they're just entries in the shared store now instead of in the Libs plugin.

### Cost

- **Runtime:** the same as today. One copy's patches are installed; layers and claims are called through delegates instead of interfaces (same cost). The lock is only taken while registering during startup.
- **Unused code:** Mono only compiles a method the first time it's called and only runs a class's static setup on first use, so Libs code a mod never touches costs disk space only, not CPU or memory.
- **Disk:** Libs is about 350 KB per mod. Trimming per mod is possible later but not needed.
- **Loading Libs code on demand** (keeping parts of Libs as embedded resources and loading them only when a partner mod is present) was considered and isn't worth it: every mod uses the UI kit itself, and the feature gating above already skips the work.

### Old standalone Libs still installed

A profile may still contain `DrakeModsLibs 1.0.x` from Thunderstore. It runs as its own plugin and patches with the fixed ID `drakemods.DrakeModsLibs`. The owner checks `Chainloader.PluginInfos` for `com.drakemods.libs`; if present, it calls `Harmony.UnpatchID("drakemods.DrakeModsLibs")` and logs that the old package can be removed. Old, un-updated mods built against it would still register into its now-unused registries, so the log should name them and say to update.

## 4. Patch collisions inside each mod's own DLL

Merging Libs into a mod's DLL creates two traps:

1. `HarmonyPatchHub` calls `harmony.PatchAll(typeof(HarmonyPatchHub).Assembly)`. That assembly is now the host mod, so it would apply the mod's own patches a second time. **Replace it with an explicit list of Libs patch classes.**
2. RenameIt, ItemShop, ReskinIt and LockSmith call `_harmony.PatchAll()` on their own assembly, which would now find Libs' `[HarmonyPatch]` classes and apply them outside the ownership rule. **Convert the five attribute-driven classes in `Patches/` to manual `harmony.Patch(...)` in an `Apply(...)` method**, the way `InventoryStackPatches` and `ItemTooltipPatches` already work.

## 5. Build and release

- **Libs repo** keeps building `DrakeModsLibs.dll` (ServerSync internalized, as today) and stamps `LibsBuildInfo.Version`. `CustomizeLibsPlugin` is removed; its `Awake` work moves into `DrakeLibs.Attach` and the owner's patch step.
- **Consumers** set `EmbedDrakeModsLibs=true` (new switch in the shared `DrakeMod.Build.targets`):
  - the Libs reference becomes `Private=true`, and ILRepack merges it into the mod DLL with `Internalize="true"`;
  - `[BepInDependency("com.drakemods.libs")]` and the Thunderstore dependency are removed;
  - `Awake` gains `DrakeLibs.Attach(this);` as its first line.
- **Pinning:** a consumer builds against a Libs git tag (submodule or a versioned DLL in a local feed folder). The zip ships exactly that version.
- **Pre-Release-Check** gains: embedded `LibsBuildInfo.Version` matches the pin; no `[BepInPlugin]` from Libs in the DLL; `Attach` is called. `Verify-NoServerSyncInModDll.ps1` must allow ServerSync inside the internalized Libs.
- **Release order goes away for players.** A Libs fix reaches players when any one updated mod ships it, because the newest copy becomes the owner.
- **Semver:** only the shared-store layout (section 2) has to stay backward compatible. The Libs C# API can break between pins; fix the consumer when you bump it.

### Consumer code that must change

- `DrakesServerTeams/UI/LibsBridge.cs` finds Libs by the assembly name `DrakeModsLibs`, which won't exist. Switch it to adding its claim to the store's `pieceClaims` list directly. It stays dependency-free, which is what it wants.
- `DrakesReskinIt/Testing/ReskinItTestHooks.cs` uses `AccessTools.TypeByName("DrakeModsLibs.Patches.ItemLookPatches")`, which would match any copy. Ask the store for the owner instead.
- `DrakesRenameItLegacy` vendors an older Libs slice that doesn't know about the store. It's meant to run alone; if it's ever installed next to suite mods, both would patch. Either keep it documented as "don't combine", or switch it to `EmbedDrakeModsLibs`.

## 6. What's lost compared to the Libs mod

Nothing functional, if section 7 passes. The trade-offs:

- The store layout is a contract you must keep additive.
- Each mod's DLL grows by the Libs size.
- Mixed installs where one mod has a much older embedded Libs still work: the newest copy patches, the older copy's registrations go into the same store. An older copy can't use features its version doesn't know about, which is the same as today.

## 7. Prove first (TestLab spike, before touching real mods)

Two stub mods each embedding a stub Libs (versions 1.1.0 and 1.2.0) with a fake display layer, a fake tooltip patch, and a third stub with no Libs reading the store.

| # | Question | Pass condition |
|---|---|---|
| S1 | Do `AppDomain.SetData/GetData` share one object across mod assemblies in Valheim's Mono? | Both copies see the same `Dictionary` instance (reference-equal). |
| S2 | Handover in both load orders | With 1.1.0 loaded first, then 1.2.0: 1.1.0 unpatched, 1.2.0 patched. Reverse order: 1.1.0 never patches. `Harmony.GetPatchInfo` shows one Drake owner on the tooltip method. |
| S3 | Registries shared | A layer registered by 1.1.0 shows up in the tooltip rendered by 1.2.0's patch. |
| S4 | Consumer `PatchAll()` ignores converted Libs patches | Patch owners on the tooltip method: only `drakemods.libs@<owner>`. |
| S5 | Shared config | One `com.drakemods.libs.cfg`, edits from either copy persist. |
| S6 | Jotunn `GUIManager.BlockInput` balanced with two copies' `DrakeGuiInput` | Open a panel from each mod, close both: input unblocked. If not, move the block count into the store. |
| S7 | Old standalone `DrakeModsLibs 1.0.6` present | Its patches are removed after the owner attaches; log names it. |

### Spike results (2026-11-24): all pass

Code: `Mod/Spikes/EmbeddedLibs/` (shared core in `Core/`, stub mods `SpikeA`/`SpikeB`, suite `EmbeddedLibs-Spike/E-01`, runner `run-spike.sh`). Profile: Gale `drakeSpike` (Jotunn, DrakesTestLab, old standalone DrakeModsLibs 1.0.6, Skip Intro, the two spikes). Two passes in one queue turn; BepInEx loaded the plugins as DrakeModsLibs 1.0.6 → SpikeA → SpikeB both times.

| # | Pass 1 (A 1.1.0, B 1.2.0) | Pass 2 (A 1.2.0, B 1.1.0) |
|---|---|---|
| S1 shared store | both copies: same object | same |
| S2 owner = newest | A owned, then **B took over** when it loaded; A unpatched itself | A owned; B stayed a guest |
| S2/S4 one Libs patch | `drakemods.libs@com.drakemods.spikeb` only | `drakemods.libs@com.drakemods.spikea` only |
| S3 shared registries | both see `A,B`; probe = `probe[A][B]` from either mod (each layer applied once) | same |
| S4 own `PatchAll()` | Libs patch not picked up; each mod's own patch still works (`A-own`, `B-own`) | same |
| S5 shared config | B read `hello-from-A`; one `ConfigFile` | same |
| S6 input block | blocked while one panel open, unblocked after both close | same |
| S7 old standalone Libs | its **41 patched methods removed** by the owner; log says it can be uninstalled | same |

Both load orders were covered: pass 1 exercised the hand-over, pass 2 the "newest already owns it" path.

**Performance** (3-layer name pipeline, 2M calls, Debug build, in game):

| Path | Pass 1 | Pass 2 |
|---|---|---|
| Today's shape: per-copy `List<IDisplayLayer>` | 122 ns | 152 ns |
| Shared store, cached typed snapshot (the design) | 17 ns | 18 ns |
| Shared store, walking the raw `List<object[]>` every call | 128 ns | 170 ns |

The snapshot is faster mainly because it's a plain array of delegates instead of a `List` enumerator with interface calls; Libs could do that today too. The point that matters: **sharing costs nothing measurable**. Even the worst-case raw walk is within ~5–12% of today, and the snapshot path is the one the real postfixes would use.

Not covered by the spike (still to do in the real migration): event relay, the item/piece tab hosts with real UI, `ModGuard`'s overlap report with an owner hand-over, ILRepack (the spike compiles the core source straight into each mod, which is the other way to consume the single source), hot-swap.

## 8. Suggested order

1. Spike (section 7) through the queue.
2. Libs: shared store; move registries into it behind the current API; `DrakeLibs.Attach` with ownership handover; replace assembly-wide `PatchAll`; convert the five attribute patch classes; shared config; remove `CustomizeLibsPlugin`.
3. Build: `EmbedDrakeModsLibs` switch, Pre-Release-Check and ServerSync-check updates.
4. Move one pair first (RenameIt + ItemShop share display layers), run their suites, then LockSmith, ReskinIt, AssetForge, ServerTeams. (ForgeBench is unfinished; skip it for now.)
5. Mark the `DrakeModsLibs` Thunderstore package deprecated once no Drake mod depends on it.

## Open questions

- **Third-party mods** compiled against the standalone `DrakeModsLibs.dll`: do any exist? If yes, they need the standalone package to keep existing; a final standalone version could be built as just another `Attach`-ing copy so it joins the same store.
- **Hot-swap:** a hot-reloaded mod that is the owner must `Unpatch` on unload and hand ownership to the next-newest candidate. Easiest: hot builds never claim ownership.
