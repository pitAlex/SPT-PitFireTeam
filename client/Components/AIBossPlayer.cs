using Comfort.Common;
using EFT;
using EFT.Interactive;
using EFT.InventoryLogic;
using pitTeam.BigBrain;
using pitTeam.Modules;
using pitTeam.Patches;
using pitTeam.Utils;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;
using UnityEngine;
using UnityEngine.AI;


using EventInfo = GlobalEventDispatcher.PhraseDelegateInfo;
using GestusInfo = BotReceiverGestus;
using Il2CppInterop.Runtime.Injection;

namespace pitTeam.Components
{
    public class pitAIBossPlayer : AIBossPlayer
    {
        private AIBossPlayerLogic aBossLogic;

        private BotsGroup _group = null;

        private BotsController _botsController;

        public BotsGroup bossGroup
        {
            get { return _group; }
            set
            {
                if (_group != null)
                {
                    _group.OnReportEnemy -= OnReportEnemy;
                    UnsubscribeBossGroupStaticUpdate();
                }
                _group = value;
                if (_group != null)
                {
                    _group.OnReportEnemy += OnReportEnemy;
                    SubscribeBossGroupStaticUpdate();
                }
            }
        }

        public readonly Player realPlayer;
        internal Action RestoreKnightLoyalty;
        public CombatEvents CombatEvents { get; } = new CombatEvents();

        private List<BotOwner> bossEnemies = new List<BotOwner>();
        private const float TeamStatusGestureDistance = 20f;
        private const float ContactLookDistance = 45f;
        private const float ContactConeMinDot = 0.45f;
        private const float ContactRepeatWindowSeconds = 5f;
        private const float ContactRepeatMinimumSeconds = 0.35f;
        private const float ContactApproachDurationSeconds = 20f;
        private const float ContactApproachArriveDistance = 1.5f;
        private const float GestureCommandDistance = 20f;
        private const float HoldGestureDistance = 25f;
        private const float PhraseCommandDistance = 30f;
        private const float StopPhraseDistance = 35f;
        private const float LootCarrierCommandDistance = 22f;
        private const float CommandLookOverrideMinSeconds = 1.5f;
        private const float CommandLookOverrideMaxSeconds = 3.5f;
        private const float ComeWithMeMaxDistance = 30f;
        private const float DefaultGoToDistance = 50f;
        private const float CombatThereMaxDistance = 30f;
        private const float RegroupCloseNavDistance = 8f;
        private const float RegroupSameLevelTolerance = 1.75f;
        private const float FriendlyDownVisibilityDistance = 60f;
        private const float FriendlyDownObserveWindow = 60f;
        private const float FriendlyDownPollMs = 3000f;
        private const float PostCombatClearChance = 0.35f;
        private const float PostCombatClearPermitSeconds = 2.5f;
        private const float TeamStatusDebounceSeconds = 0.08f;
        private const float AttentionCommandDebounceSeconds = 0.35f;
        private const float OrderedLauncherSecondSuppressMaxEnemyDistance = 120f;
        private const float SuppressTargetLookMaxAngleDegrees = 7f;
        private const float SuppressRetargetStaleEnemySeconds = 2f;
        private const float ContactHelpCancelMaxDistance = 50f;
        private float _ignoreNextThereGestureUntil;
        private float _nextThereGestureAt;
        private int _advanceOrderSequence;
        private float _lastTeamStatusCommandAt = -999f;
        private float _lastAttentionCommandAt = -999f;
        private float _lastContactPhraseAt = -999f;
        private readonly Dictionary<string, Action<EDamageType>> _followerDeathHandlers = new Dictionary<string, Action<EDamageType>>();
        private readonly Dictionary<string, FallenFollowerInfo> _pendingFriendlyDown = new Dictionary<string, FallenFollowerInfo>();
        private readonly HashSet<string> _activeFollowerCombatProfiles = new HashSet<string>(StringComparer.Ordinal);
        private readonly HashSet<string> _postCombatEpisodeParticipants = new HashSet<string>(StringComparer.Ordinal);
        private bool _postCombatClearEpisodeArmed;
        private TimerManager.ITimer _friendlyDownTimer;
        private static bool _sainAddonDecisionResetBridgeErrorLogged;
        private bool _bossGroupStaticUpdateSubscribed;
        private float _nextBossGroupStaticUpdateAt;
        private readonly Dictionary<string, StableEnemyReportState> _stableEnemyReportByFollower =
            new Dictionary<string, StableEnemyReportState>(StringComparer.Ordinal);
        private const float StableEnemyReportSeconds = 0.75f;
        private const float PlayerEngagementWindowSeconds = 3f;
        private const float PlayerEngagementReportIntervalSeconds = 0.75f;
        private const float PlayerShotTargetScanIntervalSeconds = 0.15f;
        private const float PlayerShotTargetMaxDistance = 300f;
        private const float EnemyAimingRecentSeenSeconds = 2.5f;
        private string _playerEngagementEnemyProfileId = string.Empty;
        private string _playerEngagementSource = string.Empty;
        private bool _playerEngagementPlayerVisualContact;
        private Vector3 _playerEngagementEnemyPosition;
        private float _playerEngagementUntil = -999f;
        private float _lastPlayerEngagementReportAt = -999f;
        private float _nextPlayerShotTargetScanAt;

        public pitAIBossPlayer(IntPtr pointer) : base(pointer) { }

        public pitAIBossPlayer(Player player, BotsController botsController)
            : base(ClassInjector.DerivedConstructorPointer<pitAIBossPlayer>())
        {
            ClassInjector.DerivedConstructorBody(this);
            ClassInjector.InvokeBaseConstructor<AIBossPlayer>(this, player);
            realPlayer = player;

            aBossLogic = new AIBossPlayerLogic(player, this);
            _botsController = botsController;

            player.HealthController.DiedEvent += OnDead;

            Singleton<GlobalEventDispatcher>.Instance.OnPhraseSay += PhraseSaid;
            Singleton<GlobalEventDispatcher>.Instance.OnGestusShow += GestusShown;

        }

        // disabled
        public new void Dispose()
        {
            return;
        }
        // disabled, no auto add
        public new void OfferBot(BotOwner bot)
        {
            return;
        }

        private void OnDead(EDamageType _damageType)
        {
            InteractableObjects.BossIsDead();
            NpcMessage.PlayerDied();
            BossPlayers.KillPlayerBoss(realPlayer.ProfileId);
        }

        private void OnReportEnemy(IPlayer enemy, Vector3 enemypos, EEnemyPartVisibleType isvisibleonlybysense, BotOwner reporter)
        {
            if (enemy.ProfileId == realPlayer.ProfileId)
            {
                return;
            }
            _group.AddEnemy(enemy, GroupEnemyReason.Ambient);
        }

        // Boss command map:
        // TeamStatus: status ping UI + nearby friendly gesture.
        // NeedSniper/NeedHelp/Contact/DirectionalLook/Look: attention and target-acquisition cues.
        // Stop/Hold/GoGoGo/GoForward/Suppress/Regroup: request or combat-objective commands.
        // OnYourOwn: focused-or-broadcast patrol/independence toggle; CoverMe broadcasts.
        // OpenDoor/Loot: situational request-layer work.
        // FollowMe/Cooperation: recruit or clear follower commands back to normal follow.
        private Action? _lootInteractionDispatch;
        private EPhraseTrigger? _lootInteractionPhrase;

        internal void SayLootInteraction(Player requester, IInteractive target, FollowerLootMode mode)
        {
            if (requester == null || requester.ProfileId != realPlayer?.ProfileId ||
                _lootInteractionDispatch != null)
            {
                return;
            }

            Action dispatch;
            EPhraseTrigger phrase;
            if (target is Corpse corpse)
            {
                phrase = EPhraseTrigger.CheckHim;
                dispatch = () => ApplyTakeBodyGearCommand(requester, corpse, mode);
            }
            else if (mode == FollowerLootMode.Normal && target is LootableContainer container)
            {
                phrase = EPhraseTrigger.LootContainer;
                dispatch = () => ApplyTakeContainerLootCommand(requester, container);
            }
            else if (mode == FollowerLootMode.Normal && target is LootItem lootItem)
            {
                phrase = QuickPanelPatch.GetLootItemPhrase(lootItem);
                dispatch = () => ApplyTakeLootCommand(requester, lootItem);
            }
            else
            {
                return;
            }

            bool dispatched = false;
            _lootInteractionPhrase = phrase;
            _lootInteractionDispatch = () =>
            {
                if (dispatched) return;
                dispatched = true;
                dispatch();
            };
            try
            {
                // Same demand/tags/probability as the normal quick-menu phrase. Say publishes
                // OnPhraseSay synchronously before playing the voice; that event owns dispatch.
                requester.Say(phrase, true, 0f, (ETagStatus)0, 100, false);
            }
            finally
            {
                _lootInteractionDispatch = null;
                _lootInteractionPhrase = null;
            }
        }

        internal IEnumerable<BotOwner> FollowerBots
        {
            get
            {
                foreach (var follower in Followers)
                    if (follower is BotOwner bot) yield return bot;
            }
        }

        private IEnumerable<BotOwner> CommandFollowers => FollowerBots.Where(CompanionTeamCommands.AllowsCurrentInput);
        public bool HasCombatCommandContext => HasFollowerCombat || IsCombatRegroupContext();

        public void PhraseSaid(EventInfo info)
        {
            using var inputScope = CompanionTeamCommands.Enter(this, info?.PlayerRequester, info?.phrase ?? default);
            if (info == null)
            {
                Modules.Logger.LogInfo("[LootCommand][Route] result=eventMissing");
                return;
            }

            if (IsLootCommandPhrase(info.phrase))
            {
                Modules.Logger.LogInfo(
                    $"[LootCommand][Route] result=phraseReceived " +
                    $"command={GetLootCommandName(info.phrase)} phrase={info.phrase} " +
                    $"requester='{info.PlayerRequester?.ProfileId ?? "none"}' " +
                    $"boss='{realPlayer?.ProfileId ?? "none"}' " +
                    $"requesterMatchesBoss={info.PlayerRequester?.ProfileId == realPlayer?.ProfileId}");
            }

            if (info.PlayerRequester != null && info.PlayerRequester.ProfileId == realPlayer.ProfileId)
            {
                if (AllegiancePmcFriendship.HandleEncounterPhrase(realPlayer, info.phrase)) return;
                if (_lootInteractionDispatch != null && info.phrase == _lootInteractionPhrase)
                {
                    _lootInteractionDispatch();
                    return;
                }

                // Phrase command path:
                // player voice line -> this boss-side router -> BotFollowerPlayer command state.
                // FollowerRequestLayer later consumes that state and starts the matching BigBrain action.
                if (info.phrase == (EPhraseTrigger)CustomPhrases.TeamSplit ||
                    info.phrase == (EPhraseTrigger)CustomPhrases.TeamCombine)
                {
                    ApplyTeamSplitCommand(info.PlayerRequester, info.phrase == (EPhraseTrigger)CustomPhrases.TeamSplit);
                    return;
                }
                if (info.phrase == (EPhraseTrigger)CustomPhrases.TeamStatus)
                {
                    // Status Report: show follower status and have nearby idle followers answer visually.
                    float now = Time.time;
                    if (now - _lastTeamStatusCommandAt < TeamStatusDebounceSeconds)
                    {
                        return;
                    }

                    _lastTeamStatusCommandAt = now;
                    PingTeamates.Instance.Ping(this);
                    SignalTeamStatusFollowers();
                }
                else if (info.phrase == EPhraseTrigger.NeedSniper)
                {
                    // Need Sniper: ask marksman followers for a firing-position support action.
                    ApplyNeedSniperPhrase(info.PlayerRequester);
                    return;
                }
                else if (info.phrase == EPhraseTrigger.NeedHelp)
                {
                    // Need Help: mark the boss-local threat for follower support.
                    ApplyNeedHelpPhrase(info.PlayerRequester);
                    return;
                }
                else if (info.phrase == EPhraseTrigger.OnRepeatedContact)
                {
                    // Contact: point followers toward a seen or aimed-at threat and seed enemy memory.
                    ProcessContactCommand(
                        info.PlayerRequester,
                        approachOnRepeat: ConsumeRepeatedContactPhrase());
                    return;
                }
                else if (info.phrase == EPhraseTrigger.InTheFront ||
                         info.phrase == EPhraseTrigger.LeftFlank ||
                         info.phrase == EPhraseTrigger.RightFlank ||
                         info.phrase == EPhraseTrigger.OnSix)
                {
                    // Directional calls: look-only callouts relative to the boss view direction.
                    ApplyDirectionalLookPhrase(info.PlayerRequester, info.phrase);
                }
                else if (info.phrase == EPhraseTrigger.Look)
                {
                    // Attention: clear look pressure and refocus followers on the boss/direction.
                    HandleAttentionCommand();
                }
                else if (info.phrase == EPhraseTrigger.Stop)
                {
                    // Stop: out-of-combat hold without crouch.
                    ApplyStopPhrase(info.PlayerRequester);
                    return;
                }
                else if (info.phrase == EPhraseTrigger.HoldPosition)
                {
                    // Hold Position: combat 0% temporary aggression override.
                    ApplyHoldPositionCombatAggression(info.PlayerRequester);
                    return;
                }
                else if (info.phrase == EPhraseTrigger.Gogogo)
                {
                    // Go Go Go: clear the temporary combat aggression override.
                    ApplyGoGoGoCombatAggression(info.PlayerRequester);
                    return;
                }
                else if (info.phrase == EPhraseTrigger.GoForward)
                {
                    // Go Forward: push current enemy in combat, point movement out of combat.
                    ApplyGoForwardPhrase(info.PlayerRequester);
                    return;
                }
                else if (info.phrase == EPhraseTrigger.Suppress)
                {
                    // Suppress: non-marksman suppress-capable followers suppress current contact.
                    ApplySuppressPhrase(info.PlayerRequester);
                    return;
                }
                else if (info.phrase == EPhraseTrigger.Regroup)
                {
                    // Regroup: out of combat exits patrol; in combat orders a literal boss-position regroup.
                    ApplyRegroupCommand(info.PlayerRequester, tightRegroup: false);
                    return;
                }
                else if (info.phrase == EPhraseTrigger.ExitLocated)
                {
                    // Exit Located assembles the squad tightly for extraction. It keeps the shared
                    // regroup safety/routing path but uses a closer, cover-independent arrival policy.
                    ApplyRegroupCommand(info.PlayerRequester, tightRegroup: true);
                    return;
                }
                else if (info.phrase == EPhraseTrigger.OnYourOwn)
                {
                    // On Your Own: out-of-combat patrol-radius mode; in combat independent anchor mode.
                    ApplyOnYourOwnCommand(info.PlayerRequester);
                    return;
                }
                else if (info.phrase == EPhraseTrigger.CoverMe)
                {
                    // Cover Me: out-of-combat drops patrol; in combat drops independent anchor mode only.
                    ApplyCoverMeCommandDrop(info.PlayerRequester);
                    return;
                }
                else if (info.phrase == EPhraseTrigger.OpenDoor)
                {
                    // Open Door: closest eligible follower opens the target door.
                    ApplyOpenDoorCommand(info.PlayerRequester);
                    return;
                }
                else if (info.phrase == EPhraseTrigger.LootGeneric ||
                         info.phrase == EPhraseTrigger.LootWeapon ||
                         info.phrase == EPhraseTrigger.LootKey ||
                         info.phrase == EPhraseTrigger.LootMoney)
                {
                    // Loot: closest eligible follower takes the target item.
                    ApplyTakeLootCommand(info.PlayerRequester);
                    return;
                }
                else if (info.phrase == EPhraseTrigger.CheckHim ||
                         info.phrase == EPhraseTrigger.LootBody)
                {
                    // Body check: closest eligible follower moves to the corpse and recovers gear as cargo.
                    ApplyTakeBodyGearCommand(info.PlayerRequester);
                    return;
                }
                else if (info.phrase == EPhraseTrigger.LootContainer)
                {
                    // Container loot: best available carrier searches the target container for valuable items.
                    ApplyTakeContainerLootCommand(info.PlayerRequester);
                    return;
                }
                else if (info.phrase == EPhraseTrigger.FollowMe || info.phrase == EPhraseTrigger.Cooperation)
                {
                    if (info.phrase == EPhraseTrigger.Cooperation)
                        ApplyCooperationCommand(info.PlayerRequester);
                    // Follow Me / Cooperation: normal follow mode and command cleanup.
                    ClearFollowerCommands(info.PlayerRequester);
                    return;
                }
            }

            foreach (var item in CommandFollowers)
            {
                item?.Receiver?.OnPhraseSay(info);
            }
        }

        private void ApplyCooperationCommand(IPlayer requester)
        {
            if (requester is not Player player || requester.ProfileId != realPlayer.ProfileId) return;

            if (player.InteractablePlayer != null)
            {
                TryRecruitFromCooperation(player.InteractablePlayer.AIData?.BotOwner, player);
                return;
            }

            var alivePlayers = Singleton<GameWorld>.Instance?.AllAlivePlayersList;
            if (alivePlayers == null) return;
            foreach (Player candidate in alivePlayers.ToArray())
                TryRecruitFromCooperation(candidate?.AIData?.BotOwner, player);
        }

        private void TryRecruitFromCooperation(BotOwner bot, Player requester)
        {
            const float recruitDistance = 5f;
            const float recruitLookAngle = 18f;
            if (bot == null || BossPlayers.IsFollower(bot)) return;
            if (requester.InteractablePlayer != null && requester.InteractablePlayer.AIData?.BotOwner != bot) return;
            if ((bot.Position - requester.Position).sqrMagnitude > recruitDistance * recruitDistance) return;

            Ray ray = requester.InteractionRay;
            var parts = bot.GetPlayer?.MainParts;
            Vector3 target = parts != null && parts.TryGetValue(BodyPartType.body, out var body)
                ? body.Position : bot.Position;
            Vector3 toTarget = target - ray.origin;
            if (toTarget.sqrMagnitude < 0.01f || ray.direction.sqrMagnitude < 0.01f ||
                Vector3.Angle(ray.direction, toTarget) > recruitLookAngle) return;
            bool canReact = CanReactToBossGesture(bot, requester, recruitDistance);
            AllegiancePmcFriendship.RecordCooperationAttempt(bot, requester, canReact);
            if (!canReact) return;

            // Eligibility, tiered refusal, capacity and conversion remain request-owned.
            bot.BotsGroup?.RequestsController?.TryAskFollowMeRequest(requester, bot);
        }

        private static bool IsLootCommandPhrase(EPhraseTrigger phrase)
        {
            return phrase == EPhraseTrigger.LootGeneric ||
                   phrase == EPhraseTrigger.LootWeapon ||
                   phrase == EPhraseTrigger.LootKey ||
                   phrase == EPhraseTrigger.LootMoney ||
                   phrase == EPhraseTrigger.CheckHim ||
                   phrase == EPhraseTrigger.LootBody ||
                   phrase == EPhraseTrigger.LootContainer;
        }

        private static string GetLootCommandName(EPhraseTrigger phrase)
        {
            if (phrase == EPhraseTrigger.CheckHim || phrase == EPhraseTrigger.LootBody)
            {
                return "body";
            }

            return phrase == EPhraseTrigger.LootContainer ? "container" : "pickup";
        }
        public void GestusShown(GestusInfo info)
        {
            using var inputScope = CompanionTeamCommands.Enter(this, info?.Player, default, gesture: true);
            if (info == null) return;

            if (info.Player != null && info.Player.ProfileId == realPlayer.ProfileId)
            {
                if (AllegiancePmcFriendship.HandleEncounterGesture(realPlayer, info.Gesture)) return;
                // Gesture command path mirrors phrases, but gesture visibility/range gates are stricter.
                // Commands handled here are consumed before the gesture is forwarded to vanilla receivers.
                if (info.Gesture == (EInteraction)CustomGestures.OverThere)
                {
                    // Over There: gesture-based Contact. Do not forward the contact phrase to
                    // receivers; commanded acquisition should be silent and go straight to fighting.
                    _ignoreNextThereGestureUntil = Time.time + 0.75f;
                    ProcessContactCommand(info.Player, true);

                    return;
                }

                if (info.Gesture == EInteraction.HoldGesture)
                {
                    // Hold gesture: visible nearby followers hold position and crouch.
                    ApplyHoldGesture(info.Player);
                    return;
                }

                if (info.Gesture == EInteraction.ComeWithMeGesture)
                {
                    // Come With Me: close movement out of combat, boss-cover movement in combat.
                    ApplyComeWithMeGesture(realPlayer);
                    return;
                }

                if (info.Gesture == EInteraction.ThereGesture)
                {
                    // There: point movement out of combat, tactical point movement in combat.
                    if (Time.time < _ignoreNextThereGestureUntil)
                    {
                        return;
                    }
                    ApplyThereGesture(info.Player);
                    return;
                }
            }

            foreach (var item in CommandFollowers)
            {
                item?.Receiver?.OnGestusShow(info);
            }
        }

        private void SignalTeamStatusFollowers()
        {
            Vector3 bossPos = realPlayer.Transform.position;

            foreach (var follower in CommandFollowers)
            {
                if (follower == null || follower.IsDead || follower.BotState != EBotState.Active) continue;
                if (follower.Memory.HaveEnemy) continue;

                float distSqr = (follower.Position - bossPos).sqrMagnitude;
                if (distSqr > TeamStatusGestureDistance * TeamStatusGestureDistance) continue;

                follower.Gesture.TryGestus(EInteraction.FriendlyGesture, false);
            }
        }

        private bool ConsumeRepeatedContactPhrase()
        {
            float now = Time.time;
            float elapsed = now - _lastContactPhraseAt;
            if (elapsed < ContactRepeatMinimumSeconds)
            {
                // Do not let duplicate delivery of one spoken phrase count as the second step.
                return false;
            }

            bool repeatedWithinWindow = elapsed <= ContactRepeatWindowSeconds;
            _lastContactPhraseAt = repeatedWithinWindow ? -999f : now;
            return repeatedWithinWindow;
        }

