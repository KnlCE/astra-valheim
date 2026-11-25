using System;
using System.Collections.Generic;
using System.Reflection;
using Astra.Sdk;
using UnityEngine;

namespace AstraValheim
{
    /// <summary>
    /// Marks her AI puts on your map through Astra Link, for this session only: a pin added with
    /// <c>save = false</c> is never written to your character's map data, so it is never shared through
    /// a cartography table and is gone when you leave the world. Only the pins added here are ever
    /// removed here; yours and the game's are never touched.
    /// </summary>
    static class MapPins
    {
        /// <summary>How many of her pins may stand at once.</summary>
        public const int Max = 32;

        /// <summary>The icons she may use, by the name the schema gives them, and Valheim's
        /// <c>Minimap.PinType</c> for each (the five a player picks from).</summary>
        static readonly Dictionary<string, string> Icons = new Dictionary<string, string>
        {
            ["fire"] = "Icon0",
            ["house"] = "Icon1",
            ["hammer"] = "Icon2",
            ["dot"] = "Icon3",
            ["portal"] = "Icon4",
        };

        static readonly GameType MinimapType = GameType.Find("Minimap", Valheim.Code);
        static readonly Type PinType = MinimapType.ClrType?.GetNestedType("PinType", BindingFlags.Public | BindingFlags.NonPublic);
        static readonly MethodInfo AddPinM = FindAddPin();
        static readonly MethodInfo RemovePinM = FindRemovePin();
        static readonly Member<System.Collections.IList> MapPinList = MinimapType.Member<System.Collections.IList>("m_pins");
        static readonly List<object> pins = new List<object>();

        // An explicit static constructor: these lookups run at first use, after Plugin.Awake has
        // loaded Valheim's assemblies, never earlier (no beforefieldinit).
        static MapPins() { }

        static object Minimap => MinimapType.Static<object>("instance");

        /// <summary>The pins she has on your map now (one you removed by hand is not hers any more).</summary>
        public static int Count
        {
            get
            {
                Prune();
                return pins.Count;
            }
        }

        /// <summary>Forget her pins the map no longer has (you removed one, the world changed).</summary>
        static void Prune()
        {
            var map = Minimap;
            var onMap = map == null ? null : MapPinList.Get(map);
            if (onMap == null) return;
            pins.RemoveAll(p => !onMap.Contains(p));
        }

        public static bool IsIcon(string icon) => icon != null && Icons.ContainsKey(icon);

        /// <summary>Pin <paramref name="label"/> with <paramref name="icon"/> at <paramref name="at"/>. False
        /// when the map is not there, the icon is unknown, or she has <see cref="Max"/> pins already.</summary>
        public static bool Add(Vector3 at, string icon, string label)
        {
            var map = Minimap;
            if (map == null || AddPinM == null || PinType == null || !Icons.TryGetValue(icon ?? "", out var typeName) || Count >= Max)
                return false;
            object type;
            try { type = Enum.Parse(PinType, typeName); }
            catch (ArgumentException) { return false; }
            var ps = AddPinM.GetParameters();
            var args = new object[ps.Length];
            args[0] = at;
            args[1] = type;
            args[2] = label ?? "";
            args[3] = false; // save: never written to the character's map, never shared
            args[4] = false; // isChecked
            for (int i = 5; i < ps.Length; i++) args[i] = Default(ps[i]);
            var pin = Valheim.Call<object>(AddPinM, map, null, args);
            if (pin == null) return false;
            pins.Add(pin);
            return true;
        }

        /// <summary>Remove her newest pin, or all of hers. How many went.</summary>
        public static int Remove(bool all)
        {
            Prune();
            var map = Minimap;
            int removed = 0;
            while (pins.Count > 0)
            {
                var pin = pins[pins.Count - 1];
                pins.RemoveAt(pins.Count - 1);
                if (map != null && RemovePinM != null)
                {
                    Valheim.Call<object>(RemovePinM, map, null, pin);
                    removed++;
                }
                if (!all) break;
            }
            return removed;
        }

        /// <summary>A new world: the old one's pins went with its map.</summary>
        public static void Forget()
        {
            pins.Clear();
            herPin = herMap = null;
        }

