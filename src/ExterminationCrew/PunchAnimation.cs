using GameNetcodeStuff;
using HarmonyLib;
using UnityEngine;

namespace ExterminationCrew
{
    /// <summary>How a punch from Extermination Crew's own fists looks (`Punching/Animation`).</summary>
    public enum PunchLook
    {
        /// <summary>Extermination Crew's own jab and cross, posed in code.</summary>
        Own,
        /// <summary>The game's own throw animation.</summary>
        VanillaThrow,
        /// <summary>No animation: only the hit.</summary>
        None,
    }

    /// <summary>Extermination Crew's own punch animation, made here in code (nothing from another mod, no emote library).
    /// A boxing guard, a left jab and a right cross, in turn. Each frame of a punch, right after the player's own LateUpdate (so
    /// after the animator), the arm bones are turned on top of whatever pose the animator gave them:
    /// - the upper arm and forearm are aimed along directions in the player's space (right, up, forward), so the pose doesn't
    ///   depend on the rig's bone axes. Guard: elbow down and a little forward, forearm up and in, fist near the chin. Jab: the
    ///   lead (left) arm straight out, a little inward. Cross: the rear (right) arm straight out across the middle.
    /// - the fist turns over at full reach (60 degrees about the forearm), the punching shoulder rolls 12 degrees forward and the
    ///   chest turns with the punch (9 degrees for a jab, 22 for a cross; never on your own body, which carries the camera).
    /// - it blends in over 0.08 s, the punch reaches full length at 30% of the punch time and comes back to guard by its end
    ///   (so Quick Hands speeds it up), the guard stays 0.2 s for the next punch, then it blends out over 0.15 s.
    /// Both the body others see and your own first-person arms (`thisPlayerModelArms`) move. A bone the animator didn't write
    /// since our last frame is put back first, so nothing adds up. No allocations per frame.</summary>
    internal static class PunchAnimation
    {
        const float BlendIn = 0.08f, BlendOut = 0.15f, Linger = 0.2f, Hold = 0.45f;
        /// <summary>The share of the punch time at which the fist is at full reach: the hit lands then (Punching.Land).</summary>
        internal const float Reach = 0.3f;
        const float JabTwist = 9f, CrossTwist = 22f, ShoulderRoll = 12f, FistTurn = 60f, FirstPersonLift = 0.3f;
        static readonly string[] Names = { "spine.002", "spine.003", "shoulder.L", "shoulder.R", "arm.L_upper", "arm.R_upper", "arm.L_lower", "arm.R_lower", "hand.L", "hand.R" };
        const int Spine2 = 0, Spine3 = 1, ShoulderL = 2, ShoulderR = 3, UpperL = 4, UpperR = 5, LowerL = 6, LowerR = 7, HandL = 8, HandR = 9;

        sealed class Rig
        {
            internal readonly Transform[] b = new Transform[10];
            readonly Quaternion[] was = new Quaternion[10], wrote = new Quaternion[10];
            bool dirty;

            internal bool Find(SkinnedMeshRenderer r)
            {
                for (int i = 0; i < b.Length; i++) b[i] = null;
                dirty = false;
                if (r == null || r.bones == null) return false;
                foreach (var t in r.bones)
                    if (t != null)
                        for (int i = 0; i < Names.Length; i++) if (b[i] == null && t.name == Names[i]) { b[i] = t; break; }
                for (int i = UpperL; i <= HandR; i++) if (b[i] == null) return false;
                return true;
            }

            internal bool Ok => b[UpperL] != null && b[UpperR] != null && b[LowerL] != null && b[LowerR] != null && b[HandL] != null && b[HandR] != null;

            /// <summary>Puts back what we turned last frame, on any bone the animator hasn't written since.</summary>
            internal void Undo()
            {
                if (!dirty) return;
                dirty = false;
                for (int i = 0; i < b.Length; i++)
                {
                    var t = b[i];
                    if (t != null && t.localRotation == wrote[i]) t.localRotation = was[i];
                }
            }

            internal void Save() { for (int i = 0; i < b.Length; i++) if (b[i] != null) was[i] = b[i].localRotation; }
            internal void Mark() { for (int i = 0; i < b.Length; i++) if (b[i] != null) wrote[i] = b[i].localRotation; dirty = true; }
        }

        sealed class State
        {
            internal PlayerControllerB p;
            internal readonly Rig body = new Rig(), arms = new Rig();
            internal bool bodyOk, armsOk, live, right;
            internal float start, length, w;
        }

        static State[] states = new State[0];

        internal static void Start(Harmony harmony) =>
            // Patched because the arm has to be posed after the game's animator has posed the body for this frame.
            harmony.Patch(AccessTools.Method(typeof(PlayerControllerB), "LateUpdate"), postfix: new HarmonyMethod(typeof(PunchAnimation), nameof(After)));

        internal static void Clear() { for (int i = 0; i < states.Length; i++) if (states[i] != null) { states[i].live = false; states[i].p = null; } }

