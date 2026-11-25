using System;
using System.Collections.Generic;
using System.Reflection;
using Astra.Sdk;

namespace AstraValheim
{
    /// <summary>
    /// How this plugin reaches Valheim's own code: by NAME, at run time (<see cref="GameType"/> for
    /// fields and properties, <see cref="Method0{T}"/> and <see cref="Valheim.Method"/> for methods),
    /// never by compiling against the game's assemblies, so a machine without the game builds it.
    /// Every lookup is verified against an installed game by <c>members.tsv</c> (README, "Check the
    /// game's names"). Nothing here writes to the game: no ZDO, no RPC, no global key.
    /// </summary>
    static class Valheim
    {
        /// <summary>Valheim's game code (it has no Assembly-CSharp).</summary>
        public const string Code = "assembly_valheim";

        /// <summary>Valheim's utility assembly (<c>ZInput</c> lives here).</summary>
        public const string Utils = "assembly_utils";

        /// <summary>
        /// Load Valheim's assemblies before the first <see cref="GameType.Find"/>: a type not found is
        /// cached as missing for good, and nothing guarantees the game had loaded them by the time
        /// this plugin wakes. Loading an assembly the game loads anyway changes nothing.
        /// </summary>
        public static void LoadAssemblies()
        {
            foreach (var name in new[] { Code, Utils })
            {
                try { Assembly.Load(name); }
                catch { /* not this game, or renamed: every lookup then reads as its default */ }
            }
        }

        static readonly List<string> missing = new List<string>();

        /// <summary>Every method lookup that missed, once each (the methods' half of
        /// <see cref="GameType.Missing"/>).</summary>
        public static IReadOnlyList<string> MissingMethods
        {
            get { lock (missing) return missing.ToArray(); }
        }

        internal static void Missed(string what)
        {
            lock (missing)
            {
                if (!missing.Contains(what)) missing.Add(what);
            }
        }

        /// <summary>
        /// A method with exactly these parameter types, public or not, or null (recorded in
        /// <see cref="MissingMethods"/>). For the few calls that take arguments; a parameterless
        /// instance method is a <see cref="Method0{T}"/>.
        /// </summary>
        public static MethodInfo Method(GameType type, string name, bool isStatic, params Type[] parameters)
        {
            MethodInfo m = null;
            try
            {
                var flags = (isStatic ? BindingFlags.Static : BindingFlags.Instance) | BindingFlags.Public | BindingFlags.NonPublic;
                m = type.ClrType?.GetMethod(name, flags, null, parameters, null);
            }
            catch
            {
                m = null;
            }
            if (m == null) Missed("method " + (type.ClrType?.Name ?? "<missing type>") + "." + name);
            return m;
        }

        /// <summary>An instance field, public or not, or null (recorded in <see cref="MissingMethods"/>):
        /// for a value written as well as read, or one of a nested struct (<c>HitData+DamageTypes</c>), which
        /// <see cref="GameType.Member{T}"/> cannot do.</summary>
        public static FieldInfo Field(Type type, string name)
        {
            FieldInfo f = null;
            try
            {
                f = type?.GetField(name, BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
            }
            catch
            {
                f = null;
            }
            if (f == null) Missed("field " + (type?.Name ?? "<missing type>") + "." + name);
            return f;
        }

        public static FieldInfo Field(GameType type, string name) => Field(type.ClrType, name);

        /// <summary>A type declared inside a game type (<c>HitData+DamageTypes</c>), or null (recorded).</summary>
        public static Type Nested(GameType type, string name)
        {
            Type nested = null;
            try
            {
                nested = type.ClrType?.GetNestedType(name, BindingFlags.Public | BindingFlags.NonPublic);
            }
            catch
            {
                nested = null;
            }
            if (nested == null) Missed("type " + (type.ClrType?.Name ?? "<missing type>") + "+" + name);
            return nested;
        }

        /// <summary>Call a method found by <see cref="Method"/>; null, a throw or a wrong result type:
        /// <paramref name="fallback"/>.</summary>
        public static T Call<T>(MethodInfo method, object instance, T fallback, params object[] args)
        {
            if (method == null || (!method.IsStatic && instance == null)) return fallback;
            try
            {
                var r = method.Invoke(instance, args);
                return r is T v ? v : fallback;
            }
            catch
            {
                return fallback;
            }
        }
    }

    /// <summary>
    /// One PARAMETERLESS instance method of a game type, looked up once and invoked per call:
    /// <see cref="GameType"/> reads fields and properties only, and much of Valheim's state is
    /// methods (<c>IsSwimming()</c>, <c>IsAttached()</c>…). Never throws; a missing method reads as the
    /// fallback and is listed once in <see cref="Valheim.MissingMethods"/> (and is a <c>method0</c> row
    /// in <c>members.tsv</c>).
    /// </summary>
    sealed class Method0<T>
    {
        readonly MethodInfo method;

        public Method0(GameType type, string name)
        {
            try
            {
                method = type.ClrType?.GetMethod(name, BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic,
                    null, Type.EmptyTypes, null);
            }
            catch
            {
                method = null;
            }
            if (method != null && !typeof(T).IsAssignableFrom(method.ReturnType)) method = null;
            if (method == null) Valheim.Missed("method " + (type.ClrType?.Name ?? "<missing type>") + "." + name + "()");
        }

        public bool Exists => method != null;

        public T Call(object instance, T fallback = default)
        {
            if (instance == null || method == null) return fallback;
            try
            {
                return method.Invoke(instance, null) is T v ? v : fallback;
            }
            catch
            {
                return fallback;
            }
        }
    }
}
