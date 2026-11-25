using System;
using System.Globalization;
using Astra.Sdk;
using BepInEx.Configuration;
using BepInEx.Logging;
using UnityEngine;

namespace AstraValheim
{
    /// <summary>
    /// What is in her right hand: the LOOK of the tool or weapon of her own bag she works or fights with
    /// (<see cref="Work.Tool"/>, <see cref="Fight.InHand"/>), drawn by Valheim beside her picture and placed
    /// at her <c>rightHand</c> bone in every picture of her (the foundation's <c>HoldItem</c>, engine bone
    /// stream), so it moves with her arm.
    /// <para>
    /// The look is a copy of the item prefab's <c>attach</c> child, the very model Valheim hangs in your
    /// Viking's hand, with every collider, rigidbody and script taken off: it is a picture, nothing in the
    /// world touches it, and nobody else sees it (it is no network object). It is made once per kind of
    /// item and destroyed when her hand is empty.
    /// </para>
    /// <para>
    /// Her bones are hers, not a Viking's: the grip (where the handle sits in her palm, and how it is
    /// turned) is <c>[Hand] Grip</c> and <c>[Hand] GripTurn</c> in this plugin's config, in her hand
    /// bone's frame (at rest her bones' axes are her body's own: +Y up, +Z her facing, +X her left).
    /// </para>
    /// </summary>
    sealed class Hand
    {
        public const string Bone = "rightHand";

        readonly GameIntegration astra;
        readonly ConfigEntry<string> grip, gripTurn;
        readonly ManualLogSource log;
        HeldItem held;
        GameObject heldPrefab;
        bool saidNoLook;

        public Hand(GameIntegration astra, ConfigFile config, ManualLogSource log)
        {
            this.astra = astra;
            this.log = log;
            grip = config.Bind("Hand", "Grip", "-0.08,-0.02,0",
                "Where the handle of what she holds sits, in metres in her right hand bone's frame (x,y,z; at rest +X is her left, +Y up, +Z her facing).");
            gripTurn = config.Bind("Hand", "GripTurn", "0,180,0",
                "How what she holds is turned in her right hand bone's frame, in degrees (x,y,z Euler angles, Unity's order).");
            astra.UseBones(Bone);
        }

        /// <summary>Put <paramref name="item"/> (an <c>ItemDrop.ItemData</c> of her bag) in her hand, or empty it
        /// (null). Called every frame; a look is made only when the kind of item changes.</summary>
        public void Show(object item)
        {
            var prefab = HerBag.PrefabOf(item);
            if (prefab == heldPrefab && (prefab == null || held != null))
            {
                if (held != null)
                {
                    held.GripPosition = Vector(grip.Value, held.GripPosition);
                    held.GripRotation = Quaternion.Euler(Vector(gripTurn.Value, held.GripRotation.eulerAngles));
                }
                return;
            }
            Empty();
            heldPrefab = prefab;
            if (prefab == null) return;
            var attach = Find(prefab.transform, "attach");
            if (attach == null)
            {
                if (!saidNoLook) log.LogInfo($"'{prefab.name}' has no 'attach' look: nothing is drawn in her hand for it");
                saidNoLook = true;
                return;
            }
            var look = UnityEngine.Object.Instantiate(attach.gameObject);
            look.name = "Astra's hand: " + prefab.name;
            Strip(look);
            held = astra.HoldItem(look, Bone, Vector(grip.Value, Vector3.zero), Quaternion.Euler(Vector(gripTurn.Value, Vector3.zero)));
        }

        /// <summary>Her hand is empty: the look is let go and destroyed.</summary>
        public void Empty()
        {
            heldPrefab = null;
            if (held == null) return;
            var look = held.Item;
            held.Release();
            held = null;
            if (look != null) UnityEngine.Object.Destroy(look);
        }

        /// <summary>Only the look: no collider (nothing may bump into it), no rigidbody, no script of the game.</summary>
        static void Strip(GameObject look)
        {
            foreach (var c in look.GetComponentsInChildren<Collider>(true)) UnityEngine.Object.DestroyImmediate(c);
            foreach (var r in look.GetComponentsInChildren<Rigidbody>(true)) UnityEngine.Object.DestroyImmediate(r);
            foreach (var b in look.GetComponentsInChildren<MonoBehaviour>(true)) UnityEngine.Object.DestroyImmediate(b);
        }

        static Transform Find(Transform t, string name)
        {
            if (t.name == name) return t;
            for (int i = 0; i < t.childCount; i++)
            {
                var found = Find(t.GetChild(i), name);
                if (found != null) return found;
            }
            return null;
        }

        /// <summary>"x,y,z" in the invariant culture, else <paramref name="otherwise"/>.</summary>
        static Vector3 Vector(string text, Vector3 otherwise)
        {
            var parts = (text ?? "").Split(',');
            if (parts.Length != 3) return otherwise;
            var v = new float[3];
            for (int i = 0; i < 3; i++)
                if (!float.TryParse(parts[i].Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out v[i]) || float.IsNaN(v[i]) || float.IsInfinity(v[i]))
                    return otherwise;
            return new Vector3(v[0], v[1], v[2]);
        }
    }
}
