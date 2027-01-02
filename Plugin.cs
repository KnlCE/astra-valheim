using Astra.Sdk;
using BepInEx;

namespace AstraValheim
{
    /// <summary>
    /// Astra for Valheim. The Astra foundation already draws her inside the game; this plugin makes
    /// her a Viking's companion:
    /// <list type="bullet">
    /// <item>she accompanies YOUR Viking (<c>Player.m_localPlayer</c>), never another player's, and
    /// only you see her: nothing here touches the world, the network or another player's game;</item>
    /// <item>she is a little shorter than you, walks Valheim's terrain and buildings, and rides your
    /// ship with you (<see cref="VikingBrain"/>);</item>
    /// <item>she is lit by Valheim's sun and moon, and seen through Valheim's own camera;</item>
    /// <item>look at her and press Use: she turns to you (<see cref="Greeting"/>);</item>
    /// <item>her animation set gets raw facts (<see cref="Facts"/>): swimming, sitting, on a ship,
    /// night, cold, rain…; what they look like is the set's business;</item>
    /// <item>with Astra Link (when Astra started the game with it, and only what you switched on), her
    /// AI may ask her to wait, come or look, show words over her, mark your map for this session and
    /// read how you are doing; it hears when you fall, die or beat a boss (<see cref="ValheimLink"/>);</item>
    /// <item>when you ask, in a world you play alone, she keeps her own bag, takes and gives you items, and
    /// gathers what you name, off on her own if she must (<see cref="HerBag"/>, <see cref="Work"/>), and
    /// fights for you or guards you (<see cref="Fight"/>), with the tool or weapon of her bag in her
    /// hand (<see cref="Hand"/>).</item>
    /// </list>
    /// </summary>
    [BepInPlugin(MyPluginInfo.PLUGIN_GUID, MyPluginInfo.PLUGIN_NAME, MyPluginInfo.PLUGIN_VERSION)]
    [BepInDependency(AstraSdk.Guid, AstraSdk.Dependency)]
    public sealed class Plugin : BaseUnityPlugin
    {
        /// <summary>Her height as a share of your Viking's standing height.</summary>
        const float HeightShare = 0.92f;

        /// <summary>The floor of her light's band (<see cref="GameIntegration.UseLook"/>): the dimmest she gets.</summary>
        const float LookFloor = 0.05f;

        /// <summary>Her light's straight line (<see cref="GameIntegration.UseLook"/>): her level per unit of
        /// Valheim's light, so its night dims her as far as it dims the world; 0 = the engine's curve.</summary>
        const float LookSlope = 0.42f;

        ValheimLink valheimLink;

        void Awake()
        {
            Valheim.LoadAssemblies();
            var astra = Facts.Declare(AstraSdk.Register(MyPluginInfo.PLUGIN_GUID, "Valheim"));
            astra.Defaults.MatchPlayerHeight = HeightShare;
            // What Valheim itself walks on (the game's own ground mask, minus non-solid pieces).
            astra.Defaults.GroundLayers = "Default,static_solid,Default_small,piece,terrain,vehicle";
            // Vikings sprint, ride and sail: let her fall a little further behind before she appears.
            astra.Defaults.TeleportDistance = 40f;
            // The floor and the slope below were set by the picture as Valheim shows it, its image effects in it:
            // her light following the effects too (foundation 0.11.6) would count them twice.
            astra.Defaults.MatchEffects = false;
            astra.UsePlayer(_ => ValheimPlayer.Locate());
            astra.UseCamera(() => ValheimWorld.Camera);
            if (ValheimWorld.KnowsTheSun) astra.UseSun(() => ValheimWorld.Sun);
            // Her light follows Valheim's: the floor of the band it is held in, and a straight line from it
            // (UseLook) instead of the engine's curve, which kept her nearly as bright at night as by day.
            var lookFloor = Config.Bind("Look", "Floor", LookFloor,
                "How dim Astra gets in Valheim's darkness (0.05-0.40; the engine's own floor is 0.20). Read again while you play.");
            var lookSlope = Config.Bind("Look", "Slope", LookSlope,
                "How her light follows Valheim's: her brightness per unit of the world's light, a straight line from the floor " +
                "(0.05-2.0), so the night dims her as much as it dims the world; 0 = the engine's curve. Read again while you play.");
            void Look()
            {
                if (lookSlope.Value > 0f) astra.UseLook(lookFloor.Value, 1.40f, lookSlope.Value);
                else astra.UseLook(lookFloor.Value);
            }
            Look();
            lookFloor.SettingChanged += (sender, args) => Look();
            lookSlope.SettingChanged += (sender, args) => Look();
            var greeting = new Greeting(HeightShare);
            var orders = new Orders();
            var bag = new HerBag();
            var work = new Work(bag);
            var fight = new Fight(bag);
            // Her weapon or tool in her right hand, at her hand bone in each picture of her (Hand).
            var hand = new Hand(astra, Config, Logger);
            astra.UseBrain(new VikingBrain(greeting, orders, work, fight, hand, HeightShare));
            // A monster near her that she sees: she warns you once and keeps by you until it is gone (the
            // foundation's rule, the same in every game). In a fight of hers there is nothing to warn of.
            astra.UseMonsters(list => { if (!fight.Engaged) Enemies.List(list, ValheimPlayer.Local); }, orders.Warn);
            astra.OnFrame(new Facts(greeting, Logger).Step);
            valheimLink = new ValheimLink(astra, orders, bag, work, fight, Logger);
            Logger.LogInfo("Astra will travel Valheim with you");
        }

        /// <summary>When this plugin's config file was last read, and when to look at it again.</summary>
        System.DateTime configRead;
        float nextConfigLook;

        void Update()
        {
            // A developer's tool, off unless BepInEx/config/astra-valheim.dump exists (GameData).
            GameData.Update(Logger);
            ReadConfigAgainIfChanged();
        }

        /// <summary>A change to this plugin's config file (the grip of what she holds, tuned while you
        /// play) is read again within a second, with no restart: BepInEx reads it only at start.</summary>
        void ReadConfigAgainIfChanged()
        {
            float now = UnityEngine.Time.unscaledTime;
            if (now < nextConfigLook) return;
            nextConfigLook = now + 1f;
            try
            {
                var written = System.IO.File.GetLastWriteTimeUtc(Config.ConfigFilePath);
                if (configRead == default) { configRead = written; return; }
                if (written == configRead) return;
                configRead = written;
                Config.Reload();
                Logger.LogInfo("Config file changed: read again");
            }
            catch (System.Exception e)
            {
                Logger.LogWarning($"Config file not read again: {e.Message}");
            }
        }

        void OnApplicationQuit() => valheimLink?.Quit();
    }
}
