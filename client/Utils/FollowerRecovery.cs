using EFT;
using HarmonyLib;
using pitTeam.BigBrain;
using pitTeam.Components;
using pitTeam.Modules;
using System;
using UnityEngine;

namespace pitTeam.Utils
{
    public static class FollowerRecovery
    {
        internal static void ClearInvalidGoalEnemy(BotOwner bot)
        {
            if (bot?.Memory?.GoalEnemy == null ||
                Components.BotFollowerPlayer.IsEnemyInfoAlive(bot.Memory.GoalEnemy))
            {
                return;
            }

            // Rejecting a memory-only replacement must not leave a dead goal in EFT forever.
            // Apply to every follower brain so a dead reference cannot block Core squad reports.
            // Clear only the invalid mirror; live contacts, missions and acquisition gates stay intact.
            using (Modules.FollowerGoalEnemyTracker.Begin(nameof(FollowerRecovery), "deadGoalEnemyCleanup"))
            {
                bot.Memory.GoalEnemy = null;
            }
        }

        public static void SoftReset(BotOwner? bot)
        {
            if (bot == null || bot.IsDead || bot.BotState != EBotState.Active) return;

            StopShooting(bot);
            bot.Mover.Pause = false;
            bot.PatrollingData?.Pause();

            if (bot.BotRequestController?.CurRequest != null)
            {
                bot.BotRequestController.CurRequest.Complete();
                bot.BotRequestController.CurRequest = null;
            }

            BaseBrain? baseBrain = bot.Brain?.BaseBrain;
            if (baseBrain == null) return;

            if (baseBrain.CurLayerInfo is BaseLogicLayer simpleLayer)
            {
                simpleLayer.CalcActionNextFrame(null);
            }
            else if (baseBrain.CurLayerInfo is BaseLogicLayerSimple baseLayer)
            {
                baseLayer._nextFrameDropAction = true;
            }

            baseBrain.CalcActionNextFrame();
        }

        public static void StopShooting(BotOwner? bot)
        {
            if (bot == null)
            {
                return;
            }

            bot.ShootData?.EndShoot();
            bot.WeaponManager?.ShootController?.SetTriggerPressed(false);
        }

        internal static bool CanRecoverPeacefulPosture(BotOwner bot, BotFollowerPlayer? follower)
        {
            var grenadeDanger = bot.BewareGrenade?.GrenadeDangerPoint;
            return follower != null && !follower.IsBackpackInspectionActive &&
                   bot.BotState == EBotState.Active && !bot.IsDead &&
                   bot.GetPlayer?.HealthController?.IsAlive == true &&
                   !FollowerCombatLayer.IsFollowerCombatLayerActive(bot) &&
                   !SainGoalEnemyBridge.HasEnemy(bot) && !follower.HasCombatHandoffSignal() &&
                   bot.ArtilleryDangerPlace?.IsActive != true &&
                   !(grenadeDanger?.Grenade != null && Time.time <= grenadeDanger.EndTime) &&
                   !FollowerMedical.IsUsingMedical(bot) && !TeammateGearSwap.Protects(bot.GetPlayer);
        }

        internal static void RecoverPeacefulPosture(BotOwner bot, BotFollowerPlayer? follower, bool preserveAim = false)
        {
            bool prone = bot.BotLay?.IsLay == true;
            var weapon = bot.WeaponManager;
            var firearm = preserveAim ? null : weapon?.ShootController;
            bool releaseAim = firearm?.IsAiming == true && weapon?.Reload?.Reloading != true &&
                              weapon?.Selector?.IsChanging != true;
            if ((!prone && !releaseAim) || !CanRecoverPeacefulPosture(bot, follower))
            {
                return;
            }

            // EndShoot releases the trigger, but the sights have their own state.
            if (releaseAim)
            {
                firearm!.SetAim(false);
            }
            if (prone)
            {
                bot.BotLay.GetUp(false);
            }
        }

        public static void CheckReloadTimeout(BotOwner? bot)
        {
            BotReload? reload = bot?.WeaponManager?.Reload;
            if (reload?.Reloading != true)
            {
                return;
            }

            float timeout = reload._reloadType == BotReload.EReloadType.MagReload
                ? BotReload.MAG_RELOAD_MAX_TIME
                : BotReload.AMMO_RELOAD_MAX_TIME;
            if (UnityEngine.Time.time - reload._reloadStartTime <= timeout)
            {
                return;
            }

            // EFT owns the reload transaction and its safe timeout thresholds. Our custom layers
            // must keep polling the same watchdog when a completion callback is lost. Vanilla only
            // clears the first timed-out transaction on a reload object, so retain the same public
            // flag fallback for a later lost callback instead of waiting forever.
            reload.CheckReloadLongTime();
            if (reload.Reloading)
            {
                reload.Reloading = false;
            }
        }

    }
}
