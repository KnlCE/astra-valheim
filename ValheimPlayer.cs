using Astra.Sdk;
using UnityEngine;

namespace AstraValheim
{
    /// <summary>
    /// YOUR Viking (<c>Player.m_localPlayer</c>), never another player's: in co-op every Viking is a
    /// <c>Player</c>, and she accompanies only the one this game runs for. Read-only, by name
    /// (<see cref="Valheim"/>).
    /// </summary>
    static class ValheimPlayer
    {
        /// <summary>The top of the head above <c>GetHeadPoint()</c> (the head bone), as a fraction
        /// of the head's height over the feet: only when the body's height is not known.</summary>
        const float HeadTop = 0.08f;

        static readonly GameType PlayerType = GameType.Find("Player", Valheim.Code);
        static readonly GameType ShipType = GameType.Find("Ship", Valheim.Code);
        static readonly GameType SaddleType = GameType.Find("Sadle", Valheim.Code); // sic: the game's spelling
        static readonly GameType CharacterType = GameType.Find("Character", Valheim.Code);

        static readonly Member<GameObject> Hovering = PlayerType.Member<GameObject>("m_hovering");
        static readonly Member<Transform> AttachPoint = PlayerType.Member<Transform>("m_attachPoint");

        static readonly Method0<bool> IsOnGround = new Method0<bool>(PlayerType, "IsOnGround");
        static readonly Method0<bool> IsDeadM = new Method0<bool>(PlayerType, "IsDead");
        static readonly Method0<bool> IsCrouching = new Method0<bool>(PlayerType, "IsCrouching");
        static readonly Method0<bool> IsSittingM = new Method0<bool>(PlayerType, "IsSitting");
        static readonly Method0<bool> IsAttached = new Method0<bool>(PlayerType, "IsAttached");
        static readonly Method0<bool> IsAttachedToShip = new Method0<bool>(PlayerType, "IsAttachedToShip");
        static readonly Method0<bool> InBed = new Method0<bool>(PlayerType, "InBed");
        static readonly Method0<bool> IsSleeping = new Method0<bool>(PlayerType, "IsSleeping");
        static readonly Method0<bool> IsSwimmingM = new Method0<bool>(PlayerType, "IsSwimming");
        static readonly Method0<bool> InInterior = new Method0<bool>(PlayerType, "InInterior");
        static readonly Method0<bool> InShelter = new Method0<bool>(PlayerType, "InShelter");
        static readonly Method0<bool> IsTargeted = new Method0<bool>(PlayerType, "IsTargeted");
        static readonly Method0<bool> IsEncumbered = new Method0<bool>(PlayerType, "IsEncumbered");
        static readonly Method0<bool> TakeInput = new Method0<bool>(PlayerType, "TakeInput");
        static readonly Method0<float> GetHeight = new Method0<float>(PlayerType, "GetHeight");
        static readonly Method0<bool> InIntro = new Method0<bool>(PlayerType, "InIntro");
        static readonly Method0<bool> IsTeleporting = new Method0<bool>(PlayerType, "IsTeleporting");
        static readonly Method0<Vector3> GetHeadPoint = new Method0<Vector3>(PlayerType, "GetHeadPoint");
        static readonly Method0<object> GetStandingOnShip = new Method0<object>(PlayerType, "GetStandingOnShip");
        // What Astra Link tells her AI (ValheimLink): read-only like everything here.
        static readonly Method0<float> GetHealthM = new Method0<float>(PlayerType, "GetHealth");
        static readonly Method0<float> GetMaxHealthM = new Method0<float>(PlayerType, "GetMaxHealth");
        static readonly Method0<float> GetStaminaPercentageM = new Method0<float>(PlayerType, "GetStaminaPercentage");
        static readonly Method0<object> GetFoodsM = new Method0<object>(PlayerType, "GetFoods");
        static readonly Method0<object> GetSEManM = new Method0<object>(PlayerType, "GetSEMan");
        static readonly Method0<object> GetCurrentBiomeM = new Method0<object>(PlayerType, "GetCurrentBiome");
        static readonly Member<float> MaxAirAltitude = CharacterType.Member<float>("m_maxAirAltitude");
        static readonly Method0<bool> InCutsceneM = new Method0<bool>(PlayerType, "InCutscene");

