using System.Collections.Generic;
using Astra.Bridge;
using Astra.Sdk;
using BepInEx.Logging;
using UnityEngine;

namespace AstraValheim
{
    /// <summary>
    /// Valheim through Astra Link (AstraPlugins <c>spec/games/link-v1.md</c>): what her AI may do here,
    /// and what it is told. The table that declares all of it is <c>[integration.link]</c> in
    /// <c>astra-gi.toml</c>, with its schemas in <c>astra/</c>; this class answers it.
    /// <para><b>Off unless Astra turns it on.</b> The foundation connects only when Astra started Valheim
    /// with a link file for this integration, and Astra grants only what you switched on for the game.
    /// Without it nothing here runs (<see cref="GameLink"/>).</para>
    /// <para><b>What changes your game, only when you ask, and only alone.</b> Most of her tools move or
    /// turn HER, show a bubble over her on your screen, mark YOUR map for this session only, or read the
    /// game. The <c>danger = "game"</c> ones (<c>give</c>, <c>take</c>, <c>gather</c>, <c>fight</c>) change
    /// your own game: your inventory, her bag, the trees and rocks she works, the creatures she fights. Astra offers them only in a turn YOU
    /// started, with "She may act in the game" on (link-v1.md §5, "Actions in the game"), and this game
    /// refuses them anywhere but a world you host alone (<see cref="Game"/>). No object of hers is ever
    /// added to the world. Everything told to the AI is facts — names from the schemas' enums, numbers,
    /// booleans — never text from the game or from another player.</para>
    /// </summary>
    sealed class ValheimLink
    {
        /// <summary>A hit that takes at least this share of your health is an event.</summary>
        const float HurtShare = 0.15f;
        /// <summary>Between two <c>player_hurt</c> events at least this long, seconds.</summary>
        const float HurtEvery = 5f;
        /// <summary>The context is looked at this often, and sent only when it changed, seconds.</summary>
        const float ContextEvery = 1f;
        /// <summary>The bosses are looked for this often, seconds.</summary>
        const float BossesEvery = 2f;
        /// <summary>A boss down is YOUR goal only if one was in sight of you this recently, seconds: in
        /// co-op the world's key is set when anyone, anywhere, defeats it.</summary>
        const float BossFightWithin = 120f;
        /// <summary>After you come into the world or back to life, no fall counts for this long, seconds:
        /// the game sets a new Viking down from a little above the ground (seen: a "fall" of 12.5 m at a
        /// respawn).</summary>
        const float SettleFor = 3f;

        /// <summary>A boss down: the world's global key, and the name the AI is told.</summary>
        static readonly (string key, string goal)[] Bosses =
        {
            ("defeated_eikthyr", "eikthyr"),
            ("defeated_gdking", "the_elder"),
            ("defeated_bonemass", "bonemass"),
            ("defeated_dragon", "moder"),
            ("defeated_goblinking", "yagluth"),
            ("defeated_queen", "seeker_queen"),
            ("defeated_fader", "fader"),
        };

        enum State { Out, Alive, Dead }

        readonly GameLink link;
        readonly Orders orders;
        readonly ManualLogSource log;
        readonly HerBag bag;
        /// <summary>Her work for you (gather) and her fights (fight), carried out by <see cref="VikingBrain"/>:
        /// one at a time, the newest ask replacing the other.</summary>
        readonly Work work;
        readonly Fight fight;
        /// <summary>The last job she was given was a fight (bag_contents says how THAT one ended).</summary>
        bool lastWasFight;

        State state = State.Out;
        float highHealth = -1, highHealthAt, lastHurt = -100, lastFell = -100; // health in points
        float fallsCountFrom;
        bool airborne;
        float top;
        readonly HashSet<string> bossesDown = new HashSet<string>();
        float nextBosses, nextContext, bossInSightAt = -1000;
        string lastContext;
        bool startPending;

