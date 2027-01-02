using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using Astra.Sdk;
using UnityEngine;

namespace AstraValheim
{
    /// <summary>
    /// The creatures near your Viking that would fight it, as Astra Link tells her AI about them: how
    /// many, how far the nearest is, what it is (a name from <see cref="Kinds"/>, never the game's text)
    /// and how many stars it has. "Would fight" is the game's own word: a creature with a monster's AI
    /// (<c>MonsterAI</c>: a boar, a neck, a troll; a deer flees) that <c>BaseAI.IsEnemy</c> calls your
    /// Viking's enemy (a Dvergr only once angered). Read-only, by name (<see cref="Valheim"/>): nothing
    /// is targeted, damaged or changed.
    /// </summary>
    static class Enemies
    {
        /// <summary>How far around your Viking a creature counts as near, metres.</summary>
        public const float Reach = 30f;

        /// <summary>
        /// What the nearest one is: the token of its <c>m_name</c> after <c>$enemy_</c>, when it is one of
        /// these, else <c>other</c>. The schemas in <c>astra/</c> list the same names: a name added here is
        /// added there too.
        /// </summary>
        public static readonly string[] Kinds =
        {
            "neck", "greyling", "greydwarf", "greydwarfbrute", "greydwarfshaman", "troll", "skeleton",
            "skeletonpoison", "ghost", "draugr", "draugrelite", "blob", "blobelite", "leech", "wraith",
            "surtling", "abomination", "wolf", "fenring", "drake", "stonegolem", "ulv", "bat", "cultist",
            "goblin", "goblinbrute", "goblinshaman", "deathsquito", "blobtar", "serpent", "seeker",
            "seekerbrute", "tick", "gjall", "dvergr", "charred", "morgen", "fallenvalkyrie", "volture",
            "bonemaw", "asksvin", "boar", "lox", "eikthyr", "gdking", "bonemass", "dragon", "goblinking", "seekerqueen",
            "fader", "other",
        };

        /// <summary>The nearest one's faction (<c>Character.Faction</c>), as a name.</summary>
        public static readonly string[] Factions =
        {
            "forest_monsters", "undead", "demon", "mountain_monsters", "sea_monsters", "plains_monsters",
            "boss", "mistlands_monsters", "dverger", "deep_north", "animals", "other",
        };

        static readonly GameType CharacterType = GameType.Find("Character", Valheim.Code);
        static readonly MethodInfo GetAllCharacters = Valheim.Method(CharacterType, "GetAllCharacters", true);
        static readonly Member<string> NameMember = CharacterType.Member<string>("m_name");
        static readonly Member<object> FactionMember = CharacterType.Member<object>("m_faction");
        static readonly Method0<bool> IsPlayer = new Method0<bool>(CharacterType, "IsPlayer");
        static readonly Method0<bool> IsDead = new Method0<bool>(CharacterType, "IsDead");
        static readonly Method0<bool> IsTamed = new Method0<bool>(CharacterType, "IsTamed");
        static readonly Method0<bool> IsBoss = new Method0<bool>(CharacterType, "IsBoss");
        static readonly Method0<int> GetLevel = new Method0<int>(CharacterType, "GetLevel");
        static readonly GameType BaseAIType = GameType.Find("BaseAI", Valheim.Code);
        static readonly MethodInfo IsEnemy = CharacterType.ClrType == null ? null
            : Valheim.Method(BaseAIType, "IsEnemy", true, CharacterType.ClrType, CharacterType.ClrType);
        static readonly System.Type MonsterAI = GameType.Find("MonsterAI", Valheim.Code).ClrType;
        // For her fights (Fight): whom a creature is after, where it is, how wide.
        static readonly Method0<Component> TargetOf = new Method0<Component>(BaseAIType, "GetTargetCreature");
        static readonly Method0<Vector3> CentreM = new Method0<Vector3>(CharacterType, "GetCenterPoint");
        static readonly Method0<float> RadiusM = new Method0<float>(CharacterType, "GetRadius");

