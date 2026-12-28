using System.Text.Json;
using Comfort.Common;
using Arena.UI;
using EFT;
using EFT.Communications;
using EFT.UI;
using EFT.UI.Screens;
using HarmonyLib;
using Il2CppInterop.Runtime;
using SPTushonka.Common.Http;
using SPTushonka.Reflection.Utils;
using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using TMPro;
using UnityEngine;
using pitTeam.Patches;
using pitTeam.Utils;

namespace pitTeam.Modules
{
    internal static class AddTeammateCreationFlow
    {
        private const float MenuReturnTimeoutSeconds = 10f;

        private static readonly Type SideSelectionScreenType = typeof(AccountSideSelectionScreen<EftAccountSideSelectionScreen.EftAccountSideSelectionScreenController, EEftScreenType>);
        private static readonly System.Reflection.PropertyInfo HeadSelectionStateField = AccessTools.Property(SideSelectionScreenType, "_headSelectionState");
        private static readonly System.Reflection.PropertyInfo NextButtonField = AccessTools.Property(SideSelectionScreenType, "_nextButton");
        private static readonly System.Reflection.PropertyInfo NicknameInputField = AccessTools.Property(typeof(NicknameField), "_inputField");

        private static EftAccountSideSelectionScreen.EftAccountSideSelectionScreenController activeController;
        private static Coroutine advanceCoroutine;
        private static GameObject factionCover;
        private static Coroutine submitCoroutine;
        private static bool skipScheduled;
        private static bool submitInProgress;
        private static bool returnInProgress;
        private static bool nicknamePrepared;
        private static Action pendingReturnAction;
        private static FriendlyTeammateCreateRequest resumeSelection;

        internal static EftAccountSideSelectionScreen.EftAccountSideSelectionScreenController ActiveController => activeController;
        public static bool IsActive => activeController != null;
        internal static string PreviousHead => resumeSelection?.head;
        internal static string PreviousVoice => resumeSelection?.voice;

        public static void Start(Action onReturn = null)
        {
            if (GameplayModeRuntime.IsAllegiance || GameplayModeRuntime.IsSwitching)
            {
                ShowToast(GetLocalizedSocialUi("SettingsUnavailableInAllegiance"));
                return;
            }
            if (activeController != null || returnInProgress)
            {
                ShowToast(GetLocalizedSocialUi("AddTeammateFlowActive"));
                return;
            }

            pendingReturnAction = onReturn;
            resumeSelection = null;
            StartInternal().HandleExceptions();
        }

        internal static void Resume(FriendlyTeammateCreateRequest selection, Action onReturn)
        {
            pendingReturnAction = onReturn;
            resumeSelection = selection;
            StartInternal().HandleExceptions();
        }

        public static bool IsActiveForController(object controller)
        {
            return controller is Il2CppInterop.Runtime.InteropTypes.Il2CppObjectBase native &&
                activeController?.Pointer == native.Pointer;
        }

        public static void ReturnToMainScreen() => ReturnToMenu(pendingReturnAction);

        internal static void ReturnToMenu(Action onReturn)
        {
            if (returnInProgress) return;
            if (pitFireTeam.Instance == null)
            {
                EftScreenManager.Instance.TryReturnToRootScreen().HandleExceptions();
                return;
            }
            returnInProgress = true;
            pitFireTeam.Instance.StartCoroutine(ReturnToMenuCoroutine(onReturn));
        }

        public static void RefreshSubmitButton()
        {
            if (advanceCoroutine != null) return;
            if (!MonoBehaviourSingleton<LoginUI>.Instantiated)
            {
                return;
            }

            ConfigureHeadSelectionUi(MonoBehaviourSingleton<LoginUI>.Instance.SideSelectionScreen);
        }

