using System;
using System.Collections.Generic;
using EFT;
using pitTeam.Components;
using pitTeam.Patches;
using pitTeam.Utils;

namespace pitTeam.Modules
{
    // Relationship policy only. Never assigns goals, sight, positions, or firing permission.
    internal static class FollowerGroupHostility
    {
        private const float ChipDamageTolerance = 10f;
        private static readonly Dictionary<(string BossId, string AttackerId), float> ChipDamage = new();
        [ThreadStatic] private static bool sharing;
        internal static bool IsSharing => sharing;

        internal static void Reset() => ChipDamage.Clear();

        internal static bool IsExplicitHostility(EBotEnemyCause cause) =>
            !Enemy.RequiresAcquisitionAwarenessGate(cause) ||
            cause == EBotEnemyCause.AddEnemyToAllGroupsInBotZone ||
            cause == EBotEnemyCause.AddEnemyToAllGroups;

        internal static pitAIBossPlayer? FindBoss(IPlayer person) =>
            BossPlayers.GetBoss(person.ProfileId) ??
            BossPlayers.GetFollowerByProfileId(person.ProfileId)?.GetBoss() ??
            person.AIData?.BotOwner?.BotFollower?.BossToFollow as pitAIBossPlayer;

        internal static bool IsHostileToPlayer(BotsGroup group, pitAIBossPlayer boss)
        {
            if (group == null || boss?.realPlayer == null || group == boss.bossGroup) return false;
            if (group.IsEnemy(boss.realPlayer)) return true;
            if (group.IsAlly(boss.realPlayer) || group.Neutrals.ContainsKey(boss.realPlayer)) return false;

            // Mirror the same initial protections as BotGroupAddEnemyPatch before asking
            // native policy. In particular, an AI's own side is not its player's side.
            if (IsProtected(group.InitialBotType)) return false;
            if ((group.InitialBotType == WildSpawnType.exUsec || (!GameplayModeAddons.IsRogueRaid && Props.BossFollowersType.Contains(group.InitialBotType))) &&
                Utils.Utils.PlayerHasKnightQuest(boss.realPlayer.Profile)) return false;
            if (group.Side == boss.realPlayer.Side &&
                (group.Side == EPlayerSide.Usec || group.Side == EPlayerSide.Bear) &&
                Utils.Utils.FlagGet("pitFireTeam") && !Utils.Utils.FlagGet("isBadGuy")) return false;
            return group.IsPlayerEnemy(boss.realPlayer);
        }

        internal static bool ShouldBlockAmbientAddition(BotsGroup group, IPlayer person, EBotEnemyCause cause)
        {
            if (IsExplicitHostility(cause)) return false;
            if (group is BotsGroupPlayer playerGroup)
                return ShouldBlockCandidate(playerGroup.Boss, person);

            // Native GetHitInner can be delayed and use the same cause as a sight scan.
            // Independent recruited Scav groups need this guard as well as the main group.
            if (cause == EBotEnemyCause.checkAddTODO && ChipDamage.Count > 0 &&
                AllegianceScavRelations.IsCompanionGroup(group))
                for (int i = 0; i < group.MembersCount; i++)
                {
                    var victim = group.Member(i);
                    var owner = victim == null ? null : BossPlayers.GetFollowerByProfileId(victim.ProfileId)?.GetBoss();
                    if (owner?.realPlayer != null && HasToleratedGroupDamage(owner.realPlayer.ProfileId, person) &&
                        TryGetNeutralDamagePair(victim, person, out _)) return true;
                }

            // Native setup/sight scans must classify a follower using the human leader.
            // Direct aggression and explicit Contact are handled separately above.
            var boss = FindBoss(person);
            return person.IsAI && boss != null && !IsHostileToPlayer(group, boss);
        }

        internal static bool ShouldBlockCandidate(pitAIBossPlayer? boss, IPlayer candidate)
        {
            var group = candidate?.AIData?.BotOwner?.BotsGroup;
            return boss?.realPlayer != null && candidate.IsAI && group != null &&
                group != boss.bossGroup && !IsHostileToPlayer(group, boss);
        }

