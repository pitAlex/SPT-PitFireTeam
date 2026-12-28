using System.Text.Json.Nodes;
using System.Text.Json;
using EFT;
using EFT.Game.Spawning;
using Comfort.Common;
using EFT.InventoryLogic;
using EFT.UI.Matchmaker;
using pitTeam.Modules;
using pitTeam.Utils;
using HarmonyLib;
using SPTushonka.Common.Http;
using SPTushonka.Common.Utils;
using SPTushonka.Reflection.Patching;
using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Threading.Tasks;
using TMPro;
using UnityEngine;
using playerGroup = System.Collections.Generic.List<EFT.UI.Matchmaker.RaidPlayer>;
using OtherProfileResult = EFT.OtherPlayerProfileDescriptor;
using ResultProfile = EFT.OtherPlayerProfile;

namespace pitTeam.Patches
{
    // Finalizer-only compatibility patch for raid startup. We still let EFT run
    // HideoutGame.Dispose normally, then suppress only the known null-ref that can
    // happen when hideout/trader-scene unload races our synthetic local raid start.
    internal class HideoutGameDisposeSyntheticRaidGuardPatch : ModulePatch
    {
        protected override MethodBase GetTargetMethod()
        {
            return AccessTools.Method(typeof(HideoutGame), "Dispose");
        }

        [PatchFinalizer]
        private static Exception PatchFinalizer(HideoutGame __instance, Exception __exception)
        {
            if (__exception == null)
            {
                return null;
            }

            // Some hideout/trader-scene unload paths can null-ref exactly as the
            // synthetic teammate flow switches the client into a local raid. This
            // finalizer is intentionally narrow: only suppress that null-ref during
            // the short raid-start window, and let every other dispose failure surface.
            if (__exception is NullReferenceException && SyntheticTeammateRaidGuard.IsRecentSyntheticRaidStart())
            {
                pitFireTeam.Log.LogWarning("[Raid] Suppressed HideoutGame.Dispose null-ref during synthetic teammate raid start.");
                pitFireTeam.Log.LogWarning(__exception);

                try
                {
                    if (__instance != null && __instance.gameObject != null)
                    {
                        UnityEngine.Object.DestroyImmediate(__instance.gameObject);
                    }
                }
                catch (Exception cleanupException)
                {
                    pitFireTeam.Log.LogWarning("[Raid] Failed fallback hideout game-object cleanup after suppressed dispose exception.");
                    pitFireTeam.Log.LogWarning(cleanupException);
                }

                return null;
            }

            return __exception;
        }
    }

    internal static class SyntheticTeammateVisualHealth
    {
        public static void Ensure(EFT.UI.Matchmaker.RaidPlayer teammate, Profile.HealthInfo referenceHealth)
        {
            if (teammate == null || referenceHealth == null)
            {
                return;
            }

            Profile.HealthInfo sourceHealth = teammate.PlayerVisualRepresentation?.Info?.Health ?? teammate.Info?.Health;
            Profile.HealthInfo normalizedHealth = Normalize(sourceHealth, referenceHealth);

            if (teammate.PlayerVisualRepresentation?.Info != null)
            {
                teammate.PlayerVisualRepresentation.Info.Health = normalizedHealth;
            }

            if (teammate.Info != null)
            {
                teammate.Info.Health = CloneHealth(normalizedHealth);
            }
        }

        public static Profile.HealthInfo Normalize(Profile.HealthInfo sourceHealth, Profile.HealthInfo referenceHealth)
        {
            if (referenceHealth == null)
            {
                return sourceHealth;
            }

            if (sourceHealth == null)
            {
                return CloneHealth(referenceHealth);
            }

            Profile.HealthInfo normalizedHealth = CloneHealth(referenceHealth);

            normalizedHealth.Energy = CloneValueInfo(sourceHealth.Energy) ?? normalizedHealth.Energy;
            normalizedHealth.Hydration = CloneValueInfo(sourceHealth.Hydration) ?? normalizedHealth.Hydration;
            normalizedHealth.Temperature = CloneValueInfo(sourceHealth.Temperature) ?? normalizedHealth.Temperature;
            normalizedHealth.Poison = CloneValueInfo(sourceHealth.Poison) ?? normalizedHealth.Poison;
            normalizedHealth.UpdateTime = sourceHealth.UpdateTime ?? normalizedHealth.UpdateTime;

            if (sourceHealth.BodyParts != null)
            {
                foreach (var bodyPart in sourceHealth.BodyParts)
                {
                    Profile.HealthInfo.BodyPartInfo clonedBodyPart = CloneBodyPart(bodyPart.Value);
                    if (clonedBodyPart != null)
                    {
                        normalizedHealth.BodyParts[bodyPart.Key] = clonedBodyPart;
                    }
                }
            }

            return normalizedHealth;
        }

        public static Profile.HealthInfo CloneHealth(Profile.HealthInfo source)
        {
            if (source == null)
            {
                return null;
            }

            Profile.HealthInfo clone = new Profile.HealthInfo
            {
                Energy = CloneValueInfo(source.Energy) ?? new Profile.HealthInfo.ValueInfo(),
                Hydration = CloneValueInfo(source.Hydration) ?? new Profile.HealthInfo.ValueInfo(),
                Temperature = CloneValueInfo(source.Temperature) ?? new Profile.HealthInfo.ValueInfo(),
                Poison = CloneValueInfo(source.Poison) ?? new Profile.HealthInfo.ValueInfo(),
                UpdateTime = source.UpdateTime,
                BodyParts = new Il2CppSystem.Collections.Generic.Dictionary<EBodyPart, Profile.HealthInfo.BodyPartInfo>()
            };

            if (source.BodyParts != null)
            {
                foreach (var bodyPart in source.BodyParts)
                {
                    Profile.HealthInfo.BodyPartInfo clonedBodyPart = CloneBodyPart(bodyPart.Value);
                    if (clonedBodyPart != null)
                    {
                        clone.BodyParts[bodyPart.Key] = clonedBodyPart;
                    }
                }
            }

            return clone;
        }