        public static bool TryCompleteFromCurrentScreen()
        {
            if (advanceCoroutine != null || submitInProgress || returnInProgress)
            {
                return false;
            }

            if (!MonoBehaviourSingleton<LoginUI>.Instantiated)
            {
                return false;
            }

            EftAccountSideSelectionScreen screen = MonoBehaviourSingleton<LoginUI>.Instance.SideSelectionScreen;
            if (screen == null)
            {
                return false;
            }

            HeadSelectionState headSelectionState = HeadSelectionStateField?.GetValue(screen) as HeadSelectionState;
            if (headSelectionState == null || headSelectionState._profileData == null)
            {
                return false;
            }

            string nickname = GetNicknameText(headSelectionState);
            ENicknameError error = headSelectionState._nicknameField != null
                ? headSelectionState._nicknameField.ValidationError(nickname)
                : ENicknameError.InvalidNickname;

            if (error != ENicknameError.ValidNickname)
            {
                headSelectionState._nicknameField?.ShowNicknameError(error, false);
                ConfigureHeadSelectionUi(screen);
                return false;
            }

            headSelectionState._profileData.Nickname = nickname;

            FriendlyTeammateCreateRequest payload = new FriendlyTeammateCreateRequest
            {
                nickname = headSelectionState._profileData.Nickname,
                voice = headSelectionState._profileData.VoiceId,
                head = headSelectionState._profileData.HeadId
            };

            string json = GameJson.Serialize(payload);
            Logger.LogInfo($"[UI] Add teammate selection complete: {json}");

            submitInProgress = true;
            ConfigureHeadSelectionUi(screen);

            if (submitCoroutine != null && pitFireTeam.Instance != null)
            {
                pitFireTeam.Instance.StopCoroutine(submitCoroutine);
            }

            submitCoroutine = pitFireTeam.Instance.StartCoroutine(SubmitTeammateCoroutine(payload));
            return true;
        }

        private static async Task StartInternal()
        {
            try
            {
                TarkovApplication app = ResolveApplication();
                EFT.IEftSession session = app?.Session;
                if (session == null)
                {
                    ShowToast(GetLocalizedSocialUi("AddTeammateOpenFailed"));
                    pitFireTeam.Log.LogError("[UI] Could not start add teammate flow: session is not available.");
                    return;
                }

                EPlayerSide playerSide = session.Profile?.Info?.Side ?? EPlayerSide.Usec;
                if (playerSide != EPlayerSide.Bear && playerSide != EPlayerSide.Usec)
                {
                    ShowToast(GetLocalizedSocialUi("AddTeammateUnsupportedSide"));
                    pitFireTeam.Log.LogWarning($"[UI] Add teammate flow aborted because current side is {playerSide}.");
                    return;
                }

                if (MonoBehaviourSingleton<LoginUI>.Instantiated)
                {
                    MonoBehaviourSingleton<LoginUI>.Instance.gameObject.SetActive(true);
                }

                await EnsureDefaultProfilesLoaded();
                await new UnityThread();
                if (EFT.CreateProfileOperation._bearProfile == null || EFT.CreateProfileOperation._usecProfile == null)
                {
                    ShowToast(GetLocalizedSocialUi("AddTeammateOpenFailed"));
                    pitFireTeam.Log.LogError("[UI] Could not start add teammate flow: default preview profiles are missing.");
                    return;
                }

                EFT.CreateProfileOperation.PreliminaryProfileData profileData = new EFT.CreateProfileOperation.PreliminaryProfileData
                {
                    Side = playerSide,
                    Nickname = resumeSelection?.nickname,
                    HeadId = resumeSelection?.head,
                    VoiceId = resumeSelection?.voice
                };

                var controller = new EftAccountSideSelectionScreen.EftAccountSideSelectionScreenController(
                    EFT.CreateProfileOperation._bearProfile,
                    EFT.CreateProfileOperation._usecProfile,
                    profileData,
                    session,
                    false,
                    string.Empty);

                controller.OnNickNameSubmitted += HandleNicknameSubmitted;
                controller.OnShowNextScreen += HandleFlowCompleted;
                controller.OnShow += HandleScreenShown;
                controller.OnClose += CleanupActiveFlow;

                activeController = controller;
                skipScheduled = false;
                nicknamePrepared = false;
                controller.ShowScreen(EScreenState.Queued);
            }
            catch (Exception ex)
            {
                await new UnityThread();
                CleanupActiveFlow();
                ShowToast(GetLocalizedSocialUi("AddTeammateOpenFailed"));
                pitFireTeam.Log.LogError("[UI] Failed to open add teammate creation flow.");
                pitFireTeam.Log.LogError(ex);
            }
        }

        private static async Task EnsureDefaultProfilesLoaded()
        {
            if (EFT.CreateProfileOperation._bearProfile == null)
            {
                EFT.CreateProfileOperation._bearProfile = await EFT.CreateProfileFlowHelper.LoadProfile("DefaultBearProfile");
            }

            if (EFT.CreateProfileOperation._usecProfile == null)
            {
                EFT.CreateProfileOperation._usecProfile = await EFT.CreateProfileFlowHelper.LoadProfile("DefaultUsecProfile");
            }
        }