        public ValheimLink(GameIntegration astra, Orders orders, HerBag bag, Work work, Fight fight, ManualLogSource log)
        {
            this.fight = fight;
            work.Over += WorkEnded;
            fight.Over += WorkEnded;
            link = astra.Link;
            this.orders = orders;
            this.bag = bag;
            this.work = work;
            this.log = log;
            link.Tool("move", a => Her(() => Move(a.Str("to"))))
                .Tool("look_at", a => Her(() => LookAt(a.Str("target"))))
                .Tool("say_bubble", a => Her(() => Say(a.Str("text"))))
                .Tool("get_status", _ => InWorld(Status))
                .Tool("time_until_night", _ => TimeUntilNight())
                .Tool("enemies_nearby", _ => InWorld(EnemiesNearby))
                .Tool("map_pin_add", a => InWorld(() => PinAdd(a.Str("icon"), a.Str("at"), a.Str("label"))))
                .Tool("map_pin_remove", a => InWorld(() => PinRemove(a.Str("which"))))
                .Tool("bag_contents", a => InWorld(() => BagContents(a.Str("item"))))
                .Tool("give", a => Game(() => Give(a.Str("item"), a.Num("amount"))))
                .Tool("take", a => Game(() => Take(a.Str("item"), a.Num("amount"))))
                .Tool("gather", a => Game(() => Gather(a.Str("resource"), a.Num("amount"))))
                .Tool("fight", a => Game(() => FightOrder(a.Str("order"))))
                .Tool("stop_work", _ => StopWork("asked"))
                .OnFrame(Step);
            // All of her game work ends the moment acts stops holding (link-v1.md §5, "Work never outlives
            // its permission"); the game's own reasons (not alone, death, leaving) are in Step.
            link.StopWork += why => StopWork(why);
            // Her orders stand only while her AI may give them (Orders.Check); a switch turned off or the
            // session's end lifts them at once.
            orders.Allowed = () => link.Live && MayOrder(link.Grants);
            link.GrantsChanged += g =>
            {
                if (!MayOrder(g)) orders.Reset();
            };
            link.Ended += why =>
            {
                orders.Reset();
                log.LogInfo($"Astra Link for Valheim ended ({why})");
            };
        }

        static bool MayOrder(LinkGrants g) => g.HasTool("move") || g.HasTool("look_at");

        /// <summary>Her work or a fight ended on its own or by the game's rules (link-v1.md §5
        /// "work_ended"): Astra hears why and how many.</summary>
        /// The event's words are the spec's closed list (link-v1.md §5 "work_ended": reason and progress,
        /// nothing else): which work it was, the turn it starts reads in its history (the call that began it).
        void WorkEnded(Work.End why, int progress)
        {
            if (why == Work.End.none) return;
            link.Event("work_ended", new LinkData().Set("reason", Wire(why)).Set("progress", progress));
        }

        /// <summary>A reason in the spec's closed list: no_way (no way to any of it from where she
        /// stood) is the game could not do it.</summary>
        internal static string Wire(Work.End why) => why == Work.End.no_way ? "failed" : why.ToString();

        /// <summary>The game is closing: say the session ended, if anything still carries it.</summary>
        public void Quit()
        {
            if (state != State.Out) link.Event("session_ended");
            state = State.Out;
        }

        // ---- her tools -------------------------------------------------------------------------------

        /// <summary>A tool that moves, turns or shows her: only while you play and she is drawn.</summary>
        static LinkResult Her(System.Func<LinkResult> act)
        {
            var refused = Playing();
            if (refused != null) return refused;
            if (!AstraSdk.Drawn) return LinkResult.Refuse(LinkRefusal.NotHolding);
            return act();
        }

        /// <summary>A tool that reads your Viking: only while you play.</summary>
        static LinkResult InWorld(System.Func<LinkResult> act) => Playing() ?? act();

        /// <summary>
        /// A <c>danger = "game"</c> tool: it changes your own game (your inventory, the world). Only while you
        /// play, alone in your own world (link-v1.md §5, "Actions in the game": Astra checks this too, and
        /// the game holds the line itself), with "She may act in the game" granted, and her bag readable.
        /// </summary>
        LinkResult Game(System.Func<LinkResult> act)
        {
            var refused = Playing();
            if (refused != null) return refused;
            if (!ValheimWorld.Alone) return LinkResult.Refuse(LinkRefusal.NotAlone);
            if (!link.Acts) return LinkResult.Refuse(LinkRefusal.Busy);
            if (!bag.Ready) return LinkResult.Refuse(LinkRefusal.Failed);
            return act();
        }

