using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using Astra.Sdk;
using BepInEx;
using BepInEx.Logging;
using UnityEngine;

namespace AstraValheim
{
    /// <summary>
    /// A DEVELOPER's tool, never a player's: the game's own data written out once, for the knowledge
    /// base her game agent reads (<c>astra/knowledge/</c>, built by <c>tools/make-knowledge.py</c>). It
    /// runs only when the file <c>BepInEx/config/astra-valheim.dump</c> exists, once you are in a world,
    /// and deletes that file: a player never has it. It writes <c>BepInEx/astra-valheim-game-data.json</c>:
    /// the items, recipes, build pieces, creatures and what they drop, the bosses' altars, what spawns
    /// in which biome, and every name in the game's language and in English. It only reads (and, for
    /// the English names, sets the game's language for a moment and puts it back).
    /// </summary>
    static class GameData
    {
        static readonly string Flag = Path.Combine(Paths.ConfigPath, "astra-valheim.dump");
        static readonly string Out = Path.Combine(Paths.BepInExRootPath, "astra-valheim-game-data.json");
        static float nextLook;

        /// <summary>The prefab components worth writing, by type name (subclasses count).</summary>
        static readonly string[] PrefabParts =
        {
            "Character", "CharacterDrop", "MineRock", "MineRock5", "Destructible", "DropOnDestroyed", "TreeBase",
            "TreeLog", "Pickable", "OfferingBowl", "Tameable", "Procreation", "Plant", "Smelter", "Fermenter",
            "CookingStation", "CraftingStation", "StationExtension", "Fireplace", "Bed", "Beehive", "SapCollector",
        };

        static readonly HashSet<string> tokens = new HashSet<string>();

        public static void Update(ManualLogSource log)
        {
            if (Time.unscaledTime < nextLook) return;
            nextLook = Time.unscaledTime + 2f;
            if (!File.Exists(Flag) || ValheimPlayer.Local == null) return;
            try
            {
                File.Delete(Flag);
                var started = DateTime.Now;
                File.WriteAllText(Out, Dump(log), new UTF8Encoding(false));
                log.LogInfo($"game data written to {Out} ({new FileInfo(Out).Length} bytes, {(DateTime.Now - started).TotalSeconds:0.0} s)");
            }
            catch (Exception e)
            {
                log.LogWarning("game data: " + e);
            }
        }

        static string Dump(ManualLogSource log)
        {
            tokens.Clear();
            var sb = new StringBuilder(1 << 22);
            sb.Append("{\n\"game\": ").Append(Str(GameVersion())).Append(",\n");
            Section(sb, log, "items", () => Items());
            Section(sb, log, "recipes", () => List(Static("ObjectDB", "instance"), "m_recipes").Cast<object>().Select(r => Obj(r, 0)));
            Section(sb, log, "pieces", () => Pieces());
            Section(sb, log, "prefabs", () => Prefabs());
            Section(sb, log, "spawns", () => Spawns());
            Section(sb, log, "vegetation", () => List(Static("ZoneSystem", "instance"), "m_vegetation").Cast<object>().Select(v => Obj(v, 1)));
            Section(sb, log, "locations", () => List(Static("ZoneSystem", "instance"), "m_locations").Cast<object>().Select(v => Obj(v, 1)));
            sb.Append("\"tokens\": ").Append(Names(log)).Append("\n}\n");
            return sb.ToString();
        }

        /// <summary>Valheim's own version string (<c>Version.CurrentVersion</c>), or "?".</summary>
        static string GameVersion()
        {
            try
            {
                var v = T("Version")?.GetProperty("CurrentVersion", BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic)?.GetValue(null, null);
                return v?.ToString() ?? "?";
            }
            catch
            {
                return "?";
            }
        }

        static void Section(StringBuilder sb, ManualLogSource log, string name, Func<IEnumerable<string>> rows)
        {
            sb.Append('"').Append(name).Append("\": [");
            int n = 0;
            try
            {
                foreach (var r in rows())
                {
                    if (r == null) continue;
                    sb.Append(n++ == 0 ? "\n  " : ",\n  ").Append(r);
                }
            }
            catch (Exception e)
            {
                log.LogWarning($"game data: {name} stopped after {n}: {e.Message}");
            }
            sb.Append("\n],\n");
            log.LogInfo($"game data: {n} {name}");
        }

        // ---- the sections ---------------------------------------------------------------------------

