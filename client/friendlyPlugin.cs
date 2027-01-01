using System.Text.Json;
using System.Text.Json.Serialization;
using BepInEx;
using BepInEx.Configuration;
using BepInEx.Logging;
using BepInEx.Unity.IL2CPP;
using BepInEx.Unity.IL2CPP.Utils.Collections;
using Comfort.Common;
using EFT;
using EFT.InventoryLogic;
using EFT.UI;
using HarmonyLib;
using SPTushonka.Common.Http;
using SPTushonka.Common.Utils;
using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Threading.Tasks;
using TMPro;
using UnityEngine;
using UnityEngine.AI;

using pitTeam.Modules;
using pitTeam.BigBrain;
using pitTeam.Components;
using pitTeam.Localization;
using pitTeam.Utils;
using pitTeam.Patches;

namespace pitTeam
{

    public enum CustomBotRequestType
    {
        TakeLoot = 20,
        Regroup = 30,
        OverThere = 40,
        NeedHelp = 50
    }

    public enum CustomBotDecisions
    {
        SniperSearch = 100,
        CoverToCover = 101,
        EnemySearch = 102,
        MoveToPoint = 103,
        RunToCover = 104,
        GuardToCover = 105,
        FollowBoss = 106,
        attackRetreat = 107,

        DogFight = 108,
    }

    public enum CustomPhrases
    {
        TeamStatus = 10001,
        ViewBackpack = 10002,
        SwapGear = 10003,
        GiveGear = 10004,
        TeamSplit = 10005,
        TeamCombine = 10006,
    }

    public enum CustomGestures
    {
        OverThere = 220,
    }

    public enum LoadoutManagementMode
    {
        // Preserve persisted numeric values for the remaining modes.
        Restricted = 1,
        Immersive,
        Extreme
    }

    public class LanguageOptions
    {
        public string baseSettings { get; set; }
        public string followSettings { get; set; }
        public string combatSettings { get; set; }
        public string inputSettings { get; set; }
        public string miscSettings { get; set; }
        public string testSettings { get; set; }
        public string raidSettings { get; set; }
        public string lootingSettings { get; set; }
        public string loadoutManagementSettings { get; set; }
        public string[] equipOptions { get; set; }
        public string[] tacticOptions { get; set; }

        public Dictionary<string, string> statusSound { get; set; }
        public Dictionary<string, string> enemyMarker { get; set; }
        public Dictionary<string, string> autoDisplayCombatStatus { get; set; }
        public Dictionary<string, string> autoDisplayKillMarker { get; set; }
        public Dictionary<string, string> enemyKilledDisplayTime { get; set; }
        public Dictionary<string, string> enemyKilledRetainTime { get; set; }
        public Dictionary<string, string> scanDistance { get; set; }
        public Dictionary<string, string> enemyRemember { get; set; }
        public Dictionary<string, string> enemyTracking { get; set; }
        public Dictionary<string, string> healthMultiplier { get; set; }
        public Dictionary<string, string> friendlyEncounterChance { get; set; }
        public Dictionary<string, string> friendlyScavEncounters { get; set; }
        public Dictionary<string, string> pickup { get; set; }
        public Dictionary<string, string> tieredPickup { get; set; }
        public Dictionary<string, string> maximumPickup { get; set; }
        public Dictionary<string, string> recruitPickup { get; set; }
        public Dictionary<string, string> teamEscape { get; set; }
        public Dictionary<string, string> teamEscapeUseAnyExtract { get; set; }
        public Dictionary<string, string> lootMinimumPrice { get; set; }
        public Dictionary<string, string> lootMaximumPrice { get; set; }
        public Dictionary<string, string> lootFilterFood { get; set; }
        public Dictionary<string, string> lootFilterMeds { get; set; }
        public Dictionary<string, string> lootFilterValuables { get; set; }
        public Dictionary<string, string> lootFilterWeapons { get; set; }
        public Dictionary<string, string> lootFilterGear { get; set; }

        public Dictionary<string, string> memberTactic { get; set; }
        public Dictionary<string, string> memberEquipment { get; set; }
        public Dictionary<string, string> memberName { get; set; }
        public Dictionary<string, string> memberVoice { get; set; }
        public Dictionary<string, string> memberUniformTop { get; set; }
        public Dictionary<string, string> memberUniformBottom { get; set; }

        public Dictionary<string, string> equipmentLock { get; set; }
        public Dictionary<string, string> loadoutManagement { get; set; }
        public Dictionary<string, string> loadoutManagementRestricted { get; set; }
        public Dictionary<string, string> loadoutManagementRestrictedGearMaintenance { get; set; }
        public Dictionary<string, string> loadoutManagementImmersive { get; set; }
        public Dictionary<string, string> loadoutManagementExtreme { get; set; }
        public Dictionary<string, string> npcSendMessage { get; set; }

        [JsonPropertyName("friendlyPMC")]
        public Dictionary<string, string> pitFireTeam { get; set; }
        public Dictionary<string, string> badGuy { get; set; }
        public Dictionary<string, string> factionHostilities { get; set; }
        public Dictionary<string, string> pmcArmbands { get; set; }
        public Dictionary<string, string> englishBear { get; set; }

        public Dictionary<string, string> pingSquad { get; set; }
        public Dictionary<string, string> pingRadioVolume { get; set; }
        public Dictionary<string, string> pingTime { get; set; }
        public Dictionary<string, string> statusReportHighlight { get; set; }
        public Dictionary<string, string> statusReportHighlightColor { get; set; }
        public Dictionary<string, string> statusReportHealthColoring { get; set; }
        public Dictionary<string, string> statusReportFullHealthColor { get; set; }
        public Dictionary<string, string> statusReportMediumHealthColor { get; set; }
        public Dictionary<string, string> statusReportLowHealthColor { get; set; }
        public Dictionary<string, string> statusReportAlwaysHighlight { get; set; }
        public Dictionary<string, string> statusReportShowName { get; set; }
        public Dictionary<string, string> statusReportShowDistance { get; set; }
        public Dictionary<string, string> statusReportShowHealth { get; set; }
        public Dictionary<string, string> statusReportShowTactic { get; set; }
        public Dictionary<string, string> statusReportShowCombatStatus { get; set; }
        public Dictionary<string, string> enemyContact { get; set; }
        public Dictionary<string, string> overThere { get; set; }
        public Dictionary<string, string> hideUnsupportedCommands { get; set; }
        public Dictionary<string, string> gestures { get; set; }

        public Dictionary<string, string> botStatus { get; set; }
        public Dictionary<string, string> socialUi { get; set; }

        public Dictionary<string, string> patrolRadius { get; set; }
        public Dictionary<string, string> followDistance { get; set; }
        public Dictionary<string, string> regroupRadius { get; set; }

        public Dictionary<string, string> goToDistance { get; set; }

        public Dictionary<string, string> botTeleport { get; set; }
        public Dictionary<string, string> botHeal { get; set; }

        public Dictionary<string, string> botPrefetch { get; set; }

        public Dictionary<string, string> botGrenades { get; set; }

        public Dictionary<string, string> botTalk { get; set; }
        public Dictionary<string, string> peaceMumblingChance { get; set; }

        public Dictionary<string, string> spawnPoint { get; set; }
        public Dictionary<string, string> battleRecorder { get; set; }
        public Dictionary<string, string> battleRecorderSnapshotIntervalMs { get; set; }

        // used only by BE
        public string[] returnItems { get; set; }
        public string[] scavCargoReturn { get; set; }
        public string[] scavTransitFarewell { get; set; }
        public string[] returnItemsDeath { get; set; }
        public string[] teamEscaped { get; set; }
        public string[] teamSomeEscaped { get; set; }
        public string[] friendlyEscaped { get; set; }
        public string[] deathEscapeMessages { get; set; }
        public Dictionary<string, string> deathEscape { get; set; }
        public string[] traitorKillMessages { get; set; }
        public string[] jerkKillMessages { get; set; }
    }

    internal sealed class StartupRecoveryNoticeBodyResponse<T>
    {
        public int err { get; set; }
        public string errmsg { get; set; }
        public T data { get; set; }
    }

    internal sealed class FriendlyTeammateStartupRecoveryNotice
    {
        public bool Recovered { get; set; }
        public int RemovedItemCount { get; set; }
        public List<string> TeammateNames { get; set; }
        public string Title { get; set; }
        public string Message { get; set; }
    }

    [BepInPlugin("xyz.pit.fireteam", "PitAlex-PitFireTeam", "1.2.0")]
    [BepInDependency("com.sptushonka.core", "5.x")]
    [BepInDependency("xyz.drakia.bigbrain", "2.0.0")]
    public class pitFireTeam : BasePlugin
    {
        public const string SainPluginId = "me.sol.sain";
        public const string SainAddonPluginId = "xyz.pit.fireteam.sainaddon";
        public const string SeparateHostilityPluginId = "dk.sptplugins.separatehostility";
        public const string MenuOverhaulPluginId = "com.moxopixel.menuoverhaul";
        // A release of an optional mod on a new SPT line does not qualify our existing integration.
        internal static bool LegacyOptionalModHooksEnabled { get; } =
            typeof(RequestHandler).Assembly.GetName().Version is { Major: 4, Minor: 1 };
        internal const LoadoutManagementMode DefaultLoadoutManagementMode = LoadoutManagementMode.Immersive;
        private const string StartupRecoveryNoticeRoute = "/singleplayer/pitfireteam/recovery-notice";
        private const string StartupRecoveryNoticeAckRoute = "/singleplayer/pitfireteam/recovery-notice/ack";
        private const int DefaultLootMinimumPriceRoubles = 20_000;
        private const int DefaultLootMaximumPriceRoubles = 5_000_000;
        private const int LootPriceMaximumRoubles = 99999999;

        public static bool awaken;

        internal static pitFireTeam Instance { get; private set; }

        public static LanguageOptions optionsLang;

        public static ConfigEntry<int> enemyRemember;
        public static ConfigEntry<EnemyTrackingMode> enemyTracking;

        public static ConfigEntry<int> heatlhMultiplier;
        public static ConfigEntry<int> friendlyEncounterChance;
        public static ConfigEntry<bool> friendlyScavEncounters;

        public static ConfigEntry<int> scanDistance;

        public static ConfigEntry<int> statusSound;
        public static ConfigEntry<bool> enemyMarker;
        public static ConfigEntry<bool> autoDisplayCombatStatus;
        public static ConfigEntry<bool> autoDisplayKillMarker;
        public static ConfigEntry<int> enemyKilledDisplayTime;
        public static ConfigEntry<int> enemyKilledRetainTime;
        public static ConfigEntry<bool> npcSendMessage;
        public static ConfigEntry<bool> pickupEnabled;
        public static ConfigEntry<bool> tieredPickup;
        public static ConfigEntry<int> maximumPickup;
        public static ConfigEntry<bool> recruitPickup;
        public static ConfigEntry<bool> teamEscape;
        public static ConfigEntry<bool> teamEscapeUseAnyExtract;
        public static ConfigEntry<int> lootMinimumPrice;
        public static ConfigEntry<int> lootMaximumPrice;
        public static ConfigEntry<bool> lootFilterFood;
        public static ConfigEntry<bool> lootFilterMeds;
        public static ConfigEntry<bool> lootFilterValuables;
        public static ConfigEntry<bool> lootFilterWeapons;
        public static ConfigEntry<bool> lootFilterGear;