        // ---- her bag -------------------------------------------------------------------------------------

        LinkResult BagContents(string itemId)
        {
            if (!bag.Ready) return LinkResult.Refuse(LinkRefusal.Failed);
            var d = new LinkData()
                .Set("task", Task)
                .Set("progress", lastWasFight ? fight.Kills : work.Gathered)
                .Set("work_ended", Wire(lastWasFight ? fight.Ended : work.Ended))
                .Set("free_slots", bag.FreeSlots)
                .Set("axe_tier", bag.BestTier(Items.Kind.Axe, out _))
                .Set("pickaxe_tier", bag.BestTier(Items.Kind.Pickaxe, out _))
                .Set("has_weapon", bag.BestTier(Items.Kind.Weapon, out _) >= 0);
            if (!string.IsNullOrEmpty(itemId))
            {
                var item = Items.ById(itemId);
                if (item == null) return LinkResult.Refuse(LinkRefusal.BadArgs);
                d.Set("item_count", bag.Count(item));
            }
            return LinkResult.Done(d);
        }

        LinkResult Give(string itemId, double? amount)
        {
            var item = Items.ById(itemId);
            if (item == null) return LinkResult.Refuse(LinkRefusal.BadArgs);
            int want = Amount(amount);
            int moved = bag.GiveToPlayer(item, want, out int had);
            if (had == 0) return LinkResult.Refuse(LinkRefusal.UnknownTarget); // she has none
            if (moved == 0) return LinkResult.Refuse(LinkRefusal.LimitReached); // your inventory is full
            return LinkResult.Done(new LinkData().Set("given", moved).Set("left_in_bag", had - moved));
        }

        LinkResult Take(string itemId, double? amount)
        {
            var item = Items.ById(itemId);
            if (item == null) return LinkResult.Refuse(LinkRefusal.BadArgs);
            int want = Amount(amount);
            int moved = bag.TakeFromPlayer(item, want, out int had);
            if (had == 0) return LinkResult.Refuse(LinkRefusal.UnknownTarget); // you have none (or only equipped)
            if (moved == 0) return LinkResult.Refuse(LinkRefusal.BagFull);
            return LinkResult.Done(new LinkData().Set("taken", moved).Set("in_bag", bag.Count(item)));
        }

        static int Amount(double? amount) => amount.HasValue ? Mathf.Clamp((int)amount.Value, 1, 999) : 1;

        /// <summary>
        /// Gather <paramref name="amount"/> of <paramref name="resourceId"/> (<see cref="Work"/>): it starts
        /// now and goes on after this call answers; bag_contents says how it goes and how it ended.
        /// </summary>
        LinkResult Gather(string resourceId, double? amount)
        {
            var item = Items.ById(resourceId);
            if (item == null || !item.Gather) return LinkResult.Refuse(LinkRefusal.BadArgs);
            if (!AstraSdk.Drawn || !orders.HerPlaced) return LinkResult.Refuse(LinkRefusal.NotHolding);
            var player = ValheimPlayer.Locate();
            if (player == null) return LinkResult.Refuse(LinkRefusal.Busy);
            var refused = work.Check(item, player.Value.Feet, orders.HerPosition, out var first, out int tier);
            if (refused != null) return LinkResult.Refuse(refused);
            int want = amount.HasValue ? Mathf.Clamp((int)amount.Value, 1, Work.MostAtOnce) : Work.ByDefault;
            orders.Follow(); // a "stay" before it is over: when the work is done she comes back to you
            fight.Stop(tell: false); // replaced by your new ask, which answers
            lastWasFight = false;
            work.Start(item, want, first);
            log.LogInfo($"Astra Link for Valheim: she gathers {want} {item.Id}, first from a {first.Word} ({Sources.PrefabName(first.Body.gameObject)})");
            return LinkResult.Done(new LinkData()
                .Set("started", true)
                .Set("amount", want)
                .Set("source", first.Word)
                .Set("distance_m", Round1(Flat(first.Body.transform.position - orders.HerPosition)))
                .Set("tool_tier", tier));
        }

