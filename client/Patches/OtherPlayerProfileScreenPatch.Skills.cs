using Il2CppInterop.Runtime;
using Comfort.Common;
using EFT;
using EFT.HealthSystem;
using EFT.UI;
using HarmonyLib;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using UnityEngine;
using ResultProfile = EFT.OtherPlayerProfile;

namespace pitTeam.Patches
{
    internal partial class OtherPlayerProfileScreenPatch
    {
        internal static void ClearSkillsPanel()
        {
            if (SkillsPanel != null) GameObject.Destroy(SkillsPanel.gameObject);
            SkillsPanel = null;
            if (SkillsPanelHost != null) GameObject.Destroy(SkillsPanelHost.gameObject);
            SkillsPanelHost = null;
        }

        private static bool DisplaySkillsPanel(OtherPlayerProfileScreen screen, ResultProfile profile, EFT.IEftSession session, IEnumerable<string> visibleSkills = null)
        {
            if (screen == null || profile?.Skills == null || session?.Profile == null)
            {
                pitFireTeam.Log.LogWarning("[UI] Skills panel skipped: missing screen, profile skills, or session profile.");
                return false;
            }

            SkillsScreen template = FindSkillsScreenTemplate();
            if (template == null || !TryPrepareSkillsHost(screen, out RectTransform hostParent))
            {
                pitFireTeam.Log.LogWarning($"[UI] Skills panel skipped: template={(template != null)}.");
                return false;
            }

            ClearSkillsPanel();

            GameObject hostObject = new GameObject("pitFireTeam_ProfileSkillsHost", Il2CppType.Of<RectTransform>());
            hostObject.transform.SetParent(hostParent, false);
            RectTransform hostRect = hostObject.GetComponent<RectTransform>();
            StretchToFillParent(hostRect);
            hostRect.SetAsLastSibling();

            SkillsScreen clone = GameObject.Instantiate(template, hostRect, false);
            clone.name = "pitFireTeam_ProfileSkillsScreen";
            if (clone.transform is RectTransform cloneRect)
            {
                ConfigureInjectedSkillsScreenRect(screen.transform as RectTransform, hostRect, cloneRect);
            }

            Profile skillsProfile = BuildSkillsProfile(session.Profile, profile.Skills, visibleSkills);

            if (!TryInitializeSkillsScreen(clone))
            {
                GameObject.Destroy(hostObject);
                GameObject.Destroy(clone.gameObject);
                return false;
            }

            try
            {
                clone.Show(skillsProfile, CreateProfileHealthController(skillsProfile));
                HideDetailedSkillProgressChildren(clone.transform);
            }
            catch (Exception ex)
            {
                Modules.Logger.LogError("[UI] Failed to show follower skills panel.");
                Modules.Logger.LogError(ex);
                GameObject.Destroy(hostObject);
                GameObject.Destroy(clone.gameObject);
                return false;
            }

            EFT.UI.UIParent ui = UiField?.GetValue(screen) as EFT.UI.UIParent;
            ui?.AddDisposable(clone);

            SkillsPanelHost = hostRect;
            SkillsPanel = clone;
            Modules.Logger.LogInfo($"[UI] Profile skills panel shown for '{profile.AccountId}'.");
            return true;
        }

        private static Profile BuildSkillsProfile(Profile sessionProfile, SkillManager sourceSkills, IEnumerable<string> visibleSkills = null)
        {
            Profile skillsProfile = sessionProfile?.Clone();
            if (skillsProfile?.Skills == null || sourceSkills == null)
            {
                return skillsProfile;
            }

            var focus = visibleSkills == null ? null : new HashSet<string>(visibleSkills, StringComparer.OrdinalIgnoreCase);
            // A boss view must never inherit unrelated skill progress from the player's clone.
            if (focus?.Count > 0)
                foreach (var skill in skillsProfile.Skills.Skills) if (skill != null) skill.Current = 0f;
            skillsProfile.Skills.ApplyChanges(sourceSkills);
            FilterHiddenSkills(skillsProfile.Skills, focus);
            return skillsProfile;
        }

        private static void FilterHiddenSkills(SkillManager skillManager, HashSet<string> focus = null)
        {
            if (skillManager == null)
            {
                return;
            }

            ReplaceSkillArray(SkillManagerDisplayListField, skillManager, focus);
            ReplaceSkillArray(SkillManagerSkillsField, skillManager, focus);
        }

        private static void ReplaceSkillArray(PropertyInfo property, SkillManager skillManager, HashSet<string> focus = null)
        {
            if (property?.GetValue(skillManager) is not Il2CppInterop.Runtime.InteropTypes.Arrays.Il2CppReferenceArray<EFT.Skill> skills)
            {
                return;
            }

            EFT.Skill[] filtered = skills
                .Where(skill => skill != null && !skill.Locked && !HiddenFollowerSkills.Contains(skill.Id))
                .Where(skill => focus == null || focus.Count == 0 || focus.Contains(skill.Id.ToString()))
                .ToArray();

            property.SetValue(skillManager, new Il2CppInterop.Runtime.InteropTypes.Arrays.Il2CppReferenceArray<EFT.Skill>(filtered));
        }

        private static void HideDetailedSkillProgressChildren(Transform root)
        {
            if (root == null)
            {
                return;
            }

            foreach (Transform child in root.GetComponentsInChildren<Transform>(true))
            {
                if (child != null && child.name == "Progress")
                {
                    child.gameObject.SetActive(false);
                }
            }
        }

