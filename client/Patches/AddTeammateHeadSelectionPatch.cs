using Arena.UI;
using Comfort.Common;
using EFT;
using EFT.UI;
using pitTeam.Modules;
using pitTeam.Utils;
using HarmonyLib;
using SPTushonka.Reflection.Patching;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using TMPro;

namespace pitTeam.Patches
{
    internal static class AddTeammateNicknameFieldUi
    {
        public static void SetStatusLabelText(NicknameField nicknameField, string text)
        {
            TMP_Text statusLabel = nicknameField?._statusLabel;
            if (statusLabel != null)
            {
                statusLabel.text = text;
            }
        }
    }

    internal class AddTeammateNicknameFieldEndEditPatch : ModulePatch
    {
        protected override MethodBase GetTargetMethod()
        {
            return AccessTools.Method(typeof(NicknameField), nameof(NicknameField.NicknameSubmitedHandler));
        }

        [PatchPrefix]
        private static bool PatchPrefix(NicknameField __instance, string nickname)
        {
            bool isTeammateCreationFlow = AddTeammateCreationFlow.IsActiveForController(EFT.UI.Screens.EftScreenManager.Instance.CurrentScreenController);
            bool isRenameOverlayField = __instance == OtherPlayerProfileScreenPatch.RenameOverlayField;
            if (!isTeammateCreationFlow && !isRenameOverlayField)
            {
                return true;
            }

            __instance.ValidateEnteredString(nickname);
            if (isTeammateCreationFlow)
            {
                AddTeammateCreationFlow.RefreshSubmitButton();
            }

            return false;
        }
    }

    internal class AddTeammateNicknameValueChangedPatch : ModulePatch
    {
        protected override MethodBase GetTargetMethod()
        {
            return AccessTools.Method(typeof(HeadSelectionState), nameof(HeadSelectionState.NicknameValueChangeHandler));
        }

        [PatchPostfix]
        private static void PatchPostfix()
        {
            if (!AddTeammateCreationFlow.IsActiveForController(EFT.UI.Screens.EftScreenManager.Instance.CurrentScreenController))
            {
                return;
            }

            AddTeammateCreationFlow.RefreshSubmitButton();
        }
    }

    internal class AddTeammateHeadSelectionOptionsPatch : ModulePatch
    {
        protected override MethodBase GetTargetMethod()
        {
            return AccessTools.Method(typeof(AppearanceSelector), nameof(AppearanceSelector.CollectAvailableCustomization));
        }

        [PatchPostfix]
        private static void PatchPostfix(AppearanceSelector __instance)
        {
            if (!AddTeammateCreationFlow.IsActiveForController(EFT.UI.Screens.EftScreenManager.Instance.CurrentScreenController))
                return;
            var solver = Singleton<CustomizationSolver>.Instance;
            if (solver == null || __instance == null) return;

            var heads = CollectAllHeads(solver);
            var voices = CollectAllVoices(solver);
            if (heads.Count > 0) __instance._heads = heads.Select(entry => entry.Value).ToNativeList();
            if (voices.Count > 0) __instance._voices = voices.Select(entry => entry.Value).ToNativeList();
            var preview = __instance._previewProfile;
            if (preview == null) return;

            string previousHead = AddTeammateCreationFlow.PreviousHead;
            if (!string.IsNullOrEmpty(previousHead) && heads.Any(entry => entry.Key.ToString() == previousHead))
                preview.Customization[EBodyModelPart.Head] = new MongoID(previousHead);

            string previousVoice = AddTeammateCreationFlow.PreviousVoice;
            if (!string.IsNullOrEmpty(previousVoice) && voices.Any(entry => entry.Key.ToString() == previousVoice))
                preview.Customization[EBodyModelPart.Voice] = new MongoID(previousVoice);
        }

        private static List<KeyValuePair<MongoID, EFT.Customization.CustomizationHead>> CollectAllHeads(EFT.CustomizationSolver solver)
        {
            Dictionary<MongoID, EFT.Customization.CustomizationHead> heads = new Dictionary<MongoID, EFT.Customization.CustomizationHead>();
            foreach (EPlayerSide side in new[] { EPlayerSide.Bear, EPlayerSide.Usec, EPlayerSide.Savage })
            {
                foreach (EFT.Customization.CustomizationHead head in solver.GetAvailableHeads(side))
                {
                    if (head != null && !heads.ContainsKey(head.Id))
                    {
                        heads[head.Id] = head;
                    }
                }
            }

            return heads
                .OrderBy(entry => entry.Value?.NameLocalizationKey.Localized(null) ?? string.Empty, StringComparer.OrdinalIgnoreCase)
                .Select(entry => new KeyValuePair<MongoID, EFT.Customization.CustomizationHead>(entry.Key, entry.Value))
                .ToList();
        }