        public static ConfigEntry<bool> pitFireTeamFLAG;
        public static ConfigEntry<bool> badGuy;
        public static ConfigEntry<bool> factionHostilities;

        public static ConfigEntry<bool> englishBear;
        public static ConfigEntry<bool> pmcArmbands;
        public static ConfigEntry<LoadoutManagementMode> loadoutManagementMode;
        public static ConfigEntry<bool> restrictedGearMaintenance;

        public static ConfigEntry<bool> botPrefetch;

        public static ConfigEntry<bool> botGrenades;

        public static ConfigEntry<int> botTalk;
        public static ConfigEntry<int> peaceMumblingChance;

        public static ConfigEntry<int> patrolRadius;
        public static ConfigEntry<int> followDistance;
        public static ConfigEntry<int> regroupRadius;

        public static ConfigEntry<int> goToDistance;

        public static ConfigEntry<bool> spawnPoint;

        public static ConfigEntry<bool> hideUnsupportedCommands;

        public static ConfigEntry<bool> battleRecorderEnabled;
        public static ConfigEntry<int> battleRecorderSnapshotIntervalMs;
        public static bool IsDebugBuild
        {
            get
            {
#if DEBUG
                return true;
#else
                return false;
#endif
            }
        }

        public static ConfigEntry<KeyboardShortcut> pingKey;
        public static ConfigEntry<int> pingRadioVolume;
        public static ConfigEntry<int> pingTime;
        public static ConfigEntry<bool> statusReportHighlight;
        public static ConfigEntry<string> statusReportHighlightColor;
        public static ConfigEntry<bool> statusReportHealthColoring;
        public static ConfigEntry<string> statusReportFullHealthColor;
        public static ConfigEntry<string> statusReportMediumHealthColor;
        public static ConfigEntry<string> statusReportLowHealthColor;
        public static ConfigEntry<bool> statusReportAlwaysHighlight;
        public static ConfigEntry<bool> statusReportShowName;
        public static ConfigEntry<bool> statusReportShowDistance;
        public static ConfigEntry<bool> statusReportShowHealth;
        public static ConfigEntry<bool> statusReportShowTactic;
        public static ConfigEntry<bool> statusReportShowCombatStatus;

        public static ConfigEntry<KeyboardShortcut> contactKey;
        public static ConfigEntry<KeyboardShortcut> overThereKey;
        public static ConfigEntry<KeyboardShortcut> teleportKey;
        public static ConfigEntry<KeyboardShortcut> healKey;

        public static TarkovApplication application;

        private static Dictionary<ConfigDefinition, string> savedConfigValues;
        private string currentLanguageCode = "en";
        private float nextLanguageCheckTime;
        private bool startupRecoveryNoticeRequested;
        private FireTeamLifecycle lifecycle;

        public static new ManualLogSource Log => ((BasePlugin)Instance).Log;

        public static bool IsSAINInstalled { get; private set; }
        public static bool IsSAINAddonInstalled { get; private set; }
        public static bool IsSeparateHostilityInstalled { get; private set; }

        public static bool IsSainManTacticAvailable => IsSAINInstalled && IsSAINAddonInstalled;
        public static bool IsSainFollowerCombatAvailable => IsSainManTacticAvailable && SainAddonBridge.HasRuntimeCallbacks;
        public static bool UseSainFollowerCombat(BotOwner? botOwner) =>
            IsSainFollowerCombatAvailable && SainAddonBridge.IsAddonTacticSelected(botOwner) && SainAddonBridge.IsCombatReady(botOwner);
        public static bool ShouldDisableSainForFollower(BotOwner? botOwner) =>
            IsSAINInstalled && !UseSainFollowerCombat(botOwner);

