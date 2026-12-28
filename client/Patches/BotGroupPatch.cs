using EFT;
using pitTeam.Components;
using pitTeam.Modules;
using pitTeam.Utils;
using HarmonyLib;
using SPTushonka.Reflection.Patching;
using System;
using System.Reflection;
using UnityEngine;

namespace pitTeam.Patches
{
    internal sealed class BotDefaultPlayerChancePatch : ModulePatch
    {
        protected override MethodBase GetTargetMethod() =>
            AccessTools.Method(typeof(DefaultHostilityRule), nameof(DefaultHostilityRule.EvaluateHostility),
                new[] { typeof(BotGroupInnerHostilityData), typeof(PlayerHostilityData) });

        [PatchPrefix]
        private static bool Before(BotGroupInnerHostilityData __0, PlayerHostilityData __1, ref BotHostilityStatus __result)
        {
            // EFT 48982 throws for ChancedEnemies in the default player rule. Use the
            // same stable roll and strict threshold as its backend player rule.
            var player = __1?.Player;
            if (__0 == null || player == null) return true;
            int chance;
            switch (player.Side)
            {
                case EPlayerSide.Bear when __0.DefaultBearBehaviour == EWarnBehaviour.ChancedEnemies:
                    chance = __0.BearEnemyChance;
                    break;
                case EPlayerSide.Usec when __0.DefaultUsecBehaviour == EWarnBehaviour.ChancedEnemies:
                    chance = __0.UsecEnemyChance;
                    break;
                case EPlayerSide.Savage when __0.DefaultSavageBehaviour == EWarnBehaviour.ChancedEnemies:
                    // The native hostile-Scav override runs before its behaviour switch.
                    if (__0.InitialBotSettings?.Mind?.IGNORE_HOSILE_SCAVS == false && player.Loyalty?.HostileScavs == true)
                    {
                        __result = BotHostilityStatus.Enemy;
                        return false;
                    }
                    chance = __0.SavageEnemyChance;
                    break;
                default:
                    return true;
            }

            // Undefined lets the service continue its rule chain and use its own fallback.
            __result = __1.RolledEnemyChance < chance ? BotHostilityStatus.Enemy : BotHostilityStatus.Undefined;
            return false;
        }
    }

    internal sealed class BotHostilityToPlayerPatch : ModulePatch
    {
        protected override MethodBase GetTargetMethod() =>
            AccessTools.Method(typeof(BotHostilityService), nameof(BotHostilityService.EvaluateHostility),
                new[] { typeof(BotGroupInnerHostilityData), typeof(PlayerHostilityData) });

        [PatchPostfix]
        private static void Evaluate(BotHostilityService __instance, BotGroupInnerHostilityData __0,
            PlayerHostilityData __1, ref HostilityEvaluationResult __result) =>
            GroupRelations.Evaluate(__instance, __0, __1?.Player, ref __result);
    }

    internal sealed class BotHostilityToBotPatch : ModulePatch
    {
        protected override MethodBase GetTargetMethod() =>
            AccessTools.Method(typeof(BotHostilityService), nameof(BotHostilityService.EvaluateHostility),
                new[] { typeof(BotGroupInnerHostilityData), typeof(BotHostilityData) });

        [PatchPostfix]
        private static void Evaluate(BotHostilityService __instance, BotGroupInnerHostilityData __0,
            BotHostilityData __1, ref HostilityEvaluationResult __result) =>
            GroupRelations.Evaluate(__instance, __0, __1?.Player, ref __result);
    }

    internal sealed class BotGroupAddEnemyPatch : ModulePatch
    {
        private const float GroupAwarenessDistanceSquared = 90f * 90f;

        protected override MethodBase GetTargetMethod() =>
            AccessTools.Method(typeof(BotGroupHostility), nameof(BotGroupHostility.UpdatePlayerHostilityCollection),
                new[] { typeof(IPlayer), typeof(HostilityEvaluationResult) });

