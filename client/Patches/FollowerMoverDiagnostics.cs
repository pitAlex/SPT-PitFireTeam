using System;
using System.Collections.Generic;
using System.Reflection;
using EFT;
using HarmonyLib;
using pitTeam.Modules;
using SPTushonka.Reflection.Patching;
using UnityEngine;
using UnityEngine.AI;

namespace pitTeam.Patches
{
    /// <summary>
    /// EFT 5.0 drives bots through a per state mover table (BotMoverStateMachine._states) and
    /// the client side mover only applies the movement the simulation produced. A follower the
    /// mod creates on its own therefore keeps walking whatever route the simulation already
    /// had instead of the route the follow action asks for.
    ///
    /// These diagnostics print the facts that decide whether the follower can be driven from
    /// the client at all:
    ///   - the mover table of every bot in the raid, so the follower can be compared with a
    ///     native AI bot instead of guessed at,
    ///   - who actually applies the movement (BotMoverImpostor.OnMotionApplied),
    ///   - the move request the follow action sends, and
    ///   - which member of the mover/owner is null when BotMover.SetPosition throws.
    /// </summary>
    internal static class FollowerMoverDiagnostics
    {
        private static readonly HashSet<string> FailureReported = new HashSet<string>(StringComparer.Ordinal);
        private static readonly HashSet<string> ActivationTried = new HashSet<string>(StringComparer.Ordinal);
        private static readonly Dictionary<string, float> MotionLogAt = new Dictionary<string, float>(StringComparer.Ordinal);
        private static readonly Dictionary<string, float> GoToLogAt = new Dictionary<string, float>(StringComparer.Ordinal);
        private static bool inventoryDumped;
        private static float firstFollowerSeenAt = -1f;

        private static readonly string[] MoverMembers =
        {
            "_owner", "_player", "_pathFinder", "_moverStateMachine", "_debuger", "LocalAvoidance",
            "CurPath", "ActualPathController", "ActualPathFinder", "TargetPoint", "_lastVoxel",
            "_currentTargetPoint", "_dirCurPoint", "_positionOnWay", "_positionOnWayCasted",
            "_lastGoodCastPoint", "_lastNoWayPos", "_prevLinkPos"
        };

        private static readonly string[] OwnerMembers =
        {
            "Covers", "CoverSearchInfo", "VoxelesPersonalData", "Brain", "Mover", "GoToSomePointData",
            "FindPlaceToShoot", "AimingManager", "ShootData", "PeaceHardAim", "SuppressShoot",
            "ShootFromPlace", "Memory", "BotGroup"
        };

        internal static bool IsFollower(BotOwner bot)
        {
            try
            {
                return bot != null && BossPlayers.IsFollower(bot);
            }
            catch
            {
                return false;
            }
        }

        private static void Info(string message)
        {
            try { pitTeam.Modules.Logger.LogInfo(message); }
            catch { /* A diagnostic must never break the raid. */ }
        }

        /// <summary>
        /// Dumps the mover table of every bot once, shortly after the first follower appeared.
        /// The native AI bots are the reference: whatever they use to move is what a follower
        /// has to use as well.
        /// </summary>
        internal static void MaybeDumpInventory(BotOwner bot)
        {
            try
            {
                if (inventoryDumped) return;
                if (!IsFollower(bot)) return;
                float now = Time.time;
                if (firstFollowerSeenAt < 0f)
                {
                    firstFollowerSeenAt = now;
                    return;
                }
                if (now - firstFollowerSeenAt < 5f) return;
                inventoryDumped = true;
                DumpInventory();
            }
            catch (Exception ex)
            {
                Info("[MoverTable] inventory failed: " + ex.Message);
            }
        }

        private static void DumpInventory()
        {
            try
            {
                BotsController controller = BotsControllerPatch.Controller;
                var bots = controller?.BotSpawner?._bots?.BotOwners;
                if (bots == null)
                {
                    Info("[MoverTable] no bot list available");
                    return;
                }

                int total = 0;
                foreach (BotOwner bot in bots)
                {
                    if (bot == null) continue;
                    total++;
                    if (total > 60) break;
                    Info(DescribeBot(bot));
                }
                Info($"[MoverTable] inventory complete, bots={total}");
            }
            catch (Exception ex)
            {
                Info("[MoverTable] inventory failed: " + ex.Message);
            }
        }

        private static string DescribeBot(BotOwner bot)
        {
            try
            {
                BotMover mover = bot.Mover;
                string id = bot.ProfileId ?? bot.Id.ToString();
                string nickname = bot.Profile?.Nickname ?? "<null>";
                var role = bot.Profile?.Info?.Settings?.Role;
                bool follower = IsFollower(bot);
                return $"[MoverTable] bot={nickname} role={role} id={id} follower={follower} " +
                       $"botState={bot.BotState} moverType={mover?.GetType().Name ?? "<null>"} " +
                       $"currentState={mover?.CurrentState} impostorWorks={mover?.IsImpostorWorks} " +
                       $"hasPath={mover?.HasPathAndNoComplete} " +
                       $"steering={bot.Steering?.GetType().Name ?? "<null>"} " +
                       $"imitation={bot.GetPlayer?.Transform?.UseImitation} " +
                       $"playerComponents=[{PlayerComponents(bot)}] " +
                       $"table=[{DescribeStates(mover)}] " +
                       $"pos={bot.Position}";
            }
            catch (Exception ex)
            {
                return "[MoverTable] describe failed: " + ex.Message;
            }
        }

