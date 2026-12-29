using DrakiaXYZ.BigBrain.Brains;
using EFT;
using EFT.InventoryLogic;
using pitTeam.BigBrain.Actions;
using pitTeam.Components;
using pitTeam.Modules;
using pitTeam.Patches;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.CompilerServices;
using UnityEngine;

namespace pitTeam.BigBrain
{
    public static class FollowerLayerRegistry
    {
        private static bool initialized;
        private const int FollowerRequestLayerPriority = 73;
        private const int FollowerLayerPriority = 71;
        private const int FollowerCombatLayerPriority = 72;

        public static List<string> GetSupportedBrains() => new List<string>
            {
                "PmcBear",
                "PmcUsec",
                "ExUsec",
                "PMC",
                "Assault",
                "Obdolbs",
                "CursAssault",
                "Knight",
                "BigPipe",
                "BirdEye"
            };

        public static void Init()
        {
            if (initialized) return;
            initialized = true;

            List<string> brains = GetSupportedBrains();

            List<string> pmcCombatBrains = new List<string>
            {
                "PmcBear",
                "PmcUsec",
                "ExUsec",
                "PMC",
                "Assault",
                "Obdolbs",
                "CursAssault"
            };

            List<string> vanillaLayersToDisable = new List<string>
            {
                "FightReqNull",
                "PeacecReqNull"
            };

            try
            {
                BrainManager.RemoveLayers(vanillaLayersToDisable, brains);
                BrainManager.AddCustomLayer(typeof(FollowerCombatLayer), pmcCombatBrains, FollowerCombatLayerPriority);
                BrainManager.AddCustomLayer(typeof(FollowerRequestLayer), brains, FollowerRequestLayerPriority);
                BrainManager.AddCustomLayer(typeof(FollowerTripwireLayer), brains, FollowerTripwireLayer.LayerPriority);
                BrainManager.AddCustomLayer(typeof(FollowerWireLayer), brains, FollowerWireLayer.LayerPriority);
                BrainManager.AddCustomLayer(typeof(FollowerPatrolLayer), brains, FollowerLayerPriority);
                BrainManager.AddCustomLayer(typeof(FriendlyEncounterLayer), pmcCombatBrains, FriendlyEncounterLayer.LayerPriority);
            }
            catch (Exception ex)
            {
                Modules.Logger.LogError($"Failed to register follower patrol layer for brains: {string.Join(", ", brains)}");
                Modules.Logger.LogError(ex);
            }
        }

    }

    internal sealed class FollowerPatrolLayer : CustomLayer
    {
        private const float OutOfCombatReloadInitialCooldown = 1f;
        private const float OutOfCombatReloadCheckInterval = 3f;
        private const float OutOfCombatReloadActionCooldown = 5f;
        private const float OutOfCombatReloadSlotCooldown = 2f;
        private const float OutOfCombatReloadFullCycleCooldown = 30f;
        private const float OutOfCombatReloadGiveUpCooldown = 300f;
        private const int OutOfCombatReloadMaxSwitchAttemptsPerWeapon = 2;
        private const int OutOfCombatReloadMaxFailedReloadsPerWeapon = 2;
        private const float OutOfCombatTacticalDeviceInitialCooldown = 0.75f;
        private const float OutOfCombatTacticalDeviceCheckInterval = 3f;
        private const float HealNodeStartTimeout = 4f;
        private const float HealStartCheckInterval = 0.25f;
        private const float PatrolHealCoverSearchRadius = 60f;
        private const float PatrolHealCoverArriveDistance = 2f;
        private const string PatrolHealCoverActionReason = "runToHeal";
        private const string PatrolHealWaitActionReason = "healCooldownWait";
        internal const string CombatReadinessWaitReason = "postCombatWait";

        private static readonly EquipmentSlot[] ReloadSlotOrder =
        {
            EquipmentSlot.FirstPrimaryWeapon,
            EquipmentSlot.SecondPrimaryWeapon,
            EquipmentSlot.Holster
        };

        private static readonly EquipmentSlot[] StowedTacticalDeviceSlotOrder =
        {
            EquipmentSlot.SecondPrimaryWeapon,
            EquipmentSlot.Holster
        };

        private float _nextErrorLogAt;

        private float healSoftTimeoutAt = 0f;
        private float healNodeEnteredAt = 0f;
        private bool isHealing = false;
        private bool triedFillMagazines = false;
        private int _supplyRevision;
        private bool reloadingInProgress = false;
        private float nextReloadCheckAt = 0f;
        private float nextMagazineFillCheckAt = 0f;
        private readonly HashSet<EquipmentSlot> reloadSlotsTried = new HashSet<EquipmentSlot>();
        private readonly HashSet<string> reloadWeaponsProcessed = new HashSet<string>();
        private readonly Dictionary<EquipmentSlot, float> reloadSlotRetryAfter = new Dictionary<EquipmentSlot, float>();
        private readonly Dictionary<string, int> reloadSwitchAttemptsByWeapon = new Dictionary<string, int>(StringComparer.Ordinal);
        private readonly Dictionary<string, int> reloadFailuresByWeapon = new Dictionary<string, int>(StringComparer.Ordinal);
        private readonly Dictionary<string, float> reloadGiveUpUntilByWeapon = new Dictionary<string, float>(StringComparer.Ordinal);
        private readonly HashSet<string> stowedTacticalDeviceWeaponsProcessed = new HashSet<string>(StringComparer.Ordinal);
        private EquipmentSlot? forcedTopOffSlot = null;
        private EquipmentSlot? returnAfterTopOffSlot = null;
        private EquipmentSlot? patrolReloadFinalSlot = null;
        private string? reloadingWeaponId = null;
        private float nextPatrolLauncherFallbackRecordAt = 0f;
        private float nextStowedTacticalDeviceCheckAt = 0f;
        private float nextHealWorkRefreshAt = 0f;
        private float nextHealStartCheckAt = 0f;
        private bool stoppedForHealDecision = false;
        private bool healUseObserved = false;
        private CustomNavigationPoint? patrolHealCover;
        private bool patrolHealCoverSearchDone;
        private bool patrolHealCoverFallback;
        private bool patrolHealStartAnnounced;
        private BotFollowerPlayer? followerData;

        private Action? selectedAction = null;
        public FollowerPatrolLayer(BotOwner botOwner, int priority) : base(botOwner, priority)
        {
        }

        public override string GetName()
        {
            return "pitTeam.FollowerPatrol";
        }

        public override bool IsActive()
        {
            if (BotOwner == null || BotOwner.BotState != EBotState.Active || BotOwner.GetPlayer == null || !BotOwner.GetPlayer.HealthController.IsAlive)
            {
                return false;
            }

            if (!BossPlayers.IsFollower(BotOwner))
            {
                return false;
            }

            bool isHealAction = selectedAction?.Type == typeof(HealAction);
            bool isHealWaitAction = selectedAction?.Type == typeof(PatrolHealWaitAction);
            bool isHealDecision = BotOwner.Brain.Agent?.LastResult().Action == BotLogicDecision.heal;
            bool isUsingMedical = Utils.FollowerMedical.IsUsingMedical(BotOwner);

            // Preserve an actual medical use, but do not let a stale Heal action/LastResult own
            // patrol forever after EFT has stopped using the item. Once no medical use is active,
            // normal enemy, command, and post-combat readiness checks must be allowed to run.
            if (isUsingMedical && (isHealAction || selectedAction?.Type == typeof(HealStimulatorsAction) || isHealDecision && !isHealWaitAction))
            {
                return true;
            }

            if (!BotOwner.BotFollower.HaveBoss) return false;
            if (BotOwner.BotFollower.BossToFollow is not pitAIBossPlayer) return false;

            // Combat already ignores dead goals. Use the same liveness check here so a stale
            // EFT HaveEnemy flag cannot leave every follower layer inactive after the kill.
            if (BotOwner.Memory.HaveEnemy && BotFollowerPlayer.IsEnemyInfoAlive(BotOwner.Memory.GoalEnemy))
            {
                return false;
            }

            if (HasVisibleKnownEnemy())
            {
                return false;
            }

            followerData ??= BossPlayers.Instance?.GetFollower(BotOwner);
            if (followerData == null)
            {
                return false;
            }

            if (followerData.IsBackpackInspectionActive)
            {
                return true;
            }

            if (HasRequestLayerCommand(followerData))
            {
                return false;
            }

            // Core combat may already have released while a squadmate still has contact.
            // Patrol owns an explicit wait in that gap; only normal following requires readiness.
            return !pitFireTeam.UseSainFollowerCombat(BotOwner) || followerData.IsReadyForPatrolAfterCombat();
        }

        private bool ShouldWaitForCombatReadiness()
        {
            followerData ??= BossPlayers.Instance?.GetFollower(BotOwner);
            return !pitFireTeam.UseSainFollowerCombat(BotOwner) &&
                   followerData != null &&
                   !Utils.FollowerMedical.IsUsingMedical(BotOwner) &&
                   !isHealing &&
                   (patrolHealCover == null || patrolHealCoverFallback) &&
                   !followerData.IsBackpackInspectionActive &&
                   !followerData.IsReadyForPatrolAfterCombat();
        }

        private static bool HasRequestLayerCommand(BotFollowerPlayer followerData)
        {
            if (followerData == null ||
                !followerData.TryPeekActiveCommand(out FollowerCommandType command, out _, out _))
            {
                return false;
            }

            return command != FollowerCommandType.PushEnemy &&
                   command != FollowerCommandType.SuppressEnemy &&
                   command != FollowerCommandType.NeedSniper;
        }

        private bool HasVisibleKnownEnemy()
        {
            try
            {
                var infos = BotOwner?.EnemiesController?.EnemyInfos;
                if (infos == null || infos.Count == 0) return false;

                foreach (var kv in infos)
                {
                    var info = kv.Value;
                    if (info?.IsVisible == true && BotFollowerPlayer.IsEnemyInfoAlive(info)) return true;
                }
            }
            catch
            {
                // Ignore transient enemy-info enumeration issues and keep vanilla behavior.
            }
            return false;
        }

        public override void Stop()
        {
            isHealing = false;
            stoppedForHealDecision = false;
            patrolHealStartAnnounced = false;
            healUseObserved = false;
            nextHealStartCheckAt = 0f;
            selectedAction = null;
            ResetPatrolHealCoverState();
            ResetReloadState();
            ResetStowedTacticalDeviceState();
            base.Stop();
        }

        public override void Start()
        {
            base.Start();
            // Regroup can reset the active-layer pointer without invoking Stop. Require a
            // fresh patrol action so BigBrain cannot carry the request action into patrol.
            CurrentAction = null;
            selectedAction = null;
            isHealing = false;
            stoppedForHealDecision = false;
            patrolHealStartAnnounced = false;
            healUseObserved = false;
            nextHealStartCheckAt = 0f;
            ResetPatrolHealCoverState();
            ResetReloadState();
            ResetStowedTacticalDeviceState();
            BossPlayers.Instance?.GetFollower(BotOwner)?.ClearCombatIndependent();
            if (BossPlayers.Instance?.GetFollower(BotOwner)?.IsBackpackInspectionActive != true)
            {
                BotOwner.Mover.Pause = false;
            }
            ResetTiltForPatrol();
            if (BossPlayers.Instance?.GetFollower(BotOwner)?.IsBackpackInspectionActive != true &&
                BotOwner.Mover.TargetPose < 0.85f)
            {
                BotOwner.SetPose(1f);
            }

            BotOwner.PatrollingData?.Pause();

            if (BotOwner.BotRequestController?.CurRequest != null)
            {
                BotOwner.BotRequestController.CurRequest.Complete();
                BotOwner.BotRequestController.CurRequest = null;
            }

            Utils.FollowerRecovery.SoftReset(BotOwner);

            BotLogicDecision logicDecision = BotOwner.Brain.Agent.LastResult().Action;
            if (BotOwner.Brain.Agent._nodesDictionary.TryGetValue(logicDecision, out var logicInstance))
            {
                logicInstance.Dispose();
            }
        }

