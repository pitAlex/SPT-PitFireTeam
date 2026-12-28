using pitTeam.Server.Models;
using SPTarkov.Server.Core.Models.Common;
using SPTarkov.Server.Core.Models.Eft.Common.Tables;

namespace pitTeam.Server.Services;

public partial class FriendlyTeammateService
{
    private const string DeletionDocument = "pending-deletion.json";

    public void CaptureRecruitmentGearPrice(FriendlyRecruitRequestEntry candidate)
    {
        if (candidate.RecruitmentGearPrice.HasValue) return;
        if (!TryDeserializeRecruitProfile(candidate, out var profile))
            throw new FriendlyTeammateException("TeammateHirePriceFailed");
        candidate.RecruitmentGearPrice = CalculateRecruitmentGearPrice(profile);
    }

    public FriendlyTeammateDeleteResponse DeleteTeammateWithPayment(MongoId sessionId, FriendlyTeammateDeleteRequest request)
    {
        lock (CreationLock)
        {
            RecoverTeammateCreation(sessionId);
            if (!int.TryParse(request.AccountId, out int aid) || aid <= 0)
                throw new FriendlyTeammateException("TeammateDeleteFailed");
            bool deleted, deliveryPending = false;
            try
            {
                RecoverTeammateDeletion(sessionId);
                var teammate = LoadTeammates(sessionId).FirstOrDefault(profile => profile.Aid == aid);
                var receipt = storage.Read<FriendlyTeammateDeletionJournal>(sessionId, DeletionDocument);
                deleted = teammate != null ? DeleteTeammate(sessionId, teammate)
                    : receipt?.Aid == aid && receipt.State == "complete";
            }
            catch (FriendlyTeammateException ex) when (ex.Message == "TeammateDeleteDeliveryFailed")
            {
                // Recovery can be retrying a different member's courier. Only acknowledge
                // the requested removal if its receipt and profile deletion agree.
                var receipt = storage.Read<FriendlyTeammateDeletionJournal>(sessionId, DeletionDocument);
                if (receipt?.Aid != aid || receipt.State != "delivering" || storage.Exists(sessionId, $"{aid}.json"))
                    throw new FriendlyTeammateException("TeammateDeleteFailed");
                deleted = deliveryPending = true;
            }
            return new() { Deleted = deleted, DeliveryPending = deliveryPending,
                PlayerStashItems = GetPlayerStashItems(GetPlayerProfile(sessionId)) };
        }
    }

    private bool DeleteTeammate(MongoId sessionId, BotBase teammate)
    {
        lock (CreationLock)
        {
            if (CompanionPolicy(teammate)?.PinnedRoster == true)
                throw new FriendlyTeammateException("CompanionRemovalLocked");
            RecoverTeammateCreation(sessionId);
            RecoverTeammateDeletion(sessionId);
            int aid = teammate.Aid ?? throw new FriendlyTeammateException("TeammateDeleteFailed");
            // Another request/recovery may already have removed this profile.
            if (!storage.Exists(sessionId, $"{aid}.json")) return false;
            int price = GetTeammateSettings(sessionId, teammate).RecruitmentGearPrice ?? 0;
            if (price < 0) throw new FriendlyTeammateException("TeammateDeleteFailed");
            var player = GetPlayerProfile(sessionId);
            if (saveServer.IsProfileInvalidOrUnloadable(sessionId))
                throw new FriendlyTeammateException("TeammateDeleteFailed");
            var journal = PrepareTeammateRemovalDelivery(sessionId, teammate, price);
            if (price == 0) return CompleteTeammateDeletion(sessionId, journal);

            var originalItems = cloner.Clone(player.Inventory!.Items)!;
            journal.MoneyBefore = CreationMoneySignature(player);
            try { DeductRoublesFromPlayerStash(player, price); }
            catch (FriendlyTeammateException) { throw new FriendlyTeammateException("TeammateDeleteInsufficientFunds"); }
            journal.MoneyAfter = CreationMoneySignature(player);
            journal.State = "paying";
            try
            {
                storage.Write(sessionId, DeletionDocument, journal);
                SavePlayerMoneyVerified(sessionId, journal.MoneyAfter, "TeammateDeleteRecoveryFailed");
                return CompleteTeammateDeletion(sessionId, journal);
            }
            catch
            {
                var saved = storage.Read<FriendlyTeammateDeletionJournal>(sessionId, DeletionDocument);
                if (saved?.Aid != aid || saved.State is not ("complete" or "delivering"))
                {
                    journal.State = "refunding";
                    journal.RefundMoneyItems = SnapshotRefundMoney(originalItems);
                    try { storage.Write(sessionId, DeletionDocument, journal); }
                    finally { player.Inventory.Items = originalItems; }
                    SavePlayerMoneyVerified(sessionId, journal.MoneyBefore, "TeammateDeleteRecoveryFailed");
                    journal.State = "pending";
                    journal.RefundMoneyItems = null;
                    storage.Write(sessionId, DeletionDocument, journal);
                }
                throw;
            }
        }
    }

