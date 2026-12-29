using System.Text.Json.Nodes;
using System.Text.Json;
using ChatShared;
using Comfort.Common;

using EFT;
using EFT.UI.Chat;
using EFT.InventoryLogic;
using EFT.Quests;
using EFT.UI;
using pitTeam.Components;
using pitTeam.Utils;

using HarmonyLib;
using SPTushonka.Common.Http;
using SPTushonka.Common.Utils;
using SPTushonka.Reflection.Il2Cpp;
using SPTushonka.Reflection.Patching;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Threading.Tasks;
using UI.Matchmaker.Group;
using UnityEngine;

namespace pitTeam.Patches
{
    internal class SocialNetworkClassPatch : ModulePatch
    {
        private static EFT.SocialNetwork? socialNetworkClass;
        private static EFT.ISocial? iChatInteractions;
        protected override MethodBase GetTargetMethod()
        {
            return AccessTools.Method(typeof(EFT.SocialNetwork), nameof(EFT.SocialNetwork.Init),
                new[] { typeof(ISocial), typeof(string), typeof(ChatContacts),
                    typeof(Result<Il2CppInterop.Runtime.InteropTypes.Arrays.Il2CppReferenceArray<ChatRoomInformation>>) });
        }

        [PatchPostfix]
        private static void PatchPostfix(EFT.SocialNetwork __instance, ISocial __0)
        {
            socialNetworkClass = __instance;
            iChatInteractions = __0;
        }

        private static float delay = 0;

        public static void RefreshFriendsList(bool force = false)
        {
            if (socialNetworkClass != null && iChatInteractions != null && (force || delay < Time.time))
            {
                delay = Time.time + (force ? 0.25f : 2f);
                RefreshContactsAsync(socialNetworkClass, iChatInteractions).HandleExceptions();
            }
        }

        private static async Task RefreshContactsAsync(SocialNetwork network, ISocial session)
        {
            var result = await session.GetFriendsList().AsManaged();
            if (result?.Succeed != true || result.Value == null || network != socialNetworkClass ||
                !ReferenceEquals(iChatInteractions, session)) return;
            var contacts = result.Value;
            if (contacts.EftFriends != null) network.EftFriendsList.UpdateItems(contacts.EftFriends.ToNativeList());
            if (contacts.IncomingRequestList != null)
                network.InputFriendsInvitations.UpdateItems(contacts.IncomingRequestList
                    .Select(invitation => new UpdatableFriendsInvitation(invitation, true)).ToNativeList());
            if (contacts.SentRequestList != null)
                network.OutputFriendsInvitations.UpdateItems(contacts.SentRequestList
                    .Select(invitation => new UpdatableFriendsInvitation(invitation, false)).ToNativeList());
            network.RebuildCombinedFriendsList();
        }

        public static void RefreshFriendsListAndSquadRoster()
        {
            SquadControlMenuUi.RequestRosterRefreshNowOrNextInject();
            RefreshFriendsList(true);
        }
    }

    internal class ChatInvitePlayersPanelRefreshPatch : ModulePatch
    {
        protected override MethodBase GetTargetMethod()
        {
            return AccessTools.Method(typeof(ChatInvitePlayersPanel), "Show");
        }

        [PatchPrefix]
        private static void PatchPrefix()
        {
            SocialNetworkClassPatch.RefreshFriendsList();
        }
    }

    internal class ChatCreateDialoguePanelRefreshPatch : ModulePatch
    {
        protected override MethodBase GetTargetMethod()
        {
            return AccessTools.Method(typeof(ChatCreateDialoguePanel), "Show");
        }

        [PatchPrefix]
        private static void PatchPrefix()
        {
            SocialNetworkClassPatch.RefreshFriendsList();
        }
    }

    internal class ChatFriendsRequestsPanelRefreshPatch : ModulePatch
    {
        protected override MethodBase GetTargetMethod()
        {
            return AccessTools.Method(typeof(ChatFriendsRequestsPanel), "Show");
        }

        [PatchPrefix]
        private static void PatchPrefix()
        {
            SocialNetworkClassPatch.RefreshFriendsList();
        }
    }

