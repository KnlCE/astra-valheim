using UnityEngine;

namespace AstraValheim
{
    /// <summary>
    /// What Astra's AI asked of her through Astra Link (<see cref="ValheimLink"/>), for
    /// <see cref="VikingBrain"/> to carry out, and where she is, for the tools that need it. Main thread
    /// only. Everything here is about HER, on this machine: none of it reaches the game's world.
    /// </summary>
    sealed class Orders
    {
        public enum Mode { Follow, Stay, Come }

        /// <summary>How long she tries to walk up to you before she follows as usual again, seconds.</summary>
        public const float ComeFor = 10f;
        /// <summary>How long she looks at what she was asked to, seconds.</summary>
        public const float LookFor = 4f;
        /// <summary>An order outlives a lost Link session (or her tools switched off) this long, seconds:
        /// long enough for a resume, short enough that she never waits for good.</summary>
        public const float Grace = 10f;

        /// <summary>Whether her AI may still give orders: a live Link session with her tools granted.
        /// Null (no Link at all): never.</summary>
        public System.Func<bool> Allowed;
        float disallowedSince = -1;
        object forPlayer;

        public Mode Current { get; private set; } = Mode.Follow;
        float comeUntil;

        /// <summary>Where she was asked to look, until <see cref="LookUntil"/>; null for nothing.</summary>
        public Vector3? LookAt { get; private set; }
        public float LookUntil { get; private set; }

        /// <summary>Where she stood in the last frame she was drawn, and whether she was placed.</summary>
        public Vector3 HerPosition;
        public bool HerPlaced;
        /// <summary>Her height in the last frame, metres (for a bubble over her head).</summary>
        public float HerHeight = 1.7f;

        /// <summary>The words her AI says over her head (<c>say_bubble</c>); its anchor follows her.</summary>
        public readonly Bubble Said = new Bubble("words");
        /// <summary>Her warning of a monster near her, in the same bubble of the game's.</summary>
        public readonly Bubble Warned = new Bubble("warning");

        /// <summary>A warning stays this long, seconds.</summary>
        const float WarnedFor = 3.5f;

        /// <summary>Shows <paramref name="words"/> over her head; false when the game's chat is not there.</summary>
        public bool Warn(string words) => Warned.Show(words, HerHeight + 0.6f, WarnedFor);

        public void Follow()
        {
            Current = Mode.Follow;
            LookAt = null;
        }

        public void Stay() => Current = Mode.Stay;

        public void Come()
        {
            Current = Mode.Come;
            comeUntil = Time.time + ComeFor;
        }

        public void Look(Vector3 at)
        {
            LookAt = at;
            LookUntil = Time.time + LookFor;
        }

        /// <summary>Walking up to you took too long, or she arrived: she follows as usual again.</summary>
        public void Arrived()
        {
            if (Current == Mode.Come) Current = Mode.Follow;
        }

        public bool ComeExpired => Current == Mode.Come && Time.time > comeUntil;

        public bool Looking => LookAt.HasValue && Time.time < LookUntil;

        /// <summary>A new session in the world: she follows, as at every start.</summary>
        public void Reset()
        {
            Current = Mode.Follow;
            LookAt = null;
            disallowedSince = -1;
        }

        /// <summary>
        /// Every frame she is placed (<see cref="VikingBrain"/>), whether Link is connected or not: an order
        /// is for the Viking it was given with (a respawn or another world starts afresh), and lapses
        /// <see cref="Grace"/> after her AI may no longer give it (Astra closed or restarted, the session
        /// ended, "AI may act" switched off). Without this a "stay" could keep her waiting for good.
        /// </summary>
        public void Check(object localPlayer)
        {
            if (!ReferenceEquals(localPlayer, forPlayer))
            {
                forPlayer = localPlayer;
                Reset();
                return;
            }
            if (Current == Mode.Follow && !Looking)
            {
                disallowedSince = -1;
                return;
            }
            if (Allowed != null && Allowed())
            {
                disallowedSince = -1;
                return;
            }
            if (disallowedSince < 0) disallowedSince = Time.unscaledTime;
            else if (Time.unscaledTime - disallowedSince > Grace) Reset();
        }
    }
}
