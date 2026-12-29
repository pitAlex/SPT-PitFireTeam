using System;
using System.Collections.Generic;
using System.Reflection;
using EFT;
using HarmonyLib;
using pitTeam.Modules;
using pitTeam.Utils;
using SPTushonka.Reflection.Patching;

namespace pitTeam.Patches
{
    internal sealed class FollowerFirearmTriggerSafetyPatch : ModulePatch
    {
        protected override MethodBase GetTargetMethod() => AccessTools.Method(
            typeof(Player.FirearmController), nameof(Player.FirearmController.SetTriggerPressed), new[] { typeof(bool) });

        [PatchPrefix]
        private static void PatchPrefix(Player.FirearmController __instance, ref bool pressed)
        {
            if (!pressed) return;
            try
            {
                Player player = __instance._player;
                BotOwner owner = player?.AIData?.BotOwner;
                if (player?.HandsController?.Pointer != __instance.Pointer) return;
                LogTrigger(owner);
                if (!FollowerFireSafety.IsUnsafe(owner)) return;
                pressed = false;
                FollowerFireSafety.Stop(owner);
            }
            catch { /* Preserve the native operation on unsupported hands state. */ }
        }

        private static readonly Dictionary<string, float> TriggerLogAt = new Dictionary<string, float>(StringComparer.Ordinal);

        /// <summary>
        /// Prints every trigger pull of a follower. The readiness diagnostics sample the shoot
        /// state every two seconds, which is far too coarse to prove that a follower actually
        /// pulls the trigger.
        /// </summary>
        private static void LogTrigger(BotOwner owner)
        {
            try
            {
                if (owner == null || !BossPlayers.IsFollower(owner)) return;
                string id = owner.ProfileId ?? owner.Id.ToString();
                float now = UnityEngine.Time.time;
                if (TriggerLogAt.TryGetValue(id, out float nextAt) && now < nextAt) return;
                TriggerLogAt[id] = now + 1f;

                pitTeam.Modules.Logger.LogInfo(
                    $"[FollowerShot] bot={owner.Profile?.Nickname ?? id} " +
                    $"weapon={owner.WeaponManager?.ShootController?.Item?.Name ?? "<none>"} " +
                    $"aimReady={owner.AimingManager?.CurrentAiming?.IsReady} " +
                    $"shootData={(owner.ShootData == null ? "null" : "ok")}");
            }
            catch
            {
                // A diagnostic must never block the trigger.
            }
        }
    }

    internal sealed class FollowerFirearmUpdateSafetyPatch : ModulePatch
    {
        protected override MethodBase GetTargetMethod() => AccessTools.Method(
            typeof(Player.FirearmController), nameof(Player.FirearmController.ManualUpdate), new[] { typeof(float) });

        [PatchPrefix]
        private static void PatchPrefix(Player.FirearmController __instance)
        {
            try
            {
                Player player = __instance._player;
                BotOwner owner = player?.AIData?.BotOwner;
                if (owner == null || !BossPlayers.IsFollower(owner) ||
                    player.HandsController?.Pointer != __instance.Pointer ||
                    (!__instance.IsTriggerPressed && owner.ShootData?.Shooting != true)) return;

                if (FollowerFireSafety.IsActiveFireUnsafe(owner)) FollowerFireSafety.Stop(owner);
                // Always run the operation so pending chamber/ejection/animation
                // work finishes normally. No ammunition or ballistic method is skipped.
            }
            catch { /* Fail open during teardown/unsupported controller state. */ }
        }
    }

    // EFT can reassert the trigger internally for fixed bursts and process several
    // automatic rounds in one update. Veto at round admission, before ammunition
    // consumption, using the operation's own idle transition.
    internal sealed class FollowerAutomaticFireSafetyPatch : ModulePatch
    {
        protected override MethodBase GetTargetMethod() => AccessTools.Method(
            typeof(Player.FirearmController.AutomaticFireOperation), "InternalOnFireEvent", Type.EmptyTypes);

        [PatchPrefix]
        [HarmonyPriority(Priority.First)]
        private static bool PatchPrefix(Player.FirearmController.AutomaticFireOperation __instance)
        {
            bool blocked = false;
            try
            {
                BotOwner owner = __instance.Player?.AIData?.BotOwner;
                if (owner == null || !BossPlayers.IsFollower(owner) ||
                    !ReferenceEquals(__instance.Player.HandsController, __instance.Controller) ||
                    !FollowerFireSafety.IsActiveFireUnsafe(owner)) return true;
                blocked = true;
                FollowerFireSafety.Stop(owner);
                __instance.SwitchToIdling();
                return false;
            }
            catch { return !blocked; }
        }
    }
}
