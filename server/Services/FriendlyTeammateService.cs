using pitTeam.Server.Models;
using pitTeam.Server.Constants;
using SPTarkov.Common.Models.Logging;
using SPTarkov.DI.Annotations;
using SPTarkov.Server.Core.Constants;
using SPTarkov.Server.Core.Generators.Bot;
using SPTarkov.Server.Core.Helpers.Items;
using SPTarkov.Server.Core.Helpers.Profile;
using SPTarkov.Server.Core.Helpers.Server;
using SPTarkov.Server.Core.Helpers.Traders;
using SPTarkov.Server.Core.Models.Spt.Config;
using SPTarkov.Server.Core.Models.Eft.Match;
using SPTarkov.Server.Core.Models.Common;
using SPTarkov.Server.Core.Models.Eft.Common;
using SPTarkov.Server.Core.Models.Eft.Common.Tables;
using SPTarkov.Server.Core.Models.Eft.Dialog;
using SPTarkov.Server.Core.Models.Eft.ItemEvent;
using SPTarkov.Server.Core.Models.Eft.Profile;
using SPTarkov.Server.Core.Models.Eft.Repair;
using SPTarkov.Server.Core.Models.Enums;
using SPTarkov.Server.Core.Models.Enums.RaidSettings;
using SPTarkov.Server.Core.Models.Spt.Dialog;
using SPTarkov.Server.Core.Models.Spt.Bots;
using SPTarkov.Server.Core.Models.Spt.Tables;
using SPTarkov.Server.Core.Models.Utils;
using SPTarkov.Server.Core.Servers;
using SPTarkov.Server.Core.Services.Commerce;
using SPTarkov.Server.Core.Services.Profile;
using SPTarkov.Server.Core.Utils;
using SPTarkov.Server.Core.Utils.Cloners;
using CommonCustomization = SPTarkov.Server.Core.Models.Eft.Common.Tables.Customization;
using CommonInfo = SPTarkov.Server.Core.Models.Eft.Common.Tables.Info;
using System;
using System.Text.Json;

namespace pitTeam.Server.Services;