        /// <summary>
        /// Fight for you (<see cref="Fight"/>): <c>attacker</c> (the creature after you, else the nearest),
        /// <c>nearest</c>, <c>guard</c> (until told to stop), <c>stop_guard</c>. The fight goes on after this
        /// call answers; bag_contents says how it goes.
        /// </summary>
        LinkResult FightOrder(string order)
        {
            switch (order)
            {
                case "attacker":
                case "nearest":
                {
                    if (!AstraSdk.Drawn || !orders.HerPlaced) return LinkResult.Refuse(LinkRefusal.NotHolding);
                    var player = ValheimPlayer.Locate();
                    if (player == null) return LinkResult.Refuse(LinkRefusal.Busy);
                    var refused = fight.CheckAttack(order, ValheimPlayer.Local, player.Value.Feet, out var first);
                    if (refused != null) return LinkResult.Refuse(refused);
                    work.Stop(walkBack: false, tell: false); // replaced by your new ask, which answers
                    orders.Follow();
                    fight.Attack(first.Body);
                    lastWasFight = true;
                    string kind = Enemies.KindOf(first.Body);
                    log.LogInfo($"Astra Link for Valheim: she attacks a {kind}");
                    return LinkResult.Done(new LinkData()
                        .Set("fighting", true)
                        .Set("guarding", false)
                        .Set("target", kind)
                        .Set("stars", Enemies.StarsOf(first.Body))
                        .Set("boss", Enemies.BossOf(first.Body))
                        .Set("distance_m", Round1(Flat(first.Body.transform.position - orders.HerPosition))));
                }
                case "guard":
                {
                    if (!AstraSdk.Drawn || !orders.HerPlaced) return LinkResult.Refuse(LinkRefusal.NotHolding);
                    var refused = fight.CheckGuard();
                    if (refused != null) return LinkResult.Refuse(refused);
                    work.Stop(walkBack: false, tell: false); // replaced by your new ask, which answers
                    orders.Follow();
                    fight.Guard();
                    lastWasFight = true;
                    log.LogInfo("Astra Link for Valheim: she guards you");
                    return LinkResult.Done(new LinkData().Set("fighting", false).Set("guarding", true));
                }
                case "stop_guard":
                    if (fight.Now == Fight.Mode.Guard) fight.Stop(tell: false);
                    return LinkResult.Done(new LinkData().Set("fighting", fight.Active).Set("guarding", false));
                default:
                    return LinkResult.Refuse(LinkRefusal.BadArgs);
            }
        }

        /// <summary>What she is doing for you (the bag_contents result's task).</summary>
        string Task => fight.Active ? fight.Task : work.Task;

        /// <summary>End all of her game work: said back as what she was doing. Asked (the stops tool), she
        /// walks back to you; for any other reason (a lost permission, another player, your death, leaving
        /// the world) it ends where she stands, and she follows as usual.</summary>
        LinkResult StopWork(string why)
        {
            string was = Task;
            if (work.Active || fight.Active)
            {
                // Asked (the stops tool): its result says it. Any other reason (a lost permission, another
                // player, your death, leaving the world): work_ended says it.
                bool asked = why == "asked";
                fight.Stop(tell: !asked);
                work.Stop(walkBack: asked, tell: !asked);
                log.LogInfo($"Astra Link for Valheim: her work stopped ({why})");
            }
            return LinkResult.Done(new LinkData().Set("stopped", true).Set("was", was == "idle" ? "nothing" : was));
        }

        /// <summary>Null while you play; else the refusal that says why not.</summary>
        static LinkResult Playing()
        {
            if (!ValheimWorld.InWorld || ValheimPlayer.Local == null) return LinkResult.Refuse(LinkRefusal.NotInWorld);
            if (ValheimPlayer.Dead) return LinkResult.Refuse(LinkRefusal.PlayerDead);
            if (ValheimPlayer.Away) return LinkResult.Refuse(LinkRefusal.Busy);
            return null;
        }

