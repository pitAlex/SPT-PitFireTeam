using System;
using System.Collections.Generic;
using System.Linq;
using Comfort.Common;
using EFT;
using EFT.Interactive;
using pitTeam.Patches;

namespace pitTeam.Modules
{
    // Raid-local encounters in both modes. Never changes shared bot settings or factions.
    internal static class AllegiancePmcFriendship
    {
        private const string GreetingSubscriber = "AllegianceFriendlyGreeting";
        private const float CombatQuietSeconds = 20f;
        private const float AcceptancePerExtraRoll = 0.10f;
        private static bool watching;
        private sealed class Decision
        {
            internal BotOwner Bot;
            internal BotsGroup Group;
            internal bool Friendly;
            internal bool RecruitmentRevoked;
            internal bool NativeAccepted;
            internal float SelectionChance;
            internal int FriendshipRolls;
            internal bool? RecruitmentAccepted;
            internal float? RecruitmentChance;
            internal bool WatchMembership;
            internal bool WatchEncounters;
            internal bool SawGroup;
            internal bool AwaitingSolo;
            internal bool Fought;
            internal float NextCheck;
            internal float QuietUntil;
            internal readonly AllegianceFriendlyGreeting Greeting = new AllegianceFriendlyGreeting();
            internal readonly AllegianceCombatGreeting CombatGreeting = new AllegianceCombatGreeting();
            internal readonly FriendlyEncounterInteraction Interaction = new FriendlyEncounterInteraction();
        }

        private static readonly Dictionary<string, Decision> Decisions = new Dictionary<string, Decision>(StringComparer.Ordinal);
        private static Player Human => Singleton<GameWorld>.Instance?.MainPlayer;
        internal static Player EncounterPlayer => Human;
        private static string LogPrefix => GameplayModeRuntime.IsAllegiance ? "[Allegiance]" : "[GunsForHire]";
        internal static bool IsEnabled => GameplayModeRuntime.IsAllegiance ||
            (!Utils.Utils.FlagGet("pitFireTeam") && !Utils.Utils.FlagGet("isBadGuy"));

        internal static int GetSettingPercent() => Math.Max(5, Math.Min(80, pitFireTeam.friendlyEncounterChance?.Value ?? 30));
        internal static float GetSameSideChance() => GetSettingPercent() / 100f;
        internal static float GetOppositeSideChance(float sameSideChance) => sameSideChance <= 0.10f
            ? sameSideChance : sameSideChance < 0.30f
                ? 0.10f + (sameSideChance - 0.10f) * 0.25f : sameSideChance * 0.5f;

        private static float GetSelectionChance(EPlayerSide botSide, EPlayerSide playerSide)
        {
            float sameSideChance = GetSameSideChance();
            float oppositeSideChance = GetOppositeSideChance(sameSideChance);
            float chance = botSide == EPlayerSide.Savage
                ? ScavFenceKarma.EncounterChance(oppositeSideChance, Human?.Profile?.FenceInfo?.Standing ?? 0d)
                : botSide == playerSide ? sameSideChance : oppositeSideChance;
            int reduction = GameplayModeRuntime.IsAllegiance ? FriendlyEncounterPenaltyRuntime.GetReductionPercent() : 0;
            // Presence is a single squad modifier, never one entry per Rogue or a saved kill.
            // Goons exclude PMC candidates entirely; Scavs retain their existing calculation.
            if (GameplayModeRuntime.IsAllegiance && botSide != EPlayerSide.Savage &&
                GameplayModeAddons.IsRogueRaid && !GameplayModeAddons.HasSelectedBossCompanions)
                reduction += Shared.FriendlyEncounterPenaltyPolicy.ReductionPercentPerKill;
            return Shared.FriendlyEncounterPenaltyPolicy.Apply(chance, reduction);
        }

        internal static void Reset()
        {
            BotOwnerUpdateHub.Unregister(GreetingSubscriber);
            watching = false;
            foreach (var decision in Decisions.Values)
            {
                decision.Greeting.Cancel();
                decision.CombatGreeting.Cancel();
                decision.Interaction.Cancel(decision.Bot);
            }
            Decisions.Clear();
            FriendlyEncounterInteraction.ResetRaid();
        }

        private static bool IsPmc(BotOwner bot) =>
            bot?.Profile?.Info?.Settings?.Role == WildSpawnType.pmcUSEC ||
            bot?.Profile?.Info?.Settings?.Role == WildSpawnType.pmcBEAR;