        private static void HandleNicknameSubmitted(string nickname)
        {
            activeController?.ShowNicknameError(ENicknameError.ValidNickname);
        }

        private static void HandleScreenShown()
        {
            if (skipScheduled || activeController == null || pitFireTeam.Instance == null)
            {
                return;
            }

            skipScheduled = true;
            advanceCoroutine = pitFireTeam.Instance.StartCoroutine(AdvanceToHeadSelection());
            // EFT needs the faction models alive until the head preview is ready.
            // Cover the account screen without disabling its native preparation.
            try
            {
                if (!MonoBehaviourSingleton<LoginUI>.Instantiated) return;
                var screen = MonoBehaviourSingleton<LoginUI>.Instance.SideSelectionScreen;
                if (screen != null)
                {
                    factionCover = new GameObject("pitFireTeam_FactionCover",
                        Il2CppType.Of<RectTransform>(), Il2CppType.Of<UnityEngine.UI.Image>());
                    var rect = factionCover.GetComponent<RectTransform>();
                    rect.SetParent(screen.transform, false);
                    rect.anchorMin = Vector2.zero;
                    rect.anchorMax = Vector2.one;
                    rect.offsetMin = rect.offsetMax = Vector2.zero;
                    factionCover.GetComponent<UnityEngine.UI.Image>().color = Color.black;
                }
            }
            catch (Exception ex)
            {
                ClearFactionCover();
                pitFireTeam.Log.LogWarning($"[UI][Hiring] Could not hide the faction transition: {ex}");
            }
        }

        private static void ClearFactionCover()
        {
            if (factionCover == null) return;
            factionCover.SetActive(false);
            UnityEngine.Object.Destroy(factionCover);
            factionCover = null;
        }

        private static IEnumerator AdvanceToHeadSelection()
        {
            // EFT sets the state index before it builds the preview bodies. Let the
            // side transition finish before asking it to show the head selector.
            TeammateHiringPreview.SetTransitionLoader(true);
            float deadline = Time.realtimeSinceStartup + 30f;
            Il2CppSystem.Threading.Tasks.Task transition = null;
            string failure = "Timed out waiting for the appearance screen.";
            while (Time.realtimeSinceStartup < deadline)
            {
                yield return null;
                if (activeController == null || returnInProgress) break;
                try
                {
                    if (!MonoBehaviourSingleton<LoginUI>.Instantiated) continue;
                    var screen = MonoBehaviourSingleton<LoginUI>.Instance.SideSelectionScreen;
                    if (screen == null || !IsActiveForController(EftScreenManager.Instance.CurrentScreenController))
                        continue;

                    var loading = transition ?? screen._sideSelectionState?._prepareTask;
                    if (loading != null)
                    {
                        if (!loading.IsCompleted) continue;
                        if (loading.IsFaulted || loading.IsCanceled)
                        {
                            failure = loading.Exception?.ToString() ?? "Preview cancelled.";
                            break;
                        }
                    }

                    if (!screen._interactive) continue;
                    if (screen._currentSelectedStateIndex == 0 && transition == null)
                    {
                        transition = screen.ShowAnotherState(1)
                            ?? throw new InvalidOperationException("Missing head selection transition.");
                        continue;
                    }
                    if (screen._currentSelectedStateIndex != 1) continue;

                    if (!ConfigureHeadSelectionUi(screen))
                    {
                        failure = "Head selection controls unavailable.";
                        break;
                    }
                    advanceCoroutine = null;
                    ClearFactionCover();
                    TeammateHiringPreview.SetTransitionLoader(false);
                    yield break;
                }
                catch (Exception ex)
                {
                    failure = ex.ToString();
                    break;
                }
            }

            advanceCoroutine = null;
            ClearFactionCover();
            TeammateHiringPreview.SetTransitionLoader(false);
            if (activeController == null || returnInProgress) yield break;
            pitFireTeam.Log.LogError($"[UI] Add teammate preview failed: {failure}");
            ShowToast(GetLocalizedSocialUi("AddTeammateOpenFailed"));
            ReturnToMainScreen();
        }

        private static void HandleFlowCompleted()
        {
            TryCompleteFromCurrentScreen();
        }

