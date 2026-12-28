using System;
using System.Reflection;
using System.Runtime.CompilerServices;
using EFT;
using HarmonyLib;
using pitTeam.Modules;
using SPTushonka.Reflection.Patching;

namespace pitTeam.Patches
{
    internal sealed class FollowerFirstAidTimeoutPatch : ModulePatch
    {
        [ThreadStatic]
        private static BotFirstAid? current;

        internal static BotFirstAid? Current => current;

        protected override MethodBase GetTargetMethod() =>
            AccessTools.Method(typeof(BotFirstAid), nameof(BotFirstAid.ApplyToSelf),
                new[] { typeof(Il2CppSystem.Nullable<int>), typeof(Il2CppSystem.Action) });

        [PatchPrefix]
        private static void Begin(BotFirstAid __instance, out BotFirstAid? __state)
        {
            __state = current;
            current = __instance;
        }

        [PatchFinalizer]
        private static void End(BotFirstAid? __state) => current = __state;
    }

    internal sealed class FollowerFirstAidTimeoutSchedulingPatch : ModulePatch
    {
        private static readonly ConditionalWeakTable<BotFirstAid, object> LatestAttempt = new();

        protected override MethodBase GetTargetMethod() =>
            AccessTools.Method(typeof(AITaskManager), nameof(AITaskManager.RegisterDelayedTask),
                new[] { typeof(BotOwner), typeof(float), typeof(Il2CppSystem.Action) });

        [PatchPrefix]
        private static void WrapScheduledStop(BotOwner __0, ref Il2CppSystem.Action __2)
        {
            // Build 48982 calls this overload synchronously from ApplyToSelf with the
            // first-aid instance's StopUse delegate. Leave other scheduled work alone.
            BotFirstAid? firstAid = FollowerFirstAidTimeoutPatch.Current;
            if (firstAid == null || __2 == null || !BossPlayers.IsFollower(__0) ||
                __2.Target?.Pointer != firstAid.Pointer || __2.Method?.Name != nameof(BotFirstAid.StopUse))
                return;

            var stop = __2;
            __2 = WrapTimeout(firstAid, stop.Invoke);
        }

        private static Action WrapTimeout(BotFirstAid firstAid, Action stop)
        {
            var attempt = new object();
            LatestAttempt.Remove(firstAid);
            LatestAttempt.Add(firstAid, attempt);
            return () =>
            {
                if (!LatestAttempt.TryGetValue(firstAid, out object latest) || !ReferenceEquals(latest, attempt))
                    return;

                LatestAttempt.Remove(firstAid);
                if (firstAid.Using)
                    stop();
            };
        }
    }
}
