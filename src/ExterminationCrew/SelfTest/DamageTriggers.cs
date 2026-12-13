using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using GameNetcodeStuff;
using UnityEngine;

namespace ExterminationCrew
{
    /// <summary>Debug builds only. Queue item 26.4 (2026-12-13): the 36 monsters that didn't attack in the first damage test
    /// (test-logs/2026-12-12-damage-test) each get the trigger their own code waits for, so their hits can be measured against
    /// monsters.json. Grouped by what sets them off:
    ///   seen    - being looked at, or not being looked at (line of sight);
    ///   player  - something about the player (haunted, wounded, holding its item, standing in it);
    ///   timed   - a timer or a state machine that has to reach its attack state;
    ///   contact - it only hurts on touch, and in 25 s it never touched the player.
    /// Forcing is by reflection on the monster's own fields and methods (names read from each mod's decompiled code); anything that
    /// isn't there is logged and the run goes on. A monster that can't be triggered by the test says why (<see cref="Trigger.NoWay"/>).
    /// Run with --ec-damagetest-only=all | seen | player | timed | contact | Name,Name (_ for a space).</summary>
    internal static class DamageTriggers
    {
        internal sealed class Trigger
        {
            public string Group;
            public int State = -1;           // behaviour state to force (the attack/chase state in its own code)
            public bool Contact;             // keep the player touching it
            public bool LookAt, LookAway;    // where the player looks, every tick
            public bool Target;              // targetPlayer = the player
            public bool Hit;                 // hit it once (anger / threat), again at 30 s if nothing yet
            public bool Noise;               // loud noise at the player every 2 s
            public bool Kill;                // kill it (its only damage is on death)
            public int Health;               // player's health for the run (0 = leave at 100)
            public float Distance = 2f;      // where it's spawned, in front of the player
            public string[] Sets = new string[0];   // "field=value": value me | true | false | now | number; set every tick
            public string[] Calls = new string[0];  // methods called at 1 s and every 15 s (a PlayerControllerB argument gets the player, an int its id)
            public string Note;              // what the trigger does, for the table
            public string NoWay;             // why the test can't make it attack, if it can't
        }

        static Trigger T(string group, string note) => new Trigger { Group = group, Note = note };

