// SPDX-License-Identifier: MIT
using System;
using System.Collections.Generic;
using System.Reflection;
using Astra.Bridge;
using Astra.Sdk;
using UnityEngine;

namespace AstraValheim
{
    /// <summary>
    /// Her fights for you, only ever because you asked (<c>fight</c>): she attacks the creature that is
    /// after you, or the nearest one, or guards you (fights off whatever comes for you, until you tell her
    /// to stop). She fights with the best weapon in her own bag (an axe when she has no other), at a
    /// novice's strength and no faster than your swing, and her weapon wears as yours does. She is not a
    /// creature of the game: nothing can hit her, and nothing turns on her; what she strikes is struck by
    /// the game's own <c>Character.Damage</c>, with no striker (your statistics and skills count nothing of
    /// hers), and what it drops when it dies falls for you to pick up.
    /// <para>She fights only what the game itself calls your enemy (<see cref="Enemies.Foes"/>): never a
    /// deer, a tamed animal, a Dvergr not yet angered, or another player. It all ends at once, wherever she
    /// is, when the game or Astra says so (stop, her permission gone, another player, your death, leaving
    /// the world). Main thread only.</para>
    /// </summary>
    sealed class Fight
    {
        /// <summary>What she looks for an enemy within, around you, metres.</summary>
        public const float Reach = 30f;
        /// <summary>Guarding, she takes on what comes within this of you, metres, and lets go of one that
        /// runs farther than half as far again.</summary>
        const float GuardReach = 20f;
        /// <summary>She never chases farther from you than this, metres.</summary>
        const float Leash = 40f;
        /// <summary>One attack lasts at most this long, seconds (a creature she cannot reach).</summary>
        const float AttackFor = 120f;
        /// <summary>A swing every this many seconds; the blow lands this long into it.</summary>
        const float SwingEvery = 1.5f, BlowAt = 0.4f;
        /// <summary>Her strength: the share of her weapon's damage a blow does (a novice's).</summary>
        const float Skill = 0.5f;
        /// <summary>Her pace in a fight, metres a second (a run).</summary>
        const float Pace = 5f;
        /// <summary>Her reach with a weapon that does not say its own.</summary>
        const float DefaultReach = 1.8f;
        /// <summary>A creature that dies within this long of her blow is one she killed, seconds.</summary>
        const float KillWithin = 5f;
        /// <summary>Her blow reaches this far above or below her middle, metres.</summary>
        const float ReachUp = 2.5f;
        /// <summary>Without a path she goes straight at a creature only this close, metres.</summary>
        const float StraightAtMost = 4f;
        /// <summary>Guarding, she lets be a creature she has not struck this long after she went for it
        /// (across a river, up a ledge), for <see cref="IgnoreFor"/>; and any after this many paths to it failed.</summary>
        const float ReachWithin = 12f, IgnoreFor = 30f;
        const int PathTries = 8;

        public enum Mode { None, Attack, Guard }

        static readonly GameType CharacterT = GameType.Find("Character", Valheim.Code);
        static readonly GameType HitDataT = GameType.Find("HitData", Valheim.Code);
        static readonly MethodInfo DamageM = HitDataT.ClrType == null ? null : Valheim.Method(CharacterT, "Damage", false, HitDataT.ClrType);
        static readonly GameType ItemDataT = GameType.Find("ItemData", Valheim.Code);
        static readonly Method0<object> WeaponDamageM = new Method0<object>(ItemDataT, "GetDamage");
        static readonly Member<object> SharedM = ItemDataT.Member<object>("m_shared");
        static readonly Type SharedT = Valheim.Nested(ItemDataT, "SharedData");
        static readonly FieldInfo AttackForce = Valheim.Field(SharedT, "m_attackForce");
        static readonly FieldInfo SkillType = Valheim.Field(SharedT, "m_skillType");
        static readonly FieldInfo AttackOf = Valheim.Field(SharedT, "m_attack");
        static readonly FieldInfo AttackRange = Valheim.Field(GameType.Find("Attack", Valheim.Code), "m_attackRange");
        static readonly FieldInfo HitPush = Valheim.Field(HitDataT, "m_pushForce");
        static readonly FieldInfo HitSkill = Valheim.Field(HitDataT, "m_skill");
        static readonly FieldInfo HitBlockable = Valheim.Field(HitDataT, "m_blockable");
        static readonly FieldInfo HitDodgeable = Valheim.Field(HitDataT, "m_dodgeable");
        // Her fists: the game's own unarmed blow, the one your viking has (Humanoid.m_unarmedWeapon).
        static readonly FieldInfo UnarmedF = Valheim.Field(GameType.Find("Humanoid", Valheim.Code), "m_unarmedWeapon");
        static readonly FieldInfo DropDataF = Valheim.Field(GameType.Find("ItemDrop", Valheim.Code), "m_itemData");
        static readonly MethodInfo ModifyM = Sources.DamageTypesType?.GetMethod("Modify", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic, null, new[] { typeof(float) }, null);

