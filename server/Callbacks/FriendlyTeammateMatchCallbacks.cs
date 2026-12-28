using pitTeam.Server.Models;
using pitTeam.Server.Services;
using SPTarkov.DI.Annotations;
using SPTarkov.Server.Core.Helpers.Server;
using SPTarkov.Server.Core.Models.Common;
using SPTarkov.Server.Core.Models.Eft.Common;
using SPTarkov.Server.Core.Models.Eft.Match;
using SPTarkov.Server.Core.Models.Eft.Ws;
using SPTarkov.Server.Core.Services.Commerce;
using SPTarkov.Server.Core.Utils;
using SPTarkov.Server.Core.Helpers.InRaid;

namespace pitTeam.Server.Callbacks;

[Injectable]
public class FriendlyTeammateMatchCallbacks(
    FriendlyTeammateService teammateService,
    FriendlyPostRaidService postRaidService,
    FollowerInsuranceRaidDiagnostics insuranceDiagnostics,
    HttpResponseUtil httpResponseUtil,
    NotificationSendHelper notificationSendHelper,
    MailSendService mailSendService,
    WeatherHelper weatherHelper
)
{
    public ValueTask<string> SendGroupInvite(
        string url,
        MatchGroupInviteSendRequest request,
        MongoId sessionId,
        string? previousOutput)
    {
        long modeGeneration = FriendlyModeRequestGate.Generation;
        if (!teammateService.TryGetRaidGroupCharacter(sessionId, request.To, out var teammate, out var rejectionReason, out var rejectionSender))
        {
            if (teammate != null && !string.IsNullOrWhiteSpace(rejectionReason))
            {
                _ = Task.Run(async () =>
                {
                    await Task.Delay(1000);
                    await FriendlyModeRequestGate.RunIfCurrent(modeGeneration, async () =>
                    {
                        await notificationSendHelper.SendMessageAsync(
                            sessionId,
                            new FriendlyGroupMatchInviteDecline
                            {
                                EventType = NotificationEventType.groupMatchInviteDecline,
                                EventIdentifier = new MongoId(),
                                Aid = teammate.Aid?.ToString(),
                                Nickname = teammate.Info?.Nickname ?? teammate.Aid?.ToString(),
                            }
                        );

                        if (rejectionSender != null)
                            teammateService.SendCompanionInvitationDecline(sessionId, rejectionSender, rejectionReason);
                        else
                            mailSendService.SendSystemMessageToPlayer(sessionId, rejectionReason, null);
                    });
                });

                return InviteResponse(teammate);
            }

            return new ValueTask<string>(previousOutput ?? httpResponseUtil.NullResponse());
        }

        _ = Task.Run(async () =>
        {
            await Task.Delay(1000);
            await FriendlyModeRequestGate.RunIfCurrent(modeGeneration, async () =>
            {
                var acceptedTeammate = teammate!;

                await notificationSendHelper.SendMessageAsync(
                    sessionId,
                    new FriendlyGroupMatchInviteAccept
                    {
                        EventType = NotificationEventType.groupMatchInviteAccept,
                        EventIdentifier = new MongoId(),
                        Id = acceptedTeammate.Id,
                        Aid = acceptedTeammate.Aid?.ToString(),
                        Info = acceptedTeammate.Info,
                        VisualRepresentation = acceptedTeammate.VisualRepresentation,
                        IsReady = true,
                    }
                );
            });
        });

        return InviteResponse(teammate!);
    }

    private ValueTask<string> InviteResponse(GroupCharacter teammate)
    {
        // SPT returns a bare string. EFT expects a pending group player here.
        // The separate accept or decline notification resolves the invitation.
        return new ValueTask<string>(httpResponseUtil.GetBody(new
        {
            requestId = new MongoId().ToString(),
            groupPlayer = teammate with { IsReady = false }
        }));
    }

    public ValueTask<string> GenerateFollowerProfile(
        string url,
        FriendlyTeammateFollowerGenerateRequest request,
        MongoId sessionId)
    {
        var found = string.IsNullOrWhiteSpace(request.QuestCompanionRole)
            ? teammateService.TryGetSpawnProfile(sessionId, request.MemberId, request.Custom?.Health, out var teammate, request.PreparationToken)
            : teammateService.TryGetQuestCompanionProfile(sessionId, request.QuestCompanionRole, request.MemberId,
                request.SelectedMemberCount, request.Custom?.Health, out teammate, request.PreparationToken);
        if (!found)
        {
            return new ValueTask<string>(httpResponseUtil.GetBody(Array.Empty<object>()));
        }

        string profileId = teammate?.Id.ToString() ?? request.MemberId ?? "unknown";
        insuranceDiagnostics.CaptureGeneratedFollower(sessionId, teammate);
        HashSet<string> protectedSpawnIds = teammateService.GetProtectedSpawnItemIdsForExtraction(teammate);
        if (teammateService.ProtectsCompanionSpawnInventory(teammate))
        {
            postRaidService.RegisterCompanionSpawnProtection(sessionId, profileId, protectedSpawnIds);
        }
        else
        {
            postRaidService.RegisterProtectedRaidItemIds(sessionId, protectedSpawnIds, $"server-generated teammate spawn equipment {profileId}");
        }

        return new ValueTask<string>(httpResponseUtil.GetBody(new[] { teammate }));
    }

    public ValueTask<string> GetFollowerDetails(string url, EmptyRequestData request, MongoId sessionId)
    {
        var details = teammateService.ListFollowerDetails(sessionId);
        return new ValueTask<string>(httpResponseUtil.GetBody(details));
    }

    public ValueTask<string> PrepareCompanionRaid(FriendlyCompanionRaidPreparationRequest request, MongoId sessionId)
    {
        if (request.RaidConfiguration is { Location: { Length: > 0 } location } configuration)
            configuration.IsNightRaid = weatherHelper.IsNightTime(configuration.TimeVariant, location);
        return new(httpResponseUtil.GetBody(teammateService.PrepareCompanionRaid(sessionId, request)));
    }

    public ValueTask<string> PersistFollowerProgress(
        string url,
        FriendlyTeammateFollowerProgressBatchRequest request,
        MongoId sessionId)
    {
        teammateService.PersistFollowerProgress(sessionId, request.Entries);
        return new ValueTask<string>(httpResponseUtil.EmptyResponse());
    }
}