        public override void Load()
        {

            if (!awaken)
            {
                awaken = true;
                Instance = this;
                new Modules.Logger();
#if DEBUG
                FollowerWeaponPrimaryReadiness.RunDeterministicSelfTests();
#endif
                RefreshPluginFlags();
            }

            // initialize follower brain layers
            FollowerLayerRegistry.Init();

            var harmony = new Harmony("xyz.pit.fireteam");
            OrbitCompatibility.PatchIfInstalled(harmony);
            AILimitCompatibility.PatchIfInstalled(harmony);

            // bot patches to help with various scenarios while being a follower of the player
            new BotDefaultPlayerChancePatch().Enable();
            new BotHostilityToPlayerPatch().Enable();
            new BotHostilityToBotPatch().Enable();
            new BotGroupAddEnemyPatch().Enable();
            new BotGroupMembershipPatch().Enable();
            new BotGroupReportEnemyPatch().Enable();
            new BotGroupCalcGoalPatch().Enable();
            new BotControllerEnemyPropagationSafetyPatch().Enable();
            new PmcFriendlyFireRetaliationBridgePatch().Enable();
            new AllegianceScavTrustDamagePatch().Enable();

            new BotMemoryDamagePatch().Enable();
            new FollowerFriendlyFireDamagePatch().Enable();
            new FollowerGoalEnemyClearRetentionPatch().Enable();
            new ExUsecBrainHitPatch().Enable();

            new BotOwnerIsFolowerPatch().Enable();
            new BotOwnerManualUpdatePatch().Enable();
            new BotOwnerActivatePatch().Enable();
            new FollowerHumanPatrolChooserPatch().Enable();
            new FollowerRogueStationaryInitializationPatch().Enable();
            new SessionLoadBotsEnglishVoicePatch().Enable();
            new LootPatrolActiveLayerListPatch().Enable();
            new LootPatrolDecisionBypassPatch().Enable();
            if (IsSAINInstalled)
                new HostileNonCombatActiveLayerFilterPatch().Enable();
            new AdvAssaultTargetFollowerGuardPatch().Enable();
            new PatrolDataFollowerUpdateGuardPatch().Enable();
            new AvoidDangerFollowerGuardPatch().Enable();
            FollowerTripwireAwarenessPatch.Apply(harmony);
            new PmcBearCombatLayerSuppressionPatch().Enable();
            new PmcUsecCombatLayerSuppressionPatch().Enable();
            new PmcFlankCombatLayerSuppressionPatch().Enable();

            // Core follower actions must own BotMover.Sprint even when SAIN is installed;
            // SAIN's global sprint look-direction gate is only valid for SAIN-owned movement.
            new FollowerSprintPatch().Enable();
            new FollowerSprintStateDirectionPatch().Enable();

#if DEBUG
            new AICoreAgentUpdatePatch().Enable();
            RuntimeFailureDiagnostics.Apply(harmony);
            PeacefulFollowDiagnostics.Apply(harmony);
#endif

            // recruit/request patches
            new BotReceiverRecruitPatch().Enable();
            new FollowRequestPatch().Enable();
            new HoldRequestPatch().Enable();
            new OpenDoorRequestPatch().Enable();
            new FollowerDoorAutoClosePatch().Enable();
            new FollowerBotRequestTakePatch().Enable();
            new TeammateBackpackInspectionUpdatePatch().Enable();
            new GearSwapDraftTransactionPatch().Enable();
            new GearSwapDraftGridPatch().Enable();
            new GearSwapPanelPatch().Enable();
            new GearSwapPanelClosePatch().Enable();
            new GiveGearPanelPatch().Enable();
            new GiveGearPanelClosePatch().Enable();
            new GearSwapApplyBotTickPatch().Enable();
            new GearSwapApplyBrainTickPatch().Enable();
            new GearSwapApplyMovementPatch().Enable();
            new GearSwapApplyTriggerPatch().Enable();
            new GearSwapApplyWeaponSelectionPatch().Enable();
            new GearSwapApplyFirstAidPatch().Enable();
            new GearSwapApplySurgeryPatch().Enable();
            new GearSwapApplyStimulatorPatch().Enable();
            new GearSwapApplyShotPatch().Enable();
            new GearSwapApplyAutomaticFirePatch().Enable();
            new GearSwapApplyDamageInfoPatch().Enable();
            new GearSwapApplyExplosionArmorPatch().Enable();
            new GearSwapApplyHealthDamagePatch().Enable();
            new GearSwapApplyHealthDrainPatch().Enable();
            new GearSwapActorDeathPatch().Enable();
            new GearSwapActorDeadFallbackPatch().Enable();
            new GearSwapRaidStopPatch().Enable();
            new GearSwapBotsStopPatch().Enable();
            new GearSwapPocketSpecialSlotsPatch().Enable();
            new GearSwapArmorSlotPatch().Enable();
            new GearSwapArmorSlotUiPatch().Enable();
            new GearSwapContextPatch().Enable();
            new GearSwapExecuteInteractionPatch().Enable();
            new GearSwapDiscardPatch().Enable();
            new GearSwapModifyPatch().Enable();
            new GearSwapDestinationPatch().Enable();
            new GearSwapStackTransferPatch().Enable();
            new GearSwapWeaponUpdatePatch().Enable();
            new GearSwapHealthUsePatch().Enable();
            new GearSwapTabPatch().Enable();
            new TeammateBackpackChangedContainerPatch().Enable();
            new TeammateBackpackObserverStatePatch().Enable();
            new TeammateBackpackExaminedPatch().Enable();
            new TeammateBackpackKnownItemPatch().Enable();
            new TeammateBackpackSearchedItemPatch().Enable();
            new TeammateBackpackUnknownContentsPatch().Enable();
            new TeammateBackpackSimpleStashLabelPatch().Enable();
            new TeammateCorpseContainersPanelSearchPatch().Enable();
            new TeammateCorpseEquipmentTabSearchPatch().Enable();
            new TeammateCorpseDogtagMovePatch().Enable();
            new TeammateCorpseDogtagRemovePatch().Enable();
            new FollowerBotReceiverHardAimIgnorePatch().Enable();
            new FollowerBotReceiverTiltIgnorePatch().Enable();
            new FollowerBotReceiverPhraseIgnorePatch().Enable();
            new FollowerBotReceiverGestureIgnorePatch().Enable();
            new BotReceiverPhraseOverridePatch().Enable();


            // spawn patches
            new BotsControllerPatch().Enable();
            new BotsControllerStopPatch().Enable();
            new PmcKarmaRaidEndPatch().Enable();
            new LocalGameCleanupPatch().Enable();

            new LocalGameCreatePatch().Enable();
            new LocalBotsSpawnInitializationPatch().Enable();
            new BossSpawnWaveManagerClassPatch().Enable();

            // patch bot equipment to prevent looting companions
            new UnlootableComponentPatch().Enable();
            new ModRaidModdablePatch().Enable();

            // bot misc patches
            new BotTalkTrySayPatch().Enable();
            new BotTalkSayPatch().Enable();
            new PlayerSayFollowerTalkPatch().Enable();
            new FollowerWeaponTakenAfterDeathPatch().Enable();
            new FollowerWeaponSelectorManualUpdatePatch().Enable();
            new FollowerSupportNoAmmoMainSwitchPolicyPatch().Enable();
            new FollowerHoldLingerReloadSuppressPatch().Enable();
            new FollowerMagazineReloadStartPatch().Enable();
            new FollowerReloadStancePatch().Enable();
            new FollowerMagazineSupplyPatch().Enable();
            new FollowerCombatReloadPermissionPatch().Enable();
            new FollowerLauncherNoAmmoSwitchPatch().Enable();
            new FollowerCombatReloadFallbackSuppressPatch().Enable();
            new FollowerAimTimeProficiencyPatch().Enable();
            new FollowerAimTargetPatch().Enable();
            new FollowerShootDataSafetyPatch().Enable();
            new FollowerFirearmTriggerSafetyPatch().Enable();
            new FollowerFirearmUpdateSafetyPatch().Enable();
            new FollowerAutomaticFireSafetyPatch().Enable();
            new FollowerShootFromPlaceCrouchPatch().Enable();
            new FollowerGrenadeCooldownPatch().Enable();
            new FollowerGrenadeThrowFinishPatch().Enable();
            new FollowerGrenadeReleasePatch().Enable();
            new FollowerGrenadeSpawnPatch().Enable();
            new FollowerMedicalCancelPatch().Enable();
            new FollowerPatrolHeadLookPatch().Enable();
            new FollowerPoisonImmunityPatch().Enable();
            new FollowerHazardMovementPatch().Enable();
            new FollowerBarbedWireContactPatch().Enable();
            new FollowerLethalPoisonImmunityPatch().Enable();
            new FollowerStimulatorSelectionPatch().Enable();
            new FollowerStimulatorUsePatch().Enable();
            new FollowerFirstAidMinimumHealthPatch().Enable();
            new FollowerFirstAidFracturePatch().Enable();
            new FollowerFirstAidAttemptPatch().Enable();
            new FollowerFirstAidTimeoutPatch().Enable();
            new FollowerFirstAidTimeoutSchedulingPatch().Enable();
            new FollowerSurgeryDrawScopePatch().Enable();
            new FollowerMedicalDrawPatch().Enable();
            new FollowerSurgeryTargetPatch().Enable();
            new FollowerEnemyInfoCorrectionPatch().Enable();
            new FollowerEnemyInfoSetVisibleCorrectionPatch().Enable();
            new BulletImpactPatch().Enable();
            new FootstepSoundPatch().Enable();
            new PlayerSayPatch().Enable();
            new PlayerContactAudioFallbackPatch().Enable();
            new PlayerVoicePhraseAvailabilityInitPatch().Enable();
            new PlayerVoicePhraseAvailabilityReplacePatch().Enable();
            new PlayerKilledPatch().Enable();
            new SessionResultKillListShowPatch().Enable();
            new SessionResultKillVictimIdentificationPatch().Enable();
            new PlayerDeadFallbackPatch().Enable();
            new PlayerMakingShotPatch().Enable();
            new PlayerShotPatch().Enable();
            new AddTeammateBackButtonPatch().Enable();
            new AddTeammateSideSelectionStateClosePatch().Enable();
            new AddTeammateNicknameFieldEndEditPatch().Enable();
            new AddTeammateNicknameFieldInitPatch().Enable();
            new AddTeammateNicknameFieldStatusPatch().Enable();
            new AddTeammateNicknameValidationPatch().Enable();
            new AddTeammateNicknameValueChangedPatch().Enable();
            new AddTeammateHeadSelectionOptionsPatch().Enable();
            new AddTeammateFinishPatch().Enable();
            new TeammateProfileInputPatch().Enable();

            // AIBossPlayer class patch
            new AIDataContructPatch().Enable();

            // command/request patches
            new QuickPanelPatch().Enable();
            new FollowerLootInteractionPatch().Enable();
            new FollowerLootInteractionRefreshPatch().Enable();
            new QuickPanelHurtPhrasePatch().Enable();
            new QuickPanelUpdateBackpackInteractionPatch().Enable();
            new GestureMenuPatch().Enable();
            new CreatePhraseGroupPatch().Enable();
            new TeamSplitMenuAvailabilityPatch().Enable();
            new CreateGesturesPatch().Enable();
            new GestureCommandNamePatch().Enable();
            new GestureMenuAvailablePhrasesPatch().Enable();
            new GestureMenuCooperationVisibilityPatch().Enable();
            new GestureMenuCooperationPhrasePatch().Enable();
            new ViewBackpackQuickPanelTextPatch().Enable();
            new ViewBackpackQuickPanelItemTextPatch().Enable();
            new GesturePhraseLabelPatch().Enable();
            new PlayPhraseOrGesturePatch().Enable();
            new QuickMumbleStartViewBackpackPatch().Enable();
            new FollowerQuickInteractionDropdownPatch().Enable();
            new BotReceiverGestureOverridePatch().Enable();
            new RaidStartPatch().Enable();
            new TarkovApplicationReadyCallerPatch().Enable();
            new TarkovApplicationLocalRaidStartPatch().Enable();
            // Compatibility guard: hideout/trader-scene cleanup can null-ref while
            // the teammate flow forces the raid into local mode. Keep this narrow
            // so only that synthetic raid-start unload window is affected.
            new HideoutGameDisposeSyntheticRaidGuardPatch().Enable();
            new MatchmakerPlayerControllerClassDisbandGroupPatch().Enable();
            new MatchmakerPlayerControllerClassAbortPatch().Enable();
            new MatchMakerAcceptScreenPatch().Enable();
            new MatchMakerPlayerPreviewFollowerUiPatch().Enable();
            new ContextInteractionsPlayerRemovePatch().Enable();
            new TransitPointPatch().Enable();
            new TransitWeaponHeatVisualPatch().Enable();
            new MatchMakerSelectionLocationScreenPatch().Enable();
            new SelectSpawnPointPatch().Enable();

            new MatchmakerTimeHasComeShowPatch().Enable();
            new CompanionAcceptScreenClosePatch().Enable();
            new PartyInfoPanelEquipmentHealthPatch().Enable();
            new MenuScreenShowSquadControlPatch().Enable();
            new MenuScreenReconnectVisibilitySquadControlPatch().Enable();
            new MenuScreenMinimizedVisibilitySquadControlPatch().Enable();
            new MatchMakerSideSelectionScreenShowPatch().Enable();
            new MatchMakerSideSelectionScreenTranslateCommandPatch().Enable();
            new MatchMakerSideSelectionScreenClosePatch().Enable();
            new MainMenuControllerOpenSideSelectionGuardPatch().Enable();
            new CurrentScreenTryReturnToRootScreenPatch().Enable();
            new PlayerModelViewShowProfilePatch().Enable();
            new PlayerModelViewShowLastStatePatch().Enable();

            //new ConditionCounterPatch().Enable();

            // social / teammate management patches
            new SocialNetworkClassPatch().Enable();
            new TeammateSocialDeletionPatch().Enable();
            new TeammateChatDeletionPatch().Enable();
            new FriendListInvitePlayerPanelPatch().Enable();
            new TeammateContextMenuButtonsPatch().Enable();
            new TeammateGroupContextMenuButtonsPatch().Enable();
            new ChatInvitePlayersPanelRefreshPatch().Enable();
            new ChatCreateDialoguePanelRefreshPatch().Enable();
            new ChatFriendsRequestsPanelRefreshPatch().Enable();
            new FriendRequestProfileViewPatch().Enable();
            new FriendRequestAcceptRefreshPatch().Enable();
            new FriendRequestAcceptAllRefreshPatch().Enable();
            // new SocialNetworkClassSendPatch().Enable();
            // new QuestClassPatch().Enable();

            // set configuration manager
            SetConfiguration();
            BattleRecorder.Initialize();

            new OtherPlayerProfileScreenPatch().Enable();
            new TeammateClothingTooltipEnterPatch().Enable();
            new TeammateClothingTooltipExitPatch().Enable();
            OtherPlayerProfileScreenPatch.PatchInterfaceBackport(harmony);
            new ArmBandPreviewBodyFallbackPatch().Enable();
            new OtherPlayerProfileScreenClosePatch().Enable();
            new OtherPlayerProfileScreenPatch.TreatmentMedkitActivePatch().Enable();
            new OtherPlayerProfileScreenPatch.TreatmentMedkitSelectPatch().Enable();
            new LoadoutEditorUnloadAmmoPatch().Enable();
            new LoadoutEditorRepairContextInteractionPatch().Enable();
            new LoadoutEditorInsurancePurchasePatch().Enable();
            new FollowerInsuranceRaidIconPatch().Enable();
            new FollowerInsuranceMailClaimPatch().Enable();
            new LoadoutEditorRepairByKitPatch().Enable();
            new LoadoutEditorRepairByTraderPatch().Enable();
            new LoadoutEditorLockContextInteractionPatch().Enable();
            new LoadoutEditorLockExecuteInteractionPatch().Enable();
            new LoadoutEditorLockedContainerOpenPatch().Enable();
            new LoadoutEditorLockedItemMovePatch().Enable();
            new LoadoutEditorLockedDestinationPatch().Enable();
            new TeammateEquipmentBuildsScreenShowPatch().Enable();
            new TeammateEquipmentBuildsScreenVisualPatch().Enable();
            new TeammateEquipmentBuildsScreenSelectionPatch().Enable();
            new TeammateEquipmentBuildsMissingItemsPatch().Enable();
            new TeammateEquipmentBuildsScreenBackButtonPatch().Enable();
            new TeammateEquipmentBuildsScreenAltBackButtonPatch().Enable();
            new TeammateEquipmentBuildsScreenEscapePatch().Enable();
            new TeammateEquipmentBuildsScreenClosePatch().Enable();
            new TeammateEquipmentBuildsScreenBuyButtonPatch().Enable();
            new TeammateEquipmentBuildsSearchContextPatch().Enable();
            new TeammateEquipmentBuildsInspectButtonsPatch().Enable();
            new TeammateEquipmentBuildsListViewPatch().Enable();

            // External SAIN patches
            if (IsSAINInstalled)
            {
                // Only the legacy managed grenade planner reads HaveGrenade.
                // Native callers inline it and share its body with loading operations.
                new FollowerGrenadeAvailabilityPatch().Enable();
                SAINPatch.PatchSAINIfInstalled(harmony);
            }
            lifecycle = AddComponent<FireTeamLifecycle>();
            lifecycle.Bind(this);
            Log.LogInfo($"Core client initialized on SPT {typeof(RequestHandler).Assembly.GetName().Version?.ToString(3)}.");
        }

