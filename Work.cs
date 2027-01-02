// SPDX-License-Identifier: MIT
using System.Collections.Generic;
using Astra.Bridge;
using Astra.Sdk;
using UnityEngine;

namespace AstraValheim
{
    /// <summary>
    /// Her work for you: gathering what you asked for (<c>gather</c>), only ever because you asked. She finds
    /// the nearest thing that gives it and that her own tools can work (<see cref="Sources"/>), walks there by
    /// the game's navigation mesh (<see cref="Navigation"/>), alone if she must (you may stay at your base),
    /// works it with her best tool no faster than you would, picks up what falls into her bag
    /// (<see cref="HerBag"/>), and when she has enough, or there is nothing left, or her bag is full, comes
    /// back to you. <see cref="VikingBrain"/> carries out a frame of it every frame she is drawn.
    /// <para>A monster near her (<see cref="FrameContext.Alarm"/>) makes it wait: she leaves it where it is, keeps
    /// by you, and goes on with it once the monster is gone. What she gathered stays in her bag.</para>
    /// <para>It ends at once, wherever she is, when the game or Astra says so (<see cref="ValheimLink"/>:
    /// "stop", her permission gone, another player, your death, leaving the world), and on its own when you
    /// go farther from her than <see cref="Leash"/>. Main thread only.</para>
    /// </summary>
    sealed class Work
    {
        /// <summary>How far around YOU she looks for what to gather, metres. The game keeps loaded only the
        /// zones (64 m) around yours: at least 64 m every way, up to about 128 m; past that nothing exists
        /// to find, and there is no ground for her. Here, in most directions she finds what lies at 80 m.</summary>
        public const float SearchReach = 80f;
        /// <summary>She never works farther from you than this, metres: past it she stops (too far) and comes back.</summary>
        public const float Leash = 100f;
        /// <summary>How many at most one ask may be for, and how many when the ask does not say.</summary>
        public const int MostAtOnce = 200, ByDefault = 20;
        /// <summary>What lies near her is picked up first (what she just broke), metres.</summary>
        const float NearReach = 12f;
        /// <summary>How much farther than the nearest work a piece lying on the ground may be and still be
        /// picked up first, metres: about seven seconds of her jog (<see cref="Pace"/>).</summary>
        const float DropDetour = 25f;
        /// <summary>Close enough to swing at it (her feet to its nearest point, level), metres: an arm and
        /// an axe's handle, so the head lands on it.</summary>
        const float StrikeReach = 1.2f;
        /// <summary>Close enough to pick it up, metres.</summary>
        const float PickReach = 1.2f;
        /// <summary>The end of her path may stop this much short of a big rock's reach, metres (the game's
        /// walkable mesh keeps well clear of one); of anything else's, <see cref="PathEndNear"/>.</summary>
        const float PathEndSlack = 1.5f, PathEndNear = 0.5f;
        /// <summary>One swing every this many seconds, no faster than yours; the blow lands this long into it.</summary>
        const float SwingEvery = 1.6f, BlowAt = 0.45f;
        /// <summary>Her skill: the share of her tool's damage one blow does (a novice's: your swing does
        /// from about a quarter of it to all of it, as your skill grows).</summary>
        const float Skill = 0.5f;
        /// <summary>Her pace to her work and back, metres a second (a jog); and back with what she gathered in
        /// her arms (a loaded walk: her game pack's carry clip, animpack/animpack.toml).</summary>
        const float Pace = 3.5f, CarryPace = 1.6f;
        /// <summary>She stays where she reached down this long, seconds, so the reach plays out (her game
        /// pack's pick-up) before she walks on.</summary>
        const float PickTakes = 1.4f;
        /// <summary>She stands this long where she arrived before her first swing or reach, seconds: her
        /// measured speed (the foundation eases it) comes down from a jog first, so her game pack does
        /// not take the swing for a step and cut it.</summary>
        const float Settle = 0.35f;
        float stillUntil, arrivedAt;
        /// <summary>She gives up on one thing after this many paths to it failed, or this many blows at it
        /// (a tree that never falls; a deposit, which takes many, that never breaks).</summary>
        const int PathTries = 4, BlowsAtMost = 60, DepositBlowsAtMost = 400;
        /// <summary>The job ends (no_way) after she found no way to this many things in a row: from where she
        /// stands (a rock's top, off the game's mesh) nothing is reachable, and trying each tree in a forest
        /// would keep her turning on the spot for the whole job.</summary>
        const int WaylessAtMost = 5;
        /// <summary>At a deposit she picks up what fell after this many blows, then goes back to it.</summary>
        const int DepositBlowsPerVisit = 10;
        const float TargetFor = 60f;
        /// <summary>The whole job lasts at most this long, seconds.</summary>
        const float JobFor = 900f;
        /// <summary>Back with you: this close, metres; and at most this long on the way, seconds (then the
        /// follower brings her, from far away beside you).</summary>
        const float BackWithin = 3f, ReturnFor = 60f;
        /// <summary>She picks up only what lies this close to something she broke or picked in this job,
        /// metres: never a pile you left (the game forgets who dropped an item once its area reloads).</summary>
        const float SiteReach = 8f;