    internal class FriendRequestAcceptRefreshPatch : ModulePatch
    {
        protected override MethodBase GetTargetMethod()
        {
            return AccessTools.Method(typeof(SocialNetwork), nameof(SocialNetwork.AcceptFriendRequest));
        }

        [PatchPrefix]
        private static void PatchPrefix(ref Il2CppSystem.Action<UpdatableFriendsInvitation> __1)
        {
            var callback = __1;
            __1 = new Action<UpdatableFriendsInvitation>(invitation =>
            {
                try { callback?.Invoke(invitation); }
                finally { SocialNetworkClassPatch.RefreshFriendsListAndSquadRoster(); }
            });
        }
    }

    internal class FriendRequestAcceptAllRefreshPatch : ModulePatch
    {
        // EFT 5 inlines AcceptAllFriendRequests into the chat panel's accept-all handler,
        // so the refresh is scheduled from the handler the game really runs.
        protected override MethodBase GetTargetMethod()
        {
            return AccessTools.Method(typeof(ChatFriendsRequestsPanel), "SendAcceptRequests");
        }

        [PatchPostfix]
        private static void PatchPostfix()
        {
            RefreshAfterAcceptAll();
        }

        private static async void RefreshAfterAcceptAll()
        {
            try
            {
                await Task.Delay(1000);
                await new UnityThread();
                SocialNetworkClassPatch.RefreshFriendsListAndSquadRoster();
            }
            catch (Exception ex)
            {
                Modules.Logger.LogInfo("[UI] Failed to refresh squad roster after accepting all friend requests.");
                Modules.Logger.LogError(ex);
            }
        }
    }

    internal class TeammateContextMenuButtonsPatch : ModulePatch
    {
        private const string TeammatesRoute = "/singleplayer/pitfireteam/teammates";
        private static readonly HashSet<string> TeammateAccountIds = new HashSet<string>(StringComparer.Ordinal);
        private static float _nextRefreshTime;

        protected override MethodBase GetTargetMethod()
        {
            return AccessTools.Method(typeof(EFT.UI.Chat.ChatMemberContextInteractions), nameof(EFT.UI.Chat.ChatMemberContextInteractions.IsActive));
        }

        [PatchPrefix]
        private static bool PatchPrefix(EFT.UI.Chat.ChatMemberContextInteractions __instance, EFriendInteractionButton button, ref bool __result)
        {
            if (button == EFriendInteractionButton.WatchProfile)
            {
                return true;
            }

            UpdatableChatMember? member = __instance?._selectedMember;
            if (member == null)
            {
                return true;
            }

            if (!IsTeammateMember(member))
            {
                return true;
            }

            __result = false;
            return false;
        }

        private static bool IsTeammateMember(UpdatableChatMember member)
        {
            if (member == null || string.IsNullOrWhiteSpace(member.AccountId))
            {
                return false;
            }

            RefreshTeammateCacheIfNeeded();
            return TeammateAccountIds.Contains(member.AccountId);
        }

        private static void RefreshTeammateCacheIfNeeded()
        {
            if (Time.time < _nextRefreshTime)
            {
                return;
            }

            _nextRefreshTime = Time.time + 5f;

            try
            {
                string response = RequestHandler.GetJson(TeammatesRoute);
                if (string.IsNullOrWhiteSpace(response))
                {
                    return;
                }

                JsonNode root = JsonNode.Parse(response);
                JsonNode? dataToken = root is JsonArray ? root : root["data"];

                if (dataToken is not JsonArray teammates)
                {
                    return;
                }

                TeammateAccountIds.Clear();
                foreach (JsonNode teammate in teammates)
                {
                    string? accountId = teammate?["Aid"]?.ToString() ?? teammate?["aid"]?.ToString();
                    if (!string.IsNullOrWhiteSpace(accountId))
                    {
                        TeammateAccountIds.Add(accountId!);
                    }
                }
            }
            catch (Exception ex)
            {
                Modules.Logger.LogInfo("[UI] Failed to refresh teammate cache for social context actions.");
                Modules.Logger.LogError(ex);
            }
        }
    }