        internal static void DeclareContact(BotOwner follower, Player enemy)
        {
            var boss = follower?.BotFollower?.BossToFollow as pitAIBossPlayer;
            var group = enemy?.AIData?.BotOwner?.BotsGroup;
            if (boss == null || group == null || !enemy.IsAI ||
                BossPlayers.IsPlayerBoss(enemy.ProfileId) || BossPlayers.IsFollowerProfileId(enemy.ProfileId) ||
                IsProtected(enemy.Profile.Info.Settings.Role)) return;
            AllegianceScavRelations.RememberContact(boss, enemy);
            ShareHostility(group, boss, EBotEnemyCause.addPlayer);
        }

        internal static void OnBossDamage(pitAIBossPlayer boss, IPlayer attacker)
        {
            AllegianceScavRelations.OnBossDamage(boss, attacker);
            if (boss?.realPlayer == null || attacker?.IsAI != true || FindBoss(attacker) != null ||
                IsProtected(attacker.Profile.Info.Settings.Role)) return;
            ShareHostility(attacker.AIData?.BotOwner?.BotsGroup, boss, EBotEnemyCause.followGetHit);
        }

        // Only the incoming, native post-health hit callback consumes this allowance.
        // Damage, medical reactions, explicit aggression and pre-existing enemies are untouched.
        internal static bool TryTolerateChipDamage(BotOwner victim, IPlayer attacker, float bodyDamage)
        {
            if (bodyDamage < 0f || float.IsNaN(bodyDamage) || float.IsInfinity(bodyDamage) ||
                !TryGetNeutralDamagePair(victim, attacker, out var boss)) return false;

            var key = (boss.realPlayer.ProfileId, attacker.ProfileId);
            ChipDamage.TryGetValue(key, out float total);
            total += bodyDamage;
            ChipDamage[key] = total;
            return total <= ChipDamageTolerance;
        }

        private static bool HasToleratedGroupDamage(string bossId, IPlayer candidate)
        {
            var group = candidate?.AIData?.BotOwner?.BotsGroup;
            if (group == null) return false;
            bool tolerated = false;
            // Native group revenge may try to add other members of the shooter's group.
            for (int i = 0; i < group.MembersCount; i++)
            {
                var member = group.Member(i);
                if (member == null || !ChipDamage.TryGetValue((bossId, member.ProfileId), out float total)) continue;
                if (total > ChipDamageTolerance) return false;
                tolerated = true;
            }
            return tolerated;
        }

        private static bool TryGetNeutralDamagePair(BotOwner victim, IPlayer attacker, out pitAIBossPlayer boss)
        {
            boss = null;
            if (victim?.GetPlayer?.HealthController?.IsAlive != true || victim.IsDead ||
                attacker?.IsAI != true || attacker.HealthController?.IsAlive != true ||
                string.IsNullOrEmpty(attacker.ProfileId) || FindBoss(attacker) != null) return false;

            var follower = BossPlayers.GetFollowerByProfileId(victim.ProfileId);
            boss = follower?.GetBoss();
            var attackerBot = attacker.AIData?.BotOwner;
            var outside = attackerBot?.BotsGroup;
            if (follower?.GetBot() != victim || boss?.realPlayer == null || boss.bossGroup == null ||
                victim.BotsGroup == null || attackerBot == null || attackerBot.IsDead || outside == null ||
                outside == boss.bossGroup || outside == victim.BotsGroup || !outside.Contains(attackerBot) ||
                IsProtected(outside.InitialBotType) || IsHostileToPlayer(outside, boss) ||
                HasEnemy(attackerBot, victim.GetPlayer) || HasEnemy(victim, attacker)) return false;

            // Any existing group relationship or personal enemy record wins over tolerance.
            for (int i = 0; i < outside.MembersCount; i++)
            {
                var member = outside.Member(i);
                if (member?.GetPlayer?.HealthController?.IsAlive != true || member.IsDead) continue;
                if (HasEnemy(member, boss.realPlayer) || boss.bossGroup.IsEnemy(member.GetPlayer) ||
                    HasEnemy(victim, member.GetPlayer) || HasEnemy(member, victim.GetPlayer)) return false;
                if (boss.Followers == null) continue;
                foreach (var squadmate in boss.Followers)
                    if (squadmate?.GetPlayer?.HealthController?.IsAlive == true && !squadmate.IsDead &&
                        (HasEnemy(member, squadmate.GetPlayer) || HasEnemy(squadmate, member.GetPlayer))) return false;
            }
            return true;
        }

