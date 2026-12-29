using System.Text.Json.Nodes;
using System.Text.Json;
using System;
using ChatShared;
using System.Linq;
using System.Reflection;
using System.Threading.Tasks;
using Comfort.Common;
using EFT;
using EFT.InventoryLogic;
using EFT.UI;
using EFT.UI.Chat;
using HarmonyLib;
using pitTeam.Patches;
using pitTeam.Utils;
using SPTushonka.Common.Http;
using SPTushonka.Reflection.Patching;

namespace pitTeam.Modules
{
    internal static class TeammateDeletion
    {
        private static bool busy;
        private sealed class DeleteResponse
        {
            public bool deleted;
            public bool deliveryPending;
            public JsonElement playerStashItems;
        }

        internal static string ConfirmationText(string nickname, int? price) => price.HasValue
            ? string.Format(pitFireTeam.GetSocialUiText("RemoveRecruitedTeammatePrompt"), nickname, price.Value.ToString("N0"))
            : string.Format(pitFireTeam.GetSocialUiText("RemoveTeammatePrompt"), nickname);

        internal static async Task<bool> DeleteAsync(string accountId)
        {
            await new UnityThread();
            if (busy) return false;
            if (OtherPlayerProfileScreenPatch.LoadoutStashRefreshRequired)
            {
                AddTeammateCreationFlow.ShowToast(pitFireTeam.GetSocialUiText("LiveStashRefreshFailed"));
                return false;
            }
            busy = true;
            bool awaitingConfirmation = false;
            bool deleted = false;
            try
            {
                var context = ItemUiContext.Instance;
                var session = context?.Session;
                var inventory = context?._inventoryController;
                if (session?.Profile == null || inventory == null)
                    throw new InvalidOperationException("Player inventory is unavailable for deletion payment refresh");
                string body = GameJson.Serialize(new { accountId });
                awaitingConfirmation = true;
                string json = await Task.Run(() => RequestHandler.PostJson("/singleplayer/pitfireteam/teammate/delete", body));
                await new UnityThread();
                var response = GameJson.Deserialize<FriendlyTeammateBodyResponse<DeleteResponse>>(json)
                    ?? throw new InvalidOperationException("Empty teammate removal response.");
                if (response.err != 0)
                {
                    awaitingConfirmation = false;
                    string key = response.errmsg ?? "TeammateDeleteFailed";
                    await ItemUiContext.Instance.ShowMessageWindow(pitFireTeam.GetSocialUiText(key),
                        acceptAction: null, cancelAction: null,
                        caption: key == "TeammateDeleteInsufficientFunds" ? "ragfair/Not enough money".Localized()
                            : pitFireTeam.GetSocialUiText("RemoveTeammateTitle"), forceShow: true).WindowResult;
                    return false;
                }
                if (response.data == null) throw new InvalidOperationException("Missing teammate removal result.");
                awaitingConfirmation = false;
                if (!response.data.deleted) return false;
                deleted = true;

                // Decode native items only after confirming removal. A bad item cannot
                // undo payment or keep the removed account in the raid group.
                try
                {
                    Components.SquadControlMenuUi.TryGetMatchmakerController(out var controller);
                    ContextInteractionsPlayerRemovePatch.RemoveConfirmed(controller, accountId, permanentlyDeleted: true);
                }
                catch (Exception ex) { pitFireTeam.Log.LogError($"[UI] Failed to clear removed teammate '{accountId}' from group: {ex}"); }
                try
                {
                    var stash = GameJson.Deserialize<JsonType.FlatItem[]>(response.data.playerStashItems.GetRawText());
                    OtherPlayerProfileScreenPatch.ApplyServerSavedPlayerStash(session.Profile, inventory,
                        session.RagFair, stash);
                }
                catch (Exception ex)
                {
                    OtherPlayerProfileScreenPatch.RequireStashRefresh();
                    pitFireTeam.Log.LogError($"[UI] Teammate '{accountId}' was removed, but live stash refresh failed: {ex}");
                }
                try { SocialNetworkClassPatch.RefreshFriendsList(true); }
                catch (Exception ex) { pitFireTeam.Log.LogError($"[UI] Removed teammate '{accountId}' could not be refreshed in the friends list: {ex}"); }
                if (OtherPlayerProfileScreenPatch.LoadoutStashRefreshRequired)
                    AddTeammateCreationFlow.ShowToast(pitFireTeam.GetSocialUiText("LiveStashRefreshFailed"));
                if (response.data.deliveryPending)
                    AddTeammateCreationFlow.ShowToast(pitFireTeam.GetSocialUiText("TeammateDeleteDeliveryFailed"));
                return true;
            }
            catch (Exception ex)
            {
                await new UnityThread();
                pitFireTeam.Log.LogError($"[UI] Teammate removal '{accountId}' (confirmed={deleted}): {ex}");
                if (deleted) return true;
                if (awaitingConfirmation) OtherPlayerProfileScreenPatch.RequireStashRefresh();
                AddTeammateCreationFlow.ShowToast(pitFireTeam.GetSocialUiText(
                    awaitingConfirmation ? "LiveStashRefreshFailed" : "TeammateDeleteFailed"));
                return false;
            }
            finally
            {
                await new UnityThread();
                busy = false;
            }
        }