        /// <summary>
        /// <c>move</c>: follow you, wait where she stands, or walk up to you. It leaves any work she does
        /// for you (you asked: no work_ended), since while she works that is all she does.
        /// </summary>
        LinkResult Move(string to)
        {
            if (to != "follow" && to != "stay" && to != "come") return LinkResult.Refuse(LinkRefusal.BadArgs);
            var player = ValheimPlayer.Locate();
            if (player == null) return LinkResult.Refuse(LinkRefusal.Busy);
            bool working = work.Active || fight.Active;
            fight.Stop(tell: false);
            work.Stop(walkBack: false, tell: false);
            var d = new LinkData().Set("doing", to);
            switch (to)
            {
                case "follow":
                    orders.Follow();
                    break;
                case "stay":
                    orders.Stay();
                    break;
                default:
                    orders.Come();
                    d.Set("distance_m", Round1(Flat(player.Value.Feet - orders.HerPosition)));
                    break;
            }
            if (working) d.Set("stopped_work", true);
            return LinkResult.Done(d);
        }

        LinkResult LookAt(string target)
        {
            var player = ValheimPlayer.Locate();
            if (player == null) return LinkResult.Refuse(LinkRefusal.Busy);
            var feet = player.Value.Feet;
            switch (target)
            {
                case "player":
                    orders.Look(feet);
                    return LinkResult.Done(new LinkData().Set("looking", true));
                case "nearest_enemy":
                    var near = Enemies.Around(feet, ValheimPlayer.Local);
                    if (near.Count == 0) return LinkResult.Refuse(LinkRefusal.UnknownTarget);
                    orders.Look(near.NearestPosition);
                    return LinkResult.Done(new LinkData().Set("looking", true).Set("distance_m", Round1(near.NearestMetres)));
                default:
                    return LinkResult.Refuse(LinkRefusal.BadArgs);
            }
        }

        LinkResult Say(string text)
        {
            string words = Bubble.Plain(text, 64);
            if (words.Length == 0) return LinkResult.Refuse(LinkRefusal.BadArgs);
            float seconds = Mathf.Clamp(3f + words.Length / 10f, 4f, 10f);
            return orders.Said.Show(words, orders.HerHeight + 0.6f, seconds)
                ? LinkResult.Done(new LinkData().Set("shown", true))
                : LinkResult.Refuse(LinkRefusal.Failed);
        }

        // ---- reading the game ------------------------------------------------------------------------

        static LinkResult Status() => LinkResult.Done(new LinkData()
            .Set("health_pct", Pct(ValheimPlayer.HealthShare))
            .Set("stamina_pct", Pct(ValheimPlayer.StaminaShare))
            .Set("foods", ValheimPlayer.Foods)
            .Set("rested", ValheimPlayer.Rested)
            .Set("wet", ValheimPlayer.Wet)
            .Set("cold", ValheimPlayer.Cold)
            .Set("freezing", ValheimPlayer.Freezing)
            .Set("encumbered", ValheimPlayer.Encumbered));

        static LinkResult TimeUntilNight()
        {
            float f = ValheimWorld.DayFraction, length = ValheimWorld.DayLengthSeconds;
            if (!ValheimWorld.InWorld || float.IsNaN(f) || length <= 0) return LinkResult.Refuse(LinkRefusal.NotInWorld);
            bool night = ValheimWorld.Night;
            // Valheim's night is before 0.25 and after 0.75 of the day: the time to the next change.
            float until = night ? (f < 0.25f ? 0.25f - f : 1.25f - f) : Mathf.Max(0, 0.75f - f);
            return LinkResult.Done(new LinkData()
                .Set("is_night", night)
                .Set("minutes", Round1(until * length / 60f))
                .Set("day", ValheimWorld.Day));
        }