        private static Profile.HealthInfo.ValueInfo CloneValueInfo(Profile.HealthInfo.ValueInfo source)
        {
            if (source == null)
            {
                return null;
            }

            return new Profile.HealthInfo.ValueInfo
            {
                Current = source.Current,
                Minimum = source.Minimum,
                Maximum = source.Maximum,
                OverDamageReceivedMultiplier = source.OverDamageReceivedMultiplier,
                EnvironmentDamageMultiplier = source.EnvironmentDamageMultiplier
            };
        }

        private static Profile.HealthInfo.BodyPartInfo CloneBodyPart(Profile.HealthInfo.BodyPartInfo source)
        {
            if (source == null)
            {
                return null;
            }

            Profile.HealthInfo.BodyPartInfo bodyPart = new Profile.HealthInfo.BodyPartInfo
            {
                Health = CloneValueInfo(source.Health) ?? new Profile.HealthInfo.ValueInfo(),
                Effects = new Il2CppSystem.Collections.Generic.Dictionary<string, Profile.HealthInfo.EffectInfo>()
            };

            if (source.Effects == null)
            {
                return bodyPart;
            }

            foreach (var effect in source.Effects)
            {
                if (string.IsNullOrWhiteSpace(effect.Key) || effect.Value == null)
                {
                    continue;
                }

                bodyPart.Effects[effect.Key] = new Profile.HealthInfo.EffectInfo
                {
                    Time = effect.Value.Time
                };
            }

            return bodyPart;
        }
    }

    internal static class TeammateProfileRequest
    {
        private const string ProfileRoute = "/singleplayer/pitfireteam/teammate/profile";

        internal static string Fetch(string accountId) =>
            RequestHandler.PostJson(ProfileRoute, GameJson.Serialize(new { accountId }));

        // Only the HTTP request runs on the worker. EFT descriptor conversion stays
        // on the main thread with the portrait and preview that consume it.
        internal static Task<string> FetchAsync(string accountId) => Task.Run(() => Fetch(accountId));

        internal static OtherProfileResult Read(string json, string accountId)
        {
            var body = GameJson.Deserialize<FriendlyTeammateBodyResponse<OtherProfileResult>>(json);
            return body?.err == 0 && body.data?.AccountId == accountId ? body.data : null;
        }
    }

    internal static class SyntheticTeammateAutoJoinLoader
    {
        private const string AutoJoinRoute = "/singleplayer/autoteam";

        public static void EnsureLoaded(EFT.UI.Matchmaker.MatchmakerPlayersController controller)
        {
            if (controller?.CurrentPlayer?.Info == null)
            {
                return;
            }

            bool addedSyntheticTeammate = false;
            foreach (string accountId in LoadAutoJoinAccountIds())
            {
                EFT.UI.Matchmaker.RaidPlayer teammate = BuildGroupPlayer(accountId, controller);
                if (teammate == null)
                {
                    continue;
                }

                ReplaceOrAddPlayer(MainMenuControllerPatch.GroupPlayers, teammate);

                if (controller.GroupPlayers != null)
                {
                    ReplaceOrAddPlayer(controller.GroupPlayers, teammate);
                }

                addedSyntheticTeammate = true;
            }

            if (addedSyntheticTeammate)
            {
                EnsureLocalGroupOwner(controller);
            }
        }

        public static void RefreshLoadedTeammateVisuals(EFT.UI.Matchmaker.MatchmakerPlayersController controller, bool preserveVisualBindings = false)
        {
            if (controller?.CurrentPlayer?.Info == null || MainMenuControllerPatch.GroupPlayers == null || MainMenuControllerPatch.GroupPlayers.Count == 0)
            {
                return;
            }

            string currentPlayerAccountId = controller.CurrentPlayer.AccountId;
            List<string> accountIds = new List<string>();
            foreach (EFT.UI.Matchmaker.RaidPlayer player in MainMenuControllerPatch.GroupPlayers)
            {
                string accountId = player?.AccountId;
                if (string.IsNullOrWhiteSpace(accountId)
                    || string.Equals(accountId, currentPlayerAccountId, StringComparison.Ordinal)
                    || accountIds.Contains(accountId))
                {
                    continue;
                }

                accountIds.Add(accountId);
            }

            foreach (string accountId in accountIds)
            {
                EFT.UI.Matchmaker.RaidPlayer refreshed = BuildGroupPlayer(accountId, controller);
                if (refreshed == null)
                {
                    continue;
                }

                if (preserveVisualBindings && controller.GroupPlayers?.FirstOrDefault(player => player?.AccountId == accountId) is { } bound)
                {
                    // Native previews subscribe to this RaidPlayer's VisualChanged.
                    // Replacing it with the same account ID does not redraw the model.
                    // Preserve ready/leader state while refreshing visual/info bindings.
                    bound.Info = refreshed.Info;
                    bound.UpdateVisualRepresentation(refreshed.PlayerVisualRepresentation);
                    bound.InfoChanged.Invoke();
                    ReplaceOrAddPlayer(MainMenuControllerPatch.GroupPlayers, bound);
                    continue;
                }

                // EFT.UI.Matchmaker.RaidPlayer carries a full visual snapshot. If the player edits a teammate's
                // loadout after inviting them, the cached matchmaker entry must be replaced before previews render.
                ReplaceOrAddPlayer(MainMenuControllerPatch.GroupPlayers, refreshed);

                if (controller.GroupPlayers != null)
                {
                    ReplaceOrAddPlayer(controller.GroupPlayers, refreshed);
                }
            }
        }

