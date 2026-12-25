using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace ExterminationCrew
{
    /// <summary>The Witchstone's sight. For a while, every live monster on your side of the facility walls (inside if you're
    /// inside, outside if you're out) is drawn with a white glow that shows through walls, wherever it is on the map. Only on this
    /// game: each player who used a Witchstone (or everyone, with Ship Witchstone) sees it on their own screen.
    /// Each visible part of a monster gets a copy that shares its mesh (and bones, so it moves with it) with one see-through white
    /// material that ignores depth. The list is refreshed twice a second: monsters that die, leave, or are on the other side lose
    /// it; new ones get it. Capped per monster and in all.</summary>
    internal static class Sight
    {
        static float until = -1f;
        static readonly Dictionary<EnemyAI, List<GameObject>> glows = new Dictionary<EnemyAI, List<GameObject>>();
        static Material glow;
        static float next;
        const int PerMonster = 16, InAll = 600;
        internal static bool On => until > Time.time;
        internal static float Left => Mathf.Max(0f, until - Time.time);

        internal static void Show(float seconds)
        {
            until = Mathf.Max(until, Time.time + Mathf.Max(1f, seconds));
            next = 0f;
        }

        internal static void Stop() { until = -1f; Clear(); }

        internal static void Tick()
        {
            if (!On) { if (glows.Count > 0) Clear(); return; }
            if (Time.time < next) return;
            next = Time.time + 0.5f;
            var me = GameNetworkManager.Instance?.localPlayerController;
            var rm = RoundManager.Instance;
            if (me == null || rm == null) return;
            var watcher = me.isPlayerDead && me.spectatedPlayerScript != null ? me.spectatedPlayerScript : me;
            bool inside = watcher.isInsideFactory;
            var want = new HashSet<EnemyAI>(rm.SpawnedEnemies.Where(e => e != null && !e.isEnemyDead && e.isOutside != inside && !Traps.Is(e)));
            foreach (var e in glows.Keys.ToList()) if (e == null || !want.Contains(e)) Drop(e);
            int count = glows.Values.Sum(l => l.Count);
            foreach (var e in want)
            {
                if (glows.ContainsKey(e) || count >= InAll) continue;
                var list = Make(e);
                glows[e] = list; count += list.Count;
            }
        }

        static void Clear() { foreach (var e in glows.Keys.ToList()) Drop(e); glows.Clear(); }

        static void Drop(EnemyAI e)
        {
            if (glows.TryGetValue(e, out var l)) foreach (var g in l) if (g != null) Object.Destroy(g);
            glows.Remove(e);
        }

        static List<GameObject> Make(EnemyAI e)
        {
            var made = new List<GameObject>();
            var mat = Glow();
            if (mat == null) return made;
            int radar = LayerMask.NameToLayer("MapRadar");
            foreach (var r in e.GetComponentsInChildren<Renderer>(false))
            {
                if (made.Count >= PerMonster) break;
                if (r == null || !r.enabled || r.gameObject.layer == radar || r.GetComponent<ScanNodeProperties>() != null) continue;
                Material[] mats = Enumerable.Repeat(mat, Mathf.Max(1, r.sharedMaterials.Length)).ToArray();
                if (r is SkinnedMeshRenderer sk && sk.sharedMesh != null)
                {
                    var go = new GameObject("EC glow");
                    go.layer = r.gameObject.layer;
                    go.transform.SetParent(sk.transform.parent, false);
                    go.transform.localPosition = sk.transform.localPosition; go.transform.localRotation = sk.transform.localRotation; go.transform.localScale = sk.transform.localScale;
                    var copy = go.AddComponent<SkinnedMeshRenderer>();
                    copy.sharedMesh = sk.sharedMesh; copy.bones = sk.bones; copy.rootBone = sk.rootBone; copy.sharedMaterials = mats;
                    copy.updateWhenOffscreen = true; copy.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off; copy.receiveShadows = false;
                    made.Add(go);
                }
                else if (r is MeshRenderer)
                {
                    var mf = r.GetComponent<MeshFilter>();
                    if (mf == null || mf.sharedMesh == null) continue;
                    var go = new GameObject("EC glow");
                    go.layer = r.gameObject.layer;
                    go.transform.SetParent(r.transform, false);
                    go.AddComponent<MeshFilter>().sharedMesh = mf.sharedMesh;
                    var copy = go.AddComponent<MeshRenderer>();
                    copy.sharedMaterials = mats; copy.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off; copy.receiveShadows = false;
                    made.Add(go);
                }
            }
            return made;
        }

        /// <summary>White, see-through, drawn over everything (HDRP/Unlit, transparent, depth test Always).</summary>
        static Material Glow()
        {
            if (glow != null) return glow;
            var src = Resources.FindObjectsOfTypeAll<Material>().FirstOrDefault(m => m != null && m.shader != null && m.shader.name == "HDRP/Unlit");
            var shader = src != null ? src.shader : Shader.Find("HDRP/Unlit");
            if (shader == null) { Plugin.Log.LogWarning("Witchstone: no HDRP/Unlit shader found; the glow can't be drawn"); return null; }
            glow = src != null ? new Material(src) : new Material(shader);
            glow.name = "EC witchstone glow";
            var white = new Color(1f, 1f, 1f, 0.35f);
            foreach (var p in new[] { "_UnlitColor", "_BaseColor", "_Color" }) if (glow.HasProperty(p)) glow.SetColor(p, white);
            foreach (var p in new[] { "_UnlitColorMap", "_BaseColorMap", "_MainTex", "_EmissiveColorMap" }) if (glow.HasProperty(p)) glow.SetTexture(p, null);
            try { UnityEngine.Rendering.HighDefinition.HDMaterial.SetSurfaceType(glow, true); } catch { /* a render pipeline without this call: the properties set below do the same job */ }
            foreach (var (p, v) in new[] { ("_SurfaceType", 1f), ("_BlendMode", 0f), ("_ZWrite", 0f), ("_TransparentZWrite", 0f), ("_CullMode", 0f), ("_CullModeForward", 0f), ("_DoubleSidedEnable", 1f) })
                if (glow.HasProperty(p)) glow.SetFloat(p, v);
            try { UnityEngine.Rendering.HighDefinition.HDMaterial.ValidateMaterial(glow); } catch { /* as above: the material works without the validation */ }
            // after the validation (which sets its own depth test): drawn through walls
            foreach (var p in new[] { "_ZTestTransparent", "_ZTestDepthEqualForOpaque", "_ZTestMode" }) if (glow.HasProperty(p)) glow.SetFloat(p, (float)UnityEngine.Rendering.CompareFunction.Always);
            glow.renderQueue = 3100;
            return glow;
        }
    }
}
