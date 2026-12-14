// SPDX-License-Identifier: MIT
using System;
using System.Collections.Generic;
using System.Reflection;
using Astra.Sdk;
using UnityEngine;

namespace AstraValheim
{
    /// <summary>
    /// Her way across Valheim when she works away from you: the game's own navigation mesh
    /// (<c>Pathfinding</c>, the one its creatures walk), read by name at run time. It reaches only as far as
    /// the world around you is loaded (a hundred metres or so): beyond that the game builds no mesh, and she
    /// never goes there. Read-only: asking for a path changes nothing in the world.
    /// </summary>
    static class Navigation
    {
        static readonly GameType PathfindingT = GameType.Find("Pathfinding", Valheim.Code);
        static readonly Type AgentTypeT = Valheim.Nested(PathfindingT, "AgentType");
        static readonly MethodInfo GetPathM = AgentTypeT == null ? null
            : Valheim.Method(PathfindingT, "GetPath", false, typeof(Vector3), typeof(Vector3), typeof(List<Vector3>), AgentTypeT,
                typeof(bool), typeof(bool), typeof(bool));
        /// <summary>A Viking-sized walker that never swims (she waits on the shore when you swim, too).</summary>
        static readonly object Walker = Agent("HumanoidNoSwim");

        // An explicit static constructor: these lookups run at first use, after Plugin.Awake has loaded
        // Valheim's assemblies, never earlier (no beforefieldinit).
        static Navigation() { }

        public static bool Works => GetPathM != null && Walker != null;

        /// <summary>
        /// A whole path on the mesh from <paramref name="from"/> to the walkable spot nearest
        /// <paramref name="to"/>, into <paramref name="path"/> (corners, the first is where she stands). False
        /// when there is none yet: the game builds the mesh around both ends when asked, a little later, so
        /// the first ask in a new place often fails and the next succeeds.
        /// </summary>
        public static bool Path(Vector3 from, Vector3 to, List<Vector3> path)
        {
            path.Clear();
            var pf = PathfindingT.Static<object>("instance");
            if (pf == null || !Works) return false;
            if (Ask(pf, from, to, path)) return true;
            // She may stand off the mesh (a rock's top, beside you on it): the way starts where the mesh is
            // near her, around her and below her, and she walks (or drops) there first.
            foreach (float r in StartRings)
                for (int i = 0; i < StartDirections; i++)
                {
                    float a = i * (2f * Mathf.PI / StartDirections);
                    var start = from + new Vector3(Mathf.Cos(a) * r, -r, Mathf.Sin(a) * r);
                    if (!Ask(pf, start, to, path)) continue;
                    path.Insert(0, from);
                    return true;
                }
            path.Clear();
            return false;
        }

        /// <summary>How far from her (metres, also as far down) a way may start when none starts where she
        /// stands, and in how many directions it is looked for.</summary>
        static readonly float[] StartRings = { 2.5f, 5f };
        const int StartDirections = 8;

        static bool Ask(object pf, Vector3 from, Vector3 to, List<Vector3> path)
        {
            path.Clear();
            return Valheim.Call(GetPathM, pf, false, from, to, path, Walker, true, true, false) && path.Count > 0;
        }

        // Her gait (the SDK's Gait: a person's speed-up, stop and turn), one for her whatever she walks for:
        // from a job back to you she carries on the step she was in, not from standing. After a frame nothing
        // here stepped her (she stood in reach, the follower had her), she sets off from standing again.
        static Gait gait;
        static int steppedAt = -10;

        /// <summary>A corner on the way is passed within this, metres: her gait turns in an arc and need not
        /// touch it.</summary>
        const float PassWithin = 0.4f;

        /// <summary>Walk her along <paramref name="path"/> from corner <paramref name="corner"/> at
        /// <paramref name="pace"/> metres a second this frame, by her gait (<see cref="Gait"/>: she picks up
        /// speed, slows before each corner as much as its turn needs and into a stop at the path's end): feet on the ground, facing her
        /// way. <paramref name="corner"/> reaches the path's length once she stands at its end. She is not a
        /// body in the game's physics: the path is what keeps her out of walls and water.</summary>
        public static void Walk(FrameContext f, List<Vector3> path, ref int corner, float pace)
        {
            var her = f.Her;
            var at = her.Position;
            Continue(her);
            while (corner < path.Count - 1 && Passed(path, corner, at)) corner++;
            if (corner >= path.Count)
            {
                gait.Stop();
                return;
            }
            var c = path[corner];
            bool last = corner == path.Count - 1;
            var step = gait.Walk(at, c, last ? pace : CornerPace(at, c, path[corner + 1], pace), f.DeltaTime, stopThere: last);
            var p = at + step;
            float d = Flat(c - at);
            if (d > 1e-3f) p.y = Mathf.Lerp(at.y, c.y, Mathf.Clamp01(step.magnitude / d));
            if (last && Flat(c - p) <= Gait.ArrivedWithin && gait.Speed < 0.2f) corner = path.Count;
            Place(f, p, gait.Speed > 0.05f ? gait.Direction : new Vector3(c.x - p.x, 0, c.z - p.z));
        }