        private void ProcessContactCommand(
            IPlayer requester,
            bool requireGestureVisibility = false,
            bool approachOnRepeat = false)
        {
            if (requester == null) return;

            List<Player> seenEnemies = new List<Player>();
            try
            {
                InteractableObjects.CheckSeenEnemies(Player());
                seenEnemies = InteractableObjects.GetSeenEnemies();
            }
            catch (Exception ex)
            {
                Modules.Logger.LogError($"Contact command legacy seen-enemy scan failed; falling back to direct visibility scan. {ex}");
            }
            if (seenEnemies == null || seenEnemies.Count == 0)
            {
                seenEnemies = GetBossVisibleEnemiesForContact(requester);
            }
            if (pitFireTeam.IsSAINInstalled && (seenEnemies == null || seenEnemies.Count == 0))
            {
                seenEnemies = GetSainContactFallbackEnemies(requester);
            }
            List<Player> directedVisibleEnemies = GetBossDirectedVisibleEnemyCandidates(requester);
            if (directedVisibleEnemies.Count > 0)
            {
                seenEnemies ??= new List<Player>();
                foreach (Player directedEnemy in directedVisibleEnemies)
                {
                    if (directedEnemy != null &&
                        !seenEnemies.Any(enemy => enemy != null && enemy.ProfileId == directedEnemy.ProfileId))
                    {
                        seenEnemies.Add(directedEnemy);
                    }
                }
            }
            seenEnemies = FilterContactEnemyCandidates(requester, seenEnemies);
            seenEnemies = PrioritizeContactEnemies(requester, seenEnemies);
            bool contactInvokesNeedHelp = TryGetMutualContactNeedHelpEnemy(
                requester,
                seenEnemies,
                out BotOwner? contactHelpEnemy);
            if (contactInvokesNeedHelp && contactHelpEnemy != null)
            {
                aBossLogic.MarkManualUnderAttack(contactHelpEnemy);
            }

            Vector3 bossPositionAtContact = requester.Transform.position;
            Vector3 lookTarget = GetLookTargetFromDirection(requester, requester.LookDirection);
            int followersProcessed = 0;
            int followersSkippedVisibility = 0;
            int enemiesInjected = 0;

            foreach (var follower in CommandFollowers)
            {
                if (follower == null || follower.IsDead || follower.BotState != EBotState.Active) continue;

                BotFollowerPlayer? followerData = BossPlayers.Instance?.GetFollower(follower);
                if (followerData == null)
                {
                    continue;
                }

                if (IsFollowerLockedByLootCommand(follower))
                {
                    continue;
                }

                if (requireGestureVisibility && !CanReactToBossGesture(follower, requester))
                {
                    followersSkippedVisibility++;
                    continue;
                }

                bool hasOwnVisibleGoal = TryGetLiveVisibleEnemy(follower, out string ownVisibleGoalId);
                if (!hasOwnVisibleGoal)
                {
                    ApplyFollowerLookOverride(follower, lookTarget);
                }
                followersProcessed++;

                if (seenEnemies == null || seenEnemies.Count == 0)
                {
                    TryIssueRepeatedContactApproach(
                        approachOnRepeat,
                        follower,
                        followerData,
                        bossPositionAtContact,
                        lookTarget);
                    continue;
                }

                bool contactHelpForFollower =
                    contactInvokesNeedHelp &&
                    contactHelpEnemy != null &&
                    IsFollowerCloseEnoughForContactHelp(follower, requester);
                bool contactHelpEnemyInjected = false;
                Player? prioritizedGoalEnemy = null;
                for (int i = 0; i < seenEnemies.Count; i++)
                {
                    Player enemy = seenEnemies[i];
                    if (enemy == null || enemy.ProfileId == follower.ProfileId || enemy.ProfileId == realPlayer.ProfileId) continue;
                    if (enemy.IsAI)
                    {
                        WildSpawnType? role = enemy.Profile?.Info?.Settings?.Role;
                        if (role.HasValue && Props.friendlyBotTypes.Contains(role.Value))
                        {
                            continue;
                        }
                    }

                    if (contactHelpForFollower &&
                        contactHelpEnemy != null &&
                        string.Equals(enemy.ProfileId, contactHelpEnemy.ProfileId, StringComparison.Ordinal))
                    {
                        prioritizedGoalEnemy = enemy;
                        break;
                    }

                    if (hasOwnVisibleGoal)
                    {
                        if (string.Equals(enemy.ProfileId, ownVisibleGoalId, StringComparison.Ordinal))
                        {
                            prioritizedGoalEnemy = enemy;
                            break;
                        }

                        continue;
                    }

                    if (prioritizedGoalEnemy == null)
                    {
                        prioritizedGoalEnemy = enemy;
                    }

                    if (CanFollowerSeeEnemyForContact(follower, enemy))
                    {
                        prioritizedGoalEnemy = enemy;
                        break;
                    }
                }

                for (int i = 0; i < seenEnemies.Count; i++)
                {
                    Player enemy = seenEnemies[i];
                    if (enemy == null || enemy.ProfileId == follower.ProfileId || enemy.ProfileId == realPlayer.ProfileId) continue;
                    if (enemy.IsAI)
                    {
                        WildSpawnType? role = enemy.Profile?.Info?.Settings?.Role;
                        if (role.HasValue && Props.friendlyBotTypes.Contains(role.Value))
                        {
                            continue;
                        }
                    }

                    bool isContactHelpEnemy =
                        contactHelpForFollower &&
                        contactHelpEnemy != null &&
                        string.Equals(enemy.ProfileId, contactHelpEnemy.ProfileId, StringComparison.Ordinal);
                    if (hasOwnVisibleGoal &&
                        !string.Equals(enemy.ProfileId, ownVisibleGoalId, StringComparison.Ordinal) &&
                        !isContactHelpEnemy)
                    {
                        continue;
                    }

                    bool prioritizeAsGoal = prioritizedGoalEnemy != null &&
                                            enemy.ProfileId == prioritizedGoalEnemy.ProfileId;
                    pitTeam.Patches.FollowerContactPhraseGate.SuppressCommandedContact(follower, enemy.ProfileId, 4f);
                    RegisterContactEnemyForFollower(
                        follower,
                        enemy,
                        prioritizeAsGoal,
                        allowGoalPromotion: true,
                        playerVisualContact: true);
                    if (contactHelpEnemy != null &&
                        string.Equals(enemy.ProfileId, contactHelpEnemy.ProfileId, StringComparison.Ordinal))
                    {
                        contactHelpEnemyInjected = true;
                    }

                    enemiesInjected++;
                }

                if (contactHelpForFollower && contactHelpEnemy != null)
                {
                    if (!contactHelpEnemyInjected && contactHelpEnemy.GetPlayer is Player contactHelpPlayer)
                    {
                        pitTeam.Patches.FollowerContactPhraseGate.SuppressCommandedContact(follower, contactHelpPlayer.ProfileId, 4f);
                        RegisterContactEnemyForFollower(
                            follower,
                            contactHelpPlayer,
                            prioritizeAsGoal: true,
                            allowGoalPromotion: true,
                            playerVisualContact: false);
                        enemiesInjected++;
                    }

                    followerData.RequestOrderedPushCancel("ContactHelp");
                    PrioritizeEnemy(follower, contactHelpEnemy);
                }

                TryIssueRepeatedContactApproach(
                    approachOnRepeat,
                    follower,
                    followerData,
                    bossPositionAtContact,
                    lookTarget);
            }

            Modules.Logger.LogInfo($"[Contact] directed={directedVisibleEnemies.Count} accepted={seenEnemies.Count} followers={followersProcessed} skippedVisibility={followersSkippedVisibility} reports={enemiesInjected} repeat={approachOnRepeat}");
        }

        private static void TryIssueRepeatedContactApproach(
            bool approachOnRepeat,
            BotOwner follower,
            BotFollowerPlayer followerData,
            Vector3 bossPositionAtContact,
            Vector3 lookTarget)
        {
            if (!approachOnRepeat ||
                follower == null ||
                followerData == null ||
                followerData.IsBackpackInspectionActive ||
                followerData.HasCombatHandoffSignal())
            {
                return;
            }

            BotLogicDecision currentDecision =
                follower.Brain?.Agent?.LastResult().Action ?? BotLogicDecision.holdPosition;
            bool healing = follower.Medecine?.FirstAid?.Using == true ||
                           follower.Medecine?.SurgicalKit?.Using == true ||
                           currentDecision == BotLogicDecision.heal ||
                           currentDecision == BotLogicDecision.healStimulators;
            if (healing ||
                Mathf.Abs(follower.Position.y - bossPositionAtContact.y) > RegroupSameLevelTolerance)
            {
                return;
            }

            if (!Utils.Utils.TryGetCompletePathDistance(
                    follower.Position,
                    bossPositionAtContact,
                    out float navDistance) ||
                navDistance <= ContactApproachArriveDistance)
            {
                return;
            }

            followerData.SetContactApproach(
                bossPositionAtContact,
                lookTarget,
                ContactApproachDurationSeconds);
        }

        public void MarkBossShot(Vector3 shotOrigin, Vector3 shotDirection)
        {
            if (Time.time < _nextPlayerShotTargetScanAt || shotDirection.sqrMagnitude < 0.001f)
            {
                return;
            }

            _nextPlayerShotTargetScanAt = Time.time + PlayerShotTargetScanIntervalSeconds;
            if (TryGetBossShotEngagementTarget(shotOrigin, shotDirection.normalized, out Player enemy))
            {
                MarkPlayerEngagement(enemy, "bossShot", playerVisualContact: true);
            }
        }

        public bool IsPlayerEngaging(out string enemyProfileId, out Vector3 enemyPosition)
        {
            enemyProfileId = string.Empty;
            enemyPosition = Vector3.zero;

            if (Time.time > _playerEngagementUntil || string.IsNullOrEmpty(_playerEngagementEnemyProfileId))
            {
                ClearPlayerEngagement();
                return false;
            }

            Player enemy = Singleton<GameWorld>.Instance?.GetAlivePlayerByProfileID(_playerEngagementEnemyProfileId);
            if (enemy?.HealthController?.IsAlive != true)
            {
                ClearPlayerEngagement();
                return false;
            }

            _playerEngagementEnemyPosition = enemy.Position;
            enemyProfileId = _playerEngagementEnemyProfileId;
            enemyPosition = _playerEngagementEnemyPosition;
            return true;
        }

        internal void MarkPlayerEngagement(Player enemy, string source, bool playerVisualContact = false)
        {
            if (enemy?.HealthController?.IsAlive != true ||
                string.IsNullOrEmpty(enemy.ProfileId) ||
                enemy.ProfileId == realPlayer?.ProfileId)
            {
                return;
            }

            bool targetChanged = !string.Equals(
                _playerEngagementEnemyProfileId,
                enemy.ProfileId,
                StringComparison.Ordinal);
            if (targetChanged)
            {
                _playerEngagementPlayerVisualContact = false;
            }

            _playerEngagementEnemyProfileId = enemy.ProfileId;
            _playerEngagementSource = source ?? string.Empty;
            _playerEngagementPlayerVisualContact |= playerVisualContact;
            _playerEngagementEnemyPosition = enemy.Position;
            _playerEngagementUntil = Time.time + PlayerEngagementWindowSeconds;

            if (!targetChanged && Time.time - _lastPlayerEngagementReportAt < PlayerEngagementReportIntervalSeconds)
            {
                return;
            }

            BotOwner reporter = FollowerBots.FirstOrDefault(IsFollowerEligibleForGroupEnemySync);
            if (reporter == null || bossGroup == null)
            {
                return;
            }

            _lastPlayerEngagementReportAt = Time.time;
            try
            {
                BotOwner enemyBot = enemy.AIData?.BotOwner;
                if (enemyBot != null)
                {
                    AddEnemy(enemyBot);
                }

                bossGroup.AddEnemy(enemy, GroupEnemyReason.SquadShare);
                bossGroup.ReportAboutEnemy(
                    enemy,
                    _playerEngagementPlayerVisualContact
                        ? EEnemyPartVisibleType.Visible
                        : EEnemyPartVisibleType.Sence,
                    reporter);

                foreach (BotOwner follower in Followers)
                {
                    if (!IsFollowerEligibleForGroupEnemySync(follower) ||
                        FollowerEnemyEnforceSuppression.IsSuppressed(follower))
                    {
                        continue;
                    }

                    if (follower.Memory.GoalEnemy == null ||
                        !follower.Memory.HaveEnemy ||
                        follower.Memory.IsPeace)
                    {
                        RegisterContactEnemyForFollower(
                            follower,
                            enemy,
                            prioritizeAsGoal: false,
                            allowGoalPromotion: true,
                            playerVisualContact: _playerEngagementPlayerVisualContact);
                    }
                }
            }
            catch (Exception ex)
            {
                Modules.Logger.LogError($"Failed to report player engagement source={source} enemy={enemy.ProfileId}");
                Modules.Logger.LogError(ex);
            }
        }

        private void ClearPlayerEngagement()
        {
            _playerEngagementEnemyProfileId = string.Empty;
            _playerEngagementSource = string.Empty;
            _playerEngagementPlayerVisualContact = false;
            _playerEngagementEnemyPosition = Vector3.zero;
            _playerEngagementUntil = -999f;
        }

        private bool TryGetBossShotEngagementTarget(
            Vector3 shotOrigin,
            Vector3 shotDirection,
            out Player enemy)
        {
            enemy = null;
            IEnumerable<IPlayer> allPlayers = _botsController?.BotSpawner?._allPlayers;
            if (allPlayers == null || realPlayer == null)
            {
                return false;
            }

            float bestScore = float.MaxValue;
            foreach (IPlayer candidateRef in allPlayers)
            {
                Player candidate = candidateRef as Player;
                if (candidate?.HealthController?.IsAlive != true ||
                    !IsEligibleBossDirectedContactTarget(realPlayer, candidate))
                {
                    continue;
                }

                if (!TryScoreShotTarget(candidate, shotOrigin, shotDirection, out float score))
                {
                    continue;
                }

                if (score < bestScore)
                {
                    bestScore = score;
                    enemy = candidate;
                }
            }

            return enemy != null;
        }

        private static bool TryScoreShotTarget(
            Player candidate,
            Vector3 shotOrigin,
            Vector3 shotDirection,
            out float score)
        {
            score = float.MaxValue;
            if (candidate?.MainParts == null)
            {
                return false;
            }

            bool found = false;
            if (candidate.MainParts.TryGetValue(BodyPartType.head, out var headPart))
            {
                found |= TryScoreShotPoint(headPart.Position, shotOrigin, shotDirection, ref score);
            }

            if (candidate.MainParts.TryGetValue(BodyPartType.body, out var bodyPart))
            {
                found |= TryScoreShotPoint(bodyPart.Position, shotOrigin, shotDirection, ref score);
            }

            return found;
        }

        private static bool TryScoreShotPoint(
            Vector3 target,
            Vector3 shotOrigin,
            Vector3 shotDirection,
            ref float bestScore)
        {
            Vector3 toTarget = target - shotOrigin;
            float alongRay = Vector3.Dot(toTarget, shotDirection);
            if (alongRay <= 0f || alongRay > PlayerShotTargetMaxDistance)
            {
                return false;
            }

            float perpendicularDistance = (toTarget - shotDirection * alongRay).magnitude;
            float allowedDistance = Mathf.Clamp(0.65f + alongRay * 0.012f, 0.8f, 2f);
            if (perpendicularDistance > allowedDistance)
            {
                return false;
            }

            float score = perpendicularDistance * perpendicularDistance + alongRay * 0.0001f;
            if (score < bestScore)
            {
                bestScore = score;
            }

            return true;
        }

        private bool TryGetEnemyAimingAtPlayer(out Player enemy)
        {
            enemy = null;
            IEnumerable<IPlayer> allPlayers = _botsController?.BotSpawner?._allPlayers;
            if (allPlayers == null || realPlayer == null)
            {
                return false;
            }

            float bestScore = float.MaxValue;
            foreach (IPlayer candidateRef in allPlayers)
            {
                Player candidate = candidateRef as Player;
                BotOwner enemyBot = candidate?.AIData?.BotOwner;
                EnemyInfo goalEnemy = enemyBot?.Memory?.GoalEnemy;
                if (candidate?.HealthController?.IsAlive != true ||
                    enemyBot == null ||
                    enemyBot.IsDead ||
                    enemyBot.BotState != EBotState.Active ||
                    goalEnemy?.ProfileId != realPlayer.ProfileId ||
                    !IsEligibleBossDirectedContactTarget(realPlayer, candidate))
                {
                    continue;
                }

                bool recentlySawPlayer = goalEnemy.PersonalLastSeenTime > 0f &&
                                         Time.time - goalEnemy.PersonalLastSeenTime <= EnemyAimingRecentSeenSeconds;
                if (!goalEnemy.IsVisible &&
                    !goalEnemy.CanShoot &&
                    enemyBot.ShootData?.Shooting != true &&
                    !recentlySawPlayer)
                {
                    continue;
                }

                float score = (candidate.Position - realPlayer.Position).sqrMagnitude;
                if (string.Equals(candidate.ProfileId, _playerEngagementEnemyProfileId, StringComparison.Ordinal))
                {
                    enemy = candidate;
                    return true;
                }

                if (score < bestScore)
                {
                    bestScore = score;
                    enemy = candidate;
                }
            }

            return enemy != null;
        }

        private void RegisterContactEnemyForFollower(
            BotOwner follower,
            Player enemy,
            bool prioritizeAsGoal,
            bool allowGoalPromotion,
            bool playerVisualContact)
        {
            float contactTime = Time.time;
            EnemyInfo? existingTrackedEnemy = GetTrackedEnemyInfo(follower, enemy.ProfileId);
            bool followerWasActuallySeeingEnemy = existingTrackedEnemy?.IsVisible == true;
            bool followerSeesEnemy = playerVisualContact
                ? followerWasActuallySeeingEnemy
                : followerWasActuallySeeingEnemy || CanFollowerSeeEnemyForContact(follower, enemy);
            Vector3 contactPosition = enemy.Position;
            bool rememberedReport = _sharedTrackingReport != null && FollowerEnemyTracking.Mode == EnemyTrackingMode.Realistic &&
                !followerSeesEnemy && !playerVisualContact;
            if (rememberedReport && !FollowerEnemyTracking.TryGetKnownPosition(_sharedTrackingReport, out contactPosition, out contactTime)) return;
            EEnemyPartVisibleType reportVisibleType = playerVisualContact || followerSeesEnemy
                ? EEnemyPartVisibleType.Visible
                : EEnemyPartVisibleType.Sence;
            string goalPromotionReason = prioritizeAsGoal ? "contactEnemy:prioritized" : "contactEnemy:fillEmpty";

            // Only an accepted explicit target overrides the player's neutral relationship.
            // Background sibling reports use this method too and must not declare a war.
            bool declared = prioritizeAsGoal && allowGoalPromotion &&
                FollowerGroupHostility.DeclareContact(follower, enemy);
            var reason = declared ? GroupEnemyReason.Contact : GroupEnemyReason.Ambient;

            try
            {
                follower.BotsGroup?.AddEnemy(enemy, reason);

                if (!rememberedReport) follower.BotsGroup?.ReportAboutEnemy(enemy, reportVisibleType, follower);
            }
            catch (Exception ex)
            {
                // Keep memory injection path even if group propagation fails.
                Modules.Logger.LogError(ex);
            }

            // Contact is an explicit combat cue from boss; force an EnemyInfo to exist now
            // instead of waiting for later controller reconciliation.
            follower.Memory.IsPeace = false;
            EnemyInfo? trackedEnemy = Enemy.MakeEnemy(
                follower,
                enemy,
                reason,
                countSharedSeenAsPersonal: false);
            if (prioritizeAsGoal && allowGoalPromotion)
                Modules.Logger.LogInfo($"[Contact] follower={follower.ProfileId} target={enemy.ProfileId} declared={declared} tracked={trackedEnemy != null} visible={followerSeesEnemy}");
            if (trackedEnemy != null)
            {
                BotGroupEnemyInfo botSettings = GetOrCreateContactEnemyGroupInfo(follower, enemy, trackedEnemy);
                botSettings.EnemyLastPosition = contactPosition;
                botSettings.IsHaveSeen = playerVisualContact || followerSeesEnemy;
                botSettings.EnemyLastSeenTimeSense = contactTime;
                if (playerVisualContact || followerSeesEnemy)
                {
                    botSettings.EnemyLastVisiblePosition = contactPosition;
                    botSettings.EnemyLastSeenTimeReal = contactTime;
                }

                FollowerEnemyTracking.Report(trackedEnemy, contactPosition, contactTime, rememberedReport ? "squadReport" : "contactReport");

                follower.Memory.AddEnemyInfo(enemy, botSettings, false);

                trackedEnemy.GroupInfo = botSettings;
                trackedEnemy.SetVisible(followerSeesEnemy);
                trackedEnemy.SetVisibleType(
                    followerSeesEnemy
                        ? EEnemyPartVisibleType.Visible
                        : EEnemyPartVisibleType.NotVisible);
                if (playerVisualContact)
                {
                    Enemy.SeedPlayerVisualContact(
                        follower,
                        trackedEnemy,
                        enemy.Position,

                        contactTime);
                }
                else
                {
                    trackedEnemy.PersonalLastPos = contactPosition;
                    Enemy.RepairPersonalMemory(trackedEnemy, contactPosition, followerSeesEnemy);
                }
            }

            if (allowGoalPromotion && prioritizeAsGoal)
            {
                PromoteEnemyAsGoal(follower, enemy.ProfileId, goalPromotionReason);
            }
            else if (allowGoalPromotion && (!follower.Memory.HaveEnemy || follower.Memory.GoalEnemy == null))
            {
                PromoteEnemyAsGoal(follower, enemy.ProfileId, goalPromotionReason);
            }

            if (trackedEnemy != null &&
                allowGoalPromotion &&
                (prioritizeAsGoal || follower.Memory.GoalEnemy == null || follower.Memory.GoalEnemy.ProfileId == enemy.ProfileId))
            {
                trackedEnemy.PriorityIndex = 0;
                trackedEnemy.SetVisible(followerSeesEnemy);
                trackedEnemy.SetVisibleType(
                    followerSeesEnemy
                        ? EEnemyPartVisibleType.Visible
                        : EEnemyPartVisibleType.NotVisible);
                if (playerVisualContact)
                {
                    Enemy.SeedPlayerVisualContact(
                        follower,
                        trackedEnemy,
                        enemy.Position,

                        contactTime);
                }
                else
                {
                    Enemy.RepairPersonalMemory(trackedEnemy, enemy.Position, followerSeesEnemy);
                }
                using (FollowerGoalEnemyTracker.Begin("AIBossPlayer.RegisterContactEnemyForFollower", goalPromotionReason))
                {
                    follower.Memory.GoalEnemy = trackedEnemy;
                }
            }

            if (allowGoalPromotion &&
                (!FollowerCombatTargetCommitments.HasMission(follower) ||
                 FollowerCombatTargetCommitments.IsMissionTarget(follower, enemy.ProfileId)))
            {
                FollowerContactEnemyRetention.Register(follower, enemy, followerSeesEnemy, prioritizeAsGoal);
            }

            BotOwner? enemyBot = enemy.AIData?.BotOwner;

            if (allowGoalPromotion && enemyBot != null)
            {
                PrioritizeEnemy(follower, enemyBot);
            }


            if (rememberedReport)
                SainGoalEnemyBridge.TrySyncEnemyState(follower, enemy, prioritizeAsGoal, contactPosition, contactTime);
            else TrySyncSainEnemyState(follower, enemy, prioritizeAsGoal);


            // Entering combat should break request commands
            BotFollowerPlayer? followerData = BossPlayers.Instance?.GetFollower(follower);
            if (followerData != null &&
                followerData.TryGetActiveCommand(out FollowerCommandType activeCommand, out _) &&
                activeCommand != FollowerCommandType.PushEnemy &&
                activeCommand != FollowerCommandType.SuppressEnemy &&
                follower.Memory.HaveEnemy)
            {
                followerData.ClearCommand($"ContactEnemy:RegisterContactEnemyForFollower active={activeCommand}");
            }
        }

        private static bool TryGetLiveVisibleEnemy(BotOwner follower, out string enemyProfileId)
        {
            enemyProfileId = string.Empty;
            EnemyInfo? goalEnemy = follower?.Memory?.GoalEnemy;
            if (IsLiveVisibleEnemy(goalEnemy))
            {
                enemyProfileId = goalEnemy.ProfileId ?? string.Empty;
                if (!string.IsNullOrEmpty(enemyProfileId))
                {
                    return true;
                }
            }

            if (follower?.EnemiesController?.EnemyInfos == null)
            {
                return false;
            }

            foreach (var item in follower.EnemiesController.EnemyInfos)
            {
                EnemyInfo? enemyInfo = item.Value;
                if (!IsLiveVisibleEnemy(enemyInfo))
                {
                    continue;
                }

                enemyProfileId = enemyInfo.ProfileId ?? item.Key?.ProfileId ?? string.Empty;
                return !string.IsNullOrEmpty(enemyProfileId);
            }

            return false;
        }

        private static bool IsLiveVisibleEnemy(EnemyInfo? enemyInfo)
        {
            return enemyInfo?.Person?.HealthController?.IsAlive == true &&
                   (enemyInfo.IsVisible || enemyInfo.CanShoot);
        }

        private static EnemyInfo? GetTrackedEnemyInfo(BotOwner follower, string enemyProfileId)
        {
            if (follower?.EnemiesController?.EnemyInfos == null || string.IsNullOrEmpty(enemyProfileId))
            {
                return null;
            }

            foreach (var item in follower.EnemiesController.EnemyInfos)
            {
                if (item.Key?.ProfileId == enemyProfileId)
                {
                    return item.Value;
                }
            }

            return null;
        }

        private static bool TrySyncSainEnemyState(BotOwner follower, Player enemyPlayer, bool prioritizeAsGoal)
        {
            if (!pitFireTeam.IsSAINInstalled) return false;
            if (follower == null || enemyPlayer == null) return false;

            try
            {
                return SainGoalEnemyBridge.TrySyncEnemyState(follower, enemyPlayer, prioritizeAsGoal);
            }
            catch (Exception ex)
            {
                Modules.Logger.LogError(ex);
                return false;
            }
        }

        private static bool TryResetSainDecisionState(BotOwner follower)
        {
            if (!pitFireTeam.UseSainFollowerCombat(follower)) return false;
            if (follower == null) return false;

            try
            {
                if (!SainAddonBridge.IsFollowerCombatEnabled(follower))
                {
                    return false;
                }

                bool reset = SainAddonBridge.TryResetDecisionState(follower);
                if (!reset && !SainAddonBridge.HasRuntimeCallbacks && !_sainAddonDecisionResetBridgeErrorLogged)
                {
                    _sainAddonDecisionResetBridgeErrorLogged = true;
                    Modules.Logger.LogError("[SAIN] Decision reset bridge is unavailable. Ensure pitFireTeam SAIN addon is present and loaded.");
                }

                return reset;
            }
            catch (Exception ex)
            {
                Modules.Logger.LogInfo($"[Regroup] Failed to reset SAIN decision state for {follower?.Profile?.Nickname}");
                Modules.Logger.LogError(ex);
                return false;
            }
        }

        private static void PromoteEnemyAsGoal(BotOwner follower, string enemyProfileId, string reason)
        {
            EnemyInfo? promoted = GetTrackedEnemyInfo(follower, enemyProfileId);

            if (promoted != null)
            {
                promoted.PriorityIndex = 0;
                Enemy.RepairPersonalMemory(promoted, promoted.CurrPosition, Enemy.HasDirectPersonalContact(promoted));
                using (FollowerGoalEnemyTracker.Begin("AIBossPlayer.PromoteEnemyAsGoal", reason))
                {
                    follower.Memory.GoalEnemy = promoted;
                }
            }
        }

        private static List<Player> PrioritizeContactEnemies(IPlayer requester, List<Player> seenEnemies)
        {
            if (requester == null || seenEnemies == null || seenEnemies.Count <= 1)
            {
                return seenEnemies ?? new List<Player>();
            }

            Player? closestSeenEnemy = InteractableObjects.GetClosestSeenEnemy();
            Vector3 lookDirection = requester.LookDirection.sqrMagnitude > 0.001f
                ? requester.LookDirection.normalized
                : requester.Transform.forward;
            Vector3 requesterPosition = requester.Transform.position;

            return seenEnemies
                .Where(enemy => enemy != null)
                .Distinct()
                .OrderByDescending(enemy => closestSeenEnemy != null && enemy.ProfileId == closestSeenEnemy.ProfileId)
                .ThenByDescending(enemy =>
                {
                    Vector3 toEnemy = enemy.Position - requesterPosition;
                    if (toEnemy.sqrMagnitude < 0.001f)
                    {
                        return 1f;
                    }

                    return Vector3.Dot(lookDirection, toEnemy.normalized);
                })
                .ThenBy(enemy => (enemy.Position - requesterPosition).sqrMagnitude)
                .ToList();
        }

