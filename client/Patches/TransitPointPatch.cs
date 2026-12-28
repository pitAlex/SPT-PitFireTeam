using Comfort.Common;
using EFT;
using EFT.Interactive;
using EFT.InventoryLogic;
using EFT.Game.Spawning;
using pitTeam.Components;
using pitTeam.Modules;
using HarmonyLib;
using SPTushonka.Reflection.Patching;
using System;
using System.Collections.Generic;
using System.Reflection;

namespace pitTeam.Patches
{
    /** On extracting via transit point, remember bots the player was with so we can re-spawn them **/
    internal class TransitPointPatch : ModulePatch
    {
        protected override MethodBase GetTargetMethod()
        {
            return AccessTools.Method(typeof(TransitPoint), nameof(TransitPoint.SeparateGroupPlayers));
        }

        [PatchPostfix]
        private static void PatchPostfix(string groupId, ref bool partyIsFull)
        {
            partyIsFull = true;

            IEnumerable<IPlayer> groupPlayers = Singleton<GameWorld>.Instance.GroupPlayers(groupId, null);

            Utils.SpawnHelper.spawnMemberIdsScav.Clear();
            Utils.SpawnHelper.spawnMemberIds.Clear();
            Utils.SpawnHelper.spawnMemberIdsBoss.Clear();
            FollowerTransitStateCache.Clear();

            Dictionary<string, List<string>> protectedEquipmentByProfileId = InteractableObjects.GetStoredEquipment();

            foreach (IPlayer player in groupPlayers)
            {
                if (BossPlayers.IsPlayerBoss(player.ProfileId))
                {
                    pitAIBossPlayer boss = BossPlayers.GetBoss(player.ProfileId);
                    BossPlayers.GetFollowersByBoss(player.ProfileId).ForEach(follower =>
                    {
                        BotOwner bot = follower?.GetBot();

                        if (follower != null && bot != null && !bot.IsDead &&
                            (
                                follower.IsRosterMember ||
                                (Utils.Props.BossFollowersType.Contains(bot.Profile.Info.Settings.Role) && !Utils.Utils.FlagGet("questGoons"))
                            )
                        )
                        {
                            protectedEquipmentByProfileId.TryGetValue(bot.ProfileId, out List<string> protectedEquipmentIds);
                            List<string> trackedReturnItemIds = InteractableObjects.GetStoredItems(bot.ProfileId);
                            Profile transitProfile = FollowerTransitStateCache.TryCapture(bot, protectedEquipmentIds, trackedReturnItemIds, out Profile capturedProfile)
                                ? capturedProfile
                                : bot.Profile;
                            EFT.ProfileInfo info = transitProfile.Info;

                            bool isBoss = Utils.Props.BossFollowersType.Contains(transitProfile.Info.Settings.Role);

                            var routes = TeammateLocationAccess.Copy(player.Profile.UnlockedLocations);
                            EFT.PlayerVisualRepresentation playerVisualization = new EFT.PlayerVisualRepresentation(new JsonType.PlayerInfo
                            {
                                Level = info.Level,
                                MemberCategory = (info.Side != EPlayerSide.Savage) ? info.SelectedMemberCategory : EMemberCategory.Default,
                                SelectedMemberCategory = info.SelectedMemberCategory,
                                Nickname = info.Nickname,
                                Side = info.Side,
                                UnlockedLocations = routes,
                                Health = transitProfile.Health
                            }, transitProfile.Customization, transitProfile.Inventory.Equipment);

                            MainMenuControllerPatch.TransitPlayers.Add(new EFT.UI.Matchmaker.RaidPlayer(new EFT.GroupPlayer
                            {
                                AccountId = bot.AccountId,
                                Id = transitProfile.Id,
                                Info = new JsonType.PlayerInfo
                                {
                                    Level = info.Level,
                                    PrestigeLevel = transitProfile.PrestigeLevel,
                                    MemberCategory = info.MemberCategory,
                                    SelectedMemberCategory = info.SelectedMemberCategory,
                                    Nickname = transitProfile.GetCorrectedNickname(),
                                    Side = info.Side,
                                    SavageLockTime = player.Profile.Info.SavageLockTime,
                                    SavageNickname = player.Profile.Info.Nickname,
                                    GameVersion = info.GameVersion,
                                    HasCoopExtension = info.HasCoopExtension,
                                    UnlockedLocations = routes,
                                    Health = transitProfile.Health,
                                },
                                PlayerVisualRepresentation = playerVisualization
                            }));

                            if (player.Profile.Side == EPlayerSide.Savage) Utils.SpawnHelper.spawnMemberIdsScav.Add(bot.AccountId);
                            // Saved Goons share the account-based spawn path with ordinary roster teammates.
                            else if (isBoss && !follower.IsRosterMember) Utils.SpawnHelper.spawnMemberIdsBoss.Add(transitProfile.Info.Settings.Role);
                            else Utils.SpawnHelper.spawnMemberIds.Add(bot.AccountId);

                            Modules.Logger.LogInfo("Transitioning with " + transitProfile.Nickname);

                            Utils.Utils.FlagSet("RaidTransit", true);
                            Utils.SpawnHelper.ScavSquadSize = 0;
                        }
                    });

                }
            }
        }
    }

    internal class TransitWeaponHeatVisualPatch : ModulePatch
    {
        protected override MethodBase GetTargetMethod()
        {
            return AccessTools.Method(
                typeof(WeaponPrefab),
                nameof(WeaponPrefab.InitHotObjects),
                new Type[] { typeof(Weapon) });
        }

        [PatchPostfix]
        private static void PatchPostfix(WeaponPrefab __instance, Weapon weapon)
        {
            FollowerTransitStateCache.ResetTransitWeaponHeatVisuals(__instance, weapon);
        }
    }
}
