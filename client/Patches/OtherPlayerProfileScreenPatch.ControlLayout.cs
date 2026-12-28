using System;
using Comfort.Common;
using EFT.UI;
using Il2CppInterop.Runtime;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace pitTeam.Patches
{
    internal partial class OtherPlayerProfileScreenPatch
    {
        private static UIParent ProfileDropdowns { get; set; }
        private static RectTransform ResizedProfileModel { get; set; }
        private static Vector2 OriginalProfileModelOffsetMin { get; set; }
        private static InventoryClothingSelectionPanel ProfileClothing { get; set; }
        private static Vector2 OriginalClothingPosition { get; set; }
        private const float ProfileControlHeight = 32f;
        private const float ProfileRowGap = 15f;
        private const float ProfileColumnGap = 8f;
        private const float ProfilePanePadding = 10f;
        private const float ProfileNavigationPadding = 38f;

        internal static void ClearProfileDropdowns()
        {
            ProfileDropdowns?.Dispose();
            ProfileDropdowns = null;
        }

        private static RectTransform CreateProfileControlsFooter(OtherPlayerProfileScreen screen,
            InventoryPlayerModelWithStatsWindow window, int rowCount)
        {
            RectTransform screenRect = screen.transform as RectTransform;
            RectTransform modelRect = window.transform as RectTransform;
            if (screenRect == null || modelRect == null || screenRect.rect.width <= 0f) return null;

            Bounds modelBounds = GetRectBoundsRelativeTo(screenRect, modelRect);
            float left = Mathf.Clamp01((modelBounds.min.x - screenRect.rect.xMin) / screenRect.rect.width);
            float right = Mathf.Clamp01((modelBounds.max.x - screenRect.rect.xMin) / screenRect.rect.width);
            float bottom = GetProfileBottomInset(screenRect, screenRect);
            float height = rowCount * ProfileControlHeight + (rowCount - 1) * ProfileRowGap;
            float reservation = screenRect.rect.yMin + bottom + height + ProfilePanePadding - modelBounds.min.y;

            if (reservation > 0f && modelRect.parent is RectTransform modelParent)
            {
                Vector3 displacement = modelParent.InverseTransformVector(screenRect.TransformVector(Vector3.up * reservation));
                ResizedProfileModel = modelRect;
                OriginalProfileModelOffsetMin = modelRect.offsetMin;
                modelRect.offsetMin += new Vector2(0f, displacement.y);
            }

            GameObject root = new GameObject("pitFireTeam_ProfileFooter", Il2CppType.Of<RectTransform>(), Il2CppType.Of<LayoutElement>());
            root.GetComponent<LayoutElement>().ignoreLayout = true;
            RectTransform footer = root.GetComponent<RectTransform>();
            footer.SetParent(screenRect, false);
            footer.anchorMin = new Vector2(left, 0f);
            footer.anchorMax = new Vector2(right, 0f);
            footer.offsetMin = new Vector2(ProfilePanePadding, bottom);
            footer.offsetMax = new Vector2(-ProfilePanePadding, bottom + height);
            footer.SetAsLastSibling();
            return footer;
        }

        private static void PositionProfileClothing(InventoryPlayerModelWithStatsWindow window, InventoryClothingSelectionPanel clothing)
        {
            var upper = clothing._upperSelector?._label?.rectTransform;
            var lower = clothing._lowerSelector?._label?.rectTransform;
            if (upper == null || lower == null || clothing.transform is not RectTransform panel
                || window.transform is not RectTransform model) return;

            // The closed labels mark the bottom of the selectors. Keep the whole panel
            // here for the lifetime of the profile, independently of the health request.
            Canvas.ForceUpdateCanvases();
            float bottom = Mathf.Min(GetRectBoundsRelativeTo(model, upper).min.y, GetRectBoundsRelativeTo(model, lower).min.y);
            float drop = bottom - model.rect.yMin - ProfileRowGap;
            ProfileClothing = clothing;
            OriginalClothingPosition = panel.anchoredPosition;
            if (drop > 0f) panel.position += model.TransformVector(Vector3.down * drop);
        }

        internal static void RestoreProfileModelLayout()
        {
            if (ProfileClothing != null && ProfileClothing.transform is RectTransform panel)
                panel.anchoredPosition = OriginalClothingPosition;
            ProfileClothing = null;
            if (ResizedProfileModel != null) ResizedProfileModel.offsetMin = OriginalProfileModelOffsetMin;
            ResizedProfileModel = null;
        }

        private static float GetProfileBottomInset(RectTransform screen, RectTransform host)
        {
            // Some taskbar prefabs use a full-canvas root. Use its bounds only when they describe a bottom strip.
            float taskBarTop = screen.rect.yMin + 42f;
            if (MonoBehaviourSingleton<PreloaderUI>.Instantiated
                && MonoBehaviourSingleton<PreloaderUI>.Instance?.MenuTaskBar is MenuTaskBar taskBar
                && taskBar.gameObject.activeInHierarchy && taskBar.transform is RectTransform taskBarRect)
            {
                Bounds bounds = GetRectBoundsRelativeTo(screen, taskBarRect);
                float heightAboveBottom = bounds.max.y - screen.rect.yMin;
                if (bounds.size.y > 0f && heightAboveBottom > 0f && heightAboveBottom < screen.rect.height * 0.25f)
                    taskBarTop = bounds.max.y;
            }

            // Leave room for the version text and notification badges above the taskbar.
            float contentBottom = taskBarTop + ProfileNavigationPadding;
            float localBottom = host.InverseTransformPoint(screen.TransformPoint(new Vector3(0f, contentBottom))).y;
            return Mathf.Max(0f, localBottom - host.rect.yMin);
        }

        private static RectTransform CreateProfileControlRow(RectTransform footer, string name, int rowIndex)
        {
            GameObject root = new GameObject(name, Il2CppType.Of<RectTransform>());
            RectTransform row = root.GetComponent<RectTransform>();
            row.SetParent(footer, false);
            row.anchorMin = new Vector2(0f, 1f);
            row.anchorMax = new Vector2(1f, 1f);
            row.pivot = new Vector2(0.5f, 1f);
            row.anchoredPosition = new Vector2(0f, -rowIndex * (ProfileControlHeight + ProfileRowGap));
            row.sizeDelta = new Vector2(0f, ProfileControlHeight);

            CreateProfileControlSection(row, "Upper", 0f, 0.5f);
            CreateProfileControlSection(row, "Lower", 0.5f, 1f);
            return row;
        }

        private static void CreateProfileControlSection(RectTransform row, string name, float left, float right)
        {
            GameObject section = new GameObject(name, Il2CppType.Of<RectTransform>());
            RectTransform rect = section.GetComponent<RectTransform>();
            rect.SetParent(row, false);
            rect.anchorMin = new Vector2(left, 0f);
            rect.anchorMax = new Vector2(right, 1f);
            rect.offsetMin = new Vector2(ProfileColumnGap * 0.5f, 0f);
            rect.offsetMax = new Vector2(-ProfileColumnGap * 0.5f, 0f);
        }

        private static DefaultUIButton CreateProfileRowButton(OtherPlayerProfileScreen screen, RectTransform section,
            string name, string label, Action onClick)
        {
            DefaultUIButton template = screen._backButton;
            if (template == null || section == null)
            {
                pitFireTeam.Log.LogWarning($"[UI] Profile button template unavailable for {name}.");
                return null;
            }

            DefaultUIButton button = GameObject.Instantiate(template, section, false);
            button.name = name;
            button.gameObject.SetActive(true);
            button.Interactable = true;
            button.SetIcon(null);
            button.SetRawText(label, 18);
            HideProfileButtonIconContainer(button);
            FitProfileRowButton(button);
            button.OnClick.RemoveAllListeners();
            button.OnClick.AddListener(() => onClick());
            return button;
        }

        private static void FitProfileRowButton(DefaultUIButton button)
        {
            // The Back prefab normally sizes itself to its caption. Here the footer cell
            // owns the size, including the hit area and EFT's animated hover background.
            foreach (var fitter in button.GetComponentsInChildren<ContentSizeFitter>(true))
                fitter.enabled = false;
            foreach (var group in button.GetComponentsInChildren<LayoutGroup>(true))
                group.enabled = false;

            RectTransform root = button.GetComponent<RectTransform>();
            void FillCell(RectTransform part)
            {
                if (part == null || !part.IsChildOf(root)) return;
                while (part != null)
                {
                    StretchToFillParent(part);
                    part.pivot = new Vector2(0.5f, 0.5f);
                    if (part == root) break;
                    part = part.parent.GetComponent<RectTransform>();
                }
            }

            FillCell(root);
            FillCell(button._button?.GetComponent<RectTransform>());
            FillCell(button._sizeLabel?.rectTransform);
            if (button._headerLabel is TextMeshProUGUI label)
            {
                FillCell(label.rectTransform);
                label.margin = Vector4.zero;
                label.alignment = TextAlignmentOptions.Center;
            }
            var animation = button.GetComponentInChildren<DefaultUIButtonAnimation>(true);
            FillCell(animation?.Background);
            FillCell(animation?.Image?.rectTransform);
        }

        private static DropDownBox CreateProfileDropdown(RectTransform section)
        {
            DropDownBox template = ResolveGameSettingsTabTemplate()?._dropDownTemplate?.DropDown;
            if (template == null || section == null)
            {
                pitFireTeam.Log.LogWarning("[UI] Profile dropdown template unavailable.");
                return null;
            }

            DropDownBox dropdown = GameObject.Instantiate(template, section, false);
            StretchToFillParent((RectTransform)dropdown.transform);
            dropdown.gameObject.SetActive(true);
            dropdown.Interactable = true;
            ProfileDropdowns ??= new UIParent();
            ProfileDropdowns.AddDisposable(dropdown);
            return dropdown;
        }
    }
}