        internal static readonly Dictionary<string, Trigger> Table = new Dictionary<string, Trigger>(StringComparer.OrdinalIgnoreCase)
        {
            // ---- seen: line of sight / being looked at ----
            ["Spring"] = new Trigger { Group = "seen", LookAway = true, State = 1, Contact = true, Note = "player looks away; chase state 1; touching" },
            ["Smile"] = new Trigger { Group = "seen", LookAway = true, State = 1, Contact = true, Note = "coil-head variant: looks away; state 1; touching" },
            ["Chair"] = new Trigger { Group = "seen", LookAway = true, Contact = true, Sets = new[] { "selectedPlayer=me" }, Note = "selectedPlayer = player, who looks away; touching" },
            ["Coil Crab"] = new Trigger { Group = "seen", LookAway = true, Contact = true, Hit = true, Note = "looks away; hit once (it charges and explodes); touching" },
            ["Tourist"] = new Trigger { Group = "seen", LookAway = true, Contact = true, Note = "looks away; touching starts its 1 s explosion" },
            ["Shy guy"] = new Trigger { Group = "seen", LookAt = true, State = 2, Contact = true, Calls = new[] { "AddTargetToListOnLocalClient" }, Note = "player looks at its face; on its target list; rage state 2; touching" },
            ["Observer"] = new Trigger { Group = "seen", LookAt = true, State = 2, Contact = true, Target = true, Note = "chaser state 2 (normally after scrap is taken); touching" },
            ["T-rex"] = new Trigger { Group = "seen", LookAt = true, State = 2, Target = true, Contact = true, Note = "chasing state 2; touching (bump 20)" },
            ["SparkTower"] = new Trigger { Group = "seen", LookAt = true, Distance = 10f, Note = "player stands 10 m away in sight, looking at it (2.5 s detect + 5.6 s charge)" },

            // ---- player: something about the player ----
            ["Girl"] = new Trigger { Group = "player", State = 1, Contact = true, Sets = new[] { "hauntingPlayer=me", "hauntingLocalPlayer=true" }, Note = "haunts the player; chase state 1; touching" },
            ["Bruce"] = new Trigger { Group = "player", Health = 20, State = 1, Target = true, Contact = true, Note = "player at 20 HP (it only hunts the wounded); chase state 1; touching", NoWay = "a shark: it swims, so on a moon without water it may never reach the player" },
            ["Aloe"] = new Trigger { Group = "player", Health = 50, Contact = true, Note = "player at 50 HP (kidnaps below 90); touching", NoWay = "her kill only comes when a kidnapped player escapes her room, which the test can't act out; the kidnap itself does no damage" },
            ["BellCrab"] = new Trigger { Group = "player", Contact = true, Note = "touching", NoWay = "only hurts the player who picks up its 'Brass bell' scrap form; the test doesn't pick items up" },
            ["PjonkGoose"] = new Trigger { Group = "player", Hit = true, State = 3, Target = true, Contact = true, Note = "hit once (aggro); chasing state 3; touching" },
            ["Prototax"] = new Trigger { Group = "player", Hit = true, Contact = true, Note = "hit once (spore cloud); player stands in the cloud" },
            ["HarpGhost"] = new Trigger { Group = "player", Noise = true, State = 3, Target = true, Contact = true, Note = "loud noise at the player every 2 s; chasing state 3; touching" },
            ["Cadaver Growths"] = new Trigger { Group = "player", Contact = true, Note = "player stands in the growth for 60 s (infection burst meter)" },

            // ---- timed: a timer or state machine ----
            ["Jester"] = new Trigger { Group = "timed", State = 2, Contact = true, Note = "popped state 2 (skips the 13-42 s crank); touching" },
            ["Centipede"] = new Trigger { Group = "timed", State = 2, Contact = true, Note = "falling/attack state 2 (skips the ceiling wait); touching" },
            ["ForestGiant"] = new Trigger { Group = "timed", Contact = true, Calls = new[] { "FindAndTargetNewPlayerOnLocalClient" }, Note = "made to chase the player; touching (grab)" },
            ["Earth Leviathan"] = new Trigger { Group = "timed", Contact = true, Calls = new[] { "StartEmergeAnimation" }, Note = "player on top of it; emerge called every 15 s" },
            ["Men-stalker"] = new Trigger { Group = "timed", State = 3, Target = true, Contact = true, Note = "rush state 3 (skips the stalking); touching" },
            ["SCP-3166"] = new Trigger { Group = "timed", State = 3, Contact = true, Note = "rage state 3 (skips 60 s hunger + 60 s rage timers); touching" },
            ["SCP682"] = new Trigger { Group = "timed", Target = true, Contact = true, Note = "targets the player; touching", NoWay = "runs its own state classes, not behaviour states, so its bite state can't be forced; touching only" },
            ["VoodooEnemy"] = new Trigger { Group = "timed", State = 1, Target = true, Contact = true, Note = "chasing state 1; touching" },
            ["Vermin"] = new Trigger { Group = "timed", State = 1, Target = true, Contact = true, Note = "chasing state 1; touching" },
            ["GiantKiwi"] = new Trigger { Group = "timed", Hit = true, Target = true, Contact = true, Sets = new[] { "attacking=true" }, Note = "hit once (threat); attacking = true; touching (peck is timed by its animation)" },
            ["BagpipeGhost"] = new Trigger { Group = "timed", Contact = true, Note = "touching; waits for its escorts", NoWay = "has no attack of its own: its Ethereal Enforcer escorts shoot (EnforcerGhost already measured, matches)" },
            ["Ogopogo"] = new Trigger { Group = "timed", Contact = true, Target = true, Note = "touching", NoWay = "a water monster: it rises out of water, so on a moon without water it may never attack" },
            ["Nemo"] = new Trigger { Group = "timed", Contact = true, Kill = true, Note = "killed at 5 s next to the player (its only damage is on death)" },

            // ---- contact: hurts on touch, never touched in 25 s ----
            ["Baboon hawk"] = new Trigger { Group = "contact", Contact = true, Note = "touching (hits on any touch with line of sight)" },
            ["Lasso"] = new Trigger { Group = "contact", Contact = true, Note = "touching" },
            ["Feiopar"] = new Trigger { Group = "contact", Contact = true, Sets = new[] { "timeAtLastScratch=now" }, Note = "touching; its scratch timer forced open (normally set by the scratch animation)" },
            ["Skull"] = new Trigger { Group = "contact", Target = true, Contact = true, Note = "targets the player (only its target is hurt); touching" },
            ["Thing"] = new Trigger { Group = "contact", Contact = true, Note = "touching (jumpscare, death 2 s later)" },
            ["Horse"] = new Trigger { Group = "contact", Contact = true, Hit = true, Note = "hit once (raises launch power); touching launches the player" },
        };