        internal static bool IsRegularScav(BotOwner bot) => bot?.Side == EPlayerSide.Savage &&
            bot.Profile?.Info?.Settings?.Role == WildSpawnType.assault;

        private static bool IsAllianceRecruit(BotOwner bot) =>
            GameplayModeAddons.RecruitmentFriendship(bot?.Profile?.Info?.Settings?.Role.ToString()) == true;

        internal static bool HasRecruitmentGuardDuty(BotOwner bot) => bot?.Profile?.Info?.Settings?.Role == WildSpawnType.exUsec &&
            (bot.WeaponManager?.Stationary?.Taken == true ||
             bot.WeaponManager?.Stationary?.HaveLink == true && bot.WeaponManager.Stationary.WantToTake ||
             bot.GetPlayer?.MovementContext?.IsStationaryWeaponInHands == true);

        private static bool IsCandidate(BotOwner bot) => (!GameplayModeAddons.HasSelectedBossCompanions && IsPmc(bot)) ||
            (GameplayModeRuntime.IsAllegiance && (pitFireTeam.friendlyScavEncounters?.Value ?? true) && IsRegularScav(bot)) || IsAllianceRecruit(bot);

#if DEBUG
        internal static void RegisterDebugRecruit(BotOwner bot, IPlayer leader)
        {
            if (bot == null || string.IsNullOrEmpty(bot.ProfileId) || leader?.IsYourPlayer != true ||
                leader.ProfileId != Human?.ProfileId || !IsCandidate(bot)) return;
            if (Decisions.TryGetValue(bot.ProfileId, out var previous))
            {
                previous.Greeting.Cancel();
                previous.CombatGreeting.Cancel();
                previous.Interaction.Cancel(previous.Bot);
            }
            Decisions[bot.ProfileId] = new Decision
            {
                Bot = bot, Group = bot.BotsGroup, Friendly = true,
                SelectionChance = 1f, RecruitmentAccepted = true, RecruitmentChance = 1f
            };
        }
#endif

        internal static bool IsGrouped(BotOwner bot)
        {
            var group = bot.BotsGroup;
            if (group == null || GroupRelations.Owner(group) != null) return true;
            // Spawn quotas stay high after deaths. Only disregard them for an observed
            // group, never for the first bot in a wave that is still being assembled.
            if (!string.IsNullOrEmpty(bot.ProfileId) && Decisions.TryGetValue(bot.ProfileId, out var decision) &&
                decision.Bot == bot && decision.Group == group && decision.SawGroup)
            {
                bool found = false;
                for (int i = 0; i < group.MembersCount; i++)
                {
                    var member = group.MemberBot(i);
                    if (member == bot) found = true;
                    else if (member == null || !member.IsDead && member.GetPlayer?.HealthController?.IsAlive != false)
                        return true;
                }
                return !found;
            }
            var original = bot.SpawnProfileData?.SpawnParams?.ShallBeGroup;
            return group.MembersCount > 1 ||
                   group.TargetMembersCount > 1 || (original != null && original.Group && original.StartCount > 1);
        }

        private static void WatchEncounters()
        {
            if (watching) return;
            BotOwnerUpdateHub.Register(GreetingSubscriber, UpdateGreeting);
            watching = true;
        }

        internal static void Apply(BotOwner bot)
        {
            var human = Human;
            if (!IsEnabled || human == null || human.Side == EPlayerSide.Savage ||
                !IsCandidate(bot) || bot.IsDead || bot.GetPlayer?.HealthController?.IsAlive != true ||
                BossPlayers.IsFollower(bot) || AllegianceScavRelations.RefusesRecruitment(bot) || string.IsNullOrEmpty(bot.ProfileId)) return;
            if (!GameplayModeRuntime.IsAllegiance && bot.Side != human.Side) return;

            if (!Decisions.TryGetValue(bot.ProfileId, out var decision))
            {
                decision = new Decision { Bot = bot, Group = bot.BotsGroup };
                Decisions.Add(bot.ProfileId, decision);
                bool allianceRecruit = IsAllianceRecruit(bot);
                if (!allianceRecruit && bot.BotsGroup != null && GroupRelations.Owner(bot.BotsGroup) == null)
                {
                    decision.WatchEncounters = true;
                    decision.SawGroup = bot.BotsGroup.MembersCount > 1;
                    WatchEncounters();
                }
                // Grouped candidates skip selection but still need an individual acceptance chance.
                if (IsRegularScav(bot))
                    decision.RecruitmentChance = ScavFenceKarma.RecruitmentAcceptanceChance(GetSameSideChance());
                if (bot.BotsGroup == null || (!allianceRecruit && (decision.SawGroup || IsGrouped(bot))))
                {
                    decision.AwaitingSolo = true;
                    Logger.LogInfo($"{LogPrefix} candidate={bot.ProfileId} decision=excluded-group");
                    RecordSelection(bot, "excludedGroup");
                    return;
                }
                SelectEncounter(decision, human, allianceRecruit, "activation");
            }
            if (decision.Bot == bot && IsFriendly(bot)) ApplyFriendship(bot, human);
        }

