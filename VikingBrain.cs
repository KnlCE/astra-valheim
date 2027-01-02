using Astra.Sdk;
using UnityEngine;

namespace AstraValheim
{
    /// <summary>
    /// How she travels Valheim with you. Every ordinary frame is the foundation's follower (walking the
    /// terrain, stepping around rocks and buildings, appearing beside you after a portal or a dungeon's
    /// door). This brain adds what Valheim asks for:
    /// <list type="bullet">
    /// <item>aboard a ship she rides it: she keeps her place on the deck as it moves, rocks with its
    /// swell and looks at you. She stays aboard through your jumps, while you swim beside it after
    /// falling overboard, and while you wait to respawn;</item>
    /// <item>while you swim she waits where she stands: on the shore, or, with nothing under her, right
    /// where she is (never sinking and reappearing);</item>
    /// <item>while you sit or sleep she stays by you instead of pacing;</item>
    /// <item>when you greet her (<see cref="Greeting"/>) she turns to you;</item>
    /// <item>what her AI asks through Astra Link (<see cref="Orders"/>): wait where she stands, walk up
    /// to you, look at you or at the nearest enemy for a moment, follow again;</item>
    /// <item>her work for you (<see cref="Work"/>): while she gathers, or walks back with it, that is
    /// all she does; and her fights (<see cref="Fight"/>): while she fights, that is all she does;</item>
    /// <item>while a monster near alarms her (<see cref="FrameContext.Alarm"/>) her work waits and she keeps
    /// by you; guarding you, she fights it instead.</item>
    /// </list>
    /// What any of that LOOKS like is her animation set's business (the facts in
    /// <see cref="Facts"/>).
    /// </summary>
    sealed class VikingBrain : IBrain
    {
        /// <summary>Within this distance of a resting player she waits; farther, she walks up first.</summary>
        const float RestingReach = 4f;
        /// <summary>How far beside you she stands when she boards.</summary>
        const float DeckDistance = 1.3f;
        /// <summary>Off the deck for this long (a jump, a wave) and you are still aboard, seconds.</summary>
        const float AboardGrace = 1.5f;
        /// <summary>Swimming within this distance of the ship she is on, she stays aboard, metres.</summary>
        const float OverboardReach = 40f;

        /// <summary>Walking up to you, she stops this close, metres.</summary>
        const float ArriveDistance = 1.6f;
        /// <summary>Her pace walking up to you, metres a second; never past her run (<see cref="Gait.Top"/>):
        /// this walk moves her itself, not by a gait, so nothing else holds it to that.</summary>
        const float WalkSpeed = 2.5f;

        readonly Greeting greeting;
        readonly Orders orders;
        readonly Work work;
        readonly Fight fight;
        readonly Hand hand;
        readonly float heightShare;

        Transform ship;
        Vector3 deckSpot;
        bool aboard;
        bool tilted;
        float lastSeenAboard;

        public VikingBrain(Greeting greeting, Orders orders, Work work, Fight fight, Hand hand, float heightShare)
        {
            this.hand = hand;
            this.greeting = greeting;
            this.orders = orders;
            this.work = work;
            this.fight = fight;
            this.heightShare = heightShare;
        }

        public void Step(FrameContext f)
        {
            orders.Check(ValheimPlayer.Local);
            Decide(f);
            f.Params.Set("carrying", work.Carrying).Set("on_job", work.Active || fight.Active)
                .Set("fighting", fight.Engaged).Set("unarmed", fight.Unarmed);
            // In her hand: her weapon while she fights or guards, else the tool of the thing she works.
            hand.Show(fight.InHand ?? work.Tool);
            var her = f.Her;
            orders.HerPlaced = her.Placed;
            orders.HerPosition = her.Position;
            MapPins.Follow(her.Placed && ValheimPlayer.Local != null, her.Position);
            if (f.Player is PlayerInfo p && p.Height > 0) orders.HerHeight = p.Height * heightShare;
            if (!her.Placed) return;
            orders.Said.Place(her.Position);
            orders.Warned.Place(her.Position);
        }

        void Decide(FrameContext f)
        {
            var her = f.Her;
            if (f.Player == null || !her.Placed)
            {
                // No player (a respawn wait, a loading screen): aboard, she stays on the deck.
                if (her.Placed && StillAboard()) Pin(f, null);
                else
                {
                    Disembark(her);
                    f.Default.Step(f);
                }
                return;
            }
            var player = f.Player.Value;
            // A fight first (guarding with nobody after you, she does her ordinary business below).
            if (fight.Active && fight.Step(f, player))
            {
                Disembark(her);
                return;
            }
            if (work.Active && work.Step(f, player))
            {
                Disembark(her);
                return;
            }
            bool swimming = ValheimPlayer.Swimming;
            bool wary = f.Alarm != null && !swimming && !fight.Active;

            var onShip = ValheimPlayer.Ship;
            if (onShip != null) lastSeenAboard = Time.time;
            else if (StillAboard() && (Time.time - lastSeenAboard < AboardGrace ||
                     swimming && (player.Feet - ship.position).sqrMagnitude < OverboardReach * OverboardReach))
                onShip = ship;
            if (onShip != null && Ride(f, player, onShip)) return;
            Disembark(her);

            if (greeting.Attending)
            {
                f.Hold(player.Feet);
                return;
            }
            if (orders.Looking)
            {
                Wait(f, orders.LookAt.Value);
                return;
            }
            if (orders.Current == Orders.Mode.Stay)
            {
                Wait(f, player.Feet);
                return;
            }
            if (orders.Current == Orders.Mode.Come)
            {
                if (wary && f.Wary())
                {
                    if (orders.ComeExpired) orders.Arrived();
                    return;
                }
                if (orders.ComeExpired || WalkUp(f, player)) orders.Arrived();
                return;
            }
            if (swimming)
            {
                // On the shore she waits under gravity; with nothing under her (open water) she stays
                // exactly where she is, since gravity would sink her and the follower bring her back.
                if (f.GroundBelow(her.Position + Vector3.up * 0.5f, 1.5f, out _)) f.Hold(player.Feet);
                else Stay(f, player.Feet);
                return;
            }
            // A monster near: by you, turned to it, until it is gone.
            if (wary && f.Wary()) return;
            if (ValheimPlayer.Resting && Flat(player.Feet - her.Position) < RestingReach)
            {
                f.Hold(player.Feet);
                return;
            }
            f.Default.Step(f);
        }