        readonly HerBag bag;
        Mode mode = Mode.None;
        Component foe;
        readonly List<Vector3> path = new List<Vector3>();
        int corner;
        float since, nextSwing, blowAt = -1, pathAt, nextLook, lastBlow = -100, foeSince;
        int pathFails;
        /// <summary>Creatures she lets be while guarding (could not get at them), until when.</summary>
        readonly Dictionary<int, float> ignored = new Dictionary<int, float>();
        /// <summary>She stands this long in reach before her first blow at it, seconds: her measured speed
        /// (the foundation eases it) comes down from a run first, so her game pack does not take the blow
        /// for a step and cut it. When she came into reach (-1: she is not).</summary>
        const float Settle = 0.35f;
        float inReachSince = -1;
        /// <summary>Her weapon's reach, looked up when a fight begins and after each blow (not every frame).</summary>
        float reach = DefaultReach;

        public Fight(HerBag bag) => this.bag = bag;

        // An explicit static constructor: these lookups run at first use, after Plugin.Awake has loaded
        // Valheim's assemblies, never earlier (no beforefieldinit).
        static Fight() { }

        /// <summary>The fight ended (why, and how many she killed), on its own or by the game's rules:
        /// Astra hears it as <c>work_ended</c>. Never for one your own call ended (it answers there).</summary>
        public event Action<Work.End, int> Over;

        /// <summary>Every member her fights need was found in this Valheim.</summary>
        public static bool Works => DamageM != null && WeaponDamageM.Exists && ModifyM != null && Navigation.Works
                                    && UnarmedF != null && DropDataF != null;

        public bool Active => mode != Mode.None;
        public Mode Now => mode;
        /// <summary>What she is doing, as her AI is told (<c>fighting</c>, <c>guarding</c>, <c>idle</c>).</summary>
        public string Task => mode == Mode.Guard ? "guarding" : mode == Mode.Attack ? "fighting" : "idle";
        /// <summary>How many she has killed in this fight (or the last one).</summary>
        public int Kills { get; private set; }
        public Work.End Ended { get; private set; } = Work.End.none;

        // ---- starting and stopping ----------------------------------------------------------------------

        /// <summary>
        /// The creature she would attack for <paramref name="which"/> (<c>attacker</c>: the nearest one after
        /// you, else the nearest; <c>nearest</c>: the nearest), or the refusal: no weapon (no_tool), no
        /// enemy near you (unknown_target).
        /// </summary>
        public string CheckAttack(string which, Component viking, Vector3 you, out Enemies.Foe first)
        {
            first = default;
            if (!Works) return LinkRefusal.Failed;
            if (Weapon(out _) == null) return LinkRefusal.NoTool;
            var foes = Enemies.Foes(you, viking, Reach);
            bool after = which == "attacker";
            // "attacker" is the creature after you, and only that: a lox grazing nearby, or a boar you are
            // taming, is never "the one attacking you".
            if (foes.Count == 0 || after && !foes.Exists(e => e.OnYou)) return LinkRefusal.UnknownTarget;
            float best = float.MaxValue;
            foreach (var e in foes)
            {
                if (after && !e.OnYou) continue;
                if (e.Metres < best)
                {
                    best = e.Metres;
                    first = e;
                }
            }
            return null;
        }