        private static void SelectEncounter(Decision decision, Player human, bool allianceRecruit, string trigger)
        {
            var bot = decision.Bot;
            // A map-provided friendship needs neither a roll nor a population slot.
            if (!allianceRecruit && !HasPlayerConflict(bot, human) && HasDirectRelationship(bot.BotsGroup, human))
            {
                decision.WatchEncounters = false;
                RecordSelection(bot, "alreadyFriendly", trigger: trigger);
                return;
            }
            if (!allianceRecruit) decision.FriendshipRolls++;
            float roll = allianceRecruit ? 0f : UnityEngine.Random.value;
            float chance = allianceRecruit ? 1f : GetSelectionChance(bot.Side, human.Side);
            decision.SelectionChance = chance;
            decision.RecruitmentChance ??= GameplayModeAddons.RecruitmentChance(bot.Profile.Info.Settings.Role.ToString());
            bool passedRoll = chance >= 1f || roll < chance;
            int? populationAlive = null, populationFriendly = null, populationLimit = null;
            bool populationBlocked = false;
            if (allianceRecruit) decision.Friendly = true;
            else if (passedRoll)
            {
                populationBlocked = !FriendlyEncounterPopulation.CanAdmit(bot, out int alive, out int friendly, out int limit);
                populationAlive = alive; populationFriendly = friendly; populationLimit = limit;
                decision.Friendly = !populationBlocked;
            }
            if (decision.Friendly && !allianceRecruit)
            {
                // Reserve this raid-local solo group. Native spawn lookup skips locked
                // groups, so a later wave cannot reuse it and revoke the encounter.
                decision.Group.Lock();
                decision.WatchMembership = true;
            }
            if (decision.Friendly) WatchEncounters();
            Logger.LogInfo($"{LogPrefix} candidate={bot.ProfileId} side={bot.Side} playerSide={human.Side} roll={roll:F3} chance={chance:F2} friendly={decision.Friendly} trigger={trigger} friendshipRolls={decision.FriendshipRolls}");
            RecordSelection(bot, populationBlocked ? "populationCap" : decision.Friendly ? "selected" : "failedRoll", roll, chance,
                populationAlive: populationAlive, populationFriendly: populationFriendly, populationLimit: populationLimit, trigger: trigger);
        }

        private static void ApplyFriendship(BotOwner bot, Player human)
        {
            Neutralize(bot, human);
            PmcKarmaRuntime.NoteFriendly(bot);
            foreach (var follower in BossPlayers.GetFollowersByBoss(human.ProfileId))
            {
                var member = follower?.GetBot();
                if (member != null && !member.IsDead && member.GetPlayer != null)
                {
                    Neutralize(bot, member.GetPlayer);
                    FactionHostility.EnsureNeutral(member.BotsGroup, bot.GetPlayer);
                    member.Memory?.DeleteInfoAboutEnemy(bot.GetPlayer);
                }
            }
        }