        internal static async Task DeleteSocialAsync(SocialNetwork network, UpdatableChatMember member, string accountId, int? price, Callback callback)
        {
            bool deleted = false;
            try
            {
                if (await ItemUiContext.Instance.ShowMessageWindow(out _, ConfirmationText(member.Info.Nickname, price),
                    pitFireTeam.GetSocialUiText("RemoveTeammateTitle"), true))
                    deleted = await DeleteAsync(accountId);
                await new UnityThread();
                if (deleted)
                {
                    Components.SquadControlMenuUi.RequestRosterRefreshNowOrNextInject();
                    network.FriendsList.Remove(member);
                }
            }
            catch (Exception ex) { pitFireTeam.Log.LogError($"[UI] Social teammate deletion failed: {ex}"); }
            await new UnityThread();
            callback?.Invoke(deleted ? SuccessfulResult.New : new FailedResult(pitFireTeam.GetSocialUiText("TeammateDeleteFailed"), 0));
        }
    }
}

namespace pitTeam.Patches
{
    // EFT 5 inlines RemoveFromFriendsList in both native chat paths, so the stock
    // guard is also routed from the context-menu interaction patch in SocialPatch.cs.
    internal sealed class TeammateChatDeletionPatch : ModulePatch
    {
        protected override MethodBase GetTargetMethod() => AccessTools.Method(
            typeof(ChatMemberContextInteractions), nameof(ChatMemberContextInteractions.DeleteFromFriendsList));

        [PatchPrefix]
        internal static bool Prefix(ChatMemberContextInteractions __instance) =>
            TeammateSocialDeletionPatch.AllowStockRemoval(__instance._social, __instance._selectedMember, null);
    }

    // Stock removal drops the member immediately, even when the backend rejects payment.
    internal sealed class TeammateSocialDeletionPatch : ModulePatch
    {
        protected override MethodBase GetTargetMethod() => AccessTools.Method(typeof(SocialNetwork), nameof(SocialNetwork.RemoveFromFriendsList));

        [PatchPrefix]
        private static bool Prefix(SocialNetwork __instance, UpdatableChatMember member, Callback callback) =>
            AllowStockRemoval(__instance, member, callback);

        internal static bool AllowStockRemoval(SocialNetwork network, UpdatableChatMember member, Callback callback)
        {
            if (member == null || network == null) return false;
            try
            {
                JsonNode root = JsonNode.Parse(RequestHandler.GetJson("/singleplayer/pitfireteam/teammates"));
                var teammates = (root as JsonArray) ?? root["data"] as JsonArray;
                if (teammates == null) throw new InvalidOperationException("Unable to resolve teammate roster");
                var entry = teammates.FirstOrDefault(item =>
                    (item["Aid"] ?? item["aid"])?.ToString() == member.AccountId
                    || (item["Id"] ?? item["id"])?.ToString() == member.Id);
                if (entry == null) return true;
                string accountId = (entry["Aid"] ?? entry["aid"])?.ToString();
                int? price = (entry["RecruitmentGearPrice"] ?? entry["recruitmentGearPrice"])?.GetValue<int>();
                Modules.TeammateDeletion.DeleteSocialAsync(network, member, accountId, price, callback).HandleExceptions();
            }
            catch (Exception ex)
            {
                pitFireTeam.Log.LogError($"[UI] Could not validate social deletion: {ex}");
                callback?.Invoke(new FailedResult(pitFireTeam.GetSocialUiText("TeammateDeleteFailed"), 0));
            }
            return false;
        }
    }
}
