using Comfort.Common;
using EFT;
using pitTeam.Modules;
using UnityEngine;
using UnityEngine.AI;

namespace pitTeam.BigBrain.Actions
{
    // Called only by the peaceful movement owner. A clearance path never queues a request.
    internal sealed class FollowerPlayerClearance
    {
        private const float ApproachRange = 1.45f;
        private const float ApproachWidth = 0.5f;
        private const float SameFloorHeight = 0.5f;
        private const float ProbeInterval = 0.1f;
        private const float ApproachDelay = 0.18f;
        private const float BlockedRetryDelay = 0.75f;
        private const float StepCooldown = 2.75f;
        private const float StepDistance = 1.1f;
        private const float NavSampleRadius = 0.25f;
        private const float MinimumLaneClearance = 0.8f;
        private const float ActorClearance = 0.55f;
        private const float ReachDistance = 0.2f;
        private const float StepSpeed = 0.55f;
        private const float StepTimeout = 2f;
        private const float PassDelay = 0.55f;

        private float nextProbeAt;
        private float approachStartedAt = -1f;
        private float stepEndsAt;
        private float waitUntil;
        private float previousSpeed;
        private AbstractBotPath? stepPath;

        internal bool Update(BotOwner bot, Player? leader)
        {
            if (leader?.HealthController?.IsAlive != true || leader.IsAI)
            {
                Stop(bot);
                return false;
            }

            var mover = bot.Mover;
            if (mover == null) return false;
            float now = Time.time;
            if (stepPath != null)
            {
                AbstractBotPath? currentPath = mover.ActualPathController.CurPath;
                if (currentPath != null && !ReferenceEquals(stepPath, currentPath))
                {
                    // A different movement owner has already replaced the path.
                    stepPath = null;
                    return false;
                }
                if (!CanStep(bot))
                {
                    Stop(bot);
                    return false;
                }
                if (now < stepEndsAt && currentPath != null && mover.HasPathAndNoComplete)
                    return true;

                Stop(bot);
                waitUntil = now + PassDelay;
                return true;
            }
            if (now < waitUntil)
                return CanStep(bot);
            if (now < nextProbeAt)
                return false;

            nextProbeAt = now + ProbeInterval;
            var movement = leader.MovementContext;
            Vector2 input = leader.InputDirection;
            if (movement?.IsGrounded != true || movement.IsAxesIgnored || movement.BlindFire != 0 ||
                input.sqrMagnitude < 0.04f)
            {
                approachStartedAt = -1f;
                return false;
            }

            // The movement animation can report almost zero while input is held against a follower.
            Vector3 direction = movement.PlayerTransform.TransformVector(new Vector3(input.x, 0f, input.y));
            direction.y = 0f;
            direction.Normalize();
            if (!IsBlocking(leader.Position, bot.Position, direction) || !CanStep(bot))
            {
                approachStartedAt = -1f;
                return false;
            }
            if (approachStartedAt < 0f)
                approachStartedAt = now;
            if (now - approachStartedAt < ApproachDelay)
                return false;

            approachStartedAt = -1f;
            nextProbeAt = now + BlockedRetryDelay;
            if (!TryFindStep(bot, leader, direction, out Vector3 point) ||
                !mover.ActualPathFinder.PreStartWay(point, slowAtTheEnd: false, getUpWithCheck: true))
                return false;

            // The NavMesh raycast already verified this single leg. Submit it directly.
            var controller = mover.ActualPathController;
            controller.GoToByWay(new[] { point }, ReachDistance);
            stepPath = controller.CurPath;
            if (stepPath == null) return false;

            stepEndsAt = now + StepTimeout;
            if (mover.Sprinting) mover.Sprint(false, false);
            previousSpeed = mover.DestMoveSpeed;
            mover.SetTargetMoveSpeed(StepSpeed);
            BattleRecorder.RecordPeacefulFollowPath(bot, "playerClearance", point, NavMeshPathStatus.PathComplete, 0);
            return true;
        }

        internal void Stop(BotOwner? bot)
        {
            var mover = bot?.Mover;
            if (stepPath != null && mover != null)
            {
                var currentPath = mover.ActualPathController?.CurPath;
                if (ReferenceEquals(stepPath, currentPath)) bot?.StopMove();
                if ((currentPath == null || ReferenceEquals(stepPath, currentPath)) && mover.DestMoveSpeed == StepSpeed)
                    mover.SetTargetMoveSpeed(previousSpeed);
                nextProbeAt = Time.time + StepCooldown;
            }
            stepPath = null;
            approachStartedAt = -1f;
            waitUntil = 0f;
        }