        private List<Player> FilterContactEnemyCandidates(IPlayer requester, List<Player> candidates)
        {
            if (requester == null || candidates == null || candidates.Count == 0)
            {
                return new List<Player>();
            }

            Vector3 requesterPosition = requester.Position;
            Vector3 lookDirection = requester.LookDirection.sqrMagnitude > 0.001f
                ? requester.LookDirection.normalized
                : requester.Transform.forward;
            float scanDistance = pitFireTeam.scanDistance?.Value ?? ContactLookDistance;
            float scanDistanceSqr = scanDistance * scanDistance;

            List<Player> filtered = new List<Player>();
            foreach (Player candidate in candidates)
            {
                if (candidate == null ||
                    !IsEligibleBossDirectedContactTarget(requester, candidate))
                {
                    continue;
                }

                Vector3 toCandidate = candidate.Position - requesterPosition;
                float distanceSqr = toCandidate.sqrMagnitude;
                if (distanceSqr < 0.01f || distanceSqr > scanDistanceSqr)
                {
                    continue;
                }

                if (Vector3.Dot(lookDirection, toCandidate.normalized) < ContactConeMinDot)
                {
                    continue;
                }

                if (!filtered.Any(enemy => enemy != null && enemy.ProfileId == candidate.ProfileId))
                {
                    filtered.Add(candidate);
                }
            }

            return filtered;
        }

        private static BotGroupEnemyInfo GetOrCreateContactEnemyGroupInfo(BotOwner follower, Player enemy, EnemyInfo trackedEnemy)
        {
            if (follower?.BotsGroup?.Enemies != null &&
                follower.BotsGroup.Enemies.TryGetValue(enemy, out BotGroupEnemyInfo groupInfo) &&
                groupInfo != null)
            {
                return groupInfo;
            }

            if (trackedEnemy?.GroupInfo != null)
            {
                return trackedEnemy.GroupInfo;
            }

            return new BotGroupEnemyInfo(enemy, follower.BotsGroup);
        }

        private List<Player> GetBossVisibleEnemiesForContact(IPlayer requester)
        {
            List<Player> result = new List<Player>();
            if (requester == null || bossGroup?.Enemies == null) return result;

            Vector3 firePos = requester.PlayerBones?.WeaponRoot?.position ?? (requester.Position + Vector3.up * 1.2f);
            foreach (var kv in bossGroup.Enemies)
            {
                IPlayer enemyPlayerRef = kv.Key;
                BotOwner enemyBot = enemyPlayerRef?.AIData?.BotOwner;
                if (enemyBot == null || enemyBot.IsDead || enemyBot.BotState != EBotState.Active) continue;

                Player enemy = enemyBot.GetPlayer as Player;
                if (enemy == null) continue;
                if (enemy.ProfileId == realPlayer.ProfileId) continue;
                if (Followers.Any(f => f != null && f.Profile?.ProfileId == enemy.ProfileId)) continue;


                if (enemy.MainParts == null) continue;
                if (!enemy.MainParts.TryGetValue(BodyPartType.head, out _) &&
                    !enemy.MainParts.TryGetValue(BodyPartType.body, out _))
                {
                    continue;
                }

                bool visible = false;
                if (enemy.MainParts.TryGetValue(BodyPartType.head, out var headPartVisible))
                {
                    visible = Utils.Utils.CanShootToTarget(
                        new ShootToPoint(headPartVisible.Position, 1),
                        firePos,
                        LayersMaskController.HighPolyWithTerrainMask,
                        false
                    );
                }

                if (!visible && enemy.MainParts.TryGetValue(BodyPartType.body, out var bodyPart))
                {
                    visible = Utils.Utils.CanShootToTarget(
                        new ShootToPoint(bodyPart.Position, 1),
                        firePos,
                        LayersMaskController.HighPolyWithTerrainMask,
                        false
                    );
                }

                if (!visible) continue;
                if (!result.Any(p => p != null && p.ProfileId == enemy.ProfileId))
                {
                    result.Add(enemy);
                }
            }

            return result;
        }

        private List<Player> GetSainContactFallbackEnemies(IPlayer requester)
        {
            List<Player> result = new List<Player>();
            if (requester == null) return result;

            IEnumerable<IPlayer> allPlayers = _botsController?.BotSpawner?._allPlayers;
            if (allPlayers == null) return result;

            Vector3 firePos = requester.PlayerBones?.WeaponRoot?.position ?? (requester.Position + Vector3.up * 1.2f);
            foreach (IPlayer candidateRef in allPlayers)
            {
                Player enemy = candidateRef as Player;
                if (enemy == null) continue;
                if (enemy.HealthController?.IsAlive != true) continue;
                if (enemy.ProfileId == requester.ProfileId || enemy.ProfileId == realPlayer.ProfileId) continue;
                if (Followers.Any(f => f != null && f.Profile?.ProfileId == enemy.ProfileId)) continue;

                BotOwner enemyBot = enemy.AIData?.BotOwner;
                if (enemyBot == null || enemyBot.IsDead || enemyBot.BotState != EBotState.Active) continue;

                bool hostile = false;
                if (enemyBot.BotsGroup != null)
                {
                    hostile = enemyBot.BotsGroup.IsEnemy(requester) || enemyBot.BotsGroup.IsPlayerEnemy(requester);
                }

                if (!hostile && enemyBot.Memory?.GoalEnemy?.ProfileId == requester.ProfileId)
                {
                    hostile = true;
                }

                if (!hostile) continue;
                if (!CanEnemyBeSeenForContact(enemy, firePos)) continue;

                result.Add(enemy);
            }

            return result;
        }

        private List<Player> GetBossDirectedVisibleEnemyCandidates(IPlayer requester)
        {
            List<Player> result = new List<Player>();
            if (requester == null || realPlayer == null)
            {
                return result;
            }

            var allPlayers = Singleton<GameWorld>.Instance?.AllAlivePlayersList ?? _botsController?.BotSpawner?._allPlayers;
            if (allPlayers == null)
            {
                return result;
            }

            Vector3 requesterPosition = requester.Position;
            Vector3 lookDirection = requester.LookDirection.sqrMagnitude > 0.001f
                ? requester.LookDirection.normalized
                : requester.Transform.forward;
            Vector3 firePos = requester.PlayerBones?.WeaponRoot?.position ?? (requesterPosition + Vector3.up * 1.2f);
            // A player can see over cover while their weapon root is still below it.
            Vector3 eyePos = realPlayer.InteractionRay.origin;
            float scanDistance = pitFireTeam.scanDistance?.Value ?? ContactLookDistance;
            float scanDistanceSqr = scanDistance * scanDistance;

            foreach (Player candidate in allPlayers)
            {
                if (candidate == null || candidate.HealthController?.IsAlive != true)
                {
                    continue;
                }

                if (!IsEligibleBossDirectedContactTarget(requester, candidate))
                {
                    continue;
                }

                Vector3 toCandidate = candidate.Position - requesterPosition;
                float distanceSqr = toCandidate.sqrMagnitude;
                if (distanceSqr < 0.01f || distanceSqr > scanDistanceSqr)
                {
                    continue;
                }

                if (Vector3.Dot(lookDirection, toCandidate.normalized) < ContactConeMinDot)
                {
                    continue;
                }

                if (!CanEnemyBeSeenForContact(candidate, firePos) &&
                    ((eyePos - requesterPosition).sqrMagnitude > 4f || !CanEnemyBeSeenForContact(candidate, eyePos)))
                {
                    continue;
                }

                result.Add(candidate);
            }

            return result;
        }

        private bool IsEligibleBossDirectedContactTarget(IPlayer requester, Player candidate)
        {
            if (requester == null || candidate == null)
            {
                return false;
            }

            if (candidate.ProfileId == requester.ProfileId || candidate.ProfileId == realPlayer?.ProfileId)
            {
                return false;
            }

            if (Followers.Any(follower => follower != null && follower.Profile?.ProfileId == candidate.ProfileId))
            {
                return false;
            }

            if (!candidate.IsAI)
            {
                return true;
            }

            BotOwner candidateBot = candidate.AIData?.BotOwner;
            if (candidateBot == null || candidateBot.IsDead || candidateBot.BotState != EBotState.Active)
            {
                return false;
            }

            if (BossPlayers.IsFollower(candidateBot))
            {
                return false;
            }

            WildSpawnType? role = candidate.Profile?.Info?.Settings?.Role;
            if (role.HasValue && Props.friendlyBotTypes.Contains(role.Value))
            {
                return false;
            }

            if (bossGroup?.Contains(candidateBot) == true)
            {
                return false;
            }

            // Contact gathers every visible candidate in its cone. Merely standing
            // beside the real target must not turn an encounter friend into an enemy.
            if (AllegiancePmcFriendship.IsSelectedFriendly(candidateBot, requester) ||
                AllegianceScavRelations.IsCalmedGroup(candidateBot.BotsGroup))
            {
                return false;
            }

            bool alreadyHostile = bossGroup?.IsEnemy(candidate) == true ||
                                   bossGroup?.IsPlayerEnemy(candidate) == true ||
                                   candidateBot.BotsGroup?.IsEnemy(requester) == true ||
                                   candidateBot.BotsGroup?.IsPlayerEnemy(requester) == true ||
                                   candidateBot.Memory?.GoalEnemy?.ProfileId == requester.ProfileId;

            bool samePmcSide = candidate.Side == requester.Side &&
                               (candidate.Side == EPlayerSide.Bear || candidate.Side == EPlayerSide.Usec);
            if (samePmcSide && Utils.Utils.FlagGet("pitFireTeam") && !Utils.Utils.FlagGet("isBadGuy") && !alreadyHostile)
            {
                return false;
            }

            if (role.HasValue)
            {
                List<WildSpawnType> protectedBossAllies = Props.BossFollowersType.ToList();
                protectedBossAllies.Add(WildSpawnType.exUsec);
                if (protectedBossAllies.Contains(role.Value) &&
                    !alreadyHostile &&
                    Utils.Utils.PlayerHasKnightQuest(realPlayer.Profile))
                {
                    return false;
                }
            }

            return true;
        }

        private static bool CanEnemyBeSeenForContact(Player enemy, Vector3 firePos)
        {
            if (enemy?.MainParts == null) return false;

            if (enemy.MainParts.TryGetValue(BodyPartType.head, out var headPart))
            {
                if (Utils.Utils.CanShootToTarget(new ShootToPoint(headPart.Position, 1), firePos, LayersMaskController.HighPolyWithTerrainMask, false))
                {
                    return true;
                }
            }

            if (enemy.MainParts.TryGetValue(BodyPartType.body, out var bodyPart))
            {
                if (Utils.Utils.CanShootToTarget(new ShootToPoint(bodyPart.Position, 1), firePos, LayersMaskController.HighPolyWithTerrainMask, false))
                {
                    return true;
                }
            }

            return false;
        }

        private static bool CanFollowerSeeEnemyForContact(BotOwner follower, Player enemy)
        {
            if (follower == null || enemy == null)
            {
                return false;
            }

            Vector3 firePos = follower.PlayerBones?.WeaponRoot?.position ?? (follower.Position + Vector3.up * 1.2f);
            return CanEnemyBeSeenForContact(enemy, firePos);
        }

        private bool TryGetMutualContactNeedHelpEnemy(
            IPlayer requester,
            List<Player> seenEnemies,
            out BotOwner? enemyBot)
        {
            enemyBot = null;
            if (requester == null || seenEnemies == null || seenEnemies.Count == 0)
            {
                return false;
            }

            Player? requesterPlayer = requester as Player ?? realPlayer;
            if (requesterPlayer == null)
            {
                return false;
            }

            foreach (Player enemy in seenEnemies)
            {
                if (enemy == null ||
                    enemy.HealthController?.IsAlive != true ||
                    enemy.ProfileId == requesterPlayer.ProfileId)
                {
                    continue;
                }

                BotOwner? candidateBot = enemy.AIData?.BotOwner;
                if (candidateBot == null ||
                    candidateBot.IsDead ||
                    candidateBot.BotState != EBotState.Active)
                {
                    continue;
                }

                if (!CanContactEnemySeeRequester(enemy, candidateBot, requesterPlayer))
                {
                    continue;
                }

                enemyBot = candidateBot;
                return true;
            }

            return false;
        }

        private static bool CanContactEnemySeeRequester(Player enemy, BotOwner enemyBot, Player requester)
        {
            if (enemy == null || requester == null)
            {
                return false;
            }

            Vector3 enemyFirePos = enemy.PlayerBones?.WeaponRoot?.position ?? (enemy.Position + Vector3.up * 1.2f);
            if (CanEnemyBeSeenForContact(requester, enemyFirePos))
            {
                return true;
            }

            EnemyInfo? goalEnemy = enemyBot?.Memory?.GoalEnemy;
            return goalEnemy?.ProfileId == requester.ProfileId &&
                   (goalEnemy.IsVisible || goalEnemy.CanShoot);
        }

        private static bool IsFollowerCloseEnoughForContactHelp(BotOwner follower, IPlayer requester)
        {
            if (follower == null || requester == null)
            {
                return false;
            }

            return (follower.Position - requester.Position).sqrMagnitude <=
                   ContactHelpCancelMaxDistance * ContactHelpCancelMaxDistance;
        }

        private bool CanReactToBossGesture(BotOwner follower, IPlayer requester)
        {
            return CanReactToBossGesture(follower, requester, TeamStatusGestureDistance);
        }

        internal bool CanReactToBossGesture(BotOwner follower, IPlayer requester, float maxDistance)
        {
            if (follower == null || requester == null || !CompanionTeamCommands.AllowsCurrentInput(follower)) return false;
            if (follower.IsDead || follower.BotState != EBotState.Active) return false;

            float distSqr = (follower.Position - requester.Position).sqrMagnitude;
            if (distSqr > maxDistance * maxDistance) return false;

            if (realPlayer?.MainParts == null) return false;
            bool hasHead = realPlayer.MainParts.TryGetValue(BodyPartType.head, out var headPart);
            bool hasBody = realPlayer.MainParts.TryGetValue(BodyPartType.body, out var bodyPart);
            if (!hasHead && !hasBody) return false;
            Vector3 followerFirePos = follower.WeaponRoot.position;

            bool seesHead = hasHead && Utils.Utils.CanShootToTarget(
                new ShootToPoint(headPart.Position, 1),
                followerFirePos,
                LayersMaskController.HighPolyWithTerrainMask,
                false
            );
            if (seesHead) return true;

            bool seesBody = hasBody && Utils.Utils.CanShootToTarget(
                new ShootToPoint(bodyPart.Position, 1),
                followerFirePos,
                LayersMaskController.HighPolyWithTerrainMask,
                false
            );
            return seesBody;
        }

        private static bool CanReactToBossPhrase(BotOwner follower, IPlayer requester, float maxDistance)
        {
            if (follower == null || requester == null || !CompanionTeamCommands.AllowsCurrentInput(follower)) return false;
            if (follower.IsDead || follower.BotState != EBotState.Active) return false;

            return (follower.Position - requester.Position).sqrMagnitude <= maxDistance * maxDistance;
        }

        private static bool IsFollowerLockedByLootCommand(BotOwner follower)
        {
            if (follower == null)
            {
                return false;
            }

            BotFollowerPlayer followerData = BossPlayers.Instance?.GetFollower(follower);
            if (followerData?.IsLootOrPickupCommandActive() == true ||
                followerData?.IsCommittedLootCommandActive() == true)
            {
                return true;
            }

            // Reservations begin when the order is assigned and remain through inventory cleanup.
            // They close the small gap before the request action has begun its committed loot phase.
            return InteractableObjects.IsTaker(follower) ||
                   InteractableObjects.IsBodyLootTaker(follower) ||
                   InteractableObjects.IsContainerLootTaker(follower);
        }

        private void HandleAttentionCommand()
        {
            const float enforceBlockSeconds = 2f;
            float now = Time.time;
            if (now - _lastAttentionCommandAt < AttentionCommandDebounceSeconds)
            {
                return;
            }

            _lastAttentionCommandAt = now;
            var clearedGroupIds = new HashSet<string>(StringComparer.Ordinal);
            var followers = CommandFollowers.Where(follower => follower != null && !follower.IsDead &&
                follower.BotState == EBotState.Active && BossPlayers.IsFollower(follower)).ToArray();
            var postureResets = new HashSet<BotOwner>();
            if (!HasFollowerCombat)
            {
                // Attention clears shared enemy state, so capture safety before processing any follower.
                foreach (var follower in followers)
                {
                    if ((follower.BotLay?.IsLay == true || follower.Mover?.TargetPose < 0.85f) &&
                        FollowerRecovery.CanRecoverPeacefulPosture(follower, BossPlayers.Instance?.GetFollower(follower)))
                    {
                        postureResets.Add(follower);
                    }
                }
            }

            foreach (var follower in followers)
            {
                try
                {
                    bool preserveLootTransaction = IsFollowerLockedByLootCommand(follower);
                    BotFollowerPlayer? followerData = BossPlayers.Instance?.GetFollower(follower);
                    if (!preserveLootTransaction)
                    {
                        if (!IsCombatRegroupContext())
                        {
                            followerData?.SetCanPatrol(false);
                        }
                        followerData?.ClearCommand("Attention:Look");
                    }

                    followerData?.ResetCombatPercentageOverrides("Attention");
                    followerData?.ClearOrderedPushTargetLock("Attention");
                    FollowerCombatTargetCommitments.ClearMission(follower, null, "Attention");

                    FollowerSoundAwareness.Attention(follower);
                    FollowerEnemyEnforceSuppression.Suppress(follower, enforceBlockSeconds);

                    ClearEnemyStateForAttention(follower, clearedGroupIds);

                    if (pitFireTeam.UseSainFollowerCombat(follower))
                    {
                        try
                        {
                            SainAddonBridge.TryForceReleaseFollowerCombatState(follower);
                            TryResetSainDecisionState(follower);
                        }
                        catch (Exception ex)
                        {
                            Modules.Logger.LogError($"[SAIN] Force-release combat state failed for attention follower={follower?.Profile?.Nickname}");
                            Modules.Logger.LogError(ex);
                        }
                    }
                    else
                    {
                        FollowerCombatLayer.TryForceReleaseCoreFollowerCombatState(follower, "Attention");
                    }

                    if (!preserveLootTransaction)
                    {
                        FollowerRecovery.SoftReset(follower);

                        if (postureResets.Contains(follower))
                        {
                            if (follower.BotLay?.IsLay == true)
                            {
                                // Use the native stance setter for an explicit peaceful order.
                                follower.BotLay.IsLay = false;
                                if (follower.BotLay.IsLay)
                                {
                                    pitFireTeam.Log.LogWarning($"[Attention] {follower.Profile?.Nickname ?? follower.ProfileId} stayed prone after the get-up request.");
                                }
                            }

                            if (follower.Mover?.TargetPose < 0.85f)
                            {
                                follower.SetPose(1f);
                            }
                        }
                    }

                    follower.BotTalk.TrySay(EPhraseTrigger.Roger, true);
                }
                catch (Exception ex)
                {
                    Modules.Logger.LogError($"[Attention] Follower cleanup failed follower={follower.Profile?.Nickname ?? follower.ProfileId}");
                    Modules.Logger.LogError(ex);
                }
            }
        }

        private static void ClearEnemyStateForAttention(BotOwner follower, HashSet<string> clearedGroupIds)
        {
            if (follower == null || follower.Memory == null)
            {
                return;
            }

            FollowerAwareness.ClearTransientState(follower);
            FollowerEnemyTracking.Clear(follower);
            FollowerContactEnemyRetention.ClearAndAllowNextGoalClear(follower);

            // Clear current goal enemy flags first.
            if (follower.Memory.GoalEnemy != null && follower.Memory.GoalEnemy.GroupInfo != null)
            {
                follower.Memory.GoalEnemy.GroupInfo.EnemyLastSeenTimeSense = 0f;
                follower.Memory.GoalEnemy.GroupInfo.IsHaveSeen = false;
            }

            // Remove known enemies from bot memory so command intent applies immediately.
            if (follower.EnemiesController?.EnemyInfos != null)
            {
                List<IPlayer> knownEnemies = follower.EnemiesController.EnemyInfos.Keys.ToList();
                foreach (IPlayer enemy in knownEnemies)
                {
                    if (enemy == null) continue;
                    follower.Memory.DeleteInfoAboutEnemy(enemy);
                }
            }

            // Followers in one boss group share the same enemy cache; clear it once per group per command.
            if (follower.BotsGroup?.Enemies != null)
            {
                string groupId = follower.BotsGroup.Id.ToString();
                bool shouldClearGroup = string.IsNullOrEmpty(groupId) || clearedGroupIds == null || clearedGroupIds.Add(groupId);
                if (shouldClearGroup)
                {
                    List<IPlayer> groupEnemies = follower.BotsGroup.Enemies.Keys.ToList();
                    foreach (IPlayer enemy in groupEnemies)
                    {
                        if (enemy == null) continue;
                        follower.BotsGroup.RemoveEnemy(enemy);
                    }
                }
            }

            using (FollowerGoalEnemyTracker.Begin("AIBossPlayer.ClearEnemyInfo", "clearFollowerEnemyCache"))
            {
                follower.Memory.GoalEnemy = null;
            }
            follower.Memory.LastEnemy = null;
        }


        public new AIBossPlayerLogic GetBossLogic()
        {
            return aBossLogic;
        }

        public bool AddEnemy(BotOwner bot)
        {
            if (!bossEnemies.Contains(bot) && !bot.IsDead && bot.BotState == EBotState.Active)
            {
                bossEnemies.Add(bot);

                if (bot.HealthController != null) bot.HealthController.DiedEvent += (EDamageType type) =>
                {
                    RemoveEnemy(bot);
                };
                if (bot.LeaveData != null) bot.LeaveData.OnLeave += (BotOwner _bot) =>
                {
                    RemoveEnemy(_bot);
                };

                return true;
            }

            return false;
        }
        public void RemoveEnemy(BotOwner bot)
        {
            if (bossEnemies.Contains(bot))
            {
                bossEnemies.Remove(bot);
            }
        }

        private void ApplyHoldGesture(IPlayer requester)
        {
            if (requester == null) return;

            if (requester is Player requesterPlayer)
            {
                // Focused hold path: if the boss is looking at one valid follower, command only that follower.
                BotOwner lookedFollower = FindLookedAtFollower(requesterPlayer, HoldGestureDistance);
                if (lookedFollower != null)
                {
                    bool applied = false;
                    if (!lookedFollower.IsDead &&
                        lookedFollower.BotState == EBotState.Active &&
                        !IsFollowerLockedByLootCommand(lookedFollower) &&
                        CanReactToBossGesture(lookedFollower, requesterPlayer, HoldGestureDistance))
                    {
                        BotFollowerPlayer lookedFollowerData = BossPlayers.Instance?.GetFollower(lookedFollower);
                        if (lookedFollowerData != null)
                        {
                            applied = ApplyHoldIntent(lookedFollower, lookedFollowerData, requester, crouch: true, source: "HoldGesture");
                        }
                    }

                    if (applied)
                    {
                        return;
                    }
                }
            }

            foreach (BotOwner follower in CommandFollowers)
            {
                if (follower == null || follower.IsDead || follower.BotState != EBotState.Active) continue;
                if (IsFollowerLockedByLootCommand(follower)) continue;
                if ((follower.Position - requester.Position).sqrMagnitude > HoldGestureDistance * HoldGestureDistance) continue;
                if (!CanReactToBossGesture(follower, requester, HoldGestureDistance)) continue;

                BotFollowerPlayer followerData = BossPlayers.Instance?.GetFollower(follower);
                if (followerData == null) continue;

                ApplyHoldIntent(follower, followerData, requester, crouch: true, source: "HoldGesture");
            }
        }

        private void ApplyStopPhrase(IPlayer requester)
        {
            if (requester == null) return;

            if (requester is Player requesterPlayer)
            {
                // Stop phrase uses the same HoldPosition command as hold gesture, but leaves crouch unchanged.
                BotOwner lookedFollower = FindLookedAtFollower(requesterPlayer, StopPhraseDistance);
                if (lookedFollower != null)
                {
                    bool applied = false;
                    if (!lookedFollower.IsDead &&
                        lookedFollower.BotState == EBotState.Active &&
                        !IsFollowerLockedByLootCommand(lookedFollower) &&
                        CanReactToBossPhrase(lookedFollower, requesterPlayer, StopPhraseDistance))
                    {
                        BotFollowerPlayer lookedFollowerData = BossPlayers.Instance?.GetFollower(lookedFollower);
                        if (lookedFollowerData != null)
                        {
                            applied = ApplyHoldIntent(lookedFollower, lookedFollowerData, requester, crouch: false, source: "StopPhrase");
                        }
                    }

                    if (applied)
                    {
                        return;
                    }
                }
            }

            foreach (BotOwner follower in CommandFollowers)
            {
                if (follower == null || follower.IsDead || follower.BotState != EBotState.Active) continue;
                if (IsFollowerLockedByLootCommand(follower)) continue;
                if (!CanReactToBossPhrase(follower, requester, StopPhraseDistance)) continue;

                BotFollowerPlayer followerData = BossPlayers.Instance?.GetFollower(follower);
                if (followerData == null) continue;

                ApplyHoldIntent(follower, followerData, requester, crouch: false, source: "StopPhrase");
            }
        }