        internal Coroutine StartCoroutine(IEnumerator routine) =>
            lifecycle == null ? null : lifecycle.StartCoroutine(routine.WrapToIl2Cpp());

        internal void StopCoroutine(Coroutine routine)
        {
            if (lifecycle != null && routine != null)
                lifecycle.StopCoroutine(routine);
        }

        internal void Start()
        {
            RefreshPluginFlags();
            // Optional mode plugins register in Awake; all Awake calls precede Start.
            SyncServerSettings();
            if (IsSeparateHostilityInstalled && factionHostilities?.Value == true)
            {
                Log.LogWarning(
                    "Faction Hostilities is installed but will not register enemies because SeparateHostility is also installed. " +
                    "SeparateHostility keeps its broader PMC free-for-all behavior.");
            }
            StartCoroutine(ShowStartupRecoveryNoticeCoroutine());
        }

        internal void OnDestroy()
        {
            if (hideUnsupportedCommands != null)
            {
                hideUnsupportedCommands.SettingChanged -= OnHideUnsupportedCommandsChanged;
            }

            GestureMenuUnsupportedCommandVisibility.ClearTrackedMenus();
            BattleRecorder.Shutdown();
        }

        private static void RefreshPluginFlags()
        {
            IsSAINInstalled = HasPlugin(SainPluginId);
            IsSAINAddonInstalled = HasPlugin(SainAddonPluginId);
            IsSeparateHostilityInstalled = HasPlugin(SeparateHostilityPluginId);
        }

        private IEnumerator ShowStartupRecoveryNoticeCoroutine()
        {
            if (startupRecoveryNoticeRequested)
            {
                yield break;
            }

            startupRecoveryNoticeRequested = true;
            yield return null;
            yield return new WaitForSecondsRealtime(1f);

            Task<FriendlyTeammateStartupRecoveryNotice> noticeTask = Task.Run(LoadStartupRecoveryNotice);
            while (!noticeTask.IsCompleted)
            {
                yield return null;
            }

            if (noticeTask.IsFaulted)
            {
                Modules.Logger.LogInfo($"Failed to load pitFireTeam startup recovery notice: {noticeTask.Exception?.GetBaseException().Message}");
                yield break;
            }

            FriendlyTeammateStartupRecoveryNotice notice = noticeTask.Result;
            if (notice?.Recovered != true)
            {
                yield break;
            }

            string message = FormatStartupRecoveryNotice(notice);
            if (string.IsNullOrWhiteSpace(message))
            {
                yield break;
            }

            string title = FormatStartupRecoveryNoticeTitle(notice);
            float modalDeadline = Time.realtimeSinceStartup + 20f;
            while (ItemUiContext.Instance == null
                   && !MonoBehaviourSingleton<PreloaderUI>.Instantiated
                   && Time.realtimeSinceStartup < modalDeadline)
            {
                yield return null;
            }

            if (TryShowStartupRecoveryNoticeModal(title, message))
            {
                AcknowledgeStartupRecoveryNotice();
            }
        }

        private static FriendlyTeammateStartupRecoveryNotice LoadStartupRecoveryNotice()
        {
            string responseJson = RequestHandler.GetJson(StartupRecoveryNoticeRoute);
            if (string.IsNullOrWhiteSpace(responseJson))
            {
                return null;
            }

            StartupRecoveryNoticeBodyResponse<FriendlyTeammateStartupRecoveryNotice> body =
                GameJson.Deserialize<StartupRecoveryNoticeBodyResponse<FriendlyTeammateStartupRecoveryNotice>>(responseJson);
            if (body != null && body.err != 0)
            {
                throw new InvalidOperationException(body.errmsg ?? "Unknown teammate backend error");
            }

            return body?.data ?? GameJson.Deserialize<FriendlyTeammateStartupRecoveryNotice>(responseJson);
        }

        private static bool TryShowStartupRecoveryNoticeModal(string title, string message)
        {
            try
            {
                ItemUiContext itemUiContext = ItemUiContext.Instance;
                if (itemUiContext != null)
                {
                    itemUiContext.ShowMessageWindow(
                        message,
                        null,
                        null,
                        title,
                        0f,
                        true,
                        TextAlignmentOptions.Left);
                    return true;
                }

                if (MonoBehaviourSingleton<PreloaderUI>.Instantiated)
                {
                    MonoBehaviourSingleton<PreloaderUI>.Instance.ShowErrorScreen(
                        title,
                        message,
                        null);
                    return true;
                }
            }
            catch (Exception ex)
            {
                Modules.Logger.LogInfo($"Failed to show pitFireTeam startup recovery modal: {ex.Message}");
            }

            return false;
        }

        private static void AcknowledgeStartupRecoveryNotice()
        {
            Task.Run(() =>
            {
                try
                {
                    RequestHandler.GetJson(StartupRecoveryNoticeAckRoute);
                }
                catch (Exception ex)
                {
                    Modules.Logger.LogInfo($"Failed to acknowledge pitFireTeam startup recovery notice: {ex.Message}");
                }
            });
        }

        private static string FormatStartupRecoveryNoticeTitle(FriendlyTeammateStartupRecoveryNotice notice)
        {
            if (!string.IsNullOrWhiteSpace(notice?.Title))
            {
                return notice.Title;
            }

            string localized = GetSocialUiText("DuplicateProfileRecoveryTitle");
            return string.IsNullOrWhiteSpace(localized)
                ? GetSocialUiText("ProfileRecoveredTitle")
                : localized;
        }

        private static string FormatStartupRecoveryNotice(FriendlyTeammateStartupRecoveryNotice notice)
        {
            if (!string.IsNullOrWhiteSpace(notice?.Message))
            {
                return notice.Message;
            }

            var teammateNames = notice?.TeammateNames?
                .Where(name => !string.IsNullOrWhiteSpace(name))
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToList();
            if (teammateNames == null || teammateNames.Count == 0)
            {
                return null;
            }

            string template = GetSocialUiText("DuplicateProfileRecoveryBody");
            try
            {
                return string.Format(template, string.Join(", ", teammateNames));
            }
            catch
            {
                return $"{template} {string.Join(", ", teammateNames)}";
            }
        }

        public static bool ShouldUseSainRegroupRoute(BotOwner? botOwner, bool isCombatRegroupContext)
        {
            return UseSainFollowerCombat(botOwner) && isCombatRegroupContext;
        }

        public static bool ShouldSainRegroupLayerHandle(BotOwner? botOwner)
        {
            return UseSainFollowerCombat(botOwner) && botOwner?.Memory?.HaveEnemy == true;
        }

        private static bool HasPlugin(string pluginId)
        {
            if (!LegacyOptionalModHooksEnabled) return false;
            var pluginInfos = IL2CPPChainloader.Instance.Plugins;
            if (pluginInfos.ContainsKey(pluginId))
            {
                return true;
            }

            return pluginInfos.Values.Any(p =>
                p?.Metadata != null &&
                string.Equals(p.Metadata.GUID, pluginId, StringComparison.OrdinalIgnoreCase));
        }


        private void GetLanguage()
        {
            currentLanguageCode = ResolveGameLanguageCode();
            optionsLang = LoadLanguageOptions(currentLanguageCode);
        }

        internal static string GetSocialUiText(string key)
        {
            return GetDictionaryText(optionsLang?.socialUi, EmbeddedEnglishLanguageProvider.Fallback.socialUi, key);
        }

        internal static string GetGestureText(string key)
        {
            return GetDictionaryText(optionsLang?.gestures, EmbeddedEnglishLanguageProvider.Fallback.gestures, key);
        }

        internal static string GetBotStatusText(string key)
        {
            return GetDictionaryText(optionsLang?.botStatus, EmbeddedEnglishLanguageProvider.Fallback.botStatus, key);
        }

        internal static string GetTacticOptionText(int index)
        {
            string localized = GetArrayText(optionsLang?.tacticOptions, index);
            if (!string.IsNullOrWhiteSpace(localized))
            {
                return localized;
            }

            return GetArrayText(EmbeddedEnglishLanguageProvider.Fallback.tacticOptions, index) ?? string.Empty;
        }

        internal static string GetLanguageText(Func<LanguageOptions, string> selector)
        {
            string localized = GetLanguageText(optionsLang, selector);
            if (!string.IsNullOrWhiteSpace(localized))
            {
                return localized;
            }

            return GetLanguageText(EmbeddedEnglishLanguageProvider.Fallback, selector) ?? string.Empty;
        }

        private static string GetDictionaryText(Dictionary<string, string> localized, Dictionary<string, string> fallback, string key)
        {
            if (TryGetDictionaryText(localized, key, out string value)
                || TryGetDictionaryText(fallback, key, out value))
            {
                return value;
            }

            return key ?? string.Empty;
        }

        private static bool TryGetDictionaryText(Dictionary<string, string> source, string key, out string value)
        {
            value = null;
            if (source == null || string.IsNullOrWhiteSpace(key))
            {
                return false;
            }

            return source.TryGetValue(key, out value) && !string.IsNullOrWhiteSpace(value);
        }

        private static string GetArrayText(string[] values, int index)
        {
            return values != null && index >= 0 && index < values.Length && !string.IsNullOrWhiteSpace(values[index])
                ? values[index]
                : null;
        }

        private static string GetLanguageText(LanguageOptions language, Func<LanguageOptions, string> selector)
        {
            if (language == null || selector == null)
            {
                return null;
            }

            try
            {
                return selector(language);
            }
            catch
            {
                return null;
            }
        }

        private static LanguageOptions LoadLanguageOptions(string languageCode)
        {
            LanguageOptions fallback = EmbeddedEnglishLanguageProvider.Create();

            try
            {
                string embeddedEnglishJson = GameJson.Serialize(fallback);
                string requestBody = GameJson.Serialize(new { locale = languageCode, englishJson = embeddedEnglishJson });
                string responseJson = RequestHandler.PostJson("/singleplayer/pitfireteam/lang", requestBody);
                LanguageOptions loaded = GameJson.Deserialize<LanguageOptions>(responseJson);
                return ApplyLanguageFallback(loaded, fallback);
            }
            catch (Exception ex)
            {
                Modules.Logger.LogInfo($"Failed to load pitFireTeam language '{languageCode}', using English fallback: {ex.Message}");
                return fallback;
            }
        }

