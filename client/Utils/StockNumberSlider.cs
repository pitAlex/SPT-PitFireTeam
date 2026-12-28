using System;
using System.Linq;
using EFT.UI;
using EFT.UI.Settings;
using UnityEngine;

namespace pitTeam.Utils
{
    internal static class StockNumberSlider
    {
        private static NumberSlider template;

        internal static NumberSlider Template
        {
            get
            {
                if (template != null) return template;

                // EFT 5 creates the FOV row on demand. The serialized slider prefab is
                // available even if the player has never opened the game's settings.
                var gameTab = CommonUI.Instance?.SettingsScreen?._gameSettingsScreen;
                var preferred = gameTab?._floatSliderTemplate?.Slider;
                template = IsUsable(preferred) ? preferred
                    : Resources.FindObjectsOfTypeAll<SettingFloatSlider>()
                        .Where(control => control != null)
                        .Select(control => control.Slider)
                        .FirstOrDefault(IsUsable)
                    ?? Resources.FindObjectsOfTypeAll<NumberSlider>().FirstOrDefault(IsUsable);

                if (template != null)
                    Modules.Logger.LogInfo($"[UI] Using EFT NumberSlider template '{template.name}'.");
                return template;
            }
        }

        private static bool IsUsable(NumberSlider candidate)
        {
            // Both serialized controls must be inside the clone. Otherwise a binding
            // could change the source screen instead of the teammate setting.
            return candidate != null && !candidate.name.StartsWith("pitFireTeam_", StringComparison.Ordinal)
                && candidate._slider != null && candidate._valueInput != null
                && candidate._slider.transform.IsChildOf(candidate.transform)
                && candidate._valueInput.transform.IsChildOf(candidate.transform);
        }

        internal static void CenterHandle(RectTransform root, RectTransform handle)
        {
            if (handle == null) return;
            // Slider.UpdateVisuals restores vertical stretch on every horizontal
            // drag. Size the sliding area so that stretch always fits the thumb.
            const float height = 20f;
            RectTransform area = handle.parent.GetComponent<RectTransform>();
            if (area == null) return;
            if (area != root && area.childCount == 1 && area.GetComponent<UnityEngine.UI.Slider>() == null)
            {
                area.anchorMin = new Vector2(area.anchorMin.x, 0.5f);
                area.anchorMax = new Vector2(area.anchorMax.x, 0.5f);
                area.pivot = new Vector2(area.pivot.x, 0.5f);
                area.sizeDelta = new Vector2(area.sizeDelta.x, height);
                area.anchoredPosition = new Vector2(area.anchoredPosition.x, 0f);
            }

            handle.anchorMin = new Vector2(handle.anchorMin.x, 0f);
            handle.anchorMax = new Vector2(handle.anchorMax.x, 1f);
            handle.pivot = new Vector2(handle.pivot.x, 0.5f);
            handle.SetSizeWithCurrentAnchors(RectTransform.Axis.Vertical, height);
            float trackCenter = area.InverseTransformPoint(root.TransformPoint(root.rect.center)).y;
            handle.anchoredPosition = new Vector2(handle.anchoredPosition.x, trackCenter - area.rect.center.y);
        }

        internal static NumberSlider Clone(RectTransform parent)
        {
            var source = Template;
            if (source == null) return null;

            var slider = UnityEngine.Object.Instantiate(source, parent, false);
            slider.name = "pitFireTeam_StockNumberSlider";
            slider.transform.localScale = Vector3.one;
            slider.transform.Find("Caption")?.gameObject.SetActive(false);
            slider.gameObject.SetActive(true);
            slider._slider.interactable = true;
            slider._valueInput.readOnly = false;
            slider._valueInput.interactable = true;
            slider.enabled = true;
            return slider;
        }
    }
}