        private static bool ApplyHoldIntent(BotOwner follower, BotFollowerPlayer followerData, IPlayer requester, bool crouch, string source)
        {
            if (follower == null || followerData == null)
            {
                return false;
            }

            bool combatContext = HasHoldCombatContext(follower, followerData);
            if (combatContext && IsPickedUpFollower(followerData) &&
                !RollPickupFollowerHoldAcceptance(follower, followerData, requester, source))
            {
                follower.BotTalk.TrySay(EPhraseTrigger.Negative, false);
                follower.Gesture.TryGestus(EInteraction.NoGesture, false);
                return true;
            }

            if (combatContext)
            {
                if (followerData.TryPeekActiveCommand(out FollowerCommandType command, out _, out _) &&
                    command == FollowerCommandType.PushEnemy)
                {
                    followerData.ClearCommand($"{source}:combatHoldReplacePush");
                }

                // Request-layer HoldPosition is intentionally blocked while combat/handoff signals
                // are still active. Route gesture/Stop hold intent through the same temporary
                // low-aggression path as the Hold Position phrase so combat remains the owner.
                followerData.SetTemporaryCombatAggressionOverride(0f, source);
            }
            else
            {
                followerData.ClearTemporaryCombatAggressionOverride($"{source}:outOfCombatHold");
                followerData.SetHoldPosition(float.PositiveInfinity, crouch);
            }

            follower.Gesture.TryGestus(EInteraction.OkGesture, false);
            return true;
        }

        private static bool HasHoldCombatContext(BotOwner follower, BotFollowerPlayer followerData)
        {
            return follower.Memory?.HaveEnemy == true ||
                   HasActiveCombatEnemy(follower) ||
                   followerData.HasCombatHandoffSignal();
        }

        private void ApplyTeamSplitCommand(IPlayer requester, bool split)
        {
            if (requester == null || !CompanionTeamCommands.SetSplit(this, split)) return;
            // The unit's split flags have been released before normal player Regroup admission.
            if (!split) ApplyRegroupCommand(requester, tightRegroup: false);
        }

        private void ApplyRegroupCommand(IPlayer requester, bool tightRegroup)
        {
            if (requester == null) return;

            bool combatRegroupContext = IsCombatRegroupContext();
            Vector3 bossPos = requester.Position;
            foreach (BotOwner follower in CommandFollowers)
            {
                if (follower == null || follower.IsDead || follower.BotState != EBotState.Active) continue;
                if (IsFollowerLockedByLootCommand(follower)) continue;
                BotFollowerPlayer followerData = BossPlayers.Instance?.GetFollower(follower);
                if (followerData == null) continue;
                if (!combatRegroupContext)
                {
                    followerData.SetCanPatrol(false);
                }
                else
                {
                    followerData.SetCombatRegroupBossAnchor(true);
                }

                if (pitFireTeam.ShouldUseSainRegroupRoute(follower, combatRegroupContext))
                {
                    // SAIN combat regroup path: clear/prepare SAIN decision state, then mark a regroup command
                    // for the addon combat layer to pick up instead of the core request movement action.
                    bool ignore = combatRegroupContext
                        ? ShouldIgnoreCombatRegroup(follower, bossPos, tightRegroup)
                        : ShouldIgnoreRegroup(follower, bossPos, tightRegroup);
                    if (ignore)
                    {
                        followerData.ClearCommand("Regroup:ignoredCloseOrHealing");
                        continue;
                    }

                    TryResetSainDecisionState(follower);
                    followerData.SetRegroup(20f, tightRegroup);
                    follower.Gesture.TryGestus(EInteraction.OkGesture, false);
                    continue;
                }

                // Core regroup path: FollowerRequestLayer consumes SetRegroup and runs the vanilla/core regroup action.
                if (ShouldIgnoreRegroup(follower, bossPos, tightRegroup))
                {
                    followerData.ClearCommand("Regroup:ignoredCloseOrHealing");
                    continue;
                }

                followerData.SetRegroup(20f, tightRegroup);
                follower.Gesture.TryGestus(EInteraction.OkGesture, false);
            }
        }

        private void ApplyOnYourOwnCommand(IPlayer requester)
        {
            if (requester == null) return;

            BotOwner focusedFollower = requester is Player requesterPlayer
                ? FindLookedAtFollower(requesterPlayer, PhraseCommandDistance, 0.15f, 4f)
                : null;
            bool combatContext = IsCombatRegroupContext();
            foreach (BotOwner follower in CommandFollowers)
            {
                if (follower == null || follower.IsDead || follower.BotState != EBotState.Active) continue;
                if (IsFollowerLockedByLootCommand(follower)) continue;
                if (focusedFollower != null && follower != focusedFollower) continue;

                BotFollowerPlayer followerData = BossPlayers.Instance?.GetFollower(follower);
                if (followerData == null) continue;

                followerData.ClearQueuedPushEnemyWhileHealing("OnYourOwn:dropQueuedPushWhileHealing");
                if (combatContext)
                {
                    followerData.SetCombatIndependent(true);
                    var policy = GameplayModeAddons.GetCompanionCommandPolicy(follower.Profile?.Info?.Settings?.Role.ToString());
                    if (policy?.OnYourOwnAggression is float aggression)
                        followerData.SetTemporaryCombatAggressionOverride(aggression, "OnYourOwn");
                }
                else
                {
                    followerData.ClearCommand("OnYourOwn:Patrol");
                    followerData.ClearTemporaryCombatAggressionOverride("OnYourOwn:Patrol");
                    followerData.SetCanPatrol(true);
                }
                follower.BotTalk.TrySay(EPhraseTrigger.Roger, false);
                follower.Gesture.TryGestus(EInteraction.OkGesture, false);
            }
        }

        private void ApplyCoverMeCommandDrop(IPlayer requester)
        {
            if (requester == null)
            {
                return;
            }

            bool combatContext = IsCombatRegroupContext();
            foreach (BotOwner follower in CommandFollowers)
            {
                if (follower == null || follower.IsDead || follower.BotState != EBotState.Active) continue;
                if (IsFollowerLockedByLootCommand(follower)) continue;

                BotFollowerPlayer followerData = BossPlayers.Instance?.GetFollower(follower);
                if (followerData == null) continue;

                if (combatContext)
                {
                    bool changed = !followerData.HasDeterminationOverride || !Mathf.Approximately(followerData.EffectiveSelfDetermination, 20f);
                    followerData.RequestOrderedPushCancel("CoverMe");
                    followerData.SetCombatIndependent(false);
                    if (changed) followerData.SetRegroup(20f, determinationRegroup: true);
                }
                else
                {
                    followerData.SetCanPatrol(false);
                }
                follower.Gesture.TryGestus(EInteraction.OkGesture, false);
            }
        }

        private void ApplyTakeLootCommand(IPlayer requester, LootItem target = null)
        {
            if (requester == null)
            {
                return;
            }

            LootItem lootItem = target ?? InteractableObjects.GetCurLootItem();
            if (lootItem == null)
            {
                return;
            }

            if (!InteractableObjects.TryGetLootNavPosition(lootItem, out Vector3 lootPosition))
            {
                LogLootAssignment("pickup", null, 0f, "targetNavPositionUnavailable", lootItem);
                return;
            }

            BotOwner closestFollower = FindClosestEligibleInteractionFollower(
                lootPosition,
                out float selectedNavDistance,
                command: "pickup");

            if (closestFollower == null)
            {
                LogLootAssignment("pickup", null, 0f, "noReachableEligibleFollower", lootItem);
                return;
            }

            LogLootAssignment("pickup", closestFollower, selectedNavDistance, "selected", lootItem);
            if (!InteractableObjects.SetTaker(closestFollower, lootItem))
            {
                LogLootAssignment("pickup", closestFollower, selectedNavDistance, "reservationRejected", lootItem);
                closestFollower.BotTalk.TrySay(EPhraseTrigger.Negative, false);
                return;
            }

            LogLootAssignment("pickup", closestFollower, selectedNavDistance, "reservationAccepted", lootItem);
            BotFollowerPlayer closestFollowerData = BossPlayers.Instance?.GetFollower(closestFollower);
            if (closestFollowerData == null)
            {
                LogLootAssignment("pickup", closestFollower, selectedNavDistance, "followerStateMissingAfterReservation", lootItem);
                InteractableObjects.RemoveTaker(closestFollower);
                return;
            }

            // Loot command path: reserve the world loot target, then store a timed TakeLootItem command
            // so GestureCommandAction can move to the item and transfer it.
            closestFollowerData.SetTakeLootItem(35f);
            LogFollowerCommandState(
                "pickup",
                closestFollower,
                closestFollowerData,
                FollowerCommandType.TakeLootItem,
                lootItem);
            closestFollower.BotTalk.TrySay(EPhraseTrigger.Roger, false);
            closestFollower.Gesture.TryGestus(EInteraction.OkGesture, false);
        }

        internal void ApplyTakeBodyGearCommand(IPlayer requester, Corpse target = null, FollowerLootMode mode = FollowerLootMode.Normal)
        {
            if (FollowerLootCommandPolicy.TryRefuseBodyContainer(requester, realPlayer, FollowerBots)) return;
            if (requester == null)
            {
                LogLootAssignment("body", null, 0f, "requesterMissing");
                return;
            }

            Corpse corpse = target ?? InteractableObjects.GetCurBodyLootTarget();
            LogLootAssignment("body", null, 0f, "requestReceived", corpse);
            if (corpse == null)
            {
                LogLootAssignment("body", null, 0f, "targetMissing");
                return;
            }

            if (InteractableObjects.IsBodyLootTargetReserved(corpse))
            {
                LogLootAssignment("body", null, 0f, "targetReserved", corpse);
                return;
            }

            InventoryEquipment corpseEquipment = corpse.ItemOwner?.RootItem as InventoryEquipment;
            bool teammateCorpse = TeammateCorpseIdentity.IsTeammateCorpseEquipment(corpseEquipment);
            if (!InteractableObjects.TryGetLootNavPosition(corpse, out Vector3 bodyPosition))
            {
                LogLootAssignment("body", null, 0f, "targetNavPositionUnavailable", corpse);
                return;
            }

            BotOwner closestFollower = teammateCorpse
                ? FindClosestEligibleInteractionFollower(
                    bodyPosition,
                    out float selectedNavDistance,
                    requireSquadMate: true,
                    command: "body")
                : FindBestEligibleLootCarrierFollower(
                    bodyPosition,
                    out selectedNavDistance,
                    requireSquadMate: true,
                    command: "body",
                    mode: mode);
            if (closestFollower == null)
            {
                LogLootAssignment("body", null, 0f, "noReachableEligibleFollower", corpse);
                return;
            }

            LogLootAssignment("body", closestFollower, selectedNavDistance, "selected", corpse);
            // A direct player order may deliberately revisit a completed corpse. The checked-body
            // history is an autonomous-looting filter; the active reservation remains authoritative.
            if (!InteractableObjects.SetBodyLootTaker(closestFollower, corpse, allowAlreadyChecked: true))
            {
                LogLootAssignment("body", closestFollower, selectedNavDistance, "reservationRejected", corpse);
                closestFollower.BotTalk.TrySay(EPhraseTrigger.Negative, false);
                return;
            }

            LogLootAssignment("body", closestFollower, selectedNavDistance, "reservationAccepted", corpse);
            BotFollowerPlayer closestFollowerData = BossPlayers.Instance?.GetFollower(closestFollower);
            if (closestFollowerData == null)
            {
                LogLootAssignment("body", closestFollower, selectedNavDistance, "followerStateMissingAfterReservation", corpse);
                InteractableObjects.RemoveBodyLootTaker(closestFollower);
                return;
            }

            // Body looting can take multiple inventory transactions, so reserve the corpse and
            // let the request action own the approach/interruption/cleanup lifecycle.
            closestFollowerData.SetTakeBodyGear(75f, mode);
            LogFollowerCommandState(
                "body",
                closestFollower,
                closestFollowerData,
                FollowerCommandType.TakeBodyGear,
                corpse);
            closestFollower.BotTalk.TrySay(EPhraseTrigger.Roger, false);
            closestFollower.Gesture.TryGestus(EInteraction.OkGesture, false);
        }

        internal void ApplyTakeContainerLootCommand(IPlayer requester, LootableContainer target = null, FollowerLootMode mode = FollowerLootMode.Normal)
        {
            if (FollowerLootCommandPolicy.TryRefuseBodyContainer(requester, realPlayer, FollowerBots)) return;
            if (requester == null)
            {
                return;
            }

            LootableContainer container = target ?? InteractableObjects.GetCurLootContainerTarget();
            Modules.Logger.LogInfo(
                $"[LootCommand][Assignment] command=container result=requestReceived " +
                $"target='{DescribeLootTarget(container)}'");
            if (container == null || !container.isActiveAndEnabled || container.DoorState == EDoorState.Locked)
            {
                Modules.Logger.LogInfo(
                    $"[LootCommand][Assignment] command=container " +
                    $"result={(container == null ? "targetMissing" : !container.isActiveAndEnabled ? "targetInactive" : "targetLocked")} " +
                    $"target='{DescribeLootTarget(container)}'");
                return;
            }

            if (InteractableObjects.IsContainerLootTargetReserved(container))
            {
                Modules.Logger.LogInfo(
                    $"[LootCommand][Assignment] command=container result=targetReserved " +
                    $"target='{DescribeLootTarget(container)}'");
                return;
            }

            if (!InteractableObjects.TryGetLootNavPosition(container, out Vector3 containerPosition))
            {
                LogLootAssignment("container", null, 0f, "targetNavPositionUnavailable", container);
                return;
            }

            BotOwner closestFollower = FindBestEligibleLootCarrierFollower(
                containerPosition,
                out float selectedNavDistance,
                requireSquadMate: true,
                command: "container",
                mode: mode);
            if (closestFollower == null)
            {
                LogLootAssignment("container", null, 0f, "noReachableEligibleFollower", container);
                return;
            }

            LogLootAssignment("container", closestFollower, selectedNavDistance, "selected", container);
            // As with bodies, the player's direct target selection may revisit a completed
            // container; autonomous selection keeps the completed-target filter enabled.
            if (!InteractableObjects.SetContainerLootTaker(closestFollower, container, allowAlreadyChecked: true))
            {
                LogLootAssignment("container", closestFollower, selectedNavDistance, "reservationRejected", container);
                closestFollower.BotTalk.TrySay(EPhraseTrigger.Negative, false);
                return;
            }

            LogLootAssignment("container", closestFollower, selectedNavDistance, "reservationAccepted", container);
            BotFollowerPlayer closestFollowerData = BossPlayers.Instance?.GetFollower(closestFollower);
            if (closestFollowerData == null)
            {
                LogLootAssignment("container", closestFollower, selectedNavDistance, "followerStateMissingAfterReservation", container);
                InteractableObjects.RemoveContainerLootTaker(closestFollower);
                return;
            }

            FollowerLootPriceService.RequestMarketPricesIfNeeded();
            closestFollowerData.SetTakeContainerLoot(75f, mode);
            LogFollowerCommandState(
                "container",
                closestFollower,
                closestFollowerData,
                FollowerCommandType.TakeContainerLoot,
                container);
            closestFollower.BotTalk.TrySay(EPhraseTrigger.Roger, false);
            closestFollower.Gesture.TryGestus(EInteraction.OkGesture, false);
        }

        private BotOwner FindClosestEligibleInteractionFollower(
            Vector3 targetPosition,
            out float selectedNavDistance,
            bool requireSquadMate = false,
            string command = "interaction")
        {
            BotOwner closestFollower = null;
            float bestNavDistance = float.MaxValue;
            NavMeshPath navMeshPath = new NavMeshPath();

            foreach (BotOwner follower in CommandFollowers)
            {
                if (follower == null)
                {
                    LogLootCandidate(command, null, "rejected", "missingFollower");
                    continue;
                }

                if (follower.IsDead || follower.BotState != EBotState.Active)
                {
                    LogLootCandidate(
                        command,
                        follower,
                        "rejected",
                        follower.IsDead ? "dead" : $"botState:{follower.BotState}");
                    continue;
                }

                if (follower.Memory?.HaveEnemy == true || HasActiveCombatEnemy(follower))
                {
                    LogLootCandidate(command, follower, "rejected", "combatEnemy");
                    continue;
                }

                BotFollowerPlayer followerData = BossPlayers.Instance?.GetFollower(follower);
                if (followerData == null)
                {
                    LogLootCandidate(command, follower, "rejected", "followerStateMissing");
                    continue;
                }

                if (requireSquadMate && !followerData.CanHandleBodyContainerLootCommands)
                {
                    LogLootCandidate(command, follower, "rejected", followerData.AllowsBodyContainerLootCommands ? "spawnedTeammateAlive" : "companionPolicy");
                    continue;
                }

                if (followerData.IsLootOrPickupCommandActive())
                {
                    LogLootCandidate(
                        command,
                        follower,
                        "rejected",
                        $"activeCommand:{GetActiveFollowerCommandName(followerData)}");
                    continue;
                }

                if (!Utils.Utils.TryGetCompletePathDistance(
                        follower.Position,
                        targetPosition,
                        out float navDistance,
                        navMeshPath))
                {
                    LogLootCandidate(command, follower, "rejected", "completePathUnavailable");
                    continue;
                }

                if (navDistance >= bestNavDistance)
                {
                    LogLootCandidate(command, follower, "eligibleNotSelected", "longerPath", navDistance);
                    continue;
                }

                LogLootCandidate(command, follower, "eligible", "shortestPathCandidate", navDistance);
                closestFollower = follower;
                bestNavDistance = navDistance;
            }

            selectedNavDistance = closestFollower != null ? bestNavDistance : 0f;
            return closestFollower;
        }

        private BotOwner FindBestEligibleLootCarrierFollower(
            Vector3 targetPosition,
            out float selectedNavDistance,
            bool requireSquadMate = false,
            string command = "loot",
            FollowerLootMode mode = FollowerLootMode.Normal)
        {
            BotOwner bestFollower = null;
            BotOwner gearEvaluationFallback = null;
            float bestNavDistance = float.MaxValue;
            float gearFallbackNavDistance = float.MaxValue;
            NavMeshPath navMeshPath = new NavMeshPath();
            var lootRequest = new FollowerLootRequest(mode);
            bool canAcquireEquipment = lootRequest.EnablesWeaponPickup(pitFireTeam.IsLootWeaponPickupEnabled()) ||
                lootRequest.EnablesGearPickup(pitFireTeam.lootFilterGear?.Value ?? true);

            foreach (BotOwner follower in CommandFollowers)
            {
                if (follower == null)
                {
                    LogLootCandidate(command, null, "rejected", "missingFollower");
                    continue;
                }

                if (follower.IsDead || follower.BotState != EBotState.Active)
                {
                    LogLootCandidate(
                        command,
                        follower,
                        "rejected",
                        follower.IsDead ? "dead" : $"botState:{follower.BotState}");
                    continue;
                }

                if (follower.Memory?.HaveEnemy == true || HasActiveCombatEnemy(follower))
                {
                    LogLootCandidate(command, follower, "rejected", "combatEnemy");
                    continue;
                }

                BotFollowerPlayer followerData = BossPlayers.Instance?.GetFollower(follower);
                if (followerData == null)
                {
                    LogLootCandidate(command, follower, "rejected", "followerStateMissing");
                    continue;
                }

                if (requireSquadMate && !followerData.CanHandleBodyContainerLootCommands)
                {
                    LogLootCandidate(command, follower, "rejected", followerData.AllowsBodyContainerLootCommands ? "spawnedTeammateAlive" : "companionPolicy");
                    continue;
                }

                if (followerData.IsLootOrPickupCommandActive())
                {
                    LogLootCandidate(
                        command,
                        follower,
                        "rejected",
                        $"activeCommand:{GetActiveFollowerCommandName(followerData)}");
                    continue;
                }

                // Loot range and ranking both use the route the follower can actually walk.
                // A direct-distance candidate behind walls or on another floor must not beat
                // a slightly farther follower with a short complete path to the target.
                if (!Utils.Utils.TryGetCompletePathDistance(
                        follower.Position,
                        targetPosition,
                        out float navDistance,
                        navMeshPath))
                {
                    LogLootCandidate(command, follower, "rejected", "completePathUnavailable");
                    continue;
                }

                if (navDistance > LootCarrierCommandDistance)
                {
                    LogLootCandidate(command, follower, "rejected", "pathBeyond22m", navDistance);
                    continue;
                }

                int freeArea = FollowerLootPriceService.GetBackpackAndPocketFreeArea(
                    follower.GetPlayer?.InventoryController?.Inventory?.Equipment);
                if (freeArea <= 0)
                {
                    // General body/container cargo is limited to backpack and pockets. Category-enabled
                    // looting can still produce a valid move with empty weapon slots or vest space,
                    // so retain the closest such follower only as a fallback for the real planner.
                    if (canAcquireEquipment && navDistance < gearFallbackNavDistance)
                    {
                        LogLootCandidate(
                            command,
                            follower,
                            "eligibleGearFallback",
                            "noBackpackPocketArea",
                            navDistance,
                            freeArea);
                        gearEvaluationFallback = follower;
                        gearFallbackNavDistance = navDistance;
                    }
                    else
                    {
                        LogLootCandidate(
                            command,
                            follower,
                            "rejected",
                            "noBackpackPocketArea",
                            navDistance,
                            freeArea);
                    }

                    continue;
                }

                if (navDistance >= bestNavDistance)
                {
                    LogLootCandidate(
                        command,
                        follower,
                        "eligibleNotSelected",
                        "longerPath",
                        navDistance,
                        freeArea);
                    continue;
                }

                LogLootCandidate(
                    command,
                    follower,
                    "eligible",
                    "cargoSpaceAndPath",
                    navDistance,
                    freeArea);
                bestFollower = follower;
                bestNavDistance = navDistance;
            }

            BotOwner selectedFollower = bestFollower ?? gearEvaluationFallback;
            selectedNavDistance = bestFollower != null
                ? bestNavDistance
                : gearEvaluationFallback != null
                    ? gearFallbackNavDistance
                    : 0f;
            return selectedFollower;
        }

        private static string GetActiveFollowerCommandName(BotFollowerPlayer followerData)
        {
            return followerData != null &&
                   followerData.TryPeekActiveCommand(out FollowerCommandType activeCommand, out _, out _)
                ? activeCommand.ToString()
                : "unknown";
        }

        [System.Diagnostics.Conditional("DEBUG")]
        private static void LogLootCandidate(
            string command,
            BotOwner follower,
            string result,
            string reason,
            float? navDistance = null,
            int? freeArea = null)
        {
            Modules.Logger.LogInfo(
                $"[LootCommand][Candidate] command={command} " +
                $"follower='{follower?.Profile?.Nickname ?? follower?.ProfileId ?? "none"}' " +
                $"result={result} reason={reason} " +
                $"navDistance={(navDistance.HasValue ? navDistance.Value.ToString("F1") : "n/a")} " +
                $"freeBackpackPocketArea={(freeArea.HasValue ? freeArea.Value.ToString() : "n/a")}");
        }

        [System.Diagnostics.Conditional("DEBUG")]
        private static void LogFollowerCommandState(
            string command,
            BotOwner follower,
            BotFollowerPlayer followerData,
            FollowerCommandType expectedCommand,
            UnityEngine.Object target)
        {
            FollowerCommandType activeCommand = FollowerCommandType.None;
            bool hasCommand = followerData != null &&
                              followerData.TryPeekActiveCommand(
                                  out activeCommand,
                                  out _,
                                  out _);
            bool accepted = hasCommand && activeCommand == expectedCommand;
            Modules.Logger.LogInfo(
                $"[LootCommand][Assignment] command={command} " +
                $"result={(accepted ? "commandStateAccepted" : "commandStateRejected")} " +
                $"follower='{follower?.Profile?.Nickname ?? follower?.ProfileId ?? "none"}' " +
                $"expected={expectedCommand} actual={(hasCommand ? activeCommand.ToString() : "none")} " +
                $"committed={followerData?.IsCommittedLootCommandActive() == true} " +
                $"target='{DescribeLootTarget(target)}'");
        }

        [System.Diagnostics.Conditional("DEBUG")]
        private static void LogLootAssignment(
            string command,
            BotOwner follower,
            float navDistance,
            string result,
            UnityEngine.Object target = null)
        {
            Modules.Logger.LogInfo(
                $"[LootCommand][Assignment] command={command} " +
                $"result={result} " +
                $"follower='{follower?.Profile?.Nickname ?? follower?.ProfileId ?? "none"}' " +
                $"navDistance={(follower != null ? navDistance.ToString("F1") : "n/a")} " +
                $"target='{DescribeLootTarget(target)}'");
        }

        private static string DescribeLootTarget(UnityEngine.Object target)
        {
            return target != null
                ? $"{target.name}#{target.GetInstanceID()}"
                : "none";
        }