        private static void ReplaceOrAddPlayer(IList<EFT.UI.Matchmaker.RaidPlayer> players, EFT.UI.Matchmaker.RaidPlayer teammate)
        {
            if (players == null || teammate == null || string.IsNullOrWhiteSpace(teammate.AccountId))
            {
                return;
            }

            int existingIndex = -1;
            for (int i = 0; i < players.Count; i++)
            {
                if (players[i]?.AccountId == teammate.AccountId)
                {
                    existingIndex = i;
                    break;
                }
            }

            if (existingIndex >= 0)
            {
                players[existingIndex] = teammate;
                return;
            }

            players.Add(teammate);
        }

        internal static void EnsureLocalGroupOwner(EFT.UI.Matchmaker.MatchmakerPlayersController controller)
        {
            if (controller?.CurrentPlayer == null || controller.GroupPlayers == null || controller.Group == null)
            {
                return;
            }

            if (controller.GroupPlayers.All(player => player?.AccountId != controller.CurrentPlayer.AccountId))
            {
                controller.GroupPlayers.Insert(0, controller.CurrentPlayer);
            }

            controller.CurrentPlayer.IsLeader = true;
            controller.Group.UpdateOwner(controller.CurrentPlayer);
            EFT.UI.BaseContextInteractions.RequestGlobalRedraw();
        }

        private static IReadOnlyList<string> LoadAutoJoinAccountIds()
        {
            try
            {
                string response = RequestHandler.GetJson(AutoJoinRoute);
                if (string.IsNullOrWhiteSpace(response))
                {
                    return Array.Empty<string>();
                }

                JsonNode root = JsonNode.Parse(response);
                JsonNode dataToken = root is JsonArray ? root : root["data"];
                if (dataToken is not JsonArray ids)
                {
                    return Array.Empty<string>();
                }

                return TeammateAutoJoinRuntime.FilterInviteCandidates(ids.Select(node => (string)node));
            }
            catch (Exception ex)
            {
                pitFireTeam.Log.LogWarning("[UI] Failed to load persisted auto-join teammate ids.");
                pitFireTeam.Log.LogError(ex);
                return Array.Empty<string>();
            }
        }

        private static EFT.UI.Matchmaker.RaidPlayer BuildGroupPlayer(string accountId, EFT.UI.Matchmaker.MatchmakerPlayersController controller)
        {
            var currentPlayer = controller?.CurrentPlayer;
            if (string.IsNullOrWhiteSpace(accountId) || currentPlayer?.Info == null)
            {
                return null;
            }

            try
            {
                OtherProfileResult profileResult = TeammateProfileRequest.Read(TeammateProfileRequest.Fetch(accountId), accountId);
                if (profileResult == null)
                {
                    pitFireTeam.Log.LogWarning($"[UI] Invalid auto-join profile for '{accountId}'.");
                    return null;
                }

                ResultProfile profile = new ResultProfile(profileResult);
                EFT.PlayerVisualRepresentation playerVisualization = profile.PlayerVisualRepresentation;
                if (playerVisualization?.Info == null)
                {
                    return null;
                }

                Profile.HealthInfo normalizedHealth =
                    SyntheticTeammateVisualHealth.Normalize(playerVisualization.Info.Health, currentPlayer.Info.Health);
                playerVisualization.Info.Health = normalizedHealth;
                playerVisualization.Info.UnlockedLocations = TeammateLocationAccess.ForGroup(controller);

                JsonType.PlayerInfo previewInfo = new JsonType.PlayerInfo
                {
                    Level = playerVisualization.Info.Level,
                    PrestigeLevel = playerVisualization.Info.PrestigeLevel,
                    MemberCategory = playerVisualization.Info.MemberCategory,
                    SelectedMemberCategory = playerVisualization.Info.SelectedMemberCategory,
                    Nickname = playerVisualization.Info.Nickname ?? accountId,
                    Side = playerVisualization.Info.Side,
                    SavageLockTime = currentPlayer.Info.SavageLockTime,
                    SavageNickname = currentPlayer.Info.Nickname,
                    GameVersion = currentPlayer.Info.GameVersion,
                    HasCoopExtension = currentPlayer.Info.HasCoopExtension,
                    UnlockedLocations = playerVisualization.Info.UnlockedLocations,
                    Health = SyntheticTeammateVisualHealth.CloneHealth(normalizedHealth)
                };

                return new EFT.UI.Matchmaker.RaidPlayer(new EFT.GroupPlayer
                {
                    AccountId = accountId,
                    Id = accountId,
                    Info = previewInfo,
                    PlayerVisualRepresentation = playerVisualization
                });
            }
            catch (Exception ex)
            {
                pitFireTeam.Log.LogWarning($"[UI] Failed to materialize auto-join teammate '{accountId}' for matchmaker.");
                pitFireTeam.Log.LogError(ex);
                return null;
            }
        }
    }

    internal class MatchMakerPlayerPreviewFollowerUiPatch : ModulePatch
    {
        protected override MethodBase GetTargetMethod()
        {
            return AccessTools.Method(typeof(MatchMakerPlayerPreview), nameof(MatchMakerPlayerPreview.Show));
        }