        /// <summary>
        /// Lists the components of the bot actor that take part in the movement pipeline.
        /// EFT 5.0 moves bots through a custom character controller, so a follower that
        /// misses one of those components can never take a step.
        /// </summary>
        private static string PlayerComponents(BotOwner bot)
        {
            try
            {
                var transform = bot?.GetPlayer?.Transform;
                if (transform == null) return "<null actor>";
                var gameObject = transform.Original?.gameObject;
                if (gameObject == null) return "<null gameobject>";
                var components = gameObject.GetComponents<MonoBehaviour>();
                if (components == null) return "<none>";
                var names = new List<string>();
                foreach (var component in components)
                {
                    if (component == null) continue;
                    string name = component.GetType().Name;
                    if (name.IndexOf("Controller", StringComparison.OrdinalIgnoreCase) >= 0 ||
                        name.IndexOf("Steering", StringComparison.OrdinalIgnoreCase) >= 0 ||
                        name.IndexOf("Impostor", StringComparison.OrdinalIgnoreCase) >= 0 ||
                        name.IndexOf("Mover", StringComparison.OrdinalIgnoreCase) >= 0)
                    {
                        names.Add(name);
                    }
                }
                return string.Join(",", names);
            }
            catch (Exception ex)
            {
                return "scan-failed:" + ex.Message;
            }
        }

        /// <summary>
        /// Brings the follower mover online.
        ///
        /// The mover of a bot the game activated itself is activated with it, and only an
        /// activated impostor mover moves the bot (BotMoverImpostor._isWorks). A follower
        /// the mod activates by hand never reaches that step, so the follower holds its
        /// position no matter what the follow action asks for.
        /// </summary>
        internal static void MaybeActivateMover(BotOwner bot)
        {
            try
            {
                if (!IsFollower(bot)) return;
                var impostor = bot.Mover as BotMoverImpostor;
                if (impostor == null) return;
                if (impostor._isWorks) return;
                string id = bot.ProfileId ?? bot.Id.ToString();
                if (!ActivationTried.Add(id)) return;

                bool before = impostor._isWorks;
                impostor.Activate();
                Info($"[MoverActivate] bot={bot.Profile?.Nickname ?? id} " +
                     $"before={before} after={impostor._isWorks} " +
                     $"blocked={impostor.Blocked} hasPath={impostor.HasPathAndNoComplete}");
            }
            catch (Exception ex)
            {
                Info("[MoverActivate] activate failed: " + ex.Message);
            }
        }

        private static string DescribeStates(BotMover mover)
        {
            try
            {
                BotMoverStateMachine machine = mover?._moverStateMachine;
                if (machine == null) return "no-machine";
                var dictionary = machine._states;
                if (dictionary == null) return "no-states";
                var parts = new List<string>();
                foreach (var pair in dictionary)
                {
                    parts.Add($"{pair.Key}->{pair.Value?.GetType().Name ?? "<null>"}");
                }
                string current = machine.CurrentMoverState?.State.ToString() ?? "<null>";
                string fallback = machine.DefaultMoverState?.State.ToString() ?? "<null>";
                return $"current={current},default={fallback};" + string.Join(",", parts);
            }
            catch (Exception ex)
            {
                return "states-failed:" + ex.Message;
            }
        }

        /// <summary>
        /// Reports who applies the movement of a follower and what the simulation asked for.
        /// </summary>
        internal static void ReportMotion(BotMoverImpostor mover, CollisionFlags flags, Vector3 deltaMove)
        {
            try
            {
                BotOwner bot = mover?._owner;
                if (!IsFollower(bot)) return;
                string id = bot.ProfileId ?? bot.Id.ToString();
                float now = Time.time;
                if (MotionLogAt.TryGetValue(id, out float nextAt) && now < nextAt) return;
                MotionLogAt[id] = now + 1f;

                var context = mover._lastContext;
                Info($"[MoverMotion] bot={bot.Profile?.Nickname ?? id} delta={deltaMove} " +
                     $"flags={flags} positionOnWay={mover.PositionOnWay} " +
                     $"ctxUsed={context?.Used} frame={context?.FrameIndex} " +
                     $"ctxTarget={context?.TargetPos} ctxDir={context?.DirectionMove} " +
                     $"ctxPrevPlayer={context?.PrevPosPlayer} remainDist={context?.RemainDist} " +
                     $"ctxPath={context?.NextTargetPath?.GetType().Name ?? "<null>"} " +
                     $"botPos={bot.Position}");
            }
            catch (Exception ex)
            {
                Info("[MoverMotion] report failed: " + ex.Message);
            }
        }