        private void ResetTiltForPatrol()
        {
            try
            {
                BotOwner.Tilt?.Stop();
                BotOwner.GetPlayer?.MovementContext?.SetTilt(0f, true);
            }
            catch (Exception ex)
            {
                LogLayerException("ResetTiltForPatrol", ex);
            }
        }

        public override Action GetNextAction()
        {
            followerData ??= BossPlayers.Instance?.GetFollower(BotOwner);
            if (BotOwner.Mover.Pause && followerData?.IsBackpackInspectionActive != true)
            {
                BotOwner.Mover.Pause = false;
            }

            try
            {
                if (ShouldWaitForCombatReadiness())
                {
                    selectedAction = new Action(typeof(PatrolCombatWaitAction), CombatReadinessWaitReason);
                    return selectedAction;
                }


                if (TryCompletePostCombatFullHealRestore())
                {
                    selectedAction = new Action(typeof(FollowAction), "FollowerPatrol");
                    return selectedAction;
                }

                RefreshHealWorkIfNeeded();

                GetPatrolHealState(
                    out bool isUsingHeal,
                    out bool hasPendingHealWork,
                    out bool hasRecoverableTopOffWork);

                if (ShouldOwnPatrolHealAction(isUsingHeal, hasPendingHealWork, hasRecoverableTopOffWork))
                {
                    if (!isUsingHeal && TryCreatePatrolHealCoverAction(out Action? coverAction))
                    {
                        selectedAction = coverAction;
                        return selectedAction;
                    }

                    if (!CanStartPatrolHealAction(isUsingHeal, hasPendingHealWork, hasRecoverableTopOffWork))
                    {
                        BeginPatrolHealSequence(announce: false);
                        nextHealStartCheckAt = Time.time + HealStartCheckInterval;
                        selectedAction = new Action(typeof(PatrolHealWaitAction), PatrolHealWaitActionReason);
                        return selectedAction;
                    }

                    if (!isHealing)
                    {
                        BeginPatrolHealSequence(announce: true);
                    }

                    isHealing = true;
                    if (healSoftTimeoutAt <= 0f)
                    {
                        healSoftTimeoutAt = Time.time + 20f;
                    }
                    selectedAction = new Action(typeof(HealAction), "Heal");
                    return selectedAction;
                }

                isHealing = false;
                stoppedForHealDecision = false;
                healUseObserved = false;
                ResetPatrolHealStartAnnouncementIfSequenceComplete();

                if (TryReturnSelectedLauncherToPrimaryAfterCombat())
                {
                    selectedAction = new Action(typeof(FollowAction), "FollowerPatrol");
                    return selectedAction;
                }

                // put the weapon reload here
                TryTurnOffStowedTacticalDevicesOutOfCombat();
                TryHandleOutOfCombatReload();

                selectedAction = new Action(typeof(FollowAction), "FollowerPatrol");

                return selectedAction;
            }
            catch (Exception ex)
            {
                LogLayerException("GetNextAction", ex);
                selectedAction = new Action(typeof(FollowAction), "FollowerPatrol");
                return selectedAction;
            }
        }

        public override bool IsCurrentActionEnding()
        {
            try
            {

                bool shouldWait = ShouldWaitForCombatReadiness();
                if (selectedAction?.Type == typeof(PatrolCombatWaitAction))
                {
                    return !IsActive() || !shouldWait;
                }
                if (shouldWait)
                {
                    return true;
                }

                bool isHealAction = selectedAction?.Type == typeof(HealAction);
                bool isHealWaitAction = selectedAction?.Type == typeof(PatrolHealWaitAction);
                bool isHealCoverAction = selectedAction?.Type == typeof(CombatRunToCoverAction);
                bool isHealDecision = BotOwner.Brain.Agent?.LastResult().Action == BotLogicDecision.heal;

                if (isHealWaitAction)
                {
                    if (!IsActive())
                    {
                        return true;
                    }


                    if (TryCompletePostCombatFullHealRestore())
                    {
                        return true;
                    }

                    RefreshHealWorkIfNeeded();
                    GetPatrolHealState(
                        out bool isUsingHeal,
                        out bool hasPendingHealWork,
                        out bool hasRecoverableTopOffWork);
                    return IsPatrolHealWaitActionEnding(
                        isUsingHeal,
                        hasPendingHealWork,
                        hasRecoverableTopOffWork);
                }

                if (!isHealAction && !isHealDecision)
                {
                    if (!IsActive())
                    {
                        return true;
                    }


                    if (TryCompletePostCombatFullHealRestore())
                    {
                        return true;
                    }

                    RefreshHealWorkIfNeeded();
                    GetPatrolHealState(
                        out bool isUsingHeal,
                        out bool hasPendingHealWork,
                        out bool hasRecoverableTopOffWork);
                    if (isHealCoverAction)
                    {
                        return IsPatrolHealCoverActionEnding(isUsingHeal || hasPendingHealWork || hasRecoverableTopOffWork);
                    }

                    if (ShouldOwnPatrolHealAction(isUsingHeal, hasPendingHealWork, hasRecoverableTopOffWork))
                    {
                        return true;
                    }

                    if (!TryReturnSelectedLauncherToPrimaryAfterCombat())
                    {
                        TryTurnOffStowedTacticalDevicesOutOfCombat();
                        TryHandleOutOfCombatReload();
                    }

                    return false;
                }

                return EndHealing();
            }
            catch (Exception ex)
            {
                LogLayerException("IsCurrentActionEnding", ex);
                return true;
            }
        }



        private void RefreshHealWorkIfNeeded()
        {
            if (BotOwner?.Medecine == null ||
                BotOwner.GetPlayer?.ActiveHealthController == null ||
                !BotOwner.HealthController.IsAlive)
            {
                return;
            }

            if (BotOwner.Medecine.Using ||
                BotOwner.Medecine.FirstAid.Have2Do ||
                BotOwner.Medecine.SurgicalKit.HaveWork ||
                Time.time < nextHealWorkRefreshAt)
            {
                return;
            }

            bool hasHealRelevantDamage = BotOwner.GetPlayer.HealthStatus != ETagStatus.Healthy;
            foreach (EBodyPart part in EFT.HealthSystem.HealthHelper.RealBodyParts)
            {
                if (!BotOwner.GetPlayer.ActiveHealthController.IsBodyPartDestroyed(part) &&
                    !BotOwner.GetPlayer.ActiveHealthController.IsBodyPartBroken(part))
                {
                    continue;
                }

                hasHealRelevantDamage = true;
                break;
            }

            if (!hasHealRelevantDamage)
            {
                return;
            }

            nextHealWorkRefreshAt = Time.time + 1f;

            try
            {
                Utils.FollowerMedical.RefreshMedicalWork(BotOwner);
            }
            catch (Exception ex)
            {
                LogLayerException("RefreshHealWorkIfNeeded", ex);
            }
        }

        private bool HasPendingHealWork()
        {
            return BotOwner?.Medecine != null &&
                   (BotOwner.Medecine.FirstAid?.Using == true ||
                    BotOwner.Medecine.SurgicalKit?.Using == true ||
                    BotOwner.Medecine.FirstAid?.Have2Do == true ||
                    BotOwner.Medecine.SurgicalKit?.HaveWork == true);
        }

        private void LogLayerException(string where, Exception ex)
        {
            if (Time.time < _nextErrorLogAt) return;
            _nextErrorLogAt = Time.time + 1f;
            Modules.Logger.LogError($"FollowerPatrolLayer.{where} failed for bot={BotOwner?.Profile?.Nickname ?? BotOwner?.name ?? "<null>"}");
            Modules.Logger.LogError(ex);
        }

        private bool EndHealing()
        {
            bool isHealAction = selectedAction?.Type == typeof(HealAction);

            if (TryCompletePostCombatFullHealRestore())
            {
                CompleteHealing();
                return true;
            }

            GetPatrolHealState(
                out bool isUsingHeal,
                out bool hasPendingHealWork,
                out bool hasRecoverableTopOffWork);
            if (isUsingHeal)
            {
                healNodeEnteredAt = Time.time;
                if (!healUseObserved)
                {
                    healUseObserved = true;
                }

                // FollowerMedical owns stuck controller recovery. Do not cancel a legitimate
                // multi-part heal here merely because its total animation exceeds 15 seconds.
                return false;
            }

            if (TryEndTimedOutPatrolHealing(isUsingHeal))
            {
                return true;
            }

            bool completedMedicalUse = healUseObserved;
            healUseObserved = false;

            // Old EndHeal equivalent: no real medical work -> end heal action. The post-combat
            // restore timer can keep running after movement resumes.
            if (!hasPendingHealWork && !hasRecoverableTopOffWork)
            {
                CompleteHealing();
                return true;
            }

            if (completedMedicalUse)
            {
                // Let the completed vanilla node end. The patrol layer will select a stationary
                // medical-wait action until the next treatment clears EFT's heal cooldown.
                CompleteHealing();
                return true;
            }

            if (healNodeEnteredAt > 0f && healNodeEnteredAt + HealNodeStartTimeout < Time.time)
            {
                RefreshHealWorkForRetry();
                GetPatrolHealState(
                    out isUsingHeal,
                    out hasPendingHealWork,
                    out hasRecoverableTopOffWork);
                if (isUsingHeal)
                {
                    return false;
                }

                if (!hasPendingHealWork && !hasRecoverableTopOffWork)
                {
                    CompleteHealing();
                    return true;
                }

                if (CanStartPatrolHealAction(isUsingHeal, hasPendingHealWork, hasRecoverableTopOffWork))
                {
                    healNodeEnteredAt = Time.time;
                    return false;
                }

                CompleteHealing();
                return true;
            }

            if (!IsActive() && isHealAction)
            {
                CompleteHealing();
                return true;
            }
            return false;
        }