    internal class FriendRequestProfileViewPatch : ModulePatch
    {
        private const string RecruitInvitationIdPrefix = "pitfireteam-recruit-";

        protected override MethodBase GetTargetMethod()
        {
            return AccessTools.Method(typeof(ChatMemberContextInteractions), nameof(ChatMemberContextInteractions.ExecuteInteractionInternal));
        }

        [PatchPrefix]
        private static bool PatchPrefix(ChatMemberContextInteractions __instance, EFriendInteractionButton interaction)
        {
            if (interaction == EFriendInteractionButton.DeleteFromFriendsList)
                return TeammateChatDeletionPatch.Prefix(__instance);

            if (interaction != EFriendInteractionButton.WatchProfile)
            {
                return true;
            }

            UpdatableChatMember? profileMember = __instance?._invitation?.From;
            if (profileMember == null)
            {
                return true;
            }

            bool isRecruitInvitation =
                __instance._invitation?._id?.StartsWith(RecruitInvitationIdPrefix, StringComparison.Ordinal) == true;
            string currentAccountId = __instance._selectedMember?.AccountId;
            bool hasCurrentAccountId = !string.IsNullOrWhiteSpace(currentAccountId) && currentAccountId != "0";
            if (hasCurrentAccountId && !isRecruitInvitation)
            {
                return true;
            }

            string profileAccountId = hasCurrentAccountId ? currentAccountId : profileMember.AccountId;
            if (string.IsNullOrWhiteSpace(profileAccountId) || profileAccountId == "0")
            {
                return true;
            }

            OtherPlayerProfileScreenPatch.ClearPendingRecruitProfileView();
            if (isRecruitInvitation)
            {
                OtherPlayerProfileScreenPatch.PreparePendingRecruitProfileView(profileAccountId);
            }

            Task<OtherPlayerProfileScreen.OtherPlayerProfileScreenController> profileTask =
                ItemUiContext.Instance.ShowPlayerProfileScreen(profileAccountId, EItemViewType.OtherPlayerProfile).AsManaged();
            profileTask.ContinueWith(task =>
            {
                if (task.IsCanceled || task.IsFaulted || task.Result == null)
                {
                    OtherPlayerProfileScreenPatch.ClearPendingRecruitProfileView(profileAccountId);
                }
            }).HandleExceptions();
            return false;
        }
    }

    internal class FriendListInvitePlayerPanelPatch : ModulePatch
    {
        private const string TeammatesRoute = "/singleplayer/pitfireteam/teammates";

        private sealed class TeammateInviteEntry
        {
            public string AccountId;
            public string Id;
            public string Nickname;
            public int Level;
            public EChatMemberSide Side;
            public EMemberCategory MemberCategory;
            public EMemberCategory SelectedMemberCategory;
        }

        protected override MethodBase GetTargetMethod()
        {
            return AccessTools.Method(typeof(FriendListInvitePlayerPanel), nameof(FriendListInvitePlayerPanel.Show));
        }

        [PatchPrefix]
        private static void PatchPrefix(ref Diz.Binding.BindableList<UpdatableChatMember> friendsList)
        {
            friendsList = BuildInviteableFriendsList(friendsList);
        }