        internal static bool ShouldBlock(BotsGroup group, IPlayer person, GroupEnemyReason reason)
        {
            if (person?.Profile?.Info == null || (person.IsAI && person.AIData?.BotOwner?.GetPlayer == null))
                return true;

            var boss = GroupRelations.Owner(group);
            var personBoss = FollowerGroupHostility.FindBoss(person);
            if (boss != null && (personBoss == boss || person.ProfileId == boss.realPlayer.ProfileId ||
                (person.IsAI && group.Contains(person.AIData.BotOwner)))) return true;

            if (AllegianceScavRelations.ShouldBlockEnemyAddition(group, person, reason) ||
                AllegiancePmcFriendship.ShouldBlockEnemyAddition(group, person, reason) ||
                FollowerGroupHostility.ShouldBlockAmbientAddition(group, person, reason))
                return true;

            var role = person.Profile.Info.Settings?.Role;
            bool initial = reason is GroupEnemyReason.Initial or GroupEnemyReason.Ambient;
            bool friendlyRole = role.HasValue && Props.friendlyBotTypes.Contains(role.Value);
            if (boss != null && (reason == GroupEnemyReason.Btr ||
                role == WildSpawnType.shooterBTR || (friendlyRole && (initial || role == WildSpawnType.gifter))))
                return true;
            if (personBoss != null && group.InitialBotType == WildSpawnType.shooterBTR) return true;

            if (initial && personBoss != null && IsRogueFriendlyType(group.InitialBotType) &&
                Utils.Utils.PlayerHasKnightQuest(personBoss.realPlayer.Profile)) return true;
            if (boss != null && initial && role.HasValue && IsRogueFriendlyType(role.Value) &&
                Utils.Utils.PlayerHasKnightQuest(boss.realPlayer.Profile)) return true;

            if (initial && person.Profile.Info.Side == group.Side &&
                group.Side is EPlayerSide.Bear or EPlayerSide.Usec &&
                Utils.Utils.FlagGet("pitFireTeam") && !Utils.Utils.FlagGet("isBadGuy")) return true;

            if (boss == null || !Enemy.RequiresAcquisitionAwarenessGate(reason)) return false;
            var candidate = person as Player ?? person.AIData?.BotOwner?.GetPlayer;
            if (candidate != null && FactionHostility.IsScavFaction(candidate) &&
                !FollowerCalcGoalEnemyAcquire.CandidateHasBossOrFollowerAsEnemy(boss, candidate) &&
                !FollowerCalcGoalEnemyAcquire.CandidateHasGoalEnemyBossOrFollower(boss, candidate)) return true;
            if (reason == GroupEnemyReason.SquadShare) return false;

            for (int i = 0; i < group.MembersCount; i++)
            {
                var member = group.MemberBot(i);
                if (member == null) continue;
                if ((member.Position - person.Position).sqrMagnitude <= GroupAwarenessDistanceSquared) return false;
                if (member.EnemiesController?.EnemyInfos?.TryGetValue(person, out var info) == true &&
                    (Enemy.HasPersonalContactRecord(info) ||
                     (info != null && info.PersonalLastSeenTime > 0f && Time.time - info.PersonalLastSeenTime < 3f)))
                    return false;
            }
            return true;
        }

        private static bool IsRogueFriendlyType(WildSpawnType role) =>
            role == WildSpawnType.exUsec || (!GameplayModeAddons.IsRogueRaid && Props.BossFollowersType.Contains(role));

        [PatchPrefix]
        private static void Before(BotGroupHostility __instance, IPlayer __0, HostilityEvaluationResult __1, out bool __state)
        {
            __state = false;
            if (BossPlayers.Instance == null || __0 == null || __1?.Hostility != BotHostilityStatus.Enemy) return;
            var group = __instance.OwnedGroup;
            if (group == null || (GroupRelations.Owner(group) == null && !__0.IsYourPlayer &&
                !BossPlayers.IsFollowerProfileId(__0.ProfileId) && !AllegianceScavRelations.IsCompanionGroup(group))) return;
            __state = !group.IsEnemy(__0);
        }

        [PatchPostfix]
        private static void After(BotGroupHostility __instance, IPlayer __0, HostilityEvaluationResult __1, bool __state)
        {
            if (!__state) return;
            var group = __instance.OwnedGroup;
            if (group?.IsEnemy(__0) != true) return;
            try
            {
                var reason = GroupRelations.Reason(__1.Rule);
                AllegianceScavRelations.OnEnemyAdded(group, __0, reason);
                var boss = GroupRelations.Owner(group);
                if (boss != null)
                {
                    Enemy.ForceIgnoreUntilAggressionOff(group);
                    if (FollowerGroupHostility.IsExplicitHostility(reason))
                        FollowerGroupHostility.ShareHostility(__0.AIData?.BotOwner?.BotsGroup, boss, reason);
                }
                else if (FollowerGroupHostility.FindBoss(__0) is { } outsideBoss)
                {
                    FollowerGroupHostility.ShareHostility(group, outsideBoss, reason);
                }
            }
            catch (Exception ex) { Modules.Logger.LogError("[FollowerHostility] " + ex); }
        }
    }