        /// <summary>One frame straight toward <paramref name="to"/> (a few metres, where the mesh has no
        /// path yet: a creature that moves faster than its path is made) by her gait, slowing into a stop
        /// there; she stops at a wall or a ledge.</summary>
        public static void Straight(FrameContext f, Vector3 to, float pace)
        {
            var her = f.Her;
            var at = her.Position;
            Continue(her);
            var step = gait.Walk(at, to, pace, f.DeltaTime, stopThere: true);
            float s = step.magnitude;
            if (s > 1e-4f)
            {
                var dir = step / s;
                if (f.Raycast(at + Vector3.up * 0.5f, dir, s + 0.3f, out _) ||
                    f.Raycast(at + Vector3.up * 1.2f, dir, s + 0.3f, out _) ||
                    !f.GroundBelow(at + step + Vector3.up * 1.5f, 3f, out _))
                {
                    gait.Stop();
                    f.Hold(to);
                    return;
                }
            }
            else if (Flat(to - at) <= Gait.ArrivedWithin) return;
            Place(f, at + step, gait.Speed > 0.05f ? gait.Direction : new Vector3(to.x - at.x, 0, to.z - at.z));
        }

        /// <summary>The pace she may keep toward corner <paramref name="c"/> of a path that turns on to
        /// <paramref name="next"/> there: her gait turns in an arc, so a fast turn would swing her a metre off
        /// the path, through the doorpost or the tree the corner goes round. She slows so that she can take
        /// the turn by the corner: about 3 m/s where it goes on straight, 0.5 m/s at a turn back.</summary>
        static float CornerPace(Vector3 at, Vector3 c, Vector3 next, float pace)
        {
            var inWay = new Vector3(c.x - at.x, 0, c.z - at.z);
            var outWay = new Vector3(next.x - c.x, 0, next.z - c.z);
            if (inWay.sqrMagnitude < 1e-6f || outWay.sqrMagnitude < 1e-6f) return pace;
            float cosTurn = Vector3.Dot(inWay.normalized, outWay.normalized);
            float k = (1 + cosTurn) / 2;
            float turnSpeed = 0.5f + 2.5f * k * k;
            float a = gait.ArriveSpeed(inWay.magnitude);
            return Mathf.Min(pace, Mathf.Sqrt(a * a + turnSpeed * turnSpeed));
        }

        static void Continue(Her her)
        {
            int frame = Time.frameCount;
            if (frame != steppedAt && frame != steppedAt + 1) gait = Gait.Standing(her.Facing);
            steppedAt = frame;
        }

        /// <summary>Corner <paramref name="i"/> is behind her: within <see cref="PassWithin"/>, or gone past
        /// along the leg into it (within a metre: her arc swung round it).</summary>
        static bool Passed(List<Vector3> path, int i, Vector3 at)
        {
            var c = path[i];
            float d = Flat(c - at);
            if (d < PassWithin) return true;
            if (i == 0 || d > 1f) return false;
            var prev = path[i - 1];
            return (at.x - c.x) * (c.x - prev.x) + (at.z - c.z) * (c.z - prev.z) > 0;
        }

        static float Flat(Vector3 v) => new Vector3(v.x, 0, v.z).magnitude;

        static void Place(FrameContext f, Vector3 p, Vector3 dir)
        {
            var her = f.Her;
            if (f.GroundBelow(p + Vector3.up * 1.5f, 3f, out var hit)) p = hit.point;
            her.Position = p;
            her.Airborne = false;
            if (dir.sqrMagnitude > 0.0001f) her.Facing = Vector3.RotateTowards(her.Facing, dir, 6f * f.DeltaTime, 0f);
        }

        static object Agent(string name)
        {
            if (AgentTypeT == null) return null;
            try
            {
                return Enum.Parse(AgentTypeT, name);
            }
            catch
            {
                Valheim.Missed("Pathfinding+AgentType." + name);
                return null;
            }
        }

        /// <summary>Make every lookup once, so a name this Valheim build lacks is reported.</summary>
        public static void Probe() => _ = Works;
    }
}