        public enum Phase { None, Seek, Walk, Swing, Collect, Return }

        /// <summary>How her last job ended (the bag_contents result's <c>work_ended</c>, by name).</summary>
        public enum End { none, done, bag_full, no_tool, tool_too_weak, tool_broken, nothing_left, too_far, no_way, stopped, failed }

        readonly HerBag bag;
        Phase phase = Phase.None;
        Items.Item what;
        int wanted;
        Source target;
        readonly HashSet<int> skip = new HashSet<int>();
        /// <summary>Where she broke or picked something in this job (what she may pick up lies around it).</summary>
        readonly List<Vector3> sites = new List<Vector3>();
        readonly List<Vector3> path = new List<Vector3>();
        int corner, pathFails, ownerWaits, wayless;
        /// <summary>Where the thing was when her way to it was made.</summary>
        Vector3 pathGoal;
        /// <summary>A thing that moved this far since her way to it was made is walked to anew, metres.</summary>
        const float MovedGoal = 2f;
        /// <summary>Blows at each thing in this job, across her visits to it.</summary>
        readonly Dictionary<int, int> blows = new Dictionary<int, int>();
        float pathAt, targetSince, jobSince, nextSwing, blowAt = -1, seekAt, returnSince;
        bool toolBroke;
        readonly WorkPause pause = new WorkPause();
        float pausedAt;

        public Work(HerBag bag) => this.bag = bag;

        /// <summary>The job ended (why, and how many she had gathered), on its own or by the game's rules:
        /// Astra hears it as <c>work_ended</c>. Never for a job your own call ended (it answers there).</summary>
        public event System.Action<End, int> Over;

        /// <summary>How many she has picked up in this job (or the last one).</summary>
        public int Gathered { get; private set; }
        public End Ended { get; private set; } = End.none;
        public bool Active => phase != Phase.None;
        /// <summary>What she is doing, as her AI is told (<c>idle</c>, <c>gathering</c>, <c>returning</c>).</summary>
        public string Task => phase == Phase.None ? "idle" : phase == Phase.Return ? "returning" : "gathering";
        /// <summary>Walking back with what she gathered (the fact <c>carrying</c> her animation set reads).</summary>
        public bool Carrying => phase == Phase.Return && Gathered > 0;
        /// <summary>The tool in her hand for this job now (<see cref="Hand"/>): while she goes for or works a
        /// thing that takes one, her best of that kind; null when it takes none (what she picks up), while
        /// she picks up or walks back, and when she has none.</summary>
        public object Tool => (phase == Phase.Walk || phase == Phase.Swing) && target != null && target.Tool.HasValue
            && bag.BestTier(target.Tool.Value, out var tool) >= 0 ? tool : null;

        // ---- starting and stopping ----------------------------------------------------------------------

