using Comfort.Common;
using Il2CppInterop.Runtime;
using EFT;
using EFT.InventoryLogic;
using EFT.UI;
using pitTeam.Utils;
using SPTushonka.Common.Http;
using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using dropDownItem = EFT.Customization.CustomizationSuite;
using MainThread = SPTushonka.Reflection.Il2Cpp.MainThread;
using ResultProfile = EFT.OtherPlayerProfile;

namespace pitTeam.Patches
{
    internal partial class OtherPlayerProfileScreenPatch
    {
        private static string GetSocialUiText(string key)
        {
            return pitFireTeam.GetSocialUiText(key);
        }

        private static void EnsureBodySuccess(string responseJson)
        {
            DeserializeBodySuccess<object>(responseJson);
        }

        private static FriendlyTeammateBodyResponse<T> DeserializeBodySuccess<T>(string responseJson)
        {
            if (string.IsNullOrWhiteSpace(responseJson))
            {
                return null;
            }

            FriendlyTeammateBodyResponse<T> body = null;
            try
            {
                body = GameJson.Deserialize<FriendlyTeammateBodyResponse<T>>(responseJson);
            }
            catch
            {
                return null;
            }

            if (body != null && body.err != 0)
            {
                throw new InvalidOperationException(body.errmsg ?? "Unknown teammate backend error");
            }

            return body;
        }

        private static FriendlyTeammateProfileOptions TryLoadProfileOptions(string accountId)
        {
            try
            {
                string responseJson = RequestHandler.PostJson(OptionsRoute, SerializeBody(new { aid = accountId }));
                FriendlyTeammateBodyResponse<FriendlyTeammateProfileOptions> body =
                    GameJson.Deserialize<FriendlyTeammateBodyResponse<FriendlyTeammateProfileOptions>>(responseJson);

                if (body != null && body.err != 0) return null;
                if (body?.data != null)
                {
                    return body.data;
                }

                return GameJson.Deserialize<FriendlyTeammateProfileOptions>(responseJson);
            }
            catch (Exception ex)
            {
                pitFireTeam.Log.LogError($"[UI] Failed to load teammate profile options for '{accountId}'.");
                pitFireTeam.Log.LogError(ex);
                return null;
            }
        }

        private static string SerializeBody(object body)
        {
            return GameJson.Serialize(body);
        }


        private static void HideProfileActions(OtherPlayerProfileScreen screen)
        {
            ReportPanel reportPanel = ReportPanelField?.GetValue(screen) as ReportPanel;
            if (reportPanel != null)
            {
                reportPanel.Close();
                reportPanel.gameObject.SetActive(false);
            }
        }

        private static void ClearProfileRightSideContent(OtherPlayerProfileScreen screen)
        {
            HideProfileRightSideRoot(screen, screen?.transform.Find("Overall")?.gameObject);
            Transform rightSide = screen?.transform.Find("RightSide")
                ?? FindChildRecursive(screen?.transform, "RightSide");
            if (rightSide != null)
            {
                foreach (Transform child in rightSide)
                {
                    HideProfileRightSideRoot(screen, child.gameObject);
                }
            }
            HideProfileRightSideRoot(screen, OverallStatsPanelField?.GetValue(screen) as Component);
            HideProfileRightSideRoot(screen, AchievementsProgressBlockField?.GetValue(screen) as Component);
            HideProfileRightSideRoot(screen, AchievementsBlockPlaceholderField?.GetValue(screen) as GameObject);
            HideProfileRightSideRoot(screen, WeaponsBlockPlaceholderField?.GetValue(screen) as GameObject);
            HideProfileRightSideRoot(screen, NonWeaponItemsBlockPlaceholderField?.GetValue(screen) as GameObject);
            HideProfileRightSideRoot(screen, WeaponsGridLayoutGroupField?.GetValue(screen) as Component);
            HideProfileRightSideRoot(screen, NonWeaponItemsGridLayoutGroupField?.GetValue(screen) as Component);
        }

        private static void HideProfileRightSideRoot(OtherPlayerProfileScreen screen, Component component)
        {
            HideProfileRightSideRoot(screen, component?.gameObject);
        }

