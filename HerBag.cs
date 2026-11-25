// SPDX-License-Identifier: MIT
using System;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using Astra.Sdk;
using UnityEngine;

namespace AstraValheim
{
    /// <summary>
    /// Her own bag: a Valheim <c>Inventory</c> (5 x 3), kept in YOUR character's own data
    /// (<c>Player.m_customData</c>, saved with your character, in whatever world you play). Nothing of it
    /// is written into the world, so it is no other player's business, and a vanilla client never sees
    /// it. What goes in and out of it changes your own inventory only, and only when her AI's
    /// <c>danger = "game"</c> tools are allowed (<see cref="ValheimLink"/>).
    /// <para>Valheim is reached by name at run time (<see cref="Valheim"/>): a member a patch renamed
    /// leaves the bag empty and closed, said once at start, never a crash.</para>
    /// </summary>
    sealed class HerBag
    {
        /// <summary>Where in your character's data the bag lives.</summary>
        public const string Key = "knlce.valheim.bag";
        public const int Width = 5, Height = 3;

        static readonly GameType InventoryT = GameType.Find("Inventory", Valheim.Code);
        static readonly GameType ZPackageT = GameType.Find("ZPackage", Valheim.Code);
        static readonly GameType ItemDataT = GameType.Find("ItemData", Valheim.Code);
        static readonly GameType HumanoidT = GameType.Find("Humanoid", Valheim.Code);
        static readonly GameType PlayerT = GameType.Find("Player", Valheim.Code);

