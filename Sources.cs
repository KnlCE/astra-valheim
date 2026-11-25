// SPDX-License-Identifier: MIT
using System;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using Astra.Sdk;
using UnityEngine;

namespace AstraValheim
{
    /// <summary>One thing in the world she can get a resource out of: a tree, a log, a small tree or stump, a rock, a
    /// deposit, something to pick up off the ground, or an item lying there.</summary>
    sealed class Source
    {
        /// <summary>The game's own component (<c>TreeBase</c>, <c>TreeLog</c>, <c>Destructible</c>,
        /// <c>MineRock</c>, <c>MineRock5</c>, <c>Pickable</c>, <c>ItemDrop</c>).</summary>
        public readonly Component Body;
        public readonly Sources.What Is;
        /// <summary>The tool it takes (<see cref="Items.Kind.Axe"/> or <see cref="Items.Kind.Pickaxe"/>),
        /// null for her hands.</summary>
        public readonly Items.Kind? Tool;
        /// <summary>The lowest tier of that tool it gives in to (the game's <c>m_minToolTier</c>).</summary>
        public readonly int MinTier;

        public Source(Component body, Sources.What what, Items.Kind? tool, int minTier)
        {
            Body = body;
            Is = what;
            Tool = tool;
            MinTier = minTier;
        }

        /// <summary>It is gone: felled, broken, picked, or no longer loaded.</summary>
        public bool Gone => Sources.Gone(this);

        /// <summary>The word her AI is told (the gather result's <c>source</c>).</summary>
        public string Word => Sources.Words[(int)Is];

        public int Id => Body != null ? Body.GetInstanceID() : 0;

        /// <summary>Its colliders, looked up once (<see cref="Sources.NearestPoint"/>): a deposit's broken
        /// parts are skipped where they are used, as the game turns them off.</summary>
        internal Collider[] Colliders;
    }

    /// <summary>
    /// Valheim's resources as she finds and works them, by name at run time (<see cref="Valheim"/>):
    /// <list type="bullet">
    /// <item>what a thing gives is read from the game's own drop tables (a tree's log, the log's wood, a
    /// rock's stone, a deposit's ore), never a list kept here: a tree a patch adds works too;</item>
    /// <item>she works it the way your swing does: the game's own <c>Damage(HitData)</c> with her tool's
    /// chop or pickaxe damage and tier, so a tool too weak for it does nothing, as yours would;</item>
    /// <item>what drops she puts in her bag (<see cref="HerBag"/>) and removes from the ground, as your
    /// pick-up does.</item>
    /// </list>
    /// This is the one place her work changes the world, and only where the game lets YOUR game change
    /// it: in a world you host alone (<see cref="ValheimWorld.Alone"/>, checked before every call). No
    /// object of her own is ever added to the world. A building piece is never a source.
    /// </summary>
    static class Sources
    {
        public enum What { Tree, Log, SmallTree, Rock, Deposit, Pickable, Drop }

        /// <summary>The words for <see cref="What"/>, in order (the schema's <c>source</c> enum).</summary>
        public static readonly string[] Words = { "tree", "log", "small_tree", "rock", "deposit", "pickable", "drop" };

        static readonly GameType TreeBaseT = GameType.Find("TreeBase", Valheim.Code);
        static readonly GameType TreeLogT = GameType.Find("TreeLog", Valheim.Code);
        static readonly GameType DestructibleT = GameType.Find("Destructible", Valheim.Code);
        static readonly GameType MineRockT = GameType.Find("MineRock", Valheim.Code);
        static readonly GameType MineRock5T = GameType.Find("MineRock5", Valheim.Code);
        static readonly GameType PickableT = GameType.Find("Pickable", Valheim.Code);
        static readonly GameType DropOnDestroyedT = GameType.Find("DropOnDestroyed", Valheim.Code);
        static readonly GameType DropTableT = GameType.Find("DropTable", Valheim.Code);
        static readonly GameType ItemDropT = GameType.Find("ItemDrop", Valheim.Code);
        static readonly GameType ItemDataT = GameType.Find("ItemData", Valheim.Code);
        static readonly GameType ZNetViewT = GameType.Find("ZNetView", Valheim.Code);
        static readonly GameType ZNetSceneT = GameType.Find("ZNetScene", Valheim.Code);
        static readonly GameType HitDataT = GameType.Find("HitData", Valheim.Code);
        static readonly GameType PieceT = GameType.Find("Piece", Valheim.Code);
        static readonly GameType CharacterT = GameType.Find("Character", Valheim.Code);
        static readonly Type DropDataT = Valheim.Nested(DropTableT, "DropData");
        static readonly Type DamageTypesT = Valheim.Nested(HitDataT, "DamageTypes");
        static readonly Type DamageModifiersT = Valheim.Nested(HitDataT, "DamageModifiers");