        private void ApplyOpenDoorCommand(IPlayer requester)
        {
            if (requester == null)
            {
                return;
            }

            Door door = InteractableObjects.GetCurDoor();
            if (door == null)
            {
                return;
            }

            if (door.DoorState == EDoorState.Locked)
            {
                foreach (BotOwner follower in CommandFollowers)
                {
                    if (follower == null || follower.IsDead || follower.BotState != EBotState.Active)
                    {
                        continue;
                    }

                    if ((follower.Position - requester.Position).sqrMagnitude > 15f * 15f)
                    {
                        continue;
                    }

                    follower.BotTalk.TrySay(EPhraseTrigger.Negative, false);
                    follower.Gesture.TryGestus(EInteraction.NoGesture, false);
                    break;
                }
                return;
            }

            BotOwner closestFollower = null;
            float bestDistance = float.MaxValue;
            Vector3 doorPos = door.transform.position;

            foreach (BotOwner follower in CommandFollowers)
            {
                if (follower == null || follower.IsDead || follower.BotState != EBotState.Active)
                {
                    continue;
                }

                if (follower.Memory?.HaveEnemy == true || HasActiveCombatEnemy(follower))
                {
                    continue;
                }

                if (IsFollowerLockedByLootCommand(follower))
                {
                    continue;
                }

                BotFollowerPlayer followerData = BossPlayers.Instance?.GetFollower(follower);
                if (followerData == null || followerData.IsLootOrPickupCommandActive())
                {
                    continue;
                }

                float distance = (follower.Position - doorPos).magnitude;
                if (distance >= bestDistance)
                {
                    continue;
                }

                closestFollower = follower;
                bestDistance = distance;
            }

            if (closestFollower == null)
            {
                return;
            }

            if (!InteractableObjects.SetOpener(closestFollower, door))
            {
                closestFollower.BotTalk.TrySay(EPhraseTrigger.Negative, false);
                return;
            }

            BotFollowerPlayer closestFollowerData = BossPlayers.Instance?.GetFollower(closestFollower);
            if (closestFollowerData == null)
            {
                InteractableObjects.RemoveOpener(closestFollower);
                return;
            }

            // Door command path: reserve the door opener, then store a timed OpenDoor command for request action execution.
            closestFollowerData.SetOpenDoor(12f);
            closestFollower.BotTalk.TrySay(EPhraseTrigger.Roger, false);
            closestFollower.Gesture.TryGestus(EInteraction.OkGesture, false);
        }

        private void ClearFollowerCommands(IPlayer requester = null)
        {
            Player requesterPlayer = requester as Player;
            foreach (BotOwner follower in CommandFollowers)
            {
                if (follower == null || follower.IsDead || follower.BotState != EBotState.Active) continue;
                if (IsFollowerLockedByLootCommand(follower)) continue;
                BotFollowerPlayer followerData = BossPlayers.Instance?.GetFollower(follower);
                if (followerData == null) continue;

                followerData.ClearVanillaRequestState(requesterPlayer, "ClearFollowerCommands");
                followerData.ClearTemporaryCombatAggressionOverride("ClearFollowerCommands");
                followerData.ClearCommand("ClearFollowerCommands");
                followerData.SetCanPatrol(false);
            }
        }

        private readonly HashSet<string> _addonFollowerCombatProfiles = new HashSet<string>(StringComparer.Ordinal);
        public bool HasFollowerCombat => _activeFollowerCombatProfiles.Count > 0 || _addonFollowerCombatProfiles.Count > 0;
        internal void NotifyAddonCombatEpisode(BotOwner owner, bool active)
        {
            if (owner == null || string.IsNullOrEmpty(owner.ProfileId)) return;
            if (active) { _addonFollowerCombatProfiles.Add(owner.ProfileId); _combatPercentageResetAt = 0f; }
            else _addonFollowerCombatProfiles.Remove(owner.ProfileId);
        }
        private float _combatPercentageResetAt;
        private void UpdateCombatPercentageOverrides()
        {
            if (HasFollowerCombat || IsCombatRegroupContext()) { _combatPercentageResetAt = 0f; return; }
            if (_combatPercentageResetAt == 0f) { _combatPercentageResetAt = Time.time + 2f; return; }
            if (Time.time < _combatPercentageResetAt) return;
            foreach (BotOwner owner in Followers)
                BossPlayers.Instance?.GetFollower(owner)?.ResetCombatPercentageOverrides("squadCombatEnded");
            _combatPercentageResetAt = float.PositiveInfinity;
        }

        private bool IsCombatRegroupContext()
        {
            foreach (BotOwner follower in Followers)
            {
                if (follower == null || follower.IsDead || follower.BotState != EBotState.Active) continue;
                if (follower.Memory?.HaveEnemy == true) return true;
            }

            return false;
        }

        private static bool ShouldIgnoreRegroup(BotOwner follower, Vector3 bossPos, bool tightRegroup)
        {
            if (follower == null) return true;

            BotLogicDecision currentDecision = follower.Brain?.Agent?.LastResult().Action ?? BotLogicDecision.holdPosition;
            bool healing = follower.Medecine?.FirstAid?.Using == true ||
                           follower.Medecine?.SurgicalKit?.Using == true ||
                           currentDecision == BotLogicDecision.heal;
            if (healing) return true;

            float verticalDiff = Mathf.Abs(follower.Position.y - bossPos.y);
            if (verticalDiff > RegroupSameLevelTolerance)
            {
                return false;
            }

            float navDistance = Utils.Utils.GetNavDistance(follower.Position, bossPos);
            float closeDistance = tightRegroup
                ? BigBrain.Actions.GestureCommandAction.TightRegroupArriveNavDistance
                : RegroupCloseNavDistance;
            return navDistance <= closeDistance;
        }

        private static bool ShouldIgnoreCombatRegroup(BotOwner follower, Vector3 bossPos, bool tightRegroup)
        {
            if (follower == null) return true;

            BotLogicDecision currentDecision = follower.Brain?.Agent?.LastResult().Action ?? BotLogicDecision.holdPosition;
            bool healing = follower.Medecine?.FirstAid?.Using == true ||
                           follower.Medecine?.SurgicalKit?.Using == true ||
                           currentDecision == BotLogicDecision.heal;
            if (healing) return true;

            float verticalDiff = Mathf.Abs(follower.Position.y - bossPos.y);
            if (verticalDiff > RegroupSameLevelTolerance)
            {
                return false;
            }

            float navDistance = Utils.Utils.GetNavDistance(follower.Position, bossPos);
            float closeDistance = tightRegroup
                ? BigBrain.Actions.GestureCommandAction.TightRegroupArriveNavDistance
                : RegroupCloseNavDistance;
            return navDistance <= closeDistance;
        }

        private void HookFollowerDeath(BotOwner follower)
        {
            if (follower == null || follower.HealthController == null) return;
            if (_followerDeathHandlers.ContainsKey(follower.ProfileId)) return;

            Action<EDamageType> handler = _ => HandleFollowerDeath(follower);
            _followerDeathHandlers[follower.ProfileId] = handler;
            follower.HealthController.DiedEvent += handler;
        }

        private void UnhookFollowerDeath(BotOwner follower)
        {
            if (follower == null || follower.HealthController == null) return;
            if (!_followerDeathHandlers.TryGetValue(follower.ProfileId, out Action<EDamageType> handler)) return;

            follower.HealthController.DiedEvent -= handler;
            _followerDeathHandlers.Remove(follower.ProfileId);
        }

        private void HandleFollowerDeath(BotOwner deadFollower)
        {
            if (deadFollower == null) return;

            BotFollowerPlayer follower = BossPlayers.GetFollowerByProfileId(deadFollower.ProfileId);
            follower?.ClearCommand("FollowerDeath");
            InteractableObjects.RemoveTaker(deadFollower);
            InteractableObjects.RemoveBodyLootTaker(deadFollower);
            InteractableObjects.RemoveContainerLootTaker(deadFollower);
            InteractableObjects.RemoveOpener(deadFollower);

            SaveDeadFollowerProgress(deadFollower);

            FallenFollowerInfo info = new FallenFollowerInfo
            {
                DeadFollowerProfileId = deadFollower.ProfileId,
                Position = deadFollower.Position,
                ExpiresAt = Time.time + FriendlyDownObserveWindow
            };

            _pendingFriendlyDown[deadFollower.ProfileId] = info;
            TryAnnounceFriendlyDown(info);
            EnsureFriendlyDownTimer();
        }

        private void SaveDeadFollowerProgress(BotOwner deadFollower)
        {
            try
            {
                if (deadFollower == null || string.IsNullOrWhiteSpace(deadFollower.ProfileId))
                {
                    return;
                }

                BotFollowerPlayer follower = BossPlayers.GetFollowerByProfileId(deadFollower.ProfileId);
                if (follower == null || !follower.HasPersistentProgress)
                {
                    return;
                }

                Modules.Logger.LogInfo(
                    $"[Progress] Saving dead squadmate progress for '{deadFollower.Profile?.Nickname ?? deadFollower.ProfileId}'.");
                BossPlayers.SaveFollowersProgress(new List<BotFollowerPlayer> { follower });
            }
            catch (Exception ex)
            {
                Modules.Logger.LogError("Failed to save dead squadmate progress");
                Modules.Logger.LogError(ex);
            }
        }

        private void EnsureFriendlyDownTimer()
        {
            if (_friendlyDownTimer != null) return;

            _friendlyDownTimer = Utils.Utils.SetTimeout(() =>
            {
                try
                {
                    ProcessFriendlyDownPending();
                }
                catch (Exception ex)
                {
                    Modules.Logger.LogError("FriendlyDown timer update failed");
                    Modules.Logger.LogError(ex);
                }
            }, (int)FriendlyDownPollMs, true);
        }

        private void StopFriendlyDownTimerIfIdle()
        {
            if (_pendingFriendlyDown.Count > 0) return;
            if (_friendlyDownTimer == null) return;

            _friendlyDownTimer.Stop();
            _friendlyDownTimer = null;
        }

        private void ProcessFriendlyDownPending()
        {
            if (_pendingFriendlyDown.Count == 0)
            {
                StopFriendlyDownTimerIfIdle();
                return;
            }

            List<string> keys = _pendingFriendlyDown.Keys.ToList();
            foreach (string key in keys)
            {
                if (!_pendingFriendlyDown.TryGetValue(key, out FallenFollowerInfo info)) continue;

                if (Time.time > info.ExpiresAt)
                {
                    _pendingFriendlyDown.Remove(key);
                    continue;
                }

                if (info.Announced) continue;
                TryAnnounceFriendlyDown(info);
            }

            StopFriendlyDownTimerIfIdle();
        }

        private void TryAnnounceFriendlyDown(FallenFollowerInfo info)
        {
            if (info == null || info.Announced) return;

            BotOwner witness = FindClosestWitness(info.DeadFollowerProfileId, info.Position);
            if (witness == null) return;

            witness.BotTalk.TrySay(EPhraseTrigger.OnFriendlyDown, false);
            info.Announced = true;
            _pendingFriendlyDown.Remove(info.DeadFollowerProfileId);
        }

        internal void NotifyFollowerCombatLayerStarted(BotOwner follower)
        {
            if (follower == null || string.IsNullOrEmpty(follower.ProfileId))
            {
                return;
            }

            if (_activeFollowerCombatProfiles.Count == 0)
            {
                _postCombatEpisodeParticipants.Clear();
                _postCombatClearEpisodeArmed = true;
            }

            _activeFollowerCombatProfiles.Add(follower.ProfileId);
            _combatPercentageResetAt = 0f;
            _postCombatEpisodeParticipants.Add(follower.ProfileId);
        }

        internal void NotifyFollowerCombatLayerReleased(BotOwner follower, string reason)
        {
            if (follower != null && reason == "followerDismissed") _addonFollowerCombatProfiles.Remove(follower.ProfileId);
            if (follower == null || string.IsNullOrEmpty(follower.ProfileId) ||
                !_activeFollowerCombatProfiles.Remove(follower.ProfileId))
            {
                return;
            }

            if (_activeFollowerCombatProfiles.Count > 0)
            {
                return;
            }

            bool shouldConsiderClear = _postCombatClearEpisodeArmed &&
                string.Equals(reason, FollowerCombatLayer.LingerExpiredReason, StringComparison.Ordinal);
            _postCombatClearEpisodeArmed = false;

            if (shouldConsiderClear)
            {
                TryAnnouncePostCombatClear();
            }

            _postCombatEpisodeParticipants.Clear();
        }

        private void TryAnnouncePostCombatClear()
        {
            try
            {
                List<BotOwner> candidates = FollowerBots.Where(follower =>
                    follower != null &&
                    !follower.IsDead &&
                    follower.BotState == EBotState.Active &&
                    !string.IsNullOrEmpty(follower.Profile?.ProfileId) &&
                    _postCombatEpisodeParticipants.Contains(follower.Profile?.ProfileId) &&
                    follower.BotTalk != null &&
                    follower.BotTalk._canSay &&
                    !follower.BotTalk.IsSilenced &&
                    follower.BotsGroup != null &&
                    follower.GetPlayer?.Speaker != null &&
                    !follower.GetPlayer.Speaker.Speaking &&
                    !follower.GetPlayer.Speaker.Busy).ToList();

                if (candidates.Count == 0 || UnityEngine.Random.value >= PostCombatClearChance)
                {
                    return;
                }

                BotOwner speaker = candidates[UnityEngine.Random.Range(0, candidates.Count)];
                FollowerPostCombatClearPhraseGate.Arm(speaker, PostCombatClearPermitSeconds);
                speaker.BotTalk.TrySay(EPhraseTrigger.Clear, true);
            }
            catch (Exception ex)
            {
                Modules.Logger.LogError("[PostCombatLinger] Failed to announce squad clear");
                Modules.Logger.LogError(ex);
            }
        }

        private BotOwner FindClosestWitness(string deadFollowerProfileId, Vector3 deathPos)
        {
            BotOwner best = null;
            float bestDist = float.MaxValue;

            foreach (BotOwner follower in Followers)
            {
                if (follower == null || follower.IsDead || follower.BotState != EBotState.Active) continue;
                if (follower.ProfileId == deadFollowerProfileId) continue;

                float sqrDist = (follower.Position - deathPos).sqrMagnitude;
                if (sqrDist > FriendlyDownVisibilityDistance * FriendlyDownVisibilityDistance) continue;
                if (sqrDist >= bestDist) continue;
                if (!CanFollowerSeePosition(follower, deathPos)) continue;

                best = follower;
                bestDist = sqrDist;
            }

            return best;
        }

        private static bool CanFollowerSeePosition(BotOwner follower, Vector3 position)
        {
            if (follower == null) return false;

            Vector3 from = follower.WeaponRoot != null ? follower.WeaponRoot.position : follower.Position + Vector3.up * 1.2f;
            Vector3 target = position + Vector3.up * 0.6f;

            return Utils.Utils.CanShootToTarget(
                new ShootToPoint(target, 1),
                from,
                LayersMaskController.HighPolyWithTerrainMask,
                false
            );
        }

        private void ApplyComeWithMeGesture(Player requesterPlayer)
        {
            BotOwner lookedFollower = FindLookedAtFollower(requesterPlayer, ComeWithMeMaxDistance);
            if (lookedFollower == null)
            {
                Modules.Logger.LogInfo("[ComeHere] No visible follower under the interaction ray.");
                return;
            }
            if ((lookedFollower.Position - requesterPlayer.Position).sqrMagnitude > ComeWithMeMaxDistance * ComeWithMeMaxDistance)
            {
                Modules.Logger.LogInfo($"[ComeHere] follower={lookedFollower.ProfileId} rejected=outOfRange");
                return;
            }
            if (IsFollowerLockedByLootCommand(lookedFollower))
            {
                Modules.Logger.LogInfo($"[ComeHere] follower={lookedFollower.ProfileId} rejected=lootBusy");
                return;
            }
            if (!CanReactToBossGesture(lookedFollower, requesterPlayer, ComeWithMeMaxDistance))
            {
                Modules.Logger.LogInfo($"[ComeHere] follower={lookedFollower.ProfileId} rejected=cannotReact");
                return;
            }

            BotFollowerPlayer followerData = BossPlayers.Instance?.GetFollower(lookedFollower);
            if (followerData == null)
            {
                Modules.Logger.LogInfo($"[ComeHere] follower={lookedFollower.ProfileId} rejected=missingFollower");
                return;
            }

            if (HasActiveCombatEnemy(lookedFollower))
            {
                followerData.SetCombatComeToBossCover(8f);
                lookedFollower.Gesture.TryGestus(EInteraction.OkGesture, false);
                return;
            }

            // Come-with-me is a targeted short command; after arrival the follower returns to normal patrol.
            followerData.SetComeCloser(10f);
            lookedFollower.Gesture.TryGestus(EInteraction.OkGesture, false);
        }

        private void ApplyThereGesture(IPlayer requester)
        {
            if (requester == null) return;
            if (Time.time < _nextThereGestureAt) return;
            _nextThereGestureAt = Time.time + 0.6f;

            BotOwner closestFollower = null;
            float bestDist = float.MaxValue;
            Vector3 requesterPos = requester.Position;

            foreach (BotOwner follower in CommandFollowers)
            {
                if (follower == null || follower.IsDead || follower.BotState != EBotState.Active) continue;
                if (IsFollowerLockedByLootCommand(follower)) continue;
                float sqrDist = (follower.Position - requesterPos).sqrMagnitude;
                if (sqrDist > GestureCommandDistance * GestureCommandDistance) continue;
                if (!CanReactToBossGesture(follower, requester)) continue;
                if (sqrDist >= bestDist) continue;

                closestFollower = follower;
                bestDist = sqrDist;
            }

            if (closestFollower == null)
            {
                return;
            }

            BotFollowerPlayer followerData = BossPlayers.Instance?.GetFollower(closestFollower);
            if (followerData == null)
            {
                return;
            }

            bool combatCommand = HasActiveCombatEnemy(closestFollower);

            Vector3 commandTarget;
            bool hasTarget = combatCommand
                ? TryGetGoToCommandTarget(requester, CombatThereMaxDistance, out commandTarget)
                : TryGetGoToCommandTarget(requester, out commandTarget);
            if (!hasTarget)
            {
                RecordCommandSourceDiagnostic(
                    closestFollower,
                    combatCommand ? FollowerCommandType.CombatMoveToPointTactical : FollowerCommandType.MoveToPoint,
                    "ThereGesture",
                    "targetNotFound",
                    requester,
                    null,
                    combatCommand);
                return;
            }

            if (combatCommand &&
                (commandTarget - requester.Position).sqrMagnitude > CombatThereMaxDistance * CombatThereMaxDistance)
            {
                RecordCommandSourceDiagnostic(
                    closestFollower,
                    FollowerCommandType.CombatMoveToPointTactical,
                    "ThereGesture",
                    "combatTargetTooFar",
                    requester,
                    commandTarget,
                    true);
                closestFollower.BotTalk.TrySay(EPhraseTrigger.Negative, false);
                closestFollower.Gesture.TryGestus(EInteraction.NoGesture, false);
                return;
            }

            if (combatCommand && !TryAcceptCombatAdvanceOrder(closestFollower, followerData, requester,
                    closestFollower.Memory?.GoalEnemy, pointedMove: true))
            {
                RecordCommandSourceDiagnostic(closestFollower, FollowerCommandType.CombatMoveToPointTactical,
                    "ThereGesture", "refusedCombatPoint", requester, commandTarget, true);
                closestFollower.BotTalk.TrySay(EPhraseTrigger.Negative, false);
                closestFollower.Gesture.TryGestus(EInteraction.NoGesture, false);
                return;
            }

            // The command target is a ground/NavMesh point. It is correct for movement, but using
            // it directly as an out-of-combat look target makes nearby followers stare at their
            // feet. Keep combat tactical pointing exact; present normal movement as a level
            // forward bearing toward the destination.
            Vector3 commandLookTarget = combatCommand
                ? commandTarget
                : GetMoveToPointPresentationLookTarget(closestFollower, requester, commandTarget);
            ApplyFollowerLookOverride(closestFollower, commandLookTarget);

            if (combatCommand)
            {
                RecordCommandSourceDiagnostic(
                    closestFollower,
                    FollowerCommandType.CombatMoveToPointTactical,
                    "ThereGesture",
                    "acceptedCombatTactical",
                    requester,
                    commandTarget,
                    true);
                followerData.SetCombatMoveToPointTactical(commandTarget, 8f);
                closestFollower.Gesture.TryGestus(EInteraction.OkGesture, false);
                return;
            }

            if (CanAcceptThereCommand(closestFollower))
            {
                RecordCommandSourceDiagnostic(
                    closestFollower,
                    FollowerCommandType.MoveToPoint,
                    "ThereGesture",
                    "acceptedMoveToPoint",
                    requester,
                    commandTarget,
                    false);
                // There gesture path: sampled world point -> MoveToPoint command -> GestureCommandAction movement.
                followerData.SetMoveToPoint(commandTarget, 0f);
            }
            else
            {
                RecordCommandSourceDiagnostic(
                    closestFollower,
                    FollowerCommandType.MoveToPoint,
                    "ThereGesture",
                    "cannotAcceptThereCommand",
                    requester,
                    commandTarget,
                    false);
            }

            closestFollower.Gesture.TryGestus(EInteraction.OkGesture, false);
        }

        private void ApplyDirectionalLookPhrase(IPlayer requester, EPhraseTrigger phrase)
        {
            if (!TryGetDirectionalLookTarget(requester, phrase, out Vector3 lookTarget))
            {
                return;
            }

            foreach (BotOwner follower in CommandFollowers)
            {
                if (follower == null || follower.IsDead || follower.BotState != EBotState.Active) continue;
                if (IsFollowerLockedByLootCommand(follower)) continue;
                if (!CanReactToBossPhrase(follower, requester, PhraseCommandDistance)) continue;

                ApplyFollowerLookOverride(follower, lookTarget, 1f, 2f);
            }
        }

        private static bool TryGetDirectionalLookTarget(IPlayer requester, EPhraseTrigger phrase, out Vector3 lookTarget)
        {
            Vector3 direction = GetPlanarLookDirection(requester);
            if (direction.sqrMagnitude <= 0.001f)
            {
                lookTarget = Vector3.zero;
                return false;
            }

            switch (phrase)
            {
                case EPhraseTrigger.InTheFront:
                    break;

                case EPhraseTrigger.LeftFlank:
                    direction = Quaternion.Euler(0f, -90f, 0f) * direction;
                    break;

                case EPhraseTrigger.RightFlank:
                    direction = Quaternion.Euler(0f, 90f, 0f) * direction;
                    break;

                case EPhraseTrigger.OnSix:
                    direction = -direction;
                    break;

                default:
                    lookTarget = Vector3.zero;
                    return false;
            }

            lookTarget = GetLookTargetFromDirection(requester, direction);
            return true;
        }

        private static Vector3 GetLookTargetFromDirection(IPlayer requester, Vector3 direction)
        {
            Vector3 planarDirection = direction;
            planarDirection.y = 0f;
            if (planarDirection.sqrMagnitude <= 0.001f)
            {
                planarDirection = requester?.Transform?.forward ?? Vector3.forward;
                planarDirection.y = 0f;
            }

            if (planarDirection.sqrMagnitude <= 0.001f)
            {
                planarDirection = Vector3.forward;
            }

            return requester.Transform.position + planarDirection.normalized * ContactLookDistance;
        }

        private static Vector3 GetMoveToPointPresentationLookTarget(
            BotOwner follower,
            IPlayer requester,
            Vector3 commandTarget)
        {
            Vector3 planarDirection = commandTarget - follower.Position;
            planarDirection.y = 0f;
            if (planarDirection.sqrMagnitude <= 0.001f)
            {
                planarDirection = GetPlanarLookDirection(requester);
            }

            if (planarDirection.sqrMagnitude <= 0.001f)
            {
                planarDirection = follower.LookDirection;
                planarDirection.y = 0f;
            }

            if (planarDirection.sqrMagnitude <= 0.001f)
            {
                planarDirection = follower.Transform?.forward ?? Vector3.forward;
                planarDirection.y = 0f;
            }

            if (planarDirection.sqrMagnitude <= 0.001f)
            {
                planarDirection = Vector3.forward;
            }

            Vector3 lookOrigin = follower.WeaponRoot != null
                ? follower.WeaponRoot.position
                : follower.Position + Vector3.up * 1.2f;

            return lookOrigin + planarDirection.normalized * ContactLookDistance;
        }

        private static Vector3 GetPlanarLookDirection(IPlayer requester)
        {
            if (requester == null)
            {
                return Vector3.zero;
            }

            Vector3 direction = requester.LookDirection;
            direction.y = 0f;

            if (direction.sqrMagnitude > 0.001f)
            {
                return direction.normalized;
            }

            var transform = requester.Transform;
            if (transform == null)
            {
                return Vector3.zero;
            }

            direction = transform.forward;
            direction.y = 0f;
            return direction.sqrMagnitude > 0.001f ? direction.normalized : Vector3.zero;
        }

        private static bool ApplyFollowerLookOverride(BotOwner follower, Vector3 lookTarget, float minDuration = CommandLookOverrideMinSeconds, float maxDuration = CommandLookOverrideMaxSeconds)
        {
            if (follower == null)
            {
                return false;
            }

            float duration = Utils.Utils.Random(minDuration, maxDuration);
            return BotFollowerPlayer.TrySetCommandLookOverride(follower, lookTarget, duration);
        }

        private void ApplyHoldPositionCombatAggression(IPlayer requester)
        {
            ApplyTemporaryCombatAggressionCommand(requester, 0f, EPhraseTrigger.Roger);
        }

        private void ApplyGoGoGoCombatAggression(IPlayer requester)
        {
            ApplyTemporaryCombatAggressionCommand(requester, null, EPhraseTrigger.Roger);
        }