        /// <summary>
        /// Whether she can start gathering <paramref name="item"/> now: null and the first thing she would
        /// go to (and the tier of the tool she would work it with, -1 for her hands), or the refusal (the
        /// closed list of link-v1.md §5).
        /// </summary>
        public string Check(Items.Item item, Vector3 player, Vector3 her, out Source first, out int tier)
        {
            first = null;
            tier = -1;
            if (!Sources.Works || !Navigation.Works) return LinkRefusal.Failed;
            if (!bag.HasRoomFor(item)) return LinkRefusal.BagFull;
            // The first is what is nearest to YOU: you stand where you want it done ("chop this tree").
            // After it, what is nearest to her, where the work is.
            first = Nearest(item, player, player, new HashSet<int>(), false, out tier, out var refusal);
            return first == null ? refusal : null;
        }

        /// <summary>Start gathering <paramref name="amount"/> of <paramref name="item"/>, from
        /// <paramref name="first"/> (what <see cref="Check"/> found). A job already running is replaced.</summary>
        public void Start(Items.Item item, int amount, Source first)
        {
            what = item;
            wanted = amount;
            Gathered = 0;
            Ended = End.none;
            skip.Clear();
            wayless = 0;
            sites.Clear();
            blows.Clear();
            toolBroke = false;
            pause.Reset();
            jobSince = Time.time;
            Aim(first);
        }

        /// <summary>
        /// Stop. <paramref name="walkBack"/>: she walks back to you (you asked her to stop); otherwise the
        /// job is over this frame wherever she is (her permission gone, another player, your death), and
        /// she simply follows again. <paramref name="tell"/>: say so in <see cref="Over"/> (the game's
        /// reasons); not when your own call stopped it (stop_work, a new job, move), whose result says it.
        /// </summary>
        public void Stop(bool walkBack, bool tell)
        {
            if (phase == Phase.None) return;
            bool wasReturning = phase == Phase.Return;
            if (!wasReturning)
            {
                Ended = End.stopped;
                if (tell) Over?.Invoke(End.stopped, Gathered);
            }
            Drop();
            pause.Reset();
            phase = walkBack && !wasReturning ? Phase.Return : Phase.None;
            returnSince = Time.time;
            pathAt = -100;
        }

        // ---- every frame --------------------------------------------------------------------------------

        /// <summary>One frame of her work (<see cref="VikingBrain"/>, while <see cref="Active"/>). False when the
        /// frame is not its own: it waits while a monster alarms her (walking back to you, she walks on).</summary>
        public bool Step(FrameContext f, PlayerInfo player)
        {
            float now = Time.time;
            // The game's own reasons, here too (ValheimLink.Step says them to Astra): never work on for a
            // frame with another player in the world or you dead.
            if (!ValheimWorld.Alone || ValheimPlayer.Dead)
            {
                Stop(walkBack: false, tell: true);
                f.Hold(player.Feet);
                return true;
            }
            switch (pause.Step(f.Alarm != null && phase != Phase.Return, Gathered, now))
            {
                case WorkPause.Turn.PutDown:
                    pausedAt = now;
                    path.Clear();
                    blowAt = -1;
                    if (phase == Phase.Swing || phase == Phase.Collect) phase = Phase.Walk; // back to it after
                    pause.Down();
                    PluginLog.Info("work: it waits: a monster is near");
                    return false;
                case WorkPause.Turn.Aside:
                    return false;
                case WorkPause.Turn.Resume:
                    // The time she was away is not the job's.
                    jobSince += now - pausedAt;
                    targetSince += now - pausedAt;
                    pathAt = -100;
                    pathFails = 0;
                    PluginLog.Info("work: it goes on");
                    break;
            }
            if (phase != Phase.Return)
            {
                if (Flat(f.Her.Position - player.Feet) > Leash) Finish(End.too_far);
                else if (now - jobSince > JobFor) Finish(End.failed);
            }
            switch (phase)
            {
                case Phase.Seek: Seek(f, player); break;
                case Phase.Walk: Walk(f); break;
                case Phase.Swing: Swing(f, player); break;
                case Phase.Collect: Collect(f); break;
                case Phase.Return: Return(f, player); break;
            }
            return true;
        }