        // What each source gives, and what it takes.
        static readonly FieldInfo TreeDrops = Valheim.Field(TreeBaseT, "m_dropWhenDestroyed");
        static readonly FieldInfo TreeLogPrefab = Valheim.Field(TreeBaseT, "m_logPrefab");
        static readonly FieldInfo TreeMods = Valheim.Field(TreeBaseT, "m_damageModifiers");
        static readonly FieldInfo TreeTier = Valheim.Field(TreeBaseT, "m_minToolTier");
        static readonly FieldInfo LogDrops = Valheim.Field(TreeLogT, "m_dropWhenDestroyed");
        static readonly FieldInfo LogSubLog = Valheim.Field(TreeLogT, "m_subLogPrefab");
        static readonly FieldInfo LogMods = Valheim.Field(TreeLogT, "m_damages");
        static readonly FieldInfo LogTier = Valheim.Field(TreeLogT, "m_minToolTier");
        static readonly FieldInfo DestrSpawn = Valheim.Field(DestructibleT, "m_spawnWhenDestroyed");
        static readonly FieldInfo DestrMods = Valheim.Field(DestructibleT, "m_damages");
        static readonly FieldInfo DestrTier = Valheim.Field(DestructibleT, "m_minToolTier");
        static readonly FieldInfo DestrType = Valheim.Field(DestructibleT, "m_destructibleType");
        static readonly FieldInfo DestrDestroyed = Valheim.Field(DestructibleT, "m_destroyed");
        static readonly FieldInfo DodDrops = Valheim.Field(DropOnDestroyedT, "m_dropWhenDestroyed");
        static readonly FieldInfo MineDrops = Valheim.Field(MineRockT, "m_dropItems");
        static readonly FieldInfo MineMods = Valheim.Field(MineRockT, "m_damageModifiers");
        static readonly FieldInfo MineTier = Valheim.Field(MineRockT, "m_minToolTier");
        static readonly FieldInfo MineAreaRoot = Valheim.Field(MineRockT, "m_areaRoot");
        static readonly FieldInfo Mine5Drops = Valheim.Field(MineRock5T, "m_dropItems");
        static readonly FieldInfo Mine5Mods = Valheim.Field(MineRock5T, "m_damageModifiers");
        static readonly FieldInfo Mine5Tier = Valheim.Field(MineRock5T, "m_minToolTier");
        static readonly FieldInfo PickItem = Valheim.Field(PickableT, "m_itemPrefab");
        static readonly FieldInfo PickExtra = Valheim.Field(PickableT, "m_extraDrops");
        static readonly FieldInfo PickAggravate = Valheim.Field(PickableT, "m_aggravateRange");
        static readonly Method0<bool> CanBePickedM = new Method0<bool>(PickableT, "CanBePicked");
        static readonly FieldInfo TableDrops = Valheim.Field(DropTableT, "m_drops");
        static readonly FieldInfo DataItem = Valheim.Field(DropDataT, "m_item");
        static readonly FieldInfo ModChop = Valheim.Field(DamageModifiersT, "m_chop");
        static readonly FieldInfo ModPickaxe = Valheim.Field(DamageModifiersT, "m_pickaxe");

        // Working one: the hit, as your swing makes it.
        static readonly FieldInfo HitDamage = Valheim.Field(HitDataT, "m_damage");
        static readonly FieldInfo HitToolTier = Valheim.Field(HitDataT, "m_toolTier");
        static readonly FieldInfo HitPoint = Valheim.Field(HitDataT, "m_point");
        static readonly FieldInfo HitDir = Valheim.Field(HitDataT, "m_dir");
        static readonly FieldInfo HitCollider = Valheim.Field(HitDataT, "m_hitCollider");
        static readonly FieldInfo HitWorldLevel = Valheim.Field(HitDataT, "m_itemWorldLevel");
        static readonly MethodInfo SetAttackerM = CharacterT.ClrType == null ? null : Valheim.Method(HitDataT, "SetAttacker", false, CharacterT.ClrType);
        static readonly FieldInfo DmgChop = Valheim.Field(DamageTypesT, "m_chop");
        static readonly FieldInfo DmgPickaxe = Valheim.Field(DamageTypesT, "m_pickaxe");
        static readonly Method0<object> ToolDamageM = new Method0<object>(ItemDataT, "GetDamage");
        static readonly FieldInfo ItemWorldLevel = Valheim.Field(ItemDataT.ClrType, "m_worldLevel");
        static readonly MethodInfo TreeDamageM = Damage(TreeBaseT);
        static readonly MethodInfo LogDamageM = Damage(TreeLogT);
        static readonly MethodInfo DestrDamageM = Damage(DestructibleT);
        static readonly MethodInfo MineDamageM = Damage(MineRockT);
        static readonly MethodInfo Mine5DamageM = Damage(MineRock5T);
        static readonly MethodInfo InvokeRpcM = Valheim.Method(ZNetViewT, "InvokeRPC", false, typeof(string), typeof(object[]));
        static readonly Method0<bool> NetValidM = new Method0<bool>(ZNetViewT, "IsValid");
        static readonly FieldInfo AllPieces = PieceT.ClrType?.GetField("s_allPieces", BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic);
        static readonly Method0<bool> IsPieceM = new Method0<bool>(ItemDropT, "IsPiece");
        /// <summary><c>Piece.IsPlacedByPlayer</c>: built by a player (its creator is not 0). The world's own
        /// pieces (a boss's altar, the stones where you first woke) are pieces too.</summary>
        static readonly Method0<bool> PlacedByPlayerM = new Method0<bool>(PieceT, "IsPlacedByPlayer");