        static IEnumerable<string> Items()
        {
            foreach (var go in List(Static("ObjectDB", "instance"), "m_items").OfType<GameObject>())
            {
                if (go == null) continue;
                var drop = Part(go, "ItemDrop");
                var data = drop == null ? null : Field(drop, "m_itemData");
                var shared = data == null ? null : Field(data, "m_shared");
                if (shared == null) continue;
                yield return "{\"prefab\": " + Str(go.name) + ", \"shared\": " + Obj(shared, 0) + "}";
            }
        }

        static IEnumerable<string> Pieces()
        {
            var seen = new HashSet<string>();
            foreach (var go in List(Static("ObjectDB", "instance"), "m_items").OfType<GameObject>())
            {
                var drop = go == null ? null : Part(go, "ItemDrop");
                var shared = drop == null ? null : Field(Field(drop, "m_itemData"), "m_shared");
                var table = shared == null ? null : Field(shared, "m_buildPieces") as Component;
                if (table == null) continue;
                foreach (var p in List(table, "m_pieces").OfType<GameObject>())
                {
                    if (p == null || !seen.Add(p.name)) continue;
                    yield return "{\"prefab\": " + Str(p.name) + ", \"tool\": " + Str(go.name) + ", \"parts\": " + Parts(p) + "}";
                }
            }
        }

        static IEnumerable<string> Prefabs()
        {
            foreach (var go in List(Static("ZNetScene", "instance"), "m_prefabs").OfType<GameObject>())
            {
                if (go == null) continue;
                string parts = Parts(go);
                if (parts == "{}") continue;
                yield return "{\"prefab\": " + Str(go.name) + ", \"parts\": " + parts + "}";
            }
        }

        static IEnumerable<string> Spawns()
        {
            var lists = Resources.FindObjectsOfTypeAll(T("SpawnSystemList") ?? typeof(void));
            var seen = new HashSet<int>();
            foreach (var l in lists)
            {
                if (l == null || !seen.Add(l.GetInstanceID())) continue;
                foreach (var s in List(l, "m_spawners").Cast<object>())
                    yield return "{\"list\": " + Str(((UnityEngine.Object)l).name) + ", \"spawn\": " + Obj(s, 0) + "}";
            }
        }

        static string Parts(GameObject go)
        {
            var sb = new StringBuilder("{");
            int n = 0;
            foreach (var name in PrefabParts)
            {
                var t = T(name);
                if (t == null) continue;
                var c = go.GetComponent(t);
                if (c == null) continue;
                sb.Append(n++ == 0 ? "" : ", ").Append(Str(name)).Append(": ").Append(Obj(c, 0));
            }
            var piece = T("Piece") is Type pt ? go.GetComponent(pt) : null;
            if (piece != null) sb.Append(n++ == 0 ? "" : ", ").Append("\"Piece\": ").Append(Obj(piece, 0));
            return sb.Append('}').ToString();
        }

        // ---- names in two languages ------------------------------------------------------------------