        private static Diz.Binding.BindableList<UpdatableChatMember> BuildInviteableFriendsList(Diz.Binding.BindableList<UpdatableChatMember> source)
        {
            List<UpdatableChatMember> filtered = new List<UpdatableChatMember>();
            HashSet<string> seenAccountIds = new HashSet<string>(StringComparer.Ordinal);
            Dictionary<string, TeammateInviteEntry> teammatesByAccountId = LoadTeammateInviteEntries();

            if (source != null)
            {
                foreach (UpdatableChatMember member in source)
                {
                    if (!ShouldIncludeInviteMember(member))
                    {
                        continue;
                    }

                    string accountId = GetStableAccountId(member);
                    if (teammatesByAccountId.TryGetValue(accountId, out TeammateInviteEntry teammate))
                    {
                        NormalizeInviteTeammateMember(member, teammate);
                    }

                    if (!seenAccountIds.Add(accountId))
                    {
                        continue;
                    }

                    filtered.Add(member);
                }
            }

            foreach (TeammateInviteEntry teammate in teammatesByAccountId.Values)
            {
                if (!seenAccountIds.Add(teammate.AccountId))
                {
                    continue;
                }

                UpdatableChatMember teammateMember = UpdatableChatMember.FindOrCreate(teammate.Id,
                    new Func<string, UpdatableChatMember>(static memberId => new UpdatableChatMember(memberId)));
                teammateMember.AccountId = teammate.AccountId;
                teammateMember.Info.Nickname = teammate.Nickname;
                teammateMember.Info.Level = teammate.Level;
                teammateMember.Info.Side = teammate.Side;
                NormalizeInviteTeammateMember(teammateMember, teammate);
                filtered.Add(teammateMember);
            }

            return new Diz.Binding.BindableList<UpdatableChatMember>(filtered.ToNativeList());
        }

        private static Dictionary<string, TeammateInviteEntry> LoadTeammateInviteEntries()
        {
            Dictionary<string, TeammateInviteEntry> teammatesByAccountId = new Dictionary<string, TeammateInviteEntry>(StringComparer.Ordinal);

            try
            {
                string response = RequestHandler.GetJson(TeammatesRoute);
                if (string.IsNullOrWhiteSpace(response))
                {
                    return teammatesByAccountId;
                }

                JsonNode root = JsonNode.Parse(response);
                JsonNode dataToken = root is JsonArray ? root : root["data"];
                if (dataToken is not JsonArray teammates)
                {
                    return teammatesByAccountId;
                }

                foreach (JsonNode teammate in teammates)
                {
                    string accountId = teammate?["Aid"]?.ToString() ?? teammate?["aid"]?.ToString();
                    string id = teammate?["Id"]?.ToString() ?? teammate?["id"]?.ToString();
                    string nickname = teammate?["Info"]?["Nickname"]?.ToString() ?? teammate?["info"]?["nickname"]?.ToString();
                    JsonNode info = teammate?["Info"] ?? teammate?["info"];
                    EMemberCategory category = ParseMemberCategory(
                        (info?["MemberCategory"] ?? info?["memberCategory"])?.ToString(), EMemberCategory.Unheard);

                    if (string.IsNullOrWhiteSpace(accountId) || string.IsNullOrWhiteSpace(id) || string.IsNullOrWhiteSpace(nickname))
                    {
                        continue;
                    }

                    teammatesByAccountId[accountId] = new TeammateInviteEntry
                    {
                        AccountId = accountId,
                        Id = id,
                        Nickname = nickname,
                        Level = ParseInt(teammate?["Info"]?["Level"]?.ToString() ?? teammate?["info"]?["level"]?.ToString()),
                        Side = ParseSide(teammate?["Info"]?["Side"]?.ToString() ?? teammate?["info"]?["side"]?.ToString()),
                        MemberCategory = category,
                        SelectedMemberCategory = ParseMemberCategory(
                            (info?["SelectedMemberCategory"] ?? info?["selectedMemberCategory"])?.ToString(), category)
                    };
                }
            }
            catch (Exception ex)
            {
                Modules.Logger.LogInfo("[UI] Failed to build teammate invite list.");
                Modules.Logger.LogError(ex);
            }

            return teammatesByAccountId;
        }

        private static void NormalizeInviteTeammateMember(UpdatableChatMember member, TeammateInviteEntry teammate)
        {
            if (member?.Info == null)
            {
                return;
            }

            member.Info.MemberCategory = teammate.MemberCategory;
            member.Info.SelectedMemberCategory = teammate.SelectedMemberCategory;
        }

        private static EMemberCategory ParseMemberCategory(string value, EMemberCategory fallback)
        {
            return Enum.TryParse(value, true, out EMemberCategory category) ? category : fallback;
        }

        private static bool ShouldIncludeInviteMember(UpdatableChatMember member)
        {
            if (member == null)
            {
                return false;
            }

            if (member.Info == null)
            {
                return false;
            }

            if (member.Info.MemberCategory == EMemberCategory.Developer)
            {
                return false;
            }

            return !string.IsNullOrWhiteSpace(GetStableAccountId(member));
        }