        // Items on the ground.
        static readonly FieldInfo DropItemData = Valheim.Field(ItemDropT, "m_itemData");
        static readonly FieldInfo DropAutoPickup = Valheim.Field(ItemDropT, "m_autoPickup");
        static readonly MethodInfo CanPickupM = Valheim.Method(ItemDropT, "CanPickup", false, typeof(bool));
        static readonly MethodInfo RequestOwnM = Valheim.Method(ItemDropT, "RequestOwn", false);
        static readonly MethodInfo LoadM = Valheim.Method(ItemDropT, "Load", false);
        static readonly MethodInfo NetDestroyM = Valheim.Method(ZNetSceneT, "Destroy", false, typeof(GameObject));

        /// <summary>What each prefab gives, by its name: read from its drop tables once.</summary>
        static readonly Dictionary<string, HashSet<string>> yields = new Dictionary<string, HashSet<string>>();

        // An explicit static constructor: these lookups run at first use, after Plugin.Awake has loaded
        // Valheim's assemblies, never earlier (no beforefieldinit).
        static Sources() { }

        /// <summary>Every member her work needs was found in this Valheim.</summary>
        public static bool Works =>
            TreeBaseT.Exists && TreeLogT.Exists && DestructibleT.Exists && PickableT.Exists && ItemDropT.Exists &&
            TableDrops != null && DataItem != null && HitDamage != null && HitToolTier != null && DmgChop != null &&
            DmgPickaxe != null && ToolDamageM.Exists && TreeDamageM != null && LogDamageM != null && DestrDamageM != null &&
            InvokeRpcM != null && NetValidM.Exists && DropItemData != null && CanPickupM != null && NetDestroyM != null &&
            AllPieces != null;

        // ---- finding ------------------------------------------------------------------------------------

        static readonly GameType[] Kinds = { TreeBaseT, TreeLogT, DestructibleT, MineRockT, MineRock5T, PickableT };

        /// <summary>
        /// Every source of <paramref name="what"/> within <paramref name="radius"/> of <paramref name="centre"/>
        /// that is there now (not a building piece, not someone's stall, not already broken or picked),
        /// whatever its tool. <paramref name="skip"/> holds the ones she gave up on.
        /// </summary>
        public static List<Source> Around(Vector3 centre, float radius, Items.Item what, HashSet<int> skip)
        {
            var found = new List<Source>();
            float r2 = radius * radius;
            foreach (var kind in Kinds)
            {
                if (kind.ClrType == null) continue;
                UnityEngine.Object[] all;
                try
                {
                    all = UnityEngine.Object.FindObjectsByType(kind.ClrType, FindObjectsSortMode.None);
                }
                catch
                {
                    continue;
                }
                foreach (var o in all)
                {
                    if (!(o is Component c) || c == null) continue;
                    if ((c.transform.position - centre).sqrMagnitude > r2) continue;
                    if (skip.Contains(c.GetInstanceID())) continue;
                    // What THIS part gives, not the whole object: a raspberry bush is a Pickable (its
                    // berries) and a Destructible (wood, were it cut), and she works it as the part she
                    // found; asked for wood, she picked its berries.
                    if (!YieldsOf(c.gameObject, kind, 0).Contains(what.Prefab)) continue;
                    var s = Describe(c);
                    if (s != null) found.Add(s);
                }
            }
            return found;
        }