        private static void CheckEncounter(Decision decision)
        {
            if (!decision.WatchEncounters || decision.RecruitmentRevoked || decision.NativeAccepted ||
                decision.RecruitmentAccepted.HasValue) return;
            float now = UnityEngine.Time.time;
            if (now < decision.NextCheck) return;
            decision.NextCheck = now + 0.25f;
            var bot = decision.Bot;
            var group = bot.BotsGroup;
            var memory = bot.Memory;
            if (group == null || group.MembersCount == 0 || memory == null || bot.IsDead ||
                GroupRelations.Owner(group) != null)
            {
                decision.QuietUntil = 0f;
                return;
            }
            var target = memory.GoalEnemy?.Person;
            // Ambient faction hostility is not evidence that these two fought.
            // Contact and damage also revoke the whole group through RevokeGroup.
            if (target != null && (target.ProfileId == Human?.ProfileId || BossPlayers.IsFollowerProfileId(target.ProfileId)))
            {
                decision.WatchEncounters = false;
                RecordSelection(bot, "squadConflict");
                return;
            }
            if (decision.Group != group)
            {
                decision.Group = group;
                decision.QuietUntil = 0f;
            }
            if (group.MembersCount > 1) decision.SawGroup = true;
            if (group.MembersCount > 1 && !decision.AwaitingSolo && IsGrouped(bot))
                decision.AwaitingSolo = true;
            if (memory.HaveEnemy || target?.HealthController?.IsAlive == true || SainGoalEnemyBridge.HasEnemy(bot))
            {
                decision.Fought = true;
                decision.QuietUntil = 0f;
                return;
            }
            if (decision.AwaitingSolo ? !decision.SawGroup : !decision.Fought) return;
            if (IsGrouped(bot) || memory.IsUnderFire || bot.ShootData?.Shooting == true)
            {
                decision.QuietUntil = 0f;
                return;
            }
            // A short target switch must not grant two chances in the same engagement.
            if (decision.QuietUntil == 0f) decision.QuietUntil = now + CombatQuietSeconds;
            if (now < decision.QuietUntil) return;
            string trigger = decision.AwaitingSolo ? "lastSurvivor" : "combatEnded";
            decision.AwaitingSolo = decision.Fought = false;
            decision.QuietUntil = 0f;
            var human = Human;
            if (!IsEnabled || human?.HealthController?.IsAlive != true || human.Side == EPlayerSide.Savage ||
                !IsCandidate(bot) || (!GameplayModeRuntime.IsAllegiance && bot.Side != human.Side) ||
                AllegianceScavRelations.RefusesRecruitment(bot) || group.Warns.ContainsKey(human)) return;
            foreach (var follower in BossPlayers.GetFollowersByBoss(human.ProfileId))
            {
                if (follower?.GetBot()?.Memory?.GoalEnemy?.Person?.ProfileId != bot.ProfileId) continue;
                decision.WatchEncounters = false;
                RecordSelection(bot, "squadConflict");
                return;
            }
            SelectEncounter(decision, human, false, trigger);
            if (IsFriendly(bot)) ApplyFriendship(bot, human);
        }

        private static void UpdateGreeting(BotOwner bot)
        {
            if (bot == null || string.IsNullOrEmpty(bot.ProfileId) ||
                !Decisions.TryGetValue(bot.ProfileId, out var decision) || decision.Bot != bot ||
                BossPlayers.IsFollower(bot)) return;
            if (!decision.Friendly)
            {
                CheckEncounter(decision);
                return;
            }
            if (!IsFriendly(bot)) return;
            decision.CombatGreeting.Update(bot, Human);
            decision.Greeting.Update(bot, Human);
        }

        internal static void OnFollowerAdded(BotOwner follower, IPlayer leader)
        {
            var human = Human;
            if (!IsEnabled || human == null || human.Side == EPlayerSide.Savage ||
                leader?.ProfileId != human.ProfileId || follower == null || follower.IsDead ||
                follower.BotsGroup == null || follower.GetPlayer?.HealthController?.IsAlive != true ||
                !BossPlayers.IsFollower(follower)) return;

            if (Decisions.TryGetValue(follower.ProfileId, out var recruited) && recruited.Bot == follower)
            {
                recruited.Greeting.Cancel();
                recruited.CombatGreeting.Cancel();
                recruited.Interaction.Cancel(follower);
            }

            // Selection may predate this follower. Ambient AddEnemy guards cannot remove
            // the pair's existing hostility, including SAIN's separately cached contact.
            foreach (var decision in Decisions.Values)
            {
                var candidate = decision.Bot;
                if (!decision.Friendly || candidate == null || candidate.IsDead ||
                    candidate.GetPlayer?.HealthController?.IsAlive != true ||
                    BossPlayers.IsFollower(candidate) || !IsFriendly(candidate)) continue;

                Neutralize(candidate, follower.GetPlayer);
                Neutralize(follower, candidate.GetPlayer);
                Logger.LogInfo($"{LogPrefix} follower={follower.ProfileId} candidate={candidate.ProfileId} friendship-refreshed=both-directions");
            }
        }

        private static void Neutralize(BotOwner bot, IPlayer person)
        {
            FactionHostility.EnsureNeutral(bot.BotsGroup, person);
            bot.Memory?.DeleteInfoAboutEnemy(person);
        }