        [PatchPrefix]
        private static void PatchPrefix(EFT.UI.Matchmaker.RaidPlayer player, ref EFT.UI.Matchmaker.RaidGroupContextInteractions contextInteractions)
        {
            if (QuestCompanionPreview.IsPreview(player?.AccountId)) contextInteractions = null;
        }

        [PatchPostfix]
        private static void PatchPostfix(MatchMakerPlayerPreview __instance, EFT.UI.Matchmaker.RaidPlayer player)
        {
            try
            {
                if (__instance == null || player == null)
                {
                    return;
                }

                string accountId = player?.AccountId ?? string.Empty;
                bool isTeammate = !string.IsNullOrWhiteSpace(accountId)
                    && (QuestCompanionPreview.IsPreview(accountId) || MainMenuControllerPatch.GroupPlayers.Any(groupPlayer => groupPlayer?.AccountId == accountId));
                TextMeshProUGUI statusField = __instance._groupStatusField;
                if (statusField != null)
                {
                    statusField.gameObject.SetActive(!isTeammate);
                }

                Transform secureContainerSummary = __instance.transform.Find("FriendlyTeammateSecureContainerPreview");
                if (secureContainerSummary != null)
                {
                    secureContainerSummary.gameObject.SetActive(false);
                    UnityEngine.Object.Destroy(secureContainerSummary.gameObject);
                }
            }
            catch (Exception ex)
            {
                pitFireTeam.Log.LogWarning("[UI] Failed to update follower preview UI.");
                pitFireTeam.Log.LogError(ex);
            }
        }
    }

    /**
     * Patch to set what followers will the player start with (PMC case only)
     */
    internal class RaidStartPatch : ModulePatch
    {
        protected override MethodBase GetTargetMethod()
        {
            return AccessTools.Method(typeof(EFT.EftClientBackendSession), "SendRaidSettings");
        }
        [PatchPostfix]
        private static void PatchPostfix(EFT.EftClientBackendSession __instance, RaidSettings settings)
        {
            TeammateRaidGroup.SelectForSpawn(settings.IsPmc);

            // Legacy boss companions retain their policy; Going Rogue uses encounter diplomacy.
            bool badGuy = GameplayModeRuntime.GetEffectiveValue(pitFireTeam.badGuy);
            if (SpawnHelper.spawnMemberIdsBoss.Count > 0 && !GameplayModeRuntime.IsGoingRogueActive)
            {
                badGuy = true;
                Utils.Utils.FlagSet("isBadGuy", true);
            }

            Profile profile = __instance.GetProfileBySide(ESideType.Pmc);

            // Preview and spawn share exactly the same solo/quest/map admission.
            List<string> questCompanions = QuestCompanionPreview.RolesFor(profile, settings);
            if (questCompanions.Count > 0)
            {
                Utils.Utils.FlagSet("questGoons", true);
                SpawnHelper.spawnMemberIdsBoss.Clear();
            }

            if (questCompanions.Count > 0)
            {
                Modules.Logger.LogInfo($"[QuestCompanion] selected mode=Allegiance location={settings.LocationId} roles={string.Join(",", questCompanions)} selectedMembers=0");
                questCompanions.ForEach(companion =>
                {
                    if (companion == "bossKnight")
                    {
                        SpawnHelper.spawnMemberIdsBoss.Add(WildSpawnType.bossKnight);
                    }
                    else if (companion == "followerBigPipe")
                    {
                        SpawnHelper.spawnMemberIdsBoss.Add(WildSpawnType.followerBigPipe);
                    }
                    else if (companion == "followerBirdEye")
                    {
                        SpawnHelper.spawnMemberIdsBoss.Add(WildSpawnType.followerBirdEye);
                    }

                });
            }

            if (GameplayModeRuntime.GetEffectiveValue(pitFireTeam.badGuy)) Utils.Utils.FlagSet("isBadGuy", true);
            if (GameplayModeRuntime.GetEffectiveValue(pitFireTeam.pitFireTeamFLAG)) Utils.Utils.FlagSet("pitFireTeam", true);
        }
    }
    internal static class MainMenuControllerPatch
    {
        public static playerGroup GroupPlayers = new playerGroup();
        public static readonly playerGroup TransitPlayers = new playerGroup();
    }

    // EFT can inline AddPlayerToGroup. Reconcile actual membership by account,
    // before native preview construction and on changes during confirmation.
    internal static class TeammateRaidGroup
    {
        internal static bool Synchronize(MatchmakerPlayersController controller, string confirmedInvite = null)
        {
            var current = controller?.CurrentPlayer;
            var live = controller?.GroupPlayers;
            if (live == null || string.IsNullOrWhiteSpace(current?.AccountId)) return false;

            var selected = MainMenuControllerPatch.GroupPlayers;
            var next = new playerGroup();
            var seen = new HashSet<string>(StringComparer.Ordinal);
            bool joined = false;
            for (int i = 0; i < live.Count; i++)
            {
                var player = live[i];
                string id = player?.AccountId;
                if (string.IsNullOrWhiteSpace(id) || id == current.AccountId ||
                    QuestCompanionPreview.IsPreview(id) || !seen.Add(id)) continue;

                var previous = selected.FirstOrDefault(member => member?.AccountId == id);
                bool existing = previous != null;
                bool legacy = LegacyRole(player).HasValue;
                if (!existing && id != confirmedInvite && !legacy &&
                    !TeammateGroupContextMenuButtonsPatch.IsTeammateAccountId(id)) continue;

                if (!existing)
                {
                    TeammateAutoJoinRuntime.ClearSuppression(id);
                    joined = true;
                }
                next.Add(player);
                if (!legacy && previous?.Pointer != player.Pointer)
                {
                    NormalizeTeammateIconCategory(player);
                    if (current.Info?.Health != null && player.PlayerVisualRepresentation?.Info != null)
                        SyntheticTeammateVisualHealth.Ensure(player, current.Info.Health);
                }
            }

            bool changed = joined || selected.Count != next.Count;
            // Keep the live wrappers even if EFT rebuilt the same group.
            selected.Clear();
            selected.AddRange(next);
            if (joined)
            {
                QuestCompanionPreview.Remove();
                CompanionRaidPreparation.InvalidateQuest();
            }
            if (changed) Modules.Logger.LogInfo($"[Raid] Synced raid group. selectedMembers={next.Count}");
            return changed;
        }