        /// <summary>The items of <paramref name="what"/> lying within <paramref name="radius"/> of
        /// <paramref name="centre"/> that anyone may pick up (never one you dropped yourself).</summary>
        public static List<Source> DropsAround(Vector3 centre, float radius, Items.Item what, HashSet<int> skip)
        {
            var found = new List<Source>();
            if (!(ItemDropT.Static<object>("s_instances") is IList all)) return found;
            float r2 = radius * radius;
            foreach (var o in all)
            {
                if (!(o is Component c) || c == null || !c.gameObject.activeInHierarchy) continue;
                if ((c.transform.position - centre).sqrMagnitude > r2) continue;
                if (skip.Contains(c.GetInstanceID())) continue;
                if (PrefabName(c.gameObject) != what.Prefab) continue;
                if (DropAutoPickup != null && !(DropAutoPickup.GetValue(c) is bool auto && auto)) continue; // you dropped it
                if (IsPieceM.Call(c)) continue; // set out as a piece (a feast)
                if (!NetValid(c)) continue;
                found.Add(new Source(c, What.Drop, null, 0));
            }
            return found;
        }

        static Source Describe(Component c)
        {
            if (!c.gameObject.activeInHierarchy || !NetValid(c)) return null;
            if (PieceT.ClrType != null && c.GetComponentInParent(PieceT.ClrType) != null) return null; // something built
            var t = c.GetType();
            if (Is(t, TreeBaseT)) return Worked(c, What.Tree, TreeMods, TreeTier, preferPickaxe: false);
            if (Is(t, TreeLogT)) return Worked(c, What.Log, LogMods, LogTier, preferPickaxe: false);
            if (Is(t, DestructibleT))
            {
                if (DestrDestroyed?.GetValue(c) is bool destroyed && destroyed) return null;
                // A bush that bears berries is picked, never cut: cut, it would bear none again.
                if (Get(c.gameObject, PickableT) != null) return null;
                int type = ToInt(DestrType?.GetValue(c));
                bool tree = type == 2; // DestructibleType.Tree: a small tree, or a stump
                if (type != 1 && !tree) return null; // only rocks, small trees and stumps: never a creature's (Character) one
                return Worked(c, tree ? What.SmallTree : What.Rock, DestrMods, DestrTier, preferPickaxe: !tree);
            }
            if (Is(t, MineRockT))
            {
                // A small deposit's hit throws in the game without a striker, losing its ore: only with one.
                if (SetAttackerM == null || MineDamageM == null || ValheimPlayer.Local == null) return null;
                return Worked(c, What.Deposit, MineMods, MineTier, preferPickaxe: true);
            }
            if (Is(t, MineRock5T)) return Worked(c, What.Deposit, Mine5Mods, Mine5Tier, preferPickaxe: true);
            if (Is(t, PickableT))
            {
                if (!CanBePickedM.Call(c)) return null;
                // A Dvergr's stall and the like: picking there is theft, and they fight for it.
                if (PickAggravate?.GetValue(c) is float aggravate && aggravate > 0) return null;
                return new Source(c, What.Pickable, null, 0);
            }
            return null;
        }

        /// <summary>A source a tool works: the axe where chopping hurts it, else the pickaxe where that does
        /// (a rock first tries the pickaxe), else none (null: it gives in to neither).</summary>
        static Source Worked(Component c, What what, FieldInfo mods, FieldInfo tier, bool preferPickaxe)
        {
            var m = mods?.GetValue(c);
            bool chop = Hurts(m, ModChop), pick = Hurts(m, ModPickaxe);
            Items.Kind? tool = preferPickaxe ? (pick ? Items.Kind.Pickaxe : chop ? Items.Kind.Axe : (Items.Kind?)null)
                : (chop ? Items.Kind.Axe : pick ? Items.Kind.Pickaxe : (Items.Kind?)null);
            if (tool == null) return null;
            return new Source(c, what, tool, ToInt(tier?.GetValue(c)));
        }

        /// <summary>Whether this kind of damage hurts it (DamageModifier: Immune = 3, Ignore = 4).</summary>
        static bool Hurts(object modifiers, FieldInfo kind)
        {
            if (modifiers == null || kind == null) return false;
            int m = ToInt(kind.GetValue(modifiers));
            return m != 3 && m != 4;
        }

