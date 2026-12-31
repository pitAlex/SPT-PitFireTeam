using System;
using System.Linq;
using EFT;
using pitTeam.Components;
using pitTeam.Utils;

namespace pitTeam.Modules
{
    // A native group ID can change during conversion. Scav companions deliberately
    // keep their own group, so use the registered leader and stable profile IDs.
    internal static class FollowerSquadSafety
    {
        internal static bool IsSquadTarget(BotOwner? owner, EnemyInfo? enemy)
        {
            if (owner == null || enemy == null) return false;
            var boss = BossPlayers.GetFollowerByProfileId(owner.ProfileId)?.GetBoss()
                ?? BossPlayers.ResolveBoss(owner.BotFollower?.BossToFollow);
            if (boss == null) return false;
            var id = enemy.ProfileId;
            if (string.IsNullOrEmpty(id)) id = enemy.Person?.ProfileId;
            return IsSquadMember(boss, id);
        }

        internal static bool IsSquadMember(pitAIBossPlayer boss, string? id) =>
            !string.IsNullOrEmpty(id) && (id == boss.realPlayer?.ProfileId ||
                BossPlayers.GetFollowerByProfileId(id)?.GetBoss() == boss);

        // Run after the registry and native group both point at the new squad.
        // Remove only contacts for the joining pair, preserving any other fight.
        internal static void OnFollowerAdded(BotOwner joining, pitAIBossPlayer boss)
        {
            Repair(joining, boss.realPlayer);
            foreach (var follower in BossPlayers.GetFollowersByBoss(boss.realPlayer.ProfileId))
            {
                var member = follower?.GetBot();
                if (member == null || member.IsDead || member.ProfileId == joining.ProfileId) continue;
                Repair(joining, member.GetPlayer);
                Repair(member, joining.GetPlayer);
            }
        }

        private static void Repair(BotOwner owner, Player ally)
        {
            if (ally?.HealthController?.IsAlive != true || string.IsNullOrEmpty(ally.ProfileId)) return;
            try
            {
                string id = ally.ProfileId;
                var memory = owner.Memory;
                if (memory == null) return;
                FollowerContactEnemyRetention.ForgetTarget(owner, id);
                if (FollowerCombatTargetCommitments.IsMissionTarget(owner, id))
                    FollowerCombatTargetCommitments.ClearMission(owner, null, "squadJoined");
                var follower = BossPlayers.GetFollowerByProfileId(owner.ProfileId);
                if (follower != null && follower.TryGetOrderedPushTargetLock(out var locked, out _) && locked == id)
                    follower.ClearOrderedPushTargetLock("squadJoined");

                var goal = memory.GoalEnemy;
                if (goal != null && (goal.ProfileId == id || goal.Person?.ProfileId == id))
                {
                    FollowerFireSafety.Stop(owner);
                    using (FollowerGoalEnemyTracker.Begin("FollowerSquadSafety", "squadJoined"))
                        memory.GoalEnemy = null;
                }

                // Player and BotOwner wrappers for one person can be distinct EFT keys.
                var infos = owner.EnemiesController?.EnemyInfos;
                if (infos != null)
                    foreach (var key in infos.Keys.ToArray())
                        if (key?.ProfileId == id) memory.DeleteInfoAboutEnemy(key);
                FactionHostility.EnsureAlly(owner.BotsGroup, ally);
            }
            catch (Exception ex)
            {
                Logger.LogError($"[SquadSafety] Failed to reconcile {owner.ProfileId} with {ally.ProfileId}: {ex}");
            }
        }
    }
}
