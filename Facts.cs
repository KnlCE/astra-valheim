using Astra.Bridge;
using Astra.Sdk;
using BepInEx.Logging;

namespace AstraValheim
{
    /// <summary>
    /// The raw facts her animation set reads, every frame: what is TRUE now ("you swim", "it is
    /// night"), never what she should play. The README's table lists them for pack authors. Events
    /// are cues: <c>player_died</c> when you die (and <c>greet</c> from <see cref="Greeting"/>).
    /// </summary>
    sealed class Facts
    {
        /// <summary>Every fact this plugin sends, declared once at registration.</summary>
        public static readonly string[] Names =
        {
            "swimming", "sitting", "sleeping", "riding", "on_ship", "in_dungeon", "sheltered",
            "threat", "encumbered", "player_dead", "night", "cold", "freezing", "raining",
            // Set by VikingBrain from her jobs: walking back with what she gathered (Work.Carrying), and
            // doing a job you asked for at all, gathering, a fight or guarding (so a pack does not sit
            // her down beside a tree because YOU sat down at home).
            "carrying", "on_job",
            // Set by VikingBrain from her fight: in a fight with a creature now, and bare-handed in it.
            "fighting", "unarmed",
        };

        readonly Greeting greeting;
        readonly ManualLogSource log;
        bool wasDead;
        bool reported;

        public Facts(Greeting greeting, ManualLogSource log)
        {
            this.greeting = greeting;
            this.log = log;
        }

        public static GameIntegration Declare(GameIntegration astra)
        {
            foreach (var name in Names) astra.DeclareParam(name, ParamType.Bool);
            return astra;
        }

        public void Step(FrameContext f)
        {
            if (ValheimPlayer.Local == null)
            {
                wasDead = false;
                greeting.Step(f);
                return;
            }
            ReportMissingOnce();

            bool dead = ValheimPlayer.Dead;
            f.Params
                .Set("swimming", ValheimPlayer.Swimming)
                .Set("sitting", ValheimPlayer.Sitting && !ValheimPlayer.Riding)
                .Set("sleeping", ValheimPlayer.Sleeping)
                .Set("riding", ValheimPlayer.Riding)
                .Set("on_ship", ValheimPlayer.Ship != null)
                .Set("in_dungeon", ValheimPlayer.InDungeon)
                .Set("sheltered", ValheimPlayer.Sheltered)
                .Set("threat", ValheimPlayer.Threatened)
                .Set("encumbered", ValheimPlayer.Encumbered)
                .Set("player_dead", dead)
                .Set("night", ValheimWorld.Night)
                .Set("cold", ValheimWorld.Cold)
                .Set("freezing", ValheimWorld.Freezing)
                .Set("raining", ValheimWorld.Raining);
            if (dead && !wasDead) f.Cues.Trigger("player_died");
            wasDead = dead;

            greeting.Step(f);
        }

        /// <summary>Name, once, every lookup this build of Valheim did not have (a renamed member reads
        /// as its default and quietly stops working: this line is how anyone finds out).</summary>
        void ReportMissingOnce()
        {
            if (reported) return;
            reported = true;
            // The lazy lookups first, so a missing one is in the list.
            ValheimWorld.Probe();
            Greeting.Probe();
            ValheimLink.Probe();
            Items.Probe(log);
            var members = GameType.Missing;
            var methods = Valheim.MissingMethods;
            if (members.Count == 0 && methods.Count == 0)
            {
                log.LogInfo("every Valheim name this plugin reads was found");
                return;
            }
            log.LogWarning("this Valheim build lacks what Astra for Valheim reads (each reads as its default): "
                           + string.Join(", ", members) + (members.Count > 0 && methods.Count > 0 ? ", " : "")
                           + string.Join(", ", methods));
        }
    }
}