        private static void CleanupActiveFlow()
        {
            if (activeController != null)
            {
                activeController.OnNickNameSubmitted -= HandleNicknameSubmitted;
                activeController.OnShowNextScreen -= HandleFlowCompleted;
                activeController.OnShow -= HandleScreenShown;
                activeController.OnClose -= CleanupActiveFlow;
            }

            if (advanceCoroutine != null && pitFireTeam.Instance != null)
            {
                pitFireTeam.Instance.StopCoroutine(advanceCoroutine);
                TeammateHiringPreview.SetTransitionLoader(false);
            }

            ClearFactionCover();

            if (submitCoroutine != null && pitFireTeam.Instance != null)
            {
                pitFireTeam.Instance.StopCoroutine(submitCoroutine);
                TeammateHiringPreview.SetTransitionLoader(false);
            }

            advanceCoroutine = null;
            submitCoroutine = null;
            activeController = null;
            skipScheduled = false;
            submitInProgress = false;
            nicknamePrepared = false;
            pendingReturnAction = null;
        }

        private static TarkovApplication ResolveApplication()
        {
            if (pitFireTeam.application != null)
            {
                return pitFireTeam.application;
            }

            try
            {
                pitFireTeam.application = ClientAppUtils.GetMainApp();
            }
            catch
            {
            }

            if (pitFireTeam.application == null && Singleton<ClientApplication<EFT.IEftSession>>.Instantiated)
            {
                pitFireTeam.application = Singleton<ClientApplication<EFT.IEftSession>>.Instance as TarkovApplication;
            }

            return pitFireTeam.application;
        }

        internal static void ShowToast(string message)
        {
            EFT.Communications.NotificationManager.DisplayMessageNotification(
                message,
                ENotificationDurationType.Default,
                ENotificationIconType.Default,
                null);
        }

        public static string GetLocalizedSocialUi(string key)
        {
            return pitFireTeam.GetSocialUiText(key);
        }

        private static IEnumerator ReturnToMenuCoroutine(Action onReturn)
        {
            // CloseSelf(true) can leave us between the queued account and raid
            // screens. My Squad opens through MenuScreen.Click and needs the root.
            try
            {
                TeammateHiringPreview.SetTransitionLoader(true);
                yield return null;
                var manager = EftScreenManager.Instance;
                var task = manager.TryReturnToRootScreen();
                float deadline = Time.realtimeSinceStartup + MenuReturnTimeoutSeconds;
                while (task != null && !task.IsCompleted && Time.realtimeSinceStartup < deadline)
                    yield return null;

                if (task == null || !task.IsCompleted || task.IsFaulted || task.IsCanceled || !task.Result)
                {
                    pitFireTeam.Log.LogError($"[UI][Hiring] Menu return failed. Current={manager.CurrentScreenController?.ScreenType} status={task?.Status} {task?.Exception}");
                    yield break;
                }

                // EFT can finish the navigation task before the menu is active.
                // Keep the callback local because closing appearance clears its fields.
                yield return null;
                while (Time.realtimeSinceStartup < deadline &&
                       (manager.CurrentScreenController?.ScreenType != EEftScreenType.MainMenu ||
                        UnityEngine.Object.FindObjectOfType<MenuScreen>() == null))
                    yield return null;

                if (Time.realtimeSinceStartup >= deadline)
                {
                    pitFireTeam.Log.LogError($"[UI][Hiring] Menu did not become active. Current={manager.CurrentScreenController?.ScreenType}");
                    yield break;
                }

            }
            finally
            {
                returnInProgress = false;
                TeammateHiringPreview.SetTransitionLoader(false);
            }
            Logger.LogInfo($"[UI][Hiring] Main menu ready. Return to My Squad={onReturn != null}");
            if (onReturn != null)
            {
                SquadSideSelectionFlow.Deactivate("return-from-add-teammate");
                onReturn();
            }
        }

        private static bool ConfigureHeadSelectionUi(EftAccountSideSelectionScreen screen)
        {
            if (screen == null)
            {
                return false;
            }

            try
            {
                HeadSelectionState headSelectionState = HeadSelectionStateField?.GetValue(screen) as HeadSelectionState;
                DefaultUIButton nextButton = NextButtonField?.GetValue(screen) as DefaultUIButton;
                if (headSelectionState?._nicknameField == null || nextButton == null)
                {
                    return false;
                }

                PrepareNicknameField(headSelectionState);
                headSelectionState.StateReady = true;
                nextButton.gameObject.SetActive(true);
                nextButton.SetRawText(GetLocalizedSocialUi("AddTeammateNext"), nextButton.HeaderSize);
                bool nicknameValid = headSelectionState._nicknameField.ValidationError(GetNicknameText(headSelectionState)) == ENicknameError.ValidNickname;
                nextButton.Interactable = !submitInProgress && nicknameValid;
                return true;
            }
            catch (Exception ex)
            {
                pitFireTeam.Log.LogError("[UI] Failed to configure head selection UI for add teammate flow.");
                pitFireTeam.Log.LogError(ex);
                return false;
            }
        }