        private static bool IsFriendly(BotOwner bot)
        {
            if (bot == null || !Decisions.TryGetValue(bot.ProfileId, out var decision) || !decision.Friendly) return false;
            if (GameplayModeAddons.RecruitmentFriendship(bot.Profile?.Info?.Settings?.Role.ToString()) == false)
                Revoke(decision, "alliance-suspended");
            if (AllegianceScavRelations.RefusesRecruitment(bot)) Revoke(decision, "scav-trust-broken");
            if (!IsAllianceRecruit(bot) && !BossPlayers.IsFollower(bot) && IsGrouped(bot)) Revoke(decision, "grouped");
            return decision.Friendly;
        }

        // Passive quota count: eligibility is inspected without revoking or selecting anything.
        internal static bool HasPopulationFriendship(BotOwner bot) => bot != null &&
            Decisions.TryGetValue(bot.ProfileId, out var decision) && decision.Bot == bot && decision.Friendly &&
            !AllegianceScavRelations.RefusesRecruitment(bot) && !IsGrouped(bot);

        // The encounter slider, solo check and population budget govern creation only.
        // Reading the prompt must never create a decision or sample an answer.
        internal static bool CanOfferCooperation(BotOwner bot, IPlayer player)
        {
            if (player == null || player.ProfileId != Human?.ProfileId || bot == null ||
                string.IsNullOrEmpty(bot.ProfileId) || bot.BotsGroup == null ||
                BossPlayers.IsFollower(bot) || bot.IsDead || bot.GetPlayer?.HealthController?.IsAlive != true)
                return false;

            if (Decisions.TryGetValue(bot.ProfileId, out var decision) &&
                (decision.Bot != bot || decision.RecruitmentRevoked)) return false;
            if ((!GameplayModeRuntime.IsAllegiance || player.Side == EPlayerSide.Savage) &&
                player.Side != bot.Side) return false;
            if (HasPlayerConflict(bot, player)) return false;
            if (decision?.Friendly == true) return IsSelectedFriendly(bot, player);
            if (!GameplayModeRuntime.IsAllegiance && IsPmc(bot) &&
                Utils.Utils.FlagGet("pitFireTeam") && !Utils.Utils.FlagGet("isBadGuy"))
                return GroupRelations.Owner(bot.BotsGroup) == null;
            return (IsPmc(bot) || IsRegularScav(bot)) && HasDirectRelationship(bot.BotsGroup, player);
        }

        private static bool HasPlayerConflict(BotOwner bot, IPlayer player) =>
            bot.BotsGroup.IsEnemy(player) || bot.BotsGroup.Warns.ContainsKey(player) ||
            bot.Memory?.GoalEnemy?.Person?.ProfileId == player.ProfileId ||
            bot.EnemiesController?.IsEnemy(player) == true;

        private static bool HasDirectRelationship(BotsGroup group, IPlayer player) =>
            GroupRelations.Owner(group) == null && (group.IsAlly(player) ||
                (!AllegianceScavRelations.IsBorrowedNeutral(group, player) &&
                 (group.Neutrals.ContainsKey(player) || GroupRelations.HasFriendlyPolicy(group, player))));

        internal static bool CanRecruit(BotOwner bot, IPlayer player) =>
            CanOfferCooperation(bot, player) && !HasRecruitmentGuardDuty(bot) &&
            GameplayModeAddons.RecruitmentAllowed(bot.Profile?.Info?.Settings?.Role.ToString()) &&
            !AllegianceScavRelations.RefusesRecruitment(bot);

        // During conversion the source group and follower registration change. Carry
        // only this bot's accepted answer across that handoff.
        internal static bool AcceptedNativeRecruit(BotOwner bot) =>
            bot != null && !string.IsNullOrEmpty(bot.ProfileId) &&
            Decisions.TryGetValue(bot.ProfileId, out var decision) && decision.Bot == bot &&
            decision.NativeAccepted && !decision.RecruitmentRevoked;

        internal static bool IsSelectedFriendly(BotOwner bot, IPlayer player) =>
            IsEnabled && !AllegianceScavRelations.RefusesRecruitment(bot) && player != null && player.ProfileId == Human?.ProfileId && IsCandidate(bot) && IsFriendly(bot);

        internal static bool HasRecruitmentDenial(BotOwner bot) => bot != null && bot.Side != EPlayerSide.Savage &&
            BossPlayers.HasDeniedRecruitment(bot.ProfileId) && !BypassesLevelBasedAcceptance(bot);

