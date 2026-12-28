using pitTeam.Server.Models;
using SPTarkov.Common.Models.Logging;
using SPTarkov.DI.Annotations;
using SPTarkov.Server.Core.Constants;
using SPTarkov.Server.Core.Helpers.Profile;
using SPTarkov.Server.Core.Models.Common;
using SPTarkov.Server.Core.Models.Enums;
using SPTarkov.Server.Core.Models.Eft.Profile;
using SPTarkov.Server.Core.Models.Utils;

namespace pitTeam.Server.Services;

[Injectable]
public class FriendlyRecruitService(
    FriendlyTeammateStorage storage,
    ProfileHelper profileHelper,
    FriendlyTeammateService teammateService,
    ISptLogger<FriendlyRecruitService> logger
)
{
    private const string RecruitRequestsFileName = "recruit-requests.json";

    public void QueueRecruitPickups(MongoId sessionId, List<FriendlyRecruitPickupCandidate>? candidates)
    {
        lock (FriendlyTeammateService.CreationLock)
        {
            if (candidates == null || candidates.Count == 0)
            {
                logger.Warning($"Recruit pickup request for session '{sessionId}' contained no candidates.");
                return;
            }

            var playerLevel = profileHelper.GetPmcProfile(sessionId)?.Info?.Level ?? 1;
            var successfulCandidates = new List<FriendlyRecruitRequestEntry>();
#if DEBUG
            var forcedDebugProfileIds = new HashSet<string>(StringComparer.Ordinal);
#endif
            foreach (var candidate in candidates)
            {
                if (!IsValidCandidate(candidate))
                {
                    logger.Warning(
                        $"Skipped invalid recruit pickup candidate for session '{sessionId}'. " +
                        $"profileId='{candidate?.ProfileId ?? string.Empty}' nickname='{candidate?.Nickname ?? string.Empty}' " +
                        $"voice='{candidate?.Voice ?? string.Empty}' head='{candidate?.Head ?? string.Empty}'");
                    continue;
                }

                // Do not award donation credit or retain protected kit in the invitation.
                teammateService.SanitizeRecruitCandidateEquipment(sessionId, candidate);
                string[] donationSlots = candidate.GivenEquipmentSlots ?? [];
                bool isPmc = string.Equals(candidate.Side, Sides.Usec, StringComparison.OrdinalIgnoreCase) ||
                    string.Equals(candidate.Side, Sides.Bear, StringComparison.OrdinalIgnoreCase);
                int invitationChance = pitTeam.Shared.GiveGearInvitePolicy.Apply(
                    CalculateRecruitChance(playerLevel, Math.Max(1, candidate.Level)),
                    isPmc ? donationSlots : []);
                int? companionChance = teammateService.CompanionRosterInvitationChance(sessionId, candidate);
                if (companionChance.HasValue) invitationChance = companionChance.Value;
                if (companionChance == 0)
                {
                    logger.Info($"[Recruit] '{candidate.Nickname}' excluded by companion invitation policy.");
                    continue;
                }
#if DEBUG
                bool forceInvite = IsDebugForcedInvite(candidate);
                if (forceInvite)
                {
                    forcedDebugProfileIds.Add(candidate.ProfileId);
                    logger.Info($"[DebugRecruit] Invitation roll bypassed for '{candidate.Nickname}'; normalChance={invitationChance}% donationSlots={string.Join(",", donationSlots)}.");
                }
#else
                const bool forceInvite = false;
#endif
                if (!forceInvite)
                {
                    int roll = Random.Shared.Next(0, 101);
                    logger.Info($"[Recruit] '{candidate.Nickname}' roll={roll} threshold={invitationChance} " +
                        $"passed={roll <= invitationChance} donationSlots={donationSlots.Length}");
                    if (roll > invitationChance) continue;
                }

                successfulCandidates.Add(new FriendlyRecruitRequestEntry
                {
                    ProfileId = candidate.ProfileId,
                    AccountId = candidate.AccountId?.Trim() ?? string.Empty,
                    Nickname = candidate.Nickname.Trim(),
                    Level = Math.Max(1, candidate.Level),
                    Side = candidate.Side?.Trim() ?? string.Empty,
                    Voice = candidate.Voice.Trim(),
                    Head = candidate.Head.Trim(),
                    ProfileJson = candidate.ProfileJson?.Trim() ?? string.Empty,
                    Aggression = candidate.GetSavedAggression(),
                    GivenEquipmentSlots = donationSlots,
                    CreatedAt = DateTimeOffset.UtcNow.ToUnixTimeSeconds(),
                });
            }

            if (successfulCandidates.Count == 0) return;

            var pending = LoadRecruitRequests(sessionId);
#if DEBUG
            successfulCandidates = PreferDebugRecruitCandidates(successfulCandidates, forcedDebugProfileIds);
#endif
            var picked = successfulCandidates[Random.Shared.Next(successfulCandidates.Count)];
            var accepted = storage.Read<Dictionary<string, int>>(sessionId, "accepted-recruits.json");
            if (accepted?.ContainsKey(picked.ProfileId) == true
                || pending.Any(entry => string.Equals(entry.ProfileId, picked.ProfileId, StringComparison.Ordinal)))
            {
                logger.Info($"Skipped duplicate recruit pickup request '{picked.Nickname}' for session '{sessionId}'");
                return;
            }

            EnsureRecruitRequestAccountId(sessionId, pending, picked);
            teammateService.CaptureRecruitmentGearPrice(picked);
            pending.Add(picked);
            SaveRecruitRequests(sessionId, pending);
            logger.Info($"Queued recruit pickup request '{picked.Nickname}' for session '{sessionId}'");
        }
    }

    public List<FriendlySocialFriendRequestEntry> ListRecruitFriendRequests(MongoId sessionId)
    {
        lock (FriendlyTeammateService.CreationLock)
        {
            var pending = LoadRecruitRequests(sessionId);
            if (pending.Count == 0)
            {
                return [];
            }

            if (EnsureRecruitRequestAccountIds(sessionId, pending))
            {
                SaveRecruitRequests(sessionId, pending);
            }

            var toId = sessionId.ToString();
            return pending.Select(entry => new FriendlySocialFriendRequestEntry
            {
                Id = $"pitfireteam-recruit-{entry.ProfileId}",
                From = entry.ProfileId,
                To = toId,
                Date = entry.CreatedAt,
                Profile = CreateRecruitRequestMember(entry),
            }).ToList();
        }
    }

    public bool TryGetRecruitProfile(MongoId sessionId, string? accountId, out GetOtherProfileResponse? profile)
    {
        lock (FriendlyTeammateService.CreationLock)
        {
            profile = null;
            if (string.IsNullOrWhiteSpace(accountId))
            {
                return false;
            }

            var pending = LoadRecruitRequests(sessionId);
            if (EnsureRecruitRequestAccountIds(sessionId, pending))
            {
                SaveRecruitRequests(sessionId, pending);
            }

            var request = pending.FirstOrDefault(entry => IsRecruitIdentityMatch(entry, accountId));
            if (request == null)
            {
                return false;
            }

            return teammateService.TryGetRecruitCandidateProfile(sessionId, request, out profile);
        }
    }

    public bool AcceptRecruitRequest(MongoId sessionId, string? profileId) =>
        teammateService.AcceptRecruitInvitation(sessionId, profileId);

    public bool AcceptAllRecruitRequests(MongoId sessionId) =>
        teammateService.AcceptAllRecruitInvitations(sessionId);

    public bool DeclineRecruitRequest(MongoId sessionId, string? profileId)
    {
        lock (FriendlyTeammateService.CreationLock)
        {
            if (string.IsNullOrWhiteSpace(profileId))
            {
                return false;
            }

            var pending = LoadRecruitRequests(sessionId);
            var removed = pending.RemoveAll(entry => string.Equals(entry.ProfileId, profileId, StringComparison.Ordinal)) > 0;
            if (removed)
            {
                SaveRecruitRequests(sessionId, pending);
            }

            return removed;

        }
    }

    private List<FriendlyRecruitRequestEntry> LoadRecruitRequests(MongoId sessionId)
    {
        var requests = storage.Read<List<FriendlyRecruitRequestEntry>>(sessionId, RecruitRequestsFileName) ?? [];
        bool changed = false;
        foreach (var request in requests)
            changed |= teammateService.SanitizeRecruitCandidateEquipment(sessionId, request);
        if (changed) SaveRecruitRequests(sessionId, requests);
        return requests;
    }

    private void SaveRecruitRequests(MongoId sessionId, List<FriendlyRecruitRequestEntry> requests) =>
        storage.Write(sessionId, RecruitRequestsFileName, requests);

    private static bool IsValidCandidate(FriendlyRecruitPickupCandidate candidate)
    {
        return candidate != null &&
               !string.IsNullOrWhiteSpace(candidate.ProfileId) &&
               !string.IsNullOrWhiteSpace(candidate.Nickname) &&
               !string.IsNullOrWhiteSpace(candidate.Voice) &&
               !string.IsNullOrWhiteSpace(candidate.Head);
    }

    private static bool IsRecruitIdentityMatch(FriendlyRecruitRequestEntry entry, string accountId)
    {
        return string.Equals(entry.ProfileId, accountId, StringComparison.Ordinal) ||
               string.Equals(entry.AccountId, accountId, StringComparison.Ordinal) ||
               string.Equals($"pitfireteam-recruit-{entry.ProfileId}", accountId, StringComparison.Ordinal);
    }

    private bool EnsureRecruitRequestAccountIds(MongoId sessionId, List<FriendlyRecruitRequestEntry> requests)
    {
        var changed = false;
        foreach (var request in requests)
        {
            changed |= EnsureRecruitRequestAccountId(sessionId, requests, request);
        }

        return changed;
    }

    private bool EnsureRecruitRequestAccountId(
        MongoId sessionId,
        List<FriendlyRecruitRequestEntry> pending,
        FriendlyRecruitRequestEntry request)
    {
        if (int.TryParse(request.AccountId, out var existingAid) && existingAid > 0)
        {
            return false;
        }

        var usedPendingAids = pending
            .Where(entry => !ReferenceEquals(entry, request))
            .Select(entry => int.TryParse(entry.AccountId, out var aid) ? aid : 0)
            .Where(aid => aid > 0)
            .ToHashSet();

        int generatedAid;
        do
        {
            generatedAid = teammateService.GetRecruitAccountIdOrUnique(sessionId, request.AccountId);
        }
        while (usedPendingAids.Contains(generatedAid));

        request.AccountId = generatedAid.ToString();
        return true;
    }

    private FriendlySocialFriendProfile CreateRecruitRequestMember(FriendlyRecruitRequestEntry entry)
    {
        return new FriendlySocialFriendProfile
        {
            Id = entry.ProfileId,
            Aid = entry.AccountId,
            Info = new FriendlySocialFriendInfo
            {
                Nickname = entry.Nickname,
                Side = string.Equals(entry.Side, Sides.Bear, StringComparison.OrdinalIgnoreCase) ? Sides.Bear : Sides.Usec,
                Level = entry.Level,
                MemberCategory = MemberCategory.Unheard,
                SelectedMemberCategory = MemberCategory.Unheard,
                Ignored = false,
                Banned = false,
            },
        };
    }

#if DEBUG
    private static bool IsDebugForcedInvite(FriendlyRecruitPickupCandidate candidate) => candidate.DebugForceInvite &&
        (string.Equals(candidate.Side, Sides.Usec, StringComparison.OrdinalIgnoreCase) ||
         string.Equals(candidate.Side, Sides.Bear, StringComparison.OrdinalIgnoreCase));

    // Retain the normal one-invitation-per-raid limit, but do not let a normal
    // random candidate crowd out the explicitly spawned test recruit.
    private static List<FriendlyRecruitRequestEntry> PreferDebugRecruitCandidates(
        List<FriendlyRecruitRequestEntry> candidates, ISet<string> forcedProfileIds)
    {
        var forced = candidates.Where(candidate => forcedProfileIds.Contains(candidate.ProfileId)).ToList();
        return forced.Count > 0 ? forced : candidates;
    }
#endif

    private static int CalculateRecruitChance(int playerLevel, int botLevel)
    {
        var levelDifference = botLevel - playerLevel;
        if (levelDifference >= 10)
        {
            return 0;
        }

        if (levelDifference <= -10)
        {
            return 100;
        }

        return (int)Math.Round((1 - (levelDifference + 10) / 20.0) * 100);
    }
}