        private static WildSpawnType? LegacyRole(RaidPlayer player) => player?.Id switch
        {
            "677c4e0cc7a538c4210d4d47" => WildSpawnType.bossKnight,
            "677c4e0cc7a538c4210d4d48" => WildSpawnType.followerBigPipe,
            "677c4e0cc7a538c4210d4d49" => WildSpawnType.followerBirdEye,
            _ => null
        };

        internal static void ClearSpawnSelection()
        {
            SpawnHelper.spawnMemberIds.Clear();
            SpawnHelper.spawnMemberIdsScav.Clear();
            SpawnHelper.spawnMemberIdsBoss.Clear();
        }

        internal static void SelectForSpawn(bool isPmc)
        {
            ClearSpawnSelection();
            foreach (var player in MainMenuControllerPatch.GroupPlayers)
            {
                if (LegacyRole(player) is { } role) SpawnHelper.spawnMemberIdsBoss.Add(role);
                else if (isPmc) SpawnHelper.spawnMemberIds.Add(player.AccountId);
                else if (SpawnHelper.ScavSquad) SpawnHelper.spawnMemberIdsScav.Add(player.AccountId);
            }
            Modules.Logger.LogInfo($"[Raid] Selected for spawn. pmc={SpawnHelper.spawnMemberIds.Count} scav={SpawnHelper.spawnMemberIdsScav.Count} legacy={SpawnHelper.spawnMemberIdsBoss.Count}");
        }

        private static void NormalizeTeammateIconCategory(EFT.UI.Matchmaker.RaidPlayer player)
        {
            // GroupCharacter carries MemberCategory; an absent selected field deserializes as Default.
            EMemberCategory category = player.Info?.MemberCategory ??
                player.PlayerVisualRepresentation?.Info?.MemberCategory ?? EMemberCategory.Unheard;
            if (player.Info != null)
            {
                player.Info.MemberCategory = category;
                player.Info.SelectedMemberCategory = category;
            }

            if (player.PlayerVisualRepresentation?.Info != null)
            {
                player.PlayerVisualRepresentation.Info.MemberCategory = category;
                player.PlayerVisualRepresentation.Info.SelectedMemberCategory = category;
            }
        }
    }

    internal class MatchmakerPlayerControllerClassDisbandGroupPatch : ModulePatch
    {
        protected override MethodBase GetTargetMethod()
        {
            return AccessTools.Method(typeof(EFT.UI.Matchmaker.BaseMatchmakerController<RaidSettings>), nameof(EFT.UI.Matchmaker.BaseMatchmakerController<RaidSettings>.RemoveGroup));
        }

        [PatchPrefix]
        private static void PatchPrefix(BaseMatchmakerController<RaidSettings> __instance)
        {
            if (__instance.TryCast<MatchmakerPlayersController>() is not { } matchmaker) return;
            MainMenuControllerPatch.GroupPlayers.Clear();
            CompanionAcceptScreenPreparation.GroupRemoved(matchmaker);
        }

        [PatchPostfix]
        private static void PatchPostfix(BaseMatchmakerController<RaidSettings> __instance)
        {
            if (__instance.TryCast<MatchmakerPlayersController>() is { } matchmaker)
            {
                CompanionAcceptScreenPreparation.Refresh(matchmaker);
                CompanionAcceptScreenPreparation.Observe(matchmaker);
            }
        }
    }

    internal class MatchmakerPlayerControllerClassAbortPatch : ModulePatch
    {
        protected override MethodBase GetTargetMethod()
        {
            return AccessTools.DeclaredMethod(typeof(MatchmakerPlayersController), nameof(MatchmakerPlayersController.MatchingAbort));
        }

        [PatchPrefix]
        private static void PatchPrefix(MatchmakerPlayersController __instance)
        {
            CompanionAcceptScreenPreparation.Abort(__instance);
        }
    }

    internal class ContextInteractionsPlayerRemovePatch : ModulePatch
    {
        protected override MethodBase GetTargetMethod() =>
            AccessTools.DeclaredMethod(typeof(RaidGroupContextInteractions), nameof(RaidGroupContextInteractions.ExecuteInteractionInternal),
                new[] { typeof(ERaidPlayerButton) });

        [PatchPrefix]
        private static bool PatchPrefix(RaidGroupContextInteractions __instance, ERaidPlayerButton __0)
        {
            if (__0 != ERaidPlayerButton.RemovePlayer) return true;
            return !TryRemove(__instance);
        }

        // EFT inlines RemovePlayer into ExecuteInteractionInternal. My Squad
        // enters here directly after its own confirmation.
        internal static bool TryRemove(RaidGroupContextInteractions context, string confirmedTeammate = null)
        {
            string id = context?._selectedPlayer?.AccountId;
            if (QuestCompanionPreview.IsPreview(id)) return true;
            var controller = context?._matchmakerPlayersController?.TryCast<MatchmakerPlayersController>();
            if (string.IsNullOrWhiteSpace(id) || controller?.GroupPlayers == null ||
                controller.CurrentPlayer?.AccountId == id) return false;

            var selected = MainMenuControllerPatch.GroupPlayers;
            if (id != confirmedTeammate && !selected.Any(player => player?.AccountId == id) &&
                !TeammateGroupContextMenuButtonsPatch.IsTeammateAccountId(id)) return false;

            return RemoveConfirmed(controller, id);
        }