        private void ApplyTemporaryCombatAggressionCommand(IPlayer requester, float? overrideAggression, EPhraseTrigger response)
        {
            if (requester == null) return;

            BotOwner focusedFollower = null;
            if (requester is Player requesterPlayer)
            {
                focusedFollower = FindLookedAtFollower(requesterPlayer, PhraseCommandDistance, 0.15f, 4f);
            }

            foreach (BotOwner follower in CommandFollowers)
            {
                if (follower == null || follower.IsDead || follower.BotState != EBotState.Active) continue;
                if (IsFollowerLockedByLootCommand(follower)) continue;
                if (focusedFollower != null && follower != focusedFollower) continue;

                BotFollowerPlayer followerData = BossPlayers.Instance?.GetFollower(follower);
                if (followerData == null) continue;

                if (overrideAggression.HasValue)
                {
                    if (Mathf.Approximately(overrideAggression.Value, 0f) &&
                        HasHoldCombatContext(follower, followerData) &&
                        IsPickedUpFollower(followerData) &&
                        !RollPickupFollowerHoldAcceptance(follower, followerData, requester, "HoldPositionAggression"))
                    {
                        follower.BotTalk.TrySay(EPhraseTrigger.Negative, false);
                        follower.Gesture.TryGestus(EInteraction.NoGesture, false);
                        continue;
                    }

                    if (followerData.TryPeekActiveCommand(out FollowerCommandType command, out _, out _) &&
                        command == FollowerCommandType.PushEnemy)
                    {
                        followerData.ClearCommand("HoldPositionAggression");
                    }

                    // Combat hold phrase is stored as a temporary aggression override, not as a movement command.
                    followerData.SetTemporaryCombatAggressionOverride(
                        overrideAggression.Value,
                        "HoldPositionAggression");
                }
                else
                {
                    // Gogogo clears the temporary override so combat logic reads the persisted tactic aggression again.
                    followerData.ResetCombatPercentageOverrides("GoGoGo");
                }

                follower.BotTalk.TrySay(response, false);
                follower.Gesture.TryGestus(EInteraction.OkGesture, false);
            }
        }

        private sealed class SainPushTargetCandidate
        {
            public Player Enemy;
            public Vector3 LastKnownPosition;
        }

        // Resolve the spoken squad order once. Hidden targets use existing follower
        // reports; their live transforms never become command-time evidence.
        private SainPushTargetCandidate? SelectSainPushTarget(IPlayer requester, BotOwner? focusedFollower)
        {
            List<SainPushTargetCandidate> candidates = new List<SainPushTargetCandidate>();
            List<Player> visible = GetSuppressionVisibleEnemies(requester);
            foreach (Player enemy in visible)
            {
                if (enemy?.HealthController?.IsAlive != true ||
                    bossGroup?.IsEnemy(enemy) != true && bossGroup?.IsPlayerEnemy(enemy) != true)
                    continue;
                candidates.Add(new SainPushTargetCandidate { Enemy = enemy, LastKnownPosition = enemy.Position });
            }

            foreach (BotOwner follower in CommandFollowers)
            {
                if (follower == null || follower.IsDead || follower.BotState != EBotState.Active ||
                    focusedFollower != null && follower != focusedFollower) continue;
                EnemyInfo? goal = follower.Memory?.GoalEnemy;
                if (goal?.Person is not Player enemy || enemy.HealthController?.IsAlive != true ||
                    candidates.Any(candidate => candidate.Enemy.ProfileId == enemy.ProfileId) ||
                    !IsEligibleBossDirectedContactTarget(requester, enemy) ||
                    !TryGetSainPushKnownPosition(goal, out Vector3 known)) continue;
                candidates.Add(new SainPushTargetCandidate { Enemy = enemy, LastKnownPosition = known });
            }

            if (candidates.Count == 0) return null;
            Vector3 look = requester.LookDirection;
            look.y = 0f;
            if (look.sqrMagnitude <= 0.001f) look = requester.Transform.forward;
            look.y = 0f;
            look.Normalize();
            float bestDot = Mathf.Cos(30f * Mathf.Deg2Rad);
            SainPushTargetCandidate? selected = null;
            foreach (SainPushTargetCandidate candidate in candidates)
            {
                Vector3 direction = candidate.LastKnownPosition - requester.Position;
                direction.y = 0f;
                if (direction.sqrMagnitude <= 0.01f) continue;
                float dot = Vector3.Dot(look, direction.normalized);
                if (dot > bestDot) { bestDot = dot; selected = candidate; }
            }
            return selected ?? (candidates.Count == 1 ? candidates[0] : null);
        }

        private static bool TryGetSainPushKnownPosition(EnemyInfo goal, out Vector3 position)
        {
            position = Vector3.zero;
            if (goal.IsVisible && IsUsableSainPushPoint(goal.CurrPosition))
                position = goal.CurrPosition;
            else if (goal.HaveSeen && IsUsableSainPushPoint(goal.EnemyLastPositionReal))
                position = goal.EnemyLastPositionReal;
            else if (goal.PersonalLastSeenTime > 0f && IsUsableSainPushPoint(goal.PersonalLastPos))
                position = goal.PersonalLastPos;
            return IsUsableSainPushPoint(position);
        }

        private static bool IsUsableSainPushPoint(Vector3 point) =>
            !float.IsNaN(point.x) && !float.IsInfinity(point.x) &&
            !float.IsNaN(point.y) && !float.IsInfinity(point.y) &&
            !float.IsNaN(point.z) && !float.IsInfinity(point.z) &&
            point.sqrMagnitude > 0.01f;

        private static EnemyInfo? GetSainPushTargetInfo(BotOwner follower, Player enemy)
        {
            if (follower?.BotsGroup == null || follower.EnemiesController == null ||
                enemy?.HealthController?.IsAlive != true) return null;
            EnemyInfo? current = follower.Memory?.GoalEnemy;
            if (current?.ProfileId == enemy.ProfileId && current.Person?.HealthController?.IsAlive == true)
                return current;
            if (follower.BotsGroup.IsEnemy(enemy) != true &&
                follower.BotsGroup.IsPlayerEnemy(enemy) != true) return null;
            EnemyInfo? tracked = GetTrackedEnemyInfo(follower, enemy.ProfileId);
            if (tracked != null) return tracked;
            if (!follower.BotsGroup.Enemies.TryGetValue(enemy, out BotGroupEnemyInfo groupInfo) ||
                groupInfo == null || !IsUsableSainPushPoint(groupInfo.EnemyLastPosition)) return null;
            try
            {
                tracked = follower.EnemiesController.AddNew(follower.BotsGroup, enemy, groupInfo);
                if (tracked != null) follower.EnemiesController.SetInfo(enemy, tracked);
                return tracked;
            }
            catch (Exception ex)
            {
                Modules.Logger.LogError(ex);
                return null;
            }
        }

        private void ApplyGoForwardPhrase(IPlayer requester)
        {
            if (requester == null) return;
            if (Time.time < _nextThereGestureAt) return;
            _nextThereGestureAt = Time.time + 0.6f;
            int orderSequence = unchecked(++_advanceOrderSequence);

            BotOwner focusedFollower = null;
            if (requester is Player requesterPlayer)
            {
                focusedFollower = FindLookedAtFollower(requesterPlayer, PhraseCommandDistance);
            }

            SainPushTargetCandidate? squadTarget = null;
            if (CommandFollowers.Any(follower => follower != null &&
                (focusedFollower == null || follower == focusedFollower) &&
                SainAddonBridge.IsSainManSelected(follower) &&
                SainAddonBridge.IsFollowerCombatEnabled(follower)))
                squadTarget = SelectSainPushTarget(requester, focusedFollower);
            foreach (BotOwner follower in CommandFollowers)
            {
                if (follower == null || follower.IsDead || follower.BotState != EBotState.Active) continue;
                if (IsFollowerLockedByLootCommand(follower)) continue;
                if (focusedFollower != null && follower != focusedFollower) continue;

                BotFollowerPlayer followerData = BossPlayers.Instance?.GetFollower(follower);
                if (followerData == null) continue;

                EnemyInfo? goalEnemy = follower.Memory?.GoalEnemy;
                bool directedGrunt = squadTarget != null &&
                    SainAddonBridge.IsSainManSelected(follower) &&
                    SainAddonBridge.IsFollowerCombatEnabled(follower);
                EnemyInfo? directedInfo = directedGrunt
                    ? GetSainPushTargetInfo(follower, squadTarget!.Enemy) : null;
                bool hasCombatEnemy =
                    follower.Memory?.HaveEnemy == true ||
                    (goalEnemy != null && goalEnemy.Person?.HealthController?.IsAlive == true);

                if (hasCombatEnemy || directedGrunt)
                {
                    if (!TryAcceptCombatAdvanceOrder(follower, followerData, requester,
                            directedInfo ?? goalEnemy, pointedMove: false, orderSequence: orderSequence))
                    {
                        follower.BotTalk.TrySay(EPhraseTrigger.Negative, false);
                        follower.Gesture.TryGestus(EInteraction.NoGesture, false);
                        continue;
                    }

                    // Core tactics keep their existing per-follower push. Only a ready
                    // SAINGrunt consumes the command-time squad target.
                    bool accepted = directedGrunt
                        ? directedInfo != null && followerData.TrySetSainPushEnemy(
                            new SainPushOrder(squadTarget!.Enemy.ProfileId, squadTarget.LastKnownPosition),
                            directedInfo)
                        : hasCombatEnemy;
                    if (!directedGrunt && accepted) followerData.SetPushEnemy(12f);
                    if (accepted) followerData.SetTemporaryCombatAggressionOverride(100f, "GoForward");
                    if (!accepted) follower.BotTalk.TrySay(EPhraseTrigger.Negative, false);
                    else if (!FollowerCombatTactics.IsMarksman(followerData.CombatTactic))
                        follower.BotTalk.TrySay(EPhraseTrigger.Going, false);
                    follower.Gesture.TryGestus(accepted ? EInteraction.OkGesture : EInteraction.NoGesture, false);
                    continue;
                }

                if (!CanAcceptThereCommand(follower))
                {
                    RecordCommandSourceDiagnostic(
                        follower,
                        FollowerCommandType.MoveToPoint,
                        "GoForwardPhrase",
                        "cannotAcceptThereCommand",
                        requester,
                        null,
                        false);
                    continue;
                }

                if (!TryGetGoToCommandTarget(requester, out Vector3 commandTarget))
                {
                    RecordCommandSourceDiagnostic(
                        follower,
                        FollowerCommandType.MoveToPoint,
                        "GoForwardPhrase",
                        "targetNotFound",
                        requester,
                        null,
                        false);
                    return;
                }

                // Out of combat, GoForward falls back to the same MoveToPoint command as the There gesture.
                RecordCommandSourceDiagnostic(
                    follower,
                    FollowerCommandType.MoveToPoint,
                    "GoForwardPhrase",
                    "acceptedMoveToPoint",
                    requester,
                    commandTarget,
                    false);
                followerData.SetMoveToPoint(commandTarget, 0f);
                follower.Gesture.TryGestus(EInteraction.OkGesture, false);
            }
        }

        private void ApplySuppressPhrase(IPlayer requester)
        {
            if (requester == null) return;
            foreach (BotOwner follower in CommandFollowers)
            {
                if (follower == null || follower.IsDead || follower.BotState != EBotState.Active) continue;
                RecordCommandSourceDiagnostic(follower, FollowerCommandType.SuppressEnemy,
                    "SuppressPhrase", "received", requester, null, combatCommand: true);
            }
            if (Time.time < _nextThereGestureAt)
            {
                foreach (BotOwner follower in CommandFollowers)
                {
                    if (follower == null || follower.IsDead || follower.BotState != EBotState.Active) continue;
                    RecordCommandSourceDiagnostic(follower, FollowerCommandType.SuppressEnemy,
                        "SuppressPhrase", "debounced", requester, null, combatCommand: true);
                }
                return;
            }
            _nextThereGestureAt = Time.time + 0.6f;

            List<Player> bossVisibleEnemies = GetSuppressionVisibleEnemies(requester);
            TryGetPlayerFacingSuppressEnemy(requester, bossVisibleEnemies, out Player? playerFacingEnemy);
            List<SuppressCommandCandidate> suppressCandidates = new List<SuppressCommandCandidate>();
            BotOwner? closestResponseFollower = null;
            float closestResponseDistanceSqr = Mathf.Infinity;
            bool squadHasRifleman = HasActiveRiflemanFollower();
            foreach (BotOwner follower in CommandFollowers)
            {
                if (follower == null || follower.IsDead || follower.BotState != EBotState.Active) continue;

                float bossDistanceSqr = (follower.Position - requester.Position).sqrMagnitude;
                if (bossDistanceSqr < closestResponseDistanceSqr)
                {
                    closestResponseFollower = follower;
                    closestResponseDistanceSqr = bossDistanceSqr;
                }

                if (IsFollowerLockedByLootCommand(follower))
                {
                    RecordCommandSourceDiagnostic(follower, FollowerCommandType.SuppressEnemy,
                        "SuppressPhrase", "busy.lootCommand", requester, null, combatCommand: true);
                    continue;
                }

                BotFollowerPlayer followerData = BossPlayers.Instance?.GetFollower(follower);
                if (followerData == null) continue;

                bool isMarksman = FollowerCombatTactics.IsMarksman(followerData.CombatTactic);
                bool useAutomaticSecondary = isMarksman && !pitFireTeam.UseSainFollowerCombat(follower) &&
                                             (playerFacingEnemy != null || !squadHasRifleman) &&
                                             FollowerCombatCommon.HasLoadedAutomaticMarksmanSupportWeapon(follower);
                if (isMarksman && !useAutomaticSecondary)
                {
                    RecordCommandSourceDiagnostic(follower, FollowerCommandType.SuppressEnemy,
                        "SuppressPhrase", "unsupportedMarksmanWeapon", requester, null, combatCommand: true);
                    continue;
                }

                bool hasSuppressWeapon = FollowerCombatCommon.IsSuppressCapableWeapon(follower.WeaponManager?.ShootController?.Item);
                bool hasLauncher = !isMarksman && FollowerCombatCommon.HasUsableEquippedGrenadeLauncher(follower);
                if (!hasSuppressWeapon && !hasLauncher && !useAutomaticSecondary)
                {
                    RecordCommandSourceDiagnostic(follower, FollowerCommandType.SuppressEnemy,
                        "SuppressPhrase", "weaponUnavailable", requester, null, combatCommand: true);
                    continue;
                }

                InsertSuppressCommandCandidate(
                    suppressCandidates,
                    new SuppressCommandCandidate(
                        follower,
                        followerData,
                        bossDistanceSqr,
                        hasSuppressWeapon,
                        hasLauncher,
                        useAutomaticSecondary));
            }

            bool willSupress = false;
            if (playerFacingEnemy != null)
            {
                string targetProfileId = playerFacingEnemy.ProfileId;

                // A directed order belongs to the closest available follower already fighting
                // the enemy under the boss's crosshair. Looking through or past a nearby follower
                // must not redirect the order to that follower's unrelated GoalEnemy.
                for (int i = 0; i < suppressCandidates.Count; i++)
                {
                    SuppressCommandCandidate candidate = suppressCandidates[i];
                    if (!HasLivingGoalEnemy(candidate.Follower, targetProfileId) ||
                        IsUnavailableForDirectedSuppression(candidate.Follower, targetProfileId, retargeting: false))
                    {
                        continue;
                    }

                    if (TryIssueSuppressCommand(
                            candidate.Follower,
                            candidate.FollowerData,
                            playerFacingEnemy,
                            allowEnemyRetarget: false,
                            useAutomaticSecondary: candidate.UseAutomaticSecondary))
                    {
                        willSupress = true;
                        break;
                    }
                }

                // If nobody owns that target, a nearby follower may accept the boss's contact cue
                // only after his own enemy has been out of personal contact for more than two
                // seconds. The suppression objective still owns lane/position planning and will
                // answer Negative if it cannot create a safe action.
                if (!willSupress)
                {
                    float maxRetargetDistanceSqr = PhraseCommandDistance * PhraseCommandDistance;
                    for (int i = 0; i < suppressCandidates.Count; i++)
                    {
                        SuppressCommandCandidate candidate = suppressCandidates[i];
                        if (candidate.BossDistanceSqr > maxRetargetDistanceSqr ||
                            !CanRetargetFollowerForDirectedSuppression(candidate.Follower, targetProfileId) ||
                            IsUnavailableForDirectedSuppression(candidate.Follower, targetProfileId, retargeting: true))
                        {
                            continue;
                        }

                        if (TryIssueSuppressCommand(
                                candidate.Follower,
                                candidate.FollowerData,
                                playerFacingEnemy,
                                allowEnemyRetarget: true,
                                useAutomaticSecondary: candidate.UseAutomaticSecondary))
                        {
                            willSupress = true;
                            break;
                        }
                    }
                }
            }
            else
            {
                // With no enemy under the boss's crosshair, suppression stays follower-local: each
                // eligible follower may suppress only his own current living GoalEnemy.
                SuppressCommandCandidate? launcherCandidate = FindBestLauncherSuppressCandidate(suppressCandidates);

                for (int i = 0; i < suppressCandidates.Count; i++)
                {
                    SuppressCommandCandidate candidate = suppressCandidates[i];
                    if (IsUnavailableForHarmonizedSuppression(candidate.Follower))
                    {
                        RecordCommandSourceDiagnostic(candidate.Follower, FollowerCommandType.SuppressEnemy,
                            "SuppressPhrase", "busy.followerLocal", requester, null, combatCommand: true);
                        continue;
                    }

                    bool isLauncherCandidate = launcherCandidate.HasValue &&
                                               candidate.Follower == launcherCandidate.Value.Follower;
                    if (isLauncherCandidate &&
                        TryIssueSuppressCommand(
                            candidate.Follower,
                            candidate.FollowerData,
                            requestedEnemy: null,
                            allowEnemyRetarget: false,
                            requireLauncher: true))
                    {
                        willSupress = true;
                        continue;
                    }

                    if (!candidate.CanUseWeaponSuppression)
                    {
                        continue;
                    }

                    if (TryIssueSuppressCommand(
                            candidate.Follower,
                            candidate.FollowerData,
                            requestedEnemy: null,
                            allowEnemyRetarget: false,
                            forceWeapon: true,
                            useAutomaticSecondary: candidate.UseAutomaticSecondary))
                    {
                        willSupress = true;
                    }
                }
            }

            if (!willSupress && closestResponseFollower != null)
            {
                ReplyToSuppressionCommand(closestResponseFollower, accepted: false, "noViableSuppressor");
            }
        }

        private static void ReplyToSuppressionCommand(BotOwner follower, bool accepted, string reason)
        {
            if (follower == null || follower.IsDead || follower.BotState != EBotState.Active) return;
            EPhraseTrigger phrase = accepted ? EPhraseTrigger.Covering : EPhraseTrigger.Negative;
            // A command reply should not be discarded by the group's ambient chatter cooldown.
            // Native actor speech/silence scheduling remains authoritative; the gesture is independent.
            follower.BotTalk?.TrySay(phrase, false);
            follower.Gesture?.TryGestus(accepted ? EInteraction.OkGesture : EInteraction.NoGesture, false);
            BattleRecorder.RecordCommandDiagnostic(follower, FollowerCommandType.SuppressEnemy,
                "responseRequested", reason, () => new { accepted, phrase = phrase.ToString(), withGroupDelay = false });
        }

        private List<Player> GetSuppressionVisibleEnemies(IPlayer requester)
        {
            List<Player> visibleEnemies = GetBossVisibleEnemiesForContact(requester);
            AddDistinctPlayers(visibleEnemies, GetBossDirectedVisibleEnemyCandidates(requester));
            if (pitFireTeam.IsSAINInstalled)
            {
                AddDistinctPlayers(visibleEnemies, GetSainContactFallbackEnemies(requester));
            }

            return FilterContactEnemyCandidates(requester, visibleEnemies);
        }

        private static void AddDistinctPlayers(List<Player> destination, List<Player> source)
        {
            if (destination == null || source == null)
            {
                return;
            }

            for (int i = 0; i < source.Count; i++)
            {
                Player candidate = source[i];
                if (candidate != null &&
                    !destination.Any(existing => existing != null && existing.ProfileId == candidate.ProfileId))
                {
                    destination.Add(candidate);
                }
            }
        }

        private static bool TryGetPlayerFacingSuppressEnemy(
            IPlayer requester,
            List<Player> visibleEnemies,
            out Player? enemy)
        {
            enemy = null;
            if (requester == null || visibleEnemies == null || visibleEnemies.Count == 0)
            {
                return false;
            }

            Ray lookRay = requester is Player requesterPlayer
                ? requesterPlayer.InteractionRay
                : new Ray(
                    requester.PlayerBones?.WeaponRoot?.position ?? requester.Position + Vector3.up * 1.2f,
                    requester.LookDirection.sqrMagnitude > 0.001f
                        ? requester.LookDirection.normalized
                        : requester.Transform.forward);
            float bestAngle = SuppressTargetLookMaxAngleDegrees;
            float bestDistance = Mathf.Infinity;

            for (int i = 0; i < visibleEnemies.Count; i++)
            {
                Player candidate = visibleEnemies[i];
                if (candidate?.HealthController?.IsAlive != true ||
                    !TryGetFacingEnemyScore(lookRay, candidate, out float angle, out float distance))
                {
                    continue;
                }

                if (angle < bestAngle - 0.01f ||
                    (Mathf.Abs(angle - bestAngle) <= 0.01f && distance < bestDistance))
                {
                    bestAngle = angle;
                    bestDistance = distance;
                    enemy = candidate;
                }
            }

            return enemy != null;
        }

        private static bool TryGetFacingEnemyScore(Ray lookRay, Player enemy, out float angle, out float distance)
        {
            angle = Mathf.Infinity;
            distance = Mathf.Infinity;
            if (enemy == null)
            {
                return false;
            }

            ConsiderFacingEnemyPoint(lookRay, GetPlayerCombatCenter(enemy), ref angle, ref distance);
            if (enemy.MainParts != null)
            {
                if (enemy.MainParts.TryGetValue(BodyPartType.head, out var headPart) && headPart != null)
                {
                    ConsiderFacingEnemyPoint(lookRay, headPart.Position, ref angle, ref distance);
                }

                if (enemy.MainParts.TryGetValue(BodyPartType.body, out var bodyPart) && bodyPart != null)
                {
                    ConsiderFacingEnemyPoint(lookRay, bodyPart.Position, ref angle, ref distance);
                }
            }

            return angle <= SuppressTargetLookMaxAngleDegrees;
        }

        private static void ConsiderFacingEnemyPoint(Ray lookRay, Vector3 point, ref float bestAngle, ref float bestDistance)
        {
            Vector3 toPoint = point - lookRay.origin;
            float distance = toPoint.magnitude;
            if (distance <= 0.01f || Vector3.Dot(lookRay.direction, toPoint) <= 0f)
            {
                return;
            }

            float angle = Vector3.Angle(lookRay.direction, toPoint / distance);
            if (angle < bestAngle || (Mathf.Approximately(angle, bestAngle) && distance < bestDistance))
            {
                bestAngle = angle;
                bestDistance = distance;
            }
        }

        private readonly struct SuppressCommandCandidate
        {
            public SuppressCommandCandidate(
                BotOwner follower,
                BotFollowerPlayer followerData,
                float bossDistanceSqr,
                bool hasSuppressWeapon,
                bool hasLauncher,
                bool useAutomaticSecondary)
            {
                Follower = follower;
                FollowerData = followerData;
                BossDistanceSqr = bossDistanceSqr;
                HasSuppressWeapon = hasSuppressWeapon;
                HasLauncher = hasLauncher;
                UseAutomaticSecondary = useAutomaticSecondary;
            }

            public BotOwner Follower { get; }
            public BotFollowerPlayer FollowerData { get; }
            public float BossDistanceSqr { get; }
            public bool HasSuppressWeapon { get; }
            public bool HasLauncher { get; }
            public bool UseAutomaticSecondary { get; }
            public bool CanUseWeaponSuppression => HasSuppressWeapon || UseAutomaticSecondary;
        }

        private static void InsertSuppressCommandCandidate(
            List<SuppressCommandCandidate> candidates,
            SuppressCommandCandidate candidate)
        {
            for (int i = 0; i < candidates.Count; i++)
            {
                if (candidate.BossDistanceSqr < candidates[i].BossDistanceSqr)
                {
                    candidates.Insert(i, candidate);
                    return;
                }
            }

            candidates.Add(candidate);
        }

        private static SuppressCommandCandidate? FindBestLauncherSuppressCandidate(
            List<SuppressCommandCandidate> candidates)
        {
            SuppressCommandCandidate? bestCandidate = null;
            float bestScore = Mathf.Infinity;
            for (int i = 0; i < candidates.Count; i++)
            {
                SuppressCommandCandidate candidate = candidates[i];
                float targetScore = Mathf.Infinity;
                if (!candidate.HasLauncher ||
                    IsUnavailableForHarmonizedSuppression(candidate.Follower) ||
                    !TryScoreLauncherGoalEnemy(candidate.Follower, ref targetScore))
                {
                    continue;
                }

                float score = targetScore + candidate.BossDistanceSqr * 0.0005f;
                if (score < bestScore)
                {
                    bestScore = score;
                    bestCandidate = candidate;
                }
            }

            return bestCandidate;
        }