        private void GetPatrolHealState(
            out bool isUsingHeal,
            out bool hasPendingHealWork,
            out bool hasRecoverableTopOffWork)
        {
            bool isUsingFirstAid = BotOwner?.Medecine?.FirstAid?.Using == true;
            bool isUsingSurgery = BotOwner?.Medecine?.SurgicalKit?.Using == true;
            // Have2Do only tells that a body part is damaged. It says nothing about whether
            // the follower actually carries a medical item, and a follower whose loadout has
            // no meds would otherwise lie down for a treatment it can never perform and stay
            // there instead of following and fighting.
            int medicalItemCount = BotOwner?.Medecine?.FirstAid?._medsList?.Count ?? 0;
            bool hasMedicalItem = medicalItemCount > 0;
            bool hasFirstAidWork = BotOwner?.Medecine?.FirstAid?.Have2Do == true && hasMedicalItem;
            bool hasSurgeryWork = BotOwner?.Medecine?.SurgicalKit?.HaveWork == true && hasMedicalItem;
            bool hasDeferredFirstAidWork =
                BotOwner?.Medecine?.FirstAid?.Damaged == true &&
                BotOwner.Medecine.FirstAid.HaveSmth2Use;

            isUsingHeal = isUsingFirstAid || isUsingSurgery;
            hasPendingHealWork = hasSurgeryWork || hasFirstAidWork || hasDeferredFirstAidWork;
            hasRecoverableTopOffWork = Utils.FollowerMedical.HasRecoverableFirstAidDamage(BotOwner);
            bool hasKnownWork = isUsingHeal || hasPendingHealWork || hasRecoverableTopOffWork;
            bool shouldKeepPostCombatFullHeal = Utils.FollowerMedical.ShouldKeepPostCombatFullHeal(
                BotOwner,
                hasKnownWork,
                scanForWork: false);

            if (!isUsingHeal &&
                !hasPendingHealWork &&
                !hasRecoverableTopOffWork &&
                !shouldKeepPostCombatFullHeal)
            {
                Utils.FollowerMedical.CompletePostCombatFullHeal(BotOwner);
            }
        }

        private void CompleteHealing()
        {
            isHealing = false;
            stoppedForHealDecision = false;
            healUseObserved = false;
            ResetPatrolHealStartAnnouncementIfSequenceComplete();
            healSoftTimeoutAt = 0f;
            healNodeEnteredAt = 0f;
            nextHealStartCheckAt = 0f;
            ResetPatrolHealCoverStateIfSequenceComplete();
            // Normal patrol healing should finish/cancel medical state without restoring all raid HP.
            Utils.FollowerMedical.CompleteHealing(BotOwner);
        }

        private void AbortHealing()
        {
            isHealing = false;
            stoppedForHealDecision = false;
            healUseObserved = false;
            ResetPatrolHealStartAnnouncementIfSequenceComplete();
            healSoftTimeoutAt = 0f;
            healNodeEnteredAt = 0f;
            nextHealStartCheckAt = 0f;
            ResetPatrolHealCoverStateIfSequenceComplete();
            Utils.FollowerMedical.AbortHealing(BotOwner, recoverDestroyedSurgeryParts: true);
        }

        private bool TryCompletePostCombatFullHealRestore()
        {
            if (!Utils.FollowerMedical.TryCompletePostCombatFullHealRestore(BotOwner))
            {
                return false;
            }

            isHealing = false;
            stoppedForHealDecision = false;
            patrolHealStartAnnounced = false;
            healUseObserved = false;
            healSoftTimeoutAt = 0f;
            healNodeEnteredAt = 0f;
            nextHealStartCheckAt = 0f;
            ResetPatrolHealCoverState();
            return true;
        }

        private bool TryCreatePatrolHealCoverAction(out Action? coverAction)
        {
            coverAction = null;

            if (patrolHealCoverFallback || BotOwner == null)
            {
                return false;
            }

            if (!patrolHealCoverSearchDone)
            {
                patrolHealCoverSearchDone = true;
                patrolHealCover = FindPatrolHealCover();
                if (patrolHealCover == null)
                {
                    patrolHealCoverFallback = true;
                    return false;
                }
            }

            if (patrolHealCover == null || !IsPatrolHealCoverValid(patrolHealCover))
            {
                patrolHealCover = null;
                patrolHealCoverFallback = true;
                return false;
            }

            if (IsAtPatrolHealCover())
            {
                return false;
            }

            BotOwner.Memory.SetCoverPoints(patrolHealCover, "PatrolHealCover");
            AnnouncePatrolHealStartOnce();
            coverAction = new Action(
                typeof(CombatRunToCoverAction),
                PatrolHealCoverActionReason,
                new FollowerCombatActionData(BotLogicDecision.runToCover, PatrolHealCoverActionReason, null));
            return true;
        }

        private bool IsPatrolHealCoverActionEnding(bool hasHealWork)
        {
            if (!hasHealWork)
            {
                ResetPatrolHealCoverStateIfSequenceComplete();
                return true;
            }

            if (patrolHealCover == null || !IsPatrolHealCoverValid(patrolHealCover))
            {
                patrolHealCoverFallback = true;
                return true;
            }

            BotOwner.Memory.SetCoverPoints(patrolHealCover, "PatrolHealCover");
            return IsAtPatrolHealCover();
        }

        private CustomNavigationPoint? FindPatrolHealCover()
        {
            try
            {
                return Utils.Covers.GetClosestCoverPoint(
                    BotOwner,
                    BotOwner.Position,
                    PatrolHealCoverSearchRadius,
                    IsPatrolHealCoverValid,
                    CoverSearchType.distToToCenter);
            }
            catch (Exception ex)
            {
                LogLayerException("FindPatrolHealCover", ex);
                return null;
            }
        }

        private bool IsPatrolHealCoverValid(CustomNavigationPoint? cover)
        {
            if (cover == null || BotOwner == null)
            {
                return false;
            }

            if (!cover.IsFreeById(BotOwner.Id) || cover.IsSpotted || FollowerWireNavigation.IsCoverUnsafe(cover.Position))
            {
                return false;
            }

            return Utils.Covers.IsNavigablePoint(BotOwner.Position, cover.Position, PatrolHealCoverSearchRadius);
        }

        private bool IsAtPatrolHealCover()
        {
            if (patrolHealCover == null || BotOwner == null)
            {
                return false;
            }

            if ((BotOwner.Position - patrolHealCover.Position).sqrMagnitude <= PatrolHealCoverArriveDistance * PatrolHealCoverArriveDistance)
            {
                return true;
            }

            try
            {
                bool goToPointArrived =
                    BotOwner.GoToSomePointData?.HaveTarget() == true &&
                    (BotOwner.GoToSomePointData.Point - patrolHealCover.Position).sqrMagnitude <= 1f &&
                    BotOwner.GoToSomePointData.IsCome();

                return BotOwner.Mover?.IsComeTo(PatrolHealCoverArriveDistance, true, patrolHealCover) == true ||
                       goToPointArrived;
            }
            catch
            {
                return false;
            }
        }

        private void ResetPatrolHealCoverState()
        {
            patrolHealCover = null;
            patrolHealCoverSearchDone = false;
            patrolHealCoverFallback = false;
        }

        private void ResetPatrolHealCoverStateIfSequenceComplete()
        {
            if (Utils.FollowerMedical.IsPostCombatFullHealActive(BotOwner))
            {
                return;
            }

            ResetPatrolHealCoverState();
        }

        private void ResetPatrolHealStartAnnouncementIfSequenceComplete()
        {
            if (Utils.FollowerMedical.IsPostCombatFullHealActive(BotOwner))
            {
                return;
            }

            patrolHealStartAnnounced = false;
        }

        private void AnnouncePatrolHealStartOnce()
        {
            if (patrolHealStartAnnounced)
            {
                return;
            }

            patrolHealStartAnnounced = true;
            try
            {
                BotOwner?.BotTalk?.TrySay(EPhraseTrigger.StartHeal, false);
            }
            catch (Exception ex)
            {
                LogLayerException("AnnouncePatrolHealStartOnce", ex);
            }
        }

        private static bool ShouldOwnPatrolHealAction(
            bool isUsingHeal,
            bool hasPendingHealWork,
            bool hasRecoverableTopOffWork)
        {
            return isUsingHeal || hasPendingHealWork || hasRecoverableTopOffWork;
        }

        private bool CanStartPatrolHealAction(
            bool isUsingHeal,
            bool hasPendingHealWork,
            bool hasRecoverableTopOffWork)
        {
            if (isUsingHeal)
            {
                return true;
            }

            return (hasPendingHealWork && CanStartVanillaHealNode()) ||
                   (hasRecoverableTopOffWork && Utils.FollowerMedical.CanStartFirstAidTopOff(BotOwner));
        }

        private bool CanStartVanillaHealNode()
        {
            try
            {
                if (BotOwner?.Medecine == null ||
                    BotOwner.WeaponManager?.Grenades?.ThrowindNow == true ||
                    BotOwner.Medecine.Using)
                {
                    return false;
                }

                return BotOwner.Medecine.FirstAid?.ShallStartUse() == true ||
                       BotOwner.Medecine.SurgicalKit?.ShallStartUse() == true;
            }
            catch (Exception ex)
            {
                LogLayerException("CanStartVanillaHealNode", ex);
                return false;
            }
        }

        private bool IsPatrolHealWaitActionEnding(
            bool isUsingHeal,
            bool hasPendingHealWork,
            bool hasRecoverableTopOffWork)
        {
            if (isUsingHeal || TryEndTimedOutPatrolHealing(isUsingHeal))
            {
                return true;
            }

            if (!ShouldOwnPatrolHealAction(isUsingHeal, hasPendingHealWork, hasRecoverableTopOffWork))
            {
                CompleteHealing();
                return true;
            }

            StopMovementForHealDecision();
            if (Time.time < nextHealStartCheckAt)
            {
                return false;
            }

            nextHealStartCheckAt = Time.time + HealStartCheckInterval;
            RefreshHealWorkIfNeeded();
            GetPatrolHealState(
                out isUsingHeal,
                out hasPendingHealWork,
                out hasRecoverableTopOffWork);

            if (!ShouldOwnPatrolHealAction(isUsingHeal, hasPendingHealWork, hasRecoverableTopOffWork))
            {
                CompleteHealing();
                return true;
            }

            return CanStartPatrolHealAction(isUsingHeal, hasPendingHealWork, hasRecoverableTopOffWork);
        }

        private bool TryEndTimedOutPatrolHealing(bool isUsingHeal)
        {
            // One deadline for both an idle heal node and its cooldown wait. Retrying an
            // advertised treatment must not renew this budget; real item use remains protected.
            if (isUsingHeal || Utils.FollowerMedical.IsUsingMedical(BotOwner) ||
                healSoftTimeoutAt <= 0f || Time.time < healSoftTimeoutAt)
            {
                return false;
            }

            if (Utils.FollowerMedical.IsPostCombatFullHealActive(BotOwner) &&
                !Utils.FollowerMedical.HasTreatableSurgery(BotOwner))
            {
                Utils.FollowerMedical.ForceHeal(BotOwner);
                Utils.FollowerMedical.CompletePostCombatFullHeal(BotOwner);
                CompleteHealing();
            }
            else
            {
                AbortHealing();
            }
            return true;
        }

        private void BeginPatrolHealSequence(bool announce)
        {
            if (!isHealing)
            {
                healUseObserved = false;
                healNodeEnteredAt = Time.time;
            }

            isHealing = true;
            if (healSoftTimeoutAt <= 0f)
            {
                healSoftTimeoutAt = Time.time + 20f;
            }

            if (announce)
            {
                AnnouncePatrolHealStartOnce();
            }

            StopMovementForHealDecision();
        }

        private void RefreshHealWorkForRetry()
        {
            try
            {
                Utils.FollowerMedical.RefreshMedicalWork(BotOwner);
                BotOwner.Medecine?.FirstAid?.Refresh();
                BotOwner.Medecine?.SurgicalKit?.Refresh();
                Utils.FollowerMedical.RefreshMedicalWork(BotOwner);
            }
            catch (Exception ex)
            {
                LogLayerException("RefreshHealWorkForRetry", ex);
            }
        }