        /// <summary>What a prefab (or an object of it) gives, from its drop tables and what it turns into
        /// (a tree into its log, a log into its halves, a rock into its broken rock). <paramref name="part"/>:
        /// only what that part of it gives (the one she would work), or null for all of it (what an
        /// object it turns into gives, once worked).</summary>
        static HashSet<string> YieldsOf(GameObject go, GameType? part, int depth)
        {
            string key = PrefabName(go) + "|" + (part.HasValue ? part.Value.ClrType?.Name ?? "?" : "*");
            if (yields.TryGetValue(key, out var y)) return y;
            y = new HashSet<string>();
            yields[key] = y; // before the parts: a prefab that names itself ends here
            bool Reads(GameType t) => !part.HasValue || part.Value.ClrType == t.ClrType;
            try
            {
                Component c;
                if (Reads(TreeBaseT) && (c = Get(go, TreeBaseT)) != null)
                {
                    AddTable(y, TreeDrops?.GetValue(c));
                    AddFrom(y, TreeLogPrefab?.GetValue(c) as GameObject, depth);
                }
                if (Reads(TreeLogT) && (c = Get(go, TreeLogT)) != null)
                {
                    AddTable(y, LogDrops?.GetValue(c));
                    AddFrom(y, LogSubLog?.GetValue(c) as GameObject, depth);
                }
                if (Reads(DestructibleT) && (c = Get(go, DestructibleT)) != null)
                {
                    var dropper = Get(go, DropOnDestroyedT);
                    if (dropper != null) AddTable(y, DodDrops?.GetValue(dropper));
                    AddFrom(y, DestrSpawn?.GetValue(c) as GameObject, depth);
                }
                if (Reads(MineRockT) && (c = Get(go, MineRockT)) != null) AddTable(y, MineDrops?.GetValue(c));
                if (Reads(MineRock5T) && (c = Get(go, MineRock5T)) != null) AddTable(y, Mine5Drops?.GetValue(c));
                if (Reads(PickableT) && (c = Get(go, PickableT)) != null)
                {
                    if (PickItem?.GetValue(c) is GameObject item && item != null) y.Add(PrefabName(item));
                    AddTable(y, PickExtra?.GetValue(c));
                }
            }
            catch
            {
                // A prefab this build reads differently gives nothing she knows of: never a crash.
            }
            return y;
        }

        static void AddFrom(HashSet<string> y, GameObject prefab, int depth)
        {
            if (prefab == null || depth >= 4) return;
            y.UnionWith(YieldsOf(prefab, null, depth + 1));
        }

        static void AddTable(HashSet<string> y, object table)
        {
            if (table == null || !(TableDrops?.GetValue(table) is IList drops)) return;
            foreach (var d in drops)
                if (d != null && DataItem?.GetValue(d) is GameObject item && item != null) y.Add(PrefabName(item));
        }

        // ---- working ------------------------------------------------------------------------------------

        /// <summary>How high above her feet her blow reaches, metres. A tree's crown spreads metres past its
        /// trunk: right under it she is level with nothing she could strike.</summary>
        const float StrikeUp = 2f;

        /// <summary>Where on <paramref name="s"/> she would strike from <paramref name="from"/> (her feet): the
        /// nearest point, seen from her chest, of its nearest working collider within her reach upward (a
        /// deposit's part not yet broken: the game hides a broken one, and a small deposit's parts are under
        /// its <c>m_areaRoot</c>), and that collider. A collider only above her reach (a crown) counts only
        /// when nothing else of it is there.</summary>
        public static Vector3 NearestPoint(Source s, Vector3 from, out Collider collider)
        {
            collider = null;
            if (s.Body == null) return from;
            var chest = from + Vector3.up;
            // A tree is struck on its trunk: of its colliders that come down within her reach, the thinnest.
            // A small tree's crown hangs as low as her body and spreads past its trunk; nearest to her, it
            // would have her chop at the leaves from a step away.
            if ((s.Is == What.Tree || s.Is == What.SmallTree) && Trunk(s, from) is Collider trunk)
            {
                collider = trunk;
                return trunk.ClosestPoint(chest);
            }
            Vector3 best = s.Body.transform.position, above = best;
            Collider aboveCollider = null;
            float bestD = float.MaxValue, aboveD = float.MaxValue;
            foreach (var c in CollidersOf(s))
            {
                if (c == null || !c.enabled || c.isTrigger || !c.gameObject.activeInHierarchy) continue;
                // Exact on a box, a sphere, a capsule or a convex mesh. On any other mesh (an old log lying
                // across the ground, a big tree made of one mesh) the box around it is no answer: its corner
                // can be metres from the wood. There, the surface met on her way to it (SurfaceToward).
                var p = c is BoxCollider || c is SphereCollider || c is CapsuleCollider || (c is MeshCollider mc && mc.convex)
                    ? c.ClosestPoint(chest) : SurfaceToward(c, chest, s.Body.transform.position);
                float d = (p - chest).sqrMagnitude;
                if (p.y > from.y + StrikeUp)
                {
                    if (d < aboveD)
                    {
                        aboveD = d;
                        above = p;
                        aboveCollider = c;
                    }
                    continue;
                }
                if (d < bestD)
                {
                    bestD = d;
                    best = p;
                    collider = c;
                }
            }
            if (collider == null && aboveCollider != null)
            {
                collider = aboveCollider;
                return above;
            }
            return best;
        }

        /// <summary>How far from her a felled tree's trunk is chopped before anything nearer, metres (it
        /// falls this far, <see cref="TreeFall"/>).</summary>
        public const float FelledLogReach = TreeFall;

