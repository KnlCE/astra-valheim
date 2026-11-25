using System.Reflection;
using Astra.Sdk;
using UnityEngine;

namespace AstraValheim
{
    /// <summary>The world around your Viking: the camera, the sun, the time of day and the weather.
    /// Read-only, by name (<see cref="Valheim"/>).</summary>
    static class ValheimWorld
    {
        static readonly GameType GameCameraType = GameType.Find("GameCamera", Valheim.Code);
        static readonly GameType EnvManType = GameType.Find("EnvMan", Valheim.Code);

        static readonly Member<Camera> CameraMember = GameCameraType.Member<Camera>("m_camera");
        static readonly Member<Light> DirLight = EnvManType.Member<Light>("m_dirLight");
        // What Astra Link tells her AI (ValheimLink).
        static readonly Member<float> DayFractionMember = EnvManType.Member<float>("m_smoothDayFraction");
        static readonly Member<long> DayLengthMember = EnvManType.Member<long>("m_dayLengthSec");
        static readonly Member<object> CurrentEnv = EnvManType.Member<object>("m_currentEnv");
        static readonly GameType EnvSetupType = GameType.Find("EnvSetup", Valheim.Code);
        static readonly Member<string> EnvName = EnvSetupType.Member<string>("m_name");
        static readonly Method0<int> GetDayM = new Method0<int>(EnvManType, "GetDay");
        static readonly GameType ZoneSystemType = GameType.Find("ZoneSystem", Valheim.Code);
        static readonly MethodInfo GetGlobalKeyM = Valheim.Method(ZoneSystemType, "GetGlobalKey", false, typeof(string));
        static readonly GameType ZNetType = GameType.Find("ZNet", Valheim.Code);
        static readonly GameType GameClassType = GameType.Find("Game", Valheim.Code);
        static readonly MethodInfo IsPausedM = Valheim.Method(GameClassType, "IsPaused", true);
        static readonly GameType MenuType = GameType.Find("Menu", Valheim.Code);
        static readonly MethodInfo MenuVisibleM = Valheim.Method(MenuType, "IsVisible", true);

        // An explicit static constructor: these lookups run at first use, after Plugin.Awake has
        // loaded Valheim's assemblies, never earlier (no beforefieldinit).
        static ValheimWorld() { }

        /// <summary>The camera you play through (<c>GameCamera.instance</c>), else Unity's main one.</summary>
        public static Camera Camera
        {
            get
            {
                var cam = CameraMember.Get(GameCameraType.Static<object>("instance"));
                return cam != null ? cam : Camera.main;
            }
        }

        /// <summary>Whether this build has the sun where this plugin looks for it; otherwise the
        /// foundation's own choice (the scene's brightest directional light) stays.</summary>
        public static bool KnowsTheSun => EnvManType.Exists && DirLight.Exists;

        /// <summary>The sun and moon light (<c>EnvMan.m_dirLight</c>), or null outside a world.</summary>
        public static Light Sun => DirLight.Get(EnvManType.Static<object>("instance"));

        // EnvMan keeps its verdicts for the current frame in statics (what EnvMan.IsNight() and its
        // siblings return): read them directly, no method call.
        public static bool Night => EnvManType.Static<bool>("s_isNight");
        public static bool Cold => EnvManType.Static<bool>("s_isCold");
        public static bool Freezing => EnvManType.Static<bool>("s_isFreezing");
        public static bool Raining => EnvManType.Static<bool>("s_isWet");

        static object Env => EnvManType.Static<object>("instance");

        /// <summary>A world is loaded (single player, hosting or joined): not the main menu.</summary>
        public static bool InWorld => ZNetType.Static<object>("instance") != null;

        static readonly Method0<bool> IsServerM = new Method0<bool>(ZNetType, "IsServer");
        static readonly Method0<bool> IsDedicatedM = new Method0<bool>(ZNetType, "IsDedicated");
        static readonly Method0<int> NrOfPlayersM = new Method0<int>(ZNetType, "GetNrOfPlayers");

        /// <summary>
        /// You are alone in this world: your own game hosts it (single player, or a world you opened with
        /// nobody else in it) and no other player is in it. What her AI may change in the world, it may change
        /// only then (AstraPlugins <c>link-v1.md</c> §5, "Actions in the game"). False on someone else's
        /// server, on a dedicated one, and whenever it cannot be told.
        /// </summary>
        public static bool Alone
        {
            get
            {
                var znet = ZNetType.Static<object>("instance");
                if (znet == null || !IsServerM.Exists || !NrOfPlayersM.Exists) return false;
                if (!IsServerM.Call(znet) || IsDedicatedM.Call(znet)) return false;
                int players = NrOfPlayersM.Call(znet, int.MaxValue);
                return players >= 0 && players <= 1;
            }
        }

        /// <summary>The game is paused (the menu in single player).</summary>
        public static bool Paused => Valheim.Call(IsPausedM, null, false);

        /// <summary>The game's menu is open (Esc).</summary>
        public static bool MenuOpen => Valheim.Call(MenuVisibleM, null, false);

        /// <summary>The time of day, 0..1 (Valheim's night is before 0.25 and after 0.75); NaN outside a world.</summary>
        public static float DayFraction => Env == null ? float.NaN : DayFractionMember.Get(Env, float.NaN);

        /// <summary>How long one Valheim day lasts, in real seconds (1800 by default); 0 when unknown.</summary>
        public static float DayLengthSeconds => Env == null ? 0 : DayLengthMember.Get(Env);

        /// <summary>The day the world is on (the number the game shows on waking), 0 when unknown.</summary>
        public static int Day => GetDayM.Call(Env);

        /// <summary>The name of the environment the weather is in now (<c>EnvSetup.m_name</c>:
        /// "Clear", "Rain", "ThunderStorm"…), or null.</summary>
        public static string Weather
        {
            get
            {
                var env = Env;
                return env == null ? null : EnvName.Get(CurrentEnv.Get(env));
            }
        }

        /// <summary>Whether the world has the global key <paramref name="key"/> (a boss defeated:
        /// <c>defeated_eikthyr</c>…). Read only: nothing here ever sets one.</summary>
        public static bool HasGlobalKey(string key)
        {
            var zones = ZoneSystemType.Static<object>("instance");
            return zones != null && Valheim.Call(GetGlobalKeyM, zones, false, key);
        }

        /// <summary>Make every lookup above once, so a name this Valheim build lacks is in
        /// <see cref="GameType.Missing"/> before it is reported.</summary>
        public static void Probe()
        {
            _ = Camera;
            _ = Sun;
            _ = Night | Cold | Freezing | Raining;
            _ = DayFraction + DayLengthSeconds + Day;
            _ = Weather;
            _ = HasGlobalKey("defeated_eikthyr");
            _ = InWorld | Paused | MenuOpen;
        }
    }
}