        /// <summary>
        /// Reports the move request the follow action sends to the game.
        /// </summary>
        internal static void ReportGoToRequest(BotOwner bot, Vector3 position, bool slowAtTheEnd, float reachDist,
            bool getUpWithCheck, bool mustHaveWay, bool mustGetUp, bool onlyShortTrie, bool force,
            NavMeshPathStatus status)
        {
            try
            {
                if (!IsFollower(bot)) return;
                string id = bot.ProfileId ?? bot.Id.ToString();
                float now = Time.time;
                if (GoToLogAt.TryGetValue(id, out float nextAt) && now < nextAt) return;
                GoToLogAt[id] = now + 1f;

                Info($"[MoverGoTo] bot={bot.Profile?.Nickname ?? id} target={position} " +
                     $"slow={slowAtTheEnd} reachDist={reachDist} getUp={getUpWithCheck} " +
                     $"mustHaveWay={mustHaveWay} mustGetUp={mustGetUp} onlyShortTrie={onlyShortTrie} " +
                     $"force={force} status={status} botPos={bot.Position}");
            }
            catch (Exception ex)
            {
                Info("[MoverGoTo] report failed: " + ex.Message);
            }
        }

        /// <summary>
        /// Reports which member is null when the mover cannot place the bot on the navmesh.
        /// </summary>
        internal static void ReportSetPositionFailure(BotMover mover, Exception error)
        {
            try
            {
                BotOwner bot = mover?._owner;
                if (bot == null) return;
                string id = bot.ProfileId ?? bot.Id.ToString();
                if (!FailureReported.Add(id)) return;

                Info($"[MoverFailure] bot={bot.Profile?.Nickname ?? id} error={error?.GetType().Name} " +
                     $"nullMover=[{NullMembers(mover, MoverMembers)}] nullOwner=[{NullMembers(bot, OwnerMembers)}] " +
                     $"covers=[{NullMembers(bot.Covers)}] coverSearch=[{NullMembers(bot.CoverSearchInfo)}] " +
                     $"voxeles=[{NullMembers(bot.VoxelesPersonalData)}]");
            }
            catch (Exception ex)
            {
                Info("[MoverFailure] report failed: " + ex.Message);
            }
        }

        private static string NullMembers(object instance, string[] members = null)
        {
            if (instance == null) return "<null instance>";
            try
            {
                var nulls = new List<string>();
                if (members != null)
                {
                    foreach (string member in members)
                    {
                        try
                        {
                            PropertyInfo property = instance.GetType().GetProperty(member,
                                BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
                            if (property == null) continue;
                            if (property.GetValue(instance) == null) nulls.Add(member);
                        }
                        catch
                        {
                            // A property that throws is not a null member.
                        }
                    }
                    return string.Join(",", nulls);
                }

                foreach (PropertyInfo property in instance.GetType().GetProperties(BindingFlags.Instance | BindingFlags.Public))
                {
                    try
                    {
                        if (property.GetIndexParameters().Length > 0) continue;
                        if (property.GetValue(instance) == null) nulls.Add(property.Name);
                    }
                    catch
                    {
                        // A property that throws is not a null member.
                    }
                }
                return string.Join(",", nulls);
            }
            catch (Exception ex)
            {
                return "scan-failed:" + ex.Message;
            }
        }
    }

    /// <summary>Reports the movement the simulation applies to a follower.</summary>
    internal class FollowerMoverMotionPatch : ModulePatch
    {
        protected override MethodBase GetTargetMethod() =>
            AccessTools.Method(typeof(BotMoverImpostor), nameof(BotMoverImpostor.OnMotionApplied));

        [PatchPostfix]
        private static void PatchPostfix(BotMoverImpostor __instance, CollisionFlags __0, Vector3 __1)
        {
            FollowerMoverDiagnostics.ReportMotion(__instance, __0, __1);
        }
    }

    /// <summary>Reports which member is null when the mover cannot place the bot on the navmesh.</summary>
    internal class FollowerMoverSetPositionPatch : ModulePatch
    {
        protected override MethodBase GetTargetMethod() =>
            AccessTools.Method(typeof(BotMover), nameof(BotMover.SetPosition), new[] { typeof(Vector3) });

        [PatchFinalizer]
        private static Exception PatchFinalizer(Exception __exception, BotMover __instance)
        {
            if (__exception != null) FollowerMoverDiagnostics.ReportSetPositionFailure(__instance, __exception);
            return __exception;
        }
    }

    /// <summary>Reports the move request the follow action sends to the game.</summary>
    internal class FollowerMoverGoToPointPatch : ModulePatch
    {
        protected override MethodBase GetTargetMethod() =>
            AccessTools.Method(typeof(BotOwner), nameof(BotOwner.GoToPoint),
                new[] { typeof(Vector3), typeof(bool), typeof(float), typeof(bool), typeof(bool), typeof(bool), typeof(bool), typeof(bool) });

        [PatchPostfix]
        private static void PatchPostfix(BotOwner __instance, Vector3 __0, bool __1, float __2, bool __3, bool __4,
            bool __5, bool __6, bool __7, NavMeshPathStatus __result)
        {
            FollowerMoverDiagnostics.ReportGoToRequest(__instance, __0, __1, __2, __3, __4, __5, __6, __7, __result);
        }
    }
}