        private static bool HasEnemy(BotOwner owner, IPlayer person)
        {
            if (owner.BotsGroup?.IsEnemy(person) == true || owner.Memory?.GoalEnemy?.ProfileId == person.ProfileId) return true;
            var infos = owner.EnemiesController?.EnemyInfos;
            if (infos != null)
                foreach (var enemy in infos.Values)
                    if (enemy?.ProfileId == person.ProfileId) return true;
            return false;
        }

        internal static void OnDamage(BotOwner victim, IPlayer attacker)
        {
            if (victim?.GetPlayer == null || attacker == null) return;
            AllegianceScavRelations.OnDamage(victim, attacker);
            var victimBoss = FindBoss(victim.GetPlayer);
            var attackerBoss = FindBoss(attacker);
            // Friendly fire inside the player's squad must not declare hostility.
            if (victimBoss != null && attackerBoss != null) return;
            if (victimBoss != null && attacker.IsAI)
            {
                if (IsProtected(attacker.Profile.Info.Settings.Role)) return;
                ShareHostility(attacker.AIData?.BotOwner?.BotsGroup, victimBoss, EBotEnemyCause.followGetHit);
            }
            else if (attackerBoss != null && !IsProtected(victim.Profile.Info.Settings.Role))
                ShareHostility(victim.BotsGroup, attackerBoss, EBotEnemyCause.followGetHit);
        }

        internal static void ShareHostility(BotsGroup group, pitAIBossPlayer boss, EBotEnemyCause cause)
        {
            if (sharing || group == null || group is BotsGroupPlayer || boss?.realPlayer == null ||
                group == boss.bossGroup || group.MembersCount == 0 || IsProtected(group.InitialBotType)) return;
            AllegiancePmcFriendship.RevokeGroup(group, cause);
            sharing = true;
            try
            {
                // The explicit origin authorizes the relationship; recipient memories remain
                // relation-only. Native AddEnemy validation is authoritative even if it fails.
                AddMissing(group, boss.realPlayer, EBotEnemyCause.addPlayerToBoss);
                var followers = boss.Followers;
                if (followers != null)
                    for (int i = 0; i < followers.Count; i++)
                    {
                        var member = followers[i];
                        if (member != null && !member.IsDead && member.GetPlayer != null)
                            AddMissing(group, member.GetPlayer, EBotEnemyCause.addPlayerToBoss);
                    }

                // Explicit Contact/aggression must also reach the follower group. Mere
                // setup sharing keeps its existing Scav-intent and awareness gates.
                if (boss.bossGroup != null)
                    for (int i = 0; i < group.MembersCount; i++)
                    {
                        var member = group.Member(i);
                        if (member != null && !member.IsDead && member.GetPlayer != null)
                            AddMissing(boss.bossGroup, member.GetPlayer,
                                cause == EBotEnemyCause.AddNewMember ? cause : EBotEnemyCause.addPlayerToBoss);
                    }
            }
            catch (Exception ex)
            {
                Logger.LogError("[FollowerHostility] Failed to share squad relationship: " + ex);
            }
            finally { sharing = false; }
        }

        private static void AddMissing(BotsGroup group, IPlayer person, EBotEnemyCause cause)
        {
            if (person.HealthController?.IsAlive != true) return;
            if (!group.IsEnemy(person)) group.AddEnemy(person, cause);
            if (group.IsEnemy(person))
            {
                group.Allies.Remove(person);
                group.Neutrals.Remove(person);
            }
        }

        private static bool IsProtected(WildSpawnType role) => Props.friendlyBotTypes.Contains(role);
    }
}