        private void StopMovementForHealDecision()
        {
            if (stoppedForHealDecision || BotOwner == null) return;

            BotOwner.Mover?.Stop();
            if (BotOwner.Mover?.Sprinting == true)
            {
                BotOwner.Mover.Sprint(false, false);
            }
            BotOwner.StopMove();
            stoppedForHealDecision = true;
        }

        private void ResetReloadState()
        {
            // A patrol entry is one out-of-combat reload window. Exiting/re-entering patrol
            // is the only thing that allows the same carried weapon to be considered again.
            triedFillMagazines = false;
            reloadingInProgress = false;
            reloadSlotsTried.Clear();
            reloadWeaponsProcessed.Clear();
            forcedTopOffSlot = null;
            returnAfterTopOffSlot = null;
            patrolReloadFinalSlot = null;
            reloadingWeaponId = null;
            nextPatrolLauncherFallbackRecordAt = 0f;
            nextReloadCheckAt = Time.time + OutOfCombatReloadInitialCooldown;
            nextMagazineFillCheckAt = Time.time + OutOfCombatReloadInitialCooldown;
        }

        private void ResetStowedTacticalDeviceState()
        {
            stowedTacticalDeviceWeaponsProcessed.Clear();
            nextStowedTacticalDeviceCheckAt = Time.time + OutOfCombatTacticalDeviceInitialCooldown;
        }

        private void TryTurnOffStowedTacticalDevicesOutOfCombat()
        {
            try
            {
                TryTurnOffStowedTacticalDevicesOutOfCombatInternal();
            }
            catch (Exception ex)
            {
                LogLayerException("TryTurnOffStowedTacticalDevicesOutOfCombat", ex);
                nextStowedTacticalDeviceCheckAt = Time.time + OutOfCombatTacticalDeviceCheckInterval;
            }
        }

        private void TryTurnOffStowedTacticalDevicesOutOfCombatInternal()
        {
            if (BotOwner?.WeaponManager == null || Time.time < nextStowedTacticalDeviceCheckAt)
            {
                return;
            }

            nextStowedTacticalDeviceCheckAt = Time.time + OutOfCombatTacticalDeviceCheckInterval;

            BotWeaponSelector? selector = BotOwner.WeaponManager.Selector;
            EquipmentSlot currentSlot = selector?.LastEquipmentSlot ?? EquipmentSlot.FirstPrimaryWeapon;
            Weapon? activeWeapon = BotOwner.WeaponManager.ShootController?.Item ?? BotOwner.WeaponManager.CurrentWeapon;

            foreach (EquipmentSlot slot in StowedTacticalDeviceSlotOrder)
            {
                Weapon? weapon = GetWeaponInSlot(slot);
                if (weapon == null || IsSelectedOrActiveWeapon(slot, weapon, currentSlot, activeWeapon))
                {
                    continue;
                }

                if (!string.IsNullOrEmpty(weapon.Id) && stowedTacticalDeviceWeaponsProcessed.Contains(weapon.Id))
                {
                    continue;
                }

                if (TryTurnOffTacticalDevices(weapon, out HashSet<string> changedDeviceIds))
                {
                    RefreshTacticalDeviceVisuals(changedDeviceIds);
                }

                if (!string.IsNullOrEmpty(weapon.Id))
                {
                    stowedTacticalDeviceWeaponsProcessed.Add(weapon.Id);
                }
            }
        }

        private static bool IsSelectedOrActiveWeapon(EquipmentSlot slot, Weapon weapon, EquipmentSlot currentSlot, Weapon? activeWeapon)
        {
            if (slot == currentSlot)
            {
                return true;
            }

            if (activeWeapon == null)
            {
                return false;
            }

            if (ReferenceEquals(weapon, activeWeapon))
            {
                return true;
            }

            return !string.IsNullOrEmpty(weapon.Id) &&
                   !string.IsNullOrEmpty(activeWeapon.Id) &&
                   string.Equals(weapon.Id, activeWeapon.Id, StringComparison.Ordinal);
        }

        private static bool TryTurnOffTacticalDevices(Weapon weapon, out HashSet<string> changedDeviceIds)
        {
            changedDeviceIds = new HashSet<string>(StringComparer.Ordinal);
            if (weapon?.Mods == null)
            {
                return false;
            }

            foreach (LightComponent light in weapon.Mods.Select(mod => mod.GetItemComponent<LightComponent>()))
            {
                if (light?.Item == null || !light.IsActive)
                {
                    continue;
                }

                light.IsActive = false;
                if (!string.IsNullOrEmpty(light.Item.Id))
                {
                    changedDeviceIds.Add(light.Item.Id);
                }
            }

            return changedDeviceIds.Count > 0;
        }

        private void RefreshTacticalDeviceVisuals(HashSet<string> changedDeviceIds)
        {
            if (changedDeviceIds == null || changedDeviceIds.Count == 0 || BotOwner?.GetPlayer == null)
            {
                return;
            }

            TacticalComboVisualController[] controllers = BotOwner.GetPlayer.GetComponentsInChildren<TacticalComboVisualController>(true);
            foreach (TacticalComboVisualController controller in controllers)
            {
                LightComponent light = controller?.LightMod;
                string? lightId = light?.Item?.Id;
                if (!string.IsNullOrEmpty(lightId) && changedDeviceIds.Contains(lightId))
                {
                    controller.UpdateBeams(false);
                }
            }
        }

        private bool TryReturnSelectedLauncherToPrimaryAfterCombat()
        {
            BotWeaponManager? weaponManager = BotOwner?.WeaponManager;
            BotWeaponSelector? selector = weaponManager?.Selector;
            if (selector == null)
            {
                return false;
            }

            // Only a support-slot launcher is temporary. A launcher in FirstPrimaryWeapon is the
            // follower's real primary and must remain selected after combat.
            if (!FollowerCombatCommon.IsSupportGrenadeLauncherSelectedOrActive(BotOwner))
            {
                return false;
            }

            // The patrol reload queue owns this temporary draw and its return. Do not
            // let combat's launcher fallback fight a queued switch or native reload.
            Weapon? supportLauncher = GetWeaponInSlot(EquipmentSlot.SecondPrimaryWeapon);
            if (IsPatrolSupportLauncher(EquipmentSlot.SecondPrimaryWeapon, supportLauncher) &&
                (forcedTopOffSlot == EquipmentSlot.SecondPrimaryWeapon || returnAfterTopOffSlot.HasValue ||
                 reloadingInProgress && reloadingWeaponId == supportLauncher!.Id)) return false;

            bool switchRequested = FollowerCombatCommon.TrySwitchSelectedGrenadeLauncherToPrimaryForOpportunity(
                BotOwner,
                goalEnemy: null,
                reason: "patrolReturn",
                tacticalIntent: false,
                out string waitReason);

            forcedTopOffSlot = null;
            returnAfterTopOffSlot = null;
            nextReloadCheckAt = Time.time + 0.5f;
            nextMagazineFillCheckAt = Time.time + OutOfCombatReloadActionCooldown;
            RecordPatrolLauncherFallback(switchRequested, waitReason);
            return true;
        }

        [System.Diagnostics.Conditional("DEBUG")]
        private void RecordPatrolLauncherFallback(bool switchRequested, string waitReason)
        {
            if (!BattleRecorder.IsRecordingFor(BotOwner))
            {
                return;
            }

            if (Time.time < nextPatrolLauncherFallbackRecordAt)
            {
                return;
            }

            nextPatrolLauncherFallbackRecordAt = Time.time + 2f;
            BattleRecorder.RecordGrenadeEvent(
                BotOwner,
                "launcherFallbackSwitch",
                switchRequested
                    ? "patrolReturn:switched=True"
                    : $"patrolReturn:wait={waitReason}",
                goalEnemy: null);
        }

        private void TryHandleOutOfCombatReload()
        {
            try
            {
                TryHandleOutOfCombatReloadInternal();
            }
            catch (InvalidOperationException ex) when (IsInventoryEnumerationMutation(ex))
            {
                BattleRecorder.RecordAmmoRefill(BotOwner, "pass", "inventoryChanged", () => new { error = ex.ToString() });
                // EFT inventory scans can race with item moves/auto-fill transactions; skip this patrol cycle.
                ResetReloadState();
                nextReloadCheckAt = Time.time + OutOfCombatReloadFullCycleCooldown;
                nextMagazineFillCheckAt = Time.time + OutOfCombatReloadFullCycleCooldown;
            }
            catch (Exception ex)
            {
                LogLayerException("TryHandleOutOfCombatReload", ex);
                BattleRecorder.RecordAmmoRefill(BotOwner, "pass", "exception", () => new { error = ex.ToString() });
                ResetReloadState();
                nextReloadCheckAt = Time.time + OutOfCombatReloadFullCycleCooldown;
                nextMagazineFillCheckAt = Time.time + OutOfCombatReloadFullCycleCooldown;
            }
        }