        private static LanguageOptions ApplyLanguageFallback(LanguageOptions loaded, LanguageOptions fallback)
        {
            loaded ??= new LanguageOptions();

            foreach (PropertyInfo property in typeof(LanguageOptions).GetProperties(BindingFlags.Instance | BindingFlags.Public))
            {
                object current = property.GetValue(loaded);
                object defaultValue = property.GetValue(fallback);

                if (current == null)
                {
                    property.SetValue(loaded, defaultValue);
                    continue;
                }

                if (current is System.Collections.IDictionary currentDictionary
                    && defaultValue is System.Collections.IDictionary defaultDictionary)
                {
                    foreach (object key in defaultDictionary.Keys)
                    {
                        if (!currentDictionary.Contains(key))
                        {
                            currentDictionary[key] = defaultDictionary[key];
                        }
                    }
                    continue;
                }

                if (current is Array currentArray && currentArray.Length == 0)
                {
                    property.SetValue(loaded, defaultValue);
                    continue;
                }

                if (current is string currentString && string.IsNullOrWhiteSpace(currentString))
                {
                    property.SetValue(loaded, defaultValue);
                }
            }

            return loaded;
        }

        private static string ResolveGameLanguageCode()
        {
            try
            {
                if (Singleton<EFT.Settings.SettingsManager>.Instantiated)
                {
                    string gameLanguage = Singleton<EFT.Settings.SettingsManager>.Instance?.Game?.Settings?.Language?.Value;
                    if (!string.IsNullOrWhiteSpace(gameLanguage))
                    {
                        return NormalizeLanguageCode(gameLanguage);
                    }
                }
            }
            catch (Exception ex)
            {
                Modules.Logger.LogInfo($"Failed to read game language setting: {ex.Message}");
            }

            return "en";
        }

        private static string NormalizeLanguageCode(string languageCode)
        {
            if (string.IsNullOrWhiteSpace(languageCode))
            {
                return "en";
            }

            string normalized = languageCode.Trim().ToLowerInvariant();
            int separatorIndex = normalized.IndexOfAny(new[] { '-', '_' });
            if (separatorIndex > 0)
            {
                normalized = normalized.Substring(0, separatorIndex);
            }

            if (normalized.StartsWith("zh") || normalized.StartsWith("ch"))
            {
                return "chs";
            }

            return normalized switch
            {
                "de" => "ge",
                _ => normalized
            };
        }