        private static void HideProfileRightSideRoot(OtherPlayerProfileScreen screen, GameObject target)
        {
            if (screen == null || target == null)
            {
                return;
            }

            GameObject root = ResolveProfileSectionRoot(screen.transform, target.transform);
            HideProfileElement(root);
        }

        private static void HideProfileElement(GameObject root)
        {
            if (root == null || HiddenRightSideRoots.ContainsKey(root))
            {
                return;
            }

            HiddenRightSideRoots[root] = root.activeSelf;
            root.SetActive(false);
        }

        private static GameObject ResolveProfileSectionRoot(Transform screenRoot, Transform target)
        {
            if (screenRoot == null || target == null)
            {
                return null;
            }

            Transform rightSideRoot = screenRoot.Find("RightSide")
                ?? FindChildRecursive(screenRoot, "RightSide");
            if (rightSideRoot != null && target.IsChildOf(rightSideRoot))
            {
                Transform currentRightSide = target;
                while (currentRightSide.parent != null && currentRightSide.parent != rightSideRoot)
                {
                    currentRightSide = currentRightSide.parent;
                }

                return currentRightSide == rightSideRoot ? null : currentRightSide.gameObject;
            }

            Transform current = target;
            while (current.parent != null && current.parent != screenRoot)
            {
                current = current.parent;
            }

            return current == screenRoot ? null : current.gameObject;
        }

        private static void DisplayClothingOptions(
            EFT.PlayerVisualRepresentation playerVisualRepresentation,
            InventoryPlayerModelWithStatsWindow window,
            InventoryController inventoryController,
            InventoryClothingSelectionPanel panel,
            FriendlyTeammateProfileOptions options,
            string profileVersion
        )
        {
            EFT.CustomizationSolver solver = Singleton<EFT.CustomizationSolver>.Instance;
            MongoID selectedBody = playerVisualRepresentation.Customization[EBodyModelPart.Body];
            MongoID selectedFeet = playerVisualRepresentation.Customization[EBodyModelPart.Feet];
            HashSet<string> ownedBodyIds = new HashSet<string>(
                options.OwnedBodyCustomizationIds ?? new List<string>(),
                StringComparer.OrdinalIgnoreCase);
            HashSet<string> ownedFeetIds = new HashSet<string>(
                options.OwnedFeetCustomizationIds ?? new List<string>(),
                StringComparer.OrdinalIgnoreCase);

            ownedBodyIds.Add(selectedBody.ToString());
            ownedFeetIds.Add(selectedFeet.ToString());

            IEnumerable<dropDownItem> followerOwnedSuites = solver._customizationSuiteTemplates.Values
                .Where(suite =>
                    (suite?.TryCast<EFT.Customization.UpperBodySuit>() != null && ownedBodyIds.Contains(suite.MainBodyPartItem.ToString()))
                    || (suite?.TryCast<EFT.Customization.LowerBodySuit>() != null && ownedFeetIds.Contains(suite.MainBodyPartItem.ToString())));

            IEnumerable<dropDownItem> availableSuites =
                solver.GetAvailableSuites(EPlayerSide.Bear, profileVersion)
                .Concat(solver.GetAvailableSuites(EPlayerSide.Usec, profileVersion))
                .Concat(solver.GetAvailableSuites(EPlayerSide.Savage, profileVersion))
                .Concat(followerOwnedSuites)
                .Where(suite => suite != null)
                .GroupBy(suite => suite.Id.ToString(), StringComparer.OrdinalIgnoreCase)
                .Select(group => group.First());

            List<dropDownItem> upper = new List<dropDownItem>();
            List<dropDownItem> lower = new List<dropDownItem>();
            dropDownItem currentUpper = null;
            dropDownItem currentLower = null;

            foreach (dropDownItem suite in availableSuites)
            {
                if (suite.TryCast<EFT.Customization.UpperBodySuit>() != null)
                {
                    upper.Add(suite);
                }
                else if (suite.TryCast<EFT.Customization.LowerBodySuit>() != null)
                {
                    lower.Add(suite);
                }

                if (selectedBody == suite.MainBodyPartItem)
                {
                    currentUpper = suite;
                }
                else if (selectedFeet == suite.MainBodyPartItem)
                {
                    currentLower = suite;
                }
            }

            panel.Show(upper.ToNativeList(), currentUpper, lower.ToNativeList(), currentLower, false, new Action<dropDownItem>(suite =>
            {
                suite.SetClothingsToProfile(playerVisualRepresentation.Customization);
                if (window._playerModelView.gameObject.activeSelf)
                {
                    window._playerModelView.Close();
                }
                window.ShowPreview(playerVisualRepresentation, inventoryController);
                PlayerModelWithStatsWindow_OnCustomizationChanged(suite);
            }));
        }