        private void TryHandleOutOfCombatReloadInternal()
        {
            if (BotOwner?.WeaponManager == null) return;
            int supplyRevision = FollowerOutOfCombatReloadPolicy.SupplyRevision(BotOwner);
            if (_supplyRevision != supplyRevision) { _supplyRevision = supplyRevision; ResetReloadState(); }
            Utils.FollowerRecovery.CheckReloadTimeout(BotOwner);
            var selector = BotOwner.WeaponManager.Selector;
            if (!reloadingInProgress && BotOwner.WeaponManager.Reload?.Reloading != true &&
                forcedTopOffSlot == EquipmentSlot.SecondPrimaryWeapon &&
                IsPatrolSupportLauncher(EquipmentSlot.SecondPrimaryWeapon, GetWeaponInSlot(EquipmentSlot.SecondPrimaryWeapon)) &&
                !IsSafeForPatrolSupportLauncher())
            {
                // Safety can change while the draw settles. Return through the same queue;
                // never cancel a native reload that has already begun.
                forcedTopOffSlot = null;
                TryCompleteReturnAfterTopOffSwitch(selector);
                nextReloadCheckAt = Time.time + 0.25f;
                return;
            }
            if (Time.time < nextReloadCheckAt)
            {
                return;
            }
            if (TryHandleSkippedReloadStart()) return;

            // The post-combat hold-linger patch deliberately suppresses vanilla TryReload for
            // three seconds after GoalEnemy clears. Do not consume this patrol weapon's retry
            // budget during that intentional suppression; revisit it once the cooldown expires.
            if (FollowerWeaponSwitchPolicyRuntime.ShouldSuppressHoldLingerReload(BotOwner))
            {
                nextReloadCheckAt = Time.time + 0.5f;
                return;
            }

            CapturePatrolReloadFinalSlot(selector);

            if (!reloadingInProgress &&
                forcedTopOffSlot.HasValue &&
                !TryConfirmForcedTopOffSwitch(selector))
            {
                nextReloadCheckAt = Time.time + 0.25f;
                return;
            }

            if (!reloadingInProgress &&
                !forcedTopOffSlot.HasValue &&
                returnAfterTopOffSlot.HasValue &&
                !TryCompleteReturnAfterTopOffSwitch(selector))
            {
                nextReloadCheckAt = Time.time + 0.25f;
                return;
            }

            if (reloadingInProgress)
            {
                // EFT reload completion is not just BotReload.Reloading. Wait for hands/weapon readiness
                // before returning to the previous slot or advancing to the next maintenance slot.
                if (BotOwner.WeaponManager.Reload.Reloading || !BotOwner.WeaponManager.IsWeaponReady ||
                    (BotOwner.WeaponManager.ShootController as Player.FirearmController)?.IsInReloadOperation() == true)
                {
                    return;
                }

                reloadingInProgress = false;
                // The used magazine becomes a loose spare only after the native reload settles.
                // Refill it once before marking this weapon's maintenance complete.
                bool refillQueued = FollowerOutOfCombatReloadPolicy.TryFillCarriedWeaponMagazines(BotOwner);
                BattleRecorder.RecordAmmoRefill(BotOwner, "pass", "afterReload", () => new { refillQueued });
                MarkReloadWeaponProcessed(reloadingWeaponId);
                ClearOutOfCombatReloadAttemptBudget(reloadingWeaponId);
                reloadingWeaponId = null;
                TryCompleteReturnAfterTopOffSwitch(selector);
                nextReloadCheckAt = Time.time + OutOfCombatReloadSlotCooldown;
                nextMagazineFillCheckAt = Time.time + OutOfCombatReloadFullCycleCooldown;
                return;
            }

            if (!BotOwner.WeaponManager.IsWeaponReady || BotOwner.WeaponManager.Reload.Reloading)
            {
                return;
            }
            if (AreAllReloadWeaponsProcessed())
            {
                if (Time.time >= nextMagazineFillCheckAt && FollowerOutOfCombatReloadPolicy.HasRefillWork(BotOwner))
                { ResetReloadState(); return; }
                if (!TryRestorePatrolReloadFinalSlot(selector))
                {
                    nextReloadCheckAt = Time.time + 0.25f;
                    return;
                }

                // Every carried weapon has reached a terminal reload decision for this patrol window.
                nextReloadCheckAt = Time.time + OutOfCombatReloadFullCycleCooldown;
                return;
            }

            // First prepare loose spare magazines from carried ammo. The native reload swaps one
            // into the weapon; the ejected magazine is refilled only after that reload settles.
            // Reload-switch decisions below then compare already-prepared magazines.
            if (!triedFillMagazines)
            {
                bool refillQueued = FollowerOutOfCombatReloadPolicy.TryFillCarriedWeaponMagazines(BotOwner);
                bool nativeFallback = false; // The shared bounded pass already owns this allocation.

                triedFillMagazines = true;
                BattleRecorder.RecordAmmoRefill(BotOwner, "pass", "completed", () => new { refillQueued, nativeFallback });
                nextReloadCheckAt = Time.time + OutOfCombatReloadCheckInterval;
                nextMagazineFillCheckAt = Time.time + OutOfCombatReloadFullCycleCooldown;
                return;
            }

            if (ShouldReloadCurrentWeaponOutOfCombat())
            {
                // A real reload/swap is starting for the currently selected weapon.
                // The weapon is only marked done after the reload animation has fully settled.
                EquipmentSlot currentSlot = selector.LastEquipmentSlot;
                string? currentWeaponId = GetReloadWeaponId(currentSlot);
                Weapon? currentWeapon = GetWeaponInSlot(currentSlot) ?? BotOwner.WeaponManager.CurrentWeapon;
                reloadSlotsTried.Add(currentSlot);
                reloadingInProgress = TryForceReloadCurrentWeaponOutOfCombat();
                reloadingWeaponId = reloadingInProgress ? currentWeaponId : null;
                if (!reloadingInProgress)
                {
                    RecordOutOfCombatReloadFailure(currentSlot, currentWeapon, "reloadRejected");
                }

                if (forcedTopOffSlot == currentSlot)
                {
                    if (!reloadingInProgress)
                    {
                        MarkReloadSlotFailed(currentSlot);
                        MarkReloadWeaponProcessed(currentWeaponId);
                        TryCompleteReturnAfterTopOffSwitch(selector);
                    }

                    forcedTopOffSlot = null;
                }
                else if (!reloadingInProgress)
                {
                    MarkReloadWeaponProcessed(currentWeaponId);
                }

                nextReloadCheckAt = Time.time + OutOfCombatReloadSlotCooldown;
                nextMagazineFillCheckAt = Time.time + OutOfCombatReloadActionCooldown;
                return;
            }

            if (TrySelectNextWeaponToTopOff(selector, out bool processedSlot))
            {
                // Switched to a weapon that still needs normal reload work; let EFT finish the switch,
                // then the next patrol tick will start reload from that weapon's slot.
                nextReloadCheckAt = Time.time + OutOfCombatReloadSlotCooldown;
                nextMagazineFillCheckAt = Time.time + OutOfCombatReloadActionCooldown;
                return;
            }

            if (processedSlot)
            {
                // This slot had no useful reload work after ammo/mag preparation. Wait before the
                // next slot so patrol does not churn through weapon checks in one frame.
                nextReloadCheckAt = Time.time + OutOfCombatReloadSlotCooldown;
                nextMagazineFillCheckAt = Time.time + OutOfCombatReloadFullCycleCooldown;
                return;
            }

            reloadSlotsTried.Clear();
            returnAfterTopOffSlot = null;
            nextReloadCheckAt = Time.time + OutOfCombatReloadFullCycleCooldown;
        }

        private bool TryHandleSkippedReloadStart()
        {
            if (BotOwner.WeaponManager.Reload.Reloading) return false;
            Weapon weapon = BotOwner.WeaponManager.CurrentWeapon;
            if (weapon == null || !FollowerReloadStartRecovery.TryConsume(BotOwner, weapon.Id, out string reason))
                return false;

            EquipmentSlot slot = BotOwner.WeaponManager.Selector.LastEquipmentSlot;
            reloadingInProgress = false;
            reloadingWeaponId = null;
            RecordOutOfCombatReloadFailure(slot, weapon, "nativeStartSkipped:" + reason);
            if (IsOutOfCombatReloadGiveUpActive(slot, weapon))
            {
                forcedTopOffSlot = null;
                TryCompleteReturnAfterTopOffSwitch(BotOwner.WeaponManager.Selector);
            }
            else
            {
                // One stationary retry, using the existing two-failure budget.
                // TryReload returning true does not prove its animation started.
                reloadSlotsTried.Remove(slot);
                forcedTopOffSlot = slot;
            }
            nextReloadCheckAt = Time.time + OutOfCombatReloadSlotCooldown;
            return true;
        }

        private bool ShouldReloadCurrentWeaponOutOfCombat()
        {
            if (BotOwner?.WeaponManager?.Reload == null)
            {
                return false;
            }

            Weapon currentWeapon = BotOwner.WeaponManager.CurrentWeapon;
            if (currentWeapon == null)
            {
                return false;
            }

            if (IsReloadWeaponProcessed(currentWeapon))
            {
                return false;
            }

            EquipmentSlot currentSlot = BotOwner.WeaponManager.Selector?.LastEquipmentSlot ?? EquipmentSlot.FirstPrimaryWeapon;
            if (IsPatrolSupportLauncher(currentSlot, currentWeapon))
                return CanMaintainPatrolSupportLauncher(currentSlot, currentWeapon);
            bool reloadLootedPrimaryLauncher = CanReloadLootedFirstPrimaryLauncher(currentSlot, currentWeapon);
            bool reloadLootedPrimaryPackage = CanReloadLootedWeaponPackage(currentSlot, currentWeapon);
            if (InteractableObjects.IsLootedWeapon(BotOwner, currentWeapon) &&
                !reloadLootedPrimaryLauncher &&
                !reloadLootedPrimaryPackage)
            {
                MarkReloadWeaponProcessed(currentWeapon.Id);
                return false;
            }

            if (IsOutOfCombatReloadGiveUpActive(currentSlot, currentWeapon))
            {
                return false;
            }

            if (reloadLootedPrimaryLauncher)
            {
                return true;
            }

            bool forceTopOffCurrentSlot =
                forcedTopOffSlot.HasValue &&
                currentSlot == forcedTopOffSlot.Value;

            // Chamber/OnlyBarrel support weapons do not always report magazine-style reload counts.
            if (currentWeapon.ReloadMode != Weapon.EReloadMode.ExternalMagazine)
            {
                // Chamber, revolver, shotgun, and internal-mag weapons rely on EFT's normal
                // reload path once compatible loose ammo exists.
                return FollowerOutOfCombatReloadPolicy.CanTopOffWeapon(BotOwner, currentWeapon);
            }

            EFT.InventoryLogic.Magazine? currentMagazine = currentWeapon.GetCurrentMagazine();
            int maxBulletCount = currentMagazine?.MaxCount ?? currentWeapon.GetMaxMagazineCount();
            if (maxBulletCount <= 0)
            {
                return false;
            }

            float reloadThreshold = BotOwner.Settings?.FileSettings?.Boss?.PERCENT_BULLET_TO_RELOAD ?? 0.6f;
            float currentRatio = (float)currentWeapon.GetCurrentMagazineCount() / maxBulletCount;
            if (!forceTopOffCurrentSlot && currentRatio >= reloadThreshold)
            {
                return false;
            }

            // For external-magazine weapons, only reload-swap if there is actually a better magazine available.
            // Loose-ammo top-off is handled by TryFillMagazines before this branch runs.
            return FollowerOutOfCombatReloadPolicy.HasBetterMagazine(BotOwner, currentWeapon);
        }

        private bool TryForceReloadCurrentWeaponOutOfCombat()
        {
            if (BotOwner?.WeaponManager?.Reload == null ||
                BotOwner.WeaponManager.Reload.Reloading ||
                BotOwner.WeaponManager.ShootController == null)
            {
                return false;
            }

            Weapon currentWeapon = BotOwner.WeaponManager.CurrentWeapon;
            if (currentWeapon == null)
            {
                return false;
            }

            EquipmentSlot currentSlot = BotOwner.WeaponManager.Selector?.LastEquipmentSlot ?? EquipmentSlot.FirstPrimaryWeapon;
            if (IsPatrolSupportLauncher(currentSlot, currentWeapon))
            {
                if (!CanMaintainPatrolSupportLauncher(currentSlot, currentWeapon)) return false;
                bool started = FollowerCombatCommon.TryStartActiveGrenadeLauncherLooseAmmoReload(
                    BotOwner, currentWeapon, out string blockReason);
                BattleRecorder.RecordGrenadeEvent(BotOwner, "launcherPatrolReload",
                    $"started={started}:block={blockReason}");
                return started;
            }
            if (InteractableObjects.IsLootedWeapon(BotOwner, currentWeapon))
            {
                if (CanReloadLootedFirstPrimaryLauncher(currentSlot, currentWeapon))
                {
                    return FollowerCombatCommon.TryStartActiveGrenadeLauncherLooseAmmoReload(
                        BotOwner,
                        currentWeapon,
                        out _);
                }

                if (!CanReloadLootedWeaponPackage(currentSlot, currentWeapon))
                {
                    return false;
                }
            }

            if (currentWeapon.ReloadMode != Weapon.EReloadMode.ExternalMagazine)
            {
                return BotOwner.WeaponManager.Reload.TryReload();
            }

            EFT.InventoryLogic.Magazine? bestMagazine = FollowerOutOfCombatReloadPolicy.FindBetterMagazine(BotOwner, currentWeapon);
            if (bestMagazine == null || bestMagazine.Count <= currentWeapon.GetCurrentMagazineCount())
            {
                return false;
            }

            if (InteractableObjects.IsLootedWeapon(BotOwner, currentWeapon) &&
                !InteractableObjects.IsApprovedLootedWeaponMagazine(BotOwner, currentWeapon, bestMagazine))
            {
                return false;
            }

            if (!BotOwner.WeaponManager.ShootController.CanStartReload())
            {
                return false;
            }

            return BotOwner.WeaponManager.Reload.TryReload();
        }