        static LinkResult EnemiesNearby()
        {
            var feet = ValheimPlayer.Local.transform.position;
            var near = Enemies.Around(feet, ValheimPlayer.Local);
            var data = new LinkData().Set("count", near.Count).Set("boss_near", near.Boss);
            if (near.Count > 0)
                data.Set("nearest_m", Round1(near.NearestMetres))
                    .Set("nearest", near.Nearest)
                    .Set("nearest_stars", near.NearestStars)
                    .Set("nearest_faction", near.NearestFaction);
            return LinkResult.Done(data);
        }

        LinkResult PinAdd(string icon, string at, string label)
        {
            if (!MapPins.IsIcon(icon)) return LinkResult.Refuse(LinkRefusal.BadArgs);
            Vector3 where;
            if (at == "her")
            {
                if (!AstraSdk.Drawn) return LinkResult.Refuse(LinkRefusal.NotHolding);
                where = orders.HerPosition;
            }
            else if (at == null || at == "player") where = ValheimPlayer.Local.transform.position;
            else return LinkResult.Refuse(LinkRefusal.BadArgs);
            if (MapPins.Count >= MapPins.Max) return LinkResult.Refuse("limit_reached"); // link-v1.md §5: the refusal list is closed
            return MapPins.Add(where, icon, Bubble.Plain(label, 32))
                ? LinkResult.Done(new LinkData().Set("pinned", true).Set("pins_now", MapPins.Count))
                : LinkResult.Refuse(LinkRefusal.Failed);
        }

        static LinkResult PinRemove(string which)
        {
            if (which != "last" && which != "all") return LinkResult.Refuse(LinkRefusal.BadArgs);
            int removed = MapPins.Remove(which == "all");
            return LinkResult.Done(new LinkData().Set("removed", removed).Set("pins_now", MapPins.Count));
        }

        // ---- what happens: events, the context, quiet ------------------------------------------------

        /// <summary>Every frame while Link is connected, whether she is drawn or not.</summary>
        void Step()
        {
            var p = ValheimPlayer.Local;
            bool world = ValheimWorld.InWorld;
            bool dead = p != null && ValheimPlayer.Dead;
            bool alone = world && p != null && ValheimWorld.Alone;
            link.Alone(alone);
            // The game's own reasons to end her work (link-v1.md §5): another player, death, leaving.
            if ((work.Active || fight.Active) && (!alone || dead || !world)) StopWork(!world ? "left the world" : dead ? "you died" : "not alone");

            if (!world)
            {
                if (state != State.Out && !startPending) link.Event("session_ended");
                state = State.Out;
                startPending = false;
            }
            else if (p != null && !dead)
            {
                if (state == State.Out) Begin();
                else if (state == State.Dead)
                {
                    link.Event("player_revived");
                    Settle();
                }
                state = State.Alive;
            }
            else if (dead && state == State.Alive)
            {
                link.Event("player_died");
                state = State.Dead;
            }
            // (No player in a loaded world and not dead: a respawn wait or a load: nothing changes.)

            // session_started is the one event worth waiting for: the frames Link connects in come before
            // the session is live, and an event then is simply not sent.
            // Once live it is sent or dropped (not granted): never "play begins" long after it did.
            if (startPending && state != State.Out && link.Live)
            {
                link.Event("session_started");
                startPending = false;
            }

            // Quiet: she does not speak on her own in the main menu, a loading screen, a cutscene, the
            // game's menu. Not while you are dead: her word on your death is what `speaks` is for.
            link.Quiet(state == State.Out || ValheimPlayer.Away || ValheimWorld.MenuOpen || ValheimWorld.Paused);

            // No Viking at all (you leave the world: it is still loaded for a few frames after your
            // character is gone): nothing to tell. Found in the game, 2026-11-18: Fell(null) threw on the
            // way to the menu, and the SDK switched this whole handler off, session and "alone" with it.
            if (state != State.Alive || p == null) return;
            try
            {
                // The fall first: its damage lands in the same frame, and it must not be a hit as well.
                Fell(p);
                Hurt();
                if (Time.unscaledTime >= nextBosses)
                {
                    nextBosses = Time.unscaledTime + BossesEvery;
                    BossesDown(announce: true);
                }
                if (Time.unscaledTime >= nextContext)
                {
                    nextContext = Time.unscaledTime + ContextEvery;
                    SayContext(p);
                }
            }
            catch (System.Exception e)
            {
                // What the game is told may miss a frame; the session, quiet and "alone" above must not.
                if (warnedStep.Add(e.GetType().FullName + e.TargetSite)) log.LogWarning($"Astra Link for Valheim: telling Astra what happens failed this frame: {e}");
            }
        }