        /// <summary>Whether she can guard you now: null, or the refusal (failed: this build has no fists for
        /// her, which it always has).</summary>
        public string CheckGuard()
        {
            if (!Works) return LinkRefusal.Failed;
            return Weapon(out _) == null ? LinkRefusal.NoTool : null;
        }

        /// <summary>Whether she fights bare-handed (no weapon and no axe in her bag), as of the fight's start
        /// and her last swing: the fact <c>unarmed</c> her game pack picks a punch and a stance by.</summary>
        public bool Unarmed { get; private set; }

        /// <summary>Whether she is in a fight with a creature right now (going for it or hitting it), not
        /// guarding with nobody coming: the fact <c>fighting</c>, her game pack's stance.</summary>
        public bool Engaged => mode != Mode.None && !ReferenceEquals(foe, null);

        /// <summary>The weapon in her hand while she fights or guards (<see cref="Hand"/>): the best of her bag
        /// (a weapon, else an axe); null bare-handed and out of a fight.</summary>
        public object InHand => mode != Mode.None ? bag.BestWeapon(out _) : null;

        /// <summary>
        /// What she hits with: the best of her bag (a weapon, else an axe), else her fists, as yours are
        /// when you hold nothing: the game's own unarmed blow (<c>m_unarmedWeapon</c> of your viking, which
        /// never wears). Null only if this Valheim build has no such thing.
        /// </summary>
        object Weapon(out bool bare)
        {
            var w = bag.BestWeapon(out _);
            bare = w == null;
            return w ?? Fists();
        }

        static object Fists()
        {
            var viking = ValheimPlayer.Local;
            if (ReferenceEquals(viking, null) || viking == null || UnarmedF == null || DropDataF == null) return null;
            try
            {
                var drop = UnarmedF.GetValue(viking) as UnityEngine.Object;
                return drop == null ? null : DropDataF.GetValue(drop);
            }
            catch
            {
                return null;
            }
        }

        public void Attack(Component target)
        {
            Begin(Mode.Attack);
            Take(target);
        }

        public void Guard() => Begin(Mode.Guard);

        void Begin(Mode m)
        {
            mode = m;
            foe = null;
            Kills = 0;
            Ended = Work.End.none;
            since = Time.time;
            nextSwing = 0;
            blowAt = -1;
            nextLook = 0;
            lastBlow = -100;
            pathFails = 0;
            ignored.Clear();
            path.Clear();
            reach = WeaponReach();
            Weapon(out bool bare);
            Unarmed = bare;
        }

        /// <summary>Go for <paramref name="c"/> now.</summary>
        void Take(Component c)
        {
            foe = c;
            foeSince = Time.time;
            inReachSince = -1;
            lastBlow = -100; // a kill is hers only after a blow at THIS one
            pathFails = 0;
            path.Clear();
            blowAt = -1;
        }

        void Release()
        {
            foe = null;
            pathFails = 0;
            path.Clear();
            blowAt = -1;
        }

        void Ignore(Component c)
        {
            if (!ReferenceEquals(c, null)) ignored[c.GetInstanceID()] = Time.time + IgnoreFor;
        }

        /// <summary>Stop fighting (and guarding), this frame, wherever she is: she follows as usual again.
        /// <paramref name="tell"/>: say so in <see cref="Over"/> (the game's reasons); not when your own call
        /// stopped it (stop_work, stop_guard, a new job, move), whose result says it.</summary>
        public void Stop(bool tell)
        {
            if (mode == Mode.None) return;
            End(Work.End.stopped, tell);
        }