        // An explicit static constructor: these lookups run at first use, after Plugin.Awake has
        // loaded Valheim's assemblies, never earlier (no beforefieldinit).
        static Enemies() { }

        /// <summary>What is near your Viking now.</summary>
        public struct Near
        {
            public int Count;
            public float NearestMetres;
            public string Nearest;
            public int NearestStars;
            public string NearestFaction;
            public bool Boss;
            public Vector3 NearestPosition;
            /// <summary>A boss within <see cref="BossReach"/> (its fights are wider than <see cref="Reach"/>).</summary>
            public bool BossInSight;
        }

        /// <summary>How far a boss counts as part of your fight, metres.</summary>
        public const float BossReach = 100f;

        /// <summary>The creatures within <see cref="Reach"/> of <paramref name="around"/> that would fight
        /// <paramref name="viking"/>: alive, not tamed, not a Viking, with a monster's AI and the game's
        /// word that they are its enemy (without those lookups: a faction that fights Vikings).</summary>
        public static Near Around(Vector3 around, Component viking)
        {
            var near = new Near { NearestMetres = -1, Nearest = "other", NearestFaction = "other" };
            if (!(Valheim.Call<object>(GetAllCharacters, null, null) is IList all)) return near;
            float best = float.MaxValue;
            for (int i = 0; i < all.Count; i++)
            {
                if (!(all[i] is Component c) || c == null) continue;
                if (IsPlayer.Call(c) || IsDead.Call(c) || IsTamed.Call(c)) continue;
                object factionValue = FactionMember.Get(c);
                if (!Fights(c, viking, factionValue)) continue;
                string faction = FactionName(factionValue);
                float d = Vector3.Distance(c.transform.position, around);
                bool boss = d <= BossReach && IsBoss.Call(c);
                near.BossInSight |= boss;
                if (d > Reach) continue;
                near.Count++;
                near.Boss |= boss;
                if (d < best)
                {
                    best = d;
                    near.NearestMetres = d;
                    near.Nearest = Kind(NameMember.Get(c));
                    near.NearestStars = Mathf.Clamp(GetLevel.Call(c, 1) - 1, 0, 9);
                    near.NearestFaction = faction;
                    near.NearestPosition = c.transform.position;
                }
            }
            return near;
        }

        /// <summary>One creature she may fight for you.</summary>
        public struct Foe
        {
            public Component Body;
            public float Metres;
            /// <summary>It is after you (its monster's AI has you as its target).</summary>
            public bool OnYou;
        }

        /// <summary>
        /// The creatures within <paramref name="reach"/> of <paramref name="around"/> she may fight for
        /// <paramref name="viking"/>: by the game's own rule only, never a guess (alive, not tamed, not a
        /// Viking, a monster's AI, and <c>BaseAI.IsEnemy</c> says so: a deer, a tamed wolf, a Dvergr not yet
        /// angered are never fought). Empty in a build without those lookups.
        /// </summary>
        public static List<Foe> Foes(Vector3 around, Component viking, float reach)
        {
            var foes = new List<Foe>();
            if (IsEnemy == null || MonsterAI == null || viking == null) return foes;
            if (!(Valheim.Call<object>(GetAllCharacters, null, null) is IList all)) return foes;
            for (int i = 0; i < all.Count; i++)
            {
                if (!(all[i] is Component c) || c == null || !c.gameObject.activeInHierarchy) continue;
                float d = Vector3.Distance(c.transform.position, around);
                if (d > reach) continue;
                if (IsPlayer.Call(c) || IsDead.Call(c) || IsTamed.Call(c)) continue;
                var ai = c.GetComponent(MonsterAI);
                if (ai == null || !Valheim.Call(IsEnemy, null, false, c, viking)) continue;
                foes.Add(new Foe { Body = c, Metres = d, OnYou = ReferenceEquals(TargetOf.Call(ai), viking) });
            }
            return foes;
        }

