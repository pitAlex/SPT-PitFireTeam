using System.Text.Json;
using System.Text.Json.Serialization;
using BepInEx;
using BepInEx.Configuration;
using BepInEx.Unity.IL2CPP.Configuration;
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
using SPTushonka.Reflection.Patching;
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

        // SPT 5 aborts the whole plugin when a ModulePatch throws while it is being enabled,
        // so one renamed game method used to hide every other feature behind it. Each patch is
        // enabled defensively here and the ones that could not bind are reported in the log.
        internal static readonly List<string> UnboundPatches = new List<string>();

        private static readonly MethodInfo ModulePatchTargetResolver = typeof(ModulePatch)
            .GetMethod("GetTargetMethod", BindingFlags.Instance | BindingFlags.NonPublic);

        private static void EnablePatch(ModulePatch patch)
        {
            if (patch == null) return;

            string name = patch.GetType().Name;
            try
            {
                object resolved = ModulePatchTargetResolver?.Invoke(patch, null);
                if (resolved == null)
                {
                    UnboundPatches.Add(name);
                    Log.LogWarning($"[FireTeam] patch {name} skipped: target method does not exist in this EFT/SPT build.");
                    return;
                }

                patch.Enable();
            }
            catch (Exception ex)
            {
                UnboundPatches.Add(name);
                Log.LogWarning($"[FireTeam] patch {name} could not be enabled: {ex.GetBaseException().Message}");
            }
        }

        public override void Load()
        {
            try
            {
                LoadPatches();
            }
            catch (Exception ex)
            {
                // Never let an initialization failure take the whole plugin down: the mod
                // would be disabled and the main menu would lose the "My Squad" entry.
                Log.LogError($"[FireTeam] plugin initialization failed: {ex}");
            }
        }

        private void LoadPatches()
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

            // bot patches to help with various scenarios while being a follower of the player
            EnablePatch(new BotDefaultPlayerChancePatch());
            EnablePatch(new BotHostilityToPlayerPatch());
            EnablePatch(new BotHostilityToBotPatch());
            EnablePatch(new BotGroupAddEnemyPatch());
            EnablePatch(new BotGroupMembershipPatch());
            EnablePatch(new BotGroupReportEnemyPatch());
            EnablePatch(new BotGroupCalcGoalPatch());
            EnablePatch(new BotControllerEnemyPropagationSafetyPatch());
            EnablePatch(new PmcFriendlyFireRetaliationBridgePatch());
            EnablePatch(new AllegianceScavTrustDamagePatch());

            EnablePatch(new BotMemoryDamagePatch());
            EnablePatch(new FollowerFriendlyFireDamagePatch());
            EnablePatch(new FollowerGoalEnemyClearRetentionPatch());
            EnablePatch(new ExUsecBrainHitPatch());

            EnablePatch(new BotOwnerIsFolowerPatch());
            EnablePatch(new BotOwnerManualUpdatePatch());
            EnablePatch(new BotOwnerActivatePatch());
            EnablePatch(new FollowerFoundInRaidPatch());
            EnablePatch(new FollowerHumanPatrolChooserPatch());
            EnablePatch(new FollowerNativeBrainActivationPatch());
            EnablePatch(new FollowerRogueStationaryInitializationPatch());
            EnablePatch(new SessionLoadBotsEnglishVoicePatch());
            EnablePatch(new LootPatrolActiveLayerListPatch());
            EnablePatch(new LootPatrolDecisionBypassPatch());
            if (IsSAINInstalled)
                EnablePatch(new HostileNonCombatActiveLayerFilterPatch());
            EnablePatch(new AdvAssaultTargetFollowerGuardPatch());
            EnablePatch(new PatrolDataFollowerUpdateGuardPatch());
            EnablePatch(new AvoidDangerFollowerGuardPatch());
            EnablePatch(new FollowerTripwireCollisionPatch());
            EnablePatch(new FollowerTripwireActivationPatch());
            EnablePatch(new FollowerTripwirePinSoundPatch());
            EnablePatch(new FollowerTripwireKnownGrenadePatch());
            EnablePatch(new FollowerNightVisionActivatePatch());
            EnablePatch(new FollowerNightVisionOnPatch());
            EnablePatch(new FollowerNightVisionOffPatch());
            EnablePatch(new PmcBearCombatLayerSuppressionPatch());
            EnablePatch(new PmcUsecCombatLayerSuppressionPatch());
            EnablePatch(new PmcFlankCombatLayerSuppressionPatch());

            // Core follower actions must own BotMover.Sprint even when SAIN is installed;
            // SAIN's global sprint look-direction gate is only valid for SAIN-owned movement.
            EnablePatch(new FollowerSprintPatch());
            EnablePatch(new FollowerSprintStateDirectionPatch());

            // EFT 5.0 movement diagnostics: the mover table of every bot, who applies the
            // movement of a follower and which member breaks the navmesh placement.
            EnablePatch(new FollowerMoverMotionPatch());
            EnablePatch(new FollowerMoverSetPositionPatch());
            EnablePatch(new FollowerMoverGoToPointPatch());
            EnablePatch(new FollowerPlayerDamageDiagnostics());