        internal static bool RemoveConfirmed(MatchmakerPlayersController controller, string id, bool permanentlyDeleted = false)
        {
            if (string.IsNullOrWhiteSpace(id) || controller?.CurrentPlayer?.AccountId == id) return false;
            var group = controller?.GroupPlayers;
            // Remove duplicate wrappers before the final removal. ItemsChanged can
            // otherwise observe a second copy as a new invitation and re-enable auto-join.
            int index = -1;
            for (int i = (group?.Count ?? 0) - 1; i >= 0; i--)
            {
                if (group[i]?.AccountId != id) continue;
                if (index >= 0) group.RemoveAt(index);
                index = i;
            }
            if (index < 0 && !permanentlyDeleted) return false;

            TeammateAutoJoinRuntime.MarkSuppressed(id);
            MainMenuControllerPatch.GroupPlayers.RemoveAll(player => player?.AccountId == id);
            SpawnHelper.spawnMemberIds.RemoveAll(account => account == id);
            SpawnHelper.spawnMemberIdsScav.RemoveAll(account => account == id);
            CompanionRaidPreparation.Remove(id);
            if (index < 0) return true;

            group.RemoveAt(index);
            if (group.Count <= 1) controller.Group?.RemoveOwner();
            EFT.UI.BaseContextInteractions.RequestGlobalRedraw();
            CompanionAcceptScreenPreparation.Refresh(controller);
            return true;
        }
    }

    internal static class CompanionAcceptScreenPreparation
    {
        private static MatchMakerAcceptScreen _screen;
        private static RaidSettings _settings, _offlineSettings;
        private static MatchmakerPlayersController _controller;
        private static Profile _profile;
        private static Il2CppSystem.Action _unsubscribe;
        private static bool _refreshing;
        private static ERaidMode? _priorMode, _priorOfflineMode;

        internal static void Begin(MatchMakerAcceptScreen screen, RaidSettings settings, RaidSettings offlineSettings,
            MatchmakerPlayersController controller, Profile profile)
        {
            Detach();
            _screen = screen;
            _settings = settings;
            _offlineSettings = offlineSettings;
            _controller = controller?.CurrentPlayer?.Info != null ? controller : null;
            _profile = profile;
            _priorMode = _priorOfflineMode = null;
        }

        internal static void Observe(MatchmakerPlayersController controller)
        {
            if (_screen == null || controller?.GroupPlayers == null) return;
            if (controller.Pointer != _controller?.Pointer)
            {
                // Some menu paths only initialize the controller during Show.
                Detach();
                _controller = controller;
                SyntheticTeammateAutoJoinLoader.EnsureLoaded(controller);
                Refresh(controller);
            }
            if (_unsubscribe == null)
                _unsubscribe = controller.GroupPlayers.ItemsChanged.Subscribe(OnGroupChanged);
            OnGroupChanged();
        }

        private static void OnGroupChanged() => Refresh(_controller, onlyIfChanged: true);

        private static void Detach()
        {
            var unsubscribe = _unsubscribe;
            _unsubscribe = null;
            try { unsubscribe?.Invoke(); }
            catch (Exception ex) { Modules.Logger.LogError("[Raid] Group unsubscribe failed: " + ex); }
        }

        internal static void End(MatchMakerAcceptScreen screen)
        {
            if (_screen == null || _screen.Pointer != screen?.Pointer) return;
            _screen = null;
            _settings = _offlineSettings = null;
            _priorMode = _priorOfflineMode = null;
            _controller = null;
            _profile = null;
            Detach();
            QuestCompanionPreview.Remove();
        }

        internal static void Abort(MatchmakerPlayersController controller)
        {
            if (_controller != null && controller?.Pointer != _controller.Pointer) return;
            RestoreModes();
            if (_screen != null) End(_screen);
            else QuestCompanionPreview.Remove(); // Loading has a separate preview.
            MainMenuControllerPatch.GroupPlayers.Clear();
            TeammateRaidGroup.ClearSpawnSelection();
            CompanionRaidPreparation.RemoveAll();
            CompanionRaidPreparation.Reset();
        }

        internal static void GroupRemoved(MatchmakerPlayersController controller)
        {
            if (controller?.Pointer == _controller?.Pointer) Detach();
            CompanionRaidPreparation.RemoveAll();
        }

        private static void RestoreModes()
        {
            if (_priorMode.HasValue && _settings?.RaidMode == ERaidMode.Local) _settings.RaidMode = _priorMode.Value;
            if (_priorOfflineMode.HasValue && _offlineSettings?.RaidMode == ERaidMode.Local) _offlineSettings.RaidMode = _priorOfflineMode.Value;
            _priorMode = _priorOfflineMode = null;
        }