        private static void PrepareNicknameField(HeadSelectionState headSelectionState)
        {
            if (nicknamePrepared || headSelectionState == null)
            {
                return;
            }

            if (headSelectionState._profileData != null)
            {
                headSelectionState._profileData.Nickname = resumeSelection?.nickname ?? string.Empty;
            }

            TMP_InputField inputField = headSelectionState._nicknameField != null
                ? NicknameInputField?.GetValue(headSelectionState._nicknameField) as TMP_InputField
                : null;

            if (inputField != null)
            {
                inputField.interactable = true;
                inputField.readOnly = false;
                inputField.SetTextWithoutNotify(resumeSelection?.nickname ?? string.Empty);
                inputField.Select();
                inputField.ActivateInputField();
            }

            headSelectionState._nicknameField?.ShowNicknameError(ENicknameError.ValidNickname, false);
            nicknamePrepared = true;
        }

        private static string GetNicknameText(HeadSelectionState headSelectionState)
        {
            if (headSelectionState?._nicknameField == null)
            {
                return string.Empty;
            }

            TMP_InputField inputField = NicknameInputField?.GetValue(headSelectionState._nicknameField) as TMP_InputField;
            return inputField?.text ?? headSelectionState._profileData?.Nickname ?? string.Empty;
        }

        private static IEnumerator SubmitTeammateCoroutine(FriendlyTeammateCreateRequest payload)
        {
            TeammateHiringPreview.SetTransitionLoader(true);
            Task<string> requestTask = Task.Run(() => RequestHandler.PostJson(
                "/singleplayer/pitfireteam/teammate/prepare",
                GameJson.Serialize(payload)));

            while (!requestTask.IsCompleted)
            {
                yield return null;
            }

            submitCoroutine = null;

            if (requestTask.IsFaulted)
            {
                TeammateHiringPreview.SetTransitionLoader(false);
                submitInProgress = false;
                pitFireTeam.Log.LogError("[UI] Failed to create teammate in backend.");
                pitFireTeam.Log.LogError(requestTask.Exception);
                ShowToast(GetLocalizedSocialUi("AddTeammateCreateFailed"));
                RefreshSubmitButton();
                yield break;
            }

            try
            {
                HandleCreateTeammateResponse(payload, requestTask.Result);
            }
            catch (Exception ex)
            {
                TeammateHiringPreview.SetTransitionLoader(false);
                submitInProgress = false;
                pitFireTeam.Log.LogError("[UI] Failed to process teammate create response.");
                pitFireTeam.Log.LogError(ex);
                ShowToast(GetLocalizedSocialUi("AddTeammateCreateFailed"));
                RefreshSubmitButton();
            }
        }

        private static void HandleCreateTeammateResponse(FriendlyTeammateCreateRequest payload, string responseJson)
        {
            FriendlyTeammateBodyResponse<TeammateHiringPreview.Quote> response = GameJson.Deserialize<FriendlyTeammateBodyResponse<TeammateHiringPreview.Quote>>(responseJson);
            if (response == null || response.err != 0)
            {
                TeammateHiringPreview.SetTransitionLoader(false);
                string backendError = response?.errmsg;
                ShowToast(string.IsNullOrEmpty(backendError) ? GetLocalizedSocialUi("AddTeammateCreateFailed") : GetLocalizedSocialUi(backendError));
                submitInProgress = false;
                RefreshSubmitButton();
                return;
            }
            Action onReturn = pendingReturnAction;
            TeammateHiringPreview.OpenAsync(response.data, payload, onReturn).HandleExceptions();
        }

        internal static void PreviewOpenFailed()
        {
            submitInProgress = false;
            RefreshSubmitButton();
        }

        internal sealed class FriendlyTeammateCreateRequest
        {
            public string nickname;
            public string voice;
            public string head;
        }

    }
}
