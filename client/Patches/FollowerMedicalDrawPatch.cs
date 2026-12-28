using Comfort.Common;
using EFT;
using EFT.InventoryLogic;
using HarmonyLib;
using pitTeam.Modules;
using pitTeam.Utils;
using SPTushonka.Reflection.Patching;
using System;
using System.Reflection;

namespace pitTeam.Patches
{
    internal sealed class FollowerSurgeryDrawScopePatch : ModulePatch
    {
        [ThreadStatic] internal static BotSurgicalKit Current;

        protected override MethodBase GetTargetMethod() =>
            AccessTools.Method(typeof(BotSurgicalKit), nameof(BotSurgicalKit.ApplyToCurrentPart),
                new[] { typeof(Il2CppSystem.Action) });

        [PatchPrefix]
        private static void Begin(BotSurgicalKit __instance, out BotSurgicalKit __state)
        {
            __state = Current;
            Current = __instance;
        }

        [PatchFinalizer]
        private static void End(BotSurgicalKit __state) => Current = __state;
    }

    internal sealed class FollowerMedicalDrawPatch : ModulePatch
    {
        protected override MethodBase GetTargetMethod() => AccessTools.Method(typeof(Player), nameof(Player.SetInHands),
            new[] { typeof(Meds), typeof(EBodyPart), typeof(int), typeof(Callback<IMedsController>) });

        [PatchPrefix]
        private static void Prefix(Player __instance, Meds __0, ref Callback<IMedsController> callback)
        {
            BotAbstractMedsToPart? medicine = FollowerSurgeryDrawScopePatch.Current;
            medicine ??= FollowerFirstAidTimeoutPatch.Current;
            var owner = medicine?._owner;
            if (callback == null || owner == null || owner.GetPlayer != __instance ||
                !BossPlayers.IsFollower(owner)) return;

            callback = FollowerMedicalOwnership.TrackDraw(medicine!, __0, callback);
        }
    }
}