        private bool TrySelectNextWeaponToTopOff(BotWeaponSelector selector, out bool processedSlot)
        {
            processedSlot = false;
            EquipmentSlot currentSlot = selector.LastEquipmentSlot;

            if (TrySelectWeaponToTopOff(selector, currentSlot, out processedSlot) || processedSlot)
            {
                return !processedSlot;
            }

            foreach (EquipmentSlot slot in ReloadSlotOrder)
            {
                if (slot == currentSlot)
                {
                    continue;
                }

                if (TrySelectWeaponToTopOff(selector, slot, out processedSlot) || processedSlot)
                {
                    return !processedSlot;
                }
            }

            return false;
        }

        private bool TrySelectWeaponToTopOff(BotWeaponSelector selector, EquipmentSlot slot, out bool processedSlot)
        {
            processedSlot = false;
            EquipmentSlot previousSlot = selector.LastEquipmentSlot;
            Weapon? weapon = GetWeaponInSlot(slot);
            if (weapon == null || IsReloadWeaponProcessed(weapon))
            {
                return false;
            }

            // Defer optional launcher maintenance without consuming its per-window
            // budget while the primary, safety or another command still has priority.
            if (IsPatrolSupportLauncher(slot, weapon) &&
                (!IsReloadSlotProcessed(EquipmentSlot.FirstPrimaryWeapon) || !IsSafeForPatrolSupportLauncher())) return false;

            if (reloadSlotsTried.Contains(slot))
            {
                return false;
            }

            bool reloadLootedPrimaryLauncher = CanReloadLootedFirstPrimaryLauncher(slot, weapon);
            bool reloadLootedPrimaryPackage = CanReloadLootedWeaponPackage(slot, weapon);
            if (InteractableObjects.IsLootedWeapon(BotOwner, weapon) &&
                !reloadLootedPrimaryLauncher &&
                !reloadLootedPrimaryPackage)
            {
                MarkReloadWeaponProcessed(weapon.Id);
                processedSlot = true;
                return false;
            }

            if (IsOutOfCombatReloadGiveUpActive(slot, weapon))
            {
                MarkReloadWeaponProcessed(weapon.Id);
                processedSlot = true;
                return false;
            }

            if (!ShouldReloadWeaponInSlot(slot, weapon))
            {
                // No ammo, no better magazine, or already cooling down: this weapon is done for
                // the current patrol window and should not be reconsidered until patrol restarts.
                MarkReloadWeaponProcessed(weapon.Id);
                processedSlot = true;
                return false;
            }

            if (previousSlot == slot)
            {
                if (ShouldReloadCurrentWeaponOutOfCombat())
                {
                    return true;
                }

                if (forcedTopOffSlot == slot)
                {
                    forcedTopOffSlot = null;
                }

                reloadSlotsTried.Add(slot);
                MarkReloadWeaponProcessed(weapon.Id);
                processedSlot = true;
                return false;
            }

            if (IsOutOfCombatReloadSwitchBudgetSpent(slot, weapon))
            {
                MarkReloadWeaponProcessed(weapon.Id);
                processedSlot = true;
                return false;
            }

            bool switched = RequestPatrolWeaponSlot(selector, slot);

            if (switched)
            {
                RecordOutOfCombatReloadSwitchAttempt(slot, weapon);
                forcedTopOffSlot = slot;
                if (previousSlot != slot && !reloadLootedPrimaryLauncher)
                {
                    returnAfterTopOffSlot = NormalizePatrolReturnSlot(selector, previousSlot);
                }
            }

            return switched;
        }

        private bool ShouldReloadWeaponInSlot(EquipmentSlot slot)
        {
            Weapon? weapon = GetWeaponInSlot(slot);
            if (weapon == null)
            {
                return false;
            }

            return ShouldReloadWeaponInSlot(slot, weapon);
        }

        private bool ShouldReloadWeaponInSlot(EquipmentSlot slot, Weapon weapon)
        {
            if (IsReloadWeaponProcessed(weapon))
            {
                return false;
            }

            if (IsPatrolSupportLauncher(slot, weapon))
                return !IsOutOfCombatReloadGiveUpActive(slot, weapon) && !IsReloadSlotRetryCoolingDown(slot) &&
                       CanMaintainPatrolSupportLauncher(slot, weapon);

            bool reloadLootedPrimaryLauncher = CanReloadLootedFirstPrimaryLauncher(slot, weapon);
            bool reloadLootedPrimaryPackage = CanReloadLootedWeaponPackage(slot, weapon);
            if (InteractableObjects.IsLootedWeapon(BotOwner, weapon) &&
                !reloadLootedPrimaryLauncher &&
                !reloadLootedPrimaryPackage)
            {
                return false;
            }

            if (IsOutOfCombatReloadGiveUpActive(slot, weapon))
            {
                return false;
            }

            if (IsReloadSlotRetryCoolingDown(slot))
            {
                return false;
            }

            if (reloadLootedPrimaryLauncher)
            {
                return true;
            }

            if (weapon.ReloadMode == Weapon.EReloadMode.ExternalMagazine)
            {
                return FollowerOutOfCombatReloadPolicy.HasBetterMagazine(BotOwner, weapon);
            }

            return FollowerOutOfCombatReloadPolicy.CanTopOffWeapon(BotOwner, weapon);
        }

        private bool IsPatrolSupportLauncher(EquipmentSlot slot, Weapon? weapon) =>
            slot == EquipmentSlot.SecondPrimaryWeapon && weapon != null &&
            FollowerCombatCommon.IsGrenadeLauncherWeapon(weapon) &&
            !FollowerCombatCommon.IsSingleUseLauncherWeapon(weapon) &&
            !InteractableObjects.IsLootedWeapon(BotOwner, weapon);

        private bool CanMaintainPatrolSupportLauncher(EquipmentSlot slot, Weapon weapon) =>
            IsPatrolSupportLauncher(slot, weapon) && IsReloadSlotProcessed(EquipmentSlot.FirstPrimaryWeapon) &&
            !IsOutOfCombatReloadGiveUpActive(slot, weapon) && !IsReloadSlotRetryCoolingDown(slot) &&
            IsSafeForPatrolSupportLauncher() && FollowerCombatCommon.CanReloadGrenadeLauncherFromLooseAmmo(BotOwner, weapon);

        private bool IsSafeForPatrolSupportLauncher()
        {
            if (BotOwner == null || BotOwner.IsDead || BotOwner.Memory.IsUnderFire ||
                BotFollowerPlayer.IsEnemyInfoAlive(BotOwner.Memory.GoalEnemy) || HasVisibleKnownEnemy() ||
                FollowerCombatCommon.WasHitRecently(BotOwner, 3f) ||
                BotOwner.BewareGrenade?.ShallRunAway() == true || BotOwner.BewareBTR?.ShallRunAway() == true ||
                BotOwner.WeaponManager?.Grenades?.ThrowindNow == true || BotOwner.WeaponManager?.Grenades?.ReadyToThrow == true ||
                Utils.FollowerMedical.IsUsingMedical(BotOwner) || BotOwner.Medecine?.FirstAid?.Have2Do == true ||
                BotOwner.Medecine?.SurgicalKit?.HaveWork == true) return false;
            var follower = followerData ?? BossPlayers.Instance?.GetFollower(BotOwner);
            return follower != null && !follower.IsBackpackInspectionActive &&
                !(follower.TryPeekActiveCommand(out var command, out _, out _) && command != FollowerCommandType.None);
        }

        private bool CanReloadLootedFirstPrimaryLauncher(EquipmentSlot slot, Weapon weapon)
        {
            return slot == EquipmentSlot.FirstPrimaryWeapon &&
                   InteractableObjects.IsLootedWeapon(BotOwner, weapon) &&
                   FollowerCombatCommon.CanReloadGrenadeLauncherFromLooseAmmo(BotOwner, weapon);
        }

        private bool CanReloadLootedWeaponPackage(EquipmentSlot slot, Weapon weapon)
        {
            // An acquired operational weapon may reload only from a registered magazine which
            // the shared supply allocation does not reserve for an earlier-priority weapon.
            return ReloadSlotOrder.Contains(slot) &&
                   weapon?.ReloadMode == Weapon.EReloadMode.ExternalMagazine &&
                   InteractableObjects.IsLootedWeapon(BotOwner, weapon) &&
                   FollowerOutOfCombatReloadPolicy.HasBetterMagazine(BotOwner, weapon);
        }

        private void MarkReloadSlotFailed(EquipmentSlot slot)
        {
            reloadSlotRetryAfter[slot] = Time.time + OutOfCombatReloadFullCycleCooldown;
            reloadSlotsTried.Add(slot);
        }

        private bool IsReloadSlotRetryCoolingDown(EquipmentSlot slot)
        {
            return reloadSlotRetryAfter.TryGetValue(slot, out float retryAt) && Time.time < retryAt;
        }

        private bool IsOutOfCombatReloadGiveUpActive(EquipmentSlot slot, Weapon weapon)
        {
            string key = GetOutOfCombatReloadAttemptKey(slot, weapon);
            if (!reloadGiveUpUntilByWeapon.TryGetValue(key, out float retryAt))
            {
                return false;
            }

            if (Time.time < retryAt)
            {
                return true;
            }

            reloadGiveUpUntilByWeapon.Remove(key);
            reloadSwitchAttemptsByWeapon.Remove(key);
            reloadFailuresByWeapon.Remove(key);
            return false;
        }

        private bool IsOutOfCombatReloadSwitchBudgetSpent(EquipmentSlot slot, Weapon weapon)
        {
            if (IsOutOfCombatReloadGiveUpActive(slot, weapon))
            {
                return true;
            }

            string key = GetOutOfCombatReloadAttemptKey(slot, weapon);
            if (!reloadSwitchAttemptsByWeapon.TryGetValue(key, out int attempts) ||
                attempts < OutOfCombatReloadMaxSwitchAttemptsPerWeapon)
            {
                return false;
            }

            GiveUpOutOfCombatReload(slot, weapon, $"switchAttempts={attempts}");
            return true;
        }

        private void RecordOutOfCombatReloadSwitchAttempt(EquipmentSlot slot, Weapon weapon)
        {
            string key = GetOutOfCombatReloadAttemptKey(slot, weapon);
            int attempts = reloadSwitchAttemptsByWeapon.TryGetValue(key, out int currentAttempts)
                ? currentAttempts + 1
                : 1;
            reloadSwitchAttemptsByWeapon[key] = attempts;
        }

        private void RecordOutOfCombatReloadFailure(EquipmentSlot slot, Weapon? weapon, string reason)
        {
            if (weapon == null || IsOutOfCombatReloadGiveUpActive(slot, weapon))
            {
                return;
            }

            string key = GetOutOfCombatReloadAttemptKey(slot, weapon);
            int failures = reloadFailuresByWeapon.TryGetValue(key, out int currentFailures)
                ? currentFailures + 1
                : 1;
            reloadFailuresByWeapon[key] = failures;

            if (failures >= OutOfCombatReloadMaxFailedReloadsPerWeapon)
            {
                GiveUpOutOfCombatReload(slot, weapon, $"{reason}:failures={failures}");
            }
        }