        internal static void Refresh(MatchmakerPlayersController controller, bool onlyIfChanged = false)
        {
            if (_refreshing || _screen == null || _settings == null || controller?.CurrentPlayer == null ||
                controller.Pointer != _controller?.Pointer) return;
            // Quest previews and refreshed visuals can themselves raise ItemsChanged.
            _refreshing = true;
            try
            {
                if (!TeammateRaidGroup.Synchronize(controller) && onlyIfChanged) return;
                var mode = _settings.RaidMode;
                var offlineMode = _offlineSettings?.RaidMode;
                if (SyntheticTeammateRaidGuard.KeepLocal(_profile, _settings, _offlineSettings))
                {
                    _priorMode ??= mode;
                    _priorOfflineMode ??= offlineMode;
                }
                else RestoreModes();
                var questRoles = QuestCompanionPreview.RolesFor(_profile, _settings);
                CompanionRaidPreparation.Prepare(_settings, MainMenuControllerPatch.GroupPlayers.Select(player => player.AccountId), questRoles: questRoles);
                QuestCompanionPreview.RefreshAll(controller, questRoles);
                SyntheticTeammateAutoJoinLoader.RefreshLoadedTeammateVisuals(controller, preserveVisualBindings: true);
            }
            catch (Exception ex) { Modules.Logger.LogError("[CompanionRaidKit] Accept-screen group refresh failed: " + ex); }
            finally { _refreshing = false; }
        }
    }

    internal class CompanionAcceptScreenClosePatch : ModulePatch
    {
        protected override MethodBase GetTargetMethod() => AccessTools.Method(typeof(MatchMakerAcceptScreen), nameof(MatchMakerAcceptScreen.Close));
        [PatchPrefix]
        private static void Prefix(MatchMakerAcceptScreen __instance) => CompanionAcceptScreenPreparation.End(__instance);
    }

    /** Ensure raid loading screen reflects the correct number of players based on raid group instead of original group **/
    internal class MatchmakerTimeHasComeShowPatch : ModulePatch
    {
        protected override MethodBase GetTargetMethod()
        {
            return AccessTools.Method(typeof(MatchmakerTimeHasCome), nameof(MatchmakerTimeHasCome.Show),
                new[] { typeof(MatchmakerTimeHasCome.TimeHasComeScreenController) });
        }
        [PatchPrefix]
        private static void PatchPrefix(MatchmakerTimeHasCome.TimeHasComeScreenController controller)
        {
            RaidSettings raidSettings = controller?.RaidSettings;
            IEftSession session = controller?.Session;
            MatchmakerPlayersController matchmaker = controller?.Matchmaker;
            if (raidSettings == null || session == null || matchmaker == null) return;
            if (!raidSettings.IsPmc) MainMenuControllerPatch.GroupPlayers.Clear();
            SyntheticTeammateAutoJoinLoader.RefreshLoadedTeammateVisuals(matchmaker);
            if (!raidSettings.isInTransition && !Utils.Utils.FlagGet("RaidTransit"))
                QuestCompanionPreview.RefreshAll(matchmaker, QuestCompanionPreview.RolesFor(session.Profile, raidSettings));

            if (matchmaker?.GroupPlayers?.List == null)
            {
                return;
            }

            var raidGroup = matchmaker.GroupPlayers.List;
            EFT.UI.Matchmaker.RaidPlayer currentPlayer = matchmaker.CurrentPlayer;
            if (currentPlayer != null)
            {
                int currentIndex = -1;
                for (int i = 0; i < raidGroup.Count; i++)
                {
                    if (raidGroup[i]?.AccountId != currentPlayer.AccountId) continue;
                    currentIndex = i;
                    break;
                }
                if (currentIndex < 0)
                {
                    raidGroup.Insert(0, currentPlayer);
                }
                else if (currentIndex > 0)
                {
                    raidGroup.RemoveAt(currentIndex);
                    raidGroup.Insert(0, currentPlayer);
                }
            }

            Profile.HealthInfo currentHealth = matchmaker.CurrentPlayer?.Info?.Health;

            try
            {
                foreach (var item in MainMenuControllerPatch.GroupPlayers)
                {
                    if (currentHealth != null)
                    {
                        SyntheticTeammateVisualHealth.Ensure(item, currentHealth);
                    }

                    try
                    {
                        if (raidGroup.All(x => x.AccountId != item.AccountId))
                        {
                            raidGroup.Add(item);
                        }
                    }
                    catch (Exception ex)
                    {
                        pitFireTeam.Log.LogWarning($"[Raid] Failed to add teammate {item?.AccountId} to raid group on MatchmakerTimeHasComeShow");
                        pitFireTeam.Log.LogError(ex);
                    }
                }
            }
            catch (Exception ex)
            {
                pitFireTeam.Log.LogWarning("[Raid] Failed to inject teammates into MatchmakerTimeHasCome");
                pitFireTeam.Log.LogError(ex);
                return;
            }

            if (MainMenuControllerPatch.TransitPlayers.Count > 0)
            {
                try
                {
                    foreach (var item in MainMenuControllerPatch.TransitPlayers)
                    {
                        var player = raidGroup.FirstOrDefault(x => x.AccountId == item.AccountId);
                        if (player == null)
                        {
                            if (currentHealth != null)
                            {
                                SyntheticTeammateVisualHealth.Ensure(item, currentHealth);
                            }

                            try
                            {
                                raidGroup.Add(item);
                            }
                            catch (Exception ex)
                            {
                                pitFireTeam.Log.LogWarning($"[Raid] Failed to add transit player {item?.AccountId} to raid group");
                                pitFireTeam.Log.LogError(ex);
                            }
                        }
                    }

                    MainMenuControllerPatch.TransitPlayers.Clear();
                }
                catch (Exception ex)
                {
                    pitFireTeam.Log.LogWarning("[Raid] Failed to process transit players on MatchmakerTimeHasCome");
                    pitFireTeam.Log.LogError(ex);
                }
            }
        }
    }

    internal class PartyInfoPanelEquipmentHealthPatch : ModulePatch
    {
        protected override MethodBase GetTargetMethod()
        {
            return AccessTools.Method(typeof(PartyInfoPanel), nameof(PartyInfoPanel.Show),
                new[] { typeof(Diz.Binding.BindableList<RaidPlayer>), typeof(Profile), typeof(bool) });
        }