        void End(Work.End why, bool tell = true)
        {
            Ended = why;
            if (tell) Over?.Invoke(why, Kills);
            mode = Mode.None;
            foe = null;
            path.Clear();
            blowAt = -1;
        }

        // ---- every frame --------------------------------------------------------------------------------

        /// <summary>
        /// One frame of her fight (<see cref="VikingBrain"/>, while <see cref="Active"/>): true when it moved
        /// her this frame; false when there is nothing to fight now (guarding, nobody after you), and the
        /// brain does its ordinary business.
        /// </summary>
        public bool Step(FrameContext f, PlayerInfo player)
        {
            float now = Time.time;
            if (!ValheimWorld.Alone || ValheimPlayer.Dead)
            {
                Stop(tell: true);
                return false;
            }
            var her = f.Her;
            // Dead, or gone from the world (it despawned, its area unloaded): let go of it at once. A
            // destroyed creature reads as null to Unity and any use of it throws, which would switch her
            // whole brain off: it is tested by reference, and never touched again.
            if (!ReferenceEquals(foe, null) && !Enemies.Alive(foe))
            {
                bool died = Enemies.Died(foe);
                if (died && now - lastBlow < KillWithin) Kills++;
                Release();
                if (mode == Mode.Attack)
                {
                    End(died ? Work.End.done : Work.End.nothing_left);
                    return false;
                }
            }
            // Aboard, or in the water: she rides or waits there (the brain's business), never fights.
            bool afloat = ValheimPlayer.Ship != null || ValheimPlayer.Swimming;
            if (mode == Mode.Attack)
            {
                if (afloat) End(Work.End.failed);
                else if (Flat(her.Position - player.Feet) > Leash) End(Work.End.too_far);
                else if (now - since > AttackFor) End(Work.End.failed);
                if (mode == Mode.None) return false;
            }
            else
            {
                if (afloat)
                {
                    Release();
                    return false;
                }
                if (foe != null && (Flat(foe.transform.position - player.Feet) > GuardReach * 1.5f ||
                                    Flat(her.Position - player.Feet) > Leash ||
                                    now - foeSince > ReachWithin && lastBlow < foeSince))
                {
                    // It ran off, she is too far from you, or she cannot get at it: back to you, and that
                    // one is let be for a while.
                    Ignore(foe);
                    Release();
                }
                if (now >= nextLook)
                {
                    nextLook = now + 0.5f;
                    var next = Nearest(Enemies.Foes(player.Feet, ValheimPlayer.Local, GuardReach), now);
                    // The nearest after you; another one only when it is clearly nearer to you.
                    if (next != null && (foe == null || !ReferenceEquals(next, foe) &&
                        Flat(next.transform.position - player.Feet) + 2f < Flat(foe.transform.position - player.Feet)))
                        Take(next);
                }
                if (foe == null) return false;
            }
            Engage(f);
            return mode != Mode.None;
        }

        void Engage(FrameContext f)
        {
            var her = f.Her;
            float now = Time.time;
            var feet = foe.transform.position;
            var at = Enemies.Centre(foe);
            float flat = Flat(feet - her.Position);
            // In reach: level with her (her weapon reaches about her own height up or down, never a drake
            // high in the air or a creature on a cliff above her) and near enough.
            if (flat <= reach + Enemies.Radius(foe) * 0.6f && Mathf.Abs(at.y - (her.Position.y + 1f)) <= ReachUp)
            {
                path.Clear();
                pathFails = 0;
                f.Hold(at);
                if (inReachSince < 0) inReachSince = now;
                if (blowAt >= 0 && now >= blowAt)
                {
                    blowAt = -1;
                    Blow(her.Position, at);
                    return;
                }
                if (blowAt >= 0 || now < nextSwing || now - inReachSince < Settle) return;
                nextSwing = now + SwingEvery;
                blowAt = now + BlowAt;
                Weapon(out bool bare);
                Unarmed = bare;
                f.Params.Set("unarmed", bare).Set("fighting", true); // with the token, never a frame late
                f.Cues.Trigger("strike");
                return;
            }
            blowAt = -1; // out of reach: that swing missed
            inReachSince = -1;
            if (now - pathAt > 0.4f)
            {
                pathAt = now;
                if (Navigation.Path(her.Position, feet, path))
                {
                    corner = 1;
                    pathFails = 0;
                }
                else
                {
                    path.Clear();
                    pathFails++;
                }
            }
            if (path.Count > 0 && corner < path.Count) Navigation.Walk(f, path, ref corner, Pace);
            // No way on the mesh: straight at it only from close by (a creature quicker than its path), never
            // across water or far (the mesh's walker never swims, and neither does she).
            else if (flat <= StraightAtMost) Navigation.Straight(f, feet, Pace);
            else f.Hold(at);
            if (pathFails >= PathTries)
            {
                if (mode == Mode.Attack) End(Work.End.failed);
                else
                {
                    Ignore(foe);
                    Release();
                }
            }
        }