        static readonly GameType SEManType = GameType.Find("SEMan", Valheim.Code);
        static readonly Member<System.Collections.Generic.HashSet<int>> StatusEffects =
            SEManType.Member<System.Collections.Generic.HashSet<int>>("m_statusEffectsHashSet");

        // An explicit static constructor: these lookups run at first use, after Plugin.Awake has
        // loaded Valheim's assemblies, never earlier (no beforefieldinit).
        static ValheimPlayer() { }

        /// <summary>Your Viking, or null: the main menu, a loading screen, the moments after death.</summary>
        public static Component Local => PlayerType.Static<object>("m_localPlayer") as Component;

        /// <summary>Your Viking as the SDK's player, or null when there is none, it is dead, it is
        /// still in the Valkyrie's arms (a first spawn) or between two portals: she then stays where
        /// she is, rather than chasing a player high in the air.</summary>
        public static PlayerInfo? Locate()
        {
            var p = Local;
            if (p == null || IsDeadM.Call(p) || InIntro.Call(p) || IsTeleporting.Call(p)) return null;
            var t = p.transform;
            var feet = t.position; // a Viking's pivot is at the feet
            bool swimming = IsSwimmingM.Call(p);
            bool grounded = IsOnGround.Call(p, true) && !swimming;
            bool standing = grounded && !IsCrouching.Call(p) && !IsSittingM.Call(p) && !IsAttached.Call(p) && !InBed.Call(p);
            float height = 0;
            if (standing)
            {
                // The body's own height (its capsule), which no pose or emote changes; the head bone
                // over the feet only when that is missing.
                float body = GetHeight.Call(p);
                if (body > 0.5f && body < 5f) height = body;
                else if (GetHeadPoint.Exists)
                {
                    float head = GetHeadPoint.Call(p).y - feet.y;
                    if (head > 0.5f && head < 5f) height = head * (1 + HeadTop);
                }
            }
            var forward = t.forward;
            forward.y = 0;
            return new PlayerInfo
            {
                Feet = feet,
                Forward = forward,
                Root = p.gameObject,
                Grounded = grounded,
                Height = height,
            };
        }

        /// <summary>Your Viking's health as a share of its maximum, 0..1 (0 when there is none).</summary>
        public static float HealthShare
        {
            get
            {
                var p = Local;
                float max = GetMaxHealthM.Call(p);
                return max > 0 ? Mathf.Clamp01(GetHealthM.Call(p) / max) : 0;
            }
        }

        /// <summary>Your Viking's health and its maximum, in the game's points (0 when there is none).</summary>
        public static float Health => GetHealthM.Call(Local);
        public static float MaxHealth => GetMaxHealthM.Call(Local);

        /// <summary>Stamina as a share of its maximum, 0..1.</summary>
        public static float StaminaShare => Mathf.Clamp01(GetStaminaPercentageM.Call(Local));

        /// <summary>How many of the three food slots are eaten.</summary>
        public static int Foods => GetFoodsM.Call(Local) is System.Collections.ICollection foods ? Mathf.Clamp(foods.Count, 0, 3) : 0;

        /// <summary>Valheim's biome under your Viking (<c>Heightmap.Biome</c>, a flag), 0 when unknown.</summary>
        public static int Biome
        {
            get
            {
                try { return GetCurrentBiomeM.Call(Local) is object b ? System.Convert.ToInt32(b) : 0; }
                catch { return 0; }
            }
        }

        /// <summary>The highest your Viking has been since it last stood on something (the game's own
        /// measure of a fall), NaN when unknown.</summary>
        public static float HighestInAir => MaxAirAltitude.Get(Local, float.NaN);