    internal sealed class BotGroupMembershipPatch : ModulePatch
    {
        protected override MethodBase GetTargetMethod() =>
            AccessTools.Method(typeof(BotsGroup), nameof(BotsGroup.AddMember), new[] { typeof(BotOwner), typeof(bool) });

        [PatchPostfix]
        private static void Added(BotsGroup __instance) => AllegiancePmcFriendship.OnMemberAdded(__instance);
    }

    internal class BotGroupReportEnemyPatch : ModulePatch
    {
        protected override MethodBase GetTargetMethod() =>
            AccessTools.Method(typeof(BotsGroup), nameof(BotsGroup.ReportAboutEnemy));

        [PatchPrefix]
        private static bool PatchPrefix(BotsGroup __instance, IPlayer enemy, BotOwner reporter)
        {
            if (GroupRelations.Owner(__instance) == null || enemy == null || reporter == null ||
                !BossPlayers.IsFollower(reporter)) return true;
            if (BossPlayers.IsPlayerBoss(enemy.ProfileId) || BossPlayers.IsFollowerProfileId(enemy.ProfileId)) return false;
            return (enemy as Player ?? enemy.AIData?.BotOwner?.GetPlayer) is not { } candidate ||
                !FollowerCalcGoalEnemyAcquire.ShouldBlockCandidateForMissingHostileIntent(
                    reporter, candidate, debounceHostileIntent: false);
        }
    }

    // Guard vanilla propagation path from invalid players/zones, which can happen after out-of-band debug spawns.
    internal class BotControllerEnemyPropagationSafetyPatch : ModulePatch
    {
        protected override MethodBase GetTargetMethod()
        {
            return AccessTools.Method(
                typeof(BotsController),
                "AddEnemyToAllGroupsInBotZone",
                new[] { typeof(IPlayer), typeof(IPlayer), typeof(IPlayer) });
        }

        [PatchPrefix]
        private static bool PatchPrefix(IPlayer aggressor, IPlayer groupOwner, IPlayer target)
        {
            if (!IsValidPlayerRef(aggressor) || !IsValidPlayerRef(groupOwner) || !IsValidPlayerRef(target))
            {
                return false;
            }

            return true;
        }

        private static bool IsValidPlayerRef(IPlayer player)
        {
            if (player == null) return false;

            try
            {
                var _ = player.Position;
            }
            catch
            {
                return false;
            }

            if (player.IsAI && player.AIData?.BotOwner?.GetPlayer == null)
            {
                return false;
            }

            return true;
        }
    }

    internal class PmcFriendlyFireRetaliationBridgePatch : ModulePatch
    {
        protected override MethodBase GetTargetMethod()
        {
            return AccessTools.Method(
                typeof(BotsController),
                nameof(BotsController.OnBeingHit),
                new[] { typeof(EFT.Ballistics.DamageInfo), typeof(Player) });
        }

        [PatchPrefix]
        [HarmonyPriority(Priority.First)]
        private static void PatchPrefix(EFT.Ballistics.DamageInfo damageInfo, Player target)
        {
            try
            {
                // Capture the relation before EFT's OnBeingHit handler adds the player as an enemy.
                PlayerKilledPatch.TryRememberFriendlyPmcBeforePlayerDamage(damageInfo, target);
                PmcKarmaRuntime.RememberBeforePlayerDamage(damageInfo, target);
            }
            catch (Exception ex)
            {
                Modules.Logger.LogError("[RetaliationBridge] failed to capture pre-damage PMC relationship.");
                Modules.Logger.LogError(ex);
            }
        }