        bool StillAboard() => aboard && ship != null;

        /// <summary>Wait where she stands, turned toward <paramref name="lookAt"/>: under gravity on the
        /// ground, exactly where she is with nothing under her (open water).</summary>
        static void Wait(FrameContext f, Vector3 lookAt)
        {
            if (f.GroundBelow(f.Her.Position + Vector3.up * 0.5f, 1.5f, out _)) f.Hold(lookAt);
            else Stay(f, lookAt);
        }

        /// <summary>
        /// One frame of walking up to you. True when she is there, or cannot walk on (a wall, a body or a
        /// ledge in the way): she then follows as usual. Farther than the follower's start she walks
        /// with the follower, which comes to you anyway (and appears beside you from far away).
        /// </summary>
        static bool WalkUp(FrameContext f, PlayerInfo player)
        {
            var her = f.Her;
            var to = player.Feet - her.Position;
            to.y = 0;
            float dist = to.magnitude;
            if (dist <= ArriveDistance) return true;
            if (dist > f.Follow.FollowStart)
            {
                f.Default.Step(f);
                return false;
            }
            var dir = to / dist;
            float step = Mathf.Min(dist - ArriveDistance + 0.05f, Mathf.Min(WalkSpeed, Gait.Top) * f.DeltaTime);
            if (f.Raycast(her.Position + Vector3.up * 0.5f, dir, step + 0.3f, out _) ||
                f.Raycast(her.Position + Vector3.up * 1.2f, dir, step + 0.3f, out _))
                return true;
            var next = her.Position + dir * step;
            if (!f.GroundBelow(next + Vector3.up, 2.5f, out var hit)) return true;
            her.Position = hit.point;
            her.Airborne = false;
            Face(her, dir, f.DeltaTime);
            return false;
        }

        /// <summary>Keep her on the deck of <paramref name="s"/>. False when she cannot board yet (no
        /// room on the deck beside you): the follower carries on until there is.</summary>
        bool Ride(FrameContext f, PlayerInfo player, Transform s)
        {
            var her = f.Her;
            if (!aboard || ship != s)
            {
                Vector3 spot;
                if (OnDeckOf(f, her.Position, s, out var here)) spot = here;
                else if (!f.TrySpotNear(player.Feet, player.Forward, DeckDistance, out spot) || !OnDeckOf(f, spot, s, out spot))
                    return false;
                ship = s;
                deckSpot = s.InverseTransformPoint(spot);
                aboard = true;
                lastSeenAboard = Time.time;
            }
            Pin(f, player.Feet);
            return true;
        }

        /// <summary>Her place on the deck this frame, tilted with the ship, turned toward
        /// <paramref name="lookAt"/> when there is someone to look at.</summary>
        void Pin(FrameContext f, Vector3? lookAt)
        {
            var her = f.Her;
            her.Position = ship.TransformPoint(deckSpot);
            her.Up = ship.up;
            tilted = true;
            her.Airborne = false;
            if (lookAt is Vector3 target) Face(her, Vector3.ProjectOnPlane(target - her.Position, ship.up), f.DeltaTime);
        }

        /// <summary>Stay exactly here, no gravity, turned toward <paramref name="lookAt"/>.</summary>
        static void Stay(FrameContext f, Vector3 lookAt)
        {
            var her = f.Her;
            her.Airborne = false;
            var toward = lookAt - her.Position;
            toward.y = 0;
            Face(her, toward, f.DeltaTime);
        }

        static void Face(Her her, Vector3 toward, float dt)
        {
            if (toward.sqrMagnitude < 0.04f) return;
            her.Facing = Vector3.RotateTowards(her.Facing, toward.normalized, 3f * dt, 0f);
        }

        /// <summary>Whether the ground under <paramref name="point"/> is this ship's deck, and where.</summary>
        static bool OnDeckOf(FrameContext f, Vector3 point, Transform s, out Vector3 deck)
        {
            deck = point;
            if (!f.GroundBelow(point + s.up * 0.6f, 1.6f, out var hit) || hit.collider == null) return false;
            if (!hit.collider.transform.IsChildOf(s)) return false;
            deck = hit.point;
            return true;
        }

        void Disembark(Her her)
        {
            aboard = false;
            ship = null;
            if (tilted)
            {
                her.Up = null;
                tilted = false;
            }
        }

        static float Flat(Vector3 v) => new Vector3(v.x, 0, v.z).magnitude;
    }
}