        void Seek(FrameContext f, PlayerInfo player)
        {
            var her = f.Her;
            if (Time.time < seekAt)
            {
                f.Hold(her.Position + her.Facing); // what she broke is still falling
                return;
            }
            if (!bag.HasRoomFor(what))
            {
                Finish(End.bag_full);
                return;
            }
            var next = Nearest(what, player.Feet, her.Position, skip, toolBroke, out _, out var refusal);
            if (next == null)
            {
                Finish(refusal == LinkRefusal.NoTool ? (toolBroke ? End.tool_broken : End.no_tool)
                    : refusal == LinkRefusal.ToolTooWeak ? End.tool_too_weak
                    : End.nothing_left);
                return;
            }
            Aim(next);
        }

        void Walk(FrameContext f)
        {
            var her = f.Her;
            float now = Time.time;
            if (target == null || target.Gone || now - targetSince > TargetFor)
            {
                GiveUp();
                return;
            }
            bool pick = target.Is == Sources.What.Drop || target.Is == Sources.What.Pickable;
            float reach = pick ? PickReach : StrikeReach;
            var goal = Sources.NearestPoint(target, her.Position, out _);
            float away = Flat(goal - her.Position);
            if (away <= reach)
            {
                Arrive(pick);
                return;
            }
            // A felled tree's log rolls (down a slope, often far): a way made to where it lay leads
            // nowhere, so a goal that moved is walked to anew — never counted as a way that failed.
            if (path.Count > 0 && Flat(goal - pathGoal) > MovedGoal) path.Clear();
            if (path.Count == 0)
            {
                f.Hold(goal);
                if (now < pathAt) return;
                pathGoal = goal;
                if (!Navigation.Path(her.Position, goal, path))
                {
                    // The game builds its mesh where it is asked, a moment later: the first ask in a new
                    // place often fails and the next succeeds.
                    pathAt = now + 0.5f;
                    if (++pathFails >= PathTries) GiveUp();
                    return;
                }
                wayless = 0;
                corner = 1;
            }
            if (corner >= path.Count)
            {
                // At the end of her way and not yet in reach: a big rock's nearest walkable spot.
                path.Clear();
                if (away <= reach + Slack(target)) Arrive(pick);
                else if (Flat(goal - pathGoal) > MovedGoal) { } // it rolled on meanwhile: after it
                else if (++pathFails >= PathTries) GiveUp();
                return;
            }
            Navigation.Walk(f, path, ref corner, Pace);
        }

        /// <summary>How far short of its reach the end of her way to <paramref name="s"/> may stop.</summary>
        static float Slack(Source s) =>
            s != null && (s.Is == Sources.What.Rock || s.Is == Sources.What.Deposit) ? PathEndSlack : PathEndNear;

        void Arrive(bool pick)
        {
            path.Clear();
            phase = pick ? Phase.Collect : Phase.Swing;
            arrivedAt = Time.time;
            nextSwing = Time.time + 0.2f;
            blowAt = -1;
            ownerWaits = 0;
        }

        void Swing(FrameContext f, PlayerInfo player)
        {
            var her = f.Her;
            float now = Time.time;
            if (target == null || target.Gone)
            {
                // Broken or felled: what it gave falls around it, and a tree's log comes down. A moment,
                // then the nearest of it.
                Next(1.2f);
                return;
            }
            var goal = Sources.NearestPoint(target, her.Position, out _);
            if (Flat(goal - her.Position) > StrikeReach + Slack(target) + 0.5f)
            {
                phase = Phase.Walk; // a log rolled away
                blowAt = -1;
                return;
            }
            f.Hold(goal);
            if (now - arrivedAt < Settle) return;
            if (blowAt >= 0 && now >= blowAt)
            {
                blowAt = -1;
                Blow(her.Position, player.Feet);
                return;
            }
            if (blowAt >= 0 || now < nextSwing) return;
            nextSwing = now + SwingEvery;
            blowAt = now + BlowAt;
            f.Cues.Trigger(target.Tool == Items.Kind.Axe ? "chop" : "mine");
        }