        /// <summary>The creatures that would fight <paramref name="viking"/> (as <see cref="Around"/> counts them),
        /// for the foundation's rule of warning (<see cref="GameIntegration.UseMonsters"/>): it asks which of
        /// them she sees.</summary>
        public static void List(List<Monster> list, Component viking)
        {
            if (viking == null || !(Valheim.Call<object>(GetAllCharacters, null, null) is IList all)) return;
            for (int i = 0; i < all.Count; i++)
            {
                if (!(all[i] is Component c) || c == null || !c.gameObject.activeInHierarchy) continue;
                if (IsPlayer.Call(c) || IsDead.Call(c) || IsTamed.Call(c) || !Fights(c, viking, FactionMember.Get(c))) continue;
                list.Add(new Monster(c, Centre(c)));
            }
        }

        /// <summary>It is there and alive (false for one destroyed: Unity's null).</summary>
        public static bool Alive(Component c) => c != null && c.gameObject.activeInHierarchy && !IsDead.Call(c);

        /// <summary>It died (its own <c>m_isDead</c>, still readable once the game has destroyed it): not
        /// one that only left the world.</summary>
        public static bool Died(Component c) => !ReferenceEquals(c, null) && IsDead.Call(c);

        /// <summary>Where a blow at it lands (its body's centre).</summary>
        public static Vector3 Centre(Component c) => CentreM.Call(c, c.transform.position + Vector3.up);

        /// <summary>How wide it is, metres from its middle.</summary>
        public static float Radius(Component c) => Mathf.Clamp(RadiusM.Call(c, 0.5f), 0.2f, 6f);

        public static string KindOf(Component c) => Kind(NameMember.Get(c));
        public static int StarsOf(Component c) => Mathf.Clamp(GetLevel.Call(c, 1) - 1, 0, 9);
        public static bool BossOf(Component c) => IsBoss.Call(c);

        /// <summary>One of <see cref="Kinds"/> for the game's name <paramref name="name"/>
        /// (<c>$enemy_greydwarf</c>), else <c>other</c>.</summary>
        internal static string Kind(string name)
        {
            const string prefix = "$enemy_";
            if (string.IsNullOrEmpty(name) || !name.StartsWith(prefix, System.StringComparison.Ordinal)) return "other";
            string token = name.Substring(prefix.Length).ToLowerInvariant();
            foreach (var k in Kinds)
                if (k == token) return k;
            return "other";
        }

        /// <summary>Whether <paramref name="c"/> would fight <paramref name="viking"/>: the game's own
        /// <c>BaseAI.IsEnemy</c>, for a creature with a monster's AI (an animal that flees is no fight).</summary>
        static bool Fights(Component c, Component viking, object faction)
        {
            if (IsEnemy != null && MonsterAI != null && viking != null)
                return c.GetComponent(MonsterAI) != null && Valheim.Call(IsEnemy, null, false, c, viking);
            // A build without those: the factions that fight a Viking unprovoked.
            switch (faction?.ToString())
            {
                case null: case "Players": case "AnimalsVeg": case "PlayerSpawned": case "TrainingDummy": case "Dverger": return false;
                default: return true;
            }
        }

        /// <summary>One of <see cref="Factions"/>.</summary>
        static string FactionName(object faction)
        {
            switch (faction?.ToString())
            {
                case "ForestMonsters": return "forest_monsters";
                case "Undead": return "undead";
                case "Demon": return "demon";
                case "MountainMonsters": return "mountain_monsters";
                case "SeaMonsters": return "sea_monsters";
                case "PlainsMonsters": return "plains_monsters";
                case "Boss": return "boss";
                case "MistlandsMonsters": return "mistlands_monsters";
                case "Dverger": return "dverger";
                case "DeepNorth": return "deep_north";
                case "AnimalsVeg": return "animals";
                default: return "other";
            }
        }

        /// <summary>Make every lookup once, so a name this Valheim build lacks is reported.</summary>
        public static void Probe() => Around(Vector3.zero, null);
    }
}