        private static bool TryInitializeSkillsScreen(SkillsScreen skillsScreen)
        {
            if (skillsScreen == null)
            {
                return false;
            }

            if (SkillsScreenTabsControllerField?.GetValue(skillsScreen) != null)
            {
                return true;
            }

            try
            {
                AccessTools.Method(typeof(SkillsScreen), "Awake")?.Invoke(skillsScreen, null);
            }
            catch (Exception ex)
            {
                Modules.Logger.LogError("[UI] Failed to initialize stock SkillsScreen clone.");
                Modules.Logger.LogError(ex);
                return false;
            }

            return SkillsScreenTabsControllerField?.GetValue(skillsScreen) != null;
        }

        private static SkillsScreen FindSkillsScreenTemplate()
        {
            SkillsScreen direct = Resources.FindObjectsOfTypeAll<SkillsScreen>()
                .FirstOrDefault(screen =>
                    screen != null &&
                    screen.name != "pitFireTeam_ProfileSkillsScreen" &&
                    screen.transform is RectTransform);
            if (direct != null)
            {
                return direct;
            }

            SkillsAndMasteringScreen skillsAndMastering = Resources.FindObjectsOfTypeAll<SkillsAndMasteringScreen>()
                .FirstOrDefault(screen => screen != null);
            SkillsScreen fromSkillsAndMastering = SkillsAndMasteringSkillsScreenField?.GetValue(skillsAndMastering) as SkillsScreen;
            if (fromSkillsAndMastering?.transform is RectTransform)
            {
                return fromSkillsAndMastering;
            }

            InventoryScreen inventoryScreen = Resources.FindObjectsOfTypeAll<InventoryScreen>()
                .FirstOrDefault(screen => screen != null);
            SkillsAndMasteringScreen inventorySkillsAndMastering = InventorySkillsAndMasteringScreenField?.GetValue(inventoryScreen) as SkillsAndMasteringScreen;
            SkillsScreen fromInventory = SkillsAndMasteringSkillsScreenField?.GetValue(inventorySkillsAndMastering) as SkillsScreen;
            if (fromInventory?.transform is RectTransform)
            {
                return fromInventory;
            }

            pitFireTeam.Log.LogWarning("[UI] Unable to locate a stock SkillsScreen template.");
            return null;
        }

        private static bool TryPrepareSkillsHost(OtherPlayerProfileScreen screen, out RectTransform hostParent)
        {
            hostParent = null;
            if (screen == null)
            {
                return false;
            }

            Transform rightSide = screen.transform.Find("RightSide")
                ?? FindChildRecursive(screen.transform, "RightSide");

            rightSide?.gameObject.SetActive(true);
            hostParent = rightSide as RectTransform;
            return hostParent != null;
        }

        private static void EnsureSkillsScreenOptionsVisible(SkillsScreen skillsScreen)
        {
            if (skillsScreen == null)
            {
                return;
            }

            Transform options = skillsScreen.transform.Find("Options")
                ?? FindChildRecursive(skillsScreen.transform, "Options");
            if (options == null)
            {
                return;
            }

            options.gameObject.SetActive(true);
            if (options is RectTransform optionsRect)
            {
                optionsRect.anchorMin = new Vector2(0f, 1f);
                optionsRect.anchorMax = new Vector2(1f, 1f);
                optionsRect.pivot = new Vector2(0.5f, 1f);
                optionsRect.localScale = Vector3.one;
            }
        }

        private static RectTransform GetSkillsAnchorRect(OtherPlayerProfileScreen screen)
        {
            GameObject[] targets =
            [
                ResolveProfileSectionRoot(screen.transform, (OverallStatsPanelField?.GetValue(screen) as Component)?.transform),
                ResolveProfileSectionRoot(screen.transform, (AchievementsProgressBlockField?.GetValue(screen) as Component)?.transform),
                ResolveProfileSectionRoot(screen.transform, (WeaponsGridLayoutGroupField?.GetValue(screen) as Component)?.transform),
            ];

            foreach (GameObject target in targets)
            {
                if (target?.transform is RectTransform rect)
                {
                    return rect;
                }
            }

            return null;
        }

        private static void StretchToFillParent(RectTransform target)
        {
            if (target == null)
            {
                return;
            }

            target.anchorMin = new Vector2(0f, 0f);
            target.anchorMax = new Vector2(1f, 1f);
            target.pivot = new Vector2(0f, 1f);
            target.anchoredPosition = Vector2.zero;
            target.sizeDelta = Vector2.zero;
            target.offsetMin = Vector2.zero;
            target.offsetMax = Vector2.zero;
            target.localScale = Vector3.one;
            target.localRotation = Quaternion.identity;
        }

        private static void ConfigureInjectedSkillsScreenRect(RectTransform screen, RectTransform host, RectTransform target)
        {
            StretchToFillParent(target);
            Vector2 offset = SkillsScreenOffset * ResolveUiScaleCompensation(target);
            float bottom = screen != null ? GetProfileBottomInset(screen, host) : ProfileNavigationPadding;
            target.offsetMin = new Vector2(offset.x, bottom);
            target.offsetMax = new Vector2(offset.x, offset.y);
        }
    }
}