        /// <summary>The blow of a swing: with her best tool of the kind it takes, as it is now (you may
        /// have taken her axe back in the meantime).</summary>
        void Blow(Vector3 from, Vector3 you)
        {
            int tier = bag.BestTier(target.Tool.Value, out var tool);
            if (tier < target.MinTier || tool == null)
            {
                GiveUp(); // looking again says why: no tool, or too weak
                return;
            }
            if (!Sources.Strike(target, tool, tier, from, you, Skill))
            {
                GiveUp();
                return;
            }
            Site(target);
            if (!bag.Wear(tool)) toolBroke = true;
            blows.TryGetValue(target.Id, out int n);
            blows[target.Id] = ++n;
            bool deposit = target.Is == Sources.What.Deposit;
            if (n > (deposit ? DepositBlowsAtMost : BlowsAtMost)) GiveUp();
            else if (deposit && n % DepositBlowsPerVisit == 0) Next(0.6f); // what fell first, then back to it
        }

        void Collect(FrameContext f)
        {
            var her = f.Her;
            float now = Time.time;
            if (target == null || target.Gone)
            {
                Next(0.2f);
                return;
            }
            var at = Sources.NearestPoint(target, her.Position, out _);
            if (Flat(at - her.Position) > PickReach + Slack(target) + 0.5f)
            {
                phase = Phase.Walk; // it rolled
                return;
            }
            f.Hold(at);
            if (now - arrivedAt < Settle || now < nextSwing) return;
            nextSwing = now + 0.6f;
            if (target.Is == Sources.What.Pickable)
            {
                f.Cues.Trigger("pick_up");
                stillUntil = now + PickTakes;
                skip.Add(target.Id); // picked or not, never twice
                Site(target);
                Sources.Pick(target);
                Next(PickTakes); // and what it gives jumps out of it and lands beside it meanwhile
                return;
            }
            switch (Sources.TakeDrop(target, bag, out int stack))
            {
                case Sources.Took.Done:
                    f.Cues.Trigger("pick_up");
                    stillUntil = now + PickTakes;
                    Gathered += stack;
                    if (Gathered >= wanted) Finish(End.done);
                    else Next(PickTakes);
                    break;
                case Sources.Took.Wait:
                    nextSwing = now + 0.2f;
                    if (++ownerWaits > 25) GiveUp(); // another's (it never is, in a world you host alone)
                    break;
                case Sources.Took.BagFull:
                    Finish(End.bag_full);
                    break;
                default:
                    GiveUp(); // gone, or the game would not let it go: never that one again
                    break;
            }
        }

        void Return(FrameContext f, PlayerInfo player)
        {
            if (Time.time < stillUntil)
            {
                f.Hold(f.Her.Position + f.Her.Facing); // the last reach down plays out first
                return;
            }
            var her = f.Her;
            float now = Time.time;
            if (Flat(player.Feet - her.Position) <= BackWithin || ValheimPlayer.Ship != null || ValheimPlayer.Swimming)
            {
                // Back (or you are aboard or in the water: following is the brain's ordinary business).
                phase = Phase.None;
                f.Hold(player.Feet);
                return;
            }
            if (now - returnSince > ReturnFor)
            {
                // Too long on the way (the mesh cannot bring her close): the follower does.
                phase = Phase.None;
                f.Default.Step(f);
                return;
            }
            bool ended = path.Count > 0 && corner >= path.Count;
            if (path.Count == 0 || ended || now - pathAt > 1.5f)
            {
                if (now - pathAt < 0.5f)
                {
                    f.Hold(player.Feet);
                    return;
                }
                // At the end of her way and still not with you (the mesh stops short of where you stand):
                // that counts as a way that failed.
                if (ended) pathFails++;
                pathAt = now;
                if (pathFails >= PathTries || !Navigation.Path(her.Position, player.Feet, path))
                {
                    // No way back on the mesh: the follower brings her (and from far away, beside you).
                    if (pathFails >= PathTries || ++pathFails >= PathTries)
                    {
                        phase = Phase.None;
                        f.Default.Step(f);
                    }
                    else f.Hold(player.Feet);
                    return;
                }
                corner = 1;
            }
            Navigation.Walk(f, path, ref corner, Carrying ? CarryPace : Pace * 1.2f);
        }