        private static bool TryScoreLauncherGoalEnemy(BotOwner follower, ref float bestScore)
        {
            EnemyInfo? goalEnemy = follower?.Memory?.GoalEnemy;
            if (goalEnemy?.Person?.HealthController?.IsAlive != true)
            {
                return false;
            }

            Vector3 targetPosition = goalEnemy.CurrPosition;
            if (targetPosition.sqrMagnitude <= 0.01f)
            {
                targetPosition = goalEnemy.EnemyLastPositionReal;
            }
            if (targetPosition.sqrMagnitude <= 0.01f)
            {
                targetPosition = goalEnemy.PersonalLastPos;
            }
            if (targetPosition.sqrMagnitude <= 0.01f)
            {
                targetPosition = goalEnemy.Person?.Position ?? Vector3.zero;
            }
            if (targetPosition.sqrMagnitude <= 0.01f)
            {
                return false;
            }

            float maxDistanceSqr =
                OrderedLauncherSecondSuppressMaxEnemyDistance * OrderedLauncherSecondSuppressMaxEnemyDistance;
            float distanceSqr = (targetPosition - follower.Position).sqrMagnitude;
            if (distanceSqr > maxDistanceSqr ||
                FollowerShotSafety.IsFriendlyNearImpact(follower, targetPosition, 12f))
            {
                return false;
            }

            Vector3 fireOrigin = follower.WeaponRoot != null
                ? follower.WeaponRoot.position
                : follower.Position + Vector3.up * 1.2f;
            if (FollowerShotSafety.IsFriendlyInSuppressionLane(follower, fireOrigin, targetPosition))
            {
                return false;
            }

            bool directLane = Utils.Utils.CanShootToTarget(
                new ShootToPoint(targetPosition, 1f),
                fireOrigin,
                follower.LookSensor.Mask,
                false);
            float score = Mathf.Sqrt(distanceSqr) + (directLane ? 0f : 75f);
            if (score < bestScore)
            {
                bestScore = score;
            }

            return true;
        }

        private static Vector3 GetPlayerCombatCenter(Player player)
        {
            if (player?.MainParts != null &&
                player.MainParts.TryGetValue(BodyPartType.body, out var bodyPart) &&
                bodyPart != null)
            {
                return bodyPart.Position;
            }

            return player?.Transform != null ? player.Transform.position : player?.Position ?? Vector3.zero;
        }

        private bool HasActiveRiflemanFollower()
        {
            foreach (BotOwner follower in CommandFollowers)
            {
                if (follower == null || follower.IsDead || follower.BotState != EBotState.Active)
                {
                    continue;
                }

                BotFollowerPlayer followerData = BossPlayers.Instance?.GetFollower(follower);
                if (followerData != null && !FollowerCombatTactics.IsMarksman(followerData.CombatTactic))
                {
                    return true;
                }
            }

            return false;
        }

        private static bool IsUnavailableForHarmonizedSuppression(BotOwner follower)
        {
            if (follower == null)
            {
                return true;
            }

            if (IsFollowerHealingOrNeedsHeal(follower) ||
                FollowerAwareness.WasRecentlyDamaged(follower) ||
                follower.Memory?.IsUnderFire == true ||
                follower.DogFight?.DogFightState > BotDogFightStatus.none)
            {
                return true;
            }

            EnemyInfo? goalEnemy = follower.Memory?.GoalEnemy;
            if (goalEnemy?.Person?.HealthController?.IsAlive == true &&
                (goalEnemy.IsVisible || goalEnemy.CanShoot || goalEnemy.Distance <= CombatDistanceConfiguration.Instance.GetCloseQuarterDistance()))
            {
                return true;
            }

            BotLogicDecision currentDecision = follower.Brain?.Agent?.LastResult().Action ?? BotLogicDecision.holdPosition;
            return currentDecision == BotLogicDecision.heal ||
                   currentDecision == BotLogicDecision.healStimulators ||
                   currentDecision == BotLogicDecision.dogFight ||
                   currentDecision == BotLogicDecision.shootFromPlace ||
                   currentDecision == BotLogicDecision.shootFromCover ||
                   currentDecision == BotLogicDecision.attackMoving ||
                   currentDecision == BotLogicDecision.attackMovingWithSuppress ||
                   currentDecision == (BotLogicDecision)CustomBotDecisions.attackRetreat ||
                   currentDecision == BotLogicDecision.runToCover ||
                   currentDecision == BotLogicDecision.goToEnemy ||
                   currentDecision == BotLogicDecision.runToEnemy ||
                   currentDecision == BotLogicDecision.runAwayGrenade ||
                   currentDecision == BotLogicDecision.runAwayBTR;
        }

        private static bool HasLivingGoalEnemy(BotOwner follower, string enemyProfileId)
        {
            EnemyInfo? goalEnemy = follower?.Memory?.GoalEnemy;
            return goalEnemy?.Person?.HealthController?.IsAlive == true &&
                   string.Equals(goalEnemy.ProfileId, enemyProfileId, StringComparison.Ordinal);
        }

        private static bool CanRetargetFollowerForDirectedSuppression(BotOwner follower, string targetProfileId)
        {
            EnemyInfo? goalEnemy = follower?.Memory?.GoalEnemy;
            if (goalEnemy?.Person?.HealthController?.IsAlive != true)
            {
                return true;
            }

            if (string.Equals(goalEnemy.ProfileId, targetProfileId, StringComparison.Ordinal) ||
                goalEnemy.IsVisible ||
                goalEnemy.CanShoot)
            {
                return false;
            }

            return goalEnemy.PersonalLastSeenTime <= 0f ||
                   Time.time - goalEnemy.PersonalLastSeenTime > SuppressRetargetStaleEnemySeconds;
        }

        private static bool IsUnavailableForDirectedSuppression(
            BotOwner follower,
            string targetProfileId,
            bool retargeting)
        {
            if (follower == null ||
                IsFollowerHealingOrNeedsHeal(follower) ||
                FollowerAwareness.WasRecentlyDamaged(follower) ||
                follower.Memory?.IsUnderFire == true ||
                follower.DogFight?.DogFightState > BotDogFightStatus.none)
            {
                return true;
            }

            BotLogicDecision currentDecision = follower.Brain?.Agent?.LastResult().Action ?? BotLogicDecision.holdPosition;
            if (currentDecision == BotLogicDecision.heal ||
                currentDecision == BotLogicDecision.healStimulators ||
                currentDecision == BotLogicDecision.dogFight ||
                currentDecision == BotLogicDecision.runAwayGrenade ||
                currentDecision == BotLogicDecision.runAwayBTR)
            {
                return true;
            }

            EnemyInfo? goalEnemy = follower.Memory?.GoalEnemy;
            bool ownsRequestedEnemy = goalEnemy?.Person?.HealthController?.IsAlive == true &&
                                      string.Equals(goalEnemy.ProfileId, targetProfileId, StringComparison.Ordinal);
            if (ownsRequestedEnemy || !retargeting)
            {
                return false;
            }

            // A stale target can be replaced only while the follower is not already committed to
            // survival movement or a live fight against that different target.
            return currentDecision == (BotLogicDecision)CustomBotDecisions.attackRetreat ||
                   currentDecision == BotLogicDecision.runToCover;
        }

        private bool TryIssueSuppressCommand(
            BotOwner? follower,
            BotFollowerPlayer? followerData,
            Player? requestedEnemy,
            bool allowEnemyRetarget,
            bool requireLauncher = false,
            bool forceWeapon = false,
            bool useAutomaticSecondary = false)
        {
            if (follower == null ||
                followerData == null ||
                follower.IsDead ||
                follower.BotState != EBotState.Active)
            {
                return false;
            }

            bool hasLauncher = FollowerCombatCommon.HasUsableEquippedGrenadeLauncher(follower);
            if (requireLauncher && !hasLauncher)
            {
                return false;
            }

            bool hasSuppressWeapon = FollowerCombatCommon.IsSuppressCapableWeapon(follower.WeaponManager?.ShootController?.Item);
            if (forceWeapon && !hasSuppressWeapon && !useAutomaticSecondary)
            {
                return false;
            }

            if (!hasSuppressWeapon && !hasLauncher && !useAutomaticSecondary)
            {
                return false;
            }

            if (!TryEnsureSuppressEnemy(follower, requestedEnemy, allowEnemyRetarget))
            {
                return false;
            }

            followerData.SetSuppressEnemy(
                6f,
                Vector3.zero,
                requireLauncher,
                forceWeapon,
                useAutomaticSecondary,
                requestedEnemy?.ProfileId);
            ReplyToSuppressionCommand(follower, accepted: true, "orderAccepted");
            return true;
        }

        private void ApplyNeedSniperPhrase(IPlayer requester)
        {
            if (requester == null) return;

            // Seed fresh contact first, then let marksman combat convert it into a firing-position move.
            ProcessContactCommand(requester);

            foreach (BotOwner follower in CommandFollowers)
            {
                if (follower == null || follower.IsDead || follower.BotState != EBotState.Active) continue;
                if (IsFollowerLockedByLootCommand(follower)) continue;

                BotFollowerPlayer? followerData = BossPlayers.Instance?.GetFollower(follower);
                if (followerData == null ||
                    IsPickedUpFollower(followerData) ||
                    !FollowerCombatTactics.IsMarksman(followerData.CombatTactic))
                {
                    continue;
                }

                if (IsMarksmanUnavailableForNeedSniper(follower))
                {
                    follower.BotTalk.TrySay(EPhraseTrigger.Negative, false);
                    follower.Gesture.TryGestus(EInteraction.NoGesture, false);
                    continue;
                }

                followerData.SetNeedSniper(10f);
                followerData.ClearTemporaryCombatAggressionOverride("NeedSniper");
                follower.BotTalk.TrySay(EPhraseTrigger.Roger, false);
            }
        }

        private void ApplyNeedHelpPhrase(IPlayer requester)
        {
            if (requester == null) return;

            if (!TryGetClosestNeedHelpEnemy(out BotOwner enemyBot))
            {
                return;
            }

            aBossLogic.MarkManualUnderAttack(enemyBot);
            foreach (BotOwner follower in CommandFollowers)
            {
                if (follower == null || follower.IsDead || follower.BotState != EBotState.Active) continue;
                if (IsFollowerLockedByLootCommand(follower)) continue;
                var followerData = BossPlayers.Instance?.GetFollower(follower);
                followerData?.RequestTeamSplitHelp(enemyBot);
                followerData?.RequestOrderedPushCancel("NeedHelp");
                PrioritizeEnemy(follower, enemyBot);
            }
        }

        private bool TryGetClosestNeedHelpEnemy(out BotOwner enemyBot)
        {
            enemyBot = null;
            float bestDistanceSqr = Mathf.Infinity;

            ConsiderNeedHelpEnemies(bossEnemies, ref enemyBot, ref bestDistanceSqr);

            if (bossGroup?.Enemies != null)
            {
                foreach (IPlayer enemyPlayerRef in bossGroup.Enemies.Keys)
                {
                    ConsiderNeedHelpEnemy(enemyPlayerRef?.AIData?.BotOwner, ref enemyBot, ref bestDistanceSqr);
                }
            }

            List<Player> visibleEnemies = GetBossVisibleEnemiesForContact(realPlayer);
            if (pitFireTeam.IsSAINInstalled && (visibleEnemies == null || visibleEnemies.Count == 0))
            {
                visibleEnemies = GetSainContactFallbackEnemies(realPlayer);
            }

            if (visibleEnemies != null)
            {
                foreach (Player enemy in visibleEnemies)
                {
                    ConsiderNeedHelpEnemy(enemy?.AIData?.BotOwner, ref enemyBot, ref bestDistanceSqr);
                }
            }

            return enemyBot != null;
        }

        private void ConsiderNeedHelpEnemies(
            IEnumerable<BotOwner> enemies,
            ref BotOwner closestEnemy,
            ref float bestDistanceSqr)
        {
            if (enemies == null)
            {
                return;
            }

            foreach (BotOwner enemy in enemies)
            {
                ConsiderNeedHelpEnemy(enemy, ref closestEnemy, ref bestDistanceSqr);
            }
        }

        private void ConsiderNeedHelpEnemy(
            BotOwner candidate,
            ref BotOwner closestEnemy,
            ref float bestDistanceSqr)
        {
            if (!IsValidNeedHelpEnemy(candidate))
            {
                return;
            }

            float distanceSqr = (realPlayer.Position - candidate.Position).sqrMagnitude;
            if (distanceSqr >= bestDistanceSqr)
            {
                return;
            }

            closestEnemy = candidate;
            bestDistanceSqr = distanceSqr;
        }

        private bool IsValidNeedHelpEnemy(BotOwner candidate)
        {
            if (candidate == null ||
                candidate.IsDead ||
                candidate.BotState != EBotState.Active ||
                candidate.GetPlayer?.HealthController?.IsAlive != true)
            {
                return false;
            }

            if (candidate.ProfileId == realPlayer.ProfileId ||
                Followers.Any(follower => follower != null && follower.Profile?.ProfileId == candidate.ProfileId))
            {
                return false;
            }

            if (candidate.GetPlayer?.Profile?.Info?.Settings?.Role is WildSpawnType role &&
                Props.friendlyBotTypes.Contains(role))
            {
                return false;
            }

            return true;
        }

        private static bool IsMarksmanUnavailableForNeedSniper(BotOwner follower)
        {
            return IsMarksmanBusyWithOwnFight(follower) ||
                   IsFollowerHealingOrNeedsHeal(follower);
        }

        private static bool IsFollowerHealingOrNeedsHeal(BotOwner follower)
        {
            if (follower?.Medecine == null)
            {
                return false;
            }

            ETagStatus? healthStatus = follower.GetPlayer?.HealthStatus;
            return follower.Medecine.FirstAid?.Have2Do == true ||
                   follower.Medecine.SurgicalKit?.HaveWork == true ||
                   follower.Medecine.FirstAid?.Using == true ||
                   follower.Medecine.SurgicalKit?.Using == true ||
                   follower.Medecine.Stimulators?.Using == true ||
                   healthStatus == ETagStatus.BadlyInjured ||
                   healthStatus == ETagStatus.Dying;
        }

        private static bool IsMarksmanBusyWithOwnFight(BotOwner follower)
        {
            EnemyInfo? goalEnemy = follower?.Memory?.GoalEnemy;
            if (goalEnemy == null)
            {
                return false;
            }

            if (goalEnemy.IsVisible && goalEnemy.CanShoot)
            {
                return true;
            }

            if (follower.DogFight?.DogFightState > BotDogFightStatus.none)
            {
                return true;
            }

            if (goalEnemy.Distance <= CombatDistanceConfiguration.Instance.GetCloseQuarterDistance() &&
                follower.WeaponManager?.Selector?.LastEquipmentSlot == EquipmentSlot.SecondPrimaryWeapon)
            {
                return true;
            }

            string? reason = follower.Brain?.Agent?.LastResult().Reason;
            return reason != null && Enemy.Distance(goalEnemy) <= Enemy.EnemyDistance.VeryClose &&
                   (reason.StartsWith("sniper.closeSearch", StringComparison.Ordinal) ||
                    reason.StartsWith("sniper.closeAuto", StringComparison.Ordinal) ||
                    reason.StartsWith("sniper.startClose", StringComparison.Ordinal));
        }

        private bool TryEnsureSuppressEnemy(BotOwner follower, Player? requestedEnemy, bool allowEnemyRetarget)
        {
            EnemyInfo? goalEnemy = follower?.Memory?.GoalEnemy;
            if (requestedEnemy == null)
            {
                return goalEnemy?.Person?.HealthController?.IsAlive == true;
            }

            if (requestedEnemy.HealthController?.IsAlive != true ||
                requestedEnemy.ProfileId == follower?.ProfileId ||
                requestedEnemy.ProfileId == realPlayer?.ProfileId)
            {
                return false;
            }

            if (goalEnemy?.Person?.HealthController?.IsAlive == true &&
                string.Equals(goalEnemy.ProfileId, requestedEnemy.ProfileId, StringComparison.Ordinal))
            {
                return true;
            }

            if (!allowEnemyRetarget)
            {
                return false;
            }

            RegisterContactEnemyForFollower(
                follower,
                requestedEnemy,
                prioritizeAsGoal: true,
                allowGoalPromotion: true,
                playerVisualContact: true);
            goalEnemy = follower.Memory?.GoalEnemy;
            return goalEnemy?.Person?.HealthController?.IsAlive == true &&
                   string.Equals(goalEnemy.ProfileId, requestedEnemy.ProfileId, StringComparison.Ordinal);
        }

        private static bool TryGetGoToCommandTarget(IPlayer requester, out Vector3 commandTarget)
        {
            float maxGoToDistance = pitFireTeam.goToDistance?.Value ?? DefaultGoToDistance;
            return TryGetGoToCommandTarget(requester, maxGoToDistance, out commandTarget);
        }

        [System.Diagnostics.Conditional("DEBUG")]
        private static void RecordCommandSourceDiagnostic(
            BotOwner follower,
            FollowerCommandType command,
            string source,
            string reason,
            IPlayer requester,
            Vector3? commandTarget,
            bool combatCommand)
        {
#if DEBUG
            if (follower == null || !BattleRecorder.IsRecordingFor(follower))
            {
                return;
            }

            BattleRecorder.RecordCommandDiagnostic(
                follower,
                command,
                "commandSource",
                reason,
                () => CreateCommandSourceDiagnostic(follower, source, requester, commandTarget, combatCommand));
#endif
        }

        private static object CreateCommandSourceDiagnostic(
            BotOwner follower,
            string source,
            IPlayer requester,
            Vector3? commandTarget,
            bool combatCommand)
        {
            Vector3 requesterPosition = requester?.Position ?? Vector3.zero;
            Vector3 requesterLook = requester?.LookDirection ?? Vector3.zero;
            Ray interactionRay = requester is Player player
                ? player.InteractionRay
                : new Ray(requesterPosition + Vector3.up * 1.5f, requesterLook.sqrMagnitude > 0.001f ? requesterLook.normalized : Vector3.forward);
            EnemyInfo? goalEnemy = follower?.Memory?.GoalEnemy;
            return new
            {
                source,
                combatCommand,
                requester = new
                {
                    position = CreateCommandDiagnosticVector(requesterPosition),
                    lookDirection = CreateCommandDiagnosticVector(requesterLook),
                    interactionRayOrigin = CreateCommandDiagnosticVector(interactionRay.origin),
                    interactionRayDirection = CreateCommandDiagnosticVector(interactionRay.direction)
                },
                follower = new
                {
                    position = CreateCommandDiagnosticVector(follower?.Position ?? Vector3.zero),
                    distanceToRequester = follower != null ? SanitizeDiagnosticFloat(Vector3.Distance(follower.Position, requesterPosition)) : null,
                    haveEnemy = follower?.Memory?.HaveEnemy == true,
                    goalEnemyPresent = goalEnemy != null,
                    goalEnemyVisible = goalEnemy?.IsVisible == true,
                    goalEnemyCanShoot = goalEnemy?.CanShoot == true,
                    canAcceptThereCommand = CanAcceptThereCommand(follower)
                },
                commandTarget = commandTarget.HasValue ? CreateCommandDiagnosticVector(commandTarget.Value) : null
            };
        }

        private static object CreateCommandDiagnosticVector(Vector3 value)
        {
            return new
            {
                x = SanitizeDiagnosticFloat(value.x),
                y = SanitizeDiagnosticFloat(value.y),
                z = SanitizeDiagnosticFloat(value.z)
            };
        }

        private static float? SanitizeDiagnosticFloat(float value)
        {
            if (float.IsNaN(value) || float.IsInfinity(value))
            {
                return null;
            }

            return value;
        }

        private static bool TryGetGoToCommandTarget(IPlayer requester, float maxDistance, out Vector3 commandTarget)
        {
            commandTarget = Vector3.zero;
            if (requester == null)
            {
                return false;
            }

            Vector3 requesterPos = requester.Position;
            Vector3 lookDir = requester.LookDirection.sqrMagnitude > 0.001f
                ? requester.LookDirection.normalized
                : requester.Transform.forward;
            Ray interactionRay = requester is Player player ? player.InteractionRay : new Ray(requesterPos + Vector3.up * 1.5f, lookDir);
            Vector3 rayDirection = interactionRay.direction.sqrMagnitude > 0.001f
                ? interactionRay.direction.normalized
                : lookDir;
            Vector3 planarDirection = Vector3.ProjectOnPlane(rayDirection, Vector3.up);
            if (planarDirection.sqrMagnitude <= 0.001f)
            {
                planarDirection = Vector3.ProjectOnPlane(requester.Transform.forward, Vector3.up);
            }
            if (planarDirection.sqrMagnitude <= 0.001f)
            {
                planarDirection = Vector3.forward;
            }
            planarDirection.Normalize();

            maxDistance = Mathf.Max(1f, maxDistance);
            Vector3 rawTarget = requesterPos + planarDirection * maxDistance;
            bool hasSurfaceHit = TryGetCommandSurfaceHit(interactionRay, rayDirection, maxDistance, out RaycastHit lookHit);
            if (hasSurfaceHit)
            {
                rawTarget = lookHit.point;
            }

            float preferredY = hasSurfaceHit ? rawTarget.y : requesterPos.y;
            if (!TrySampleCommandNavPoint(rawTarget, preferredY, out commandTarget))
            {
                return false;
            }

            return true;
        }

        private static bool TryGetCommandSurfaceHit(Ray interactionRay, Vector3 rayDirection, float maxDistance, out RaycastHit lookHit)
        {
            if (Physics.Raycast(interactionRay.origin, rayDirection, out lookHit, maxDistance, LayersMaskController.HighPolyWithTerrainMask))
            {
                return true;
            }

            return Physics.SphereCast(interactionRay.origin, 0.22f, rayDirection, out lookHit, maxDistance, LayersMaskController.HighPolyWithTerrainMask);
        }

        private static bool TrySampleCommandNavPoint(Vector3 rawTarget, float preferredY, out Vector3 commandTarget)
        {
            float[] sampleRadii = { 1.5f, 3f, 5f };
            const float sameLevelTolerance = 1.9f;

            foreach (float radius in sampleRadii)
            {
                if (!NavMesh.SamplePosition(rawTarget, out NavMeshHit navHit, radius, NavMesh.AllAreas))
                {
                    continue;
                }

                if (Mathf.Abs(navHit.position.y - preferredY) > sameLevelTolerance)
                {
                    continue;
                }

                commandTarget = navHit.position;
                return true;
            }

            commandTarget = Vector3.zero;
            return false;
        }

        private static bool CanAcceptThereCommand(BotOwner follower)
        {
            if (follower == null) return false;
            if (!follower.Memory.HaveEnemy || follower.Memory.GoalEnemy == null) return true;

            EnemyInfo enemy = follower.Memory.GoalEnemy;
            if (enemy.IsVisible) return false;

            float lastSeenAgo = Time.time - enemy.PersonalLastSeenTime;
            if (lastSeenAgo <= 3f) return false;

            BotLogicDecision action = follower.Brain?.Agent?.LastResult().Action ?? BotLogicDecision.holdPosition;
            return action != BotLogicDecision.goToEnemy &&
                   action != BotLogicDecision.runToEnemy &&
                   action != BotLogicDecision.runToEnemyZigZag &&
                   action != BotLogicDecision.attackMoving &&
                   action != BotLogicDecision.attackMovingWithSuppress &&
                   action != (BotLogicDecision)CustomBotDecisions.attackRetreat &&
                   action != BotLogicDecision.attackMovingFlank;
        }

        private static bool HasActiveCombatEnemy(BotOwner follower)
        {
            EnemyInfo? goalEnemy = follower?.Memory?.GoalEnemy;
            return goalEnemy?.Person?.HealthController?.IsAlive == true;
        }

        private static bool IsPickedUpFollower(BotFollowerPlayer? followerData)
        {
            return followerData != null && !followerData.IsSquadMate;
        }

        private static bool RollPickupFollowerHoldAcceptance(
            BotOwner follower,
            BotFollowerPlayer followerData,
            IPlayer requester,
            string source)
        {
            int followerLevel = GetFollowerLevel(follower);
            int playerLevel = GetPlayerLevel(requester ?? followerData?.GetBoss()?.realPlayer);
            int levelDelta = followerLevel - playerLevel;
            float independence = followerData.PickupIndependence01;
            float chance = PickupFollowerPersonality.CalculateHoldAcceptanceChance(
                followerLevel,
                playerLevel,
                independence);

            return RollPickupFollowerOrder(follower, "Hold", chance, source, levelDelta, independence, 0f, 0f);
        }

        private static bool RollPickupFollowerPushAcceptance(
            BotOwner follower,
            BotFollowerPlayer followerData,
            IPlayer requester,
            EnemyInfo? goalEnemy,
            string source = "GoForward")
        {
            int followerLevel = GetFollowerLevel(follower);
            int playerLevel = GetPlayerLevel(requester ?? followerData?.GetBoss()?.realPlayer);
            int levelDelta = followerLevel - playerLevel;
            float independence = followerData.PickupIndependence01;
            float followerPower = GetEquipmentPower(follower);
            float enemyPower = GetEnemyEquipmentPower(goalEnemy);
            float chance = PickupFollowerPersonality.CalculatePushAcceptanceChance(
                followerLevel,
                playerLevel,
                independence,
                followerPower,
                enemyPower);

            return RollPickupFollowerOrder(follower, "Push", chance, source, levelDelta, independence, followerPower, enemyPower);
        }