        /// <summary>Whether your Viking carries the status effect whose name hash <c>SEMan</c> keeps in
        /// the static <paramref name="hashField"/> (<c>s_statusEffectRested</c>…).</summary>
        static bool Has(string hashField)
        {
            var seman = GetSEManM.Call(Local);
            if (seman == null) return false;
            var set = StatusEffects.Get(seman);
            return set != null && set.Contains(SEManType.Static<int>(hashField));
        }

        /// <summary>Standing on something (not jumping, falling or swimming).</summary>
        public static bool OnGround
        {
            get
            {
                var p = Local;
                return p != null && IsOnGround.Call(p, true) && !IsSwimmingM.Call(p);
            }
        }

        /// <summary>A fall from at least this high hurts in Valheim (<c>Character.c_MinFallHeight</c>), metres.</summary>
        public static float MinFallHeight
        {
            get
            {
                float h = CharacterType.Static<float>("c_MinFallHeight");
                return h > 0.5f && h < 50f ? h : 4f;
            }
        }

        /// <summary>In the Valkyrie's arms, between two portals, or in a cutscene: not playing just now.</summary>
        public static bool Away
        {
            get
            {
                var p = Local;
                return p != null && (InIntro.Call(p) || IsTeleporting.Call(p) || InCutsceneM.Call(p));
            }
        }

        public static bool Rested => Has("s_statusEffectRested");
        public static bool Wet => Has("s_statusEffectWet");
        public static bool Cold => Has("s_statusEffectCold");
        public static bool Freezing => Has("s_statusEffectFreezing");

        public static bool Dead
        {
            get
            {
                var p = Local;
                return p != null && IsDeadM.Call(p);
            }
        }

        public static bool Swimming => IsSwimmingM.Call(Local);
        public static bool Sitting => IsSittingM.Call(Local);
        public static bool Sleeping
        {
            get
            {
                var p = Local;
                return InBed.Call(p) || IsSleeping.Call(p);
            }
        }

        /// <summary>Sitting (a chair, a bench, the sit emote) or in bed: she stays by you. A saddle is
        /// not rest: a mount moves.</summary>
        public static bool Resting => (Sitting || Sleeping) && !Riding;

        /// <summary>In a saddle (a lox, an asksvin…): held by a creature, not by a chair.</summary>
        public static bool Riding
        {
            get
            {
                var p = Local;
                if (p == null || !IsAttached.Call(p)) return false;
                var point = AttachPoint.Get(p);
                if (point == null) return false;
                if (SaddleType.ClrType != null && point.GetComponentInParent(SaddleType.ClrType) != null) return true;
                if (CharacterType.ClrType == null) return false;
                var holder = point.GetComponentInParent(CharacterType.ClrType);
                return holder != null && holder.gameObject != p.gameObject;
            }
        }

        /// <summary>Held by anything: a chair, a bed, a ship's helm or seat, a saddle.</summary>
        public static bool Attached => IsAttached.Call(Local);

        public static bool InDungeon => InInterior.Call(Local);
        public static bool Sheltered => InShelter.Call(Local);
        /// <summary>An enemy has targeted you within the last second (the game's own measure).</summary>
        public static bool Threatened => IsTargeted.Call(Local);
        public static bool Encumbered => IsEncumbered.Call(Local);

        /// <summary>Whether the game takes your input now: false in the inventory, a menu, the chat,
        /// the console, a text field.</summary>
        public static bool TakesInput => TakeInput.Call(Local);

        /// <summary>What you are looking at that the game's own Use would act on (a door, a chest, a
        /// bed), or null.</summary>
        public static GameObject Hovered => Hovering.Get(Local);

        /// <summary>
        /// The ship you are aboard — standing on its deck, or held by it (the helm, a seat on it) —
        /// or null.
        /// </summary>
        public static Transform Ship
        {
            get
            {
                var p = Local;
                if (p == null) return null;
                if (GetStandingOnShip.Call(p) is Component deck && deck != null) return deck.transform;
                if (!IsAttachedToShip.Call(p) || ShipType.ClrType == null) return null;
                var point = AttachPoint.Get(p);
                if (point == null) return null;
                var held = point.GetComponentInParent(ShipType.ClrType);
                return held != null ? held.transform : null;
            }
        }
    }
}