        private static bool BypassesLevelBasedAcceptance(BotOwner bot) => IsPmc(bot) &&
            !GameplayModeRuntime.GetEffectiveValue(pitFireTeam.tieredPickup) && !IsAllianceRecruit(bot);

        internal static float GetLevelBasedAcceptanceChance(BotOwner bot, IPlayer player) =>
            Shared.PmcKarmaPolicy.TieredRecruitmentChance(player.Profile.Info.Level, bot.Profile.Info.Level,
                IsPmc(bot) ? player.Profile.KarmaValue : 0f);

        internal static bool AcceptScavRecruitment(BotOwner bot, IPlayer player)
        {
            return IsRegularScav(bot) && TryResolveRecruitmentAcceptance(bot, player, false, out bool accepted) && accepted;
        }

        internal static bool TryGetInteraction(BotOwner bot, out FriendlyEncounterInteraction interaction, out AllegianceFriendlyGreeting greeting)
        {
            interaction = null;
            greeting = null;
            if (bot == null || string.IsNullOrEmpty(bot.ProfileId) || !IsSelectedFriendly(bot, Human) || BossPlayers.IsFollower(bot) ||
                !Decisions.TryGetValue(bot.ProfileId, out var decision) || decision.Bot != bot) return false;
            interaction = decision.Interaction;
            greeting = decision.Greeting;
            return true;
        }

        internal static bool TryResolveRecruitmentAcceptance(BotOwner bot, IPlayer player, bool proactive, out bool accepted)
        {
            accepted = false;
            if (!CanRecruit(bot, player)) return false;
            if (player.Side == EPlayerSide.Savage) return false;
            bool native = !IsSelectedFriendly(bot, player);
            if (native && proactive) return false;
            if (!Decisions.TryGetValue(bot.ProfileId, out var decision))
            {
                // Native allies can be approached even when random encounters are off.
                decision = new Decision { Bot = bot, Group = bot.BotsGroup };
                if (IsRegularScav(bot))
                    decision.RecruitmentChance = ScavFenceKarma.RecruitmentAcceptanceChance(GetSameSideChance());
                Decisions.Add(bot.ProfileId, decision);
            }

            if (BypassesLevelBasedAcceptance(bot))
            {
                // Leave the sampled tiered answer intact in case tiering is enabled again.
                decision.NativeAccepted = native;
                accepted = true;
                return true;
            }

            // Sampled answers stay stable unless an addon now explicitly guarantees
            // acceptance (for example, a Goon has joined the Rogue recruitment).
            float? addonChance = GameplayModeAddons.RecruitmentChance(bot.Profile.Info.Settings.Role.ToString());
            if (addonChance >= 1f && decision.RecruitmentAccepted == false)
                decision.RecruitmentAccepted = null;
            float? currentChance = !decision.RecruitmentAccepted.HasValue
                ? addonChance : null;
            float chance = currentChance ?? decision.RecruitmentChance ??
                GetLevelBasedAcceptanceChance(bot, player);
            // Apply once to the normal acceptance odds, before the proactive threshold.
            // A cached answer already contains its final chance.
            if (!native && !decision.RecruitmentAccepted.HasValue && decision.FriendshipRolls > 1)
                chance = Math.Min(1f, chance + (decision.FriendshipRolls - 1) * AcceptancePerExtraRoll);
            if (proactive && chance < 0.6f) return false;
            if (!decision.RecruitmentAccepted.HasValue)
            {
                float? roll = chance >= 1f || chance <= 0f ? null : UnityEngine.Random.value;
                decision.RecruitmentChance = chance;
                decision.RecruitmentAccepted = chance >= 1f || (chance > 0f && roll.GetValueOrDefault() < chance);
                RecordSelection(bot, proactive ? (decision.RecruitmentAccepted.Value ? "preRolledYes" : "preRolledNo")
                    : (decision.RecruitmentAccepted.Value ? "accepted" : "refused"), roll, chance, "acceptance");
            }
            accepted = decision.RecruitmentAccepted.Value;
            decision.NativeAccepted = native && accepted;
            return true;
        }

        internal static void NoteRequestedRefusal(BotOwner bot)
        {
            if (bot == null || !Decisions.TryGetValue(bot.ProfileId, out var decision)) return;
            if (!IsRegularScav(bot)) BossPlayers.RememberRecruitmentDenial(bot.ProfileId);
            decision.Interaction.BeginRefusal(bot);
            decision.Greeting.Cancel();
            decision.CombatGreeting.Cancel();
            RecordSelection(bot, "requestedRefusal", null, decision.RecruitmentChance, "acceptance");
        }