        private static bool TryAcceptCombatAdvanceOrder(
            BotOwner follower, BotFollowerPlayer followerData, IPlayer requester, EnemyInfo? enemy, bool pointedMove,
            int orderSequence = 0, bool consultLeadership = true)
        {
            if (follower == null || followerData == null) return false;
            CompanionCommandPolicy policy = GameplayModeAddons.GetCompanionCommandPolicy(
                follower.Profile?.Info?.Settings?.Role.ToString() ?? string.Empty);
            if (pointedMove && policy?.AlwaysAcceptCombatPoint == true) return true;

            // A directed position is not an enemy assault: snipers may accept a point move,
            // while Go Forward must never create an unconsumable sniper PushEnemy order.
            if (!pointedMove && (policy != null ? !policy.AllowsPush :
                FollowerCombatTactics.IsMarksman(followerData.CombatTactic))) return false;

            if (!pointedMove && policy?.AllowsPush == true)
            {
                if (enemy?.Person?.HealthController?.IsAlive != true || !FollowerEnemyTracking.IsEligible(enemy))
                    return false;
                if (consultLeadership)
                {
                    bool? verdict = GameplayModeAddons.EvaluateAdvanceOrder(new CompanionAdvanceOrderContext(
                        follower, requester, enemy, orderSequence, (actor, target) => TryAcceptCombatAdvanceOrder(
                            actor, BossPlayers.Instance?.GetFollower(actor), requester, target, false, orderSequence, false)));
                    if (verdict.HasValue)
                    {
                        BattleRecorder.RecordCommandDiagnostic(follower, FollowerCommandType.PushEnemy, "acceptance",
                            verdict.Value ? "companionLeadership.accept" : "companionLeadership.refuse",
                            () => new { orderSequence, enemy = enemy.ProfileId });
                        return verdict.Value;
                    }
                }
                float ownPower = GetEquipmentPower(follower);
                float enemyPower = GetEnemyEquipmentPower(enemy);
                WildSpawnType enemyRole = enemy.Person.Profile?.Info?.Settings?.Role ?? WildSpawnType.assault;
                string enemyRoleName = enemy.Person.Profile?.Info?.Settings?.Role.ToString() ?? string.Empty;
                float roleConfidence = policy.RelativeCombatPower(enemyRoleName);
                float effectiveOwnPower = ownPower * roleConfidence;
                float roleThreat = FollowerCombatRiflemanEngagement.GetCombatRoleThreatMultiplier(
                    enemyRole);
                int knownEnemies = CountKnownAdvanceEnemies(follower, enemy);
                float threat = FollowerPushRiskPolicy.Threat(
                    FollowerPushRiskPolicy.EquipmentRatio(effectiveOwnPower, enemyPower), roleThreat, knownEnemies, 0);
                float chance = policy.PushAcceptanceChance(effectiveOwnPower, enemyPower, threat);
                float roll = UnityEngine.Random.value;
                bool accepted = chance >= 1f || roll < chance;
                BattleRecorder.RecordCommandDiagnostic(follower, FollowerCommandType.PushEnemy,
                    "acceptance", accepted ? "companionConfidence.accept" : "companionConfidence.refuse",
                    () => new { ownPower, enemyPower, enemyRole = enemyRoleName, roleConfidence, effectiveOwnPower,
                        roleThreat, knownEnemies, threat, chance, roll });
                return accepted;
            }

            return !IsPickedUpFollower(followerData) || RollPickupFollowerPushAcceptance(
                follower, followerData, requester, enemy, pointedMove ? "ThereGesture" : "GoForward");
        }

        internal static int CountKnownAdvanceEnemies(BotOwner follower, EnemyInfo target)
        {
            if (follower.EnemiesController?.EnemyInfos == null ||
                !FollowerEnemyTracking.TryGetKnownPosition(target, out Vector3 anchor, out _)) return 1;
            HashSet<string> profiles = new HashSet<string>(StringComparer.Ordinal);
            profiles.Add(target.ProfileId);
            foreach (EnemyInfo known in follower.EnemiesController.EnemyInfos.Values)
            {
                if (known?.Person?.HealthController?.IsAlive != true || !FollowerEnemyTracking.IsEligible(known) ||
                    !FollowerEnemyTracking.TryGetKnownPosition(known, out Vector3 position, out _) ||
                    (position - anchor).sqrMagnitude > FollowerPushRiskPolicy.ClusterRadius * FollowerPushRiskPolicy.ClusterRadius)
                    continue;
                profiles.Add(known.ProfileId);
            }
            return Math.Max(1, profiles.Count);
        }

        private static bool RollPickupFollowerOrder(
            BotOwner follower,
            string order,
            float chance,
            string source,
            int levelDelta,
            float independence,
            float followerPower,
            float enemyPower)
        {
            float roll = UnityEngine.Random.value;
            bool accepted = roll <= chance;
            Modules.Logger.LogInfo(
                $"[PickupPersonality] follower={follower?.Profile?.Nickname ?? follower?.ProfileId ?? "unknown"} " +
                $"order={order} accepted={accepted} chance={chance:0.00} roll={roll:0.00} " +
                $"source={source} levelDelta={levelDelta} independence={independence:0.00} " +
                $"gear={followerPower:0.0} enemyGear={enemyPower:0.0}");
            return accepted;
        }

        private static int GetFollowerLevel(BotOwner follower)
        {
            return Mathf.Max(1, follower?.Profile?.Info?.Level ?? 1);
        }

        private static int GetPlayerLevel(IPlayer player)
        {
            return Mathf.Max(1, player?.Profile?.Info?.Level ?? 1);
        }

        private static float GetEquipmentPower(BotOwner bot)
        {
            return Mathf.Max(0f, bot?.AIData?.PowerOfEquipment ?? bot?.GetPlayer?.AIData?.PowerOfEquipment ?? 0f);
        }

        private static float GetEnemyEquipmentPower(EnemyInfo? goalEnemy)
        {
            IPlayer enemy = goalEnemy?.Person;
            return Mathf.Max(0f, enemy?.AIData?.PowerOfEquipment ?? enemy?.AIData?.BotOwner?.AIData?.PowerOfEquipment ?? 0f);
        }

        private BotOwner FindLookedAtFollower(Player requester, float distance)
        {
            return FindLookedAtFollower(requester, distance, 0.4f, 10f);
        }

        private BotOwner FindLookedAtFollower(Player requester, float distance, float sphereRadius, float maxAngleDegrees)
        {
            if (requester == null) return null;

            // IL2CPP copies managed arrays on input. Read the native buffer Unity fills.
            var hits = new Il2CppInterop.Runtime.InteropTypes.Arrays.Il2CppStructArray<RaycastHit>(10);
            Ray ray = requester.InteractionRay;
            int hitCount = Physics.SphereCastNonAlloc(ray, sphereRadius, hits, distance, LayersMaskController.PlayerMask);
            if (hitCount <= 0) return null;

            for (int i = 0; i < hitCount; i++)
            {
                var hit = hits[i];
                if (hit.collider?.gameObject == null) continue;
                BotOwner bot = hit.collider.gameObject.GetComponentInParent<BotOwner>();
                if (bot == null) continue;
                if (!BossPlayers.IsFollower(bot, this)) continue;
                if (!CompanionTeamCommands.AllowsCurrentInput(bot)) continue;

                if (IsLookAlignedWithFollower(requester, bot, maxAngleDegrees) &&
                    CanBossSeeFollowerGestureTarget(bot, requester))
                {
                    return bot;
                }
            }

            return null;
        }

        private static bool IsLookAlignedWithFollower(Player requester, BotOwner follower, float maxAngleDegrees)
        {
            if (requester == null || follower == null)
            {
                return false;
            }

            Ray ray = requester.InteractionRay;
            Vector3 target = follower.Position + Vector3.up * 1.1f;
            if (follower.GetPlayer?.MainParts != null &&
                follower.GetPlayer.MainParts.TryGetValue(BodyPartType.body, out var bodyPart))
            {
                target = bodyPart.Position;
            }

            Vector3 toFollower = target - ray.origin;
            if (toFollower.sqrMagnitude < 0.01f)
            {
                return false;
            }

            return Vector3.Angle(ray.direction, toFollower.normalized) <= maxAngleDegrees;
        }

        private static bool CanBossSeeFollowerGestureTarget(BotOwner follower, Player requester)
        {
            if (follower == null || requester == null) return false;
            if (follower.GetPlayer?.MainParts == null) return false;
            if (requester.PlayerBones?.WeaponRoot == null) return false;

            bool hasHead = follower.GetPlayer.MainParts.TryGetValue(BodyPartType.head, out var headPart);
            bool hasBody = follower.GetPlayer.MainParts.TryGetValue(BodyPartType.body, out var bodyPart);
            if (!hasHead && !hasBody) return false;

            Vector3 bossFirePos = requester.PlayerBones.WeaponRoot.position;

            bool seesHead = hasHead && Utils.Utils.CanShootToTarget(
                new ShootToPoint(headPart.Position, 1),
                bossFirePos,
                LayersMaskController.HighPolyWithTerrainMask,
                false
            );
            if (seesHead) return true;

            bool seesBody = hasBody && Utils.Utils.CanShootToTarget(
                new ShootToPoint(bodyPart.Position, 1),
                bossFirePos,
                LayersMaskController.HighPolyWithTerrainMask,
                false
            );
            return seesBody;
        }

        public List<BotOwner> GetEnemies()
        {
            return bossEnemies;
        }

        public void PrioritizeEnemy(BotOwner follower, BotOwner enemy)
        {

            // make the closest enemy of boss, the enemy
            if (enemy != null)
            {

                EnemyInfo info = null;

                foreach (var item in follower.EnemiesController.EnemyInfos)
                {
                    if (item.Key.ProfileId == enemy.ProfileId)
                    {
                        info = item.Value;
                        break;
                    }
                }

                if (info != null)
                {
                    info.PriorityIndex = 0;
                    Enemy.RepairPersonalMemory(info, enemy.Position, Enemy.HasDirectPersonalContact(info));
                    if (!follower.Memory.HaveEnemy)
                    {
                        using (FollowerGoalEnemyTracker.Begin("AIBossPlayer.PrioritizeEnemy", "existingTrackedEnemy"))
                        {
                            follower.Memory.GoalEnemy = info;
                        }
                    }
                }
                else
                {
                    BotGroupEnemyInfo botSettingsClass = new BotGroupEnemyInfo(Singleton<GameWorld>.Instance.GetAlivePlayerByProfileID(enemy.ProfileId), bossGroup);
                    botSettingsClass.EnemyLastPosition = enemy.Position;
                    follower.Memory.AddEnemyInfo(enemy, botSettingsClass, false);

                    if (!follower.Memory.HaveEnemy)
                    {
                        foreach (var item in follower.EnemiesController.EnemyInfos)
                        {
                            if (item.Key.ProfileId == enemy.ProfileId)
                            {
                                info = item.Value;
                                break;
                            }
                        }
                        if (info != null)
                        {
                            Enemy.RepairPersonalMemory(info, enemy.Position, Enemy.HasDirectPersonalContact(info));
                            using (FollowerGoalEnemyTracker.Begin("AIBossPlayer.PrioritizeEnemy", "createdTrackedEnemy"))
                            {
                                follower.Memory.GoalEnemy = info;
                            }
                        }
                    }
                }


            }
        }

        public BotOwner ClosestEnemy()
        {
            BotOwner enemy = null;

            if (bossEnemies.Count > 0)
            {
                float dist = Mathf.Infinity;

                for (int i = bossEnemies.Count - 1; i >= 0; i--)
                {
                    BotOwner item = bossEnemies[i];
                    if (!IsValidNeedHelpEnemy(item))
                    {
                        bossEnemies.RemoveAt(i);
                        continue;
                    }

                    float range = (this.Position - item.Position).sqrMagnitude;
                    if (range < dist)
                    {
                        enemy = item;
                        dist = range;
                    }
                }
            }

            return enemy;
        }

        public void DisposeBoss()
        {
            RestoreKnightLoyalty?.Invoke();
            RestoreKnightLoyalty = null;
            UnsubscribeBossGroupStaticUpdate();
            _stableEnemyReportByFollower.Clear();
            realPlayer.HealthController.DiedEvent -= OnDead;

            Singleton<GlobalEventDispatcher>.Instance.OnPhraseSay -= PhraseSaid;
            Singleton<GlobalEventDispatcher>.Instance.OnGestusShow -= GestusShown;

            //_botsController.Bots.OnBotAdd -= OnBotAdd;

            if (bossGroup != null)
            {
                bossGroup.RemoveInfo(Player());
            }

            foreach (BotOwner follower in Followers.ToList())
            {
                UnhookFollowerDeath(follower);
            }
            _pendingFriendlyDown.Clear();
            _activeFollowerCombatProfiles.Clear();
            _postCombatEpisodeParticipants.Clear();
            _postCombatClearEpisodeArmed = false;
            CombatEvents.Clear();
            StopFriendlyDownTimerIfIdle();
            aBossLogic.Dispose();

            Modules.Logger.LogInfo("Player Boss Disposed");
        }

        private void SubscribeBossGroupStaticUpdate()
        {
            if (_bossGroupStaticUpdateSubscribed || _group == null || StaticManager.Instance == null)
            {
                return;
            }

            StaticManager.Instance.StaticUpdate += OnBossGroupStaticUpdate;
            _bossGroupStaticUpdateSubscribed = true;
        }

        private void UnsubscribeBossGroupStaticUpdate()
        {
            if (!_bossGroupStaticUpdateSubscribed || StaticManager.Instance == null)
            {
                return;
            }

            StaticManager.Instance.StaticUpdate -= OnBossGroupStaticUpdate;
            _bossGroupStaticUpdateSubscribed = false;
        }

        private void OnBossGroupStaticUpdate()
        {
            if (realPlayer == null || !realPlayer.HealthController.IsAlive)
            {
                return;
            }

            if (Time.time < _nextBossGroupStaticUpdateAt)
            {
                return;
            }

            _nextBossGroupStaticUpdateAt = Time.time + 0.5f;
            UpdateCombatPercentageOverrides();
            bool preserveDirectPlayerEngagement =
                Time.time <= _playerEngagementUntil &&
                (string.Equals(_playerEngagementSource, "bossShot", StringComparison.Ordinal) ||
                 string.Equals(_playerEngagementSource, "bossHit", StringComparison.Ordinal));
            if (!preserveDirectPlayerEngagement &&
                TryGetEnemyAimingAtPlayer(out Player playerAttacker))
            {
                MarkPlayerEngagement(playerAttacker, "enemyAimingAtBoss");
            }
            else if (Time.time > _playerEngagementUntil)
            {
                ClearPlayerEngagement();
            }

            ReportEnemyToIdleFollowers();
            if (pitFireTeam.IsSainFollowerCombatAvailable || SainAddonBridge.HasSquadProvider)
            {
                SainAddonBridge.RaiseBossGroupStaticUpdate(this);
            }
        }

        private EnemyInfo? _sharedTrackingReport;

        private void ReportEnemyToIdleFollowers()
        {
            if (bossGroup == null || Followers == null || Followers.Count < 2)
            {
                _stableEnemyReportByFollower.Clear();
                return;
            }

            HashSet<string> activeFollowerIds = new HashSet<string>(StringComparer.Ordinal);
            BotOwner bestReporter = null;
            Player enemyPlayer = null;
            EEnemyPartVisibleType visibleType = EEnemyPartVisibleType.Sence;
            bool foundVisibleReporter = false;

            for (int i = 0; i < Followers.Count; i++)
            {
                var follower = Followers[i] as BotOwner;
                if (!IsFollowerEligibleForGroupEnemySync(follower))
                {
                    continue;
                }

                activeFollowerIds.Add(follower.ProfileId);

                if (!TryGetStableEnemyReporter(follower, out Player candidateEnemy, out EEnemyPartVisibleType candidateVisibleType))
                {
                    continue;
                }

                if (bestReporter == null || (!foundVisibleReporter && candidateVisibleType == EEnemyPartVisibleType.Visible))
                {
                    bestReporter = follower;
                    enemyPlayer = candidateEnemy;
                    visibleType = candidateVisibleType;
                    foundVisibleReporter = candidateVisibleType == EEnemyPartVisibleType.Visible;
                }
            }

            foreach (string followerId in _stableEnemyReportByFollower.Keys.ToList())
            {
                if (!activeFollowerIds.Contains(followerId))
                {
                    _stableEnemyReportByFollower.Remove(followerId);
                }
            }

            if (bestReporter == null || enemyPlayer == null)
            {
                return;
            }

            for (int i = 0; i < Followers.Count; i++)
            {
                var follower = Followers[i] as BotOwner;
                if (!ShouldSyncFollowerWithReportedEnemy(follower, bestReporter, enemyPlayer))
                {
                    continue;
                }

                // Only refill idle followers with no current goal. Do not replace or refresh an
                // existing GoalEnemy here; the follower's own combat state owns that.
                _sharedTrackingReport = bestReporter.Memory.GoalEnemy;
                try
                {
                    RegisterContactEnemyForFollower(
                        follower,
                        enemyPlayer,
                        prioritizeAsGoal: false,
                        allowGoalPromotion: true,
                        playerVisualContact: false);
                }
                finally { _sharedTrackingReport = null; }
            }
        }

        private static bool ShouldSyncFollowerWithReportedEnemy(BotOwner follower, BotOwner reporter, Player enemyPlayer)
        {
            if (!IsFollowerEligibleForGroupEnemySync(follower) ||
                FollowerEnemyEnforceSuppression.IsSuppressed(follower) ||
                follower == reporter ||
                enemyPlayer == null ||
                string.IsNullOrEmpty(enemyPlayer.ProfileId))
            {
                return false;
            }

            return follower.Memory?.GoalEnemy == null;
        }

        private bool TryGetStableEnemyReporter(BotOwner follower, out Player enemyPlayer, out EEnemyPartVisibleType visibleType)
        {
            enemyPlayer = null;
            visibleType = EEnemyPartVisibleType.Sence;

            if (!IsFollowerEligibleForGroupEnemySync(follower) ||
                FollowerEnemyEnforceSuppression.IsSuppressed(follower))
            {
                ClearStableEnemyReporter(follower);
                return false;
            }

            EnemyInfo goalEnemy = follower.Memory?.GoalEnemy;
            if (goalEnemy == null || !follower.Memory.HaveEnemy || follower.Memory.IsPeace)
            {
                ClearStableEnemyReporter(follower);
                return false;
            }

            // External SAIN owns its enemy controller. On the core/vanilla path, do not let a
            // retained setup/group-memory goal become proof of contact for another follower.
            if (!pitFireTeam.IsSAINInstalled &&
                Enemy.IsMemoryOnlyAcquisitionWithoutPersonalContact(goalEnemy))
            {
                ClearStableEnemyReporter(follower);
                return false;
            }

            enemyPlayer = goalEnemy.Person as Player;
            if ((enemyPlayer == null || enemyPlayer.HealthController?.IsAlive != true) && !string.IsNullOrEmpty(goalEnemy.ProfileId))
            {
                enemyPlayer = Singleton<GameWorld>.Instance?.GetAlivePlayerByProfileID(goalEnemy.ProfileId);
            }

            if (enemyPlayer == null || enemyPlayer.HealthController?.IsAlive != true)
            {
                ClearStableEnemyReporter(follower);
                return false;
            }

            if (BossPlayers.IsPlayerBoss(enemyPlayer.ProfileId) ||
                (enemyPlayer.IsAI && enemyPlayer.AIData?.BotOwner != null && BossPlayers.IsFollower(enemyPlayer.AIData.BotOwner)))
            {
                ClearStableEnemyReporter(follower);
                return false;
            }

            if (!_stableEnemyReportByFollower.TryGetValue(follower.ProfileId, out StableEnemyReportState state) ||
                state == null ||
                !string.Equals(state.EnemyProfileId, enemyPlayer.ProfileId, StringComparison.Ordinal))
            {
                _stableEnemyReportByFollower[follower.ProfileId] = new StableEnemyReportState
                {
                    EnemyProfileId = enemyPlayer.ProfileId,
                    Since = Time.time
                };
                return false;
            }

            if (Time.time - state.Since < StableEnemyReportSeconds)
            {
                return false;
            }

            visibleType = goalEnemy.IsVisible ? EEnemyPartVisibleType.Visible : EEnemyPartVisibleType.Sence;
            return true;
        }

        private void ClearStableEnemyReporter(BotOwner follower)
        {
            if (follower == null || string.IsNullOrEmpty(follower.ProfileId))
            {
                return;
            }

            _stableEnemyReportByFollower.Remove(follower.ProfileId);
        }

        private static bool IsFollowerEligibleForGroupEnemySync(BotOwner follower)
        {
            return follower != null &&
                   !follower.IsDead &&
                   follower.BotState == EBotState.Active &&
                   follower.Memory != null &&
                   follower.GetPlayer?.HealthController?.IsAlive == true;
        }

        public void AddFollower(BotOwner bot)
        {
            Followers.Add(bot);
            HookFollowerDeath(bot);
            bot.BotFollower.SetToFollow(this, Followers.Count - 1, false);
            // dispose of the original patrol mode
            bot.BotFollower.PatrolDataFollower.InitPlayer(realPlayer);
            bot.PatrollingData.Pause();
            bot.PatrollingData.Disable();
        }

        internal void ReleaseFailedFollower(BotOwner bot)
        {
            UnhookFollowerDeath(bot);
            Followers.Remove(bot);
            NotifyFollowerCombatLayerReleased(bot, "spawnAborted");
        }

        private sealed class FallenFollowerInfo
        {
            public string DeadFollowerProfileId;
            public Vector3 Position;
            public float ExpiresAt;
            public bool Announced;
        }

        private sealed class StableEnemyReportState
        {
            public string EnemyProfileId = string.Empty;
            public float Since;
        }
    }
    public class AIBossPlayerLogic : BossBoar
    {
        private Player _player;
        private pitAIBossPlayer _aiplayer;
        public AIBossPlayerLogic(IntPtr pointer) : base(pointer) { }

        public AIBossPlayerLogic(Player player, pitAIBossPlayer aiplayer)
            : base(ClassInjector.DerivedConstructorPointer<AIBossPlayerLogic>())
        {
            ClassInjector.DerivedConstructorBody(this);
            ClassInjector.InvokeBaseConstructor<BossBoar>(this, null, null);
            player.BeingHitAction += OnHit;
            _player = player;
            _aiplayer = aiplayer;
        }

        public void OnHit(EFT.Ballistics.DamageInfo arg1, EBodyPart arg2, float arg3)
        {
            if (
                arg1.Player != null && arg1.Player.IsAI &&
                arg1.Player.AIData != null &&
                arg1.Player.AIData.BotOwner != null &&
                _aiplayer != null &&
                !BossPlayers.IsFollower(arg1.Player.AIData.BotOwner, _aiplayer)
            )
            {
                _lastTimeHit = Time.time;
                BotOwner enemyBot = arg1.Player.AIData.BotOwner;
                if (arg1.Damage > 0f)
                    FollowerGroupHostility.OnBossDamage(_aiplayer, enemyBot.GetPlayer);
                _aiplayer.MarkPlayerEngagement(enemyBot.GetPlayer as Player, "bossHit");

                foreach (BotOwner follower in _aiplayer.Followers)
                {
                    FollowerAwareness.RegisterBossRangedThreatWatch(follower, enemyBot);
                }
            }
        }

        private float manualHelpUntil;
        public bool HasManualHelpRequest => Time.time < manualHelpUntil;

        public void MarkManualUnderAttack(BotOwner enemyBot)
        {
            if (enemyBot == null ||
                enemyBot.IsDead ||
                enemyBot.BotState != EBotState.Active ||
                _aiplayer == null)
            {
                return;
            }

            _lastTimeHit = Time.time;
            manualHelpUntil = Time.time + 8f;
            try
            {
                if (_aiplayer.bossGroup == null)
                {
                    _aiplayer.AddEnemy(enemyBot);
                    return;
                }

                _aiplayer.AddEnemy(enemyBot);
                BotOwner followerBotOwner = _aiplayer.FollowerBots.FirstOrDefault();
                _aiplayer.bossGroup.AddEnemy(enemyBot, GroupEnemyReason.SquadShare);
                if (followerBotOwner != null)
                {
                    _aiplayer.bossGroup.ReportAboutEnemy(enemyBot, EEnemyPartVisibleType.Sence, followerBotOwner);
                }
            }
            catch (Exception e)
            {
                Modules.Logger.LogError("Failed to mark manual boss under attack");
                Modules.Logger.LogError(e);
            }
        }


        public override void Activate()
        {
            if (_aiplayer.Followers.Count > 0)
            {
                foreach (var item in _aiplayer.FollowerBots)
                {
                    if (item.IsRole(WildSpawnType.bossKnight) && item.Boss?.BossLogic != null && !item.Boss.IamBoss)
                    {
                        item.Boss.BossLogic.Activate();
                        break;
                    }
                }
            }
        }

        public override void BossLogicUpdate()
        {
            if (_aiplayer.Followers.Count > 0)
            {
                foreach (var item in _aiplayer.FollowerBots)
                {
                    if (item.IsRole(WildSpawnType.bossKnight) && item.Boss?.BossLogic != null && !item.Boss.IamBoss)
                    {
                        item.Boss.BossLogic.BossLogicUpdate();
                        break;
                    }
                }
            }
        }

        public override void Dispose()
        {
            _player.BeingHitAction -= OnHit;
        }


    }
}