        [PatchPrefix]
        private static void PatchPrefix(Diz.Binding.BindableList<RaidPlayer> __0, Profile __1)
        {
            try
            {
                if (__0?.List == null || __1?.Health == null) return;
                foreach (var player in __0.List)
                {
                    if (player != null && MainMenuControllerPatch.GroupPlayers.Any(p => p.AccountId == player.AccountId))
                        SyntheticTeammateVisualHealth.Ensure(player, __1.Health);
                }
            }
            catch (Exception ex)
            {
                pitFireTeam.Log.LogWarning("[UI] Failed to normalize teammate health before showing party equipment.");
                pitFireTeam.Log.LogError(ex);
            }
        }
    }

    internal class MatchMakerAcceptScreenPatch : ModulePatch
    {
        protected override MethodBase GetTargetMethod()
        {
            return AccessTools.Method(typeof(MatchMakerAcceptScreen), "Show", new Type[] { typeof(EFT.IEftSession), typeof(RaidSettings), typeof(RaidSettings) });

        }

        [PatchPrefix]
        private static void PatchPrefix(MatchMakerAcceptScreen __instance, EFT.IEftSession session, RaidSettings raidSettings, RaidSettings offlineRaidSettings)
        {
            try
            {
                EFT.UI.Matchmaker.MatchmakerPlayersController controller = __instance.MatchmakerPlayersController;
                // SetReadyStatus is inlined here in the SPT 5 client.
                if (SquadSideSelectionFlow.SquadModeActive) SquadSideSelectionFlow.Deactivate("play-ready-screen");
                CompanionAcceptScreenPreparation.Begin(__instance, raidSettings, offlineRaidSettings, controller, session.Profile);
                SyntheticTeammateAutoJoinLoader.EnsureLoaded(controller);
                CompanionAcceptScreenPreparation.Refresh(controller);
            }
            catch (Exception ex)
            {
                pitFireTeam.Log.LogWarning("[UI] Failed to inject teammates in MatchMakerAcceptScreenPatch prefix");
                pitFireTeam.Log.LogError(ex);
            }
        }

        [PatchPostfix]
        private static void PatchPostfix(MatchMakerAcceptScreen __instance, EFT.IEftSession session, RaidSettings raidSettings, RaidSettings offlineRaidSettings)
        {
            try
            {
                // Show can finish initializing the controller or replace a settings copy.
                EFT.UI.Matchmaker.MatchmakerPlayersController controller = __instance.MatchmakerPlayersController;
                CompanionAcceptScreenPreparation.Observe(controller);
                SyntheticTeammateRaidGuard.KeepLocal(session.Profile, __instance._raidSettings, offlineRaidSettings);
                MatchMakerGroupPreview groupPreview = __instance._groupPreview;
                RaidSettings raidSettings_0 = __instance._raidSettings;
                string string_2 = __instance._currentProfileAid;

                if (controller == null || groupPreview == null || raidSettings_0 == null)
                {
                    return;
                }

                // Rebuild the entire group preview with updated controller.GroupPlayers
                groupPreview.Show(string_2, controller, raidSettings_0,
                    new Func<RaidPlayer, bool, bool, EFT.UI.Matchmaker.RaidGroupContextInteractions>(
                        (player, showProfile, inLobby) => controller.GetContextInteractions(player, showProfile, inLobby, false)));
                // EFT only owns this disposable in its non-local branch. We reopen
                // the local group preview above, so give it the same close lifetime.
                if (raidSettings_0.Local)
                {
                    var lifetime = __instance.UI;
                    if (lifetime == null) throw new InvalidOperationException("Confirmation screen UI lifetime is unavailable.");
                    lifetime.AddDisposable<MatchMakerGroupPreview>(groupPreview);
                }

                Modules.Logger.LogInfo($"[UI] Rebuilt group preview with {controller.GroupPlayers.Count} players");
            }
            catch (Exception ex)
            {
                pitFireTeam.Log.LogWarning("[UI] Failed to rebuild group preview in postfix");
                pitFireTeam.Log.LogError(ex);
            }
        }
    }

    internal class SelectSpawnPointPatch : ModulePatch
    {
        protected override MethodBase GetTargetMethod()
        {
            InterfaceMapping interfaceMap = typeof(EFT.Game.Spawning.SpawnSystem)
                .GetInterfaceMap(typeof(ISpawnSystem));
            MethodInfo interfaceMethod = AccessTools.Method(
                typeof(ISpawnSystem),
                nameof(ISpawnSystem.SelectSpawnPoint));
            int methodIndex = Array.IndexOf(interfaceMap.InterfaceMethods, interfaceMethod);
            return methodIndex >= 0 ? interfaceMap.TargetMethods[methodIndex] : null;
        }
        [PatchPrefix]
        private static void PatchPrefix(ref ESpawnCategory category, EPlayerSide side, string groupId, string teamId, IPlayer person, string infiltration, string profileId)
        {
            if (!pitFireTeam.spawnPoint.Value || infiltration == "Hideout") return;

            if (!string.IsNullOrEmpty(profileId))
            {
                int transitCount;
                if (EFT.TransitController.IsTransit(profileId, out transitCount))
                {
                    return;
                }
            }

            // switch to coop mode if the player has followers
            if (category == ESpawnCategory.Player && person == null)
            {
                if (SpawnHelper.spawnMemberIds.Count > 0 || SpawnHelper.spawnMemberIdsBoss.Count > 0)
                {
                    category = ESpawnCategory.Coop;
                }
            }
        }
    }
}
