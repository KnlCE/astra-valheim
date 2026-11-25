using System.Reflection;
using System.Text;
using Astra.Sdk;
using UnityEngine;

namespace AstraValheim
{
    /// <summary>
    /// A speech bubble over her, on your screen only: Valheim's local NPC text (<c>Chat.SetNpcText</c>,
    /// the one Haldor speaks with) over an empty object of our own with no network view, so nothing of
    /// it reaches the game's world or another player. <see cref="Greeting"/>'s hint and the words her AI
    /// says through Astra Link (<c>say_bubble</c>) each have one.
    /// </summary>
    sealed class Bubble
    {
        static readonly GameType ChatType = GameType.Find("Chat", Valheim.Code);
        static readonly MethodInfo SetNpcText = Valheim.Method(ChatType, "SetNpcText", false,
            typeof(GameObject), typeof(Vector3), typeof(float), typeof(float), typeof(string), typeof(string), typeof(bool));
        static readonly MethodInfo ClearNpcText = Valheim.Method(ChatType, "ClearNpcText", false, typeof(GameObject));

        // An explicit static constructor: these lookups run at first use, after Plugin.Awake has
        // loaded Valheim's assemblies, never earlier (no beforefieldinit).
        static Bubble() { }

        readonly string name;
        GameObject anchor;

        public Bubble(string name) => this.name = name;

        /// <summary>Whether Valheim has the chat this bubble is drawn by.</summary>
        public static bool Available => SetNpcText != null && ChatType.Static<object>("instance") != null;

        /// <summary>Move the bubble's anchor to her feet (the bubble keeps its height over them).</summary>
        public void Place(Vector3 feet)
        {
            if (anchor == null)
            {
                anchor = new GameObject("Astra (" + name + ")") { hideFlags = HideFlags.HideAndDontSave };
                Object.DontDestroyOnLoad(anchor);
            }
            anchor.transform.position = feet;
        }

        /// <summary>Show <paramref name="text"/> at <paramref name="height"/> over the anchor for
        /// <paramref name="seconds"/>. False when the game's chat is not there.</summary>
        public bool Show(string text, float height, float seconds)
        {
            var chat = ChatType.Static<object>("instance");
            if (chat == null || anchor == null || SetNpcText == null) return false;
            Valheim.Call<object>(SetNpcText, chat, null, anchor, Vector3.up * height, 20f, seconds, "", text, false);
            return true;
        }

        public void Clear()
        {
            var chat = ChatType.Static<object>("instance");
            if (chat != null && anchor != null) Valheim.Call<object>(ClearNpcText, chat, null, anchor);
        }

        /// <summary>
        /// Words someone else wrote (her AI's), made safe to show: no rich-text tags (the bubble reads
        /// <c>&lt;size=…&gt;</c> and its kind), no <c>$</c> (the bubble localises <c>$tokens</c> into the
        /// game's own strings, which may carry rich text), no control or format characters (zero-width,
        /// bidi, soft hyphen), spaces collapsed, at most <paramref name="max"/> characters, never half a
        /// surrogate pair. Empty when nothing is left.
        /// </summary>
        public static string Plain(string text, int max)
        {
            if (string.IsNullOrEmpty(text)) return "";
            var sb = new StringBuilder(Mathf.Min(text.Length, max));
            bool space = false;
            foreach (char c in text)
            {
                if (sb.Length >= max) break;
                if (c == '<' || c == '>' || c == '$' || char.GetUnicodeCategory(c) == System.Globalization.UnicodeCategory.Format) continue;
                if (char.IsControl(c) || char.IsWhiteSpace(c))
                {
                    space = sb.Length > 0;
                    continue;
                }
                if (space && sb.Length + 2 > max) break;
                if (space) sb.Append(' ');
                space = false;
                sb.Append(c);
            }
            if (sb.Length > 0 && char.IsHighSurrogate(sb[sb.Length - 1])) sb.Length--;
            return sb.ToString();
        }

        /// <summary>Make every static lookup once, so a name this Valheim build lacks is reported.</summary>
        public static void Probe() => ChatType.Static<object>("instance");
    }
}