#if DEBUG
            EnablePatch(new AICoreAgentUpdatePatch());
            RuntimeFailureDiagnostics.Apply(harmony);
            PeacefulFollowDiagnostics.Apply(harmony);
#endif

            // recruit/request patches
            EnablePatch(new BotReceiverRecruitPatch());
            EnablePatch(new FollowRequestPatch());
            EnablePatch(new HoldRequestPatch());
            EnablePatch(new OpenDoorRequestPatch());
            EnablePatch(new FollowerDoorAutoClosePatch());
            EnablePatch(new FollowerBotRequestTakePatch());
            EnablePatch(new TeammateBackpackInspectionUpdatePatch());
            EnablePatch(new GearSwapDraftTransactionPatch());
            EnablePatch(new GearSwapDraftGridPatch());
            EnablePatch(new GearSwapPanelPatch());
            EnablePatch(new GearSwapPanelClosePatch());
            EnablePatch(new GiveGearPanelPatch());
            EnablePatch(new GiveGearPanelClosePatch());
            EnablePatch(new GearSwapApplyBotTickPatch());
            EnablePatch(new GearSwapApplyBrainTickPatch());
            EnablePatch(new GearSwapApplyMovementPatch());
            EnablePatch(new GearSwapApplyTriggerPatch());
            EnablePatch(new GearSwapApplyWeaponSelectionPatch());
            EnablePatch(new GearSwapApplyFirstAidPatch());
            EnablePatch(new GearSwapApplySurgeryPatch());
            EnablePatch(new GearSwapApplyStimulatorPatch());
            EnablePatch(new GearSwapApplyShotPatch());
            EnablePatch(new GearSwapApplyAutomaticFirePatch());
            EnablePatch(new GearSwapApplyDamageInfoPatch());
            EnablePatch(new GearSwapApplyExplosionArmorPatch());
            EnablePatch(new GearSwapApplyHealthDamagePatch());
            EnablePatch(new GearSwapApplyHealthDrainPatch());
            EnablePatch(new GearSwapActorDeathPatch());
            EnablePatch(new GearSwapActorDeadFallbackPatch());
            EnablePatch(new GearSwapRaidStopPatch());
            EnablePatch(new GearSwapBotsStopPatch());
            EnablePatch(new GearSwapPocketSpecialSlotsPatch());
            EnablePatch(new GearSwapArmorSlotPatch());
            EnablePatch(new GearSwapArmorSlotUiPatch());
            EnablePatch(new GearSwapContextPatch());
            EnablePatch(new GearSwapExecuteInteractionPatch());
            EnablePatch(new GearSwapDiscardPatch());
            EnablePatch(new GearSwapModifyPatch());
            EnablePatch(new GearSwapDestinationPatch());
            EnablePatch(new GearSwapStackTransferPatch());
            EnablePatch(new GearSwapWeaponUpdatePatch());
            EnablePatch(new GearSwapHealthUsePatch());
            EnablePatch(new GearSwapTabPatch());
            EnablePatch(new TeammateBackpackChangedContainerPatch());
            EnablePatch(new TeammateBackpackObserverStatePatch());
            EnablePatch(new TeammateBackpackExaminedPatch());
            EnablePatch(new TeammateBackpackKnownItemPatch());
            EnablePatch(new TeammateBackpackSearchedItemPatch());
            EnablePatch(new TeammateBackpackUnknownContentsPatch());
            EnablePatch(new TeammateBackpackSimpleStashLabelPatch());
            EnablePatch(new TeammateCorpseContainersPanelSearchPatch());
            EnablePatch(new TeammateCorpseEquipmentTabSearchPatch());
            EnablePatch(new TeammateCorpseDogtagMovePatch());
            EnablePatch(new TeammateCorpseDogtagRemovePatch());
            EnablePatch(new FollowerBotReceiverHardAimIgnorePatch());
            EnablePatch(new FollowerBotReceiverTiltIgnorePatch());
            EnablePatch(new FollowerBotReceiverPhraseIgnorePatch());
            EnablePatch(new FollowerBotReceiverGestureIgnorePatch());
            EnablePatch(new BotReceiverPhraseOverridePatch());


            // spawn patches
            EnablePatch(new BotsControllerPatch());
            EnablePatch(new BotsControllerStopPatch());
            EnablePatch(new PmcKarmaRaidEndPatch());
            EnablePatch(new LocalGameCleanupPatch());

            EnablePatch(new LocalGameCreatePatch());
            EnablePatch(new LocalBotsSpawnInitializationPatch());
            EnablePatch(new BossSpawnWaveManagerClassPatch());

            // patch bot equipment to prevent looting companions
            EnablePatch(new UnlootableComponentPatch());
            EnablePatch(new ModRaidModdablePatch());

            // bot misc patches
            EnablePatch(new BotTalkTrySayPatch());
            EnablePatch(new BotTalkSayPatch());
            EnablePatch(new PlayerSayFollowerTalkPatch());
            EnablePatch(new FollowerWeaponTakenAfterDeathPatch());
            EnablePatch(new FollowerWeaponSelectorManualUpdatePatch());
            EnablePatch(new FollowerSupportNoAmmoMainSwitchPolicyPatch());
            EnablePatch(new FollowerHoldLingerReloadSuppressPatch());
            EnablePatch(new FollowerMagazineReloadStartPatch());
            EnablePatch(new FollowerReloadStancePatch());
            EnablePatch(new FollowerMagazineSupplyPatch());
            EnablePatch(new FollowerCombatReloadPermissionPatch());
            EnablePatch(new FollowerLauncherNoAmmoSwitchPatch());
            EnablePatch(new FollowerCombatReloadFallbackSuppressPatch());
            EnablePatch(new FollowerAimTimeProficiencyPatch());
            EnablePatch(new FollowerAimTargetPatch());
            EnablePatch(new FollowerShootDataSafetyPatch());
            EnablePatch(new FollowerFirearmTriggerSafetyPatch());
            EnablePatch(new FollowerFirearmUpdateSafetyPatch());
            EnablePatch(new FollowerAutomaticFireSafetyPatch());
            EnablePatch(new FollowerShootFromPlaceCrouchPatch());
            EnablePatch(new FollowerGrenadeCooldownPatch());
            EnablePatch(new FollowerGrenadeThrowFinishPatch());
            EnablePatch(new FollowerGrenadeReleasePatch());
            EnablePatch(new FollowerGrenadeSpawnPatch());
            EnablePatch(new FollowerMedicalCancelPatch());
            EnablePatch(new FollowerPatrolHeadLookPatch());
            EnablePatch(new FollowerPoisonImmunityPatch());
            EnablePatch(new FollowerHazardMovementPatch());
            EnablePatch(new FollowerBarbedWireContactPatch());
            EnablePatch(new FollowerLethalPoisonImmunityPatch());
            EnablePatch(new FollowerStimulatorUsePatch());
            EnablePatch(new FollowerFirstAidMinimumHealthPatch());
            EnablePatch(new FollowerFirstAidFracturePatch());
            EnablePatch(new FollowerFirstAidAttemptPatch());
            EnablePatch(new FollowerFirstAidTimeoutPatch());
            EnablePatch(new FollowerFirstAidTimeoutSchedulingPatch());
            EnablePatch(new FollowerSurgeryDrawScopePatch());
            EnablePatch(new FollowerMedicalDrawPatch());
            EnablePatch(new FollowerSurgeryTargetPatch());
            EnablePatch(new FollowerEnemyInfoCorrectionPatch());
            EnablePatch(new FollowerEnemyInfoSetVisibleCorrectionPatch());
            EnablePatch(new BulletImpactPatch());
            EnablePatch(new FootstepSoundPatch());
            EnablePatch(new PlayerSayPatch());
            EnablePatch(new PlayerContactAudioFallbackPatch());
            EnablePatch(new PlayerVoicePhraseAvailabilityInitPatch());
            EnablePatch(new PlayerVoicePhraseAvailabilityReplacePatch());
            EnablePatch(new PlayerKilledPatch());
            EnablePatch(new SessionResultKillListShowPatch());
            EnablePatch(new SessionResultKillVictimIdentificationPatch());
            EnablePatch(new PlayerDeadFallbackPatch());
            EnablePatch(new PlayerMakingShotPatch());
            EnablePatch(new PlayerShotPatch());
            EnablePatch(new AddTeammateBackButtonPatch());
            EnablePatch(new AddTeammateSideSelectionStateClosePatch());
            EnablePatch(new AddTeammateNicknameFieldEndEditPatch());
            EnablePatch(new AddTeammateNicknameFieldInitPatch());
            EnablePatch(new AddTeammateNicknameFieldStatusPatch());
            EnablePatch(new AddTeammateNicknameValidationPatch());
            EnablePatch(new AddTeammateNicknameValueChangedPatch());
            EnablePatch(new AddTeammateHeadSelectionOptionsPatch());
            EnablePatch(new AddTeammateFinishPatch());
            EnablePatch(new TeammateProfileInputPatch());

            // AIBossPlayer class patch
            EnablePatch(new AIDataContructPatch());

            // command/request patches
            EnablePatch(new QuickPanelPatch());
            EnablePatch(new FollowerLootInteractionPatch());
            EnablePatch(new FollowerLootInteractionRefreshPatch());
            EnablePatch(new QuickPanelHurtPhrasePatch());
            EnablePatch(new QuickPanelUpdateBackpackInteractionPatch());
            EnablePatch(new GestureMenuPatch());
            EnablePatch(new CreatePhraseGroupPatch());
            EnablePatch(new TeamSplitMenuAvailabilityPatch());
            EnablePatch(new CreateGesturesPatch());
            EnablePatch(new GestureCommandNamePatch());
            EnablePatch(new GestureMenuAvailablePhrasesPatch());
            EnablePatch(new GestureMenuCooperationVisibilityPatch());
            EnablePatch(new GestureMenuCooperationPhrasePatch());
            EnablePatch(new ViewBackpackQuickPanelTextPatch());
            EnablePatch(new ViewBackpackQuickPanelItemTextPatch());
            EnablePatch(new GesturePhraseLabelPatch());
            EnablePatch(new PlayPhraseOrGesturePatch());
            EnablePatch(new QuickMumbleStartViewBackpackPatch());
            EnablePatch(new FollowerQuickInteractionDropdownPatch());
            EnablePatch(new BotReceiverGestureOverridePatch());
            EnablePatch(new RaidStartPatch());
            EnablePatch(new TarkovApplicationReadyCallerPatch());
            EnablePatch(new TarkovApplicationLocalRaidStartPatch());
            // Compatibility guard: hideout/trader-scene cleanup can null-ref while
            // the teammate flow forces the raid into local mode. Keep this narrow
            // so only that synthetic raid-start unload window is affected.
            EnablePatch(new HideoutGameDisposeSyntheticRaidGuardPatch());
            EnablePatch(new MatchmakerPlayerControllerClassDisbandGroupPatch());
            EnablePatch(new MatchmakerPlayerControllerClassAbortPatch());
            EnablePatch(new MatchMakerAcceptScreenPatch());
            EnablePatch(new MatchMakerPlayerPreviewFollowerUiPatch());
            EnablePatch(new ContextInteractionsPlayerRemovePatch());
            EnablePatch(new TransitPointPatch());
            EnablePatch(new TransitWeaponHeatVisualPatch());
            EnablePatch(new MatchMakerSelectionLocationScreenPatch());
            EnablePatch(new SelectSpawnPointPatch());

            EnablePatch(new MatchmakerTimeHasComeShowPatch());
            EnablePatch(new CompanionAcceptScreenClosePatch());
            EnablePatch(new PartyInfoPanelEquipmentHealthPatch());
            EnablePatch(new MenuScreenShowSquadControlPatch());
            EnablePatch(new MenuScreenShowSquadControlV2Patch());
            EnablePatch(new MenuScreenAwakeSquadControlPatch());
            EnablePatch(new MenuScreenInitSquadControlPatch());
            EnablePatch(new CommonUIAwakeSquadControlPatch());
            EnablePatch(new MenuScreenReconnectVisibilitySquadControlPatch());
            EnablePatch(new MenuScreenMinimizedVisibilitySquadControlPatch());
            EnablePatch(new MatchMakerSideSelectionScreenShowPatch());
            EnablePatch(new MatchMakerSideSelectionScreenTranslateCommandPatch());
            EnablePatch(new MatchMakerSideSelectionScreenClosePatch());
            EnablePatch(new MainMenuControllerOpenSideSelectionGuardPatch());
            EnablePatch(new CurrentScreenTryReturnToRootScreenPatch());
            EnablePatch(new PlayerModelViewShowProfilePatch());
            EnablePatch(new PlayerModelViewShowLastStatePatch());

            //new ConditionCounterPatch().Enable();

            // social / teammate management patches
            EnablePatch(new SocialNetworkClassPatch());
            EnablePatch(new TeammateSocialDeletionPatch());
            EnablePatch(new TeammateChatDeletionPatch());
            EnablePatch(new FriendListInvitePlayerPanelPatch());
            EnablePatch(new TeammateContextMenuButtonsPatch());
            EnablePatch(new TeammateGroupContextMenuButtonsPatch());
            EnablePatch(new ChatInvitePlayersPanelRefreshPatch());
            EnablePatch(new ChatCreateDialoguePanelRefreshPatch());
            EnablePatch(new ChatFriendsRequestsPanelRefreshPatch());
            EnablePatch(new FriendRequestProfileViewPatch());
            EnablePatch(new FriendRequestAcceptRefreshPatch());
            EnablePatch(new FriendRequestAcceptAllRefreshPatch());
            // new SocialNetworkClassSendPatch().Enable();
            // new QuestClassPatch().Enable();

            // set configuration manager
            SetConfiguration();
            BattleRecorder.Initialize();

            EnablePatch(new OtherPlayerProfileScreenPatch());
            EnablePatch(new TeammateClothingTooltipEnterPatch());
            EnablePatch(new TeammateClothingTooltipExitPatch());
            EnablePatch(new ArmBandPreviewBodyFallbackPatch());
            EnablePatch(new OtherPlayerProfileScreenClosePatch());
            EnablePatch(new OtherPlayerProfileScreenPatch.TreatmentMedkitActivePatch());
            EnablePatch(new OtherPlayerProfileScreenPatch.TreatmentMedkitSelectPatch());
            EnablePatch(new LoadoutEditorUnloadAmmoPatch());
            EnablePatch(new LoadoutEditorRepairContextInteractionPatch());
            EnablePatch(new LoadoutEditorInsurancePurchasePatch());
            EnablePatch(new FollowerInsuranceRaidIconPatch());
            EnablePatch(new FollowerInsuranceMailClaimPatch());
            EnablePatch(new LoadoutEditorRepairByKitPatch());
            EnablePatch(new LoadoutEditorRepairByTraderPatch());
            EnablePatch(new LoadoutEditorLockContextInteractionPatch());
            EnablePatch(new LoadoutEditorLockExecuteInteractionPatch());
            EnablePatch(new LoadoutEditorLockedContainerOpenPatch());
            EnablePatch(new LoadoutEditorLockedItemMovePatch());
            EnablePatch(new LoadoutEditorLockedDestinationPatch());
            EnablePatch(new TeammateEquipmentBuildsScreenShowPatch());
            EnablePatch(new TeammateEquipmentBuildsScreenVisualPatch());
            EnablePatch(new TeammateEquipmentBuildsScreenSelectionPatch());
            EnablePatch(new TeammateEquipmentBuildsMissingItemsPatch());
            EnablePatch(new TeammateEquipmentBuildsScreenBackButtonPatch());
            EnablePatch(new TeammateEquipmentBuildsScreenAltBackButtonPatch());
            EnablePatch(new TeammateEquipmentBuildsScreenEscapePatch());
            EnablePatch(new TeammateEquipmentBuildsScreenClosePatch());
            EnablePatch(new TeammateEquipmentBuildsScreenBuyButtonPatch());
            EnablePatch(new TeammateEquipmentBuildsSearchContextPatch());
            EnablePatch(new TeammateEquipmentBuildsInspectButtonsPatch());
            EnablePatch(new TeammateEquipmentBuildsListViewPatch());

            // External SAIN patches
            if (IsSAINInstalled)
            {
                // Only the legacy managed grenade planner reads HaveGrenade.
                // Native callers inline it and share its body with loading operations.
                EnablePatch(new FollowerGrenadeAvailabilityPatch());
            }
            lifecycle = AddComponent<FireTeamLifecycle>();
            lifecycle.Bind(this);
            Log.LogInfo($"Core client initialized on SPT {typeof(RequestHandler).Assembly.GetName().Version?.ToString(3)}.");
            if (UnboundPatches.Count > 0)
            {
                Log.LogWarning(
                    $"[FireTeam] {UnboundPatches.Count} patch(es) could not be bound to this EFT/SPT build and were skipped: " +
                    string.Join(", ", UnboundPatches));
            }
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

        internal static bool TryFindTeleportSpot(Vector3 playerPosition, List<Vector3> reservedSpots, int index, out Vector3 target)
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
