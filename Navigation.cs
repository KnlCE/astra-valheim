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

        /// <summary>Walk her along <paramref name="path"/> from corner <paramref name="corner"/> at
        /// <paramref name="pace"/> metres a second this frame: feet on the ground, facing her way. She is not
        /// a body in the game's physics: the path is what keeps her out of walls and water.</summary>
        public static void Walk(FrameContext f, List<Vector3> path, ref int corner, float pace)
        {
            var her = f.Her;
            var p = her.Position;
            float left = pace * f.DeltaTime;
            var dir = Vector3.zero;
            while (left > 0 && corner < path.Count)
            {
                var c = path[corner];
                var flat = new Vector3(c.x - p.x, 0, c.z - p.z);
                float d = flat.magnitude;
                if (d <= left)
                {
                    p = c;
                    left -= d;
                    corner++;
                    if (d > 0.001f) dir = flat / d;
                }
                else
                {
                    dir = flat / d;
                    p += dir * left;
                    p.y = Mathf.Lerp(p.y, c.y, left / d);
                    left = 0;
                }
            }
            Place(f, p, dir);
        }

        /// <summary>One frame straight toward <paramref name="to"/> (a few metres, where the mesh has no
        /// path yet: a creature that moves faster than its path is made), stopping at a wall or a ledge.</summary>
        public static void Straight(FrameContext f, Vector3 to, float pace)
        {
            var her = f.Her;
            var flat = to - her.Position;
            flat.y = 0;
            float d = flat.magnitude;
            if (d < 0.05f) return;
            var dir = flat / d;
            float step = Mathf.Min(d, pace * f.DeltaTime);
            if (f.Raycast(her.Position + Vector3.up * 0.5f, dir, step + 0.3f, out _) ||
                f.Raycast(her.Position + Vector3.up * 1.2f, dir, step + 0.3f, out _))
            {
                f.Hold(to);
                return;
            }
            var next = her.Position + dir * step;
            if (!f.GroundBelow(next + Vector3.up * 1.5f, 3f, out _))
            {
                f.Hold(to);
                return;
            }
            Place(f, next, dir);
        }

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
