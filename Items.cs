// SPDX-License-Identifier: MIT
using System.Collections.Generic;
using System.Reflection;
using Astra.Sdk;
using BepInEx.Logging;
using UnityEngine;

namespace AstraValheim
{
    /// <summary>
    /// The items her AI may name (give, take, what is in her bag, what to gather): an id the model sees, and
    /// the prefab name Valheim's ObjectDB knows the item by. The ids are the <c>item</c> enum of the tools'
    /// schemas (<c>astra/tools/give.json</c>, <c>take.json</c>, <c>bag_contents.json</c>), and the ones she
    /// can gather (<see cref="Item.Gather"/>) the <c>resource</c> enum of <c>gather.json</c>, held equal by
    /// <c>tools/check-link.py</c>. A prefab Valheim does not have is said once at start
    /// (<see cref="Probe"/>), never guessed.
    /// </summary>
    static class Items
    {
        /// <summary>What an item is for her: something she gathers, a tool she works with, a weapon.</summary>
        public enum Kind { Material, Axe, Pickaxe, Weapon }

        public sealed class Item
        {
            public readonly string Id, Prefab;
            public readonly Kind Kind;
            /// <summary>Something in the world gives it, and she may be asked to gather it (<see cref="Work"/>:
            /// what actually gives it is read from the game's drop tables there and then).</summary>
            public readonly bool Gather;

            public Item(string id, string prefab, Kind kind, bool gather = false)
            {
                Id = id;
                Prefab = prefab;
                Kind = kind;
                Gather = gather;
            }
        }

        public static readonly Item[] All =
        {
            new Item("wood", "Wood", Kind.Material, gather: true),
            new Item("fine_wood", "FineWood", Kind.Material, gather: true),
            new Item("core_wood", "RoundLog", Kind.Material, gather: true),
            new Item("elder_bark", "ElderBark", Kind.Material, gather: true),
            new Item("stone", "Stone", Kind.Material, gather: true),
            new Item("flint", "Flint", Kind.Material, gather: true),
            new Item("resin", "Resin", Kind.Material, gather: true),
            new Item("coal", "Coal", Kind.Material),
            new Item("copper_ore", "CopperOre", Kind.Material, gather: true),
            new Item("tin_ore", "TinOre", Kind.Material, gather: true),
            new Item("iron_scrap", "IronScrap", Kind.Material, gather: true),
            new Item("silver_ore", "SilverOre", Kind.Material, gather: true),
            new Item("black_metal_scrap", "BlackMetalScrap", Kind.Material),
            new Item("copper", "Copper", Kind.Material),
            new Item("tin", "Tin", Kind.Material),
            new Item("bronze", "Bronze", Kind.Material),
            new Item("iron", "Iron", Kind.Material),
            new Item("silver", "Silver", Kind.Material),
            new Item("obsidian", "Obsidian", Kind.Material, gather: true),
            new Item("crystal", "Crystal", Kind.Material, gather: true),
            new Item("leather_scraps", "LeatherScraps", Kind.Material),
            new Item("deer_hide", "DeerHide", Kind.Material),
            new Item("troll_hide", "TrollHide", Kind.Material),
            new Item("feathers", "Feathers", Kind.Material),
            new Item("bone_fragments", "BoneFragments", Kind.Material),
            new Item("raspberries", "Raspberry", Kind.Material, gather: true),
            new Item("blueberries", "Blueberries", Kind.Material, gather: true),
            new Item("cloudberries", "Cloudberry", Kind.Material, gather: true),
            new Item("mushroom", "Mushroom", Kind.Material, gather: true),
            new Item("thistle", "Thistle", Kind.Material, gather: true),
            new Item("dandelion", "Dandelion", Kind.Material, gather: true),
            new Item("axe_stone", "AxeStone", Kind.Axe),
            new Item("axe_flint", "AxeFlint", Kind.Axe),
            new Item("axe_bronze", "AxeBronze", Kind.Axe),
            new Item("axe_iron", "AxeIron", Kind.Axe),
            new Item("axe_black_metal", "AxeBlackMetal", Kind.Axe),
            new Item("pickaxe_antler", "PickaxeAntler", Kind.Pickaxe),
            new Item("pickaxe_bronze", "PickaxeBronze", Kind.Pickaxe),
            new Item("pickaxe_iron", "PickaxeIron", Kind.Pickaxe),
            new Item("pickaxe_black_metal", "PickaxeBlackMetal", Kind.Pickaxe),
            new Item("club", "Club", Kind.Weapon),
            new Item("knife_flint", "KnifeFlint", Kind.Weapon),
            new Item("spear_flint", "SpearFlint", Kind.Weapon),
            new Item("sword_bronze", "SwordBronze", Kind.Weapon),
            new Item("mace_bronze", "MaceBronze", Kind.Weapon),
            new Item("sword_iron", "SwordIron", Kind.Weapon),
            new Item("mace_iron", "MaceIron", Kind.Weapon),
            new Item("sword_silver", "SwordSilver", Kind.Weapon),
        };

        static readonly Dictionary<string, Item> byId = new Dictionary<string, Item>();
        static readonly Dictionary<string, Item> byPrefab = new Dictionary<string, Item>();

        static Items()
        {
            foreach (var i in All)
            {
                byId[i.Id] = i;
                byPrefab[i.Prefab] = i;
            }
        }

        /// <summary>The item the model named, or null.</summary>
        public static Item ById(string id) => id != null && byId.TryGetValue(id, out var i) ? i : null;

        /// <summary>The item a Valheim prefab is, or null when it is none she may name.</summary>
        public static Item ByPrefab(string prefab) => prefab != null && byPrefab.TryGetValue(prefab, out var i) ? i : null;

        static readonly GameType ObjectDBT = GameType.Find("ObjectDB", Valheim.Code);
        static readonly MethodInfo GetItemPrefabM = Valheim.Method(ObjectDBT, "GetItemPrefab", false, typeof(string));

        /// <summary>Name, once, every item here this Valheim does not know (in a world: ObjectDB is loaded
        /// with it). Such an item is simply never found; this line is how anyone finds out.</summary>
        public static void Probe(ManualLogSource log)
        {
            var db = ObjectDBT.Static<object>("instance");
            if (db == null || GetItemPrefabM == null) return;
            var missing = new List<string>();
            foreach (var i in All)
                if (!(Valheim.Call<GameObject>(GetItemPrefabM, db, null, i.Prefab) is GameObject go) || go == null)
                    missing.Add(i.Id + " (" + i.Prefab + ")");
            if (missing.Count > 0)
                log.LogWarning("this Valheim build has no item for: " + string.Join(", ", missing));
        }
    }
}
