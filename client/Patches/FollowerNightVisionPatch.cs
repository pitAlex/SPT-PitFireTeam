using EFT;
using EFT.InventoryLogic;
using HarmonyLib;
using pitTeam.Modules;
using SPTushonka.Reflection.Patching;
using System;
using System.Linq;
using System.Reflection;
using UnityEngine;

namespace pitTeam.Patches
{
    internal class FollowerNightVisionActivatePatch : ModulePatch
    {
        // EFT 5 inlines BotNightVisionData.Activate into the bot activation path,
        // so the initialization has to run from the owner that calls it.
        protected override MethodBase GetTargetMethod()
        {
            return AccessTools.Method(typeof(BotOwner), nameof(BotOwner.Activate));
        }

        [PatchPrefix]
        private static bool PatchPrefix(BotOwner __instance)
        {
            BotNightVisionData? nightVisionData = __instance?.NightVision;
            if (nightVisionData?._owner == null || !BossPlayers.IsFollower(nightVisionData._owner))
            {
                return true;
            }

            try
            {
                nightVisionData._slotHeadwear = nightVisionData._owner.GetPlayer?.InventoryController?.Inventory?.Equipment?.GetSlot(EquipmentSlot.Headwear);
                if (nightVisionData._slotHeadwear?.ContainedItem is not CompoundItem headwear)
                {
                    return false;
                }

                NightVisionComponent nightVision = headwear.GetItemComponentsInChildren<NightVisionComponent>(true).FirstOrDefault();
                if (nightVision == null)
                {
                    return false;
                }

                nightVisionData.HaveNightVision = true;
                nightVisionData.NightVisionItem = nightVision;
                nightVisionData.TradableItem = nightVision.Item;
                nightVisionData._nightVisionAtPocket = false;
                nightVisionData._stopTryingMove = false;
                nightVisionData._nextTimeCheck = Time.time + 10f;
                nightVisionData.CheckWhatIWant();
            }
            catch (Exception ex)
            {
                Logger.LogError("[NVG] Failed to initialize follower night vision without stow behavior.");
                Logger.LogError(ex);
            }

            return false;
        }
    }

    internal class FollowerNightVisionOffPatch : ModulePatch
    {
        protected override MethodBase GetTargetMethod()
        {
            return AccessTools.Method(typeof(BotNightVisionData), nameof(BotNightVisionData.MoveToHeadPocket));
        }

        [PatchPrefix]
        private static bool PatchPrefix(BotNightVisionData __instance)
        {
            if (__instance?._owner == null || !BossPlayers.IsFollower(__instance._owner))
            {
                return true;
            }

            try
            {
                TogglableComponent togglable = __instance.NightVisionItem?.Togglable;
                if (togglable?.On == true)
                {
                    togglable.Set(false, false, false);
                }

                __instance.UsingNow = false;
                __instance._nightVisionAtPocket = false;
                __instance._stopTryingMove = false;
            }
            catch (Exception ex)
            {
                Logger.LogError("[NVG] Failed to toggle follower night vision off.");
                Logger.LogError(ex);
            }

            return false;
        }
    }

    internal class FollowerNightVisionOnPatch : ModulePatch
    {
        protected override MethodBase GetTargetMethod()
        {
            return AccessTools.Method(typeof(BotNightVisionData), nameof(BotNightVisionData.MoveToHeadAndToggleOn));
        }

        [PatchPrefix]
        private static bool PatchPrefix(BotNightVisionData __instance)
        {
            if (__instance?._owner == null || !BossPlayers.IsFollower(__instance._owner))
            {
                return true;
            }

            try
            {
                TogglableComponent togglable = __instance.NightVisionItem?.Togglable;
                if (togglable?.On == false)
                {
                    togglable.Set(true, false, false);
                }

                __instance.UsingNow = true;
                __instance._nightVisionAtPocket = false;
                __instance._stopTryingMove = false;
            }
            catch (Exception ex)
            {
                Logger.LogError("[NVG] Failed to toggle follower night vision on.");
                Logger.LogError(ex);
            }

            return false;
        }
    }
}