        /// <summary>A tree's trunk: of its box, sphere, capsule or convex colliders that come down to her reach
        /// (<paramref name="from"/>, her feet, plus <see cref="StrikeUp"/>), the thinnest across of those
        /// standing on the tree's own axis (its root), else the thinnest of all; null when it has none (then
        /// the nearest point of any collider is struck).</summary>
        static Collider Trunk(Source s, Vector3 from)
        {
            var root = s.Body.transform.position;
            Collider onAxis = null, any = null;
            float axisAcross = float.MaxValue, anyAcross = float.MaxValue;
            foreach (var c in CollidersOf(s))
            {
                if (c == null || !c.enabled || c.isTrigger || !c.gameObject.activeInHierarchy) continue;
                bool exact = c is BoxCollider || c is SphereCollider || c is CapsuleCollider || (c is MeshCollider mc && mc.convex);
                var b = c.bounds;
                if (!exact || b.min.y > from.y + StrikeUp) continue;
                float wide = Mathf.Max(b.size.x, b.size.z);
                if (wide < anyAcross)
                {
                    anyAcross = wide;
                    any = c;
                }
                bool axis = root.x >= b.min.x && root.x <= b.max.x && root.z >= b.min.z && root.z <= b.max.z;
                if (axis && wide < axisAcross)
                {
                    axisAcross = wide;
                    onAxis = c;
                }
            }
            var trunk = onAxis ?? any;
            SayTreeOnce(s, trunk);
            return trunk;
        }

        static readonly HashSet<string> saidTrees = new HashSet<string>();

        /// <summary>What a kind of tree is made of, said once in the game's log: its colliders, and which one
        /// she strikes as its trunk. A tree's colliders are the game's data, and a surprise there (a branch
        /// taken for the trunk) is found only this way.</summary>
        static void SayTreeOnce(Source s, Collider trunk)
        {
            var name = PrefabName(s.Body.gameObject);
            if (saidTrees.Count > 64 || !saidTrees.Add(name)) return;
            var root = s.Body.transform.position;
            var parts = new List<string>();
            foreach (var c in CollidersOf(s))
            {
                if (c == null || parts.Count >= 8) continue;
                var b = c.bounds;
                var off = b.center - root;
                parts.Add($"{c.GetType().Name}{(c == trunk ? "*" : "")} {Mathf.Max(b.size.x, b.size.z):0.0}x{b.size.y:0.0} m at ({off.x:0.0},{off.y:0.0},{off.z:0.0}){(c.isTrigger ? " trigger" : "")}{(c.enabled && c.gameObject.activeInHierarchy ? "" : " off")}");
            }
            PluginLog.Info($"{name}: {string.Join("; ", parts)} (* = struck as the trunk)");
        }

        /// <summary>The point of <paramref name="c"/>'s own surface met on the way from <paramref name="origin"/>
        /// (her chest): first level, toward <paramref name="root"/>'s axis (a big tree is one mesh, its
        /// middle high in its crown: a way there meets leaves over her head; level, it meets the trunk);
        /// then toward the mesh's middle (a log lying low); else the box around it.</summary>
        static Vector3 SurfaceToward(Collider c, Vector3 origin, Vector3 root)
        {
            var level = new Vector3(root.x - origin.x, 0f, root.z - origin.z);
            float across = level.magnitude;
            if (across > 0.01f && c.Raycast(new Ray(origin, level / across), out var levelHit, across))
                return levelHit.point;
            var toward = c.bounds.center - origin;
            float length = toward.magnitude;
            if (length > 0.01f && c.Raycast(new Ray(origin, toward / length), out var hit, length))
                return hit.point;
            return c.bounds.ClosestPoint(origin);
        }

        /// <summary>How far a felled tree reaches, metres (its trunk falls and its log rolls).</summary>
        const float TreeFall = 24f;

        static Collider[] CollidersOf(Source s)
        {
            if (s.Colliders != null) return s.Colliders;
            var root = s.Body.transform;
            if (Is(s.Body.GetType(), MineRockT) && MineAreaRoot?.GetValue(s.Body) is GameObject areas && areas != null)
                root = areas.transform;
            return s.Colliders = root.GetComponentsInChildren<Collider>(true);
        }