        // ---- inside -------------------------------------------------------------------------------------

        /// <summary>
        /// The nearest thing that gives <paramref name="item"/> within <see cref="SearchReach"/> of you and
        /// that she can work now: what lies near her first, then the nearest of all. Null and the refusal
        /// when there is none: nothing gives it here (unknown_target), or her tools cannot (no_tool,
        /// tool_too_weak). <paramref name="broke"/>: her tool broke in the running job; a new job's check
        /// passes false, else one broken axe would refuse every job after it, even what her hands gather.
        /// </summary>
        Source Nearest(Items.Item item, Vector3 player, Vector3 her, HashSet<int> skipped, bool broke, out int tier, out string refusal)
        {
            tier = -1;
            refusal = LinkRefusal.UnknownTarget;
            // What lies on the ground near her first: picking it up beats any chopping (asked for wood beside
            // a heap of it, she went for the log). What fell where she worked in this job before anything
            // else lying there; then any piece of it, but never by a building (what lies in a base is yours).
            var drops = Sources.DropsAround(her, NearReach, item, skipped);
            var lying = Closest(FromSites(new List<Source>(drops)), her);
            if (lying == null && !broke)
                lying = Closest(drops.FindAll(d => !Sources.NearBuildings(d)), her);
            if (lying != null)
            {
                refusal = null;
                return lying;
            }
            // Her tool broke in this job: what fell where she worked is picked up (above), and then she comes
            // back to say so (tool_broken), rather than wander off for what her hands alone can gather.
            if (broke)
            {
                refusal = LinkRefusal.NoTool;
                return null;
            }
            var workable = new List<(Source s, int tier, float d)>();
            bool weak = false, any = false;
            foreach (var s in Sources.Around(player, SearchReach, item, skipped))
            {
                any = true;
                int t = -1;
                if (s.Tool != null)
                {
                    t = bag.BestTier(s.Tool.Value, out _);
                    if (t < 0)
                    {
                        Blocked(s, her);
                        continue;
                    }
                    if (t < s.MinTier)
                    {
                        weak = true;
                        Blocked(s, her);
                        continue;
                    }
                }
                workable.Add((s, t, (s.Body.transform.position - her).sqrMagnitude));
            }
            // The trunk (and its halves) of a tree she felled in this job before anything else near: it is
            // most of the tree's wood, and it rolled away, so its stump is always nearer. As you would chop.
            // Only hers: a trunk left from an earlier job sent her off the other way past nearer trees.
            float logNear = Sources.FelledLogReach * Sources.FelledLogReach;
            bool Felled((Source s, int tier, float d) w) => w.s.Is == Sources.What.Log && w.d <= logNear && NearSite(w.s, logNear);
            workable.Sort((a, b) =>
            {
                bool aLog = Felled(a), bLog = Felled(b);
                return aLog != bLog ? (aLog ? -1 : 1) : a.d.CompareTo(b.d);
            });
            foreach (var w in workable)
            {
                // Nothing near a building: a tree's fall, a log's roll or a rock's breaking would hurt it.
                if (Sources.NearBuildings(w.s)) continue;
                // A piece lying beyond the reach above is still picked up first when it is no more than a
                // short detour farther than the work: a few seconds' walk against half a minute of chopping
                // (from a rock top she ran past a heap of wood to a trunk, then chopped a tree beside it).
                var nearer = Closest(Sources.DropsAround(her, Mathf.Sqrt(w.d) + DropDetour, item, skipped).FindAll(d => !Sources.NearBuildings(d)), her);
                if (nearer != null)
                {
                    refusal = null;
                    return nearer;
                }
                tier = w.tier;
                refusal = null;
                return w.s;
            }
            if (workable.Count == 0 && any)
            {
                refusal = weak ? LinkRefusal.ToolTooWeak : LinkRefusal.NoTool;
                // What she could not work, said once per job in the game's log: what gives an item, and what it
                // takes, is the game's data, and a surprise there is found only this way.
                if (blocked.Count > 0 && saidBlocked.Add(item.Id))
                    PluginLog.Info($"{item.Id} here needs a tool she lacks: {string.Join(", ", blocked)}");
            }
            blocked.Clear();
            return null;
        }

