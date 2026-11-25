using System;
using System.Reflection;
using Astra.Sdk;
using UnityEngine;

namespace AstraValheim
{
    /// <summary>
    /// Talking to her, on your screen only. Look at her from close by, while she stands, and a hint
    /// appears over her head, in Valheim's own speech-bubble style; press the game's Use key and she turns to you and
    /// her animation set gets the token <c>greet</c>. You speak to her through Astra itself (its chat,
    /// voice key or wake word), never through this key. Nothing of this reaches the game's world or
    /// another player: the hint is a <see cref="Bubble"/>.
    /// </summary>
    sealed class Greeting
    {
        /// <summary>How close you stand to talk to her, metres between your feet and hers.</summary>
        const float Reach = 3.5f;
        /// <summary>How far from the line through her body (feet to head) your aim may pass, metres:
        /// about her half-width, plus a little.</summary>
        const float AimRadius = 0.45f;
        /// <summary>The same once the hint shows: the aim may stray further before it goes, so the hint
        /// does not flicker at the edge of her.</summary>
        const float KeepRadius = 0.75f;
        /// <summary>How long she stays turned to you after you greet her, seconds.</summary>
        const float Attention = 3f;
        /// <summary>Her height when the player's is unknown, metres.</summary>
        const float DefaultHeight = 1.7f;
        /// <summary>A look counts once your aim has rested on her this long, seconds: the crosshair
        /// passing over her as you turn, while she runs after you, is no look (found in the game,
        /// 2026-11-17: the hint flashed).</summary>
        const float Dwell = 0.3f;
        /// <summary>Faster than this, metres a second, she is on her way (following you): not yet someone
        /// to talk to.</summary>
        const float Busy = 1.2f;

        static readonly GameType ZInputType = GameType.Find("ZInput", Valheim.Utils);
        static readonly MethodInfo GetButtonDown = Valheim.Method(ZInputType, "GetButtonDown", true, typeof(string));
        static readonly GameType LocalizationType = GameType.Find("Localization", Valheim.Utils);
        static readonly MethodInfo Localize = Valheim.Method(LocalizationType, "Localize", false, typeof(string));

        // An explicit static constructor: these lookups run at first use, after Plugin.Awake has
        // loaded Valheim's assemblies, never earlier (no beforefieldinit).
        static Greeting() { }

        readonly float heightShare;
        readonly Bubble hint = new Bubble("hint");
        bool hinted;
        float attentionUntil;
        float lookSince = -1;
        Vector3 lastHer;
        bool herSeen;
        float herSpeed;

        /// <param name="heightShare">Her height as a share of the player's (the integration's
        /// <c>MatchPlayerHeight</c>), to know how tall the body you aim at is.</param>
        public Greeting(float heightShare) => this.heightShare = heightShare;

        /// <summary>She is turned to you because you just greeted her.</summary>
        public bool Attending => Time.time < attentionUntil;

        public void Step(FrameContext f)
        {
            var her = f.Her;
            if (f.Player == null || !her.Placed || f.Camera == null)
            {
                herSeen = false;
                lookSince = -1;
                Unhint();
                return;
            }
            // Her pace over the ground, smoothed; a jump of metres in a frame is her appearing beside you.
            float dt = Mathf.Max(f.DeltaTime, 1e-4f);
            var moved = her.Position - lastHer;
            moved.y = 0;
            float speed = herSeen && moved.magnitude < 3f ? moved.magnitude / dt : 0f;
            herSpeed = herSeen ? Mathf.Lerp(herSpeed, speed, 1 - Mathf.Exp(-dt * 8f)) : 0f;
            lastHer = her.Position;
            herSeen = true;
            var player = f.Player.Value;
            float herHeight = (player.Height > 0 ? player.Height * heightShare : DefaultHeight);

            bool close = (her.Position - player.Feet).sqrMagnitude < Reach * Reach;
            // Your aim is the camera's forward ray (Valheim's crosshair). It must pass through her body,
            // taken as the segment from her feet to the top of her head: one point on her chest was a
            // target a hand wide seen from behind the player (found in the game, 2026-11-16).
            var cam = f.Camera.transform;
            float miss = RayToSegment(cam.position, cam.forward,
                her.Position + Vector3.up * 0.1f, her.Position + Vector3.up * herHeight);
            bool aimed = miss < (hinted ? KeepRadius : AimRadius);
            // Only when the game itself would take a Use press and has nothing of its own under it.
            // Never while held by something (a helm, a chair, a saddle): Use is how you let go of it.
            // And not while she runs after you: the hint and Use wait until she is (nearly) still.
            bool looking = close && aimed && herSpeed < Busy && ValheimPlayer.TakesInput && ValheimPlayer.Hovered == null
                           && !ValheimPlayer.Attached;

            if (!looking)
            {
                lookSince = -1;
                Unhint();
                return;
            }
            if (lookSince < 0) lookSince = Time.time;
            // Use counts only once the look does (the hint shows then): a press while the crosshair
            // merely passes over her is the game's own.
            if (!hinted && Time.time - lookSince < Dwell) return;
            hint.Place(her.Position);
            if (UsePressed())
            {
                attentionUntil = Time.time + Attention;
                f.Cues.Trigger("greet");
                Unhint();
                hinted = true; // no hint again until you look away and back
                return;
            }
            if (!hinted)
            {
                hint.Show(Hint(), herHeight + 0.35f, 60f);
                hinted = true;
            }
        }

        /// <summary>
        /// The shortest distance between the ray from <paramref name="origin"/> along the unit
        /// <paramref name="dir"/> and the segment <paramref name="a"/>–<paramref name="b"/>; infinity
        /// when the segment's closest point lies behind the ray's origin (she is behind the camera).
        /// </summary>
        internal static float RayToSegment(Vector3 origin, Vector3 dir, Vector3 a, Vector3 b)
        {
            var u = b - a;
            var w = origin - a;
            float uu = Vector3.Dot(u, u);
            // The closest points of the two infinite lines, then the segment's clamped to its range and
            // the ray's solved again from it, and the segment's once more from that.
            float s = 0f;
            if (uu > 1e-6f)
            {
                float ud = Vector3.Dot(u, dir);
                float denom = uu - ud * ud; // dir is a unit vector
                if (denom > 1e-6f) s = Mathf.Clamp01((Vector3.Dot(u, w) - ud * Vector3.Dot(dir, w)) / denom);
            }
            float t = Vector3.Dot(a + u * s - origin, dir);
            if (t <= 0f) return float.PositiveInfinity;
            if (uu > 1e-6f) s = Mathf.Clamp01(Vector3.Dot(origin + dir * t - a, u) / uu);
            return Vector3.Distance(origin + dir * t, a + u * s);
        }

        static bool UsePressed()
        {
            return Valheim.Call(GetButtonDown, null, false, "Use") || Valheim.Call(GetButtonDown, null, false, "JoyUse");
        }

        static string Hint()
        {
            var localization = LocalizationType.Static<object>("instance");
            var key = Valheim.Call<string>(Localize, localization, null, "[<color=yellow><b>$KEY_Use</b></color>]");
            return (string.IsNullOrEmpty(key) || key.Contains("$KEY_Use") ? "[E]" : key) + " Astra";
        }

        /// <summary>Make every static lookup this class does once, so a name this Valheim build lacks
        /// is in <see cref="GameType.Missing"/> before it is reported.</summary>
        public static void Probe()
        {
            Bubble.Probe();
            LocalizationType.Static<object>("instance");
        }

        void Unhint()
        {
            if (!hinted) return;
            hinted = false;
            hint.Clear();
        }
    }
}