        internal static bool PrepareTeammateClothingTooltip(InventoryCustomizationSelectorButton button)
        {
            if (ActiveProfileScreen == null || ViewedProfile == null) return true;
            if (button == null) return false;
            if (button._tooltipController?._tooltip != null) return true;

            // Selector popups can live outside the model's clothing panel. Both
            // native pointer handlers dereference the controller without a null check.
            var selector = button.GetComponentInParent<InventoryCustomizationSelector>();
            if (selector == null) return false;

            var controller = selector._tooltipController;
            if (controller?._tooltip == null)
            {
                SimpleTooltip tooltip = ItemUiContext.Instance?.Tooltip;
                if (tooltip == null) return false;
                if (controller == null)
                    selector._tooltipController = new InventoryCustomizationSelector.TooltipController(tooltip);
                else
                    controller._tooltip = tooltip;
            }
            button.Init(selector._tooltipController);
            return button._tooltipController?._tooltip != null;
        }

        private static void DisplayTacticOptions(RectTransform row, ResultProfile profile, InventoryController inventoryController,
            InventoryPlayerModelWithStatsWindow window, FriendlyTeammateProfileOptions options)
        {
            if (options.LockCombatSettings) return;

            var tactics = options.Tactics?
                .Where(tactic => !string.IsNullOrWhiteSpace(tactic?.Id) && !IsUnavailableTactic(tactic.Id))
                .Select(tactic => tactic.Id)
                .ToList() ?? new List<string>();
            if (tactics.Count == 0) tactics.AddRange(new[] { "Rifleman", "Marksman" });

            DropDownBox dropdown = CreateProfileDropdown(row.Find("Lower") as RectTransform);
            if (dropdown == null) return;

            int appliedIndex = Math.Max(0, tactics.FindIndex(tactic =>
                string.Equals(tactic, options.CurrentTactic?.Trim(), StringComparison.OrdinalIgnoreCase)));
            dropdown.Show(tactics.Select(GetTacticDisplayName).ToList().ToNativeList());
            dropdown.UpdateValue(appliedIndex, false);
            ProfileDropdowns.SubscribeEvent<int>(dropdown.OnValueChanged, index =>
            {
                if (index < 0 || index >= tactics.Count || index == appliedIndex || ActiveProfileScreen == null) return;
                try
                {
                    string tactic = tactics[index];
                    string responseJson = RequestHandler.PostJson(TacticRoute, SerializeBody(new FriendlyTeammateTacticRequest
                    {
                        aid = profile.AccountId,
                        tactic = tactic
                    }));
                    if (DeserializeBodySuccess<object>(responseJson) == null)
                        throw new InvalidOperationException("Teammate tactic save was not confirmed.");

                    appliedIndex = index;
                    Modules.Logger.LogInfo($"[UI] Persisted teammate tactic '{tactic}' for '{profile.AccountId}'.");
                    SetProficiencyAggressionForTactic(tactic);
                    MarkSquadRosterDirty(profile.AccountId);
                    RefreshPlayerVisualization(profile, inventoryController, window);
                }
                catch (Exception ex)
                {
                    dropdown.UpdateValue(appliedIndex, false);
                    Modules.Logger.LogError("[UI] Failed to persist teammate tactic change.");
                    Modules.Logger.LogError(ex);
                }
            });
        }