        internal static bool HandleEncounterPhrase(Player human, EPhraseTrigger phrase)
        {
            if (human != Human) return false;
            var inviting = FriendlyEncounterInteraction.InvitingBot;
            if (phrase == EPhraseTrigger.Roger || phrase == EPhraseTrigger.Negative)
                return TryGetInteraction(inviting, out var pending, out _) && pending.Respond(inviting, human, phrase == EPhraseTrigger.Roger);
            if (phrase != EPhraseTrigger.Cooperation) return false;
            // During the waiting window, directed Cooperate reaches the bot from 12 m.
            Decision target = null;
            float nearest = float.MaxValue;
            foreach (var decision in Decisions.Values)
            {
                var bot = decision.Bot;
                if (!decision.Interaction.Waiting || !IsSelectedFriendly(bot, human) ||
                    !decision.Interaction.CanWait(bot, human) ||
                    !AllegianceFriendlyGreeting.HasSight(bot, human, FriendlyEncounterInteraction.Range)) continue;
                if (human.InteractablePlayer != null && human.InteractablePlayer != bot.GetPlayer) continue;
                var parts = bot.GetPlayer.MainParts;
                var point = parts != null && parts.TryGetValue(BodyPartType.body, out var body) ? body.Position : bot.Position;
                var ray = human.InteractionRay;
                var delta = point - ray.origin;
                if (ray.direction.sqrMagnitude < 0.01f || delta.sqrMagnitude < 0.01f || UnityEngine.Vector3.Angle(ray.direction, delta) > 18f) continue;
                float distance = (bot.Position - human.Position).sqrMagnitude;
                if (distance >= nearest) continue;
                target = decision;
                nearest = distance;
            }
            if (target == null) return false;
            target.Interaction.End(target.Bot);
            target.Bot.BotsGroup?.RequestsController?.TryAskFollowMeRequest(human, target.Bot);
            return true;
        }

        internal static bool HandleEncounterGesture(Player human, EInteraction gesture)
        {
            if (human != Human || (gesture != EInteraction.OkGesture && gesture != EInteraction.NoGesture)) return false;
            var bot = FriendlyEncounterInteraction.InvitingBot;
            return TryGetInteraction(bot, out var pending, out _) && pending.Respond(bot, human, gesture == EInteraction.OkGesture);
        }

        internal static bool ShouldBlockEnemyAddition(BotsGroup group, IPlayer person, GroupEnemyReason cause)
        {
            if (!IsEnabled || group == null || person == null) return false;
            var human = Human;
            if (human == null) return false;
            Decision matched = null;
            foreach (var decision in Decisions.Values)
            {
                if (!decision.Friendly || BossPlayers.IsFollower(decision.Bot)) continue;
                bool toSquad = group == decision.Bot.BotsGroup &&
                    (person.ProfileId == human.ProfileId || FollowerGroupHostility.FindBoss(person)?.realPlayer?.ProfileId == human.ProfileId);
                bool fromSquad = person.ProfileId == decision.Bot.ProfileId &&
                    ((GroupRelations.Owner(group)?.realPlayer?.ProfileId == human.ProfileId) ||
                     AllegianceScavRelations.IsCompanionGroup(group));
                if (toSquad || fromSquad) { matched = decision; break; }
            }
            if (matched == null || !IsFriendly(matched.Bot)) return false;
            if (FollowerGroupHostility.IsExplicitHostility(cause))
            {
                Revoke(matched, cause.ToString());
                return false;
            }
            return true;
        }

        internal static void RevokeGroup(BotsGroup group, GroupEnemyReason cause)
        {
            if (!IsEnabled || group == null || !FollowerGroupHostility.IsExplicitHostility(cause)) return;
            foreach (var decision in Decisions.Values)
            {
                if (BossPlayers.IsFollower(decision.Bot) || decision.Bot.BotsGroup != group) continue;
                decision.RecruitmentRevoked = true;
                if (decision.Friendly) Revoke(decision, cause.ToString());
            }
            // Contact/damage can precede activation of a standby bot. Never clear that
            // real hostility when its first activation finally reaches the selection hook.
            var human = Human;
            if (human == null || human.Side == EPlayerSide.Savage) return;
            for (int i = 0; i < group.MembersCount; i++)
            {
                var bot = group.MemberBot(i);
                if (!IsCandidate(bot) || BossPlayers.IsFollower(bot) ||
                    string.IsNullOrEmpty(bot.Profile?.ProfileId) || Decisions.ContainsKey(bot.Profile?.ProfileId)) continue;
                if (!GameplayModeRuntime.IsAllegiance && bot.Side != human.Side) continue;
                Decisions.Add(bot.Profile?.ProfileId, new Decision { Bot = bot, Group = group, RecruitmentRevoked = true });
                Logger.LogInfo($"{LogPrefix} candidate={bot.Profile?.ProfileId} decision=hostile-before-selection cause={cause}");
            }
        }