        static readonly ConstructorInfo NewInventory = Ctor(InventoryT, typeof(string), typeof(Sprite), typeof(int), typeof(int));
        static readonly ConstructorInfo NewPackage = Ctor(ZPackageT);
        static readonly ConstructorInfo NewPackageFrom = Ctor(ZPackageT, typeof(string));
        static readonly MethodInfo SaveM = Valheim.Method(InventoryT, "Save", false, ZPackageT.ClrType ?? typeof(object));
        static readonly MethodInfo LoadM = Valheim.Method(InventoryT, "Load", false, ZPackageT.ClrType ?? typeof(object));
        static readonly MethodInfo AddItemM = Valheim.Method(InventoryT, "AddItem", false, ItemDataT.ClrType ?? typeof(object));
        static readonly MethodInfo CanAddItemM = Valheim.Method(InventoryT, "CanAddItem", false, ItemDataT.ClrType ?? typeof(object), typeof(int));
        static readonly MethodInfo RemoveItemM = Valheim.Method(InventoryT, "RemoveItem", false, ItemDataT.ClrType ?? typeof(object), typeof(int));
        static readonly Method0<IList> GetAllItemsM = new Method0<IList>(InventoryT, "GetAllItems");
        static readonly Method0<int> GetEmptySlotsM = new Method0<int>(InventoryT, "GetEmptySlots");
        static readonly Method0<string> GetBase64M = new Method0<string>(ZPackageT, "GetBase64");
        static readonly Method0<object> GetInventoryM = new Method0<object>(HumanoidT, "GetInventory");
        static readonly Method0<object> CloneM = new Method0<object>(ItemDataT, "Clone");
        static readonly Member<Dictionary<string, string>> CustomData = PlayerT.Member<Dictionary<string, string>>("m_customData");
        static readonly Member<GameObject> DropPrefab = ItemDataT.Member<GameObject>("m_dropPrefab");
        static readonly Member<int> Stack = ItemDataT.Member<int>("m_stack");
        static readonly Member<bool> Equipped = ItemDataT.Member<bool>("m_equipped");
        static readonly Member<object> Shared = ItemDataT.Member<object>("m_shared");
        static readonly FieldInfo StackField = ItemDataT.ClrType?.GetField("m_stack", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
        static readonly FieldInfo DurabilityField = Valheim.Field(ItemDataT, "m_durability");
        static readonly Type SharedT = Valheim.Nested(ItemDataT, "SharedData");
        static readonly FieldInfo UseDurability = Valheim.Field(SharedT, "m_useDurability");
        static readonly FieldInfo DurabilityDrain = Valheim.Field(SharedT, "m_useDurabilityDrain");
        static readonly FieldInfo MaxStack = Valheim.Field(SharedT, "m_maxStackSize");

        object inventory;
        Component owner;

        // An explicit static constructor: these lookups run at first use, after Plugin.Awake has loaded
        // Valheim's assemblies, never earlier (no beforefieldinit).
        static HerBag() { }

        /// <summary>The bag can be had at all in this Valheim (every member it needs was found).</summary>
        public static bool Works =>
            NewInventory != null && NewPackage != null && NewPackageFrom != null && SaveM != null && LoadM != null &&
            AddItemM != null && CanAddItemM != null && RemoveItemM != null && GetAllItemsM.Exists && GetBase64M.Exists &&
            GetInventoryM.Exists && CloneM.Exists && StackField != null;

        /// <summary>The bag of the Viking you play now, loaded from their data the first time (null when there
        /// is none: the menu, or a Valheim the bag cannot work in).</summary>
        object Open()
        {
            var player = ValheimPlayer.Local;
            if (player == null || !Works) return null;
            if (ReferenceEquals(player, owner) && inventory != null) return inventory;
            owner = player;
            inventory = null;
            try
            {
                var inv = NewInventory.Invoke(new object[] { "Astra", null, Width, Height });
                var data = CustomData.Get(player);
                if (data != null && data.TryGetValue(Key, out var saved) && !string.IsNullOrEmpty(saved))
                    LoadM.Invoke(inv, new[] { NewPackageFrom.Invoke(new object[] { saved }) });
                inventory = inv;
            }
            catch (Exception e)
            {
                PluginLog.Warn($"her bag could not be read: {e.GetBaseException().Message}");
                inventory = null;
            }
            return inventory;
        }

        /// <summary>Write the bag into your character's data (saved with it when Valheim saves).</summary>
        void Keep()
        {
            if (inventory == null || owner == null) return;
            try
            {
                var pkg = NewPackage.Invoke(Array.Empty<object>());
                SaveM.Invoke(inventory, new[] { pkg });
                var data = CustomData.Get(owner);
                if (data != null) data[Key] = GetBase64M.Call(pkg, "");
            }
            catch (Exception e)
            {
                PluginLog.Warn($"her bag could not be kept: {e.GetBaseException().Message}");
            }
        }

        /// <summary>The bag is open for the Viking you play now.</summary>
        public bool Ready => Open() != null;

        public int FreeSlots => Open() is object inv ? GetEmptySlotsM.Call(inv) : 0;

        /// <summary>How many of <paramref name="item"/> she carries.</summary>
        public int Count(Items.Item item) => Count(Open(), item);

        /// <summary>The best tier of a tool of <paramref name="kind"/> in her bag, -1 when she has none
        /// (a broken one is none: it waits for your workbench).</summary>
        /// <summary>The prefab <paramref name="item"/> (an <c>ItemDrop.ItemData</c>) is dropped as: what its look
        /// in her hand is copied from (<see cref="Hand"/>). Null for none.</summary>
        public static GameObject PrefabOf(object item) => item == null ? null : DropPrefab.Get(item);

        public int BestTier(Items.Kind kind, out object best)
        {
            best = null;
            int tier = -1;
            foreach (var it in ItemsIn(Open()))
            {
                var i = Items.ByPrefab(DropPrefab.Get(it)?.name);
                if (i == null || i.Kind != kind || Broken(it)) continue;
                int t = ToolTier(it);
                if (t > tier)
                {
                    tier = t;
                    best = it;
                }
            }
            return tier;
        }

        /// <summary>
        /// Move up to <paramref name="amount"/> of <paramref name="item"/> from her bag to your inventory.
        /// Returns how many moved: 0 when she has none (<paramref name="had"/> 0) or your inventory has no room.
        /// </summary>
        public int GiveToPlayer(Items.Item item, int amount, out int had)
        {
            var bag = Open();
            had = Count(bag, item);
            var yours = GetInventoryM.Call(ValheimPlayer.Local);
            if (bag == null || yours == null) return 0;
            int moved = Move(bag, yours, item, amount, skipEquipped: false);
            if (moved > 0) Keep();
            return moved;
        }

        /// <summary>
        /// Move up to <paramref name="amount"/> of <paramref name="item"/> from your inventory into her bag,
        /// never what you have equipped. Returns how many moved; <paramref name="had"/> is how many you had.
        /// </summary>
        public int TakeFromPlayer(Items.Item item, int amount, out int had)
        {
            var bag = Open();
            var yours = GetInventoryM.Call(ValheimPlayer.Local);
            had = Count(yours, item);
            if (bag == null || yours == null) return 0;
            int moved = Move(yours, bag, item, amount, skipEquipped: true);
            if (moved > 0) Keep();
            return moved;
        }

        /// <summary>Put a copy of an item lying in the world (its ItemData) into her bag, the whole stack or
        /// nothing; false when there is no room. The caller removes the drop from the world once it is in.</summary>
        public bool Put(object itemData)
        {
            var bag = Open();
            if (bag == null || itemData == null) return false;
            var copy = CloneM.Call(itemData);
            if (copy == null) return false;
            int n = Stack.Get(copy);
            if (!Valheim.Call(CanAddItemM, bag, false, copy, n)) return false;
            if (!Valheim.Call(AddItemM, bag, false, copy)) return false;
            Keep();
            return true;
        }

        static readonly Method0<object> DamageM = new Method0<object>(ItemDataT, "GetDamage");
        static readonly System.Type DamageTypesT = Valheim.Nested(GameType.Find("HitData", Valheim.Code), "DamageTypes");
        static readonly MethodInfo TotalDamageM = DamageTypesT?.GetMethod("GetTotalDamage", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic, null, Type.EmptyTypes, null);

        /// <summary>
        /// Her best weapon (by the damage it does: the game's <c>GetDamage().GetTotalDamage()</c>), or, with
        /// none, her best axe (an axe is a weapon in Valheim too). Null and 0 when she has neither (a broken
        /// one is none).
        /// </summary>
        public object BestWeapon(out float damage)
        {
            damage = 0;
            object best = null;
            foreach (var kind in new[] { Items.Kind.Weapon, Items.Kind.Axe })
            {
                foreach (var it in ItemsIn(Open()))
                {
                    var i = Items.ByPrefab(DropPrefab.Get(it)?.name);
                    if (i == null || i.Kind != kind || Broken(it)) continue;
                    float d = 0;
                    try
                    {
                        var dmg = DamageM.Call(it);
                        if (dmg != null && TotalDamageM != null) d = Convert.ToSingle(TotalDamageM.Invoke(dmg, null));
                    }
                    catch
                    {
                        d = 0;
                    }
                    if (best == null || d > damage)
                    {
                        best = it;
                        damage = d;
                    }
                }
                if (best != null) return best;
            }
            return null;
        }

        /// <summary>The tier of a tool or weapon of her bag (the game's <c>m_toolTier</c>).</summary>
        public static int TierOf(object item) => ToolTier(item);

        /// <summary>Whether the whole of an item lying in the world (its ItemData, its whole stack) fits.</summary>
        public bool CanPut(object itemData)
        {
            var bag = Open();
            return bag != null && itemData != null && Valheim.Call(CanAddItemM, bag, false, itemData, Stack.Get(itemData));
        }

        /// <summary>Whether one more <paramref name="item"/> fits: a free slot, or a stack of it with room.</summary>
        public bool HasRoomFor(Items.Item item)
        {
            var bag = Open();
            if (bag == null) return false;
            if (GetEmptySlotsM.Call(bag) > 0) return true;
            foreach (var it in ItemsIn(bag))
            {
                if (DropPrefab.Get(it)?.name != item.Prefab) continue;
                var shared = Shared.Get(it);
                int max = shared != null && MaxStack != null && MaxStack.GetValue(shared) is int m ? m : 1;
                if (Stack.Get(it) < max) return true;
            }
            return false;
        }

        /// <summary>How many items of one stack an ItemData is.</summary>
        public static int StackOf(object itemData) => Stack.Get(itemData);

        /// <summary>
        /// Wear <paramref name="tool"/> (in her bag) down as one swing of yours wears yours (its own
        /// <c>m_useDurabilityDrain</c>); false when it is broken now. A broken tool stays in her bag at no
        /// durability, as yours stays in your inventory: give it back and repair it at your workbench.
        /// </summary>
        public bool Wear(object tool)
        {
            if (Open() == null || tool == null || DurabilityField == null) return false;
            var shared = Shared.Get(tool);
            if (shared == null || !(UseDurability?.GetValue(shared) is bool uses) || !uses) return true;
            float drain = DurabilityDrain?.GetValue(shared) is float d ? d : 1f;
            float left = Mathf.Max(0, (float)DurabilityField.GetValue(tool) - drain);
            DurabilityField.SetValue(tool, left);
            Keep();
            return left > 0;
        }

        static bool Broken(object item)
        {
            var shared = Shared.Get(item);
            if (shared == null || DurabilityField == null || !(UseDurability?.GetValue(shared) is bool uses) || !uses) return false;
            return DurabilityField.GetValue(item) is float left && left <= 0;
        }

        // ---- inside --------------------------------------------------------------------------------

        static int Move(object from, object to, Items.Item item, int amount, bool skipEquipped)
        {
            int moved = 0;
            foreach (var it in new List<object>(ItemsIn(from)))
            {
                if (moved >= amount) break;
                if (DropPrefab.Get(it)?.name != item.Prefab) continue;
                if (skipEquipped && Equipped.Get(it)) continue;
                int stack = Stack.Get(it);
                int n = Math.Min(stack, amount - moved);
                if (n <= 0) continue;
                var part = CloneM.Call(it);
                if (part == null) break;
                StackField.SetValue(part, n);
                if (!Valheim.Call(CanAddItemM, to, false, part, n)) break;
                if (!Valheim.Call(AddItemM, to, false, part)) break;
                if (!Valheim.Call(RemoveItemM, from, false, it, n))
                {
                    // Taken out of nothing: undo, never duplicate an item.
                    Valheim.Call(RemoveItemM, to, false, part, n);
                    break;
                }
                moved += n;
            }
            return moved;
        }

        static IEnumerable<object> ItemsIn(object inventory)
        {
            if (inventory == null) yield break;
            var all = GetAllItemsM.Call(inventory);
            if (all == null) yield break;
            foreach (var it in all)
                if (it != null) yield return it;
        }

        static int Count(object inventory, Items.Item item)
        {
            int n = 0;
            foreach (var it in ItemsIn(inventory))
                if (DropPrefab.Get(it)?.name == item.Prefab) n += Stack.Get(it);
            return n;
        }

        static int ToolTier(object itemData)
        {
            var shared = Shared.Get(itemData);
            if (shared == null) return 0;
            var f = shared.GetType().GetField("m_toolTier", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
            try
            {
                return f == null ? 0 : Convert.ToInt32(f.GetValue(shared));
            }
            catch
            {
                return 0;
            }
        }

        static ConstructorInfo Ctor(GameType t, params Type[] args)
        {
            ConstructorInfo c = null;
            try
            {
                c = t.ClrType?.GetConstructor(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic, null, args, null);
            }
            catch
            {
                c = null;
            }
            if (c == null) Valheim.Missed("constructor " + (t.ClrType?.Name ?? "<missing type>") + "(" + args.Length + ")");
            return c;
        }
    }
}