        /// <summary>A punch starts on this player's body (any player's, on this game).</summary>
        internal static void Play(PlayerControllerB p, bool right)
        {
            if (p == null) return;
            int id = (int)p.playerClientId;
            if (id < 0 || id > 255) return;
            if (id >= states.Length) System.Array.Resize(ref states, id + 1);
            var s = states[id] ?? (states[id] = new State());
            if (!ReferenceEquals(s.p, p) || s.bodyOk && !s.body.Ok || s.armsOk && !s.arms.Ok)
            {
                if (s.live) { s.body.Undo(); s.arms.Undo(); }
                s.p = p;
                s.bodyOk = s.body.Find(p.thisPlayerModel);
                s.armsOk = s.arms.Find(p.thisPlayerModelArms);
                s.w = 0f;
            }
            s.start = Time.time;
            s.length = Mathf.Max(0.05f, Punching.Seconds);
            s.right = right;
            s.live = s.bodyOk || s.armsOk;
        }

        static void After(PlayerControllerB __instance)
        {
            int id = (int)__instance.playerClientId;
            if ((uint)id >= (uint)states.Length) return;
            var s = states[id];
            if (s == null || !s.live || !ReferenceEquals(s.p, __instance)) return;
            try { Step(s); }
            catch (System.Exception e) { s.live = false; Plugin.Log.LogWarning("Punch animation stopped: " + e.Message); }
        }

        static void Step(State s)
        {
            var p = s.p;
            s.body.Undo(); s.arms.Undo();
            if (s.bodyOk && !s.body.Ok || s.armsOk && !s.arms.Ok) { s.live = false; return; }
            float now = Time.time;
            bool stop = p.isPlayerDead || !p.isPlayerControlled || p.isHoldingObject || p.inSpecialInteractAnimation || p.isClimbingLadder;
            bool on = !stop && now < s.start + s.length + Linger;
            if (stop) s.w = 0f;
            else s.w = Mathf.MoveTowards(s.w, on ? 1f : 0f, Time.deltaTime / (on ? BlendIn : BlendOut));
            if (s.w <= 0f && !on) { s.live = false; return; }
            float k = Extend((now - s.start) / s.length);
            bool mine = p.IsOwner && (!p.IsServer || p.isHostPlayerObject);
            if (s.bodyOk) Pose(s.body, p.transform, s.right, k, s.w, false, !mine);
            if (s.armsOk && mine && p.gameplayCamera != null) Pose(s.arms, p.gameplayCamera.transform, s.right, k, s.w, true, true);
        }

        /// <summary>0 at guard, 1 at full reach: out fast (ease out) by 30% of the punch, held to 45%, back to guard (smooth) by its end.</summary>
        static float Extend(float u)
        {
            if (u <= 0f || u >= 1f) return 0f;
            if (u < Reach) { float x = 1f - u / Reach; return 1f - x * x; }
            if (u < Hold) return 1f;
            float y = (u - Hold) / (1f - Hold);
            return 1f - y * y * (3f - 2f * y);
        }

        static void Pose(Rig r, Transform space, bool right, float k, float w, bool firstPerson, bool twist)
        {
            r.Save();
            var up = space.up;
            if (twist)
            {
                float yaw = (right ? -CrossTwist : JabTwist) * k * w;
                Turn(r.b[Spine2], up, yaw * 0.4f);
                Turn(r.b[Spine3], up, yaw * 0.6f);
            }
            Turn(right ? r.b[ShoulderR] : r.b[ShoulderL], up, (right ? -ShoulderRoll : ShoulderRoll) * k * w);
            Arm(r, space, UpperL, LowerL, HandL, -1f, !right ? k : 0f, false, w, firstPerson);
            Arm(r, space, UpperR, LowerR, HandR, 1f, right ? k : 0f, true, w, firstPerson);
            r.Mark();
        }

        /// <summary>One arm: directions in the player's space (x right, y up, z forward), m = 1 for the right arm, -1 for the left.</summary>
        static void Arm(Rig r, Transform space, int iu, int il, int ih, float m, float k, bool cross, float w, bool firstPerson)
        {
            Transform upper = r.b[iu], lower = r.b[il], hand = r.b[ih];
            var guardUpper = new Vector3(0.15f * m, -0.8f, 0.55f);
            var guardLower = new Vector3(-0.3f * m, 0.75f, 0.6f);
            var outUpper = cross ? new Vector3(-0.25f * m, 0.05f, 1f) : new Vector3(-0.1f * m, 0.05f, 1f);
            var outLower = cross ? new Vector3(-0.3f * m, 0.08f, 1f) : new Vector3(-0.12f * m, 0.08f, 1f);
            var du = Vector3.LerpUnclamped(guardUpper, outUpper, k);
            var dl = Vector3.LerpUnclamped(guardLower, outLower, k);
            if (firstPerson) { du.y += FirstPersonLift * k; dl.y += FirstPersonLift * k; }   // the punch lands in the middle of the view
            Aim(upper, lower, space.TransformDirection(du), w);
            Aim(lower, hand, space.TransformDirection(dl), w);
            if (k > 0f) Turn(hand, hand.position - lower.position, -FistTurn * m * k * w);
        }

        static void Aim(Transform bone, Transform child, Vector3 to, float w)
        {
            var from = child.position - bone.position;
            if (from.sqrMagnitude < 1e-8f) return;
            bone.rotation = Quaternion.Slerp(Quaternion.identity, Quaternion.FromToRotation(from, to), w) * bone.rotation;
        }

        static void Turn(Transform t, Vector3 axis, float degrees)
        {
            if (t == null || degrees == 0f || axis.sqrMagnitude < 1e-8f) return;
            t.rotation = Quaternion.AngleAxis(degrees, axis) * t.rotation;
        }
    }
}