        internal static void OnMemberAdded(BotsGroup group)
        {
            foreach (var decision in Decisions.Values)
            {
                if (decision.WatchEncounters && !decision.Friendly && decision.Group == group && group.MembersCount > 1)
                {
                    decision.SawGroup = decision.AwaitingSolo = true;
                    decision.QuietUntil = 0f;
                }
                if (!decision.WatchMembership || decision.Group != group) continue;
                if (BossPlayers.IsFollower(decision.Bot) || decision.Bot.BotsGroup != group)
                    decision.WatchMembership = false;
                else if (group.MembersCount > 1 && decision.Friendly)
                    Revoke(decision, "joined-group");
            }
        }

        private static void Revoke(Decision decision, string reason)
        {
            decision.Friendly = false;
            decision.RecruitmentRevoked = true;
            decision.Greeting.Cancel();
            decision.CombatGreeting.Cancel();
            decision.Interaction.Cancel(decision.Bot);
            // Reactivation and repeat requests cannot reroll this decision.
            Logger.LogInfo($"{LogPrefix} candidate={decision.Bot.ProfileId} friendship-revoked={reason}");
            RecordSelection(decision.Bot, "revoked/" + reason);
        }

        [System.Diagnostics.Conditional("DEBUG")]
        private static void RecordSelection(BotOwner bot, string reason, float? roll = null, float? chance = null, string stage = "selection",
            int? populationAlive = null, int? populationFriendly = null, int? populationLimit = null, string trigger = null)
        {
            int friendshipRolls = Decisions.TryGetValue(bot.ProfileId, out var decision) ? decision.FriendshipRolls : 0;
            BattleRecorder.RecordFriendlyEncounter(bot, stage, () => new
            {
                reason, trigger, friendshipRolls, roll, chance, role = bot.Profile?.Info?.Settings?.Role.ToString(),
                side = bot.Side.ToString(), groupId = bot.BotsGroup?.Id,
                members = bot.BotsGroup?.MembersCount, kind = IsRegularScav(bot) ? "scav" : "pmc",
                populationAlive, populationFriendly, populationLimit
            });
        }

        [System.Diagnostics.Conditional("DEBUG")]
        internal static void RecordCooperationAttempt(BotOwner bot, IPlayer requester, bool canReact)
        {
            BattleRecorder.RecordFriendlyEncounter(bot, "cooperate", () =>
            {
                Decisions.TryGetValue(bot.ProfileId, out var decision);
                var boss = BossPlayers.GetBoss(requester.ProfileId);
                return new
                {
                    canReact, role = bot.Profile?.Info?.Settings?.Role.ToString(), side = bot.Side.ToString(),
                    candidate = IsCandidate(bot), selectionKnown = decision != null,
                    selected = decision?.Friendly, trustBroken = AllegianceScavRelations.TrustBroken,
                    allyToPlayer = bot.BotsGroup?.IsAlly(requester),
                    neutralToPlayer = bot.BotsGroup?.Neutrals.ContainsKey(requester),
                    warningToPlayer = bot.BotsGroup?.Warns.ContainsKey(requester),
                    encounterChance = decision?.SelectionChance, recruitmentChance = decision?.RecruitmentChance,
                    recruitmentAccepted = decision?.RecruitmentAccepted,
                    groupId = bot.BotsGroup?.Id, members = bot.BotsGroup?.MembersCount,
                    enemyToPlayer = bot.BotsGroup?.IsEnemy(requester), memoryHasEnemy = bot.Memory?.HaveEnemy,
                    followers = boss?.Followers?.Where(f => f != null && f.GetPlayer != null).Select(f => new
                    {
                        profileId = f.Profile?.ProfileId,
                        candidateEnemyToFollower = bot.BotsGroup?.IsEnemy(f.GetPlayer),
                        followerEnemyToCandidate = bot.GetPlayer != null ? f.BotsGroup?.IsEnemy(bot.GetPlayer) : null
                    }).ToArray()
                };
            });
        }
    }
}