        private static List<KeyValuePair<MongoID, EFT.Customization.CustomizationPlayerVoice>> CollectAllVoices(EFT.CustomizationSolver solver)
        {
            Dictionary<MongoID, EFT.Customization.CustomizationPlayerVoice> voices = new Dictionary<MongoID, EFT.Customization.CustomizationPlayerVoice>();
            foreach (EPlayerSide side in new[] { EPlayerSide.Bear, EPlayerSide.Usec, EPlayerSide.Savage })
            {
                foreach (EFT.Customization.CustomizationPlayerVoice voice in solver.GetAvailableVoices(side))
                {
                    if (voice != null && !voices.ContainsKey(voice.Id))
                    {
                        voices[voice.Id] = voice;
                    }
                }
            }

            return voices
                .OrderBy(entry => entry.Value?.NameLocalizationKey.Localized(null) ?? string.Empty, StringComparer.OrdinalIgnoreCase)
                .Select(entry => new KeyValuePair<MongoID, EFT.Customization.CustomizationPlayerVoice>(entry.Key, entry.Value))
                .ToList();
        }
    }

    internal class AddTeammateFinishPatch : ModulePatch
    {
        protected override MethodBase GetTargetMethod()
        {
            return AccessTools.Method(typeof(EftAccountSideSelectionScreen).BaseType, "NextButtonPressedHandler");
        }

        [PatchPrefix]
        private static bool PatchPrefix(object __instance)
        {
            if (!AddTeammateCreationFlow.IsActiveForController(EFT.UI.Screens.EftScreenManager.Instance.CurrentScreenController))
            {
                return true;
            }

            AddTeammateCreationFlow.TryCompleteFromCurrentScreen();
            return false;
        }
    }

    internal class AddTeammateNicknameFieldInitPatch : ModulePatch
    {
        protected override MethodBase GetTargetMethod()
        {
            return AccessTools.Method(typeof(NicknameField), nameof(NicknameField.Init));
        }

        [PatchPostfix]
        private static void PatchPostfix(NicknameField __instance)
        {
            if (!AddTeammateCreationFlow.IsActiveForController(EFT.UI.Screens.EftScreenManager.Instance.CurrentScreenController))
            {
                return;
            }

            AddTeammateNicknameFieldUi.SetStatusLabelText(
                __instance,
                AddTeammateCreationFlow.GetLocalizedSocialUi("EnterNickname"));
        }
    }

    // IL2CPP inlines ShowNicknameError when validating typed text.
    internal class AddTeammateNicknameValidationPatch : ModulePatch
    {
        protected override MethodBase GetTargetMethod()
        {
            return AccessTools.Method(typeof(NicknameField), nameof(NicknameField.ValidateEnteredString));
        }

        [PatchPostfix]
        private static void PatchPostfix(NicknameField __instance)
        {
            AddTeammateNicknameFieldStatusPatch.ApplyStatus(__instance, __instance._lastError, __instance._isLastErrorFromBackend);
        }
    }

    internal class AddTeammateNicknameFieldStatusPatch : ModulePatch
    {
        protected override MethodBase GetTargetMethod()
        {
            return AccessTools.Method(typeof(NicknameField), nameof(NicknameField.ShowNicknameError));
        }

        [PatchPostfix]
        private static void PatchPostfix(NicknameField __instance, ENicknameError error, bool isFromBackend)
        {
            ApplyStatus(__instance, error, isFromBackend);
        }

        internal static void ApplyStatus(NicknameField __instance, ENicknameError error, bool isFromBackend)
        {
            bool isTeammateCreationFlow = AddTeammateCreationFlow.IsActiveForController(EFT.UI.Screens.EftScreenManager.Instance.CurrentScreenController);
            bool isRenameOverlayField = __instance == OtherPlayerProfileScreenPatch.RenameOverlayField;
            if ((!isTeammateCreationFlow && !isRenameOverlayField) || isFromBackend)
            {
                return;
            }

            if (error == ENicknameError.TooShort)
            {
                AddTeammateNicknameFieldUi.SetStatusLabelText(
                    __instance,
                    AddTeammateCreationFlow.GetLocalizedSocialUi("NicknameTooShort"));
                return;
            }

            if (error == ENicknameError.ValidNickname)
            {
                AddTeammateNicknameFieldUi.SetStatusLabelText(
                    __instance,
                    AddTeammateCreationFlow.GetLocalizedSocialUi("EnterNickname"));
            }
        }
    }
}