        readonly HashSet<string> warnedStep = new HashSet<string>();

        /// <summary>Into a world: a session starts, she follows, the map is new, the bosses already down
        /// are not news.</summary>
        void Begin()
        {
            orders.Reset();
            MapPins.Forget();
            Settle();
            lastContext = null;
            // Not in the first frames: the game does not know the biome under a new Viking yet (seen:
            // "unknown", then "meadows" two seconds later).
            nextContext = Time.unscaledTime + 2f;
            bossesDown.Clear();
            BossesDown(announce: false);
            nextBosses = Time.unscaledTime + BossesEvery;
            bossInSightAt = -1000;
            startPending = true;
        }

        /// <summary>A new Viking (into the world, back to life): its health and its first landing are not news.</summary>
        void Settle()
        {
            highHealth = -1;
            airborne = false;
            fallsCountFrom = Time.time + SettleFor;
        }

        /// <summary>A hit that took a good share of your health within half a second (not a fall: that is
        /// its own event). Counted in health POINTS against the maximum: eating raises the maximum, and a
        /// share of it would drop with no hit at all.</summary>
        void Hurt()
        {
            float h = ValheimPlayer.Health, max = ValheimPlayer.MaxHealth, now = Time.time;
            if (max <= 0) return;
            if (now < fallsCountFrom)
            {
                // A new Viking (into the world, back to life) settles its health and its maximum in its first
                // moments (seen at a respawn: "hurt 100%" at full health): never a hit.
                highHealth = h;
                highHealthAt = now;
                return;
            }
            if (h >= highHealth || now - highHealthAt > 0.5f)
            {
                highHealth = h;
                highHealthAt = now;
            }
            float lost = (highHealth - h) / max;
            if (lost < HurtShare || now - lastHurt < HurtEvery || now - lastFell < 1f) return;
            lastHurt = now;
            highHealth = h;
            link.Event("player_hurt", new LinkData().Set("damage_pct", Pct(lost)).Set("health_pct", Pct(h / max)));
        }

        /// <summary>A fall from as high as Valheim counts one (it hurts from there), when you land.</summary>
        void Fell(Component p)
        {
            float y = p.transform.position.y;
            bool ground = ValheimPlayer.OnGround;
            if (!ground)
            {
                if (ValheimPlayer.Swimming || ValheimPlayer.Attached || ValheimPlayer.Away || Time.time < fallsCountFrom)
                {
                    // Into the water, held by something, or carried (a portal, the Valkyrie): no fall.
                    airborne = false;
                    return;
                }
                float game = ValheimPlayer.HighestInAir;
                top = airborne ? Mathf.Max(top, y, float.IsNaN(game) ? y : game) : Mathf.Max(y, float.IsNaN(game) ? y : game);
                airborne = true;
                return;
            }
            if (!airborne) return;
            airborne = false;
            float height = top - y;
            if (height < ValheimPlayer.MinFallHeight) return;
            lastFell = Time.time;
            link.Event("player_fell", new LinkData().Set("height_m", Round1(height)));
        }

        void BossesDown(bool announce)
        {
            foreach (var (key, goal) in Bosses)
            {
                if (bossesDown.Contains(key) || !ValheimWorld.HasGlobalKey(key)) continue;
                bossesDown.Add(key);
                if (announce && Time.unscaledTime - bossInSightAt < BossFightWithin)
                    link.Event("goal_reached", new LinkData().Set("goal", goal));
            }
        }