        /// <summary>
        /// Whether working <paramref name="s"/> could hurt something built: a tree falls and its log rolls
        /// (and both break what they hit), a rock or a deposit may hold up what stands on it. Any building
        /// piece within its reach (yours, or a ruin's): she leaves it standing. Stumps, plants and items lying
        /// about hurt nothing.
        /// </summary>
        public static bool NearBuildings(Source s)
        {
            float reach;
            switch (s.Is)
            {
                case What.Tree: reach = TreeFall; break;
                case What.Log: reach = 14f; break;
                case What.Rock:
                case What.Deposit: reach = Extent(s) + 4f; break;
                default: return false;
            }
            if (!(AllPieces?.GetValue(null) is IList all)) return true; // cannot tell: never risk it
            var at = s.Body.transform.position;
            float r2 = reach * reach;
            foreach (var o in all)
            {
                if (!(o is Component piece) || piece == null || (piece.transform.position - at).sqrMagnitude >= r2) continue;
                // Only what a player built: the world's own pieces (an altar, the first stones) are no reason
                // to leave a tree standing. Unable to tell (this Valheim lacks the method): every piece counts.
                if (PlacedByPlayerM.Exists && !PlacedByPlayerM.Call(piece, true)) continue;
                return true;
            }
            return false;
        }

        /// <summary>How far a thing reaches from its centre, metres (its colliders' boxes).</summary>
        static float Extent(Source s)
        {
            float e = 0;
            var at = s.Body.transform.position;
            foreach (var c in CollidersOf(s))
            {
                if (c == null || !c.enabled || c.isTrigger) continue;
                var b = c.bounds;
                e = Mathf.Max(e, (b.center - at).magnitude + b.extents.magnitude);
            }
            return e;
        }

        /// <summary>
        /// One swing at <paramref name="s"/> with <paramref name="tool"/> (an ItemData of her bag, of tier
        /// <paramref name="tier"/>): the game's own hit, with the tool's chop or pickaxe damage times
        /// <paramref name="share"/> (her skill). False when it could not be made (this Valheim reads
        /// differently): she gives up on it.
        /// </summary>
        /// <para>A tree falls the way the blow that fells it pushes: with you within its reach
        /// (<paramref name="you"/>), every blow at it pushes away from you, never toward you.</para>
        public static bool Strike(Source s, object tool, int tier, Vector3 from, Vector3 you, float share)
        {
            if (s.Gone || s.Tool == null || HitDataT.ClrType == null || DamageTypesT == null) return false;
            var damage = DamageOf(s);
            if (damage == null) return false;
            try
            {
                var toolDamage = ToolDamageM.Call(tool);
                if (toolDamage == null) return false;
                bool axe = s.Tool == Items.Kind.Axe;
                float amount = ToFloat((axe ? DmgChop : DmgPickaxe).GetValue(toolDamage)) * share;
                if (amount <= 0) return false;
                object dmg = Activator.CreateInstance(DamageTypesT);
                (axe ? DmgChop : DmgPickaxe).SetValue(dmg, amount);
                var point = NearestPoint(s, from, out var collider);
                // A deposit is struck on one of its parts, or not at all (the game ignores the blow).
                if (collider == null && s.Is == What.Deposit) return false;
                var dir = point - from;
                var away = s.Body.transform.position - you;
                away.y = 0;
                if (s.Is == What.Tree && away.sqrMagnitude < TreeFall * TreeFall && away.sqrMagnitude > 0.01f) dir = away;
                dir.y = 0;
                var hit = NewHit(dmg, tool, tier, point, dir.sqrMagnitude > 0.0001f ? dir.normalized : s.Body.transform.forward, collider);
                if (hit == null) return false;
                // A small deposit (MineRock: silver, obsidian…) names its striker in its effects and
                // throws without one: it is struck in your name, as nothing else is. Everything else
                // has no striker at all (your statistics do not count her work).
                if (Is(s.Body.GetType(), MineRockT))
                {
                    if (SetAttackerM == null || ValheimPlayer.Local == null) return false;
                    SetAttackerM.Invoke(hit, new object[] { ValheimPlayer.Local });
                }
                damage.Invoke(s.Body, new[] { hit });
                return true;
            }
            catch
            {
                return false;
            }
        }

        /// <summary>The type of a blow's damage (<c>HitData+DamageTypes</c>, a struct): her fights build one too.</summary>
        internal static Type DamageTypesType => DamageTypesT;

        /// <summary>
        /// A blow as your swing makes it (a <c>HitData</c>): <paramref name="damage"/> (a boxed
        /// <c>DamageTypes</c>), with <paramref name="tool"/>'s tier and world level, at
        /// <paramref name="point"/> going <paramref name="dir"/>, on <paramref name="collider"/> (or none).
        /// No striker: the game counts nothing of hers as yours. Null when it cannot be made here.
        /// </summary>
        internal static object NewHit(object damage, object tool, int tier, Vector3 point, Vector3 dir, Collider collider)
        {
            if (HitDataT.ClrType == null || HitDamage == null || HitToolTier == null || damage == null) return null;
            object hit = Activator.CreateInstance(HitDataT.ClrType);
            HitDamage.SetValue(hit, damage);
            HitToolTier.SetValue(hit, (short)Mathf.Clamp(tier, 0, short.MaxValue));
            HitPoint?.SetValue(hit, point);
            HitDir?.SetValue(hit, dir);
            HitCollider?.SetValue(hit, collider);
            if (ItemWorldLevel != null && HitWorldLevel != null && tool != null)
                HitWorldLevel.SetValue(hit, (byte)Mathf.Clamp(ToInt(ItemWorldLevel.GetValue(tool)), 0, 255));
            return hit;
        }