        [PatchPostfix]
        private static void PatchPostfix(EFT.Ballistics.DamageInfo damageInfo, Player target)
        {
            try
            {
                // Same-side friendly systems can prevent normal group retaliation from spreading.
                // When the player boss or one of our followers directly damages a non-follower PMC,
                // restore the expected relation: the damaged PMC's group is now hostile to that attacker.
                IPlayer attacker = damageInfo.Player?.iPlayer;
                if (attacker == null || target == null || !target.IsAI)
                {
                    return;
                }

                bool attackerIsBoss = BossPlayers.IsPlayerBoss(attacker.ProfileId);
                bool attackerIsFollower = BossPlayers.IsFollowerProfileId(attacker.ProfileId);
                if (!attackerIsBoss && !attackerIsFollower)
                {
                    return;
                }

                BotOwner targetBot = target.AIData?.BotOwner;
                BotsGroup targetGroup = targetBot?.BotsGroup;
                if (targetBot == null || targetGroup == null || BossPlayers.IsFollower(targetBot))
                {
                    return;
                }

                if (!IsPmc(target.Side) || GroupRelations.Owner(targetGroup) != null)
                {
                    return;
                }

                targetGroup.AddEnemy(attacker, GroupEnemyReason.Retaliation);
                PromoteGroupMembersToAttacker(targetGroup, attacker);

                pitAIBossPlayer boss = attackerIsBoss
                    ? BossPlayers.GetBoss(attacker.ProfileId)
                    : BossPlayers.GetFollowerByProfileId(attacker.ProfileId)?.GetBoss();

                if (attackerIsFollower && boss?.realPlayer != null)
                {
                    targetGroup.AddEnemy(boss.realPlayer, GroupEnemyReason.Retaliation);
                    PromoteGroupMembersToAttacker(targetGroup, boss.realPlayer);
                }
            }
            catch (Exception ex)
            {
                Modules.Logger.LogError("[RetaliationBridge] direct damage retaliation bridge failed.");
                Modules.Logger.LogError(ex);
            }
        }

        private static bool IsPmc(EPlayerSide side)
        {
            return side == EPlayerSide.Bear || side == EPlayerSide.Usec;
        }

        private static void PromoteGroupMembersToAttacker(BotsGroup group, IPlayer attacker)
        {
            if (group == null || attacker == null)
            {
                return;
            }

            for (int i = 0; i < group.MembersCount; i++)
            {
                BotOwner member = group.MemberBot(i);
                if (member == null ||
                    member.IsDead ||
                    member.GetPlayer == null ||
                    member.Memory == null ||
                    member.EnemiesController == null)
                {
                    continue;
                }

                if (BossPlayers.IsFollower(member))
                {
                    continue;
                }

                LootingBotsInterop.PreventBotFromLooting(member, 180f);

                // AddEnemy updates group relations, but some members can remain in peaceful memory/layer
                // state until they personally see or are hit by the attacker. Give each group member the
                // already-registered enemy info so combat systems have a real GoalEnemy to evaluate.
                if (member.Memory?.HaveEnemy == true && member.Memory.GoalEnemy != null)
                {
                    continue;
                }

                if (!TryGetOrCreateEnemyInfo(member, group, attacker, out EnemyInfo info))
                {
                    continue;
                }

                member.Memory.IsPeace = false;
                info.IgnoreUntilAggression = false;
                using (FollowerGoalEnemyTracker.Begin("BotGroupPatch.PropagateAttackerToGroup", "groupAttackerShare"))
                {
                    member.Memory.GoalEnemy = info;
                }
            }
        }

        private static bool TryGetOrCreateEnemyInfo(BotOwner member, BotsGroup group, IPlayer attacker, out EnemyInfo info)
        {
            info = null;
            if (member == null || group == null || attacker == null)
            {
                return false;
            }

            if (member.EnemiesController?.EnemyInfos != null &&
                member.EnemiesController.EnemyInfos.TryGetValue(attacker, out info) &&
                info != null)
            {
                return true;
            }

            if (group.Enemies == null ||
                !group.Enemies.TryGetValue(attacker, out BotGroupEnemyInfo settings) ||
                settings == null ||
                member.Memory == null)
            {
                return false;
            }

            member.Memory?.AddEnemyInfo(attacker, settings, false);

            if (member.EnemiesController?.EnemyInfos != null &&
                member.EnemiesController.EnemyInfos.TryGetValue(attacker, out info) &&
                info != null)
            {
                return true;
            }

            if (member.Memory?.GoalEnemy?.ProfileId == attacker.ProfileId)
            {
                info = member.Memory.GoalEnemy;
                return info != null;
            }

            return false;
        }
    }
}
