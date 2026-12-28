using System.Text.Json.Nodes;
using pitTeam.Utils;
using Comfort.Common;
using EFT;
using EFT.Customization;
using EFT.UI;
using SPTushonka.Common.Http;
using System;
using System.Linq;
using UnityEngine;

namespace pitTeam.Patches
{
    internal partial class OtherPlayerProfileScreenPatch
    {
        private static void ConfigureVoiceDropdown(OtherPlayerProfileScreen screen, RectTransform row,
            OtherPlayerProfile profile)
        {
            try
            {
                CustomizationSolver solver = Singleton<CustomizationSolver>.Instance;
                if (solver == null || !profile.Customization.TryGetValue(EBodyModelPart.Voice, out MongoID currentVoice))
                {
                    return;
                }

                // Use all loaded voice templates, including Scav/boss and unrestricted voices.
                var voices = solver._voices.Values.Where(voice => voice != null).OrderBy(voice => voice.Name).ToList();

                if (voices.Count == 0)
                {
                    return;
                }

                DropDownBox dropdown = CreateProfileDropdown(row.Find("Lower") as RectTransform);
                if (dropdown == null) return;

                int appliedIndex = voices.FindIndex(voice => voice.Id == currentVoice);
                string[] labels = voices.Select(voice => voice.NameLocalizationKey.Localized(null)).ToArray();
                // Unknown legacy voices must not be silently changed just by opening the screen.
                if (appliedIndex < 0)
                {
                    voices.Insert(0, null);
                    labels = new[] { currentVoice.ToString() }.Concat(labels).ToArray();
                    appliedIndex = 0;
                }

                dropdown.Show(labels.ToNativeList());
                dropdown.UpdateValue(appliedIndex, false);
                dropdown.Interactable = true;
                ProfileDropdowns.SubscribeEvent<int>(dropdown.OnValueChanged, index =>
                {
                    if (row == null || !row.gameObject.activeInHierarchy || ActiveProfileScreen != screen
                        || index < 0 || index >= voices.Count || index == appliedIndex)
                    {
                        return;
                    }

                    if (voices[index] == null)
                    {
                        dropdown.UpdateValue(appliedIndex, false);
                        return;
                    }

                    CustomizationPlayerVoice selected = voices[index];
                    dropdown.Interactable = false;
                    try
                    {
                        string response = RequestHandler.PostJson("/singleplayer/pitfireteam/teammate/profile/voice",
                            SerializeBody(new { aid = profile.AccountId, voice = selected.Id.ToString() }));
                        // A missing/malformed response is not a confirmed save.
                        if (string.IsNullOrWhiteSpace(response) || (int?)JsonNode.Parse(response)["err"] != 0)
                        {
                            throw new InvalidOperationException("Teammate voice save was not confirmed.");
                        }
                        profile.Customization[EBodyModelPart.Voice] = selected.Id;
                        appliedIndex = index;
                        MarkSquadRosterDirty(profile.AccountId);
                    }
                    catch (Exception ex)
                    {
                        dropdown.UpdateValue(appliedIndex, false);
                        Modules.Logger.LogError("[UI] Failed to persist teammate voice change.");
                        Modules.Logger.LogError(ex);
                        EFT.Communications.NotificationManager.DisplayWarningNotification(
                            GetSocialUiText("VoiceChangeFailed"), EFT.Communications.ENotificationDurationType.Default);
                        return;
                    }
                    finally
                    {
                        if (dropdown != null) dropdown.Interactable = true;
                    }

                    // Preview failure must not undo a confirmed save.
                    new VoicePreviewSpeaker().PlayVoice(selected.Name).HandleExceptions();
                });
            }
            catch (Exception ex)
            {
                Modules.Logger.LogError("[UI] Failed to create teammate voice dropdown.");
                Modules.Logger.LogError(ex);
            }
        }
    }
}