        private static bool CanStep(BotOwner bot)
        {
            var player = bot.GetPlayer;
            var danger = bot.BewareGrenade?.GrenadeDangerPoint;
            return bot.BotState == EBotState.Active && player?.HealthController?.IsAlive == true &&
                bot.Mover.CurrentState == EBotMoverState.Default && !bot.Mover.Pause && bot.DoorOpener?.Interacting != true &&
                bot.Memory?.HaveEnemy != true && bot.Memory?.IsUnderFire != true && !SainGoalEnemyBridge.HasEnemy(bot) &&
                !(danger?.Grenade != null && Time.time <= danger.EndTime) &&
                !TeammateBackpackInspection.HasActiveOrPendingHealWork(bot) && !TeammateGearSwap.Protects(player) &&
                bot.WeaponManager?.Reload?.Reloading != true && bot.WeaponManager?.Selector?.IsChanging != true &&
                bot.WeaponManager?.Grenades?.ThrowindNow != true &&
                player.MovementContext?.IsGrounded == true && !player.MovementContext.IsInMountedState &&
                !player.MovementContext.IsStationaryWeaponInHands;
        }

        private static bool IsBlocking(Vector3 leaderPosition, Vector3 botPosition, Vector3 direction)
        {
            Vector3 offset = botPosition - leaderPosition;
            if (Mathf.Abs(offset.y) > SameFloorHeight) return false;
            offset.y = 0f;
            float forward = Vector3.Dot(offset, direction);
            return forward >= 0f && offset.sqrMagnitude <= ApproachRange * ApproachRange &&
                (offset - direction * forward).sqrMagnitude <= ApproachWidth * ApproachWidth;
        }

        private static bool TryFindStep(BotOwner bot, Player leader, Vector3 direction, out Vector3 point)
        {
            point = default;
            var world = Singleton<GameWorld>.Instance;
            if (world == null ||
                !NavMesh.SamplePosition(bot.Position, out NavMeshHit origin, NavSampleRadius, NavMesh.AllAreas) ||
                !NavMesh.SamplePosition(leader.Position, out NavMeshHit leaderOrigin, NavSampleRadius, NavMesh.AllAreas) ||
                NavMesh.Raycast(leaderOrigin.position, origin.position, out _, NavMesh.AllAreas))
                return false;

            Vector3 right = Vector3.Cross(Vector3.up, direction);
            // Start with the side the bot is on, so its path takes it farther from the player.
            Vector3 preferred = Vector3.Dot(bot.Position - leader.Position, right) < 0f ? -right : right;
            for (int i = 0; i < 2; i++)
            {
                Vector3 side = i == 0 ? preferred : -preferred;
                float clearance = Vector3.Dot(origin.position - leader.Position, side);
                float step = Mathf.Max(StepDistance, MinimumLaneClearance + NavSampleRadius - clearance);
                if (!NavMesh.SamplePosition(origin.position + side * step, out NavMeshHit hit, NavSampleRadius, NavMesh.AllAreas) ||
                    !IsClearancePoint(leader.Position, origin.position, hit.position, side) ||
                    NavMesh.Raycast(origin.position, hit.position, out _, NavMesh.AllAreas) ||
                    !IsStepUnoccupied(world, bot.GetPlayer, leader, origin.position, hit.position))
                    continue;

                point = hit.position;
                return true;
            }
            return false;
        }

        private static bool IsClearancePoint(Vector3 leader, Vector3 start, Vector3 point, Vector3 side)
        {
            return Mathf.Abs(point.y - start.y) <= NavSampleRadius &&
                Vector3.Dot(point - start, side) >= StepDistance - NavSampleRadius &&
                Vector3.Dot(point - leader, side) >= MinimumLaneClearance;
        }

        private static bool IsStepUnoccupied(GameWorld world, Player bot, Player leader, Vector3 start, Vector3 end)
        {
            Vector3 step = end - start;
            step.y = 0f;
            if (IsActorInStep(leader.Position - start, step)) return false;
            foreach (Player actor in world.AllAlivePlayersList)
            {
                if (actor == null || actor == bot || actor == leader || actor.HealthController?.IsAlive != true)
                    continue;
                if (IsActorInStep(actor.Position - start, step)) return false;
            }
            return true;
        }

        private static bool IsActorInStep(Vector3 offset, Vector3 step)
        {
            if (Mathf.Abs(offset.y) > SameFloorHeight) return false;
            offset.y = 0f;
            float t = Vector3.Dot(offset, step) / step.sqrMagnitude;
            return t > 0f && (offset - step * Mathf.Min(1f, t)).sqrMagnitude < ActorClearance * ActorClearance;
        }
    }
}