[Injectable]
public partial class FriendlyTeammateService(
    BotGenerator botGenerator,
    GlobalTable globalTable,
    TemplateTable templateTable,
    FriendlyTeammateStorage storage,
    HashUtil hashUtil,
    JsonUtil jsonUtil,
    ItemHelper itemHelper,
    TraderHelper traderHelper,
    RagfairConfig ragfairConfig,
    HideoutTable hideoutTable,
    HealthConfig healthConfig,
    InventoryHelper inventoryHelper,
    MailSendService mailSendService,
    NotifierHelper notifierHelper,
    NotificationSendHelper notificationSendHelper,
    FollowerInsuranceRaidDiagnostics insuranceDiagnostics,
    ProfileHelper profileHelper,
    ProfileActivityService profileActivityService,
    RepairService repairService,
    FriendlyServerSettingsService settingsService,
    FriendlyTeammateInsuranceService teammateInsuranceService,
    FriendlyLanguageService languageService,
    SaveServer saveServer,
    FileUtil fileUtil,
    ICloner cloner,
    ISptLogger<FriendlyTeammateService> logger
)
{
    private const string ProfileRecoveryMessage =
        "The profile of this teammate has been recovered from a bad state. Some items from his inventory may have been deleted in the process.";
    private const string DuplicateProfileRecoveryTitleFallback = "Profile recovered";
    private const string DuplicateProfileRecoveryBodyFallback =
        "Duplicate items were found in both player and teammate profiles. The following teammate profiles have been stripped of the duplicate in order to safely recover them: {0}";
    private const string LockedStashItemBlockedFallback =
        "Teammate loadout save blocked: an item inside a locked stash container was moved or changed. Unlock the container and try again. Locked container: id={0}, tpl={1}. Blocked item: id={2}, tpl={3}.";

    private readonly Dictionary<string, FriendlyTeammateProfileRecoveryNotice> profileRecoveryNotices = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, FriendlyTeammateStartupRecoveryNotice> startupRecoveryNotices = new(StringComparer.OrdinalIgnoreCase);
    private readonly HashSet<string> duplicateRecoveryCheckedSessions = new(StringComparer.OrdinalIgnoreCase);

    private static readonly string[] WeaponSkillNames =
    [
        "Pistol",
        "Revolver",
        "SMG",
        "Assault",
        "Shotgun",
        "Sniper",
        "DMR",
        "LMG",
    ];

    private const string DefaultLoadoutName = "Default";
    private static readonly System.Collections.Concurrent.ConcurrentDictionary<string, object> InsurancePurchaseLocks = new();

    public FriendlyTeammateDefaultEquipmentResponse InsureTeammateEquipment(MongoId sessionId, FriendlyTeammateInsuranceRequest request)
    {
        lock (InsurancePurchaseLocks.GetOrAdd(sessionId.ToString(), _ => new object()))
        {
            var teammate = FindByAccountId(sessionId, request.Aid);
            var player = GetPlayerProfile(sessionId);
            var settings = GetTeammateSettings(sessionId, teammate);
            FriendlyTeammateDefaultEquipmentResponse Snapshot(int paid = 0) => new()
            {
                InsurancePaid = paid,
                InsurancePlayerRoubles = player.Inventory?.Items?.Where(item => item.Template == Money.ROUBLES).ToList(),
                InsurancePlayerSkills = player.Skills,
                InsurancePlayerTraders = player.TradersInfo,
                PlayerStashItems = GetPlayerStashItems(player),
                PlayerInsuredItems = FriendlyTeammateInsuranceService.GetPlayerPolicies(player),
                FollowerInsuredItems = settings.InsuredItems.ToList(),
            };
            if (request.ReadOnly) return Snapshot();

            var paymentProfile = cloner.Clone(player) ?? throw new FriendlyTeammateException("FollowerInsurancePurchaseFailed");
            var purchasedSettings = cloner.Clone(settings) ?? throw new FriendlyTeammateException("FollowerInsurancePurchaseFailed");
            int paid = teammateInsuranceService.Purchase(sessionId, paymentProfile, teammate, purchasedSettings,
                request, CreateEmptyRepairOutput(sessionId, paymentProfile));
            if (paid == 0) return Snapshot();

            var oldInventory = player.Inventory;
            var oldTraders = player.TradersInfo;
            var oldSkills = player.Skills;
            var oldInsurance = player.InsuredItems;
            var oldSettings = settings;
            try
            {
                player.Inventory = paymentProfile.Inventory;
                player.TradersInfo = paymentProfile.TradersInfo;
                player.Skills = paymentProfile.Skills;
                player.InsuredItems = paymentProfile.InsuredItems;
                // Persist payment before granting coverage. A caught failure compensates both stores.
                saveServer.SaveProfileAsync(sessionId).GetAwaiter().GetResult();
                SaveTeammateSettings(sessionId, teammate, purchasedSettings);
                settings = purchasedSettings;
                logger.Info($"[FollowerInsurance:Purchase] teammateAid='{teammate.Aid}' traderId='{request.TraderId}' paidRoubles={paid} requested={request.ItemIds.Count} policies={settings.InsuredItems.Count}");
                return Snapshot(paid);
            }
            catch
            {
                player.Inventory = oldInventory;
                player.TradersInfo = oldTraders;
                player.Skills = oldSkills;
                player.InsuredItems = oldInsurance;
                SaveTeammateSettings(sessionId, teammate, oldSettings);
                saveServer.SaveProfileAsync(sessionId).GetAwaiter().GetResult();
                throw;
            }
        }
    }
    private const string DefaultLoadoutId = "000000000000000000000000";
    private static readonly string[] TacticOptions = ["Rifleman", "Marksman", "SainMan", "SAINShooter"];
    private const int RelativeLevelDelta = 5;
    private const int SecureContainerAmmoStackCount = 10;
    private const string TeammateGenerationLocation = "factory4_day";
    private const double DeathEscapeMinChance = 0.05d;
    private const double DeathEscapeMaxChance = 0.90d;
    private const double DeathEscapeCloseExtractDistance = 150d;
    private const double DeathEscapeFarExtractDistance = 900d;
    private static readonly Random DeathEscapeRandom = new();
    private static readonly object DeathEscapeRandomLock = new();
    private static readonly object RaidResultPersistenceLock = new();
    private static readonly string[] RequiredRaidWeaponSlots =
    [
        nameof(EquipmentSlots.FirstPrimaryWeapon),
        nameof(EquipmentSlots.SecondPrimaryWeapon),
        nameof(EquipmentSlots.Holster),
    ];

    private static readonly HashSet<string> LoadedAmmoSlotIds = new(StringComparer.OrdinalIgnoreCase)
    {
        "cartridges",
    };

    public void InitializeStorageForAllProfiles() => storage.InitializeAllProfiles(saveServer.GetProfiles().Keys);

    public void RecoverDuplicateTeammateItemsForAllProfiles()
    {
        try
        {
            foreach (var profileEntry in saveServer.GetProfiles())
            {
                string? sessionIdValue = profileEntry.Key.ToString();
                if (string.IsNullOrWhiteSpace(sessionIdValue))
                {
                    continue;
                }

                try
                {
                    RecoverDuplicateTeammateItemsForSession(new MongoId(sessionIdValue));
                }
                catch (Exception ex)
                {
                    logger.Warning($"{nameof(FriendlyTeammateService)}: failed duplicate item startup recovery for session '{sessionIdValue}': {ex.Message}");
                }
            }
        }
        catch (Exception ex)
        {
            logger.Warning($"{nameof(FriendlyTeammateService)}: failed duplicate item startup recovery: {ex.Message}");
        }
    }

    public FriendlyTeammateStartupRecoveryNotice GetStartupRecoveryNotice(MongoId sessionId)
    {
        RecoverDuplicateTeammateItemsForSession(sessionId);

        string key = settingsService.LoadSettings().GameplayMode + "/" + sessionId;
        if (!startupRecoveryNotices.TryGetValue(key, out var notice))
        {
            return new FriendlyTeammateStartupRecoveryNotice();
        }

        LocalizeStartupRecoveryNotice(sessionId, notice);
        return notice;
    }

    public void AcknowledgeStartupRecoveryNotice(MongoId sessionId)
    {
        string key = settingsService.LoadSettings().GameplayMode + "/" + sessionId;
        startupRecoveryNotices.Remove(key);
    }

    private static readonly HashSet<string> SurgicalKitTemplateIds =
    [
        FriendlyItemTemplateIds.Medical.Surv12SurgicalKit,
        FriendlyItemTemplateIds.Medical.CmsSurgicalKit,
    ];

    private sealed class AvailableAmmoStack(Item item, int remaining)
    {
        public Item Item { get; } = item;
        public int Remaining { get; set; } = remaining;
    }

    private BotBase GenerateNewTeammate(MongoId sessionId, FriendlyTeammateCreateRequest request)
    {
        var playerPmc = GetPlayerProfile(sessionId);
        var nickname = NormalizeRequiredValue(request.Nickname, "nickname");
        var voice = NormalizeRequiredValue(request.Voice, "voice");
        var head = NormalizeRequiredValue(request.Head, "head");

        EnsureNicknameIsUnique(sessionId, nickname);

        var teammate = GenerateTeammateBot(
            sessionId,
            new BotGenerationDetails
            {
                IsPmc = true,
                Side = playerPmc.Info!.Side!,
                Role = GetPmcRole(playerPmc.Info.Side),
                PlayerLevel = Math.Max(1, playerPmc.Info.Level ?? 1),
                PlayerName = playerPmc.Info.Nickname,
                BotRelativeLevelDeltaMax = RelativeLevelDelta,
                BotRelativeLevelDeltaMin = RelativeLevelDelta,
                BotCountToGenerate = 1,
                BotDifficulty = "hard",
                Location = TeammateGenerationLocation,
                LocationSpecificPmcLevelOverride = new MinMax<int>
                {
                    Min = Math.Max(1, (playerPmc.Info.Level ?? 1) - RelativeLevelDelta),
                    Max = Math.Min(100, (playerPmc.Info.Level ?? 1) + RelativeLevelDelta),
                },
                IsPlayerScav = false,
                AllPmcsHaveSameNameAsPlayer = false,
            }
        );

        teammate.Info!.Nickname = nickname;
        teammate.Info.LowerNickname = nickname.ToLowerInvariant();
        teammate.Customization!.Voice = voice;
        teammate.Customization.Head = head;
        teammate.Aid = GetUniqueAccountId(sessionId);

        NormalizeTeammateProfile(teammate, playerPmc);
        NormalizeTeammateSkillsForCreation(teammate, playerPmc);
        // Temporarily disabled: this floor baseline can over-inflate teammate skills.
        // ApplyPmcFollowerSkillBaseline(teammate);
        PrepareNewTeammateDefaultForCurrentLoadoutMode(teammate);
        return teammate;
    }

    public SearchFriendResponse CreateTeammateFromRecruitCandidate(MongoId sessionId, FriendlyRecruitPickupCandidate candidate,
        IReadOnlyDictionary<string, string>? additionalDocuments = null)
    {
        SanitizeRecruitCandidateEquipment(sessionId, candidate);
        var playerPmc = GetPlayerProfile(sessionId);
        var nickname = EnsureUniqueRecruitNickname(sessionId, NormalizeRequiredValue(candidate.Nickname, "nickname"));
        var voice = NormalizeRequiredValue(candidate.Voice, "voice");
        var head = NormalizeRequiredValue(candidate.Head, "head");
        var targetLevel = Math.Max(1, candidate.Level);
        string? recruitSide = candidate.GetSavedSide(playerPmc.Info?.Side);

        bool usedCapturedProfile = TryDeserializeRecruitProfile(candidate, out var teammate);
        bool welcome = candidate is FriendlyRecruitRequestEntry { IsWelcomeTeammate: true };
        if (welcome && !usedCapturedProfile) throw new InvalidDataException("Welcome teammate profile is missing or invalid.");
        if (!usedCapturedProfile)
        {
            teammate = GenerateTeammateBot(
                sessionId,
                new BotGenerationDetails
                {
                    IsPmc = true,
                    Side = recruitSide!,
                    Role = GetPmcRole(recruitSide),
                    PlayerLevel = targetLevel,
                    PlayerName = playerPmc.Info!.Nickname,
                    BotRelativeLevelDeltaMax = 0,
                    BotRelativeLevelDeltaMin = 0,
                    BotCountToGenerate = 1,
                    BotDifficulty = "hard",
                    Location = TeammateGenerationLocation,
                    LocationSpecificPmcLevelOverride = new MinMax<int>
                    {
                        Min = targetLevel,
                        Max = targetLevel,
                    },
                    IsPlayerScav = false,
                    AllPmcsHaveSameNameAsPlayer = false,
                }
            );
        }

        teammate.Info ??= new CommonInfo();
        teammate.Customization ??= new CommonCustomization();
        teammate.Info.Nickname = nickname;
        teammate.Info.LowerNickname = nickname.ToLowerInvariant();
        teammate.Customization.Voice = voice;
        teammate.Customization.Head = head;
        teammate.Aid = GetRecruitAccountIdOrUnique(sessionId, candidate.AccountId);

        if (usedCapturedProfile)
        {
            NormalizeCapturedRecruitProfile(teammate, playerPmc, candidate);
        }
        else
        {
            NormalizeTeammateProfile(teammate, playerPmc);
            teammate.Info!.Side = recruitSide;
        }

        // Roster ordering uses registration time; a captured bot's original date
        // predates joining this squad. Stamp acceptance here, not in preview normalization.
        teammate.Info.RegistrationDate = GetCurrentUnixTimestampSeconds();
        if (welcome) NormalizeWelcomeProfile(teammate, targetLevel);
        else
        {
            NormalizeTeammateSkillsForCreation(teammate, playerPmc);
            InitializeRecruitRaidStats(teammate, targetLevel, GetRecruitStatsSeed(candidate));
        }
        var recruitSettings = CreateDefaultTeammateSettings(teammate.Customization);
        recruitSettings.Aggression = candidate.GetSavedAggression();
        recruitSettings.RecruitmentGearPrice = candidate is FriendlyRecruitRequestEntry entry
            && entry.RecruitmentGearPrice.HasValue
                ? entry.RecruitmentGearPrice.Value : CalculateRecruitmentGearPrice(teammate);
        PrepareNewTeammateDefaultForCurrentLoadoutMode(teammate);
        SaveTeammateWithDefaultEquipment(sessionId, teammate, IsCurrentLoadoutManagementModeExtreme(),
            recruitSettings, additionalDocuments);

        logger.Info($"Accepted recruit pickup '{nickname}' for session '{sessionId}' with aid '{teammate.Aid}' capturedProfile={usedCapturedProfile}");

        return ToFriendSummary(teammate);
    }

    public bool TryGetRecruitCandidateProfile(MongoId sessionId, FriendlyRecruitPickupCandidate candidate, out GetOtherProfileResponse? profile)
    {
        SanitizeRecruitCandidateEquipment(sessionId, candidate);
        profile = null;
        if (!TryDeserializeRecruitProfile(candidate, out var recruit))
        {
            return false;
        }

        var playerPmc = GetPlayerProfile(sessionId);
        recruit.Info ??= new CommonInfo();
        recruit.Customization ??= new CommonCustomization();

        if (!string.IsNullOrWhiteSpace(candidate.Nickname))
        {
            recruit.Info.Nickname = candidate.Nickname.Trim();
            recruit.Info.LowerNickname = recruit.Info.Nickname.ToLowerInvariant();
        }

        if (!string.IsNullOrWhiteSpace(candidate.Voice))
        {
            recruit.Customization.Voice = candidate.Voice.Trim();
        }

        if (!string.IsNullOrWhiteSpace(candidate.Head))
        {
            recruit.Customization.Head = candidate.Head.Trim();
        }

        if (int.TryParse(candidate.AccountId, out var aid) && aid > 0)
        {
            recruit.Aid = aid;
        }

        NormalizeCapturedRecruitProfile(recruit, playerPmc, candidate);
        if (candidate is FriendlyRecruitRequestEntry { IsWelcomeTeammate: true }) NormalizeWelcomeProfile(recruit, candidate.Level);
        else
        {
            NormalizeTeammateSkillsForCreation(recruit, playerPmc);
            InitializeRecruitRaidStats(recruit, Math.Max(1, candidate.Level), GetRecruitStatsSeed(candidate));
        }
        profile = ToOtherProfileResponse(recruit);

        // Pending recruits are bot profiles, not player hideouts. Let the stock other-profile
        // screen render normally while suppressing the View Hideout action.
        profile.Hideout = null!;
        profile.HideoutAreaStashes = [];
        profile.CustomizationStash = string.Empty;
        return true;
    }

    private bool TryDeserializeRecruitProfile(FriendlyRecruitPickupCandidate candidate, out BotBase teammate)
    {
        teammate = null!;
        if (string.IsNullOrWhiteSpace(candidate.ProfileJson))
        {
            return false;
        }

        try
        {
            var deserialized = jsonUtil.Deserialize<BotBase>(candidate.ProfileJson);
            if (deserialized?.Info == null)
            {
                return false;
            }

            teammate = deserialized;
            return true;
        }
        catch (Exception ex)
        {
            logger.Warning($"Failed to deserialize captured recruit profile '{candidate.ProfileId}'; falling back to generated recruit profile: {ex.Message}");
            teammate = null!;
            return false;
        }
    }

    private void NormalizeCapturedRecruitProfile(BotBase teammate, PmcData playerPmc, FriendlyRecruitPickupCandidate candidate)
    {
        teammate.Info ??= new CommonInfo();
        teammate.Customization ??= new CommonCustomization();
        teammate.Inventory ??= new BotBaseInventory { Items = [] };
        teammate.Inventory.Items ??= [];
        teammate.Stats ??= new Stats();
        teammate.Stats.Eft ??= new EftStats();
        teammate.Stats.Eft.OverallCounters ??= new OverallCounters { Items = [] };
        teammate.Stats.Eft.OverallCounters.Items ??= [];
        teammate.Hideout ??= new Hideout();
        teammate.Inventory.HideoutAreaStashes ??= [];

        if (teammate.Id == null && !string.IsNullOrWhiteSpace(candidate.ProfileId))
        {
            teammate.Id = new MongoId(candidate.ProfileId);
        }

        teammate.Info.Side ??= candidate.GetSavedSide(playerPmc.Info?.Side);
        teammate.Info.LowerNickname = teammate.Info.Nickname?.ToLowerInvariant();
        teammate.Info.MemberCategory = MemberCategory.Unheard;
        teammate.Info.SelectedMemberCategory = MemberCategory.Unheard;
        teammate.Info.BannedState = playerPmc.Info?.BannedState;
        teammate.Info.BannedUntil = playerPmc.Info?.BannedUntil;
    }

    public List<object> ListTeammates(MongoId sessionId)
    {
        return LoadTeammates(sessionId)
            .Select(teammate =>
            {
                AdvanceTeammateRecovery(sessionId, teammate);
                return ToTeammateSummary(teammate, GetTeammateSettings(sessionId, teammate));
            })
            .ToList();
    }

    public List<object> GetTeammateHealthStates(MongoId sessionId) => LoadTeammates(sessionId).Select(teammate =>
    {
        AdvanceTeammateRecovery(sessionId, teammate);
        return (object)new { Aid = teammate.Aid?.ToString(), IsWounded = FriendlyTeammateRegeneration.IsWounded(teammate.Health) };
    }).ToList();

    public HashSet<string> GetProtectedTeammateItemIdsForExtraction(MongoId sessionId)
    {
        string mode = NormalizeLoadoutManagementMode(settingsService.LoadSettings().LoadoutManagementMode);
        if (IsImmersiveLikeLoadoutManagementMode(mode))
        {
            return new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        }

        // The companion preview retains the last raid's item IDs. Only live spawn registration
        // protects that kit, so the preview cannot reclaim a previously extracted drop.
        return BuildProtectedTeammateItemIdsByAid(sessionId, includeCompanions: false).Values
            .SelectMany(ids => ids).ToHashSet(StringComparer.OrdinalIgnoreCase);
    }

    internal bool ProtectsCompanionSpawnInventory(BotBase? profile) =>
        profile != null && CompanionPolicy(profile)?.ProtectSpawnInventory == true;

    public HashSet<string> GetProtectedSpawnItemIdsForExtraction(BotBase? profile)
    {
        if (profile != null && ProtectsCompanionSpawnInventory(profile))
        {
            string? equipment = profile.Inventory?.Equipment?.ToString();
            return (profile.Inventory?.Items ?? []).Where(item => item?.Id != null &&
                    !string.Equals(item.Id.ToString(), equipment, StringComparison.OrdinalIgnoreCase) &&
                    !IsCompanionLootConsumable(item))
                .Select(item => item.Id.ToString()).ToHashSet(StringComparer.OrdinalIgnoreCase);
        }
        string mode = NormalizeLoadoutManagementMode(settingsService.LoadSettings().LoadoutManagementMode);
        if (IsImmersiveLikeLoadoutManagementMode(mode))
        {
            return new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        }

        List<Item>? items = profile?.Inventory?.Items;
        if (items == null || items.Count == 0)
        {
            return new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        }

        string? equipmentRootId = profile?.Inventory?.Equipment?.ToString();
        if (string.IsNullOrWhiteSpace(equipmentRootId))
        {
            return new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        }

        HashSet<string> protectedIds = new(StringComparer.OrdinalIgnoreCase);
        foreach (Item rootItem in items.Where(item =>
                     item?.Id != null &&
                     string.Equals(item.ParentId, equipmentRootId, StringComparison.OrdinalIgnoreCase) &&
                     !IsIgnoredSpawnProtectionSlot(item.SlotId)))
        {
            protectedIds.UnionWith(GetItemTreeIds(items, rootItem.Id.ToString()));
        }

        return protectedIds;
    }

    private Dictionary<string, HashSet<string>> BuildProtectedTeammateItemIdsByAid(MongoId sessionId, bool includeCompanions = true)
    {
        var itemIdsByAid = new Dictionary<string, HashSet<string>>(StringComparer.OrdinalIgnoreCase);
        foreach (BotBase teammate in LoadTeammates(sessionId))
        {
            string aid = teammate.Aid?.ToString() ?? string.Empty;
            if (string.IsNullOrWhiteSpace(aid))
            {
                continue;
            }

            bool companion = ProtectsCompanionSpawnInventory(teammate);
            if (companion && !includeCompanions) continue;
            HashSet<string> itemIds = companion
                ? GetProtectedSpawnItemIdsForExtraction(teammate) : GetProtectedTeammateItemIds(teammate);
            if (itemIds.Count > 0)
            {
                itemIdsByAid[aid] = itemIds;
            }
        }

        return itemIdsByAid;
    }

    private bool IsCompanionLootConsumable(Item item) => item?.Template != null &&
        (itemHelper.IsOfBaseclass(item.Template, BaseClasses.AMMO) ||
         itemHelper.IsOfBaseclass(item.Template, BaseClasses.MEDS) ||
         itemHelper.IsOfBaseclass(item.Template, BaseClasses.FOOD_DRINK) ||
         itemHelper.IsOfBaseclass(item.Template, BaseClasses.THROW_WEAP));

    private static HashSet<string> GetProtectedTeammateItemIds(BotBase? teammate)
    {
        HashSet<string> itemIds = new(StringComparer.OrdinalIgnoreCase);
        List<Item>? items = teammate?.Inventory?.Items;
        if (items == null || items.Count == 0)
        {
            return itemIds;
        }

        string? equipmentRootId = teammate?.Inventory?.Equipment?.ToString();
        foreach (Item item in items)
        {
            if (item?.Id == null ||
                string.Equals(item.Id.ToString(), equipmentRootId, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            itemIds.Add(item.Id.ToString());
        }

        return itemIds;
    }

    private static HashSet<string> GetOtherProtectedTeammateItemIds(
        Dictionary<string, HashSet<string>> protectedItemIdsByAid,
        string? currentAid)
    {
        HashSet<string> itemIds = new(StringComparer.OrdinalIgnoreCase);
        if (protectedItemIdsByAid == null || protectedItemIdsByAid.Count == 0)
        {
            return itemIds;
        }

        foreach (KeyValuePair<string, HashSet<string>> pair in protectedItemIdsByAid)
        {
            if (!string.IsNullOrWhiteSpace(currentAid) &&
                string.Equals(pair.Key, currentAid, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            itemIds.UnionWith(pair.Value);
        }

        return itemIds;
    }

    private static bool IsIgnoredSpawnProtectionSlot(string? slotId)
    {
        return !string.IsNullOrWhiteSpace(slotId)
            && (slotId.Contains("Dogtag", StringComparison.OrdinalIgnoreCase)
                || slotId.Contains("SpecialSlot", StringComparison.OrdinalIgnoreCase)
                || slotId.Contains("ArmBand", StringComparison.OrdinalIgnoreCase)
                || slotId.Contains("Armband", StringComparison.OrdinalIgnoreCase)
                || string.Equals(slotId, nameof(EquipmentSlots.Scabbard), StringComparison.OrdinalIgnoreCase));
    }

    public void LogLoadoutManagementModeChange(MongoId sessionId, string previousMode, string nextMode)
    {
        logger.Info($"Loadout management mode changed for session '{sessionId}' from '{previousMode}' to '{nextMode}'.");
    }

    public void ApplyLoadoutManagementModeChange(MongoId sessionId, string? previousMode = null, string? nextMode = null)
    {
        var teammates = LoadTeammates(sessionId);
        string normalizedPreviousMode = NormalizeLoadoutManagementMode(previousMode);
        string normalizedNextMode = NormalizeLoadoutManagementMode(nextMode);
        bool crossedRealisticBoundary = IsExtremeLoadoutManagementMode(normalizedPreviousMode)
            != IsExtremeLoadoutManagementMode(normalizedNextMode);

        foreach (var teammate in teammates)
        {
            try
            {
                bool teammateChanged = false;

                if (crossedRealisticBoundary && RemoveSecureContainerTree(teammate))
                {
                    SaveDefaultEquipmentSnapshot(sessionId, teammate, overwrite: true, includeSecureContainer: true);
                    teammateChanged = true;
                    logger.Info($"Removed secure container from teammate '{teammate.Aid}' default loadout after Realistic boundary switch.");
                }

                if (teammateChanged)
                {
                    SaveTeammate(sessionId, teammate);
                }
                // Also persists mode clears and secure-container policy pruning.
                GetTeammateSettings(sessionId, teammate);
            }
            catch (Exception ex)
            {
                logger.Warning($"Failed to apply loadout management mode change for teammate '{teammate.Aid}': {ex.Message}");
            }
        }
    }

    public List<string> GetAutoJoinTeammateAccountIds(MongoId sessionId)
    {
        var accountIds = new List<string>();
        foreach (var teammate in LoadTeammates(sessionId))
        {
            if (!IsCompanionRaidReady(teammate) || CompanionRaidRestriction(sessionId, teammate) != null) continue;
            if (!GetTeammateSettings(sessionId, teammate).AutoJoinEnabled)
            {
                continue;
            }

            AdvanceTeammateRecovery(sessionId, teammate);
            if (FriendlyTeammateRegeneration.IsWounded(teammate.Health)) continue;

            var preparedTeammate = PrepareTeammateForFetch(teammate);
            if (!HasRaidEquipmentOrGenerator(preparedTeammate))
            {
                logger.Info($"Skipped auto-join for teammate '{GetTeammateDisplayName(preparedTeammate)}' because their Default loadout has no primary or pistol weapon.");
                continue;
            }

            var aid = teammate.Aid?.ToString();
            if (!string.IsNullOrWhiteSpace(aid))
            {
                accountIds.Add(aid);
            }
        }

        return accountIds;
    }

    private void PrepareNewTeammateDefaultForCurrentLoadoutMode(BotBase teammate)
    {
        string mode = NormalizeLoadoutManagementMode(settingsService.LoadSettings().LoadoutManagementMode);
        if (!IsExtremeLoadoutManagementMode(mode))
        {
            return;
        }

        // Realistic starts without a secure container; players may supply their own.
        RemoveSecureContainerTree(teammate);
    }

    private static bool RemoveSecureContainerTree(BotBase teammate)
    {
        return RemoveSecureContainerTree(teammate?.Inventory?.Items);
    }

    private static bool RemoveSecureContainerTree(List<Item>? inventoryItems)
    {
        if (inventoryItems == null || inventoryItems.Count == 0)
        {
            return false;
        }

        Item? secureContainer = inventoryItems.FirstOrDefault(item =>
            string.Equals(item?.SlotId, nameof(EquipmentSlots.SecuredContainer), StringComparison.OrdinalIgnoreCase));
        if (secureContainer?.Id == null)
        {
            return false;
        }

        var removeIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { secureContainer.Id.ToString() };
        bool foundChild = true;
        while (foundChild)
        {
            foundChild = false;
            foreach (var item in inventoryItems)
            {
                if (item?.Id == null || string.IsNullOrWhiteSpace(item.ParentId) || !removeIds.Contains(item.ParentId))
                {
                    continue;
                }

                if (removeIds.Add(item.Id.ToString()))
                {
                    foundChild = true;
                }
            }
        }

        return inventoryItems.RemoveAll(item => item?.Id != null && removeIds.Contains(item.Id.ToString())) > 0;
    }

    private BotBase GenerateTeammateBot(MongoId sessionId, BotGenerationDetails details, GetRaidConfigurationRequestData? configuration = null)
    {
        var raidData = profileActivityService.GetProfileActivityRaidData(sessionId);
        var previousRaidConfiguration = raidData.RaidConfiguration;
        var createdTemporaryRaidConfiguration = previousRaidConfiguration == null;

        if (createdTemporaryRaidConfiguration || configuration != null)
        {
            raidData.RaidConfiguration = configuration ?? CreateMenuTeammateGenerationRaidConfiguration();
        }

        try
        {
            return botGenerator.PrepareAndGenerateBot(sessionId, details);
        }
        finally
        {
            if (createdTemporaryRaidConfiguration || configuration != null)
            {
                raidData.RaidConfiguration = previousRaidConfiguration;
            }
        }
    }

    private static GetRaidConfigurationRequestData CreateMenuTeammateGenerationRaidConfiguration()
    {
        return new GetRaidConfigurationRequestData
        {
            Location = TeammateGenerationLocation,
            TimeVariant = DateTimeEnum.CURR,
            IsNightRaid = false,
            RaidMode = RaidMode.Local,
            Side = SideType.Pmc,
            PlayersSpawnPlace = PlayersSpawnPlace.SamePlace,
            TransitionType = TransitionType.NONE,
            WavesSettings = new WavesSettings
            {
                BotAmount = BotAmount.AsOnline,
                BotDifficulty = BotDifficulty.Hard,
                IsBosses = true,
                IsTaggedAndCursed = false,
            },
            BotSettings = new BotSettings
            {
                BotAmount = BotAmount.AsOnline,
                IsScavWars = false,
            },
            TimeAndWeatherSettings = new TimeAndWeatherSettings
            {
                IsRandomTime = false,
                IsRandomWeather = false,
            },
            IsLocationTransition = false,
            CanShowGroupPreview = false,
            OnlinePveRaidStates = [],
        };
    }

    public List<FriendlyTeammateFollowerDetailsResponse> ListFollowerDetails(MongoId sessionId)
    {
        return LoadTeammates(sessionId)
            .Select(teammate =>
            {
                var settings = GetTeammateSettings(sessionId, teammate);
                return new FriendlyTeammateFollowerDetailsResponse
                {
                    Aid = teammate.Aid?.ToString() ?? string.Empty,
                    Role = teammate.Info?.Settings?.Role ?? string.Empty,
                    Tactic = NormalizeCombatTactic(settings.CombatTactic),
                    Aggression = NormalizeAggression(settings.Aggression),
                    SelfDetermination = pitTeam.Shared.SelfDeterminationPolicy.Normalize(settings.SelfDetermination),
                    Proficiency = NormalizeProficiency(settings.Proficiency),
                    Equipment = DefaultLoadoutName,
                    Voice = teammate.Customization?.Voice?.ToString() ?? string.Empty,
                    Head = teammate.Customization?.Head?.ToString() ?? string.Empty,
                };
            })
            .ToList();
    }

    public List<UserDialogInfo> ListTeammateDialogs(MongoId sessionId)
    {
        return LoadTeammates(sessionId).Select(ToFriendDialog).ToList();
    }

    public GetOtherProfileResponse GetTeammateProfile(MongoId sessionId, GetOtherProfileRequest request)
    {
        var teammate = FindByAccountId(sessionId, request.AccountId);
        return ToOtherProfileResponse(PrepareTeammateForFetch(teammate));
    }

    public FriendlyTeammateProfileOptionsResponse GetProfileOptions(MongoId sessionId, FriendlyTeammateProfileOptionsRequest request)
    {
        var teammate = FindByAccountId(sessionId, request.Aid);
        var settings = GetTeammateSettings(sessionId, teammate);
        if (EnsureOwnedClothing(settings, teammate.Customization))
        {
            SaveTeammateSettings(sessionId, teammate, settings);
        }

        var response = new FriendlyTeammateProfileOptionsResponse
        {
            ProficiencyOnly = CompanionPolicy(teammate)?.ProficiencyOnly == true,
            LockCombatSettings = AreCompanionCombatSettingsLocked(teammate),
            HideRaidStats = CompanionPolicy(teammate)?.HideRaidStats == true,
            VisibleSkills = CompanionPolicy(teammate)?.GetVisibleSkills?.Invoke().ToList() ?? [],
            InsuredItems = settings.InsuredItems.ToList(),
            PlayerInsuredItems = FriendlyTeammateInsuranceService.GetPlayerPolicies(GetPlayerProfile(sessionId)),
            CurrentLoadoutId = DefaultLoadoutId,
            CurrentTactic = NormalizeCombatTactic(settings.CombatTactic),
            Aggression = NormalizeAggression(settings.Aggression),
            SelfDetermination = pitTeam.Shared.SelfDeterminationPolicy.Normalize(settings.SelfDetermination),
            Proficiency = NormalizeProficiency(settings.Proficiency),
            OwnedBodyCustomizationIds = settings.OwnedBodyCustomizationIds.ToList(),
            OwnedFeetCustomizationIds = settings.OwnedFeetCustomizationIds.ToList(),
            RecoveryNotice = ConsumeProfileRecoveryNotice(sessionId, teammate),
            Loadouts =
            [
                new FriendlyTeammateLoadoutOption
                {
                    Id = DefaultLoadoutId,
                    Name = DefaultLoadoutName,
                },
            ],
            Tactics = TacticOptions
                .Select(tactic => new FriendlyTeammateTacticOption
                {
                    Id = tactic,
                    Name = tactic,
                })
                .ToList(),
        };

        return response;
    }

    public void SetTeammateSuit(MongoId sessionId, FriendlyTeammateSuitRequest request)
    {
        var teammate = FindByAccountId(sessionId, request.Aid);
        RequireCompanionCustomizationAllowed(teammate);
        if (request.Suit == null || request.Suit.Length < 2)
        {
            throw new FriendlyTeammateException("Missing teammate suit values");
        }

        teammate.Customization ??= new CommonCustomization();
        var settings = GetTeammateSettings(sessionId, teammate);
        EnsureOwnedClothing(settings, teammate.Customization);
        teammate.Customization.Body = NormalizeRequiredValue(request.Suit[0], "body");
        teammate.Customization.Feet = NormalizeRequiredValue(request.Suit[1], "feet");
        EnsureOwnedClothing(settings, teammate.Customization);

        SaveTeammateSettings(sessionId, teammate, settings);
        SaveTeammate(sessionId, teammate);
    }

    public void RenameTeammate(MongoId sessionId, FriendlyTeammateRenameRequest request)
    {
        var teammate = FindByAccountId(sessionId, request.Aid);
        RequireCompanionCustomizationAllowed(teammate);
        var nickname = NormalizeRequiredValue(request.Nickname, "nickname");

        EnsureNicknameIsUnique(sessionId, nickname, teammate.Aid);

        teammate.Info ??= new CommonInfo();
        teammate.Info.Nickname = nickname;
        teammate.Info.LowerNickname = nickname.ToLowerInvariant();

        SaveTeammate(sessionId, teammate);
    }

    public void SetTeammateVoice(MongoId sessionId, FriendlyTeammateVoiceRequest request)
    {
        var teammate = FindByAccountId(sessionId, request.Aid);
        RequireCompanionCustomizationAllowed(teammate);
        string voice = NormalizeRequiredValue(request.Voice, "voice");
        // EFT stores the voice customization ID, not the spoken voice/prefab name.
        var template = templateTable.Customization.Values.FirstOrDefault(item => item.Id.ToString() == voice);
        if (!FriendlyTeammateIdentityPolicy.IsVoice(template))
        {
            throw new FriendlyTeammateException("VoiceChangeFailed");
        }

        teammate.Customization ??= new CommonCustomization();
        teammate.Customization.Voice = template.Id;
        SaveTeammate(sessionId, teammate);
    }

    // Compatibility endpoint for older clients. Presets must go through kit purchase.
    public void SetTeammateLoadout(MongoId sessionId, FriendlyTeammateLoadoutRequest request)
    {
        if (!string.Equals(request.LoadoutId, DefaultLoadoutId, StringComparison.OrdinalIgnoreCase))
        {
            throw new FriendlyTeammateException(GetLanguageValue(
                languageService.GetStringMap(sessionId, "socialUi"),
                "LoadoutRequiresRealTransfer",
                "LoadoutRequiresRealTransfer"));
        }

        FindByAccountId(sessionId, request.Aid);
    }

    public FriendlyTeammateDefaultEquipmentResponse SaveTeammateDefaultEquipment(MongoId sessionId, FriendlyTeammateDefaultEquipmentRequest request)
    {
        RequireCompanionCustomizationAllowed(FindByAccountId(sessionId, request.Aid));
        if (!request.RealItemCommit)
        {
            throw new FriendlyTeammateException(GetLanguageValue(
                languageService.GetStringMap(sessionId, "socialUi"),
                "LoadoutRequiresRealTransfer",
                "LoadoutRequiresRealTransfer"));
        }

        var teammate = FindByAccountId(sessionId, request.Aid);
        var items = request.Items?.Where(item => item != null).ToList();
        if (items == null || items.Count == 0)
        {
            throw new FriendlyTeammateException("Missing teammate default equipment items");
        }

        string mode = NormalizeLoadoutManagementMode(settingsService.LoadSettings().LoadoutManagementMode);
        return SaveTeammateDefaultEquipmentWithRealItemCommit(sessionId, teammate, request, items, mode);
    }

    public FriendlyTeammateBuyKitResponse BuyTeammateKit(MongoId sessionId, FriendlyTeammateBuyKitRequest request)
    {
        var teammate = FindByAccountId(sessionId, request.Aid);
        RequireCompanionCustomizationAllowed(teammate);
        string mode = NormalizeLoadoutManagementMode(settingsService.LoadSettings().LoadoutManagementMode);
        var buildItems = request.Items?.Where(item => item != null).ToList();
        if (buildItems == null || buildItems.Count == 0)
        {
            throw new FriendlyTeammateException("Missing teammate kit equipment items");
        }

        int price = Math.Max(0, request.Price);
        var playerPmc = GetPlayerProfile(sessionId);
        playerPmc.Inventory ??= new BotBaseInventory { Items = [] };
        playerPmc.Inventory.Items ??= [];
        teammate.Inventory ??= new BotBaseInventory { Items = [] };
        teammate.Inventory.Items ??= [];

        var originalPlayerItems = cloner.Clone(playerPmc.Inventory.Items) ?? playerPmc.Inventory.Items.ToList();
        var originalTeammateItems = cloner.Clone(teammate.Inventory.Items) ?? teammate.Inventory.Items.ToList();
        var originalTeammateEquipment = teammate.Inventory.Equipment;
        var fullProfile = profileHelper.GetFullProfile(sessionId);
        var originalDialogueRecords = cloner.Clone(fullProfile.DialogueRecords);

        try
        {
            if (request.UseItemsInStash)
            {
                ConsumeStashItemsForKit(sessionId, playerPmc, request.UsedItems);
            }

            DeductRoublesFromPlayerStash(playerPmc, price);

            var clonedBuild = cloner.Clone(buildItems) ?? buildItems;
            var normalizedBuild = itemHelper.ReplaceIDs(clonedBuild, playerPmc).ToList();
            MongoId rootId = normalizedBuild.First().Id;

            List<Item> previousKitDeliveryItems = BuildCurrentTeammateKitDeliveryItems(teammate, IsExtremeLoadoutManagementMode(mode),
                GetAutomaticallySuppliedEquipmentIds(sessionId, teammate));
            teammate.Inventory.Items = MergeEquipmentWithPreservedSpecialItems(
                teammate.Inventory.Items,
                normalizedBuild,
                useReplacementSecureContainer: IsExtremeLoadoutManagementMode(mode));
            teammate.Inventory.Equipment = rootId;

            var settings = GetTeammateSettings(sessionId, teammate);
            settings.SelectedLoadoutId = DefaultLoadoutId;

            SendPreviousTeammateKitDelivery(sessionId, teammate, previousKitDeliveryItems);
            SaveTeammateWithDefaultEquipment(sessionId, teammate, IsExtremeLoadoutManagementMode(mode), settings);
            saveServer.SaveProfileAsync(sessionId).GetAwaiter().GetResult();

            logger.Info($"Bought teammate kit for '{teammate.Aid}' with price={price}, useItemsInStash={request.UseItemsInStash}; previous active kit sent by delivery when present.");

            return new FriendlyTeammateBuyKitResponse
            {
                PlayerStashItems = GetPlayerStashItems(playerPmc),
            };
        }
        catch
        {
            playerPmc.Inventory.Items = originalPlayerItems;
            teammate.Inventory.Items = originalTeammateItems;
            teammate.Inventory.Equipment = originalTeammateEquipment;
            fullProfile.DialogueRecords = originalDialogueRecords;
            throw;
        }
    }

    public FriendlyTeammateRepairEquipmentResponse RepairTeammateDefaultEquipment(MongoId sessionId, FriendlyTeammateRepairEquipmentRequest request)
    {
        var teammate = FindByAccountId(sessionId, request.Aid);
        RequireCompanionCustomizationAllowed(teammate);
        string targetItemId = NormalizeRequiredValue(request.Target, "target");
        var repairKits = request.RepairKitsInfo?.Where(kit => kit != null).ToList();
        bool repairWithKit = repairKits is { Count: > 0 };
        bool repairWithTrader = !string.IsNullOrWhiteSpace(request.TraderId) && request.RepairCount.GetValueOrDefault(0) > 0;
        if (!repairWithKit && !repairWithTrader)
        {
            throw new FriendlyTeammateException("Missing repair information for teammate repair");
        }

        teammate.Inventory ??= new BotBaseInventory { Items = [] };
        teammate.Inventory.Items ??= [];
        Item teammateItem = teammate.Inventory.Items
            .FirstOrDefault(item => string.Equals(item.Id.ToString(), targetItemId, StringComparison.OrdinalIgnoreCase))
            ?? throw new FriendlyTeammateException("Unable to find teammate equipment item to repair");

        var playerPmc = GetPlayerProfile(sessionId);
        playerPmc.Inventory ??= new BotBaseInventory { Items = [] };
        playerPmc.Inventory.Items ??= [];

        if (repairWithKit)
        {
            foreach (var repairKit in repairKits!)
            {
                if (repairKit.Count.GetValueOrDefault(0) <= 0)
                {
                    throw new FriendlyTeammateException("Invalid repair kit amount for teammate repair");
                }

                if (!playerPmc.Inventory.Items.Any(item => item.Id == repairKit.Id))
                {
                    throw new FriendlyTeammateException($"Player repair kit '{repairKit.Id}' was unavailable for teammate repair");
                }
            }
        }

        // Build a temporary PMC-shaped profile by cloning the real player, then inserting the teammate
        // equipment tree. SPT's stock RepairService can then read normal player skills/bonuses and real
        // repair kits while treating the teammate item as if it belonged to the player for this operation.
        var fakeRepairProfile = cloner.Clone(playerPmc) ?? throw new FriendlyTeammateException("Unable to clone player profile for teammate repair");
        fakeRepairProfile.Inventory ??= new BotBaseInventory { Items = [] };
        fakeRepairProfile.Inventory.Items ??= [];

        var teammateRepairItems = cloner.Clone(teammate.Inventory.Items) ?? teammate.Inventory.Items.ToList();
        var fakeExistingIds = fakeRepairProfile.Inventory.Items
            .Select(item => item.Id.ToString())
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
        foreach (var item in teammateRepairItems)
        {
            if (item?.Id == null || fakeExistingIds.Contains(item.Id.ToString()))
            {
                continue;
            }

            fakeRepairProfile.Inventory.Items.Add(item);
        }

        var originalPlayerItems = cloner.Clone(playerPmc.Inventory.Items) ?? playerPmc.Inventory.Items.ToList();
        var originalTeammateItems = cloner.Clone(teammate.Inventory.Items) ?? teammate.Inventory.Items.ToList();
        var originalTeammateEquipment = teammate.Inventory.Equipment;

        try
        {
            var output = CreateEmptyRepairOutput(sessionId, playerPmc);
            RepairDetails repairDetails;
            if (repairWithKit)
            {
                repairDetails = repairService.RepairItemByKit(
                    sessionId,
                    fakeRepairProfile,
                    repairKits!,
                    new MongoId(targetItemId),
                    output);
                repairService.AddBuffToItem(repairDetails, fakeRepairProfile);
                repairService.AddRepairSkillPoints(sessionId, repairDetails, fakeRepairProfile);
            }
            else
            {
                var traderId = new MongoId(NormalizeRequiredValue(request.TraderId, "traderId"));
                var repairItem = new RepairItem
                {
                    Id = new MongoId(targetItemId),
                    Count = request.RepairCount,
                };
                repairDetails = repairService.RepairItemByTrader(sessionId, fakeRepairProfile, repairItem, traderId);
                repairService.PayForRepair(sessionId, playerPmc, targetItemId, repairDetails.RepairCost.GetValueOrDefault(0), traderId, output);
                if (output.Warnings is { Count: > 0 })
                {
                    throw new FriendlyTeammateException("Unable to pay for teammate trader repair");
                }

                repairService.AddRepairSkillPoints(sessionId, repairDetails, fakeRepairProfile);
            }

            Item repairedFakeItem = fakeRepairProfile.Inventory.Items
                .FirstOrDefault(item => string.Equals(item.Id.ToString(), targetItemId, StringComparison.OrdinalIgnoreCase))
                ?? throw new FriendlyTeammateException("Stock repair did not return the repaired teammate item");
            var repairedRepairable = repairedFakeItem.Upd?.Repairable
                ?? throw new FriendlyTeammateException("Stock repair did not produce teammate repair durability data");
            var repairedBuff = repairedFakeItem.Upd?.Buff;

            if (repairWithKit)
            {
                foreach (var repairKit in repairKits!)
                {
                    Item? fakeRepairKit = fakeRepairProfile.Inventory.Items.FirstOrDefault(item => item.Id == repairKit.Id);
                    Item? playerRepairKit = playerPmc.Inventory.Items.FirstOrDefault(item => item.Id == repairKit.Id);
                    if (fakeRepairKit == null)
                    {
                        RemoveItemTreesById(playerPmc.Inventory.Items, [repairKit.Id.ToString()]);
                        continue;
                    }

                    if (playerRepairKit == null)
                    {
                        throw new FriendlyTeammateException($"Player repair kit '{repairKit.Id}' disappeared during teammate repair");
                    }

                    playerRepairKit.Upd ??= new Upd();
                    playerRepairKit.Upd.RepairKit = cloner.Clone(fakeRepairKit.Upd?.RepairKit);
                    playerRepairKit.Upd.StackObjectsCount = fakeRepairKit.Upd?.StackObjectsCount ?? playerRepairKit.Upd.StackObjectsCount;
                }
            }

            playerPmc.Skills = cloner.Clone(fakeRepairProfile.Skills) ?? playerPmc.Skills;
            playerPmc.Bonuses = cloner.Clone(fakeRepairProfile.Bonuses) ?? playerPmc.Bonuses;

            teammateItem.Upd ??= new Upd();
            var savedRepairable = cloner.Clone(repairedRepairable) ?? repairedRepairable;
            teammateItem.Upd.Repairable = savedRepairable;
            teammateItem.Upd.Buff = cloner.Clone(repairedBuff);

            string mode = NormalizeLoadoutManagementMode(settingsService.LoadSettings().LoadoutManagementMode);
            SaveTeammateWithDefaultEquipment(sessionId, teammate, IsExtremeLoadoutManagementMode(mode));
            saveServer.SaveProfileAsync(sessionId).GetAwaiter().GetResult();

            logger.Info($"Repaired teammate '{teammate.Aid}' default equipment item '{targetItemId}' through stock {(repairWithKit ? "kit" : "trader")} repair service.");

            var playerStashDelta = BuildPlayerStashDelta(playerPmc, originalPlayerItems);
            return new FriendlyTeammateRepairEquipmentResponse
            {
                ItemId = targetItemId,
                Durability = savedRepairable.Durability,
                MaxDurability = savedRepairable.MaxDurability,
                PlayerStashItems = GetPlayerStashItems(playerPmc),
                PlayerNewStashItems = playerStashDelta.NewItems,
                PlayerChangedStashItems = playerStashDelta.ChangedItems,
                PlayerDeletedStashItemIds = playerStashDelta.DeletedItemIds,
            };
        }
        catch
        {
            playerPmc.Inventory.Items = originalPlayerItems;
            teammate.Inventory.Items = originalTeammateItems;
            teammate.Inventory.Equipment = originalTeammateEquipment;
            throw;
        }
    }

    private FriendlyTeammateDefaultEquipmentResponse SaveTeammateDefaultEquipmentWithRealItemCommit(
        MongoId sessionId,
        BotBase teammate,
        FriendlyTeammateDefaultEquipmentRequest request,
        List<Item> replacementEquipmentItems,
        string mode)
    {
        var replacementStashItems = request.PlayerStashItems?.Where(item => item != null).ToList();
        if (replacementStashItems == null || replacementStashItems.Count == 0)
        {
            throw new FriendlyTeammateException("Missing player stash items for real teammate equipment save");
        }

        var playerPmc = GetPlayerProfile(sessionId);
        playerPmc.Inventory ??= new BotBaseInventory { Items = [] };
        playerPmc.Inventory.Items ??= [];
        teammate.Inventory ??= new BotBaseInventory { Items = [] };
        teammate.Inventory.Items ??= [];

        string playerStashRootId = GetPlayerStashRootId(playerPmc);
        string equipmentRoot = teammate.Inventory.Equipment?.ToString() ?? string.Empty;
        if (!LoadoutTransferGuard.IsRooted(replacementStashItems, playerStashRootId)
            || !LoadoutTransferGuard.IsRooted(replacementEquipmentItems, equipmentRoot))
            throw InvalidLoadoutTransfer(sessionId, "missing, stale or disconnected stash/equipment tree");

        // Only two inventories may contribute real item ids: the player's current stash and the teammate's
        // current saved inventory. Anything else would mean the client submitted equipped/player-external gear.
        var currentPlayerStashIds = GetItemTreeIds(playerPmc.Inventory.Items, playerStashRootId);
        var currentTeammateItemIds = GetItemTreeIds(teammate.Inventory.Items, equipmentRoot);
        var allowedMovedItemIds = new HashSet<string>(currentPlayerStashIds, StringComparer.OrdinalIgnoreCase);
        allowedMovedItemIds.UnionWith(currentTeammateItemIds);
        Dictionary<string, string> remappedTeammateItemIds = RemapReplacementEquipmentPlayerEquippedIdCollisions(
            playerPmc,
            replacementEquipmentItems,
            currentPlayerStashIds,
            currentTeammateItemIds);
        allowedMovedItemIds.UnionWith(remappedTeammateItemIds.Values);

        // Validate the staged final state before mutating either profile. This prevents partial transfer
        // corruption and lets the catch block restore both inventories if persistence fails later.
        ValidateRealCommitItemSet(
            replacementEquipmentItems,
            allowedMovedItemIds,
            "teammate equipment",
            allowGeneratedSlotDescendants: true);
        ValidateRealCommitItemSet(
            replacementStashItems,
            allowedMovedItemIds,
            "player stash",
            allowGeneratedSlotDescendants: true);
        ValidateNoRealCommitOverlap(replacementEquipmentItems, replacementStashItems, playerStashRootId);
        ValidateNoEquippedPlayerItemCommit(playerPmc, replacementEquipmentItems.Concat(replacementStashItems), currentPlayerStashIds);
        string lockedStashItemMessageTemplate = GetLanguageValue(
            languageService.GetStringMap(sessionId, "socialUi"),
            "LockedStashItemBlocked",
            LockedStashItemBlockedFallback);
        ValidateLockedPlayerStashItemsUnchanged(
            playerPmc.Inventory.Items,
            replacementEquipmentItems,
            replacementStashItems,
            playerStashRootId,
            lockedStashItemMessageTemplate);

        var mergedEquipment = MergeEquipmentWithPreservedSpecialItems(
            teammate.Inventory.Items, replacementEquipmentItems, IsExtremeLoadoutManagementMode(mode));
        var originalItems = playerPmc.Inventory.Items.Where(item => currentPlayerStashIds.Contains(item.Id.ToString()))
            .Concat(teammate.Inventory.Items.Where(item => currentTeammateItemIds.Contains(item.Id.ToString())));
        var problem = LoadoutTransferGuard.Check(originalItems, replacementStashItems, mergedEquipment,
            playerStashRootId, equipmentRoot, remappedTeammateItemIds, GetLoadoutStackLimit);
        if (problem != null) throw InvalidLoadoutTransfer(sessionId, problem);

        var originalPlayerItems = cloner.Clone(playerPmc.Inventory.Items) ?? playerPmc.Inventory.Items.ToList();
        var originalTeammateItems = cloner.Clone(teammate.Inventory.Items) ?? teammate.Inventory.Items.ToList();
        var originalTeammateEquipment = teammate.Inventory.Equipment;
        var originalPlayerInsurance = playerPmc.InsuredItems;
        var settings = GetTeammateSettings(sessionId, teammate);
        var originalSettings = cloner.Clone(settings) ?? throw new InvalidOperationException("Unable to snapshot teammate settings");
        bool teammateSaved = false;

        try
        {
            // Replace only the stash tree. Player equipment, quest inventory, sorting table, and other
            // profile-owned item roots are left untouched by real teammate loadout commits.
            playerPmc.Inventory.Items = playerPmc.Inventory.Items
                .Where(item => !currentPlayerStashIds.Contains(item.Id.ToString()))
                .ToList();
            playerPmc.Inventory.Items.AddRange(cloner.Clone(replacementStashItems) ?? replacementStashItems);

            // The teammate stores the committed equipment as its new Default snapshot. Spawn preparation may
            // still inject mode-specific protected items such as a fallback knife on the temporary spawn clone.
            teammate.Inventory.Items = mergedEquipment;
            teammate.Inventory.Equipment = teammate.Inventory.Items.First().Id;

            settings.SelectedLoadoutId = DefaultLoadoutId;
            settings.AutomaticallySuppliedEquipmentIds = (settings.AutomaticallySuppliedEquipmentIds ?? [])
                .Select(id => remappedTeammateItemIds.GetValueOrDefault(id, id)).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
            teammateInsuranceService.ReconcileEquipmentCommit(playerPmc, teammate, settings,
                originalPlayerItems.Select(item => item.Id.ToString()).ToHashSet(StringComparer.OrdinalIgnoreCase),
                currentTeammateItemIds, remappedTeammateItemIds);

            SaveTeammateWithDefaultEquipment(sessionId, teammate, IsExtremeLoadoutManagementMode(mode), settings);
            teammateSaved = true;
            saveServer.SaveProfileAsync(sessionId).GetAwaiter().GetResult();

            var playerStashDelta = BuildPlayerStashDelta(playerPmc, originalPlayerItems);
            logger.Info($"Committed real default equipment movement for teammate '{teammate.Aid}' in loadout management mode '{NormalizeLoadoutManagementMode(settingsService.LoadSettings().LoadoutManagementMode)}'.");

            return new FriendlyTeammateDefaultEquipmentResponse
            {
                RealItemCommit = true,
                PlayerInsuredItems = FriendlyTeammateInsuranceService.GetPlayerPolicies(playerPmc),
                FollowerInsuredItems = settings.InsuredItems.ToList(),
                PlayerStashItems = cloner.Clone(replacementStashItems) ?? replacementStashItems,
                PlayerNewStashItems = playerStashDelta.NewItems,
                PlayerChangedStashItems = playerStashDelta.ChangedItems,
                PlayerDeletedStashItemIds = playerStashDelta.DeletedItemIds,
            };
        }
        catch
        {
            playerPmc.Inventory.Items = originalPlayerItems;
            teammate.Inventory.Items = originalTeammateItems;
            teammate.Inventory.Equipment = originalTeammateEquipment;
            playerPmc.InsuredItems = originalPlayerInsurance;
            if (teammateSaved)
                SaveTeammateWithDefaultEquipment(sessionId, teammate, IsExtremeLoadoutManagementMode(mode), originalSettings);
            throw;
        }
    }

    public void SetTeammateAggression(MongoId sessionId, FriendlyTeammateAggressionRequest request)
    {
        var teammate = FindByAccountId(sessionId, request.Aid);
        RequireCombatSettingsAllowed(teammate);
        var settings = GetTeammateSettings(sessionId, teammate);
        settings.Aggression = NormalizeAggression(request.Aggression);
        SaveTeammateSettings(sessionId, teammate, settings);
    }

    public void SetTeammateProficiency(MongoId sessionId, FriendlyTeammateProficiencyRequest request)
    {
        var teammate = FindByAccountId(sessionId, request.Aid);
        var settings = GetTeammateSettings(sessionId, teammate);
        settings.Proficiency = NormalizeProficiency(request.Proficiency);
        if (request.SelfDetermination.HasValue && !AreCompanionCombatSettingsLocked(teammate))
            settings.SelfDetermination = pitTeam.Shared.SelfDeterminationPolicy.Normalize(request.SelfDetermination.Value);
        SaveTeammateSettings(sessionId, teammate, settings);
    }

    public void SetTeammateTactic(MongoId sessionId, FriendlyTeammateTacticRequest request)
    {
        var teammate = FindByAccountId(sessionId, request.Aid);
        RequireCombatSettingsAllowed(teammate);
        RequireCompanionCustomizationAllowed(teammate);
        var settings = GetTeammateSettings(sessionId, teammate);
        settings.CombatTactic = NormalizeCombatTactic(request.Tactic);
        settings.Aggression = GetDefaultAggressionForTactic(settings.CombatTactic);
        SaveTeammateSettings(sessionId, teammate, settings);
        logger.Info($"Set teammate tactic '{settings.CombatTactic}' for aid '{teammate.Aid}' in session '{sessionId}'");
    }

    public void SetTeammateAutoJoin(MongoId sessionId, FriendlyTeammateAutoJoinRequest request)
    {
        var teammate = FindByAccountId(sessionId, request.Aid);
        var settings = GetTeammateSettings(sessionId, teammate);
        settings.AutoJoinEnabled = request.Enabled;
        SaveTeammateSettings(sessionId, teammate, settings);
    }

    public bool TryGetTeammateProfile(MongoId sessionId, string? accountId, out GetOtherProfileResponse? profile)
    {
        profile = null;
        if (string.IsNullOrWhiteSpace(accountId))
        {
            return false;
        }

        var teammate = LoadTeammates(sessionId).FirstOrDefault(candidate => candidate.Aid?.ToString() == accountId);
        if (teammate == null)
        {
            return false;
        }

        profile = ToOtherProfileResponse(PrepareTeammateForFetch(teammate));
        return true;
    }

    public bool TryGetRaidGroupCharacter(MongoId sessionId, string? accountId, out GroupCharacter? groupCharacter)
    {
        var accepted = TryGetRaidGroupCharacter(sessionId, accountId, out groupCharacter, out _);
        if (!accepted)
        {
            groupCharacter = null;
        }

        return accepted;
    }

    public bool TryGetRaidGroupCharacter(MongoId sessionId, string? accountId, out GroupCharacter? groupCharacter, out string? rejectionReason)
        => TryGetRaidGroupCharacter(sessionId, accountId, out groupCharacter, out rejectionReason, out _);

    public bool TryGetRaidGroupCharacter(MongoId sessionId, string? accountId, out GroupCharacter? groupCharacter,
        out string? rejectionReason, out UserDialogInfo? rejectionSender)
    {
        groupCharacter = null;
        rejectionReason = null;
        rejectionSender = null;
        if (!TryFindByAccountId(sessionId, accountId, out var teammate))
        {
            return false;
        }

        AdvanceTeammateRecovery(sessionId, teammate!);
        var preparedTeammate = PrepareTeammateForFetch(teammate!);
        groupCharacter = ToGroupCharacter(preparedTeammate, profileHelper?.GetPmcProfile(sessionId)?.UnlockedLocations);
        if (!IsCompanionRaidReady(teammate!))
        {
            rejectionReason = GetLanguageValue(languageService.GetStringMap(sessionId, "socialUi"), "CompanionCombatUnavailable", "CompanionCombatUnavailable");
            return false;
        }
        if (CompanionRaidRestriction(sessionId, teammate!) is { } restriction)
        {
            var text = languageService.GetStringMap(sessionId, "socialUi");
            rejectionReason = GetLanguageValue(text, restriction, restriction);
            if (CompanionPolicy(teammate!)?.RaidDeclineMessageKey?.Invoke(restriction) is { Length: > 0 } replyKey)
            {
                rejectionReason = GetLanguageValue(text, replyKey, rejectionReason);
                rejectionSender = ToFriendDialog(preparedTeammate);
            }
            return false;
        }
        if (FriendlyTeammateRegeneration.IsWounded(teammate!.Health))
        {
            rejectionReason = string.Format(GetLanguageValue(languageService.GetStringMap(sessionId, "socialUi"),
                "TeammateStillWounded", "TeammateStillWounded"), GetTeammateDisplayName(preparedTeammate));
            return false;
        }
        if (!HasRaidEquipmentOrGenerator(preparedTeammate))
        {
            rejectionReason = $"Cannot add {GetTeammateDisplayName(preparedTeammate)} to the raid group without a proper kit.";
            return false;
        }

        return true;
    }

    public bool TryGetSpawnProfile(MongoId sessionId, string? accountId, double? healthMultiplier, out BotBase? profile, string? preparationToken = null)
    {
        profile = null;
        if (!TryFindByAccountId(sessionId, accountId, out var teammate))
        {
            return false;
        }

        if (!IsCompanionRaidReady(teammate!)) return false;
        if (CompanionRaidRestriction(sessionId, teammate!) != null) return false;
        RecoverTeammateTreatment(sessionId);
        // The native raid-start gate is already active while profiles are fetched. This is
        // the last off-raid recovery checkpoint before that saved health enters the raid.
        AdvanceTeammateRecovery(sessionId, teammate!, raidSpawn: true);
        if (FriendlyTeammateRegeneration.IsWounded(teammate!.Health))
        {
            logger.Info($"[TeammateHealth] Refused wounded teammate spawn: aid={accountId}");
            return false;
        }
        if (CompanionPolicy(teammate!)?.GenerateEquipmentEachRaid == true)
            profile = string.IsNullOrEmpty(preparationToken)
                ? PrepareNativeCompanionForRaid(sessionId, teammate!, healthMultiplier)
                : PreparedCompanionForSpawn(sessionId, teammate!, healthMultiplier, preparationToken);
        else
        {
            profile = PrepareTeammateForFetch(teammate!, healthMultiplier, refillMagazinesForSpawn: true);
            var savedIds = (teammate!.Inventory?.Items ?? []).Select(item => item.Id.ToString())
                .ToHashSet(StringComparer.OrdinalIgnoreCase);
            RecordAutomaticallySuppliedEquipment(sessionId, teammate,
                (profile.Inventory?.Items ?? []).Where(item =>
                        string.Equals(item.SlotId, nameof(EquipmentSlots.Scabbard), StringComparison.OrdinalIgnoreCase)
                        && !savedIds.Contains(item.Id.ToString()))
                    .Select(item => item.Id.ToString()));
        }
        return true;
    }

    private BotBase PrepareTeammateForFetch(
        BotBase teammate,
        double? healthMultiplier = null,
        bool refillMagazinesForSpawn = false)
    {
        var clone = cloner.Clone(teammate) ?? teammate;
        // Temporarily disabled: this floor baseline can over-inflate teammate skills.
        // ApplyPmcFollowerSkillBaseline(clone);
        ApplyTemporaryHealthMultiplier(clone, healthMultiplier);
        foreach (var part in clone.Health?.BodyParts?.Values.AsEnumerable() ?? []) part.Effects = null;
        // Companion equipment shown off-raid is only a preview. Do not provision or
        // repair it as a managed loadout; the native generator supplies each raid's kit.
        if (CompanionPolicy(teammate)?.GenerateEquipmentEachRaid == true) return clone;
        EnsureFollowerHasPockets(clone);

        var mode = NormalizeLoadoutManagementMode(settingsService.LoadSettings().LoadoutManagementMode);
        if (!IsExtremeLoadoutManagementMode(mode))
        {
            EnsureManagedSecureContainer(clone);
            EnsureFollowerHasSecureContainerSupplies(clone);
        }

        // Magazine refill mutates item stacks. Keep it strictly on the raid-spawn clone so profile
        // viewing, invite validation, and loadout editing do not silently change teammate gear.
        if (refillMagazinesForSpawn)
        {
            EnsureFollowerHasScabbardKnife(clone);
            RefillFollowerMagazinesFromInventoryAmmo(clone);
        }

        return clone;
    }

    public void PersistFollowerProgress(MongoId sessionId, IEnumerable<FriendlyTeammateFollowerProgressRequest>? progressEntries)
    {
        if (progressEntries == null)
        {
            return;
        }

        // Progress and raid-outcome requests are posted independently during teardown. Keep each
        // read-modify-save operation atomic so a stale progress copy cannot overwrite live equipment.
        lock (RaidResultPersistenceLock)
        {
            foreach (var progressEntry in progressEntries)
            {
                if (!TryFindByAccountId(sessionId, progressEntry.Aid, out var teammate) || teammate == null)
                {
                    continue;
                }

                ApplyFollowerProgress(teammate, progressEntry);
                SaveTeammate(sessionId, teammate);
            }
        }
    }

    public FriendlyTeammateDeathEscapeSummary PersistDeathEscapeOutcomes(
        MongoId sessionId,
        IEnumerable<FriendlyTeammateDeathEscapeEntry>? entries,
        string? raidId = null)
    {
        lock (RaidResultPersistenceLock)
        {
            var summary = new FriendlyTeammateDeathEscapeSummary();
            if (entries == null)
            {
                return summary;
            }

            Dictionary<string, HashSet<string>> protectedTeammateItemIdsByAid =
                BuildProtectedTeammateItemIdsByAid(sessionId);
            const string healthReceiptsDocument = "health/raid-outcomes-v1";
            var healthReceipts = storage.Read<HashSet<string>>(sessionId, healthReceiptsDocument) ?? [];
            var serverSettings = settingsService.LoadSettings();
            bool retainRaidHealth = ShouldPersistRaidWear(
                NormalizeLoadoutManagementMode(serverSettings.LoadoutManagementMode), serverSettings);

            foreach (var entry in entries)
            {
                if (entry == null || string.IsNullOrWhiteSpace(entry.Aid))
                {
                    continue;
                }

                string displayName = string.IsNullOrWhiteSpace(entry.Nickname) ? "Squadmate" : entry.Nickname;
                if (entry.Escaped)
                {
                    summary.EscapedNames.Add(displayName);
                }
                else
                {
                    summary.LostNames.Add(displayName);
                }

                if (entry.Escaped
                    && string.IsNullOrWhiteSpace(summary.ExtractName)
                    && !string.IsNullOrWhiteSpace(entry.ExtractName))
                {
                    summary.ExtractName = entry.ExtractName;
                }

                if (!TryFindByAccountId(sessionId, entry.Aid, out var teammate) || teammate == null)
                {
                    continue;
                }

                // Escape rolls are server-owned by the time outcomes are persisted. Client-provided
                // live raid state is only input data for ResolveRaidOutcomes().
                ApplyFollowerRaidOutcomeStats(teammate, entry.Escaped);
                string? healthReceipt = string.IsNullOrWhiteSpace(raidId) ? null : raidId + "/" + entry.Aid;
                bool newHealthOutcome = healthReceipt != null && !healthReceipts.Contains(healthReceipt);
                bool retainedHealth = retainRaidHealth && newHealthOutcome
                    && FriendlyTeammateRaidHealthPolicy.Apply(teammate.Health, entry.RaidHealth, entry.Escaped,
                        healthConfig.HealthMultipliers.Blacked, healthConfig.HealthMultipliers.Death, DateTimeOffset.UtcNow.ToUnixTimeSeconds());
                // Consume disabled outcomes too: a retry after enabling upkeep must not restore
                // injuries from a raid whose health result was already discarded.
                bool completedHealthOutcome = newHealthOutcome && (retainedHealth || !retainRaidHealth);
                if (completedHealthOutcome) healthReceipts.Add(healthReceipt!);
                else if (retainRaidHealth && entry.RaidHealth != null && newHealthOutcome)
                    logger.Warning($"[TeammateHealth] Invalid raid HP snapshot ignored: aid={entry.Aid} raid={raidId}");

                // Fresh companion equipment is raid-local, never a persistent Default loadout.
                if (CompanionPolicy(teammate)?.GenerateEquipmentEachRaid != true)
                {
                    ApplyImmersiveEscapedDefaultEquipmentState(sessionId, teammate, entry, protectedTeammateItemIdsByAid);
                    ApplyRestrictedGearMaintenanceDeathEquipmentState(sessionId, teammate, entry, protectedTeammateItemIdsByAid);
                    ApplyImmersiveDefaultGearLoss(sessionId, teammate, entry);
                }
                SaveTeammate(sessionId, teammate, completedHealthOutcome
                    ? new Dictionary<string, string> { [healthReceiptsDocument] = jsonUtil.Serialize(healthReceipts)! } : null);
                if (retainedHealth)
                    logger.Info($"[TeammateHealth] Saved HP-only raid outcome: aid={entry.Aid} escaped={entry.Escaped} raid={raidId} effects=cleared hp={string.Join(",", FriendlyTeammateTreatmentPricing.BodyParts.Select(part => $"{part}:{teammate.Health!.BodyParts![part].Health!.Current:0.##}/{teammate.Health.BodyParts[part].Health!.Maximum:0.##}"))}");
            }

            return summary;
        }
    }

    public FriendlyTeammateRaidOutcomeResponse ResolveRaidOutcomes(IEnumerable<FriendlyTeammateDeathEscapeEntry>? entries)
    {
        var response = new FriendlyTeammateRaidOutcomeResponse();
        if (entries == null)
        {
            return response;
        }

        foreach (var entry in entries)
        {
            if (entry == null)
            {
                continue;
            }

            var resolved = CloneRaidOutcomeEntry(entry);
            if (resolved.RollEscape)
            {
                resolved.Chance = CalculateDeathEscapeChance(resolved);
                resolved.Escaped = RollDeathEscape(resolved.Chance);
                logger.Info(
                    $"Resolved teammate raid escape roll for '{resolved.Nickname ?? resolved.Aid}': escaped={resolved.Escaped}, chance={resolved.Chance:P0}, health={resolved.HealthRatio:P0}, gear={resolved.EquipmentPower:0.0}, routeEnemyAvg={resolved.RouteEnemyAveragePower:0.0}, fightEnemyAvg={resolved.CurrentFightEnemyAveragePower:0.0}.");
            }

            response.Entries.Add(resolved);
        }

        return response;
    }

    private static FriendlyTeammateDeathEscapeEntry CloneRaidOutcomeEntry(FriendlyTeammateDeathEscapeEntry entry)
    {
        return new FriendlyTeammateDeathEscapeEntry
        {
            Aid = entry.Aid,
            ProfileId = entry.ProfileId,
            Nickname = entry.Nickname,
            Escaped = entry.Escaped,
            RollEscape = entry.RollEscape,
            Chance = entry.Chance,
            ExtractName = entry.ExtractName,
            Distance = entry.Distance,
            HealthRatio = entry.HealthRatio,
            EquipmentPower = entry.EquipmentPower,
            EnemyAveragePower = entry.EnemyAveragePower,
            RouteEnemyAveragePower = entry.RouteEnemyAveragePower,
            CurrentFightEnemyAveragePower = entry.CurrentFightEnemyAveragePower,
            RouteEnemyCount = entry.RouteEnemyCount,
            CurrentFightEnemyCount = entry.CurrentFightEnemyCount,
            AliveSquadmates = entry.AliveSquadmates,
            HasSecureMeds = entry.HasSecureMeds,
            VitalsDestroyed = entry.VitalsDestroyed,
            RaidHealth = entry.RaidHealth,
            EquipmentItems = entry.EquipmentItems,
            TrackedItemIds = entry.TrackedItemIds,
        };
    }

    private static double CalculateDeathEscapeChance(FriendlyTeammateDeathEscapeEntry entry)
    {
        double distanceScore = CalculateDeathEscapeDistanceScore(entry.Distance);
        double squadScore = Math.Clamp(entry.AliveSquadmates / 3d, 0d, 1d);
        if (entry.AliveSquadmates == 1)
        {
            squadScore = 0.35d;
        }
        else if (entry.AliveSquadmates == 2)
        {
            squadScore = 0.70d;
        }

        double routeEnemyAveragePower = entry.RouteEnemyAveragePower > 0d
            ? entry.RouteEnemyAveragePower
            : entry.EnemyAveragePower;
        double fightEnemyAveragePower = entry.CurrentFightEnemyAveragePower;
        double equipmentScore = CalculateDeathEscapeEquipmentScore(entry.EquipmentPower, routeEnemyAveragePower);
        double medScore = entry.HasSecureMeds ? 1d : 0d;

        double chance =
            0.20d +
            0.25d * distanceScore +
            0.25d * Math.Clamp(entry.HealthRatio, 0d, 1d) +
            0.20d * equipmentScore +
            0.15d * squadScore +
            0.10d * medScore;

        if (entry.VitalsDestroyed)
        {
            chance *= 0.25d;
        }

        chance *= CalculateCurrentFightSurvivalMultiplier(
            entry.AliveSquadmates,
            entry.HealthRatio,
            entry.EquipmentPower,
            fightEnemyAveragePower,
            entry.CurrentFightEnemyCount);

        return Math.Clamp(chance, DeathEscapeMinChance, DeathEscapeMaxChance);
    }

    private static double CalculateDeathEscapeDistanceScore(double distance)
    {
        if (distance <= 0d)
        {
            return 0.5d;
        }

        return 1d - Math.Clamp(
            (distance - DeathEscapeCloseExtractDistance) / (DeathEscapeFarExtractDistance - DeathEscapeCloseExtractDistance),
            0d,
            1d);
    }

    private static double CalculateDeathEscapeEquipmentScore(double followerPower, double enemyAveragePower)
    {
        if (enemyAveragePower <= 0.01d)
        {
            return 0.75d;
        }

        double ratio = Math.Clamp(followerPower / enemyAveragePower, 0.25d, 1.25d);
        return Math.Clamp((ratio - 0.25d) / 1d, 0d, 1d);
    }

    private static double CalculateCurrentFightSurvivalMultiplier(
        int aliveCount,
        double healthRatio,
        double equipmentPower,
        double currentFightEnemyAveragePower,
        int currentFightEnemyCount)
    {
        if (currentFightEnemyCount <= 0 || currentFightEnemyAveragePower <= 0.01d)
        {
            return 1d;
        }

        double squadScore = aliveCount == 1
            ? 0.35d
            : aliveCount == 2
                ? 0.70d
                : Math.Clamp(aliveCount / 3d, 0d, 1d);
        double equipmentScore = CalculateDeathEscapeEquipmentScore(equipmentPower, currentFightEnemyAveragePower);
        double enemyCountPressure = Math.Clamp((currentFightEnemyCount - aliveCount) / 4d, 0d, 1d);

        double fightSurvival =
            0.35d +
            0.25d * Math.Clamp(healthRatio, 0d, 1d) +
            0.25d * equipmentScore +
            0.15d * squadScore -
            0.15d * enemyCountPressure;

        return Math.Clamp(fightSurvival, 0.25d, 0.95d);
    }

    private static bool RollDeathEscape(double chance)
    {
        lock (DeathEscapeRandomLock)
        {
            return DeathEscapeRandom.NextDouble() <= chance;
        }
    }

    private void ApplyImmersiveEscapedDefaultEquipmentState(
        MongoId sessionId,
        BotBase teammate,
        FriendlyTeammateDeathEscapeEntry entry,
        Dictionary<string, HashSet<string>> protectedTeammateItemIdsByAid)
    {
        if (!entry.Escaped)
        {
            return;
        }

        FriendlyServerSettingsRequest serverSettings = settingsService.LoadSettings();
        string mode = NormalizeLoadoutManagementMode(serverSettings.LoadoutManagementMode);

        if (!ShouldPersistRaidWear(mode, serverSettings)) return;
        var settings = GetTeammateSettings(sessionId, teammate);
        if (!string.Equals(settings.SelectedLoadoutId, DefaultLoadoutId, StringComparison.OrdinalIgnoreCase))
        {
            return;
        }

        var equipmentItems = entry.EquipmentItems?.Where(item => item != null).ToList();
        if (equipmentItems == null || equipmentItems.Count == 0)
        {
            logger.Warning($"Skipped escaped Default equipment persistence for teammate '{teammate.Aid}' because no equipment snapshot was provided.");
            return;
        }

        var replacementItems = cloner.Clone(equipmentItems) ?? equipmentItems;
        RemoveItemTreesById(replacementItems, entry.TrackedItemIds);
        RemoveItemTreesById(
            replacementItems,
            GetOtherProtectedTeammateItemIds(protectedTeammateItemIdsByAid, entry.Aid));

        if (replacementItems.Count == 0)
        {
            logger.Warning($"Skipped escaped Default equipment persistence for teammate '{teammate.Aid}' because the filtered equipment snapshot was empty.");
            return;
        }

        var mergedItems = MergeEquipmentWithPreservedSpecialItems(
            teammate.Inventory?.Items,
            replacementItems,
            useReplacementSecureContainer: IsExtremeLoadoutManagementMode(mode));
        if (IsRestrictedLoadoutManagementMode(mode) && !TryRestoreRestrictedMagazines(teammate, mergedItems))
        {
            return;
        }

        teammate.Inventory ??= new BotBaseInventory { Items = [] };
        teammate.Inventory.Items = mergedItems;
        teammate.Inventory.Equipment = teammate.Inventory.Items.First().Id;

        bool keepSecureContainer = IsExtremeLoadoutManagementMode(mode);
        if (!keepSecureContainer)
        {
            RemoveSecureContainerTree(teammate);
        }

        EnsureSavedFollowerHasScabbardKnife(sessionId, teammate);
        SaveDefaultEquipmentSnapshot(sessionId, teammate, overwrite: true, includeSecureContainer: keepSecureContainer);
        logger.Info($"Persisted escaped Default equipment state for teammate '{teammate.Aid}' in loadout management mode '{mode}'.");
    }

    private void ApplyRestrictedGearMaintenanceDeathEquipmentState(
        MongoId sessionId,
        BotBase teammate,
        FriendlyTeammateDeathEscapeEntry entry,
        Dictionary<string, HashSet<string>> protectedTeammateItemIdsByAid)
    {
        if (entry.Escaped)
        {
            return;
        }

        FriendlyServerSettingsRequest serverSettings = settingsService.LoadSettings();
        string mode = NormalizeLoadoutManagementMode(serverSettings.LoadoutManagementMode);
        if (!ShouldPersistRestrictedGearMaintenanceDeathEquipmentState(mode, serverSettings))
        {
            return;
        }

        var settings = GetTeammateSettings(sessionId, teammate);
        if (!string.Equals(settings.SelectedLoadoutId, DefaultLoadoutId, StringComparison.OrdinalIgnoreCase))
        {
            return;
        }

        var equipmentItems = entry.EquipmentItems?.Where(item => item != null).ToList();
        if (equipmentItems == null || equipmentItems.Count == 0)
        {
            logger.Warning($"Skipped fallen Default equipment maintenance persistence for teammate '{teammate.Aid}' because no death-time equipment snapshot was provided.");
            return;
        }

        var replacementItems = cloner.Clone(equipmentItems) ?? equipmentItems;
        RemoveItemTreesById(replacementItems, entry.TrackedItemIds);
        RemoveItemTreesById(
            replacementItems,
            GetOtherProtectedTeammateItemIds(protectedTeammateItemIdsByAid, entry.Aid));

        if (replacementItems.Count == 0)
        {
            logger.Warning($"Skipped fallen Default equipment maintenance persistence for teammate '{teammate.Aid}' because the filtered death-time equipment snapshot was empty.");
            return;
        }

        var mergedItems = MergeEquipmentWithPreservedSpecialItems(
            teammate.Inventory?.Items,
            replacementItems,
            useReplacementSecureContainer: false);
        if (!TryRestoreRestrictedMagazines(teammate, mergedItems))
        {
            return;
        }

        teammate.Inventory ??= new BotBaseInventory { Items = [] };
        teammate.Inventory.Items = mergedItems;
        teammate.Inventory.Equipment = teammate.Inventory.Items.First().Id;

        RemoveSecureContainerTree(teammate);
        EnsureSavedFollowerHasScabbardKnife(sessionId, teammate);
        SaveDefaultEquipmentSnapshot(sessionId, teammate, overwrite: true, includeSecureContainer: false);
        logger.Info($"Persisted fallen Default equipment maintenance state for teammate '{teammate.Aid}' in loadout management mode '{mode}'.");
    }

    private bool TryRestoreRestrictedMagazines(BotBase teammate, List<Item> replacementItems)
    {
        // Recovery must run after ownership/secure-container filtering and orphan pruning.
        RemoveSecureContainerTree(replacementItems);
        try
        {
            if (!RestrictedMagazineRecovery.TryRestore(
                    teammate.Inventory?.Items ?? [],
                    replacementItems,
                    item => itemHelper.IsOfBaseclass(item.Template, BaseClasses.MAGAZINE),
                    item => cloner.Clone(item) ?? throw new InvalidOperationException("Cannot clone protected magazine."),
                    (items, magazine) => RestrictedMagazineRecovery.TryPlace(items, magazine, itemHelper, inventoryHelper),
                    out int restored,
                    out string? unplacedId))
            {
                logger.Warning($"Skipped Restricted equipment maintenance for teammate '{teammate.Aid}': protected magazine '{unplacedId}' could not be placed safely. Retained the previous saved equipment.");
                return false;
            }

            if (restored > 0)
            {
                logger.Info($"Restored {restored} missing protected magazine(s), without pre-raid ammunition, for teammate '{teammate.Aid}' during Restricted equipment maintenance.");
            }

            return true;
        }
        catch (Exception ex)
        {
            logger.Warning($"Skipped Restricted magazine recovery for teammate '{teammate.Aid}'; retained the previous saved equipment: {ex.Message}");
            return false;
        }
    }

    private void ApplyImmersiveDefaultGearLoss(MongoId sessionId, BotBase teammate, FriendlyTeammateDeathEscapeEntry entry)
    {
        // Escaped teammates are handled by ApplyImmersiveEscapedDefaultEquipmentState. Only a death
        // result can strip the saved Default down to the non-loss exceptions.
        if (entry.Escaped)
        {
            return;
        }

        // Restricted never loses teammate gear on death; Immersive and Extreme do.
        string mode = NormalizeLoadoutManagementMode(settingsService.LoadSettings().LoadoutManagementMode);
        if (!IsImmersiveLikeLoadoutManagementMode(mode))
        {
            return;
        }

        var settings = GetTeammateSettings(sessionId, teammate);
        // This phase only applies death loss to the live Default loadout. Non-default preset loss
        // needs separate ownership tracking before it can safely mutate saved preset data.
        if (!string.Equals(settings.SelectedLoadoutId, DefaultLoadoutId, StringComparison.OrdinalIgnoreCase))
        {
            return;
        }

        // Persist the stripped equipment as the new Default snapshot so the next spawn/portrait
        // sees the loss instead of silently restoring the pre-raid gear. Permanent bot identity
        // slots are kept, but the secure-container tree is only persisted for Realistic/Extreme.
        bool keepSecureContainer = IsExtremeLoadoutManagementMode(mode);
        StripToPermanentEquipment(teammate, keepSecureContainer);
        SaveDefaultEquipmentSnapshot(sessionId, teammate, overwrite: true, includeSecureContainer: keepSecureContainer);
        logger.Info($"Stripped teammate '{teammate.Aid}' default equipment after death in loadout management mode '{mode}'.");
    }

    private void RecordAutomaticallySuppliedEquipment(MongoId sessionId, BotBase teammate, IEnumerable<string> itemIds)
    {
        var additions = itemIds.ToList();
        if (additions.Count == 0) return;
        var settings = GetTeammateSettings(sessionId, teammate);
        var recorded = (settings.AutomaticallySuppliedEquipmentIds ?? []).ToHashSet(StringComparer.OrdinalIgnoreCase);
        bool changed = false;
        foreach (string id in additions) changed |= recorded.Add(id);
        if (!changed) return;
        settings.AutomaticallySuppliedEquipmentIds = recorded.ToList();
        SaveTeammateSettings(sessionId, teammate, settings);
    }

    private void EnsureSavedFollowerHasScabbardKnife(MongoId sessionId, BotBase teammate)
    {
        var before = (teammate.Inventory?.Items ?? []).Select(item => item.Id.ToString()).ToHashSet(StringComparer.OrdinalIgnoreCase);
        EnsureFollowerHasScabbardKnife(teammate);
        RecordAutomaticallySuppliedEquipment(sessionId, teammate,
            GetAutomaticallySuppliedHiringEquipmentIds(teammate).Where(id => !before.Contains(id)));
    }

    private void EnsureFollowerHasScabbardKnife(BotBase profile)
    {
        profile.Inventory ??= new BotBaseInventory { Items = [] };
        profile.Inventory.Items ??= [];
        if (profile.Inventory.Items.Count == 0)
        {
            return;
        }

        if (profile.Inventory.Items.Any(item =>
                string.Equals(item.SlotId, nameof(EquipmentSlots.Scabbard), StringComparison.OrdinalIgnoreCase)))
        {
            return;
        }

        string rootId = GetEquipmentRootId(profile);
        profile.Inventory.Items.Add(new Item
        {
            Id = new MongoId(),
            Template = new MongoId(FriendlyItemTemplateIds.Weapon.DefaultKnife),
            ParentId = rootId,
            SlotId = nameof(EquipmentSlots.Scabbard),
            Location = null,
            Upd = new Upd
            {
                StackObjectsCount = 1,
                SpawnedInSession = false,
            },
        });

        logger.Info($"Injected default scabbard knife for teammate '{profile.Aid}'.");
    }

    private void EnsureFollowerHasPockets(BotBase profile)
    {
        profile.Inventory ??= new BotBaseInventory { Items = [] };
        profile.Inventory.Items ??= [];
        if (profile.Inventory.Items.Count == 0)
        {
            return;
        }

        string rootId = GetEquipmentRootId(profile);
        var pockets = profile.Inventory.Items.FirstOrDefault(IsPocketsSlotItem);
        if (pockets == null)
        {
            pockets = new Item
            {
                Id = new MongoId(),
                Template = new MongoId(FriendlyItemTemplateIds.EquipmentContainer.Pockets),
                ParentId = rootId,
                SlotId = nameof(EquipmentSlots.Pockets),
                Location = null,
                Upd = new Upd
                {
                    StackObjectsCount = 1,
                    SpawnedInSession = false,
                },
            };
            profile.Inventory.Items.Add(pockets);
            logger.Info($"Injected missing pockets container for teammate '{profile.Aid}'.");
        }

        string pocketsId = pockets.Id.ToString();
        foreach (var specialSlot in profile.Inventory.Items.Where(item =>
                     item?.SlotId != null &&
                     item.SlotId.Contains("SpecialSlot", StringComparison.OrdinalIgnoreCase)))
        {
            specialSlot.ParentId = pocketsId;
        }
    }

    private void EnsureManagedSecureContainer(BotBase profile)
    {
        profile.Inventory ??= new BotBaseInventory { Items = [] };
        profile.Inventory.Items ??= [];
        if (profile.Inventory.Items.Count == 0)
        {
            return;
        }

        bool hasSecureContainer = profile.Inventory.Items.Any(item =>
            string.Equals(item?.SlotId, nameof(EquipmentSlots.SecuredContainer), StringComparison.OrdinalIgnoreCase));
        if (hasSecureContainer)
        {
            return;
        }

        profile.Inventory.Items.Add(new Item
        {
            Id = new MongoId(),
            Template = new MongoId(FriendlyItemTemplateIds.SecureContainer.Boss),
            ParentId = GetEquipmentRootId(profile),
            SlotId = nameof(EquipmentSlots.SecuredContainer),
            Location = null,
            Upd = new Upd
            {
                StackObjectsCount = 1,
                SpawnedInSession = false,
            },
        });

        logger.Debug($"Injected managed secure container for teammate '{profile.Aid}'.");
    }

    private static string GetEquipmentRootId(BotBase profile)
    {
        string? rootId = profile.Inventory?.Equipment?.ToString();
        if (!string.IsNullOrWhiteSpace(rootId))
        {
            return rootId;
        }

        Item rootItem = profile.Inventory?.Items?.FirstOrDefault()
            ?? throw new FriendlyTeammateException("Teammate inventory is missing equipment root item");
        profile.Inventory!.Equipment = rootItem.Id;
        return rootItem.Id.ToString();
    }

    private static string GetPlayerStashRootId(PmcData profile)
    {
        string? rootId = profile.Inventory?.Stash?.ToString();
        if (!string.IsNullOrWhiteSpace(rootId))
        {
            return rootId;
        }

        Item rootItem = profile.Inventory?.Items?.FirstOrDefault(item =>
            string.Equals(item.SlotId, "hideout", StringComparison.OrdinalIgnoreCase)
            || string.Equals(item.SlotId, "main", StringComparison.OrdinalIgnoreCase))
            ?? throw new FriendlyTeammateException("Player inventory is missing stash root item");

        profile.Inventory!.Stash = rootItem.Id;
        return rootItem.Id.ToString();
    }

    private List<Item> GetPlayerStashItems(PmcData profile)
    {
        profile.Inventory ??= new BotBaseInventory { Items = [] };
        profile.Inventory.Items ??= [];
        string playerStashRootId = GetPlayerStashRootId(profile);
        var stashIds = GetItemTreeIds(profile.Inventory.Items, playerStashRootId);
        return cloner.Clone(profile.Inventory.Items.Where(item => stashIds.Contains(item.Id.ToString())).ToList())
            ?? profile.Inventory.Items.Where(item => stashIds.Contains(item.Id.ToString())).ToList();
    }

    private (List<Item> NewItems, List<Item> ChangedItems, List<string> DeletedItemIds) BuildPlayerStashDelta(
        PmcData profile,
        List<Item> originalPlayerItems)
    {
        profile.Inventory ??= new BotBaseInventory { Items = [] };
        profile.Inventory.Items ??= [];
        originalPlayerItems ??= [];

        string playerStashRootId = GetPlayerStashRootId(profile);
        var originalStashIds = GetItemTreeIds(originalPlayerItems, playerStashRootId);
        var currentStashIds = GetItemTreeIds(profile.Inventory.Items, playerStashRootId);
        var originalById = ToItemDictionary(originalPlayerItems.Where(item =>
            item?.Id != null && originalStashIds.Contains(item.Id.ToString())));
        var currentById = ToItemDictionary(profile.Inventory.Items.Where(item =>
            item?.Id != null && currentStashIds.Contains(item.Id.ToString())));

        var newItems = new List<Item>();
        var changedItems = new List<Item>();
        var deletedItemIds = new List<string>();

        foreach (string originalId in originalStashIds)
        {
            if (!currentStashIds.Contains(originalId))
            {
                deletedItemIds.Add(originalId);
            }
        }

        foreach (string currentId in currentStashIds)
        {
            if (!currentById.TryGetValue(currentId, out Item? currentItem))
            {
                continue;
            }

            if (!originalById.TryGetValue(currentId, out Item? originalItem))
            {
                newItems.Add(currentItem);
                continue;
            }

            if (!ItemPlacementEquals(originalItem, currentItem))
            {
                deletedItemIds.Add(currentId);
                newItems.Add(currentItem);
                continue;
            }

            if (!JsonValueEquals(originalItem.Upd, currentItem.Upd))
            {
                changedItems.Add(currentItem);
            }
        }

        return (
            cloner.Clone(newItems) ?? newItems,
            cloner.Clone(changedItems) ?? changedItems,
            deletedItemIds
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToList());
    }

    private static bool ItemPlacementEquals(Item left, Item right)
    {
        return left != null
            && right != null
            && string.Equals(left.Template.ToString(), right.Template.ToString(), StringComparison.OrdinalIgnoreCase)
            && string.Equals(left.ParentId, right.ParentId, StringComparison.OrdinalIgnoreCase)
            && string.Equals(left.SlotId, right.SlotId, StringComparison.Ordinal)
            && JsonValueEquals(left.Location, right.Location);
    }

    private void SendPreviousTeammateKitDelivery(MongoId sessionId, BotBase teammate, List<Item> deliveryItems)
    {
        if (deliveryItems.Count == 0)
        {
            return;
        }

        mailSendService.SendMessageToPlayer(new SendMessageDetails
        {
            RecipientId = sessionId,
            Sender = MessageType.NpcTraderMessage,
            DialogType = MessageType.NpcTraderMessage,
            Trader = FriendlyCourierTraderProfile.CourierTraderIdValue,
            MessageText = FriendlyCourierMail.Format(GetLanguageValue(languageService.GetStringMap(sessionId, "socialUi"),
                "PreviousTeammateKitDelivery", "PreviousTeammateKitDelivery")),
            Items = deliveryItems,
            ItemsMaxStorageLifetimeSeconds = 86400,
        });

        logger.Info($"Sent {deliveryItems.Count} previous teammate kit items by delivery for '{teammate.Aid}'.");
    }

    private void ConsumeStashItemsForKit(
        MongoId sessionId,
        PmcData profile,
        IEnumerable<FriendlyTeammateBuyKitUsedItem>? usedItems)
    {
        profile.Inventory ??= new BotBaseInventory { Items = [] };
        profile.Inventory.Items ??= [];
        List<FriendlyTeammateBuyKitUsedItem> requestedItems = usedItems?.ToList() ?? [];
        if (requestedItems.Count == 0)
        {
            return;
        }

        string playerStashRootId = GetPlayerStashRootId(profile);
        var stashIds = GetItemTreeIds(profile.Inventory.Items, playerStashRootId);
        var inventoryById = ToItemDictionary(profile.Inventory.Items);
        var selectedItems = new Dictionary<string, (Item Item, int Count)>(StringComparer.OrdinalIgnoreCase);
        foreach (var request in requestedItems)
        {
            if (request == null
                || string.IsNullOrWhiteSpace(request.ItemId)
                || string.IsNullOrWhiteSpace(request.TemplateId)
                || request.Count <= 0)
            {
                throw CreateKitStashSelectionException(
                    sessionId,
                    "Rejected an invalid exact player stash item selection for teammate kit purchase.");
            }

            if (!selectedItems.TryAdd(request.ItemId, default))
            {
                throw CreateKitStashSelectionException(
                    sessionId,
                    $"Player stash item '{request.ItemId}' was selected more than once for teammate kit purchase.");
            }

            if (!inventoryById.TryGetValue(request.ItemId, out Item? candidate)
                || candidate?.Id == null
                || !stashIds.Contains(request.ItemId)
                || IsIgnoredKitRequirementItem(candidate)
                || IsLockedForStashUse(candidate, inventoryById)
                || !string.Equals(candidate.Template.ToString(), request.TemplateId, StringComparison.OrdinalIgnoreCase))
            {
                throw CreateKitStashSelectionException(
                    sessionId,
                    $"Player stash item '{request.ItemId}' was unavailable, locked, outside the stash, or changed template before teammate kit purchase.");
            }

            int candidateCount = GetItemStackCount(candidate);
            if (request.Count > candidateCount)
            {
                throw CreateKitStashSelectionException(
                    sessionId,
                    $"Player stash item '{request.ItemId}' did not contain the requested quantity for teammate kit purchase.");
            }

            selectedItems[request.ItemId] = (candidate, request.Count);
        }

        var fullyConsumedIds = selectedItems
            .Where(entry => entry.Value.Count == GetItemStackCount(entry.Value.Item))
            .Select(entry => entry.Key)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);

        foreach (string fullyConsumedId in fullyConsumedIds)
        {
            foreach (string descendantId in GetItemTreeIds(profile.Inventory.Items, fullyConsumedId))
            {
                if (string.Equals(descendantId, fullyConsumedId, StringComparison.OrdinalIgnoreCase)
                    || !inventoryById.TryGetValue(descendantId, out Item? descendant)
                    || IsImplicitKitTreeItem(descendant))
                {
                    continue;
                }

                if (!selectedItems.TryGetValue(descendantId, out var selectedDescendant)
                    || selectedDescendant.Count != GetItemStackCount(descendant))
                {
                    throw CreateKitStashContainerContentsException(
                        sessionId,
                        $"Player stash item '{fullyConsumedId}' contains descendant '{descendantId}' that was not selected in full.");
                }
            }
        }

        foreach (KeyValuePair<string, (Item Item, int Count)> entry in selectedItems)
        {
            int currentCount = GetItemStackCount(entry.Value.Item);
            if (entry.Value.Count >= currentCount)
            {
                continue;
            }

            if (GetItemTreeIds(profile.Inventory.Items, entry.Key).Count > 1)
            {
                throw CreateKitStashContainerContentsException(
                    sessionId,
                    $"Player stash item '{entry.Key}' was selected partially while it still contained descendants.");
            }

            entry.Value.Item.Upd ??= new Upd();
            entry.Value.Item.Upd.StackObjectsCount = currentCount - entry.Value.Count;
        }

        if (fullyConsumedIds.Count > 0)
        {
            RemoveItemTreesById(profile.Inventory.Items, fullyConsumedIds);
        }
    }

    private void DeductRoublesFromPlayerStash(PmcData profile, int amount)
    {
        profile.Inventory ??= new BotBaseInventory { Items = [] };
        profile.Inventory.Items ??= [];
        if (amount <= 0)
        {
            return;
        }

        string playerStashRootId = GetPlayerStashRootId(profile);
        var stashIds = GetItemTreeIds(profile.Inventory.Items, playerStashRootId);
        var inventoryById = ToItemDictionary(profile.Inventory.Items);
        int available = profile.Inventory.Items
            .Where(item => item?.Id != null
                && stashIds.Contains(item.Id.ToString())
                && !IsLockedForStashUse(item, inventoryById)
                && string.Equals(item.Template.ToString(), FriendlyItemTemplateIds.Currency.Roubles, StringComparison.OrdinalIgnoreCase))
            .Sum(GetItemStackCount);
        if (available < amount)
        {
            throw new FriendlyTeammateException($"Not enough roubles to buy teammate kit. Required {amount}, available {available}");
        }

        int remaining = amount;
        var removeIds = new List<string>();
        foreach (var money in profile.Inventory.Items.ToList())
        {
            if (remaining <= 0)
            {
                break;
            }

            if (money?.Id == null
                || !stashIds.Contains(money.Id.ToString())
                || IsLockedForStashUse(money, inventoryById)
                || !string.Equals(money.Template.ToString(), FriendlyItemTemplateIds.Currency.Roubles, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            int stackCount = GetItemStackCount(money);
            if (stackCount > remaining)
            {
                money.Upd ??= new Upd();
                money.Upd.StackObjectsCount = stackCount - remaining;
                remaining = 0;
                break;
            }

            removeIds.Add(money.Id.ToString());
            remaining -= stackCount;
        }

        RemoveItemTreesById(profile.Inventory.Items, removeIds);
    }

    private static bool IsIgnoredKitRequirementItem(Item? item)
    {
        if (item?.Id == null || string.IsNullOrWhiteSpace(item.Template.ToString()))
        {
            return true;
        }

        if (string.IsNullOrWhiteSpace(item.ParentId))
        {
            return true;
        }

        if (string.Equals(item.SlotId, "Dogtag", StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        return IsPocketsSlotItem(item);
    }

    private static int GetItemStackCount(Item item)
    {
        return Math.Max(1, (int)Math.Ceiling(item.Upd?.StackObjectsCount ?? 1d));
    }

    private bool IsImplicitKitTreeItem(Item item)
    {
        return IsIgnoredKitRequirementItem(item)
            || item?.Template.IsEmpty == false
            && itemHelper.IsOfBaseclass(item.Template, BaseClasses.BUILT_IN_INSERTS);
    }

    private FriendlyTeammateException CreateKitStashSelectionException(MongoId sessionId, string diagnostic)
    {
        logger.Warning(diagnostic);
        Dictionary<string, string> socialUiText = languageService.GetStringMap(sessionId, "socialUi");
        string fallback = GetLanguageValue(
            socialUiText,
            "KitLoadoutPurchaseFailed",
            "KitStashSelectionChanged");
        return new FriendlyTeammateException(
            GetLanguageValue(socialUiText, "KitStashSelectionChanged", fallback));
    }

    private FriendlyTeammateException CreateKitStashContainerContentsException(
        MongoId sessionId,
        string diagnostic)
    {
        logger.Warning(diagnostic);
        Dictionary<string, string> socialUiText = languageService.GetStringMap(sessionId, "socialUi");
        string fallback = GetLanguageValue(
            socialUiText,
            "KitStashSelectionChanged",
            "KitLoadoutPurchaseFailed");
        return new FriendlyTeammateException(
            GetLanguageValue(socialUiText, "KitStashContainerHasUnselectedContents", fallback));
    }

    private FriendlyTeammateException CreateKitPurchaseException(MongoId sessionId, string diagnostic)
    {
        logger.Warning(diagnostic);
        Dictionary<string, string> socialUiText = languageService.GetStringMap(sessionId, "socialUi");
        return new FriendlyTeammateException(
            GetLanguageValue(socialUiText, "KitLoadoutPurchaseFailed", "KitLoadoutPurchaseFailed"));
    }

    private static ItemEventRouterResponse CreateEmptyRepairOutput(MongoId sessionId, PmcData profile)
    {
        return new ItemEventRouterResponse
        {
            Warnings = [],
            ProfileChanges = new Dictionary<MongoId, ProfileChange>
            {
                {
                    sessionId,
                    new ProfileChange
                    {
                        Id = sessionId.ToString(),
                        Experience = profile.Info?.Experience,
                        Quests = [],
                        RagFairOffers = [],
                        WeaponBuilds = [],
                        EquipmentBuilds = [],
                        Items = new ItemChanges
                        {
                            NewItems = [],
                            ChangedItems = [],
                            DeletedItems = [],
                        },
                        Production = [],
                        Improvements = [],
                        Skills = new Skills
                        {
                            Common = [],
                            Mastering = [],
                            Points = 0,
                        },
                        Health = profile.Health ?? new BotBaseHealth(),
                        TraderRelations = [],
                        QuestsStatus = [],
                    }
                },
            },
        };
    }

    private static HashSet<string> GetItemTreeIds(List<Item> items, string rootId)
    {
        var treeIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        AddItemTreeIds(items, rootId, treeIds);
        return treeIds;
    }

    private static void AddItemTreeIds(List<Item> items, string itemId, HashSet<string> treeIds)
    {
        if (!treeIds.Add(itemId))
        {
            return;
        }

        foreach (var child in items.Where(item =>
                     string.Equals(item.ParentId, itemId, StringComparison.OrdinalIgnoreCase)).ToList())
        {
            AddItemTreeIds(items, child.Id.ToString(), treeIds);
        }
    }

    private static Dictionary<string, Item> ToItemDictionary(IEnumerable<Item>? items)
    {
        return (items ?? [])
            .Where(item => item?.Id != null)
            .GroupBy(item => item.Id.ToString(), StringComparer.OrdinalIgnoreCase)
            .ToDictionary(group => group.Key, group => group.First(), StringComparer.OrdinalIgnoreCase);
    }

    private static bool IsLockedForStashUse(Item item, IReadOnlyDictionary<string, Item> inventoryById)
    {
        if (item == null)
        {
            return false;
        }

        if (item.Upd?.PinLockState == PinLockState.Locked)
        {
            return true;
        }

        string? parentId = item.ParentId;
        while (!string.IsNullOrWhiteSpace(parentId))
        {
            if (!inventoryById.TryGetValue(parentId, out Item? parent))
            {
                return false;
            }

            if (parent.Upd?.PinLockState == PinLockState.Locked)
            {
                return true;
            }

            parentId = parent.ParentId;
        }

        return false;
    }

    private static void ValidateLockedPlayerStashItemsUnchanged(
        List<Item> currentPlayerItems,
        List<Item> replacementEquipmentItems,
        List<Item> replacementStashItems,
        string playerStashRootId,
        string messageTemplate)
    {
        var currentById = ToItemDictionary(currentPlayerItems);
        var replacementStashById = ToItemDictionary(replacementStashItems);
        var replacementEquipmentIds = replacementEquipmentItems
            .Where(item => item?.Id != null)
            .Select(item => item.Id.ToString())
            .ToHashSet(StringComparer.OrdinalIgnoreCase);

        var currentStashIds = GetItemTreeIds(currentPlayerItems, playerStashRootId);
        var lockedRootByBlockedId = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var item in currentPlayerItems)
        {
            if (item?.Id == null
                || item.Upd?.PinLockState != PinLockState.Locked
                || !currentStashIds.Contains(item.Id.ToString()))
            {
                continue;
            }

            string lockedRootId = item.Id.ToString();
            foreach (string blockedId in GetItemTreeIds(currentPlayerItems, lockedRootId))
            {
                lockedRootByBlockedId.TryAdd(blockedId, lockedRootId);
            }
        }

        foreach (KeyValuePair<string, string> blockedEntry in lockedRootByBlockedId)
        {
            string id = blockedEntry.Key;
            if (!currentById.TryGetValue(id, out Item? currentItem)
                || !currentStashIds.Contains(id))
            {
                continue;
            }

            currentById.TryGetValue(blockedEntry.Value, out Item? lockedRootItem);
            if (replacementEquipmentIds.Contains(id))
            {
                throw new FriendlyTeammateException(FormatLockedStashItemMessage(messageTemplate, lockedRootItem, currentItem));
            }

            if (!replacementStashById.TryGetValue(id, out Item? replacementItem))
            {
                throw new FriendlyTeammateException(FormatLockedStashItemMessage(messageTemplate, lockedRootItem, currentItem));
            }

            if (!LockedStashItemStateEquals(currentItem, replacementItem))
            {
                throw new FriendlyTeammateException(FormatLockedStashItemMessage(messageTemplate, lockedRootItem, currentItem));
            }

            PreservePinLockState(currentItem, replacementItem);
        }
    }

    private static string FormatLockedStashItemMessage(string messageTemplate, Item? lockedRootItem, Item blockedItem)
    {
        string lockedId = lockedRootItem != null ? lockedRootItem.Id.ToString() : blockedItem.Id.ToString();
        string lockedTemplate = lockedRootItem != null ? lockedRootItem.Template.ToString() : blockedItem.Template.ToString();
        string blockedId = blockedItem.Id.ToString();
        string blockedTemplate = blockedItem.Template.ToString();

        try
        {
            return string.Format(messageTemplate, lockedId, lockedTemplate, blockedId, blockedTemplate);
        }
        catch
        {
            return string.Format(LockedStashItemBlockedFallback, lockedId, lockedTemplate, blockedId, blockedTemplate);
        }
    }

    private static bool LockedStashItemStateEquals(Item currentItem, Item replacementItem)
    {
        return currentItem != null
            && replacementItem != null
            && string.Equals(currentItem.Template.ToString(), replacementItem.Template.ToString(), StringComparison.OrdinalIgnoreCase)
            && string.Equals(currentItem.ParentId, replacementItem.ParentId, StringComparison.OrdinalIgnoreCase)
            && string.Equals(currentItem.SlotId, replacementItem.SlotId, StringComparison.OrdinalIgnoreCase)
            && JsonValueEquals(currentItem.Location, replacementItem.Location)
            && GetItemStackCount(currentItem) == GetItemStackCount(replacementItem);
    }

    private static void PreservePinLockState(Item currentItem, Item replacementItem)
    {
        if (currentItem?.Upd?.PinLockState == null || replacementItem == null)
        {
            return;
        }

        replacementItem.Upd ??= new Upd();
        replacementItem.Upd.PinLockState = currentItem.Upd.PinLockState;
    }

    private static bool JsonValueEquals(object? left, object? right)
    {
        if (left == null || right == null)
        {
            return left == right;
        }

        return string.Equals(JsonSerializer.Serialize(left), JsonSerializer.Serialize(right), StringComparison.Ordinal);
    }

    private FriendlyTeammateException InvalidLoadoutTransfer(MongoId sessionId, string diagnostic)
    {
        logger.Warning($"Rejected teammate loadout transfer before save: {diagnostic}.");
        return new FriendlyTeammateException(GetLanguageValue(
            languageService.GetStringMap(sessionId, "socialUi"), "LoadoutEditorSaveFailed", "LoadoutEditorSaveFailed"));
    }

    private int GetLoadoutStackLimit(Item item) =>
        itemHelper.GetItem(item.Template).Value?.Properties?.StackMaxSize ?? 1;

    private void ValidateRealCommitItemSet(
        List<Item> items,
        HashSet<string> allowedItemIds,
        string setName,
        bool allowGeneratedSlotDescendants = false)
    {
        var seenIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var submittedById = items
            .Where(item => item?.Id != null)
            .GroupBy(item => item.Id.ToString(), StringComparer.OrdinalIgnoreCase)
            .ToDictionary(group => group.Key, group => group.First(), StringComparer.OrdinalIgnoreCase);

        foreach (var item in items)
        {
            string id = item.Id.ToString();
            bool isAllowed = allowedItemIds.Contains(id);
            if (!isAllowed
                && allowGeneratedSlotDescendants
                && IsGeneratedSlotDescendantOfAllowedItem(item, submittedById, allowedItemIds))
            {
                isAllowed = true;
            }

            // A split stack receives a new ID. The final inventory check below
            // requires those units to come out of an existing stack of this template.
            if (!isAllowed && GetLoadoutStackLimit(item) <= 1)
            {
                throw new FriendlyTeammateException(
                    $"Submitted {setName} contains an item that was not available for movement: id={id}, tpl={item.Template}, parent={item.ParentId}, slot={item.SlotId}");
            }

            if (!seenIds.Add(id))
            {
                throw new FriendlyTeammateException($"Submitted {setName} contains duplicate item ids");
            }
        }
    }

    private bool IsGeneratedSlotDescendantOfAllowedItem(
        Item item,
        Dictionary<string, Item> submittedById,
        HashSet<string> allowedItemIds)
    {
        // EFT and item mods can materialize non-lootable slot children while the editor reconstructs an
        // owned weapon/armor tree or while the user loads ammo into a stash weapon during the staged edit.
        // Those children do not exist in the saved JSON yet, but they are still part of an already-owned
        // parent item. Grid/location items remain blocked unless their own id came from the player stash or
        // teammate inventory; cartridge/chamber slots are the only generated children allowed with location.
        bool isGeneratedAmmoSlot = IsLoadedAmmoSlotId(item?.SlotId) && IsAmmoItem(item);

        if (item == null
            || (item.Location != null && !isGeneratedAmmoSlot)
            || string.IsNullOrWhiteSpace(item.ParentId)
            || string.IsNullOrWhiteSpace(item.SlotId)
            || string.Equals(item.SlotId, "main", StringComparison.OrdinalIgnoreCase)
            || string.Equals(item.SlotId, "hideout", StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        string? parentId = item.ParentId;
        while (!string.IsNullOrWhiteSpace(parentId))
        {
            if (allowedItemIds.Contains(parentId))
            {
                return true;
            }

            if (!submittedById.TryGetValue(parentId, out Item? parent))
            {
                return false;
            }

            parentId = parent.ParentId;
        }

        return false;
    }

    private static bool IsLoadedAmmoSlotId(string? slotId)
    {
        if (string.IsNullOrWhiteSpace(slotId))
        {
            return false;
        }

        return LoadedAmmoSlotIds.Contains(slotId)
            || slotId.StartsWith("patron_in_weapon", StringComparison.OrdinalIgnoreCase)
            || (int.TryParse(slotId, out int numericSlotId) && numericSlotId >= 0);
    }

    private bool IsAmmoItem(Item? item)
    {
        return item?.Template.IsEmpty == false && itemHelper.IsOfBaseclass(item.Template, BaseClasses.AMMO);
    }

    private static void ValidateNoRealCommitOverlap(
        List<Item> replacementEquipmentItems,
        List<Item> replacementStashItems,
        string playerStashRootId)
    {
        var equipmentIds = replacementEquipmentItems
            .Select(item => item.Id.ToString())
            .ToHashSet(StringComparer.OrdinalIgnoreCase);

        foreach (var stashItem in replacementStashItems)
        {
            string id = stashItem.Id.ToString();
            if (string.Equals(id, playerStashRootId, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            if (equipmentIds.Contains(id))
            {
                throw new FriendlyTeammateException("Submitted teammate equipment and player stash both contain the same moved item");
            }
        }
    }

    private static void ValidateNoEquippedPlayerItemCommit(
        PmcData playerPmc,
        IEnumerable<Item> submittedItems,
        HashSet<string> currentPlayerStashIds)
    {
        var nonStashPlayerItemIds = (playerPmc.Inventory?.Items ?? [])
            .Select(item => item.Id.ToString())
            .Where(id => !currentPlayerStashIds.Contains(id))
            .ToHashSet(StringComparer.OrdinalIgnoreCase);

        foreach (var item in submittedItems)
        {
            if (nonStashPlayerItemIds.Contains(item.Id.ToString()))
            {
                throw new FriendlyTeammateException(
                    $"Submitted teammate equipment contains an item equipped on the player: id={item.Id}, tpl={item.Template}, parent={item.ParentId}, slot={item.SlotId}");
            }
        }
    }

    private Dictionary<string, string> RemapReplacementEquipmentPlayerEquippedIdCollisions(
        PmcData playerPmc,
        List<Item> replacementEquipmentItems,
        HashSet<string> currentPlayerStashIds,
        HashSet<string> currentTeammateItemIds)
    {
        var nonStashPlayerItemIds = (playerPmc.Inventory?.Items ?? [])
            .Select(item => item.Id.ToString())
            .Where(id => !currentPlayerStashIds.Contains(id))
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
        var idMap = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

        foreach (var item in replacementEquipmentItems)
        {
            if (item?.Id == null)
            {
                continue;
            }

            string id = item.Id.ToString();
            if (!nonStashPlayerItemIds.Contains(id) || !currentTeammateItemIds.Contains(id))
            {
                continue;
            }

            string newId = new MongoId().ToString();
            idMap[id] = newId;
        }

        if (idMap.Count == 0)
        {
            return idMap;
        }

        // Some old/legacy defaults can contain generated teammate items whose ids collide with the
        // player's currently equipped gear. Keep blocking real player-equipped transfers, but re-id
        // teammate-owned colliders so the save can repair the bad snapshot instead of staying stuck.
        foreach (var item in replacementEquipmentItems)
        {
            if (item?.Id != null && idMap.TryGetValue(item.Id.ToString(), out string? newId))
            {
                item.Id = new MongoId(newId);
            }

            if (!string.IsNullOrWhiteSpace(item?.ParentId)
                && idMap.TryGetValue(item.ParentId, out string? newParentId))
            {
                item.ParentId = newParentId;
            }
        }

        logger.Warning($"Remapped {idMap.Count} teammate-owned item id collision(s) with currently equipped player gear during real loadout commit.");
        return idMap;
    }

    private static string NormalizeLoadoutManagementMode(string? mode)
    {
        return FriendlyServerSettingsRequest.NormalizeLoadoutManagementMode(mode);
    }

    private static bool IsExtremeLoadoutManagementMode(string mode)
    {
        return string.Equals(mode, "Extreme", StringComparison.OrdinalIgnoreCase);
    }

    private bool IsCurrentLoadoutManagementModeExtreme()
    {
        return IsExtremeLoadoutManagementMode(NormalizeLoadoutManagementMode(settingsService.LoadSettings().LoadoutManagementMode));
    }

    private static bool IsImmersiveLikeLoadoutManagementMode(string mode)
    {
        return string.Equals(mode, "Immersive", StringComparison.OrdinalIgnoreCase)
            || IsExtremeLoadoutManagementMode(mode);
    }

    private static bool IsRestrictedLoadoutManagementMode(string mode)
    {
        return string.Equals(mode, "Restricted", StringComparison.OrdinalIgnoreCase);
    }

    private static bool ShouldPersistRaidWear(string mode, FriendlyServerSettingsRequest settings)
    {
        return IsImmersiveLikeLoadoutManagementMode(mode)
            || (IsRestrictedLoadoutManagementMode(mode) && settings.RestrictedGearMaintenance == true);
    }

    private static bool ShouldPersistRestrictedGearMaintenanceDeathEquipmentState(string mode, FriendlyServerSettingsRequest settings)
    {
        return IsRestrictedLoadoutManagementMode(mode) && settings.RestrictedGearMaintenance == true;
    }

    private void EnsureFollowerHasSecureContainerSupplies(BotBase profile)
    {
        if (profile?.Inventory?.Items == null)
        {
            return;
        }

        if (!TryGetSecureContainerId(profile, out string secureContainerId))
        {
            return;
        }

        bool hasGrizzlyInBackpack = HasTemplateInBackpack(profile.Inventory.Items, FriendlyItemTemplateIds.Medical.GrizzlyMedicalKit);
        //bool hasSalewaInBackpack = HasTemplateInBackpack(profile.Inventory.Items, FriendlyItemTemplateIds.Medical.SalewaFirstAidKit);
        bool hasSurgeryKitInBackpack = HasAnyTemplateInBackpack(profile.Inventory.Items, SurgicalKitTemplateIds);

        ClearSecureContainerContents(profile.Inventory.Items, secureContainerId);

        if (!hasGrizzlyInBackpack)
        {
            AddSecureContainerSupply(profile.Inventory.Items, secureContainerId, FriendlyItemTemplateIds.Medical.GrizzlyMedicalKit);
        }

        /* if (!hasSalewaInBackpack)
        {
            AddSecureContainerSupply(profile.Inventory.Items, secureContainerId, FriendlyItemTemplateIds.Medical.SalewaFirstAidKit);
        } */

        if (!hasSurgeryKitInBackpack)
        {
            AddSecureContainerSupply(profile.Inventory.Items, secureContainerId, FriendlyItemTemplateIds.Medical.Surv12SurgicalKit);
        }

        var ammoTemplate = FindMainWeaponAmmoTemplate(profile.Inventory.Items.ToList());
        if (ammoTemplate == null || ammoTemplate.Value.IsEmpty)
        {
            return;
        }

        var ammoDetails = itemHelper.GetItem(ammoTemplate.Value);
        if (!ammoDetails.Key || ammoDetails.Value == null)
        {
            return;
        }

        var stackSize = ammoDetails.Value.Properties?.StackMaxSize ?? 0;
        if (stackSize <= 0)
        {
            return;
        }

        for (var i = 0; i < SecureContainerAmmoStackCount; i++)
        {
            profile.Inventory.Items.Add(new Item
            {
                Id = new MongoId(),
                Template = ammoTemplate.Value,
                ParentId = secureContainerId,
                SlotId = "main",
                Location = null,
                Upd = new Upd
                {
                    StackObjectsCount = stackSize,
                    SpawnedInSession = false,
                },
            });
        }
    }

    private static void AddSecureContainerSupply(List<Item> inventoryItems, string secureContainerId, string templateId)
    {
        inventoryItems.Add(new Item
        {
            Id = new MongoId(),
            Template = new MongoId(templateId),
            ParentId = secureContainerId,
            SlotId = "main",
            Location = null,
            Upd = new Upd
            {
                StackObjectsCount = 1,
                SpawnedInSession = false,
            },
        });
    }

    private void RefillFollowerMagazinesFromInventoryAmmo(BotBase profile)
    {
        var inventoryItems = profile.Inventory?.Items;
        if (inventoryItems == null || inventoryItems.Count == 0)
        {
            return;
        }

        try
        {
            var availableAmmo = GetAvailableLooseAmmoStacks(inventoryItems);
            if (availableAmmo.Count == 0)
            {
                return;
            }

            int filledRounds = 0;
            foreach (var magazine in inventoryItems.ToList())
            {
                if (magazine?.Id == null || !itemHelper.IsOfBaseclass(magazine.Template, BaseClasses.MAGAZINE))
                {
                    continue;
                }

                filledRounds += RefillMagazineFromAmmoStacks(inventoryItems, magazine, availableAmmo);
            }

            RemoveItemTreesById(
                inventoryItems,
                availableAmmo
                    .Where(stack => stack.Remaining <= 0)
                    .Select(stack => stack.Item.Id.ToString()));

            foreach (var stack in availableAmmo.Where(stack => stack.Remaining > 0))
            {
                stack.Item.Upd ??= new Upd();
                stack.Item.Upd.StackObjectsCount = stack.Remaining;
            }

            if (filledRounds > 0)
            {
                logger.Debug($"Refilled {filledRounds} follower magazine rounds from carried ammo for teammate '{profile.Aid}'.");
            }
        }
        catch (Exception ex)
        {
            logger.Warning($"Skipped follower magazine spawn refill for teammate '{profile.Aid}': {ex.Message}");
        }
    }

    private List<AvailableAmmoStack> GetAvailableLooseAmmoStacks(List<Item> inventoryItems)
    {
        var result = new List<AvailableAmmoStack>();
        foreach (var item in inventoryItems)
        {
            if (item?.Id == null
                || item.Template.IsEmpty
                || string.IsNullOrWhiteSpace(item.SlotId)
                || IsLoadedAmmoSlotId(item.SlotId)
                || !itemHelper.IsOfBaseclass(item.Template, BaseClasses.AMMO))
            {
                continue;
            }

            int count = GetItemStackCount(item);
            if (count > 0)
            {
                result.Add(new AvailableAmmoStack(item, count));
            }
        }

        return result;
    }

    private int RefillMagazineFromAmmoStacks(List<Item> inventoryItems, Item magazine, List<AvailableAmmoStack> availableAmmo)
    {
        var magTemplateResult = itemHelper.GetItem(magazine.Template);
        var magTemplate = magTemplateResult.Key ? magTemplateResult.Value : null;
        var allowedAmmoTemplates = magTemplate?.Properties?.Cartridges?
            .SelectMany(slot => slot.Properties?.Filters ?? [])
            .SelectMany(filter => filter.Filter ?? [])
            .ToHashSet();
        int? maxCount = (int?)magTemplate?.Properties?.Cartridges?.FirstOrDefault()?.MaxCount;
        if (allowedAmmoTemplates == null || allowedAmmoTemplates.Count == 0 || maxCount is null or <= 0)
        {
            return 0;
        }

        string magazineId = magazine.Id.ToString();
        int currentCount = inventoryItems
            .Where(item => item?.ParentId == magazineId && string.Equals(item.SlotId, "cartridges", StringComparison.OrdinalIgnoreCase))
            .Sum(GetItemStackCount);
        int deficit = maxCount.Value - currentCount;
        if (deficit <= 0)
        {
            return 0;
        }

        var existingAmmoTemplates = inventoryItems
            .Where(item => item?.ParentId == magazineId && string.Equals(item.SlotId, "cartridges", StringComparison.OrdinalIgnoreCase))
            .Select(item => item.Template)
            .ToHashSet();

        int filled = 0;
        while (deficit > 0)
        {
            var ammoStack = availableAmmo
                .Where(stack => stack.Remaining > 0 && allowedAmmoTemplates.Contains(stack.Item.Template))
                .OrderByDescending(stack => existingAmmoTemplates.Contains(stack.Item.Template))
                .FirstOrDefault();
            if (ammoStack == null)
            {
                break;
            }

            int roundsToMove = Math.Min(deficit, ammoStack.Remaining);
            int roundsAdded = AddCartridgesToMagazine(inventoryItems, magazine, ammoStack.Item.Template, roundsToMove);
            if (roundsAdded <= 0)
            {
                break;
            }

            ammoStack.Remaining -= roundsAdded;
            filled += roundsAdded;
            deficit -= roundsAdded;
            existingAmmoTemplates.Add(ammoStack.Item.Template);
        }

        NormalizeMagazineCartridgeLocations(inventoryItems, magazineId);
        return filled;
    }

    private int AddCartridgesToMagazine(List<Item> inventoryItems, Item magazine, MongoId ammoTemplate, int roundsToAdd)
    {
        if (roundsToAdd <= 0)
        {
            return 0;
        }

        int maxStackSize = itemHelper.GetItem(ammoTemplate).Value?.Properties?.StackMaxSize ?? 1;
        maxStackSize = Math.Max(1, maxStackSize);
        string magazineId = magazine.Id.ToString();
        int remaining = roundsToAdd;

        foreach (var existingCartridge in inventoryItems
                     .Where(item => item?.ParentId == magazineId
                         && string.Equals(item.SlotId, "cartridges", StringComparison.OrdinalIgnoreCase)
                         && item.Template == ammoTemplate)
                     .ToList())
        {
            int currentCount = GetItemStackCount(existingCartridge);
            int room = maxStackSize - currentCount;
            if (room <= 0)
            {
                continue;
            }

            int moved = Math.Min(room, remaining);
            existingCartridge.Upd ??= new Upd();
            existingCartridge.Upd.StackObjectsCount = currentCount + moved;
            remaining -= moved;
            if (remaining <= 0)
            {
                return roundsToAdd;
            }
        }

        while (remaining > 0)
        {
            int moved = Math.Min(maxStackSize, remaining);
            inventoryItems.Add(itemHelper.CreateCartridges(magazine.Id, ammoTemplate, moved, 0));
            remaining -= moved;
        }

        return roundsToAdd;
    }

    private static void NormalizeMagazineCartridgeLocations(List<Item> inventoryItems, string magazineId)
    {
        var cartridges = inventoryItems
            .Where(item => item?.ParentId == magazineId && string.Equals(item.SlotId, "cartridges", StringComparison.OrdinalIgnoreCase))
            .ToList();
        if (cartridges.Count == 0)
        {
            return;
        }

        if (cartridges.Count == 1)
        {
            cartridges[0].Location = null;
            return;
        }

        for (var i = 0; i < cartridges.Count; i++)
        {
            cartridges[i].Location = new ItemLocationOrIndex(i);
        }
    }

    private bool TryGetSecureContainerId(BotBase profile, out string secureContainerId)
    {
        secureContainerId = string.Empty;

        if (profile?.Inventory?.Items == null)
        {
            return false;
        }

        Item? secureContainer = profile.Inventory.Items.FirstOrDefault(item =>
            string.Equals(item.SlotId, nameof(EquipmentSlots.SecuredContainer), StringComparison.OrdinalIgnoreCase));
        if (secureContainer?.Id == null)
        {
            return false;
        }

        var containerId = secureContainer.Id.ToString();
        secureContainerId = containerId;
        return true;
    }

    private void ClearSecureContainerContents(List<Item> inventoryItems, string secureContainerId)
    {
        if (inventoryItems == null || string.IsNullOrWhiteSpace(secureContainerId))
        {
            return;
        }

        var ownedIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { secureContainerId };
        var removedIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var foundChild = true;

        while (foundChild)
        {
            foundChild = false;
            foreach (var item in inventoryItems)
            {
                if (item?.Id == null || string.IsNullOrEmpty(item.ParentId) || !ownedIds.Contains(item.ParentId))
                {
                    continue;
                }

                var itemId = item.Id.ToString();
                if (removedIds.Add(itemId))
                {
                    ownedIds.Add(itemId);
                    foundChild = true;
                }
            }
        }

        inventoryItems.RemoveAll(item => item?.Id != null && removedIds.Contains(item.Id.ToString()));
    }

    private bool HasTemplateInBackpack(List<Item> inventoryItems, string templateId)
    {
        if (string.IsNullOrWhiteSpace(templateId))
        {
            return false;
        }

        return HasAnyTemplateInBackpack(inventoryItems, new HashSet<string>(StringComparer.OrdinalIgnoreCase) { templateId });
    }

    private bool HasAnyTemplateInBackpack(List<Item> inventoryItems, IReadOnlySet<string> templateIds)
    {
        if (inventoryItems == null || templateIds == null || templateIds.Count == 0)
        {
            return false;
        }

        Item? backpack = inventoryItems.FirstOrDefault(item =>
            string.Equals(item.SlotId, nameof(EquipmentSlots.Backpack), StringComparison.OrdinalIgnoreCase));
        if (backpack?.Id == null)
        {
            return false;
        }

        var ownedIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { backpack.Id.ToString() };
        var foundChild = true;

        while (foundChild)
        {
            foundChild = false;
            foreach (var item in inventoryItems)
            {
                if (item?.Id == null || string.IsNullOrEmpty(item.ParentId) || !ownedIds.Contains(item.ParentId))
                {
                    continue;
                }

                string itemId = item.Id.ToString();
                if (!ownedIds.Add(itemId))
                {
                    continue;
                }

                foundChild = true;

                if (templateIds.Contains(item.Template.ToString()))
                {
                    return true;
                }
            }
        }

        return false;
    }

    private MongoId? FindMainWeaponAmmoTemplate(List<Item> inventoryItems)
    {
        var mainWeapon = inventoryItems.FirstOrDefault(item => item.SlotId == nameof(EquipmentSlots.FirstPrimaryWeapon))
            ?? inventoryItems.FirstOrDefault(item => item.SlotId == nameof(EquipmentSlots.SecondPrimaryWeapon))
            ?? inventoryItems.FirstOrDefault(item => item.SlotId == nameof(EquipmentSlots.Holster));

        if (mainWeapon?.Id == null)
        {
            return null;
        }

        foreach (var weaponChild in inventoryItems.Where(item => item.ParentId == mainWeapon.Id.ToString()))
        {
            var directAmmo = FindAmmoTemplateRecursive(inventoryItems, weaponChild);
            if (directAmmo != null)
            {
                return directAmmo;
            }
        }

        return null;
    }

    private bool HasProperRaidKit(BotBase teammate)
    {
        var items = teammate.Inventory?.Items;
        if (items == null || items.Count == 0)
        {
            return false;
        }

        foreach (var slotId in RequiredRaidWeaponSlots)
        {
            var item = items.FirstOrDefault(candidate => string.Equals(candidate.SlotId, slotId, StringComparison.OrdinalIgnoreCase));
            if (item?.Template == null)
            {
                continue;
            }

            if (itemHelper.IsOfBaseclass(item.Template, BaseClasses.WEAPON)
                && !itemHelper.IsOfBaseclass(item.Template, BaseClasses.KNIFE))
            {
                return true;
            }
        }

        return false;
    }

    private static string GetTeammateDisplayName(BotBase teammate)
    {
        return teammate.Info?.Nickname
            ?? teammate.Aid?.ToString()
            ?? teammate.Id?.ToString()
            ?? "teammate";
    }

    private MongoId? FindAmmoTemplateRecursive(List<Item> inventoryItems, Item item)
    {
        if (itemHelper.IsOfBaseclass(item.Template, BaseClasses.AMMO))
        {
            return item.Template;
        }

        var childItems = inventoryItems.Where(child => child.ParentId == item.Id.ToString());
        foreach (var childItem in childItems)
        {
            var ammoTemplate = FindAmmoTemplateRecursive(inventoryItems, childItem);
            if (ammoTemplate != null)
            {
                return ammoTemplate;
            }
        }

        return null;
    }

    private bool IsMedicalItem(string? templateId, bool isSurgical = false)
    {
        if (string.IsNullOrEmpty(templateId))
        {
            return false;
        }

        if (isSurgical)
        {
            // Surgical item template IDs
            var surgicalTemplates = new[]
            {
                FriendlyItemTemplateIds.Medical.Surv12SurgicalKit,
                FriendlyItemTemplateIds.Medical.CmsSurgicalKit,
            };
            return surgicalTemplates.Contains(templateId);
        }
        else
        {
            // Medical item template IDs (non-surgical)
            var medicalTemplates = new[]
            {
                FriendlyItemTemplateIds.Medical.GrizzlyMedicalKit,
                FriendlyItemTemplateIds.Medical.SalewaFirstAidKit,
                FriendlyItemTemplateIds.Medical.Ai2Medkit,
                FriendlyItemTemplateIds.Medical.CarFirstAidKit,
                FriendlyItemTemplateIds.Medical.AnalginPainkillers,
                FriendlyItemTemplateIds.Medical.MorphineInjector,
                FriendlyItemTemplateIds.Medical.ArmyBandage,
                FriendlyItemTemplateIds.Medical.RegularBandage,
            };
            return medicalTemplates.Contains(templateId);
        }
    }

    public bool DeleteTeammate(MongoId sessionId, FriendlyTeammateDeleteRequest request)
    {
        return DeleteTeammateWithPayment(sessionId, request).Deleted;
    }

    public bool DeleteTeammateByProfileId(MongoId sessionId, MongoId teammateId)
    {
        var teammate = LoadTeammates(sessionId).FirstOrDefault(profile => profile.Id == teammateId);
        if (teammate == null)
        {
            return false;
        }

        return DeleteTeammate(sessionId, teammate);
    }

    public bool IsTeammateIdentity(MongoId sessionId, MongoId? profileId, string? accountId)
    {
        int? aid = null;
        if (!string.IsNullOrWhiteSpace(accountId) && int.TryParse(accountId, out var parsedAid))
        {
            aid = parsedAid;
        }

        if (profileId is null && aid is null)
        {
            return false;
        }

        return LoadTeammates(sessionId).Any(profile =>
            (profileId is not null && profile.Id == profileId)
            || (aid is not null && profile.Aid == aid.Value));
    }

    private string GetPmcRole(string? side)
    {
        return side switch
        {
            Sides.Usec => Sides.PmcUsec,
            Sides.Bear => Sides.PmcBear,
            _ => throw new FriendlyTeammateException($"Unsupported teammate side '{side}'"),
        };
    }

    private PmcData GetPlayerProfile(MongoId sessionId)
    {
        var pmc = profileHelper.GetPmcProfile(sessionId);
        if (pmc?.Info?.Side is null)
        {
            throw new FriendlyTeammateException($"Unable to resolve PMC profile for session '{sessionId}'");
        }

        return pmc;
    }

    private void EnsureNicknameIsUnique(MongoId sessionId, string nickname, int? ignoreAid = null)
    {
        var exists = FriendlyTeammateIdentityPolicy.NicknameInUse(LoadTeammates(sessionId)
            .Where(profile => !ignoreAid.HasValue || profile.Aid != ignoreAid.Value).Select(profile => profile.Info?.Nickname), nickname);

        if (exists)
        {
            throw new FriendlyTeammateException($"Teammate nickname '{nickname}' already exists");
        }
    }

    private string EnsureUniqueRecruitNickname(MongoId sessionId, string nickname)
    {
        if (!LoadTeammates(sessionId).Any(profile => string.Equals(profile.Info?.Nickname, nickname, StringComparison.OrdinalIgnoreCase)))
        {
            return nickname;
        }

        var suffix = 1;
        string candidate;
        do
        {
            candidate = $"{nickname}{suffix}";
            suffix++;
        }
        while (LoadTeammates(sessionId).Any(profile => string.Equals(profile.Info?.Nickname, candidate, StringComparison.OrdinalIgnoreCase)));

        return candidate;
    }

    private void NormalizeTeammateProfile(BotBase teammate, PmcData playerPmc)
    {
        teammate.Info ??= new CommonInfo();
        teammate.Customization ??= new CommonCustomization();
        teammate.Inventory ??= new BotBaseInventory { Items = [] };
        teammate.Stats ??= new Stats();
        teammate.Stats.Eft ??= new EftStats();
        teammate.Hideout ??= new Hideout();
        teammate.Inventory.HideoutAreaStashes ??= [];

        teammate.Info.Side = playerPmc.Info?.Side;
        teammate.Info.MemberCategory = MemberCategory.Unheard;
        teammate.Info.SelectedMemberCategory = MemberCategory.Unheard;
        teammate.Info.BannedState = playerPmc.Info?.BannedState;
        teammate.Info.BannedUntil = playerPmc.Info?.BannedUntil;
        teammate.Info.RegistrationDate = GetCurrentUnixTimestampSeconds();
        teammate.Achievements = playerPmc.Achievements;
        teammate.Stats.Eft.TotalInGameTime = 0;
        teammate.Stats.Eft.OverallCounters = new OverallCounters { Items = [] };
    }

    private static void NormalizeTeammateSkillsForCreation(BotBase teammate, PmcData playerPmc)
    {
        if (teammate?.Skills?.Common == null || playerPmc?.Skills?.Common == null)
        {
            return;
        }

        var generatedSkillProgress = teammate.Skills.Common
            .Where(skill => skill != null)
            .GroupBy(skill => skill.Id)
            .ToDictionary(group => group.Key, group => group.First().Progress);

        var playerSkillProgress = playerPmc.Skills.Common
            .Where(skill => skill != null)
            .GroupBy(skill => skill.Id)
            .ToDictionary(group => group.Key, group => group.First().Progress);

        if (playerSkillProgress.Count == 0)
        {
            return;
        }

        double playerGlobalCap = playerSkillProgress.Values.Max();

        foreach (var teammateSkill in teammate.Skills.Common)
        {
            if (teammateSkill == null)
            {
                continue;
            }

            if (!playerSkillProgress.TryGetValue(teammateSkill.Id, out var playerProgress))
            {
                teammateSkill.Progress = Math.Min(teammateSkill.Progress, playerGlobalCap);
                teammateSkill.PointsEarnedDuringSession = 0;
                continue;
            }

            teammateSkill.Progress = Math.Min(teammateSkill.Progress, playerProgress);
            teammateSkill.PointsEarnedDuringSession = 0;
        }

        ApplyRandomWeaponSpecialty(teammate.Skills.Common, playerSkillProgress, generatedSkillProgress);
    }

    private static void ApplyRandomWeaponSpecialty(
        IEnumerable<CommonSkill> teammateSkills,
        Dictionary<SkillTypes, double> playerSkillProgress,
        Dictionary<SkillTypes, double> generatedSkillProgress)
    {
        if (teammateSkills == null)
        {
            return;
        }

        var weaponSkillTypes = ResolveWeaponSkillTypes();
        if (weaponSkillTypes.Count == 0)
        {
            return;
        }

        var weaponSkills = teammateSkills
            .Where(skill => skill != null && weaponSkillTypes.Contains(skill.Id))
            .ToList();

        if (weaponSkills.Count == 0)
        {
            return;
        }

        var playerWeaponMax = weaponSkills
            .Select(skill => playerSkillProgress.TryGetValue(skill.Id, out var progress) ? progress : skill.Progress)
            .DefaultIfEmpty(0d)
            .Max();

        var specialtySkill = weaponSkills[Random.Shared.Next(weaponSkills.Count)];
        var bestOtherWeaponProgress = weaponSkills
            .Where(skill => skill != specialtySkill)
            .Select(skill => skill.Progress)
            .DefaultIfEmpty(specialtySkill.Progress)
            .Max();

        var specialtyBonus = Random.Shared.Next(125, 276);
        var specialtyCap = Math.Min(5100d, playerWeaponMax + specialtyBonus);
        var specialtyFloor = Math.Min(specialtyCap, bestOtherWeaponProgress + specialtyBonus);
        var generatedSpecialtyProgress = generatedSkillProgress.TryGetValue(specialtySkill.Id, out var generatedProgress)
            ? generatedProgress
            : specialtyFloor;

        specialtySkill.Progress = Math.Max(specialtySkill.Progress, Math.Min(generatedSpecialtyProgress, specialtyCap));
        specialtySkill.Progress = Math.Max(specialtySkill.Progress, specialtyFloor);
        specialtySkill.PointsEarnedDuringSession = 0;
    }

    private static HashSet<SkillTypes> ResolveWeaponSkillTypes()
    {
        var result = new HashSet<SkillTypes>();

        foreach (var skillName in WeaponSkillNames)
        {
            if (Enum.TryParse(skillName, ignoreCase: false, out SkillTypes skillType))
            {
                result.Add(skillType);
            }
        }

        return result;
    }

    private void ApplyFollowerProgress(BotBase teammate, FriendlyTeammateFollowerProgressRequest progressEntry)
    {
        teammate.Info ??= new CommonInfo();
        teammate.Skills ??= new Skills
        {
            Common = [],
            Mastering = [],
            Points = 0,
        };

        var gainedExperience = (int)Math.Round(progressEntry.BotExperienceSession);
        if (gainedExperience > 0)
        {
            teammate.Info.Experience += gainedExperience;
            RecalculateTeammateLevel(teammate);
        }

        CompanionPolicy(teammate)?.PrepareProfile?.Invoke(teammate);
        ApplyFollowerLifetimeProgress(teammate, progressEntry);

        if (progressEntry.Skills == null || progressEntry.Skills.Count == 0)
        {
            return;
        }

        var commonSkills = teammate.Skills.Common?.ToList() ?? [];
        foreach (var skillEntry in progressEntry.Skills)
        {
            if (!TryParseSkillType(skillEntry.Id, out var skillType))
            {
                continue;
            }

            var progress = Math.Round(skillEntry.Current + skillEntry.Progress, 2);
            var existingSkill = commonSkills.FirstOrDefault(skill => skill.Id == skillType);
            if (existingSkill != null)
            {
                existingSkill.Progress = progress;
                continue;
            }

            commonSkills.Add(new CommonSkill
            {
                Id = skillType,
                Progress = progress,
                PointsEarnedDuringSession = 0,
                LastAccess = 0,
            });
        }

        teammate.Skills.Common = commonSkills;
    }

    private static void ApplyFollowerLifetimeProgress(BotBase teammate, FriendlyTeammateFollowerProgressRequest progressEntry)
    {
        if (progressEntry.KillCount > 0)
        {
            AddOverallCounter(teammate, progressEntry.KillCount, "Kills");
        }

        if (progressEntry.RaidSeconds > 0)
        {
            EnsureTeammateEftStats(teammate);
            teammate.Stats!.Eft!.TotalInGameTime = (teammate.Stats.Eft.TotalInGameTime ?? 0) + progressEntry.RaidSeconds;
            AddOverallCounter(teammate, progressEntry.RaidSeconds, "LifeTime", "Pmc");
        }
    }

    private static void ApplyFollowerRaidOutcomeStats(BotBase teammate, bool escaped)
    {
        AddOverallCounter(teammate, 1, "Sessions", "Pmc");
        if (escaped)
        {
            AddOverallCounter(teammate, 1, "ExitStatus", "Survived", "Pmc");
            return;
        }

        AddOverallCounter(teammate, 1, "Deaths");
    }

    private static void InitializeRecruitRaidStats(BotBase teammate, int targetLevel, int? deterministicSeed = null)
    {
        EnsureTeammateEftStats(teammate);

        var rng = deterministicSeed.HasValue ? new Random(deterministicSeed.Value) : Random.Shared;
        var level = Math.Clamp(targetLevel, 1, 79);
        var sessions = Math.Max(1, (int)Math.Round(level * RandomRange(rng, 2.5d, 5.5d) + rng.Next(0, 13)));
        var survivalRate = Math.Clamp(0.25d + level * 0.0045d + RandomRange(rng, -0.08d, 0.12d), 0.18d, 0.72d);
        var survived = Math.Clamp((int)Math.Round(sessions * survivalRate), 0, sessions);
        var deaths = Math.Max(0, sessions - survived);
        var killRate = Math.Clamp(0.55d + level * 0.035d + RandomRange(rng, -0.35d, 0.65d), 0.2d, 4.25d);
        var kills = Math.Max(0, (int)Math.Round(sessions * killRate));
        var lifetimeSeconds = Math.Max(600, (long)Math.Round(sessions * RandomRange(rng, 850d, 2100d)));

        teammate.Stats!.Eft!.TotalInGameTime = lifetimeSeconds;
        teammate.Stats.Eft.OverallCounters = new OverallCounters { Items = [] };

        AddOverallCounter(teammate, sessions, "Sessions", "Pmc");
        AddOverallCounter(teammate, survived, "ExitStatus", "Survived", "Pmc");
        AddOverallCounter(teammate, deaths, "Deaths");
        AddOverallCounter(teammate, kills, "Kills");
        AddOverallCounter(teammate, lifetimeSeconds, "LifeTime", "Pmc");
    }

    private static int GetRecruitStatsSeed(FriendlyRecruitPickupCandidate candidate)
    {
        unchecked
        {
            var hash = 17;
            hash = hash * 31 + StableStringHash(candidate.ProfileId);
            hash = hash * 31 + StableStringHash(candidate.AccountId);
            hash = hash * 31 + Math.Max(1, candidate.Level);
            return hash & int.MaxValue;
        }
    }

    private static int StableStringHash(string? value)
    {
        unchecked
        {
            var hash = 23;
            foreach (var ch in value ?? string.Empty)
            {
                hash = hash * 31 + ch;
            }

            return hash;
        }
    }

    private static double RandomRange(Random rng, double min, double max)
    {
        return min + rng.NextDouble() * (max - min);
    }

    private static void AddOverallCounter(BotBase teammate, long value, params string[] key)
    {
        if (value <= 0 || key == null || key.Length == 0)
        {
            return;
        }

        EnsureTeammateEftStats(teammate);
        var counters = teammate.Stats!.Eft!.OverallCounters!;
        counters.Items ??= [];

        var existing = counters.Items.FirstOrDefault(counter => CounterKeyMatches(counter?.Key, key));
        if (existing != null)
        {
            existing.Value = (existing.Value ?? 0) + value;
            return;
        }

        counters.Items.Add(new CounterKeyValue
        {
            Key = new HashSet<string>(key, StringComparer.Ordinal),
            Value = value,
        });
    }

    private static bool CounterKeyMatches(HashSet<string>? existingKey, string[] expectedKey)
    {
        if (existingKey == null || existingKey.Count != expectedKey.Length)
        {
            return false;
        }

        foreach (var keyPart in expectedKey)
        {
            if (!existingKey.Contains(keyPart))
            {
                return false;
            }
        }

        return true;
    }

    private static void EnsureTeammateEftStats(BotBase teammate)
    {
        teammate.Stats ??= new Stats();
        teammate.Stats.Eft ??= new EftStats();
        teammate.Stats.Eft.OverallCounters ??= new OverallCounters { Items = [] };
        teammate.Stats.Eft.OverallCounters.Items ??= [];
        teammate.Stats.Eft.TotalInGameTime ??= 0;
    }

    private void ApplyPmcFollowerSkillBaseline(BotBase teammate)
    {
        teammate.Info ??= new CommonInfo();
        teammate.Skills ??= new Skills
        {
            Common = [],
            Mastering = [],
            Points = 0,
        };

        var commonSkills = teammate.Skills.Common?.ToList() ?? [];
        var botLevel = Math.Max(1, teammate.Info.Level ?? 1);

        EnsureSkillProgressFloor(commonSkills, SkillTypes.AimDrills, 4500);
        EnsureSkillProgressFloor(commonSkills, SkillTypes.Health, Math.Min(40 * botLevel, 5100));
        EnsureSkillProgressFloor(commonSkills, SkillTypes.Vitality, Math.Min(30 * botLevel, 5100));
        EnsureSkillProgressFloor(commonSkills, SkillTypes.HeavyVests, Math.Min(20 * botLevel, 5100));
        EnsureSkillProgressFloor(commonSkills, SkillTypes.LightVests, Math.Min(20 * botLevel, 5100));
        EnsureSkillProgressFloor(commonSkills, SkillTypes.StressResistance, Math.Min(20 * botLevel, 5100));

        teammate.Skills.Common = commonSkills;
    }

    private static void EnsureSkillProgressFloor(List<CommonSkill> commonSkills, SkillTypes skillType, double minimumProgress)
    {
        var skill = commonSkills.FirstOrDefault(existingSkill => existingSkill.Id == skillType);
        if (skill == null)
        {
            commonSkills.Add(new CommonSkill
            {
                Id = skillType,
                Progress = minimumProgress,
                PointsEarnedDuringSession = 0,
                LastAccess = 0,
            });

            return;
        }

        skill.Progress = Math.Max(skill.Progress, minimumProgress);
    }

    private void RecalculateTeammateLevel(BotBase teammate)
    {
        if (teammate.Info == null)
        {
            return;
        }

        var accumulatedExperience = 0;
        var experienceTable = globalTable.Configuration.Exp.Level.ExperienceTable;
        for (var i = 0; i < experienceTable.Length; i++)
        {
            accumulatedExperience += experienceTable[i].Experience;
            if (teammate.Info.Experience < accumulatedExperience)
            {
                break;
            }

            teammate.Info.Level = i + 1;
        }
    }

    private static bool TryParseSkillType(JsonElement idValue, out SkillTypes skillType)
    {
        skillType = default;

        if (idValue.ValueKind == JsonValueKind.String)
        {
            var rawValue = idValue.GetString();
            return !string.IsNullOrWhiteSpace(rawValue) && Enum.TryParse(rawValue, ignoreCase: true, out skillType);
        }

        if (idValue.ValueKind == JsonValueKind.Number && idValue.TryGetInt32(out var numericValue))
        {
            skillType = (SkillTypes)numericValue;
            return Enum.IsDefined(skillType);
        }

        return false;
    }

    private void LocalizeStartupRecoveryNotice(MongoId sessionId, FriendlyTeammateStartupRecoveryNotice notice)
    {
        if (notice?.Recovered != true)
        {
            return;
        }

        Dictionary<string, string> socialUiText = languageService.GetStringMap(sessionId, "socialUi");
        notice.Title = GetLanguageValue(socialUiText, "DuplicateProfileRecoveryTitle", DuplicateProfileRecoveryTitleFallback);

        string bodyTemplate = GetLanguageValue(
            socialUiText,
            "DuplicateProfileRecoveryBody",
            DuplicateProfileRecoveryBodyFallback);
        string names = notice.TeammateNames == null || notice.TeammateNames.Count == 0
            ? string.Empty
            : string.Join(", ", notice.TeammateNames.Where(name => !string.IsNullOrWhiteSpace(name)));

        try
        {
            notice.Message = string.Format(bodyTemplate, names);
        }
        catch
        {
            notice.Message = $"{bodyTemplate} {names}";
        }
    }

    private static string GetLanguageValue(Dictionary<string, string> values, string key, string fallback)
    {
        return values != null && values.TryGetValue(key, out string? value) && !string.IsNullOrWhiteSpace(value)
            ? value
            : fallback;
    }

    private void RecoverDuplicateTeammateItemsForSession(MongoId sessionId)
    {
        string sessionKey = settingsService.LoadSettings().GameplayMode + "/" + sessionId;
        if (duplicateRecoveryCheckedSessions.Contains(sessionKey))
        {
            return;
        }

        try
        {
            var playerPmc = GetPlayerProfile(sessionId);
            var playerItems = playerPmc.Inventory?.Items;
            if (playerItems == null || playerItems.Count == 0)
            {
                duplicateRecoveryCheckedSessions.Add(sessionKey);
                return;
            }

            string stashRootId = GetPlayerStashRootId(playerPmc);
            var playerStashIds = GetItemTreeIds(playerItems, stashRootId);
            if (playerStashIds.Count == 0)
            {
                duplicateRecoveryCheckedSessions.Add(sessionKey);
                return;
            }

            var recoveredNames = new SortedSet<string>(StringComparer.OrdinalIgnoreCase);
            int removedTotal = 0;

            foreach (var teammate in storage.ReadProfiles(sessionId))
            {
                int removedProfileItems = RecoverDuplicateTeammateProfileItems(sessionId, teammate, playerStashIds);
                int removedDefaultItems = RecoverDuplicateDefaultEquipmentItems(sessionId, teammate, playerStashIds);
                int removedForTeammate = removedProfileItems + removedDefaultItems;
                if (removedForTeammate <= 0)
                {
                    continue;
                }

                recoveredNames.Add(GetTeammateDisplayName(teammate));
                removedTotal += removedForTeammate;
            }

            if (recoveredNames.Count > 0)
            {
                startupRecoveryNotices[sessionKey] = new FriendlyTeammateStartupRecoveryNotice
                {
                    Recovered = true,
                    RemovedItemCount = removedTotal,
                    TeammateNames = recoveredNames.ToList(),
                };
                logger.Warning($"Recovered duplicate player/teammate item IDs for session '{sessionId}' by removing {removedTotal} item(s) from teammate profile(s): {string.Join(", ", recoveredNames)}.");
            }

            duplicateRecoveryCheckedSessions.Add(sessionKey);
        }
        catch (Exception ex)
        {
            logger.Warning($"Failed to run duplicate teammate item recovery for session '{sessionId}': {ex.Message}");
        }
    }

    private int RecoverDuplicateTeammateProfileItems(MongoId sessionId, BotBase teammate, HashSet<string> playerStashIds)
    {
        var items = teammate.Inventory?.Items;
        if (items == null || items.Count == 0)
        {
            return 0;
        }

        int removedCount = RemoveDuplicatePlayerStashItemTrees(
            items,
            teammate.Inventory?.Equipment?.ToString(),
            playerStashIds);
        if (removedCount <= 0)
        {
            return 0;
        }

        storage.Write(sessionId, GetTeammateDocumentKey(teammate), teammate, backupPrevious: true);
        logger.Warning($"Recovered teammate '{GetTeammateDisplayName(teammate)}' profile by removing {removedCount} duplicate player stash item(s).");
        return removedCount;
    }

    private int RecoverDuplicateDefaultEquipmentItems(MongoId sessionId, BotBase teammate, HashSet<string> playerStashIds)
    {
        string documentKey = GetDefaultEquipmentDocumentKey(teammate);
        if (!storage.Exists(sessionId, documentKey))
        {
            return 0;
        }

        List<Item>? items;
        try
        {
            items = storage.Read<List<Item>>(sessionId, documentKey);
        }
        catch (Exception ex)
        {
            logger.Warning($"{nameof(FriendlyTeammateService)}: skipped duplicate item recovery for unreadable teammate default equipment record '{documentKey}': {ex.Message}");
            return 0;
        }

        if (items == null || items.Count == 0)
        {
            return 0;
        }

        string? rootId = teammate.Inventory?.Equipment?.ToString()
            ?? items.FirstOrDefault(item => item?.Id != null)?.Id.ToString();
        int removedCount = RemoveDuplicatePlayerStashItemTrees(items, rootId, playerStashIds);
        if (removedCount <= 0)
        {
            return 0;
        }

        if (items.Count == 0)
        {
            logger.Warning($"{nameof(FriendlyTeammateService)}: skipped duplicate recovery write for teammate {GetTeammateDisplayName(teammate)} default equipment because no item remained.");
            return 0;
        }

        storage.Write(sessionId, documentKey, items, backupPrevious: true);
        logger.Warning($"Recovered teammate '{GetTeammateDisplayName(teammate)}' default equipment by removing {removedCount} duplicate player stash item(s).");
        return removedCount;
    }

    private static int RemoveDuplicatePlayerStashItemTrees(List<Item> items, string? protectedRootId, HashSet<string> playerStashIds)
    {
        if (items == null || items.Count == 0 || playerStashIds == null || playerStashIds.Count == 0)
        {
            return 0;
        }

        var duplicateRootIds = items
            .Where(item => item?.Id != null)
            .Select(item => item.Id.ToString())
            .Where(id =>
                playerStashIds.Contains(id)
                && !string.Equals(id, protectedRootId, StringComparison.OrdinalIgnoreCase))
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
        if (duplicateRootIds.Count == 0)
        {
            return 0;
        }

        var removeIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (string duplicateRootId in duplicateRootIds)
        {
            foreach (string treeId in GetItemTreeIds(items, duplicateRootId))
            {
                if (!string.Equals(treeId, protectedRootId, StringComparison.OrdinalIgnoreCase))
                {
                    removeIds.Add(treeId);
                }
            }
        }

        return items.RemoveAll(item => item?.Id != null && removeIds.Contains(item.Id.ToString()));
    }

    private void RecoverTeammateProfileIfNeeded(MongoId sessionId, BotBase teammate)
    {
        if (teammate?.Aid == null)
        {
            return;
        }

        int removedProfileItems = RecoverTeammateInventoryItems(teammate);
        if (removedProfileItems > 0)
        {
            storage.Write(sessionId, GetTeammateDocumentKey(teammate), teammate, backupPrevious: true);
            logger.Warning($"Recovered teammate '{GetTeammateDisplayName(teammate)}' profile by removing {removedProfileItems} bad item(s).");
        }

        int removedDefaultItems = RecoverDefaultEquipmentSnapshotIfNeeded(sessionId, teammate);
        int removedTotal = removedProfileItems + removedDefaultItems;
        if (removedTotal <= 0)
        {
            return;
        }

        profileRecoveryNotices[GetRecoveryNoticeKey(sessionId, teammate)] = new FriendlyTeammateProfileRecoveryNotice
        {
            Recovered = true,
            RemovedItemCount = removedTotal,
            Message = ProfileRecoveryMessage,
        };
    }

    private int RecoverTeammateInventoryItems(BotBase teammate)
    {
        if (teammate?.Inventory?.Items == null || teammate.Inventory.Items.Count == 0)
        {
            return 0;
        }

        var recoveredItems = RecoverEquipmentItems(teammate.Inventory.Items, teammate.Inventory.Equipment?.ToString(), out int removedCount);
        if (removedCount <= 0 || recoveredItems.Count == 0)
        {
            return 0;
        }

        teammate.Inventory.Items = recoveredItems;
        teammate.Inventory.Equipment = recoveredItems.First().Id;
        return removedCount;
    }

    private int RecoverDefaultEquipmentSnapshotIfNeeded(MongoId sessionId, BotBase teammate)
    {
        string documentKey = GetDefaultEquipmentDocumentKey(teammate);
        if (!storage.Exists(sessionId, documentKey))
        {
            return 0;
        }

        List<Item>? items = storage.Read<List<Item>>(sessionId, documentKey);
        if (items == null || items.Count == 0)
        {
            return 0;
        }

        Item? fallbackRoot = items.FirstOrDefault(item => item != null);
        string? rootId = teammate.Inventory != null
            ? teammate.Inventory.Equipment.ToString()
            : fallbackRoot?.Id.ToString();
        var recoveredItems = RecoverEquipmentItems(items, rootId, out int removedCount);
        if (removedCount <= 0)
        {
            return 0;
        }

        if (recoveredItems.Count == 0)
        {
            logger.Warning($"{nameof(FriendlyTeammateService)}: skipped recovery write for teammate {GetTeammateDisplayName(teammate)} default equipment because no valid root item remained.");
            return 0;
        }

        storage.Write(sessionId, documentKey, recoveredItems, backupPrevious: true);
        logger.Warning($"Recovered teammate '{GetTeammateDisplayName(teammate)}' default equipment by removing {removedCount} bad item(s).");
        return removedCount;
    }

    private List<Item> RecoverEquipmentItems(List<Item> items, string? preferredRootId, out int removedCount)
    {
        removedCount = 0;
        if (items == null || items.Count == 0)
        {
            return [];
        }

        var validById = new Dictionary<string, Item>(StringComparer.OrdinalIgnoreCase);
        foreach (var item in items)
        {
            if (item?.Id == null)
            {
                continue;
            }

            string id = item.Id.ToString();
            if (validById.ContainsKey(id) || !HasKnownTemplate(item))
            {
                continue;
            }

            validById[id] = item;
        }

        if (validById.Count == 0)
        {
            removedCount = items.Count;
            return [];
        }

        string rootId = !string.IsNullOrWhiteSpace(preferredRootId) && validById.ContainsKey(preferredRootId)
            ? preferredRootId
            : validById.Keys.First();

        var keepIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { rootId };
        bool changed;
        do
        {
            changed = false;
            foreach (var item in validById.Values)
            {
                if (item?.Id == null
                    || string.IsNullOrWhiteSpace(item.ParentId)
                    || !keepIds.Contains(item.ParentId)
                    || !keepIds.Add(item.Id.ToString()))
                {
                    continue;
                }

                changed = true;
            }
        }
        while (changed);

        var recovered = new List<Item>();
        var recoveredIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var item in items)
        {
            if (item?.Id == null)
            {
                continue;
            }

            string id = item.Id.ToString();
            if (!keepIds.Contains(id) || !validById.ContainsKey(id) || !recoveredIds.Add(id))
            {
                continue;
            }

            recovered.Add(validById[id]);
        }

        removedCount = items.Count - recovered.Count;
        return recovered;
    }

    private bool HasKnownTemplate(Item item)
    {
        if (item?.Template == null)
        {
            return false;
        }

        try
        {
            return itemHelper.GetItem(item.Template).Key;
        }
        catch
        {
            return false;
        }
    }

    private FriendlyTeammateProfileRecoveryNotice? ConsumeProfileRecoveryNotice(MongoId sessionId, BotBase teammate)
    {
        string key = GetRecoveryNoticeKey(sessionId, teammate);
        if (!profileRecoveryNotices.TryGetValue(key, out var notice))
        {
            return null;
        }

        profileRecoveryNotices.Remove(key);
        return notice;
    }

    private static string GetRecoveryNoticeKey(MongoId sessionId, BotBase teammate)
    {
        return $"{sessionId}:{teammate?.Aid?.ToString() ?? string.Empty}";
    }

    private List<BotBase> LoadTeammates(MongoId sessionId)
    {
        if (!FriendlyGameplayModeAddons.IsAvailable(settingsService.LoadSettings().GameplayMode))
            throw new FriendlyTeammateException("GameplayModeSwitchFailed");
        EnsureModeCompanions(sessionId);
        RecoverTeammateTreatment(sessionId);
        RecoverTeammateDeletion(sessionId, allowPendingDelivery: true);
        var teammates = storage.ReadProfiles(sessionId).Where(teammate =>
            storage.IsTeammateAddonAvailable(sessionId, teammate.Aid ?? 0, teammate.Info?.Settings?.Role,
                settingsService.LoadSettings().GameplayMode)).ToList();
        foreach (var teammate in teammates)
        {
            RecoverTeammateProfileIfNeeded(sessionId, teammate);
            RestoreLegacyPresetSelection(sessionId, teammate);
            if (CompanionPolicy(teammate)?.PrepareProfile?.Invoke(teammate) == true)
                SaveTeammate(sessionId, teammate);
        }

        return teammates
            .OrderBy(profile => profile.Info?.RegistrationDate ?? int.MaxValue)
            .ThenBy(profile => profile.Aid ?? int.MaxValue)
            .ToList();
    }

    private void RestoreLegacyPresetSelection(MongoId sessionId, BotBase teammate)
    {
        var settings = GetTeammateSettings(sessionId, teammate);
        if (string.Equals(settings.SelectedLoadoutId, DefaultLoadoutId, StringComparison.OrdinalIgnoreCase))
        {
            return;
        }

        // Simple could leave a free preset clone equipped. Restore the saved Default before
        // exposing inventory to profile, purchase, courier, or spawn paths, for every session.
        RestoreDefaultEquipment(sessionId, teammate);
        SaveTeammate(sessionId, teammate);
        settings.SelectedLoadoutId = DefaultLoadoutId;
        SaveTeammateSettings(sessionId, teammate, settings);
        logger.Info($"Restored legacy preset selection to Default for teammate '{teammate.Aid}'.");
    }

    private static int GetCurrentUnixTimestampSeconds()
    {
        return (int)DateTimeOffset.UtcNow.ToUnixTimeSeconds();
    }

    private BotBase FindByAccountId(MongoId sessionId, string? accountId)
    {
        if (string.IsNullOrWhiteSpace(accountId))
        {
            throw new FriendlyTeammateException("Missing teammate accountId");
        }

        if (!int.TryParse(accountId, out var aid))
        {
            throw new FriendlyTeammateException($"Invalid teammate accountId '{accountId}'");
        }

        var teammate = LoadTeammates(sessionId).FirstOrDefault(profile => profile.Aid == aid);
        return teammate ?? throw new FriendlyTeammateException($"Unable to find teammate with accountId '{accountId}'");
    }

    private bool TryFindByAccountId(MongoId sessionId, string? accountId, out BotBase? teammate)
    {
        teammate = null;
        if (string.IsNullOrWhiteSpace(accountId) || !int.TryParse(accountId, out var aid))
        {
            return false;
        }

        teammate = LoadTeammates(sessionId).FirstOrDefault(profile => profile.Aid == aid);
        return teammate != null;
    }

    private void SaveTeammate(MongoId sessionId, BotBase teammate, Dictionary<string, string>? additionalDocuments = null)
    {
        var documents = additionalDocuments == null ? new Dictionary<string, string>() : new Dictionary<string, string>(additionalDocuments);
        documents[GetTeammateDocumentKey(teammate)] = SerializeTeammate(teammate);
        storage.WriteBatch(sessionId, documents);
    }

    private string SerializeTeammate(BotBase teammate)
    {
        EnsureFollowerHasPockets(teammate);

        // Restricted/Immersive use a temporary managed secure container only on the spawn clone.
        // Do not persist generated meds/ammo, or a stale hidden container, into the teammate profile.
        // Fresh-kit companions instead retain their complete last raid kit as a viewing snapshot;
        // that snapshot is never used to equip their next raid.
        if (!IsCurrentLoadoutManagementModeExtreme() &&
            CompanionPolicy(teammate)?.GenerateEquipmentEachRaid != true && RemoveSecureContainerTree(teammate))
        {
            logger.Info($"Removed non-Realistic secure container tree before saving teammate '{teammate.Aid}'.");
        }

        PruneUnreachableEquipmentItems(teammate);

        var json = jsonUtil.Serialize(teammate, indented: true);
        if (json is null)
        {
            throw new FriendlyTeammateException("Unable to serialize teammate profile");
        }

        return json;
    }

    private static string GetTeammateDocumentKey(BotBase teammate) => $"{teammate.Aid}.json";
    private static string GetTeammateSettingsDocumentKey(BotBase teammate) => $"{teammate.Aid}-settings.json";
    private static string GetDefaultEquipmentDocumentKey(BotBase teammate) => $"{teammate.Aid}-equipment.json";

    private string NormalizeRequiredValue(string? value, string fieldName)
    {
        if (fieldName == "nickname") return FriendlyTeammateIdentityPolicy.NormalizeNickname(value);
        var normalized = value?.Trim();
        if (string.IsNullOrWhiteSpace(normalized))
        {
            throw new FriendlyTeammateException($"Missing teammate {fieldName}");
        }

        return normalized;
    }

    private int GetUniqueAccountId(MongoId sessionId)
    {
        var usedAids = new HashSet<int>(
            saveServer.GetProfiles().Values.Select(profile => profile.ProfileInfo?.Aid ?? 0).Where(aid => aid > 0)
        );

        foreach (var teammate in LoadTeammates(sessionId))
        {
            if (teammate.Aid is > 0)
            {
                usedAids.Add(teammate.Aid.Value);
            }
        }

        usedAids.UnionWith(storage.GetAllAccountIds());

        for (var attempts = 0; attempts < 1024; attempts++)
        {
            var candidateAid = hashUtil.GenerateAccountId();
            if (!usedAids.Contains(candidateAid))
            {
                return candidateAid;
            }
        }

        throw new FriendlyTeammateException("Unable to allocate a unique teammate account id");
    }

    public int GetRecruitAccountIdOrUnique(MongoId sessionId, string? accountId)
    {
        if (int.TryParse(accountId, out var aid) && aid > 0 && !IsAccountIdInUse(sessionId, aid))
        {
            return aid;
        }

        return GetUniqueAccountId(sessionId);
    }

    private bool IsAccountIdInUse(MongoId sessionId, int aid)
    {
        if (saveServer.GetProfiles().Values.Any(profile => profile.ProfileInfo?.Aid == aid))
        {
            return true;
        }

        if (LoadTeammates(sessionId).Any(teammate => teammate.Aid == aid))
        {
            return true;
        }

        return storage.GetAllAccountIds().Contains(aid);
    }

    private SearchFriendResponse ToFriendSummary(BotBase teammate)
    {
        var info = teammate.Info ?? throw new FriendlyTeammateException("Teammate profile is missing Info");
        return new SearchFriendResponse
        {
            Id = teammate.Id ?? throw new FriendlyTeammateException("Teammate profile is missing Id"),
            Aid = teammate.Aid,
            Info = new UserDialogDetails
            {
                Nickname = info.Nickname,
                Side = info.Side,
                Level = info.Level,
                MemberCategory = CompanionPolicy(teammate) != null ? info.MemberCategory ?? MemberCategory.Unheard : MemberCategory.Unheard,
                SelectedMemberCategory = CompanionPolicy(teammate) != null ? info.SelectedMemberCategory ?? info.MemberCategory ?? MemberCategory.Unheard : MemberCategory.Unheard,
            },
        };
    }

    private object ToTeammateSummary(BotBase teammate, FriendlyTeammateSettings? settings = null)
    {
        var info = teammate.Info ?? throw new FriendlyTeammateException("Teammate profile is missing Info");
        settings ??= CreateDefaultTeammateSettings();

        return new
        {
            Id = teammate.Id ?? throw new FriendlyTeammateException("Teammate profile is missing Id"),
            Aid = teammate.Aid,
            Info = new UserDialogDetails
            {
                Nickname = info.Nickname,
                Side = info.Side,
                Level = info.Level,
                MemberCategory = CompanionPolicy(teammate) != null ? info.MemberCategory ?? MemberCategory.Unheard : MemberCategory.Unheard,
                SelectedMemberCategory = CompanionPolicy(teammate) != null ? info.SelectedMemberCategory ?? info.MemberCategory ?? MemberCategory.Unheard : MemberCategory.Unheard,
            },
            AutoJoinEnabled = settings.AutoJoinEnabled,
            PinnedRoster = CompanionPolicy(teammate)?.PinnedRoster == true,
            PortraitColor = CompanionPolicy(teammate)?.PortraitColor,
            IsWounded = FriendlyTeammateRegeneration.IsWounded(teammate.Health),
            RecruitmentGearPrice = settings.RecruitmentGearPrice,
            HasProperRaidKit = HasRaidEquipmentOrGenerator(PrepareTeammateForFetch(teammate)),
        };
    }

    private UserDialogInfo ToFriendDialog(BotBase teammate)
    {
        SearchFriendResponse summary = ToFriendSummary(teammate);
        return new UserDialogInfo
        {
            Id = summary.Id,
            Aid = summary.Aid,
            Info = summary.Info,
        };
    }

    private GetOtherProfileResponse ToOtherProfileResponse(BotBase teammate)
    {
        var info = teammate.Info ?? throw new FriendlyTeammateException("Teammate profile is missing Info");
        var customization = teammate.Customization ?? new CommonCustomization();
        var inventory = teammate.Inventory ?? new BotBaseInventory { Items = [] };
        var stats = teammate.Stats ?? new Stats { Eft = new EftStats() };

        return new GetOtherProfileResponse
        {
            Id = teammate.Id,
            Aid = teammate.Aid,
            Info = new OtherProfileInfo
            {
                Nickname = info.Nickname,
                Side = info.Side,
                Experience = info.Experience,
                MemberCategory = (int)(CompanionPolicy(teammate) != null ? info.MemberCategory ?? MemberCategory.Unheard : MemberCategory.Unheard),
                ExtensionData = new() { ["SelectedMemberCategory"] = (int)(CompanionPolicy(teammate) != null
                    ? info.SelectedMemberCategory ?? info.MemberCategory ?? MemberCategory.Unheard : MemberCategory.Unheard) },
                BannedState = info.BannedState,
                BannedUntil = info.BannedUntil,
                RegistrationDate = info.RegistrationDate,
            },
            Customization = new OtherProfileCustomization
            {
                Head = customization.Head,
                Body = customization.Body,
                Feet = customization.Feet,
                Hands = customization.Hands,
                Dogtag = customization.DogTag,
                Voice = customization.Voice,
            },
            Skills = teammate.Skills,
            Equipment = new OtherProfileEquipment
            {
                Id = inventory.Equipment?.ToString(),
                Items = inventory.Items ?? [],
            },
            Achievements = teammate.Achievements,
            FavoriteItems = [],
            PmcStats = new OtherProfileStats
            {
                Eft = new OtherProfileSubStats
                {
                    TotalInGameTime = stats.Eft?.TotalInGameTime,
                    OverAllCounters = stats.Eft?.OverallCounters,
                },
            },
            ScavStats = new OtherProfileStats
            {
                Eft = new OtherProfileSubStats
                {
                    TotalInGameTime = stats.Eft?.TotalInGameTime,
                    OverAllCounters = stats.Eft?.OverallCounters,
                },
            },
            Hideout = teammate.Hideout ?? new Hideout(),
            CustomizationStash = inventory.HideoutCustomizationStashId?.ToString() ?? string.Empty,
            HideoutAreaStashes = inventory.HideoutAreaStashes ?? [],
            Items = [],
        };
    }

    private GroupCharacter ToGroupCharacter(BotBase teammate, IEnumerable<string>? playerRoutes)
    {
        // EFT checks each member's routes. Only the matchmaking snapshot follows the PMC.
        var routes = playerRoutes?.ToArray() ?? [];
        var info = teammate.Info ?? throw new FriendlyTeammateException("Teammate profile is missing Info");
        var customization = teammate.Customization ?? new CommonCustomization();
        var inventory = teammate.Inventory ?? new BotBaseInventory { Items = [] };

        return new GroupCharacter
        {
            Id = teammate.Id?.ToString(),
            Aid = teammate.Aid,
            Info = new CharacterInfo
            {
                Nickname = info.Nickname,
                SavageNickname = info.Nickname,
                Side = info.Side,
                Level = info.Level,
                MemberCategory = CompanionPolicy(teammate) != null ? info.MemberCategory ?? MemberCategory.Unheard : MemberCategory.Unheard,
                GameVersion = info.GameVersion,
                HasCoopExtension = info.HasCoopExtension,
                ExtensionData = new()
                {
                    ["SelectedMemberCategory"] = (int)(CompanionPolicy(teammate) != null
                        ? info.SelectedMemberCategory ?? info.MemberCategory ?? MemberCategory.Unheard : MemberCategory.Unheard),
                    ["UnlockedLocations"] = routes,
                },
            },
            VisualRepresentation = new PlayerVisualRepresentation
            {
                Info = new VisualInfo
                {
                    Nickname = info.Nickname,
                    Side = info.Side,
                    Level = info.Level,
                    MemberCategory = CompanionPolicy(teammate) != null ? info.MemberCategory ?? MemberCategory.Unheard : MemberCategory.Unheard,
                    GameVersion = info.GameVersion,
                    ExtensionData = new()
                    {
                        ["SelectedMemberCategory"] = (int)(CompanionPolicy(teammate) != null
                            ? info.SelectedMemberCategory ?? info.MemberCategory ?? MemberCategory.Unheard : MemberCategory.Unheard),
                        ["UnlockedLocations"] = routes,
                    },
                },
                Customization = new SPTarkov.Server.Core.Models.Eft.Match.Customization
                {
                    Head = customization.Head,
                    Body = customization.Body,
                    Feet = customization.Feet,
                    Hands = customization.Hands,
                },
                Equipment = new SPTarkov.Server.Core.Models.Eft.Match.Equipment
                {
                    Id = inventory.Equipment,
                    Items = inventory.Items ?? [],
                },
            },
            IsLeader = false,
            IsReady = true,
            LookingGroup = false,
            Region = string.Empty,
        };
    }

    private void ApplyTemporaryHealthMultiplier(BotBase teammate, double? healthMultiplier)
    {
        if (healthMultiplier is null || !double.IsFinite(healthMultiplier.Value) || healthMultiplier <= 0
            || Math.Abs(healthMultiplier.Value - 1d) < 0.0001d)
        {
            return;
        }

        var bodyParts = teammate.Health?.BodyParts;
        if (bodyParts == null)
        {
            return;
        }

        foreach (var bodyPart in bodyParts.Values)
        {
            var health = bodyPart?.Health;
            if (health?.Maximum == null)
            {
                continue;
            }

            health.Maximum *= healthMultiplier.Value;
            health.Current *= healthMultiplier.Value;
        }
    }

    private FriendlyTeammateSettings GetTeammateSettings(MongoId sessionId, BotBase teammate)
    {
        string documentKey = GetTeammateSettingsDocumentKey(teammate);
        if (!storage.Exists(sessionId, documentKey))
        {
            return CreateDefaultTeammateSettings();
        }

        FriendlyTeammateSettings? settings = storage.Read<FriendlyTeammateSettings>(sessionId, documentKey);
        FriendlyTeammateSettings loadedSettings = settings ?? CreateDefaultTeammateSettings();

        if (string.IsNullOrWhiteSpace(loadedSettings.SelectedLoadoutId))
        {
            loadedSettings.SelectedLoadoutId = DefaultLoadoutId;
        }
        loadedSettings.Aggression = NormalizeAggression(loadedSettings.Aggression);
        loadedSettings.SelfDetermination = pitTeam.Shared.SelfDeterminationPolicy.Normalize(loadedSettings.SelfDetermination);
        loadedSettings.Proficiency = NormalizeProficiency(loadedSettings.Proficiency);
        loadedSettings.CombatTactic = CompanionPolicy(teammate)?.LockCombatSettings == true ? "Rifleman" : NormalizeCombatTactic(loadedSettings.CombatTactic);
        if (teammateInsuranceService.PrunePolicies(teammate, loadedSettings))
            SaveTeammateSettings(sessionId, teammate, loadedSettings);
        return loadedSettings;
    }

    private static FriendlyTeammateSettings CreateDefaultTeammateSettings(CommonCustomization? customization = null)
    {
        var settings = new FriendlyTeammateSettings
        {
            SelectedLoadoutId = DefaultLoadoutId,
            AutoJoinEnabled = false,
            Aggression = 50f,
            Proficiency = new FriendlyTeammateProficiencySettings(),
            CombatTactic = "Rifleman",
        };

        EnsureOwnedClothing(settings, customization);
        return settings;
    }

    private static bool EnsureOwnedClothing(FriendlyTeammateSettings settings, CommonCustomization? customization)
    {
        bool changed = false;

        if (settings.OwnedBodyCustomizationIds == null)
        {
            settings.OwnedBodyCustomizationIds = [];
            changed = true;
        }

        if (settings.OwnedFeetCustomizationIds == null)
        {
            settings.OwnedFeetCustomizationIds = [];
            changed = true;
        }

        changed |= RememberOwnedCustomization(settings.OwnedBodyCustomizationIds, customization?.Body?.ToString());
        changed |= RememberOwnedCustomization(settings.OwnedFeetCustomizationIds, customization?.Feet?.ToString());
        return changed;
    }

    private static bool RememberOwnedCustomization(List<string> ownedCustomizationIds, string? customizationId)
    {
        if (string.IsNullOrWhiteSpace(customizationId)
            || ownedCustomizationIds.Any(id => string.Equals(id, customizationId, StringComparison.OrdinalIgnoreCase)))
        {
            return false;
        }

        ownedCustomizationIds.Add(customizationId);
        return true;
    }

    private void SaveTeammateSettings(MongoId sessionId, BotBase teammate, FriendlyTeammateSettings settings)
    {
        settings.AddonRequired ??= CompanionPolicy(teammate)?.AddonRequired;
        string documentKey = GetTeammateSettingsDocumentKey(teammate);
        string? json = jsonUtil.Serialize(settings, indented: true);
        if (json is null)
        {
            throw new FriendlyTeammateException("Unable to serialize teammate settings");
        }

        storage.WriteBatch(sessionId, new Dictionary<string, string> { [documentKey] = json });
    }

    private void SaveDefaultEquipmentSnapshot(
        MongoId sessionId,
        BotBase teammate,
        bool overwrite = false,
        bool includeSecureContainer = false)
    {
        teammate.Inventory ??= new BotBaseInventory { Items = [] };

        string documentKey = GetDefaultEquipmentDocumentKey(teammate);
        if (!overwrite && storage.Exists(sessionId, documentKey))
        {
            return;
        }

        var items = CreateDefaultEquipmentSnapshot(teammate, includeSecureContainer);
        string? json = jsonUtil.Serialize(items, indented: true);
        if (json is null)
        {
            throw new FriendlyTeammateException("Unable to serialize teammate default equipment");
        }

        storage.WriteBatch(sessionId, new Dictionary<string, string> { [documentKey] = json });
    }

    private List<Item> CreateDefaultEquipmentSnapshot(BotBase teammate, bool includeSecureContainer)
    {
        var items = cloner.Clone(teammate.Inventory?.Items ?? []) ?? [];
        if (!includeSecureContainer)
        {
            RemoveSecureContainerTree(items);
        }
        PruneUnreachableEquipmentItems(items, teammate.Inventory?.Equipment?.ToString());
        return items;
    }

    private void SaveTeammateWithDefaultEquipment(
        MongoId sessionId, BotBase teammate, bool includeSecureContainer, FriendlyTeammateSettings? settings = null,
        IReadOnlyDictionary<string, string>? additionalDocuments = null)
    {
        settings ??= GetTeammateSettings(sessionId, teammate);
        settings.AddonRequired ??= CompanionPolicy(teammate)?.AddonRequired;
        teammateInsuranceService.PrunePolicies(teammate, settings);
        var items = CreateDefaultEquipmentSnapshot(teammate, includeSecureContainer);
        var documents = new Dictionary<string, string>
        {
            [GetDefaultEquipmentDocumentKey(teammate)] = jsonUtil.Serialize(items)
                ?? throw new FriendlyTeammateException("Unable to serialize teammate default equipment"),
            [GetTeammateDocumentKey(teammate)] = SerializeTeammate(teammate),
        };
        if (settings != null)
        {
            documents[GetTeammateSettingsDocumentKey(teammate)] = jsonUtil.Serialize(settings)
                ?? throw new FriendlyTeammateException("Unable to serialize teammate settings");
        }
        if (additionalDocuments != null)
        {
            foreach (var document in additionalDocuments) documents.Add(document.Key, document.Value);
        }
        storage.WriteBatch(sessionId, documents);
    }

    private void RestoreDefaultEquipment(MongoId sessionId, BotBase teammate)
    {
        string documentKey = GetDefaultEquipmentDocumentKey(teammate);
        if (!storage.Exists(sessionId, documentKey))
        {
            throw new FriendlyTeammateException("Teammate default equipment snapshot is missing");
        }

        List<Item>? items = storage.Read<List<Item>>(sessionId, documentKey);
        if (items == null || items.Count == 0)
        {
            throw new FriendlyTeammateException("Unable to load teammate default equipment");
        }

        teammate.Inventory ??= new BotBaseInventory();
        teammate.Inventory.Items = cloner.Clone(items) ?? items;
        teammate.Inventory.Equipment = teammate.Inventory.Items.First().Id;
    }

    private static float NormalizeAggression(float value)
    {
        if (float.IsNaN(value) || float.IsInfinity(value))
        {
            return 50f;
        }

        return Math.Clamp(value, 0f, 100f);
    }

    private static FriendlyTeammateProficiencySettings NormalizeProficiency(
        FriendlyTeammateProficiencySettings? values)
    {
        values ??= new FriendlyTeammateProficiencySettings();
        values.VisionDistance = NormalizeProficiencyPercentage(values.VisionDistance);
        values.VisionSpeed = NormalizeProficiencyPercentage(values.VisionSpeed);
        values.Accuracy = NormalizeProficiencyPercentage(values.Accuracy);
        values.AimSpeed = (values.Accuracy + values.VisionSpeed) * 0.5f;
        return values;
    }

    private static float NormalizeProficiencyPercentage(float value)
    {
        if (float.IsNaN(value) || float.IsInfinity(value))
        {
            return 100f;
        }

        return Math.Clamp(value, 0f, 200f);
    }

    private static float GetDefaultAggressionForTactic(string tactic)
    {
        return (string.Equals(tactic, "Marksman", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(tactic, "SAINShooter", StringComparison.OrdinalIgnoreCase))
            ? 30f
            : 50f;
    }

    private static string NormalizeCombatTactic(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return "Rifleman";
        }

        return value.Trim().ToLowerInvariant() switch
        {
            "marksman" => "Marksman",
            "sainman" => "SainMan",
            "sainshooter" => "SAINShooter",
            "protector" => "Rifleman",
            "guard" => "Rifleman",
            "holder" => "Rifleman",
            "support" => "Rifleman",
            "assist" => "Rifleman",
            "rifleman" => "Rifleman",
            "balanced" => "Rifleman",
            "default" => "Rifleman",
            "pusher" => "Rifleman",
            _ => "Rifleman",
        };
    }

    private List<Item> MergeEquipmentWithPreservedSpecialItems(
        List<Item>? existingItems,
        List<Item> replacementItems,
        bool useReplacementSecureContainer = false)
    {
        if (replacementItems == null || replacementItems.Count == 0)
        {
            throw new FriendlyTeammateException("Replacement teammate equipment items are missing");
        }

        var replacementSource = replacementItems.ToList();
        if (!useReplacementSecureContainer)
        {
            RemoveSecureContainerTree(replacementSource);
        }

        MongoId rootId = replacementSource.First().Id;
        var specialItems = (existingItems ?? [])
            .Where(item => !string.IsNullOrWhiteSpace(item.SlotId))
            .Where(item =>
                item.SlotId!.Contains("Dogtag", StringComparison.OrdinalIgnoreCase)
                || (!useReplacementSecureContainer && item.SlotId.Contains("SecuredContainer", StringComparison.OrdinalIgnoreCase)))
            .Select(item => cloner.Clone(item) ?? item)
            .ToList();

        var mergedItems = replacementSource
            .Where(item =>
                string.IsNullOrWhiteSpace(item.SlotId)
                || ((useReplacementSecureContainer || !item.SlotId.Contains("SecuredContainer", StringComparison.OrdinalIgnoreCase))
                    && !item.SlotId.Contains("Dogtag", StringComparison.OrdinalIgnoreCase)))
            .ToList();

        MongoId? pocketsId = mergedItems.FirstOrDefault(item =>
            string.Equals(item.SlotId, "Pockets", StringComparison.OrdinalIgnoreCase))?.Id;

        foreach (var item in specialItems)
        {
            item.ParentId = item.SlotId != null && item.SlotId.Contains("SpecialSlot", StringComparison.OrdinalIgnoreCase)
                ? pocketsId ?? rootId
                : rootId;
            mergedItems.Add(item);
        }

        PruneUnreachableEquipmentItems(mergedItems, rootId.ToString());
        return mergedItems;
    }

    private static int PruneUnreachableEquipmentItems(BotBase teammate)
    {
        return PruneUnreachableEquipmentItems(teammate?.Inventory?.Items, teammate?.Inventory?.Equipment?.ToString());
    }

    private static int PruneUnreachableEquipmentItems(List<Item>? inventoryItems, string? preferredRootId)
    {
        if (inventoryItems == null || inventoryItems.Count == 0)
        {
            return 0;
        }

        string? rootId = !string.IsNullOrWhiteSpace(preferredRootId)
            ? preferredRootId
            : inventoryItems.FirstOrDefault(item => item?.Id != null)?.Id.ToString();
        if (string.IsNullOrWhiteSpace(rootId))
        {
            return 0;
        }

        var keepIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { rootId };
        bool foundChild = true;
        while (foundChild)
        {
            foundChild = false;
            foreach (var item in inventoryItems)
            {
                if (item?.Id == null || string.IsNullOrWhiteSpace(item.ParentId) || !keepIds.Contains(item.ParentId))
                {
                    continue;
                }

                if (keepIds.Add(item.Id.ToString()))
                {
                    foundChild = true;
                }
            }
        }

        return inventoryItems.RemoveAll(item => item?.Id == null || !keepIds.Contains(item.Id.ToString()));
    }

}