        /// <summary>Only what lies around something she broke or picked in this job.</summary>
        List<Source> FromSites(List<Source> drops)
        {
            float r2 = SiteReach * SiteReach;
            drops.RemoveAll(d =>
            {
                var at = d.Body.transform.position;
                foreach (var s in sites)
                    if ((s - at).sqrMagnitude <= r2) return false;
                return true;
            });
            return drops;
        }

        /// <summary>Whether <paramref name="s"/> lies within the square root of <paramref name="r2"/> of where
        /// she worked in this job.</summary>
        bool NearSite(Source s, float r2)
        {
            var at = s.Body.transform.position;
            foreach (var site in sites)
                if ((site - at).sqrMagnitude <= r2) return true;
            return false;
        }

        /// <summary>Remember where she worked (what falls lies around it).</summary>
        void Site(Source s)
        {
            if (s?.Body == null) return;
            if (sites.Count >= 64) sites.RemoveAt(0);
            sites.Add(s.Body.transform.position);
        }

        readonly List<string> blocked = new List<string>();
        readonly HashSet<string> saidBlocked = new HashSet<string>();

        void Blocked(Source s, Vector3 her)
        {
            if (blocked.Count < 6)
                blocked.Add($"{Sources.PrefabName(s.Body.gameObject)} ({s.Tool} {s.MinTier}, {Flat(s.Body.transform.position - her):0} m)");
        }

        static Source Closest(List<Source> list, Vector3 from)
        {
            Source best = null;
            float bestD = float.MaxValue;
            foreach (var s in list)
            {
                float d = (s.Body.transform.position - from).sqrMagnitude;
                if (d < bestD)
                {
                    bestD = d;
                    best = s;
                }
            }
            return best;
        }

        void Aim(Source s)
        {
            target = s;
            phase = Phase.Walk;
            path.Clear();
            pathFails = 0;
            blowAt = -1;
            pathAt = 0;
            targetSince = Time.time;
        }

        /// <summary>Done with this thing: look for the next after <paramref name="wait"/> seconds.</summary>
        void Next(float wait)
        {
            Drop();
            phase = Phase.Seek;
            seekAt = Time.time + wait;
        }

        /// <summary>She cannot work this one (no way to it, too long at it): never again in this job.</summary>
        void GiveUp()
        {
            if (target != null)
            {
                skip.Add(target.Id);
                if (target.Body != null)
                    PluginLog.Info($"she gives up on {Sources.PrefabName(target.Body.gameObject)} ({target.Is}): {(pathFails >= PathTries ? "no way to it" : "too long at it")}");
                if (pathFails >= PathTries && ++wayless >= WaylessAtMost)
                {
                    PluginLog.Info($"she found no way to {wayless} things in a row: the job ends (no_way)");
                    Finish(End.no_way);
                    return;
                }
            }
            Next(0f);
        }

        /// <summary>The job is over: she walks back to you.</summary>
        void Finish(End why)
        {
            Ended = why;
            PluginLog.Info($"the job ends: {why}, {Gathered} of {wanted} {what?.Id}");
            Over?.Invoke(why, Gathered);
            Drop();
            phase = Phase.Return;
            pathAt = -100;
            returnSince = Time.time;
        }

        void Drop()
        {
            target = null;
            path.Clear();
            pathFails = 0;
            blowAt = -1;
        }

        static float Flat(Vector3 v) => new Vector3(v.x, 0, v.z).magnitude;
    }
}