        private void CheckLanguageSettingChanged()
        {
            if (Time.realtimeSinceStartup < nextLanguageCheckTime)
            {
                return;
            }

            nextLanguageCheckTime = Time.realtimeSinceStartup + 1f;
            string observedLanguage = ResolveGameLanguageCode();
            if (string.Equals(observedLanguage, currentLanguageCode, StringComparison.OrdinalIgnoreCase))
            {
                return;
            }

            currentLanguageCode = observedLanguage;
            optionsLang = LoadLanguageOptions(currentLanguageCode);
            SquadControlMenuUi.FindInstance()?.RefreshLocalizedText();
        }
        private void ConfigSet()
        {
            Config.SaveOnConfigSet = false;

            var orphanedEntries = AccessTools.Property(typeof(ConfigFile), "OrphanedEntries").GetValue(Config) as Dictionary<ConfigDefinition, string>;
            savedConfigValues = orphanedEntries == null
                ? new Dictionary<ConfigDefinition, string>()
                : new Dictionary<ConfigDefinition, string>(orphanedEntries);

            scanDistance = Config.Bind("", "01 ScanDistance", 140, new ConfigDescription(optionsLang.scanDistance["Description"], new AcceptableValueRange<int>(50, 300), CreateConfigAttributes(-100, false, optionsLang.scanDistance)));

            patrolRadius = Config.Bind("", "02 PatrolRadius", 50, new ConfigDescription(optionsLang.patrolRadius["Description"], new AcceptableValueRange<int>(30, 100), CreateConfigAttributes(-200, false, optionsLang.patrolRadius)));

            followDistance = Config.Bind("", "02 FollowDistance", 12, new ConfigDescription(optionsLang.followDistance["Description"], new AcceptableValueRange<int>(8, 30), CreateConfigAttributes(-201, false, optionsLang.followDistance)));

            enemyRemember = Config.Bind("", "03 EnemyRemember", 20, new ConfigDescription(optionsLang.enemyRemember["Description"], new AcceptableValueRange<int>(5, 60), CreateConfigAttributes(-300, false, optionsLang.enemyRemember)));
            enemyTracking = Config.Bind("", "03 EnemyTracking", EnemyTrackingMode.Realistic, new ConfigDescription(optionsLang.enemyTracking["Description"], null, CreateConfigAttributes(-299, false, optionsLang.enemyTracking)));

            friendlyEncounterChance = Config.Bind("", "04 FriendlyEncounterChance", 30, new ConfigDescription(optionsLang.friendlyEncounterChance["Description"], new AcceptableValueRange<int>(5, 80), CreateConfigAttributes(-399, false, optionsLang.friendlyEncounterChance)));
            friendlyScavEncounters = Config.Bind("", "04 FriendlyScavEncounters", true, new ConfigDescription(optionsLang.friendlyScavEncounters["Description"], null, CreateConfigAttributes(-399, false, optionsLang.friendlyScavEncounters)));

            heatlhMultiplier = Config.Bind("", "04 HealthMultiplier", 1, new ConfigDescription(optionsLang.healthMultiplier["Description"], new AcceptableValueRange<int>(1, 10), CreateConfigAttributes(-400, false, optionsLang.healthMultiplier)));

            statusSound = Config.Bind("", "05 StatusSound", 100, new ConfigDescription(optionsLang.statusSound["Description"], new AcceptableValueRange<int>(0, 100), CreateConfigAttributes(-500, false, optionsLang.statusSound)));

            enemyMarker = Config.Bind("", "06 EnemyMarker", true, new ConfigDescription(optionsLang.enemyMarker["Description"], null, CreateConfigAttributes(-600, false, optionsLang.enemyMarker)));

            autoDisplayCombatStatus = Config.Bind(
                "",
                "06 AutoDisplayCombatStatus",
                false,
                new ConfigDescription(
                    optionsLang.autoDisplayCombatStatus["Description"],
                    null,
                    CreateConfigAttributes(-601, false, optionsLang.autoDisplayCombatStatus)));

            autoDisplayKillMarker = Config.Bind(
                "",
                "06 AutoDisplayKillMarker",
                false,
                new ConfigDescription(
                    optionsLang.autoDisplayKillMarker["Description"],
                    null,
                    CreateConfigAttributes(-602, false, optionsLang.autoDisplayKillMarker)));

            ConfigDefinition legacyEnemyKilledMarkerDefinition =
                new ConfigDefinition("", "06 EnemyKilledMarker");
            ConfigDefinition enemyKilledDisplayTimeDefinition =
                new ConfigDefinition("", "06 EnemyKilledDisplayTime");
            ConfigDefinition enemyKilledRetainTimeDefinition =
                new ConfigDefinition("", "06 EnemyKilledRetainTime");
            ConfigDefinition legacyEnemyDownTimeDefinition =
                new ConfigDefinition("", "18 EnemyDownStatusRetainTime");
            int enemyKilledRetainTimeDefault = 15;
            bool disableKilledMarkersFromLegacyToggle =
                savedConfigValues.TryGetValue(
                    legacyEnemyKilledMarkerDefinition,
                    out string legacyEnemyKilledMarker) &&
                bool.TryParse(legacyEnemyKilledMarker, out bool legacyEnemyKilledMarkerEnabled) &&
                !legacyEnemyKilledMarkerEnabled;
            bool hasEnemyKilledRetainTime =
                savedConfigValues.ContainsKey(enemyKilledRetainTimeDefinition);
            if (!hasEnemyKilledRetainTime)
            {
                string legacyRetainTime = null;
                if (savedConfigValues.TryGetValue(
                        enemyKilledDisplayTimeDefinition,
                        out string interimEnemyKilledDisplayTime))
                {
                    // This key briefly represented retention before display and retention
                    // became independent settings. Move its value to the retain-time key.
                    legacyRetainTime = interimEnemyKilledDisplayTime;
                    orphanedEntries?.Remove(enemyKilledDisplayTimeDefinition);
                }
                else
                {
                    savedConfigValues.TryGetValue(
                        legacyEnemyDownTimeDefinition,
                        out legacyRetainTime);
                }

                if (int.TryParse(legacyRetainTime, out int parsedLegacyRetainTime))
                {
                    enemyKilledRetainTimeDefault = Mathf.Clamp(parsedLegacyRetainTime, 0, 120);
                }
            }

            orphanedEntries?.Remove(legacyEnemyKilledMarkerDefinition);
            orphanedEntries?.Remove(legacyEnemyDownTimeDefinition);
            orphanedEntries?.Remove(new ConfigDefinition("", "06 EnemyMarkerAlertColor"));
            orphanedEntries?.Remove(new ConfigDefinition("", "06 EnemyMarkerVisibleColor"));

            enemyKilledDisplayTime = Config.Bind(
                enemyKilledDisplayTimeDefinition,
                10,
                new ConfigDescription(
                    optionsLang.enemyKilledDisplayTime["Description"],
                    new AcceptableValueRange<int>(1, 120),
                    CreateConfigAttributes(-603, false, optionsLang.enemyKilledDisplayTime)));

            enemyKilledRetainTime = Config.Bind(
                enemyKilledRetainTimeDefinition,
                enemyKilledRetainTimeDefault,
                new ConfigDescription(
                    optionsLang.enemyKilledRetainTime["Description"],
                    new AcceptableValueRange<int>(0, 120),
                    CreateConfigAttributes(-604, false, optionsLang.enemyKilledRetainTime)));
            if (disableKilledMarkersFromLegacyToggle)
            {
                enemyKilledRetainTime.Value = 0;
            }

            pickupEnabled = Config.Bind("", "07 Pickup", true, new ConfigDescription(optionsLang.pickup["Description"], null, CreateConfigAttributes(-700, false, optionsLang.pickup)));

            tieredPickup = Config.Bind("", "08 TieredPickup", true, new ConfigDescription(optionsLang.tieredPickup["Description"], null, CreateConfigAttributes(-800, false, optionsLang.tieredPickup)));

            maximumPickup = Config.Bind("", "09 MaximumPickup", 2, new ConfigDescription(optionsLang.maximumPickup["Description"], new AcceptableValueRange<int>(0, 10), CreateConfigAttributes(-900, false, optionsLang.maximumPickup)));

            recruitPickup = Config.Bind("", "10 RecruitPickup", true, new ConfigDescription(optionsLang.recruitPickup["Description"], null, CreateConfigAttributes(-1000, false, optionsLang.recruitPickup)));

            teamEscape = Config.Bind("", "10 TeamEscape", true, new ConfigDescription(optionsLang.teamEscape["Description"], null, CreateConfigAttributes(-1001, false, optionsLang.teamEscape)));

            teamEscapeUseAnyExtract = Config.Bind("", "10 TeamEscapeUseAnyExtract", true, new ConfigDescription(optionsLang.teamEscapeUseAnyExtract["Description"], null, CreateConfigAttributes(-1002, false, optionsLang.teamEscapeUseAnyExtract)));

            lootMinimumPrice = Config.Bind("", "10 LootMinimumPrice", DefaultLootMinimumPriceRoubles, new ConfigDescription(optionsLang.lootMinimumPrice["Description"], new AcceptableValueRange<int>(0, LootPriceMaximumRoubles), CreateConfigAttributes(-1002, false, optionsLang.lootMinimumPrice)));

            lootMaximumPrice = Config.Bind("", "10 LootMaximumPrice", DefaultLootMaximumPriceRoubles, new ConfigDescription(optionsLang.lootMaximumPrice["Description"], new AcceptableValueRange<int>(0, LootPriceMaximumRoubles), CreateConfigAttributes(-1002, false, optionsLang.lootMaximumPrice)));

            lootFilterFood = Config.Bind("", "10 LootFilterFood", false, new ConfigDescription(optionsLang.lootFilterFood["Description"], null, CreateConfigAttributes(-1002, false, optionsLang.lootFilterFood)));

            lootFilterMeds = Config.Bind("", "10 LootFilterMeds", false, new ConfigDescription(optionsLang.lootFilterMeds["Description"], null, CreateConfigAttributes(-1002, false, optionsLang.lootFilterMeds)));

            lootFilterValuables = Config.Bind("", "10 LootFilterValuables", true, new ConfigDescription(optionsLang.lootFilterValuables["Description"], null, CreateConfigAttributes(-1002, false, optionsLang.lootFilterValuables)));

            lootFilterGear = Config.Bind("", "10 LootFilterGear", false, new ConfigDescription(optionsLang.lootFilterGear["Description"], null, CreateConfigAttributes(-1002, false, optionsLang.lootFilterGear)));

            // The old Pickup Gear value controlled both weapons and wearables. Inherit it only
            // for configs that predate the split; fresh configs keep weapon pickup enabled.
            bool inheritLegacyWeaponPickupDefault =
                savedConfigValues.ContainsKey(new ConfigDefinition("", "10 LootFilterGear")) &&
                !savedConfigValues.ContainsKey(new ConfigDefinition("", "10 LootFilterWeapons"));
            bool defaultWeaponPickup =
                !inheritLegacyWeaponPickupDefault ||
                (lootFilterGear?.Value ?? true);
            lootFilterWeapons = Config.Bind("", "10 LootFilterWeapons", defaultWeaponPickup, new ConfigDescription(optionsLang.lootFilterWeapons["Description"], null, CreateConfigAttributes(-1002, false, optionsLang.lootFilterWeapons)));

            npcSendMessage = Config.Bind("", "11 NpcSendMessage", true, new ConfigDescription(optionsLang.npcSendMessage["Description"], null, CreateConfigAttributes(-1003, false, optionsLang.npcSendMessage)));

            pitFireTeamFLAG = Config.Bind("", "12 PitFireTeam", true, new ConfigDescription(optionsLang.pitFireTeam["Description"], null, CreateConfigAttributes(-1004, false, optionsLang.pitFireTeam)));

            badGuy = Config.Bind("", "13 BadGuy", false, new ConfigDescription(optionsLang.badGuy["Description"], null, CreateConfigAttributes(-1005, false, optionsLang.badGuy)));

            factionHostilities = Config.Bind("", "13 FactionHostilities", true, new ConfigDescription(optionsLang.factionHostilities["Description"], null, CreateConfigAttributes(-1005, false, optionsLang.factionHostilities)));

            englishBear = Config.Bind("", "14 EnglishBear", true, new ConfigDescription(optionsLang.englishBear["Description"], null, CreateConfigAttributes(-1006, false, optionsLang.englishBear)));

            pmcArmbands = Config.Bind("", "14 PmcArmbands", true, new ConfigDescription(optionsLang.pmcArmbands["Description"], null, CreateConfigAttributes(-1007, false, optionsLang.pmcArmbands)));
            pmcArmbands.SettingChanged += (_, _) => SyncServerSettings();

            loadoutManagementMode = Config.Bind("", "14 LoadoutManagement", DefaultLoadoutManagementMode, new ConfigDescription(optionsLang.loadoutManagement["Description"], null, CreateConfigAttributes(-1005, false, optionsLang.loadoutManagement)));
            restrictedGearMaintenance = Config.Bind("", "14 LoadoutManagementRestrictedGearMaintenance", false, new ConfigDescription(optionsLang.loadoutManagementRestrictedGearMaintenance["Description"], null, CreateConfigAttributes(-1005, false, optionsLang.loadoutManagementRestrictedGearMaintenance)));
            restrictedGearMaintenance.SettingChanged += (_, _) => SyncServerSettings();
            if (!Enum.IsDefined(typeof(LoadoutManagementMode), loadoutManagementMode.Value))
            {
                loadoutManagementMode.Value = DefaultLoadoutManagementMode;
            }

            botGrenades = Config.Bind("", "15 BotGrenades", true, new ConfigDescription(optionsLang.botGrenades["Description"], null, CreateConfigAttributes(-1005, false, optionsLang.botGrenades)));

            regroupRadius = Config.Bind("", "15 RegroupRadius", 18, new ConfigDescription(optionsLang.regroupRadius["Description"], new AcceptableValueRange<int>(10, 38), CreateConfigAttributes(-1005, false, optionsLang.regroupRadius)));

            pingKey = Config.Bind("", "16 PingSquad", new KeyboardShortcut(KeyCode.None), new ConfigDescription(optionsLang.pingSquad["Description"], null, CreateConfigAttributes(-1006, false, optionsLang.pingSquad)));

            pingRadioVolume = Config.Bind("", "17 PingRadioVolume", 50, new ConfigDescription(optionsLang.pingRadioVolume["Description"], new AcceptableValueRange<int>(0, 100), CreateConfigAttributes(-1007, false, optionsLang.pingRadioVolume)));

            pingTime = Config.Bind("", "18 PingTime", 5, new ConfigDescription(optionsLang.pingTime["Description"], new AcceptableValueRange<int>(5, 30), CreateConfigAttributes(-1008, false, optionsLang.pingTime)));

            statusReportHighlight = Config.Bind("", "18 StatusReportHighlight", true, new ConfigDescription(optionsLang.statusReportHighlight["Description"], null, CreateConfigAttributes(-1008, false, optionsLang.statusReportHighlight)));

            statusReportHighlightColor = Config.Bind("", "18 StatusReportHighlightColor", Utils.StatusReportHighlightColor.DefaultHex, new ConfigDescription(optionsLang.statusReportHighlightColor["Description"], null, CreateConfigAttributes(-1008, false, optionsLang.statusReportHighlightColor)));

            statusReportHealthColoring = Config.Bind("", "18 StatusReportHealthColoring", true, new ConfigDescription(optionsLang.statusReportHealthColoring["Description"], null, CreateConfigAttributes(-1008, false, optionsLang.statusReportHealthColoring)));

            statusReportFullHealthColor = Config.Bind("", "18 StatusReportFullHealthColor", Utils.StatusReportHighlightColor.FullHealthDefaultHex, new ConfigDescription(optionsLang.statusReportFullHealthColor["Description"], null, CreateConfigAttributes(-1008, false, optionsLang.statusReportFullHealthColor)));

            statusReportMediumHealthColor = Config.Bind("", "18 StatusReportMediumHealthColor", Utils.StatusReportHighlightColor.MediumHealthDefaultHex, new ConfigDescription(optionsLang.statusReportMediumHealthColor["Description"], null, CreateConfigAttributes(-1008, false, optionsLang.statusReportMediumHealthColor)));

            statusReportLowHealthColor = Config.Bind("", "18 StatusReportLowHealthColor", Utils.StatusReportHighlightColor.LowHealthDefaultHex, new ConfigDescription(optionsLang.statusReportLowHealthColor["Description"], null, CreateConfigAttributes(-1008, false, optionsLang.statusReportLowHealthColor)));

            statusReportAlwaysHighlight = Config.Bind("", "18 StatusReportAlwaysHighlight", false, new ConfigDescription(optionsLang.statusReportAlwaysHighlight["Description"], null, CreateConfigAttributes(-1008, false, optionsLang.statusReportAlwaysHighlight)));

            statusReportShowName = Config.Bind("", "18 StatusReportShowName", true, new ConfigDescription(optionsLang.statusReportShowName["Description"], null, CreateConfigAttributes(-1008, false, optionsLang.statusReportShowName)));

            statusReportShowDistance = Config.Bind("", "18 StatusReportShowDistance", true, new ConfigDescription(optionsLang.statusReportShowDistance["Description"], null, CreateConfigAttributes(-1008, false, optionsLang.statusReportShowDistance)));

            statusReportShowHealth = Config.Bind("", "18 StatusReportShowHealth", false, new ConfigDescription(optionsLang.statusReportShowHealth["Description"], null, CreateConfigAttributes(-1008, false, optionsLang.statusReportShowHealth)));

            statusReportShowTactic = Config.Bind("", "18 StatusReportShowTactic", false, new ConfigDescription(optionsLang.statusReportShowTactic["Description"], null, CreateConfigAttributes(-1008, false, optionsLang.statusReportShowTactic)));

            statusReportShowCombatStatus = Config.Bind("", "18 StatusReportShowCombatStatus", true, new ConfigDescription(optionsLang.statusReportShowCombatStatus["Description"], null, CreateConfigAttributes(-1008, false, optionsLang.statusReportShowCombatStatus)));

            contactKey = Config.Bind("", "19 EnemyContact", new KeyboardShortcut(KeyCode.None), new ConfigDescription(optionsLang.enemyContact["Description"], null, CreateConfigAttributes(-1009, false, optionsLang.enemyContact)));

            overThereKey = Config.Bind("", "20 OverThere", new KeyboardShortcut(KeyCode.None), new ConfigDescription(optionsLang.overThere["Description"], null, CreateConfigAttributes(-1010, false, optionsLang.overThere)));

            teleportKey = Config.Bind("", "21 BotTeleport", new KeyboardShortcut(KeyCode.None), new ConfigDescription(optionsLang.botTeleport["Description"], null, CreateConfigAttributes(-1011, false, optionsLang.botTeleport)));
            healKey = Config.Bind("", "22 BotHeal", new KeyboardShortcut(KeyCode.None), new ConfigDescription(optionsLang.botHeal["Description"], null, CreateConfigAttributes(-1012, false, optionsLang.botHeal)));

            botPrefetch = Config.Bind("", "23 BotPrefetch", true, new ConfigDescription(optionsLang.botPrefetch["Description"], null, CreateConfigAttributes(-1013, false, optionsLang.botPrefetch)));

            botTalk = Config.Bind("", "24 BotTalk", 100, new ConfigDescription(optionsLang.botTalk["Description"], new AcceptableValueRange<int>(0, 100), CreateConfigAttributes(-1014, false, optionsLang.botTalk)));
            // Preserve a disabled legacy toggle on the first load of the slider.
            if (orphanedEntries != null && orphanedEntries.Remove(new ConfigDefinition("", "24 PeaceMumbling"), out var oldMumbling) &&
                bool.TryParse(oldMumbling, out var wasEnabled) && !wasEnabled)
                orphanedEntries.TryAdd(new ConfigDefinition("", "24 PeaceMumblingChance"), "0");

            peaceMumblingChance = Config.Bind("", "24 PeaceMumblingChance", 30, new ConfigDescription(optionsLang.peaceMumblingChance["Description"], new AcceptableValueRange<int>(0, 100), CreateConfigAttributes(-1014, false, optionsLang.peaceMumblingChance)));

            spawnPoint = Config.Bind("", "25 SpawnPoint", true, new ConfigDescription(optionsLang.spawnPoint["Description"], null, CreateConfigAttributes(-1015, false, optionsLang.spawnPoint)));

            goToDistance = Config.Bind("", "26 GoToDistance", 50, new ConfigDescription(optionsLang.goToDistance["Description"], new AcceptableValueRange<int>(10, 150), CreateConfigAttributes(-1016, false, optionsLang.goToDistance)));

            hideUnsupportedCommands = Config.Bind("", "HideUnSupportedCommands", false, new ConfigDescription(optionsLang.hideUnsupportedCommands["Description"], null, CreateConfigAttributes(-1017, false, optionsLang.hideUnsupportedCommands)));
            hideUnsupportedCommands.SettingChanged += OnHideUnsupportedCommandsChanged;

            bool showBattleRecorderSettings = IsDebugBuild;
            battleRecorderEnabled = Config.Bind("Miscellaneous", "27 BattleRecorder", false, new ConfigDescription(optionsLang.battleRecorder["Description"], null, CreateConfigAttributes(-9998, showBattleRecorderSettings, optionsLang.battleRecorder)));

            battleRecorderSnapshotIntervalMs = Config.Bind("Miscellaneous", "28 BattleRecorderSnapshotIntervalMs", 200, new ConfigDescription(optionsLang.battleRecorderSnapshotIntervalMs["Description"], new AcceptableValueRange<int>(50, 1000), CreateConfigAttributes(-9999, showBattleRecorderSettings, optionsLang.battleRecorderSnapshotIntervalMs)));


            GameplayModeRuntime.Initialize(Config);
            Config.SaveOnConfigSet = true;
            Config.Save();
        }