        private void GiveUpOutOfCombatReload(EquipmentSlot slot, Weapon weapon, string reason)
        {
            string key = GetOutOfCombatReloadAttemptKey(slot, weapon);
            float retryAt = Time.time + OutOfCombatReloadGiveUpCooldown;
            reloadGiveUpUntilByWeapon[key] = retryAt;
            reloadSlotRetryAfter[slot] = retryAt;
            reloadSlotsTried.Add(slot);
            MarkReloadWeaponProcessed(weapon.Id);

            Modules.Logger.LogInfo(
                $"[PatrolReload] Giving up out-of-combat reload top-off for {BotOwner?.Profile?.Nickname ?? BotOwner?.name ?? "<unknown>"} " +
                $"slot={slot} weaponId={weapon.Id} template={weapon.TemplateId} reason={reason}");
        }

        private void ClearOutOfCombatReloadAttemptBudget(string? weaponId)
        {
            if (string.IsNullOrEmpty(weaponId))
            {
                return;
            }

            reloadSwitchAttemptsByWeapon.Remove(weaponId);
            reloadFailuresByWeapon.Remove(weaponId);
            reloadGiveUpUntilByWeapon.Remove(weaponId);
        }

        private static string GetOutOfCombatReloadAttemptKey(EquipmentSlot slot, Weapon? weapon)
        {
            return !string.IsNullOrEmpty(weapon?.Id) ? weapon.Id : slot.ToString();
        }

        private bool AreAllReloadWeaponsProcessed()
        {
            // Missing slots count as processed; real weapons must be marked by id.
            foreach (EquipmentSlot slot in ReloadSlotOrder)
            {
                if (!IsReloadSlotProcessed(slot))
                {
                    return false;
                }
            }

            return true;
        }

        private bool IsReloadSlotProcessed(EquipmentSlot slot)
        {
            Weapon? weapon = GetWeaponInSlot(slot);
            return weapon == null || IsReloadWeaponProcessed(weapon);
        }

        private bool IsReloadWeaponProcessed(Weapon weapon)
        {
            return !string.IsNullOrEmpty(weapon.Id) && reloadWeaponsProcessed.Contains(weapon.Id);
        }

        private string? GetReloadWeaponId(EquipmentSlot slot)
        {
            return GetWeaponInSlot(slot)?.Id;
        }

        private void MarkReloadWeaponProcessed(EquipmentSlot slot)
        {
            MarkReloadWeaponProcessed(GetReloadWeaponId(slot));
        }

        private void MarkReloadWeaponProcessed(string? weaponId)
        {
            if (!string.IsNullOrEmpty(weaponId))
            {
                reloadWeaponsProcessed.Add(weaponId);
            }
        }

        private static bool IsInventoryEnumerationMutation(InvalidOperationException ex)
        {
            return ex.Message?.IndexOf("Collection was modified", StringComparison.OrdinalIgnoreCase) >= 0;
        }

        private void CapturePatrolReloadFinalSlot(BotWeaponSelector selector)
        {
            if (patrolReloadFinalSlot.HasValue || selector == null)
            {
                return;
            }

            patrolReloadFinalSlot = NormalizePatrolReturnSlot(selector, selector.LastEquipmentSlot);
        }

        private EquipmentSlot NormalizePatrolReturnSlot(BotWeaponSelector selector, EquipmentSlot requestedSlot)
        {
            if ((requestedSlot == EquipmentSlot.FirstPrimaryWeapon ||
                 requestedSlot == EquipmentSlot.SecondPrimaryWeapon) &&
                GetWeaponInSlot(requestedSlot) != null)
            {
                return requestedSlot;
            }

            EquipmentSlot mainSlot = selector._mainWeapon;
            if ((mainSlot == EquipmentSlot.FirstPrimaryWeapon ||
                 mainSlot == EquipmentSlot.SecondPrimaryWeapon) &&
                GetWeaponInSlot(mainSlot) != null)
            {
                return mainSlot;
            }

            if (GetWeaponInSlot(EquipmentSlot.FirstPrimaryWeapon) != null)
            {
                return EquipmentSlot.FirstPrimaryWeapon;
            }

            return GetWeaponInSlot(EquipmentSlot.SecondPrimaryWeapon) != null
                ? EquipmentSlot.SecondPrimaryWeapon
                : requestedSlot;
        }

        private bool TryCompleteReturnAfterTopOffSwitch(BotWeaponSelector selector)
        {
            if (!returnAfterTopOffSlot.HasValue)
            {
                return true;
            }

            EquipmentSlot targetSlot = NormalizePatrolReturnSlot(selector, returnAfterTopOffSlot.Value);
            returnAfterTopOffSlot = targetSlot;
            if (GetWeaponInSlot(targetSlot) == null)
            {
                returnAfterTopOffSlot = null;
                return true;
            }

            if (IsPatrolWeaponSlotConfirmed(selector, targetSlot))
            {
                returnAfterTopOffSlot = null;
                return true;
            }

            if (selector == null || selector.IsChanging || !selector.IsWeaponReady ||
                BotOwner?.WeaponManager?.IsWeaponReady != true)
            {
                return false;
            }

            RequestPatrolWeaponSlot(selector, targetSlot);
            return false;
        }

        private bool TryConfirmForcedTopOffSwitch(BotWeaponSelector selector)
        {
            if (!forcedTopOffSlot.HasValue)
            {
                return true;
            }

            EquipmentSlot targetSlot = forcedTopOffSlot.Value;
            Weapon? targetWeapon = GetWeaponInSlot(targetSlot);
            if (targetWeapon == null)
            {
                forcedTopOffSlot = null;
                return true;
            }

            // A terminal top-off decision may queue restoration of the prior weapon. Do not let
            // the completed target keep fighting that restoration on later patrol ticks.
            if (IsReloadWeaponProcessed(targetWeapon))
            {
                forcedTopOffSlot = null;
                return true;
            }

            if (IsPatrolWeaponSlotConfirmed(selector, targetSlot))
            {
                return true;
            }

            if (selector == null || selector.IsChanging || !selector.IsWeaponReady ||
                BotOwner?.WeaponManager?.IsWeaponReady != true)
            {
                return false;
            }

            if (IsOutOfCombatReloadSwitchBudgetSpent(targetSlot, targetWeapon))
            {
                forcedTopOffSlot = null;
                return true;
            }

            RecordOutOfCombatReloadSwitchAttempt(targetSlot, targetWeapon);
            RequestPatrolWeaponSlot(selector, targetSlot);
            return false;
        }

        private bool TryRestorePatrolReloadFinalSlot(BotWeaponSelector selector)
        {
            CapturePatrolReloadFinalSlot(selector);
            if (!patrolReloadFinalSlot.HasValue)
            {
                return true;
            }

            returnAfterTopOffSlot = patrolReloadFinalSlot;
            return TryCompleteReturnAfterTopOffSwitch(selector);
        }

        private bool IsPatrolWeaponSlotConfirmed(BotWeaponSelector selector, EquipmentSlot slot)
        {
            Weapon? targetWeapon = GetWeaponInSlot(slot);
            Weapon? handsWeapon = BotOwner?.GetPlayer?.HandsController?.Item as Weapon;
            return selector != null &&
                   targetWeapon != null &&
                   handsWeapon != null &&
                   selector.LastEquipmentSlot == slot &&
                   !selector.IsChanging &&
                   selector.IsWeaponReady &&
                   BotOwner?.WeaponManager?.IsWeaponReady == true &&
                   string.Equals(targetWeapon.Id, handsWeapon.Id, StringComparison.Ordinal);
        }

        private static bool RequestPatrolWeaponSlot(BotWeaponSelector selector, EquipmentSlot slot)
        {
            return selector.TryChangeToSlot(slot, false);
        }

        private Weapon? GetWeaponInSlot(EquipmentSlot slot)
        {
            if (BotOwner?.GetPlayer?.InventoryController?.Inventory?.Equipment == null)
            {
                return null;
            }

            return BotOwner.GetPlayer.InventoryController.Inventory.Equipment.GetSlot(slot)?.ContainedItem as Weapon;
        }
    }

    internal static class FollowerOutOfCombatReloadPolicy
    {
        private sealed class SupplyState { internal int Revision; }
        private static readonly ConditionalWeakTable<BotOwner, SupplyState> Supplies = new ConditionalWeakTable<BotOwner, SupplyState>();
        internal static int SupplyRevision(BotOwner bot) => bot != null && Supplies.TryGetValue(bot, out var state) ? state.Revision : 0;
        internal static void NotifySupplyChanged(BotOwner bot) { if (bot != null) Supplies.GetValue(bot, _ => new SupplyState()).Revision++; }
        internal static bool HasRefillWork(BotOwner bot) => BuildRefillBudget(bot).HasReachableRefill;
        private const int MinimumBetterMagazineGain = 2;

        private static readonly EquipmentSlot[] WeaponSlotsToTopOff =
        {
            EquipmentSlot.FirstPrimaryWeapon,
            EquipmentSlot.SecondPrimaryWeapon,
            EquipmentSlot.Holster
        };

        public static bool CanTopOffWeapon(BotOwner botOwner, Weapon weapon)
        {
            if (botOwner?.GetPlayer?.InventoryController == null || weapon == null)
            {
                return false;
            }

            if (IsLauncherWeapon(weapon))
            {
                // EFT's launcher reload checks can trigger automatic weapon switching when a
                // one-shot launcher cannot reload. Reusable owned support launchers use the
                // explicit patrol queue admission instead of this generic rifle top-off path.
                return false;
            }

            // External-mag weapons are allowed to reload only through a prepared better magazine.
            // Other reload modes only need compatible loose ammo and then use EFT's normal reload.
            if (HasBetterMagazine(botOwner, weapon))
            {
                return true;
            }

            if (weapon.ReloadMode == Weapon.EReloadMode.ExternalMagazine)
            {
                return false;
            }

            EFT.InventoryLogic.Magazine? currentMagazine = weapon.GetCurrentMagazine();
            int currentCount = GetCurrentLoadedCount(weapon);
            int maxCount = GetCurrentCapacity(weapon, currentMagazine);
            if (maxCount <= 0 || currentCount >= maxCount)
            {
                return false;
            }

            return HasCompatibleLooseAmmo(botOwner, weapon, currentMagazine);
        }

        public static bool HasBetterMagazine(BotOwner botOwner, Weapon weapon) => FindBetterMagazine(botOwner, weapon) != null;

        internal static EFT.InventoryLogic.Magazine FindBetterMagazine(BotOwner botOwner, Weapon weapon)
        {
            if (botOwner?.GetPlayer?.InventoryController == null || weapon == null)
            {
                return null;
            }

            if (IsLauncherWeapon(weapon))
            {
                return null;
            }

            Slot magazineSlot = weapon.GetMagazineSlot();
            if (magazineSlot == null)
            {
                return null;
            }

            bool lootedWeapon = InteractableObjects.IsLootedWeapon(botOwner, weapon);
            var budget = BuildRefillBudget(botOwner);
            int currentCount = weapon.GetCurrentMagazineCount();
            var magazines = new Il2CppSystem.Collections.Generic.List<EFT.InventoryLogic.Magazine>();
            EFT.InventoryLogic.Magazine best = null;
            botOwner.GetPlayer.InventoryController.GetReachableItemsOfTypeNonAlloc<EFT.InventoryLogic.Magazine>(magazines, null);
            foreach (EFT.InventoryLogic.Magazine magazine in magazines)
            {
                if (magazine == null ||
                    !budget.Owns(weapon, magazine) ||
                    IsInstalledInWeaponTree(magazine) ||
                    (lootedWeapon &&
                     !InteractableObjects.IsApprovedLootedWeaponMagazine(botOwner, weapon, magazine)) ||
                    magazine.Count - currentCount < MinimumBetterMagazineGain)
                {
                    continue;
                }

                if (EFT.InventoryLogic.ItemManipulator.CheckMoveIgnoringTargetItem(
                        magazine,
                        magazineSlot,
                        botOwner.GetPlayer.InventoryController).Succeeded)
                {
                    if (best == null || magazine.Count > best.Count) best = magazine;
                }
            }

            return best;
        }