        internal static IEnumerable<string> Pick(string arg)
        {
            var parts = arg.Split(',').Select(p => p.Replace('_', ' ').Trim()).Where(p => p.Length > 0).ToList();
            foreach (var p in parts)
            {
                if (p.Equals("all", StringComparison.OrdinalIgnoreCase)) { foreach (var k in Table.Keys) yield return k; }
                else if (Table.Values.Any(t => t.Group.Equals(p, StringComparison.OrdinalIgnoreCase))) { foreach (var kv in Table.Where(kv => kv.Value.Group.Equals(p, StringComparison.OrdinalIgnoreCase))) yield return kv.Key; }
                else yield return p;
            }
        }

        const BindingFlags Any = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.FlattenHierarchy;

        static MemberInfo FindMember(Type t, string name)
        {
            for (var c = t; c != null; c = c.BaseType)
            {
                var f = c.GetField(name, Any | BindingFlags.DeclaredOnly);
                if (f != null) return f;
                var p = c.GetProperty(name, Any | BindingFlags.DeclaredOnly);
                if (p != null && p.CanWrite) return p;
            }
            return null;
        }

        /// <summary>Sets "field=value" on the monster. Returns an error text, or null.</summary>
        internal static string Set(EnemyAI e, string spec, PlayerControllerB me)
        {
            int i = spec.IndexOf('=');
            string name = spec.Substring(0, i), val = spec.Substring(i + 1);
            var m = FindMember(e.GetType(), name);
            if (m == null) return $"no field {name} on {e.GetType().Name}";
            var type = m is FieldInfo fi ? fi.FieldType : ((PropertyInfo)m).PropertyType;
            object v;
            if (val == "me") v = me;
            else if (val == "now") v = type == typeof(double) ? (object)(double)Time.realtimeSinceStartup : Time.realtimeSinceStartup;
            else if (type == typeof(bool)) v = val == "true";
            else if (type == typeof(int)) v = int.Parse(val, System.Globalization.CultureInfo.InvariantCulture);
            else v = Convert.ChangeType(float.Parse(val, System.Globalization.CultureInfo.InvariantCulture), type);
            try { if (m is FieldInfo f) f.SetValue(e, v); else ((PropertyInfo)m).SetValue(e, v); return null; }
            catch (Exception x) { return $"{name}: {x.Message}"; }
        }

        /// <summary>Calls a method on the monster by name. Returns an error text, or null.</summary>
        internal static string Call(EnemyAI e, string name, PlayerControllerB me)
        {
            MethodInfo mi = null;
            for (var c = e.GetType(); c != null && mi == null; c = c.BaseType)
                mi = c.GetMethods(Any | BindingFlags.DeclaredOnly).FirstOrDefault(x => x.Name == name);
            if (mi == null) return $"no method {name} on {e.GetType().Name}";
            var args = mi.GetParameters().Select(p =>
                p.ParameterType == typeof(PlayerControllerB) ? me :
                p.ParameterType == typeof(int) ? (object)(int)me.playerClientId :
                p.ParameterType == typeof(ulong) ? (object)me.playerClientId :
                p.HasDefaultValue ? p.DefaultValue :
                p.ParameterType.IsValueType ? Activator.CreateInstance(p.ParameterType) : null).ToArray();
            try { mi.Invoke(e, args); return null; }
            catch (Exception x) { return $"{name}: {(x.InnerException ?? x).Message}"; }
        }

        /// <summary>Turns the player towards (or away from) the monster's middle.</summary>
        internal static void Face(PlayerControllerB me, EnemyAI e, bool towards)
        {
            var mid = e.transform.position + Vector3.up * 1.2f;
            var to = mid - me.gameplayCamera.transform.position;
            if (!towards) to = new Vector3(-to.x, 0f, -to.z);
            var flat = new Vector3(to.x, 0f, to.z);
            if (flat.sqrMagnitude < 0.0001f) return;
            me.transform.rotation = Quaternion.LookRotation(flat);
            float pitch = towards ? Mathf.Atan2(-to.y, flat.magnitude) * Mathf.Rad2Deg : 0f;
            me.gameplayCamera.transform.localRotation = Quaternion.Euler(pitch, 0f, 0f);
        }

        /// <summary>Puts the player against the monster (0.6 m in front of it, on its side of the facility).</summary>
        internal static void Touch(PlayerControllerB me, EnemyAI e)
        {
            var at = e.transform.position + e.transform.forward * 0.6f;
            if (UnityEngine.AI.NavMesh.SamplePosition(at, out var nh, 2f, UnityEngine.AI.NavMesh.AllAreas)) at = nh.position;
            me.TeleportPlayer(at);
        }
    }
}