        /// <summary>Pick <paramref name="s"/> (a <c>Pickable</c>) as your hands would: what it gives falls
        /// beside it, for her to pick up.</summary>
        public static bool Pick(Source s)
        {
            if (s.Gone || s.Is != What.Pickable) return false;
            var nview = NetView(s.Body);
            if (nview == null || InvokeRpcM == null) return false;
            try
            {
                InvokeRpcM.Invoke(nview, new object[] { "RPC_Pick", new object[] { 0 } });
                return true;
            }
            catch
            {
                return false;
            }
        }

        public enum Took { Done, Wait, BagFull, Gone }

        /// <summary>
        /// Pick up <paramref name="drop"/> into her bag and off the ground (your pick-up, into her bag);
        /// <paramref name="stack"/> is how many it was. Never both in her bag and on the ground: it leaves the
        /// world first, once the bag is known to hold the whole of it, and only then goes in.
        /// </summary>
        public static Took TakeDrop(Source drop, HerBag bag, out int stack)
        {
            stack = 0;
            if (drop.Gone) return Took.Gone;
            var c = drop.Body;
            object data;
            try
            {
                if (!Valheim.Call(CanPickupM, c, false, true))
                {
                    RequestOwnM?.Invoke(c, null); // the game hands it over in a moment (it is yours in a world you host)
                    return Took.Wait;
                }
                LoadM?.Invoke(c, null);
                data = DropItemData.GetValue(c);
                if (data == null) return Took.Gone;
                if (!bag.CanPut(data)) return Took.BagFull;
                var scene = ZNetSceneT.Static<object>("instance");
                if (scene == null) return Took.Gone;
                NetDestroyM.Invoke(scene, new object[] { c.gameObject });
            }
            catch
            {
                return Took.Gone; // still on the ground, nothing in her bag
            }
            stack = HerBag.StackOf(data);
            if (!bag.Put(data)) PluginLog.Warn("an item she picked up did not go into her bag");
            return Took.Done;
        }

        // ---- inside -------------------------------------------------------------------------------------

        public static bool Gone(Source s)
        {
            var c = s.Body;
            if (c == null || !c.gameObject.activeInHierarchy || !NetValid(c)) return true;
            if (s.Is == What.Pickable) return !CanBePickedM.Call(c);
            if (s.Is == What.SmallTree || s.Is == What.Rock) return DestrDestroyed?.GetValue(c) is bool d && d;
            return false;
        }

        static MethodInfo DamageOf(Source s)
        {
            var t = s.Body.GetType();
            if (Is(t, TreeBaseT)) return TreeDamageM;
            if (Is(t, TreeLogT)) return LogDamageM;
            if (Is(t, DestructibleT)) return DestrDamageM;
            if (Is(t, MineRockT)) return MineDamageM;
            if (Is(t, MineRock5T)) return Mine5DamageM;
            return null;
        }

        static object NetView(Component c) => ZNetViewT.ClrType == null ? null : c.GetComponent(ZNetViewT.ClrType);

        static bool NetValid(Component c)
        {
            var nview = NetView(c);
            return nview != null && (nview as UnityEngine.Object) != null && NetValidM.Call(nview);
        }

        static Component Get(GameObject go, GameType t) => t.ClrType == null ? null : go.GetComponent(t.ClrType);

        static bool Is(Type t, GameType g) => g.ClrType != null && g.ClrType.IsAssignableFrom(t);

        /// <summary>The prefab's name of an object in the world (Valheim's own rule: up to the first
        /// parenthesis, "Wood(Clone)" is "Wood").</summary>
        public static string PrefabName(GameObject go)
        {
            if (go == null) return "";
            string n = go.name;
            int cut = n.IndexOf('(');
            return (cut > 0 ? n.Substring(0, cut) : n).Trim();
        }

        static MethodInfo Damage(GameType t) => HitDataT.ClrType == null ? null : Valheim.Method(t, "Damage", false, HitDataT.ClrType);

        static int ToInt(object v)
        {
            try
            {
                return v == null ? 0 : Convert.ToInt32(v);
            }
            catch
            {
                return 0;
            }
        }

        static float ToFloat(object v)
        {
            try
            {
                return v == null ? 0 : Convert.ToSingle(v);
            }
            catch
            {
                return 0;
            }
        }

        /// <summary>Make every lookup once, so a name this Valheim build lacks is reported.</summary>
        public static void Probe() => _ = Works;
    }
}