        public static bool TryFillCarriedWeaponMagazines(BotOwner botOwner)
        {
            if (botOwner?.GetPlayer?.InventoryController?.Inventory?.Equipment == null)
            {
                return false;
            }

            bool filledAny = false;
            var budget = BuildRefillBudget(botOwner);
            foreach (EquipmentSlot slot in WeaponSlotsToTopOff)
            {
                Weapon? weapon = botOwner.GetPlayer.InventoryController.Inventory.Equipment.GetSlot(slot)?.ContainedItem as Weapon;
                if (weapon == null ||
                    IsLauncherWeapon(weapon) ||
                    weapon.ReloadMode != Weapon.EReloadMode.ExternalMagazine)
                {
                    if (weapon != null)
                        BattleRecorder.RecordAmmoRefill(botOwner, "weapon", "excluded", () => new
                        {
                            slot = slot.ToString(), id = weapon.Id, template = weapon.TemplateId.ToString(),
                            looted = InteractableObjects.IsLootedWeapon(botOwner, weapon), reloadMode = weapon.ReloadMode.ToString()
                        });
                    // Chamber/internal non-launcher weapons have no magazine top-off stage; their normal reload consumes loose ammo.
                    continue;
                }

                filledAny |= TryFillReachableSpareMagazines(botOwner, weapon, budget);
            }

            return filledAny;
        }

        private static bool HasCompatibleLooseAmmo(BotOwner botOwner, Weapon weapon, EFT.InventoryLogic.Magazine? currentMagazine)
        {
            if (botOwner?.GetPlayer?.InventoryController == null || weapon == null)
            {
                return false;
            }

            Slot? chamber = weapon.HasChambers && weapon.Chambers?.Length > 0
                ? weapon.Chambers[0]
                : null;
            if (chamber == null && currentMagazine == null)
            {
                return false;
            }

            var ammos = new Il2CppSystem.Collections.Generic.List<EFT.InventoryLogic.Ammo>();
            botOwner.GetPlayer.InventoryController.GetAcceptableItemsNonAlloc<EFT.InventoryLogic.Ammo>(
                BotReload._availableEquipmentSlots,
                ammos,
                new Func<EFT.InventoryLogic.Ammo, bool>(ammo =>
                    ammo != null &&
                    ammo.StackObjectsCount > 0 &&
                    ((chamber != null && chamber.CanAccept(ammo)) ||
                     currentMagazine?.Cartridges?.Filters?.CheckItemFilter(ammo) == true) &&
                    ammo.CheckAction(null).Succeeded),
                null);

            return ammos.Count > 0;
        }

        private static bool TryFillReachableSpareMagazines(BotOwner botOwner, Weapon weapon, FollowerWeaponSupplyBudget budget = null)
        {
            if (botOwner?.GetPlayer?.InventoryController == null || weapon == null)
            {
                return false;
            }

            Slot magazineSlot = weapon.GetMagazineSlot();
            if (magazineSlot == null)
            {
                return false;
            }

            bool filledAny = false;
            var magazines = new Il2CppSystem.Collections.Generic.List<EFT.InventoryLogic.Magazine>();
            botOwner.GetPlayer.InventoryController.GetReachableItemsOfTypeNonAlloc<EFT.InventoryLogic.Magazine>(
                magazines,
                new Func<EFT.InventoryLogic.Magazine, bool>(magazine =>
                    magazine != null &&
                    !IsInstalledInWeaponTree(magazine) &&
                    magazine.Count < magazine.MaxCount));

            foreach (EFT.InventoryLogic.Magazine magazine in magazines)
            {
                // Simulated moves remove/restore items in the live inventory. Run them only
                // after collecting candidates, so rollback cannot invalidate the inventory scan.
                if (!EFT.InventoryLogic.ItemManipulator.CheckMoveIgnoringTargetItem(
                    magazine,
                    magazineSlot,
                    botOwner.GetPlayer.InventoryController).Succeeded)
                {
                    continue;
                }

                // Partial fills are intentional: a 10-round stack should turn a 0/11 pistol mag into 10/11.
                filledAny |= TryFillMagazineWithLooseAmmo(botOwner, magazine, weapon, budget);
            }

            return filledAny;
        }

        private static FollowerWeaponSupplyBudget BuildRefillBudget(BotOwner botOwner) =>
            FollowerWeaponSupplyBudget.Build(botOwner.GetPlayer.InventoryController.Inventory.Equipment,
                (weapon, magazine) => !InteractableObjects.IsLootedWeapon(botOwner, weapon) ||
                    InteractableObjects.IsApprovedLootedWeaponMagazine(botOwner, weapon, magazine),
                ammo => ammo.CheckAction(null).Succeeded && !AllegianceScavCargo.HasMixedStack(botOwner, ammo), spareFirst: true);

        internal static bool TryFillMagazineWithLooseAmmo(BotOwner botOwner, EFT.InventoryLogic.Magazine magazine,
            Weapon weapon, FollowerWeaponSupplyBudget budget = null)
        {
            if (botOwner?.GetPlayer?.InventoryController == null ||
                TeammateGearSwap.Current?.Bot == botOwner ||
                weapon == null ||
                magazine?.Cartridges?.Filters == null ||
                IsInstalledInWeaponTree(magazine) ||
                magazine.MaxCount <= 0 ||
                magazine.Count >= magazine.MaxCount)
            {
                return false;
            }

            budget = budget ?? BuildRefillBudget(botOwner);
            if (!budget.Owns(weapon, magazine)) return false;

            var ammos = new Il2CppSystem.Collections.Generic.List<EFT.InventoryLogic.Ammo>();
            int compatibleStacks = 0;
            int blockedStacks = 0;
            string blockedReason = null;
            botOwner.GetPlayer.InventoryController.GetAcceptableItemsNonAlloc<EFT.InventoryLogic.Ammo>(
                BotReload._availableEquipmentSlots,
                ammos,
                new Func<EFT.InventoryLogic.Ammo, bool>(ammo =>
                {
                    if (ammo == null || budget.Fill(magazine, ammo) <= 0 || ammo.StackObjectsCount <= 0 || !magazine.Cartridges.Filters.CheckItemFilter(ammo)) return false;
                    compatibleStacks++;
                    var admission = ammo.CheckAction(null);
                    bool accepted = admission.Succeeded;
                    if (!accepted)
                    {
                        blockedStacks++;
#if DEBUG
                        if (blockedReason == null) blockedReason = admission.Error?.ToString();
#endif
                    }
                    return accepted;
                }),
                null);

            EFT.InventoryLogic.Ammo? bestAmmo = null;
            foreach (EFT.InventoryLogic.Ammo ammo in ammos)
            {
                if (bestAmmo == null || ammo.StackObjectsCount > bestAmmo.StackObjectsCount)
                {
                    bestAmmo = ammo;
                }
            }

            if (bestAmmo == null)
            {
                BattleRecorder.RecordAmmoRefill(botOwner, "magazine", "noEligibleLooseAmmo", () => new
                { id = magazine.Id, template = magazine.TemplateId.ToString(), rounds = magazine.Count, capacity = magazine.MaxCount,
                    compatibleStacks, blockedStacks, blockedReason });
                return false;
            }

            int roundsToMove = Math.Min(budget.Fill(magazine, bestAmmo), Math.Min(magazine.MaxCount - magazine.Count, bestAmmo.StackObjectsCount));
            if (roundsToMove <= 0)
            {
                return false;
            }

            var result = magazine.Apply(botOwner.GetPlayer.InventoryController, bestAmmo, roundsToMove, true);
            if (result.Failed)
            {
                BattleRecorder.RecordAmmoRefill(botOwner, "transfer", "applyRejected", () => new
                {
                    magazineId = magazine.Id, ammoId = bestAmmo.Id, ammoTemplate = bestAmmo.TemplateId.ToString(), roundsToMove,
                    errorType = result.Error?.GetType().FullName, error = result.Error?.ToString(),
                    controllerType = botOwner.GetPlayer.InventoryController.GetType().FullName,
                    magazineExamined = botOwner.GetPlayer.InventoryController.Examined(magazine),
                    ammoExamined = botOwner.GetPlayer.InventoryController.Examined(bestAmmo),
                    magazineParentType = magazine.Parent?.Container?.GetType().FullName,
                    magazineParent = magazine.Parent?.Container?.ParentItem?.Id,
                    ammoParent = bestAmmo.Parent?.Container?.ParentItem?.Id
                });
                return false;
            }

            BattleRecorder.RecordAmmoRefill(botOwner, "transfer", "queued", () => new
            { magazineId = magazine.Id, before = magazine.Count, ammoId = bestAmmo.Id, available = bestAmmo.StackObjectsCount, roundsToMove });
            var beforeRefill = AllegianceScavCargo.CaptureCommandedLoot(botOwner);
            bool givenSource = AllegianceScavCargo.GetPureGivenIds(botOwner).Contains(bestAmmo.Id);
            botOwner.GetPlayer.InventoryController.TryRunNetworkTransaction(result, new Action<Comfort.Common.IResult>(completion =>
            {
                try
                {
                    if (completion.Succeed)
                        AllegianceScavCargo.TrackMagazineRefill(botOwner, magazine, beforeRefill, givenSource);
#if DEBUG
                    BattleRecorder.RecordAmmoRefill(botOwner, "transfer", "callback", () => new
                    { magazineId = magazine.Id, rounds = magazine.Count, ammoId = bestAmmo.Id, remaining = bestAmmo.StackObjectsCount,
                        success = completion.Succeed, result = completion.ToString() });
#endif
                }
                catch (Exception ex) { Modules.Logger.LogError("[MagazineSupply] Refill ownership tracking failed: " + ex); }
            }));
            return true;
        }

        private static bool IsInstalledInWeaponTree(Item item)
        {
            if (item == null)
            {
                return false;
            }

            foreach (Item parent in item.GetAllParentItems())
            {
                if (parent is Weapon)
                {
                    return true;
                }
            }

            return false;
        }

        private static bool IsLauncherWeapon(Weapon weapon)
        {
            return FollowerCombatCommon.IsGrenadeLauncherWeapon(weapon);
        }

        private static int GetCurrentLoadedCount(Weapon weapon)
        {
            if (weapon.ReloadMode == Weapon.EReloadMode.OnlyBarrel)
            {
                return weapon.ChamberAmmoCount;
            }

            return weapon.GetCurrentMagazineCount();
        }

        private static int GetCurrentCapacity(Weapon weapon, EFT.InventoryLogic.Magazine? currentMagazine)
        {
            if (weapon.ReloadMode == Weapon.EReloadMode.OnlyBarrel && weapon.Chambers != null)
            {
                return weapon.Chambers.Length;
            }

            return currentMagazine?.MaxCount ?? weapon.GetMaxMagazineCount();
        }
    }

}