        private void OnHideUnsupportedCommandsChanged(object sender, EventArgs e)
        {
            GestureMenuUnsupportedCommandVisibility.RefreshTrackedMenus();
        }

        internal static void SyncServerSettingsNow()
        {
            SyncServerSettings();
        }

        internal static Task SyncServerSettingsNowAsync()
        {
            return SyncServerSettingsAsync();
        }

        internal static bool IsFollowerLoadoutLootableMode()
        {
            LoadoutManagementMode mode = GameplayModeRuntime.GetEffectiveValue(loadoutManagementMode, DefaultLoadoutManagementMode);
            return mode == LoadoutManagementMode.Immersive || mode == LoadoutManagementMode.Extreme;
        }

        internal static bool IsFollowerLoadoutRealisticMode()
        {
            return GameplayModeRuntime.GetEffectiveValue(loadoutManagementMode, DefaultLoadoutManagementMode) == LoadoutManagementMode.Extreme;
        }

        internal static bool IsLootWeaponPickupEnabled()
        {
            return lootFilterWeapons?.Value ?? true;
        }

        private static void SyncServerSettings()
        {
            _ = SyncServerSettingsAsync();
        }

        private static async Task SyncServerSettingsAsync()
        {
            try { await GameplayModeRuntime.SynchronizeAsync(); }
            catch (Exception ex) { Modules.Logger.LogInfo($"Failed to sync pitFireTeam server settings: {ex.Message}"); }
        }
        private static ConfigurationManagerAttributes CreateConfigAttributes(int order, bool browsable, Dictionary<string, string> languageEntry)
        {
            string displayName = null;
            languageEntry?.TryGetValue("Name", out displayName);
            return new ConfigurationManagerAttributes
            {
                Order = order,
                Browsable = browsable,
                DispName = displayName
            };
        }
        private void _BotTeleport()
        {
            Modules.Logger.LogInfo("Followers teleport");

            if (GamePlayerOwner.MyPlayer.HealthController == null || !GamePlayerOwner.MyPlayer.HealthController.IsAlive)
            {
                return;
            }

            string id = GamePlayerOwner.MyPlayer.ProfileId;

            if (BossPlayers.Instance != null)
            {
                var followers = BossPlayers.GetFollowersByBoss(id);
                Vector3 position = GamePlayerOwner.MyPlayer.Transform.position;
                List<Vector3> reservedSpots = new List<Vector3> { position };
                int followerIndex = 0;
                foreach (var follower in followers)
                {
                    if (follower != null && follower.GetBot().HealthController.IsAlive && !follower.GetBot().DoorOpener.Interacting)
                    {
                        BotOwner bot = follower.GetBot();
                        if (!TryFindTeleportSpot(position, reservedSpots, followerIndex, out Vector3 target))
                        {
                            Modules.Logger.LogInfo($"[Teleport] No supported same-floor space for {bot.Profile.Nickname}; placement skipped.");
                            continue;
                        }
                        followerIndex++;

                        follower.BeginTeleportGrace(target);
                        bot.Mover.Stop();
                        bot.GetPlayer.Teleport(target);
                        Modules.Logger.LogInfo($"[Teleport] {bot.Profile.Nickname} player={position} target={target}");
                        reservedSpots.Add(target);
                    }
                }
            }
        }

        private static bool TryFindTeleportSpot(Vector3 playerPosition, List<Vector3> reservedSpots, int index, out Vector3 target)
        {
            target = default;
            const float minDistanceToPlayer = 2f;
            const float minDistanceBetweenFollowers = 1.6f;
            const float sampleRadius = 1.4f;
            const float baseRadius = 2.25f;
            const float ringStep = 1.4f;
            if (!NavMesh.SamplePosition(playerPosition, out NavMeshHit playerFloor, 0.65f, NavMesh.AllAreas) ||
                Mathf.Abs(playerFloor.position.y - playerPosition.y) > 0.65f) return false;

            float seedAngle = UnityEngine.Random.Range(0f, 360f);

            for (int attempt = 0; attempt < 24; attempt++)
            {
                int ring = attempt / 8;
                float radius = baseRadius + ring * ringStep;
                float angle = seedAngle + (index * 67f) + (attempt * 45f);
                float radians = angle * Mathf.Deg2Rad;
                Vector3 candidate = playerPosition + new Vector3(Mathf.Cos(radians), 0f, Mathf.Sin(radians)) * radius;

                if (NavMesh.SamplePosition(candidate, out NavMeshHit hit, sampleRadius, NavMesh.AllAreas))
                {
                    if (Mathf.Abs(hit.position.y - playerFloor.position.y) > 0.65f ||
                        NavMesh.Raycast(playerFloor.position, hit.position, out _, NavMesh.AllAreas) ||
                        !Physics.Raycast(hit.position + Vector3.up * 0.35f, Vector3.down, out RaycastHit support,
                            0.8f, LayersMaskController.HighPolyWithTerrainMask, QueryTriggerInteraction.Ignore) ||
                        Mathf.Abs(support.point.y - hit.position.y) > 0.35f ||
                        Physics.CheckCapsule(hit.position + Vector3.up * 0.4f, hit.position + Vector3.up * 1.45f,
                            0.28f, LayersMaskController.HighPolyWithTerrainMask, QueryTriggerInteraction.Ignore))
                        continue;
                    if ((hit.position - playerPosition).sqrMagnitude < minDistanceToPlayer * minDistanceToPlayer)
                    {
                        continue;
                    }

                    bool overlaps = false;
                    foreach (Vector3 spot in reservedSpots)
                    {
                        if ((hit.position - spot).sqrMagnitude < minDistanceBetweenFollowers * minDistanceBetweenFollowers)
                        {
                            overlaps = true;
                            break;
                        }
                    }
                    if (!overlaps)
                    {
                        target = hit.position;
                        return true;
                    }
                }
            }

            return false;
        }

        private void _BotHeal()
        {
            Modules.Logger.LogInfo("Followers fix heal");

            if (GamePlayerOwner.MyPlayer.HealthController == null || !GamePlayerOwner.MyPlayer.HealthController.IsAlive)
            {
                return;
            }

            string id = GamePlayerOwner.MyPlayer.ProfileId;

            if (BossPlayers.Instance != null)
            {
                var followers = BossPlayers.GetFollowersByBoss(id);

                foreach (var follower in followers)
                {
                    var bot = follower.GetBot();

                    if (follower != null && bot.HealthController.IsAlive)
                    {
                        global::pitTeam.Utils.FollowerMedical.ForceHeal(bot, clearNegativeEffects: true);
                    }
                }
            }

        }

        private void SetConfiguration()
        {
            // - get config language
            GetLanguage();
            // - set config
            ConfigSet();
            RegisterDebugConsoleCommands();
        }