    public void RecoverTeammateDeletion(MongoId sessionId, bool allowPendingDelivery = false)
    {
        lock (CreationLock)
        {
            var journal = storage.Read<FriendlyTeammateDeletionJournal>(sessionId, DeletionDocument);
            if (journal?.State == "delivering")
            {
                try { FinishTeammateRemovalDelivery(sessionId, journal); }
                catch (FriendlyTeammateException ex) when (allowPendingDelivery && ex.Message == "TeammateDeleteDeliveryFailed")
                {
                    // The roster is already committed. Leave the outbox intact for the next retry.
                }
                return;
            }
            if (journal?.State is not ("paying" or "refunding")) return;
            var player = GetPlayerProfile(sessionId);
            if (journal.State == "refunding")
                RestoreRefundMoney(player, journal.RefundMoneyItems, journal.MoneyBefore, journal.MoneyAfter, "TeammateDeleteRecoveryFailed");
            string money = CreationMoneySignature(player);
            if (money == journal.MoneyAfter)
            {
                SavePlayerMoneyVerified(sessionId, journal.MoneyAfter, "TeammateDeleteRecoveryFailed");
                CompleteTeammateDeletion(sessionId, journal);
            }
            else if (money == journal.MoneyBefore)
            {
                SavePlayerMoneyVerified(sessionId, journal.MoneyBefore, "TeammateDeleteRecoveryFailed");
                journal.State = "pending";
                journal.RefundMoneyItems = null;
                storage.Write(sessionId, DeletionDocument, journal);
            }
            else throw new FriendlyTeammateException("TeammateDeleteRecoveryFailed");
        }
    }

    private bool CompleteTeammateDeletion(MongoId sessionId, FriendlyTeammateDeletionJournal journal)
    {
        // Payment journals written before courier returns did not contain a prepared message.
        if (journal.Delivery == null)
        {
            var teammate = storage.ReadProfiles(sessionId).FirstOrDefault(profile => profile.Aid == journal.Aid);
            if (teammate != null)
            {
                var delivery = PrepareTeammateRemovalDelivery(sessionId, teammate, journal.Price);
                journal.Delivery = delivery.Delivery;
                journal.DeliveryReceipt = delivery.DeliveryReceipt;
                journal.DeliverySourceIds = delivery.DeliverySourceIds;
            }
        }
        journal.State = journal.Delivery == null ? "complete" : "delivering";
        bool deleted = storage.DeleteTeammate(sessionId, journal.Aid,
            new Dictionary<string, string> { [DeletionDocument] = jsonUtil.Serialize(journal)! });
        if (!deleted) throw new FriendlyTeammateException("TeammateDeleteRecoveryFailed");
        if (journal.Delivery != null) FinishTeammateRemovalDelivery(sessionId, journal);
        logger.Info($"Deleted teammate '{journal.Aid}' recruitmentGearPrice={journal.Price}");
        return true;
    }
}