        /// <summary><c>AddPin(Vector3, PinType, string, bool save, bool isChecked, …)</c>, whatever follows
        /// those five in this build (an owner id, an author): every later parameter takes its default.</summary>
        static MethodInfo FindAddPin()
        {
            try
            {
                foreach (var m in MinimapType.ClrType?.GetMethods(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic) ?? new MethodInfo[0])
                {
                    if (m.Name != "AddPin") continue;
                    var p = m.GetParameters();
                    if (p.Length >= 5 && p[0].ParameterType == typeof(Vector3) && p[1].ParameterType.IsEnum &&
                        p[2].ParameterType == typeof(string) && p[3].ParameterType == typeof(bool) && p[4].ParameterType == typeof(bool))
                        return m;
                }
            }
            catch
            {
                // a build without it: no pins
            }
            Valheim.Missed("method Minimap.AddPin(Vector3, PinType, string, bool, bool, …)");
            return null;
        }

        static MethodInfo FindRemovePin()
        {
            try
            {
                foreach (var m in MinimapType.ClrType?.GetMethods(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic) ?? new MethodInfo[0])
                {
                    if (m.Name != "RemovePin") continue;
                    var p = m.GetParameters();
                    if (p.Length == 1 && AddPinM != null && p[0].ParameterType == AddPinM.ReturnType) return m;
                }
            }
            catch
            {
                // a build without it: pins stay until the world is left
            }
            Valheim.Missed("method Minimap.RemovePin(PinData)");
            return null;
        }

        static object Default(ParameterInfo p)
        {
            if (p.HasDefaultValue && p.DefaultValue != null && p.DefaultValue != DBNull.Value) return p.DefaultValue;
            return p.ParameterType.IsValueType ? Activator.CreateInstance(p.ParameterType) : null;
        }

        // ---- where she is ---------------------------------------------------------------------------

        static readonly Type PinDataT = MinimapType.ClrType?.GetNestedType("PinData", BindingFlags.Public | BindingFlags.NonPublic);
        static readonly FieldInfo PinPos = Valheim.Field(PinDataT, "m_pos");
        /// <summary>The one pin that shows where she is, and the map it is on (a new world is a new map).</summary>
        static object herPin, herMap;
        static float herPinAt = -100;

        /// <summary>
        /// Every frame (<see cref="VikingBrain"/>): her pin "Astra" on your map and minimap, where she is,
        /// moved twice a second; none while she is not in the world. It is not one of her AI's pins (they
        /// never remove it), and like them it is never saved, never shared.
        /// </summary>
        public static void Follow(bool placed, Vector3 at)
        {
            var map = Minimap;
            if (map == null || !placed)
            {
                Unfollow();
                return;
            }
            if (!ReferenceEquals(map, herMap) || herPin == null || !(MapPinList.Get(map)?.Contains(herPin) ?? false))
            {
                Unfollow();
                herPin = AddHers(map, at);
                herMap = herPin == null ? null : map;
                herPinAt = Time.time;
                return;
            }
            if (Time.time - herPinAt < 0.5f || PinPos == null) return;
            herPinAt = Time.time;
            try { PinPos.SetValue(herPin, at); }
            catch { Unfollow(); }
        }

        static void Unfollow()
        {
            if (herPin != null && herMap != null && RemovePinM != null && ReferenceEquals(herMap, Minimap))
                Valheim.Call<object>(RemovePinM, herMap, null, herPin);
            herPin = herMap = null;
        }

        /// <summary>Her pin: the map's own marker for a companion player (<c>PinType.Player</c>), else a
        /// dot, labelled "Astra".</summary>
        static object AddHers(object map, Vector3 at)
        {
            if (AddPinM == null || PinType == null) return null;
            object type;
            try { type = Enum.Parse(PinType, Enum.IsDefined(PinType, "Player") ? "Player" : "Icon3"); }
            catch (ArgumentException) { return null; }
            var ps = AddPinM.GetParameters();
            var args = new object[ps.Length];
            args[0] = at;
            args[1] = type;
            args[2] = "Astra";
            args[3] = false; // save: never
            args[4] = false;
            for (int i = 5; i < ps.Length; i++) args[i] = Default(ps[i]);
            return Valheim.Call<object>(AddPinM, map, null, args);
        }

        /// <summary>Make every static lookup once, so a name this Valheim build lacks is reported.</summary>
        public static void Probe()
        {
            _ = Minimap;
            if (PinPos == null) Valheim.Missed("field Minimap.PinData.m_pos");
        }
    }
}