        static string Names(ManualLogSource log)
        {
            var locT = T("Localization");
            var loc = locT?.GetProperty("instance", BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic)?.GetValue(null, null);
            var localize = locT?.GetMethods(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)
                .FirstOrDefault(m => m.Name == "Localize" && m.GetParameters().Length == 1 && m.GetParameters()[0].ParameterType == typeof(string));
            var setup = locT?.GetMethods(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)
                .FirstOrDefault(m => m.Name == "SetupLanguage" && m.GetParameters().Length == 1 && m.GetParameters()[0].ParameterType == typeof(string));
            var selected = locT?.GetMethod("GetSelectedLanguage", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
            if (loc == null || localize == null) return "{}";
            string lang = selected?.Invoke(loc, null) as string ?? "?";
            var mine = tokens.ToDictionary(t => t, t => localize.Invoke(loc, new object[] { t }) as string);
            Dictionary<string, string> english = null;
            if (setup != null && lang != "English")
            {
                try
                {
                    setup.Invoke(loc, new object[] { "English" });
                    english = tokens.ToDictionary(t => t, t => localize.Invoke(loc, new object[] { t }) as string);
                }
                catch (Exception e)
                {
                    log.LogWarning("game data: no English names: " + e.Message);
                }
                finally
                {
                    setup.Invoke(loc, new object[] { lang });
                }
            }
            var sb = new StringBuilder("{\"language\": " + Str(lang));
            foreach (var t in tokens.OrderBy(t => t, StringComparer.Ordinal))
            {
                sb.Append(",\n  ").Append(Str(t)).Append(": {\"here\": ").Append(Str(mine[t]));
                if (english != null) sb.Append(", \"en\": ").Append(Str(english[t]));
                sb.Append('}');
            }
            return sb.Append('}').ToString();
        }

        // ---- reading anything ------------------------------------------------------------------------

        // A drop table sits three deep (a component, its DropTable, the list of its drops).
        const int Depth = 3;

        static string Obj(object o, int depth)
        {
            if (o == null) return "null";
            var sb = new StringBuilder("{");
            int n = 0;
            for (var t = o.GetType(); t != null && t != typeof(object) && t != typeof(MonoBehaviour) && t != typeof(Component)
                 && t != typeof(Behaviour) && t != typeof(UnityEngine.Object) && t != typeof(ValueType); t = t.BaseType)
            {
                foreach (var f in t.GetFields(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly))
                {
                    if (Skip(f)) continue;
                    object v;
                    try { v = f.GetValue(o); }
                    catch { continue; }
                    string s = Value(v, depth);
                    if (s == null) continue;
                    sb.Append(n++ == 0 ? "" : ", ").Append(Str(f.Name)).Append(": ").Append(s);
                }
            }
            return sb.Append('}').ToString();
        }

        static bool Skip(FieldInfo f)
        {
            var t = f.FieldType;
            if (typeof(Delegate).IsAssignableFrom(t) || f.Name.Contains("<")) return true;
            string n = t.Name;
            return n.Contains("Effect") || n == "ZNetView" || n == "AnimationCurve" || n == "Material" || n == "Sprite"
                   || n == "Texture2D" || n == "AudioClip" || n == "Mesh" || n == "Renderer" || n == "MeshRenderer"
                   || n == "Transform" || n == "Animator" || n == "Rigidbody" || n == "Collider";
        }

        static string Value(object v, int depth)
        {
            switch (v)
            {
                case null: return null;
                case string s:
                    if (s.StartsWith("$")) tokens.Add(s);
                    return Str(s);
                case bool b: return b ? "true" : "false";
                case Enum e: return Str(e.ToString());
                case float x: return float.IsNaN(x) || float.IsInfinity(x) ? null : x.ToString("R", CultureInfo.InvariantCulture);
                case double x: return double.IsNaN(x) || double.IsInfinity(x) ? null : x.ToString("R", CultureInfo.InvariantCulture);
                case int _: case long _: case short _: case byte _: case uint _:
                    return Convert.ToString(v, CultureInfo.InvariantCulture);
                case UnityEngine.Object u:
                    return u == null ? null : Str(u is Component c ? c.gameObject.name : u.name);
                case IDictionary _: return null;
                case IList list:
                    if (depth >= Depth) return null;
                    var sb = new StringBuilder("[");
                    int n = 0;
                    foreach (var item in list)
                    {
                        if (n >= 300) break;
                        string s2 = Value(item, depth + 1);
                        if (s2 == null) continue;
                        sb.Append(n++ == 0 ? "" : ", ").Append(s2);
                    }
                    return sb.Append(']').ToString();
            }
            var type = v.GetType();
            if (type.Assembly.GetName().Name != Valheim.Code || depth >= Depth) return null;
            return Obj(v, depth + 1);
        }

        static string Str(string s)
        {
            if (s == null) return "null";
            var sb = new StringBuilder("\"");
            foreach (char c in s)
            {
                switch (c)
                {
                    case '"': sb.Append("\\\""); break;
                    case '\\': sb.Append("\\\\"); break;
                    case '\n': sb.Append("\\n"); break;
                    case '\r': sb.Append("\\r"); break;
                    case '\t': sb.Append("\\t"); break;
                    default:
                        if (c < 0x20) sb.Append("\\u").Append(((int)c).ToString("x4"));
                        else sb.Append(c);
                        break;
                }
            }
            return sb.Append('"').ToString();
        }

        static object Static(string type, string member)
        {
            var t = T(type);
            if (t == null) return null;
            const BindingFlags all = BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic;
            return t.GetProperty(member, all)?.GetValue(null, null) ?? t.GetField(member, all)?.GetValue(null)
                   ?? t.GetField("s_" + member, all)?.GetValue(null) ?? t.GetField("m_" + member, all)?.GetValue(null);
        }

        static object Field(object o, string name)
        {
            if (o == null) return null;
            for (var t = o.GetType(); t != null; t = t.BaseType)
            {
                var f = t.GetField(name, BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly);
                if (f != null) return f.GetValue(o);
            }
            return null;
        }

        static IList List(object o, string name) => Field(o, name) as IList ?? new object[0];

        static Component Part(GameObject go, string type) => T(type) is Type t ? go.GetComponent(t) : null;

        static Type T(string name) => GameType.Find(name, Valheim.Code).ClrType;
    }
}
