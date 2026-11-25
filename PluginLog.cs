using BepInEx.Logging;

namespace AstraValheim
{
    /// <summary>
    /// What this plugin writes in BepInEx's log from where it has no plugin logger at hand. Valheim turns
    /// Unity's own log off in its release builds, so <c>UnityEngine.Debug.Log</c> never reaches the file:
    /// every line of ours goes through a BepInEx log source instead.
    /// </summary>
    static class PluginLog
    {
        static readonly ManualLogSource log = Logger.CreateLogSource("Astra for Valheim");

        public static void Info(string text) => log.LogInfo(text);

        public static void Warn(string text) => log.LogWarning(text);
    }
}