        private static string GetStableAccountId(UpdatableChatMember member)
        {
            return !string.IsNullOrWhiteSpace(member?.AccountId) ? member.AccountId : member?.Id ?? string.Empty;
        }

        private static int ParseInt(string value)
        {
            return int.TryParse(value, out int parsed) ? parsed : 1;
        }

        private static EChatMemberSide ParseSide(string side)
        {
            if (string.Equals(side, "Bear", StringComparison.OrdinalIgnoreCase))
            {
                return EChatMemberSide.Bear;
            }

            if (string.Equals(side, "Savage", StringComparison.OrdinalIgnoreCase))
            {
                return EChatMemberSide.Savage;
            }

            return EChatMemberSide.Usec;
        }
    }

    internal class TeammateGroupContextMenuButtonsPatch : ModulePatch
    {
        private const string TeammatesRoute = "/singleplayer/pitfireteam/teammates";
        private static readonly HashSet<string> TeammateAccountIds = new HashSet<string>(StringComparer.Ordinal);
        private static float _nextRefreshTime;

        protected override MethodBase GetTargetMethod()
        {
            return AccessTools.Method(typeof(EFT.UI.Matchmaker.RaidGroupContextInteractions), nameof(EFT.UI.Matchmaker.RaidGroupContextInteractions.IsActive));
        }

        [PatchPrefix]
        private static bool PatchPrefix(EFT.UI.Matchmaker.RaidGroupContextInteractions __instance, ERaidPlayerButton button, ref bool __result)
        {
            if (button == ERaidPlayerButton.RemovePlayer)
            {
                return true;
            }

            EFT.GroupPlayer groupMember = __instance?._selectedPlayer;
            EFT.UI.Matchmaker.IMatchmakerController controller = __instance?._matchmakerPlayersController;
            if (groupMember == null || controller == null || string.IsNullOrWhiteSpace(groupMember.AccountId))
            {
                return true;
            }

            if (!controller.IsInGroup(groupMember.AccountId))
            {
                return true;
            }

            if (!IsTeammateAccountId(groupMember.AccountId))
            {
                return true;
            }

            __result = false;
            return false;
        }

        internal static bool IsTeammateAccountId(string accountId)
        {
            RefreshTeammateCacheIfNeeded();
            return TeammateAccountIds.Contains(accountId);
        }

        private static void RefreshTeammateCacheIfNeeded()
        {
            if (Time.time < _nextRefreshTime)
            {
                return;
            }

            _nextRefreshTime = Time.time + 5f;

            try
            {
                string response = RequestHandler.GetJson(TeammatesRoute);
                if (string.IsNullOrWhiteSpace(response))
                {
                    return;
                }

                JsonNode root = JsonNode.Parse(response);
                JsonNode dataToken = root is JsonArray ? root : root["data"];

                if (dataToken is not JsonArray teammates)
                {
                    return;
                }

                TeammateAccountIds.Clear();
                foreach (JsonNode teammate in teammates)
                {
                    string accountId = teammate?["Aid"]?.ToString() ?? teammate?["aid"]?.ToString();
                    if (!string.IsNullOrWhiteSpace(accountId))
                    {
                        TeammateAccountIds.Add(accountId);
                    }
                }
            }
            catch (Exception ex)
            {
                Modules.Logger.LogInfo("[UI] Failed to refresh teammate cache for group context actions.");
                Modules.Logger.LogError(ex);
            }
        }
    }

    /** Refresh friends list whenever we complete a quest **/
    internal class QuestClassPatch : ModulePatch
    {
        protected override MethodBase GetTargetMethod()
        {
            return AccessTools.Method(typeof(EFT.Quests.Quest), "SetStatus");
        }

        [PatchPostfix]
        private static void PatchPostfix(EFT.Quests.Quest __instance)
        {
            if (__instance.QuestStatus == EQuestStatus.Success)
            {
                SocialNetworkClassPatch.RefreshFriendsList();
            }
        }

    }
}