        private void RegisterDebugConsoleCommands()
        {
            try
            {
                object processor = EFT.UI.ConsoleScreen.Processor;
                if (processor == null)
                {
                    Modules.Logger.LogError("ConsoleScreen.Processor not found; debug spawn commands not registered.");
                    return;
                }

                MethodInfo registerWithDescription = null;
                MethodInfo registerSimple = null;
                MethodInfo[] registerCandidates = processor.GetType().GetMethods(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
                foreach (MethodInfo method in registerCandidates)
                {
                    if (!string.Equals(method.Name, "RegisterCommand", StringComparison.Ordinal))
                    {
                        continue;
                    }

                    ParameterInfo[] parameters = method.GetParameters();
                    if (parameters.Length == 3
                        && parameters[0].ParameterType == typeof(string)
                        && parameters[1].ParameterType == typeof(Action)
                        && parameters[2].ParameterType == typeof(string))
                    {
                        registerWithDescription = method;
                    }
                    else if (parameters.Length == 2
                        && parameters[0].ParameterType == typeof(string)
                        && parameters[1].ParameterType == typeof(Action))
                    {
                        registerSimple = method;
                    }
                }

                if (registerWithDescription != null)
                {
#if DEBUG
                    RegisterDebugConsoleCommand(
                        processor,
                        registerWithDescription,
                        "fs_spawnfollower",
                        SpawnFollowerConsoleCommand,
                        "Spawn a recruited follower near the player (Debug only)");
                    Modules.Logger.LogInfo("Registered console command: fs_spawnfollower");
                    RegisterDebugConsoleCommand(
                        processor,
                        registerWithDescription,
                        "fs_spawnscavfollower",
                        SpawnScavFollowerConsoleCommand,
                        "Spawn a recruited scav near the player (Debug only)");
                    Modules.Logger.LogInfo("Registered console command: fs_spawnscavfollower");
#endif
                    RegisterDebugConsoleCommand(
                        processor,
                        registerWithDescription,
                        "fs_spawnscav",
                        SpawnScavConsoleCommand,
                        "Spawn a scav enemy at the point you are looking at");
                    Modules.Logger.LogInfo("Registered console command: fs_spawnscav");
                    return;
                }

                if (registerSimple != null)
                {
#if DEBUG
                    RegisterDebugConsoleCommand(
                        processor,
                        registerSimple,
                        "fs_spawnfollower",
                        SpawnFollowerConsoleCommand,
                        null);
                    Modules.Logger.LogInfo("Registered console command: fs_spawnfollower");
                    RegisterDebugConsoleCommand(
                        processor,
                        registerSimple,
                        "fs_spawnscavfollower",
                        SpawnScavFollowerConsoleCommand,
                        null);
                    Modules.Logger.LogInfo("Registered console command: fs_spawnscavfollower");
#endif
                    RegisterDebugConsoleCommand(
                        processor,
                        registerSimple,
                        "fs_spawnscav",
                        SpawnScavConsoleCommand,
                        null);
                    Modules.Logger.LogInfo("Registered console command: fs_spawnscav");
                    return;
                }

                Modules.Logger.LogError("RegisterCommand overload not found; debug spawn commands not registered.");
            }
            catch (Exception ex)
            {
                Modules.Logger.LogError("Failed to register debug spawn console commands");
                Modules.Logger.LogError(ex);
            }
        }

        private static void RegisterDebugConsoleCommand(
            object processor,
            MethodInfo registerMethod,
            string command,
            Action action,
            string description)
        {
            ParameterInfo[] parameters = registerMethod.GetParameters();
            if (parameters.Length == 3)
            {
                registerMethod.Invoke(processor, new object[] { command, action, description ?? string.Empty });
                return;
            }

            registerMethod.Invoke(processor, new object[] { command, action });
        }

#if DEBUG
        private static void SpawnFollowerConsoleCommand()
        {
            _ = SpawnRecruitConsoleCommandAsync("fs_spawnfollower", false);
        }

        private static void SpawnScavFollowerConsoleCommand()
        {
            _ = SpawnRecruitConsoleCommandAsync("fs_spawnscavfollower", true);
        }

        internal static EPlayerSide ResolveDebugRecruitSide(EPlayerSide playerSide, bool allegiance, bool scavFollower, bool chooseBear)
        {
            if (scavFollower) return EPlayerSide.Savage;
            return allegiance ? (chooseBear ? EPlayerSide.Bear : EPlayerSide.Usec) : playerSide;
        }

        private static async Task SpawnRecruitConsoleCommandAsync(string command, bool scavFollower)
        {
            if (!Singleton<AbstractGame>.Instantiated || Singleton<GameWorld>.Instance == null || GamePlayerOwner.MyPlayer == null)
            {
                DebugConsoleLog($"{command}: this command can only be used in-raid.", true);
                return;
            }

            Player player = GamePlayerOwner.MyPlayer;
            bool allegiance = GameplayModeRuntime.IsAllegiance;
            bool chooseBear = !scavFollower && allegiance && UnityEngine.Random.Range(0, 2) == 0;
            EPlayerSide spawnSide = ResolveDebugRecruitSide(player.Side, allegiance, scavFollower, chooseBear);

            if (BossPlayers.Instance == null)
            {
                DebugConsoleLog($"{command}: boss system is not initialized.", true);
                return;
            }

            pitAIBossPlayer boss = BossPlayers.GetBoss(player.ProfileId);
            if (boss == null)
            {
                if (BotsControllerPatch.Controller == null)
                {
                    DebugConsoleLog($"{command}: bots controller is not ready.", true);
                    return;
                }

                boss = BossPlayers.AddPlayerAsBoss(player, BotsControllerPatch.Controller);
                if (boss == null)
                {
                    DebugConsoleLog($"{command}: failed to initialize player boss.", true);
                    return;
                }
            }

            if (BotsControllerPatch.Instance == null)
            {
                DebugConsoleLog($"{command}: bots patch instance is missing.", true);
                return;
            }

            try
            {
                string spawnFailureReason = null;
                bool result = await BotsControllerPatch.Instance.SpawnDebugFollower(
                    boss,
                    spawnSide,
                    reason => spawnFailureReason = reason
                );
                if (result)
                {
                    DebugConsoleLog($"{command}: recruited follower spawn requested ({spawnSide}, mode={GameplayModeRuntime.Current}).", false);
                }
                else
                {
                    string details = string.IsNullOrEmpty(spawnFailureReason) ? "unknown reason" : spawnFailureReason;
                    DebugConsoleLog($"{command}: spawn request failed ({details}).", true);
                }
            }
            catch (Exception ex)
            {
                DebugConsoleLog($"{command}: exception: {ex.Message}", true);
                Modules.Logger.LogError(ex);
            }
        }

#endif
        private static void SpawnScavConsoleCommand()
        {
            _ = SpawnScavConsoleCommandAsync();
        }

        private static async Task SpawnScavConsoleCommandAsync()
        {
            if (!Singleton<AbstractGame>.Instantiated || Singleton<GameWorld>.Instance == null || GamePlayerOwner.MyPlayer == null)
            {
                DebugConsoleLog("fs_spawnscav: this command can only be used in-raid.", true);
                return;
            }

            if (BotsControllerPatch.Instance == null || BotsControllerPatch.Controller == null)
            {
                DebugConsoleLog("fs_spawnscav: bots controller is not ready.", true);
                return;
            }

            Player player = GamePlayerOwner.MyPlayer;
            if (!TryGetDebugScavSpawnPoint(player, out Vector3 spawnPoint, out string failureReason))
            {
                DebugConsoleLog($"fs_spawnscav: no valid spawn point ({failureReason}).", true);
                return;
            }

            try
            {
                string spawnFailureReason = null;
                bool result = await BotsControllerPatch.Instance.SpawnDebugScavEnemy(
                    spawnPoint,
                    reason => spawnFailureReason = reason);

                if (result)
                {
                    DebugConsoleLog($"fs_spawnscav: spawn requested at {FormatVector(spawnPoint)}.", false);
                }
                else
                {
                    string details = string.IsNullOrEmpty(spawnFailureReason) ? "unknown reason" : spawnFailureReason;
                    DebugConsoleLog($"fs_spawnscav: spawn request failed ({details}).", true);
                }
            }
            catch (Exception ex)
            {
                DebugConsoleLog($"fs_spawnscav: exception: {ex.Message}", true);
                Modules.Logger.LogError(ex);
            }
        }

        private static bool TryGetDebugScavSpawnPoint(Player player, out Vector3 spawnPoint, out string failureReason)
        {
            const float maxRayDistance = 150f;
            const float fallbackForwardDistance = 25f;
            float[] sampleRadii = { 1.5f, 3f, 6f, 10f };

            spawnPoint = Vector3.zero;
            failureReason = string.Empty;
            if (player == null)
            {
                failureReason = "player null";
                return false;
            }

            Vector3 rayOrigin = player.PlayerBones?.WeaponRoot?.position ?? (player.Position + Vector3.up * 1.5f);
            Vector3 rayDirection = player.LookDirection.sqrMagnitude > 0.001f
                ? player.LookDirection.normalized
                : player.Transform.forward;

            Vector3 rawTarget;
            if (Physics.Raycast(rayOrigin, rayDirection, out RaycastHit hit, maxRayDistance, LayersMaskController.HighPolyWithTerrainMask))
            {
                rawTarget = hit.point;
            }
            else
            {
                Vector3 flatDirection = rayDirection;
                flatDirection.y = 0f;
                if (flatDirection.sqrMagnitude <= 0.001f)
                {
                    flatDirection = player.Transform.forward;
                    flatDirection.y = 0f;
                }

                rawTarget = player.Position + flatDirection.normalized * fallbackForwardDistance;
            }

            foreach (float radius in sampleRadii)
            {
                if (NavMesh.SamplePosition(rawTarget, out NavMeshHit navHit, radius, NavMesh.AllAreas))
                {
                    spawnPoint = navHit.position;
                    return true;
                }
            }

            failureReason = "look target is not near navmesh";
            return false;
        }

        private static string FormatVector(Vector3 value)
        {
            return $"{value.x:0.0},{value.y:0.0},{value.z:0.0}";
        }

        private static void DebugConsoleLog(string message, bool isError)
        {
            try
            {
                Type consoleType = AccessTools.TypeByName("EFT.UI.ConsoleScreen")
                    ?? AccessTools.TypeByName("ConsoleScreen");
                if (consoleType != null)
                {
                    MethodInfo logMethod = AccessTools.Method(consoleType, isError ? "LogError" : "Log", new[] { typeof(string) });
                    logMethod?.Invoke(null, new object[] { message });
                }
            }
            catch
            {
                // ignore console reflection errors
            }

            if (isError) Modules.Logger.LogError(message);
            else Modules.Logger.LogInfo(message);
        }

        internal void Update()
        {
            CheckLanguageSettingChanged();

            GameWorld gameWorld = Singleton<GameWorld>.Instance;
            if (gameWorld == null)
            {
                return;
            }

            if (GamePlayerOwner.MyPlayer == null || GamePlayerOwner.MyPlayer.HealthController == null || !GamePlayerOwner.MyPlayer.HealthController.IsAlive)
            {
                return;
            }

            if (pingKey.Value.IsUp() || contactKey.Value.IsUp() || overThereKey.Value.IsUp())
            {

                string id = GamePlayerOwner.MyPlayer.ProfileId;

                if (BossPlayers.Instance != null && PingTeamates.Instance != null)
                {
                    var boss = BossPlayers.Instance.GetBossPlayer(id);
                    if (boss != null)
                    {
                        if (pingKey.Value.IsUp())
                            boss.PhraseSaid(new GlobalEventDispatcher.PhraseDelegateInfo
                            {
                                phrase = (EPhraseTrigger)CustomPhrases.TeamStatus,
                                PlayerRequester = boss.realPlayer
                            });
                        else if (overThereKey.Value.IsUp())
                            BossGestureCommandRouter.TryPlayOverThereGesture(boss.realPlayer);
                        else
                            boss.realPlayer.Say(EPhraseTrigger.OnRepeatedContact, true);
                    }
                }
            }

            else if (teleportKey.Value.IsUp())
            {
                _BotTeleport();
            }

            else if (GameplayModeRuntime.GetEffectiveValue(healKey).IsUp())
            {
                _BotHeal();
            }

        }
    }

    public sealed class FireTeamLifecycle : MonoBehaviour
    {
        private pitFireTeam owner;

        public FireTeamLifecycle(IntPtr pointer) : base(pointer) { }

        [Il2CppInterop.Runtime.Attributes.HideFromIl2Cpp]
        internal void Bind(pitFireTeam plugin) => owner = plugin;

        private void Start() => owner?.Start();

        private void Update() => owner?.Update();

        private void OnDestroy()
        {
            var plugin = owner;
            owner = null;
            plugin?.OnDestroy();
        }
    }
}