        /// <summary>What the game is like now (the <c>context</c> schema), sent when it changed.</summary>
        void SayContext(Component p)
        {
            var near = Enemies.Around(p.transform.position, p);
            if (near.BossInSight) bossInSightAt = Time.unscaledTime;
            string biome = Biome(ValheimPlayer.Biome), time = TimeOfDay(), weather = Weather(ValheimWorld.Weather), place = Place();
            int day = ValheimWorld.Day, health = Pct(ValheimPlayer.HealthShare) / 5 * 5;
            bool rested = ValheimPlayer.Rested;
            string key = $"{biome}|{time}|{day}|{weather}|{health}|{place}|{near.Count}|{rested}";
            if (key == lastContext) return;
            if (link.Context(new LinkData()
                    .Set("biome", biome)
                    .Set("time_of_day", time)
                    .Set("day", day)
                    .Set("weather", weather)
                    .Set("health_pct", health)
                    .Set("place", place)
                    .Set("enemies_near", near.Count)
                    .Set("rested", rested)))
                lastContext = key;
        }

        internal static string Biome(int biome)
        {
            switch (biome)
            {
                case 1: return "meadows";
                case 2: return "swamp";
                case 4: return "mountain";
                case 8: return "black_forest";
                case 16: return "plains";
                case 32: return "ashlands";
                case 64: return "deep_north";
                case 256: return "ocean";
                case 512: return "mistlands";
                default: return "unknown";
            }
        }

        static string TimeOfDay()
        {
            if (ValheimWorld.Night) return "night";
            float f = ValheimWorld.DayFraction;
            if (float.IsNaN(f)) return "day";
            return f < 0.5f ? "morning" : f < 0.68f ? "afternoon" : "evening";
        }

        /// <summary>The weather by the name of Valheim's environment (data, not code: matched by the
        /// words in it, and anything else is <c>other</c>).</summary>
        internal static string Weather(string env)
        {
            if (string.IsNullOrEmpty(env)) return "unknown";
            string n = env.ToLowerInvariant();
            foreach (var boss in new[] { "eikthyr", "gdking", "bonemass", "moder", "goblinking", "queen", "fader" })
                if (n.Contains(boss)) return "boss";
            if (n.Contains("crypt") || n.Contains("cave") || n.Contains("mine")) return "underground";
            if (n.Contains("nofog") || n.EndsWith("_clear") || n.EndsWith("_sun")) return "clear"; // Mistlands_clear, nofogts
            if (n.Contains("snowstorm") || (n.Contains("snow") && n.Contains("storm"))) return "snowstorm";
            if (n.Contains("thunder") || n.Contains("storm")) return "storm";
            if (n.Contains("snow")) return "snow";
            if (n.Contains("ash") || n.Contains("cinder")) return "ash";
            if (n.Contains("rain")) return "rain";
            if (n.Contains("mist") || n.Contains("fog")) return "fog";
            if (n.Contains("clear") || n.Contains("sun")) return "clear";
            return "other";
        }

        static string Place()
        {
            if (ValheimPlayer.InDungeon) return "dungeon";
            if (ValheimPlayer.Ship != null) return "ship";
            if (ValheimPlayer.Sheltered) return "sheltered";
            return "outdoors";
        }

        static int Pct(float share) => Mathf.Clamp(Mathf.RoundToInt(share * 100f), 0, 100);

        static double Round1(float v) => float.IsNaN(v) || float.IsInfinity(v) ? 0 : System.Math.Round(v, 1);

        static float Flat(Vector3 v) => new Vector3(v.x, 0, v.z).magnitude;

        /// <summary>Make every lookup once, so a name this Valheim build lacks is reported.</summary>
        public static void Probe()
        {
            Enemies.Probe();
            MapPins.Probe();
            // Her bag's and her work's members are looked up here, so one a patch renamed is in the start's
            // missing list.
            if (!HerBag.Works) PluginLog.Warn("her bag cannot work in this Valheim: a member it needs is missing (see the list above)");
            Sources.Probe();
            Navigation.Probe();
            if (!Sources.Works || !Navigation.Works)
                PluginLog.Warn("she cannot gather in this Valheim: a member it needs is missing (see the list above)");
            Fight.Probe();
            if (!Fight.Works)
                PluginLog.Warn("she cannot fight in this Valheim: a member it needs is missing (see the list above)");
        }
    }
}