        /// <summary>The blow of a swing: with her best weapon as it is now (you may have taken it back, or it
        /// broke), else with her fists.</summary>
        void Blow(Vector3 from, Vector3 at)
        {
            var weapon = Weapon(out bool bare);
            if (weapon == null)
            {
                End(Work.End.no_tool);
                return;
            }
            if (!Strike(foe, weapon, from, at))
            {
                End(Work.End.failed);
                return;
            }
            lastBlow = Time.time;
            if (!bare) bag.Wear(weapon); // a weapon that breaks leaves her her fists
            reach = WeaponReach();
        }

        /// <summary>The game's own blow at <paramref name="target"/>: her weapon's damage at her strength,
        /// its push, blockable and dodgeable as your melee blow is.</summary>
        static bool Strike(Component target, object weapon, Vector3 from, Vector3 at)
        {
            try
            {
                var damage = WeaponDamageM.Call(weapon);
                if (damage == null || ModifyM == null || DamageM == null) return false;
                ModifyM.Invoke(damage, new object[] { Skill }); // on the box itself
                var dir = at - from;
                dir.y = 0;
                var hit = Sources.NewHit(damage, weapon, HerBag.TierOf(weapon), at, dir.sqrMagnitude > 0.0001f ? dir.normalized : target.transform.forward, null);
                if (hit == null) return false;
                var shared = SharedM.Get(weapon);
                if (shared != null)
                {
                    if (AttackForce?.GetValue(shared) is float push) HitPush?.SetValue(hit, push * Skill);
                    if (SkillType != null && HitSkill != null) HitSkill.SetValue(hit, SkillType.GetValue(shared));
                }
                HitBlockable?.SetValue(hit, true);
                HitDodgeable?.SetValue(hit, true);
                DamageM.Invoke(target, new[] { hit });
                return true;
            }
            catch
            {
                return false;
            }
        }

        /// <summary>How far her weapon reaches (its attack's own range), metres.</summary>
        float WeaponReach()
        {
            var weapon = Weapon(out _);
            var shared = weapon == null ? null : SharedM.Get(weapon);
            var attack = shared == null ? null : AttackOf?.GetValue(shared);
            float r = attack != null && AttackRange?.GetValue(attack) is float range ? range : DefaultReach;
            return Mathf.Clamp(r, 1f, 3.5f);
        }

        /// <summary>The nearest creature after you that she does not let be.</summary>
        Component Nearest(List<Enemies.Foe> foes, float now)
        {
            Component best = null;
            float bestD = float.MaxValue;
            foreach (var e in foes)
            {
                if (!e.OnYou) continue;
                if (ignored.TryGetValue(e.Body.GetInstanceID(), out var until) && until > now) continue;
                if (e.Metres < bestD)
                {
                    bestD = e.Metres;
                    best = e.Body;
                }
            }
            return best;
        }

        static float Flat(Vector3 v) => new Vector3(v.x, 0, v.z).magnitude;

        /// <summary>Make every lookup once, so a name this Valheim build lacks is reported.</summary>
        public static void Probe() => _ = Works;
    }
}