        private static bool IsUnavailableTactic(string tactic)
        {
            return string.Equals(tactic, "protector", StringComparison.OrdinalIgnoreCase) ||
                ((string.Equals(tactic, "SainMan", StringComparison.OrdinalIgnoreCase) ||
                  string.Equals(tactic, "SAINShooter", StringComparison.OrdinalIgnoreCase)) && !pitFireTeam.IsSainManTacticAvailable);
        }

        private static int ProfilePreviewGeneration;

        private static void RefreshPlayerVisualization(ResultProfile profile, InventoryController inventoryController, InventoryPlayerModelWithStatsWindow window)
        {
            // Read native profile data and update the window on Unity's thread.
            int generation = System.Threading.Interlocked.Increment(ref ProfilePreviewGeneration);
            try
            {
                MainThread.Post(() =>
                {
                    if (generation == ProfilePreviewGeneration)
                        pitFireTeam.Instance.StartCoroutine(RefreshPreview());
                });
            }
            catch (Exception ex)
            {
                Modules.Logger.LogError($"[UI] Failed to schedule teammate gear preview: {ex}");
            }

            System.Collections.IEnumerator RefreshPreview()
            {
                System.Threading.Tasks.Task<string> request = null;
                float deadline = Time.unscaledTime + 20f;
                while (generation == ProfilePreviewGeneration)
                {
                    try
                    {
                        if (ActiveProfileScreen == null || profile == null || profile.Pointer != ViewedProfile?.Pointer ||
                            window == null || window != ActiveProfilePlayerModelWindow) yield break;

                        request ??= TeammateProfileRequest.FetchAsync(profile.AccountId);
                        if (request.IsCompleted)
                        {
                            if (request.IsCanceled || request.IsFaulted)
                            {
                                pitFireTeam.Log.LogWarning($"[UI] Teammate gear preview request {request.Status}: {request.Exception}");
                                yield break;
                            }

                            var result = TeammateProfileRequest.Read(request.Result, profile.AccountId);
                            if (result == null)
                            {
                                pitFireTeam.Log.LogWarning($"[UI] Invalid teammate gear preview for '{profile.AccountId}'.");
                                yield break;
                            }

                            ApplyPlayerVisualization(profile, inventoryController, window, result);
                            yield break;
                        }
                        if (Time.unscaledTime >= deadline)
                        {
                            pitFireTeam.Log.LogWarning($"[UI] Teammate gear preview timed out for '{profile.AccountId}'.");
                            yield break;
                        }
                    }
                    catch (Exception ex)
                    {
                        Modules.Logger.LogError($"[UI] Failed to refresh teammate gear preview: {ex}");
                        yield break;
                    }
                    yield return null;
                }
            }
        }

        private static void ApplyPlayerVisualization(ResultProfile profile, InventoryController inventoryController,
            InventoryPlayerModelWithStatsWindow window, OtherPlayerProfileDescriptor updated)
        {
            InventoryEquipment refreshedEquipment = updated.Equipment.ToEquipment();
            PlayerVisualRepresentation visual = profile.PlayerVisualRepresentation;
            visual.Info.Nickname = updated.Info?.Nickname ?? visual.Info.Nickname;
            visual.Info.Side = updated.Info?.Side ?? visual.Info.Side;
            visual.Customization[EBodyModelPart.Head] = updated.Customization[EBodyModelPart.Head];
            visual.Customization[EBodyModelPart.Body] = updated.Customization[EBodyModelPart.Body];
            visual.Customization[EBodyModelPart.Feet] = updated.Customization[EBodyModelPart.Feet];
            visual.Customization[EBodyModelPart.Hands] = updated.Customization[EBodyModelPart.Hands];
            profile.Equipment = refreshedEquipment;
            visual.Equipment = refreshedEquipment;

            PlayerModelView playerModelView = window._playerModelView;
            if (playerModelView?.gameObject.activeSelf == true)
            {
                playerModelView.Close();
            }

            window.ShowPreview(visual, inventoryController);
            Modules.Logger.LogInfo("[UI] Teammate gear preview refreshed.");
        }
    }
}
