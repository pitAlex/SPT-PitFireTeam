using EFT;
using pitTeam.Modules;
using HarmonyLib;
using SPTushonka.Reflection.Patching;
using System;
using System.Collections.Generic;
using System.Reflection;
using ActiveLayers = Il2CppSystem.Collections.Generic.List<AICoreLayer<BotLogicDecision>>;

namespace pitTeam.Patches
{
    // SAIN can know a propagated hostile enemy while vanilla BigBrain is still running a peaceful layer
    // such as Looting or PatrolFollower. In that state the bot looks "hostile" in memory but never lets
    // SAIN's combat layer take control. This helper only intervenes for non-followers that are already
    // hostile to the player boss or one of our followers.
    internal static class HostilePeacefulLayerInterrupt
    {
        private static readonly Dictionary<Type, Func<object, BotOwner>> BotOwnerGetters = new Dictionary<Type, Func<object, BotOwner>>();

        public static void ForceEndActiveLayer(
            AICoreLayer<BotLogicDecision> layer,
            BotOwner botOwner,
            AICoreActionResult<BotLogicDecision, CoreActionResultParams> currentDecision,
            string reason)
        {
            if (layer == null || botOwner == null)
            {
                return;
            }

            EndStatefulNonCombatAction(botOwner, currentDecision);
            layer.OnEndCurDecisionField?.Invoke(new AICoreActionEnd(reason, true));
        }

        public static bool ShouldSuppressLayerUse(AICoreLayer<BotLogicDecision> layer)
        {
            if (layer == null)
            {
                return false;
            }

            return !IsCombatLayer(layer) && HasHostileBossOrFollowerEnemy(GetBotOwner(layer));
        }

        public static bool HasUsableCombatLayer(ActiveLayers activeLayerList)
        {
            if (activeLayerList == null)
            {
                return false;
            }

            for (int i = 0; i < activeLayerList.Count; i++)
            {
                AICoreLayer<BotLogicDecision> layer = activeLayerList[i];
                if (layer == null || !IsCombatLayer(layer))
                {
                    continue;
                }

                try
                {
                    if (layer.ShallUseNow())
                    {
                        return true;
                    }
                }
                catch
                {
                    // If the combat layer cannot evaluate, do not end the currently running layer into a null update.
                }
            }

            return false;
        }

        public static bool HasHostileBossOrFollowerEnemy(BotOwner botOwner)
        {
            if (botOwner == null || botOwner.IsDead || botOwner.BotState != EBotState.Active)
            {
                return false;
            }

            if (BossPlayers.IsFollower(botOwner))
            {
                return false;
            }

            EFT.BotMemory memory = botOwner.Memory;
            if (memory == null || (!memory.HaveEnemy && memory.IsPeace && !memory.IsUnderFire))
            {
                return false;
            }

            EnemyInfo goalEnemy = botOwner.Memory?.GoalEnemy;
            if (IsLiveBossOrFollower(goalEnemy?.Person))
            {
                return true;
            }

            BotsGroup group = botOwner.BotsGroup;
            if (group?.Enemies == null)
            {
                return false;
            }

            foreach (IPlayer enemy in group.Enemies.Keys)
            {
                if (IsLiveBossOrFollower(enemy))
                {
                    return true;
                }
            }

            return false;
        }

        public static void WakeHostileBot(BotOwner botOwner)
        {
            if (botOwner == null)
            {
                return;
            }

            try
            {
                // SAIN's combat layer uses BotOwner.IsBotActive(), which returns false while vanilla
                // standby is paused/goToSave. Waking standby here is narrower than touching SAIN state.
                BotStandBy standBy = botOwner.StandBy;
                if (standBy != null &&
                    standBy.StandByType != BotStandByType.none &&
                    standBy.StandByType != BotStandByType.active)
                {
                    standBy.Activate();
                }
            }
            catch
            {
                // Standby state is best-effort. If activation fails, leave the vanilla bot state untouched.
            }
        }

        public static BotOwner GetBotOwner(object layer)
        {
            Type type = layer.GetType();
            if (!BotOwnerGetters.TryGetValue(type, out Func<object, BotOwner> getter))
            {
                getter = LootPatrolActiveLayerListPatch.BuildBotOwnerGetter(type);
                BotOwnerGetters[type] = getter;
            }

            return getter?.Invoke(layer);
        }

        private static bool IsLiveBossOrFollower(IPlayer player)
        {
            if (player == null || player.HealthController?.IsAlive != true || string.IsNullOrEmpty(player.ProfileId))
            {
                return false;
            }

            return BossPlayers.IsPlayerBoss(player.ProfileId) ||
                   BossPlayers.IsFollowerProfileId(player.ProfileId);
        }

        private static bool IsCombatLayer(AICoreLayer<BotLogicDecision> layer)
        {
            string name = SafeName(layer);
            Type type = layer?.GetType();
            string typeName = type?.Name ?? string.Empty;
            string namespaceName = type?.Namespace ?? string.Empty;

            return name.IndexOf("Combat", StringComparison.OrdinalIgnoreCase) >= 0 ||
                   typeName.IndexOf("Combat", StringComparison.OrdinalIgnoreCase) >= 0 ||
                   namespaceName.IndexOf(".Combat", StringComparison.OrdinalIgnoreCase) >= 0 ||
                   (namespaceName.IndexOf("SAIN", StringComparison.OrdinalIgnoreCase) >= 0 &&
                    name.IndexOf("Squad", StringComparison.OrdinalIgnoreCase) >= 0);
        }

        private static void EndStatefulNonCombatAction(BotOwner botOwner, AICoreActionResult<BotLogicDecision, CoreActionResultParams> currentDecision)
        {
            if (botOwner == null)
            {
                return;
            }

            switch (currentDecision.Action)
            {
                case BotLogicDecision.simplePatrol:
                case BotLogicDecision.followerPatrol:
                case BotLogicDecision.alternativePatrol:
                case BotLogicDecision.goToLootPointNode:
                case BotLogicDecision.goToPoint:
                case BotLogicDecision.goToCoverPointTactical:
                case BotLogicDecision.botTakeItem:
                case BotLogicDecision.deadBody:
                    try
                    {
                        botOwner.BotRun?.EndMove();
                    }
                    catch
                    {
                        // Best-effort cleanup only. The layer handoff itself is the important part.
                    }

                    try
                    {
                        botOwner.PatrollingData?.LootData?.StopLootCluster();
                    }
                    catch
                    {
                        // Loot/patrol internals are not guaranteed to be initialized for every layer.
                    }
                    break;
            }
        }

        public static string SafeName(AICoreLayer<BotLogicDecision> layer)
        {
            try
            {
                return layer.Name() ?? string.Empty;
            }
            catch
            {
                return string.Empty;
            }
        }
    }

    internal class HostileNonCombatActiveLayerFilterPatch : ModulePatch
    {
        protected override MethodBase GetTargetMethod()
        {
            return AccessTools.Method(typeof(AICoreStrategy<BotLogicDecision>), "Update");
        }

        [PatchPrefix]
        [HarmonyPriority(Priority.First)]
        private static void PatchPrefix(
            AICoreStrategy<BotLogicDecision> __instance,
            AICoreActionResult<BotLogicDecision, CoreActionResultParams> prevResult,
            ref FilterState __state)
        {
            try
            {
                if (__instance == null)
                {
                    return;
                }

                var activeLayerList = __instance._activeLayers;
                if (activeLayerList == null || activeLayerList.Count == 0)
                {
                    return;
                }

                BotOwner botOwner = GetAnyBotOwner(activeLayerList);
                if (!HostilePeacefulLayerInterrupt.HasHostileBossOrFollowerEnemy(botOwner))
                {
                    return;
                }

                HostilePeacefulLayerInterrupt.WakeHostileBot(botOwner);

                if (!HostilePeacefulLayerInterrupt.HasUsableCombatLayer(activeLayerList))
                {
                    return;
                }

                // AICoreStrategy.Update selects the first active layer from List_0.
                // For this single update, hide peaceful layers so an already-hostile bot can fall
                // through to SAIN/vanilla combat. The finalizer restores the list immediately after.
                var activeLayer = __instance.CurLayer;
                FilterState state = null;
                for (int i = activeLayerList.Count - 1; i >= 0; i--)
                {
                    AICoreLayer<BotLogicDecision> layer = activeLayerList[i];
                    if (layer == null || !HostilePeacefulLayerInterrupt.ShouldSuppressLayerUse(layer))
                    {
                        continue;
                    }

                    state ??= __state = new FilterState(activeLayerList);
                    state.Removed.Add(new RemovedLayer(i, layer));
                    activeLayerList.RemoveAt(i);

                    if (layer.Pointer == activeLayer?.Pointer)
                    {
                        HostilePeacefulLayerInterrupt.ForceEndActiveLayer(
                            layer,
                            botOwner,
                            prevResult,
                            "pitFireTeamHostileEnemy");
                    }
                }
            }
            catch (Exception ex)
            {
                Logger.LogError("HostileNonCombatActiveLayerFilterPatch prefix failed");
                Logger.LogError(ex);
            }
        }

        [PatchFinalizer]
        private static Exception PatchFinalizer(Exception __exception, FilterState __state)
        {
            try
            {
                __state?.Restore();
            }
            catch (Exception ex)
            {
                Logger.LogError("HostileNonCombatActiveLayerFilterPatch restore failed");
                Logger.LogError(ex);
            }

            return __exception;
        }

        private static BotOwner GetAnyBotOwner(ActiveLayers activeLayerList)
        {
            for (int i = 0; i < activeLayerList.Count; i++)
            {
                BotOwner botOwner = HostilePeacefulLayerInterrupt.GetBotOwner(activeLayerList[i]);
                if (botOwner != null)
                {
                    return botOwner;
                }
            }

            return null;
        }

        private sealed class FilterState
        {
            private readonly ActiveLayers _list;

            public FilterState(ActiveLayers list)
            {
                _list = list;
            }

            public List<RemovedLayer> Removed { get; } = new List<RemovedLayer>();

            public void Restore()
            {
                for (int i = Removed.Count - 1; i >= 0; i--)
                {
                    RemovedLayer removed = Removed[i];
                    int index = Math.Max(0, Math.Min(removed.Index, _list.Count));
                    if (!_list.Contains(removed.Layer))
                    {
                        _list.Insert(index, removed.Layer);
                    }
                }
            }
        }

        private readonly struct RemovedLayer
        {
            public RemovedLayer(int index, AICoreLayer<BotLogicDecision> layer)
            {
                Index = index;
                Layer = layer;
            }

            public int Index { get; }
            public AICoreLayer<BotLogicDecision> Layer { get; }
        }
    }

    // BigBrain scans active layers every update. Ensure crashed vanilla LootPatrol layer is removed from that list first.
    internal class LootPatrolActiveLayerListPatch : ModulePatch
    {
        protected override MethodBase GetTargetMethod()
        {
            return AccessTools.Method(typeof(AICoreStrategy<BotLogicDecision>), "Update");
        }

        [PatchPrefix]
        [HarmonyPriority(Priority.First)]
        private static void PatchPrefix(AICoreStrategy<BotLogicDecision> __instance)
        {
            try
            {
                var brain = __instance?.TryCast<BaseBrain>();
                if (brain == null || !IsConfirmedFollower(brain._owner)) return;
                var activeLayerList = brain._activeLayers;
                if (activeLayerList == null || activeLayerList.Count == 0) return;

                bool removed = false;
                for (int i = activeLayerList.Count - 1; i >= 0; i--)
                {
                    AICoreLayer<BotLogicDecision> layer = activeLayerList[i];
                    if (layer == null) continue;
                    if (!IsVanillaLootPatrol(layer)) continue;
                    activeLayerList.RemoveAt(i);
                    removed = true;
                }

                if (removed && IsVanillaLootPatrol(brain.CurLayer))
                    brain.CurLayer = null;
            }
            catch (Exception ex)
            {
                Logger.LogError("LootPatrolActiveLayerListPatch failed");
                Logger.LogError(ex);
            }
        }

        private static bool IsVanillaLootPatrol(AICoreLayer<BotLogicDecision> layer)
        {
            if (layer == null) return false;
            if (layer.GetType() == typeof(LootPatrolLayer)) return true;

            string name = string.Empty;
            try
            {
                name = layer.Name() ?? string.Empty;
            }
            catch
            {
                // ignore name failures
            }

            return name.IndexOf("LootPatrol", StringComparison.OrdinalIgnoreCase) >= 0;
        }

        internal static bool IsConfirmedFollower(BotOwner botOwner)
        {
            if (botOwner == null) return false;
            if (botOwner.IsDead || botOwner.BotState != EBotState.Active) return false;
            if (botOwner.BotFollower == null || !botOwner.BotFollower.HaveBoss) return false;
            var boss = BossPlayers.Instance?.GetFollower(botOwner)?.GetBoss();
            return boss != null && botOwner.BotFollower.BossToFollow?.Pointer == boss.Pointer;
        }

        internal static Func<object, BotOwner> BuildBotOwnerGetter(Type layerType)
        {
            if (layerType == null) return null;

            for (Type type = layerType; type != null; type = type.BaseType)
            {
                foreach (FieldInfo field in type.GetFields(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic))
                {
                    if (typeof(BotOwner).IsAssignableFrom(field.FieldType))
                    {
                        return instance => instance == null ? null : field.GetValue(instance) as BotOwner;
                    }
                }

                foreach (PropertyInfo property in type.GetProperties(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic))
                {
                    if (!property.CanRead || property.GetIndexParameters().Length != 0) continue;
                    if (typeof(BotOwner).IsAssignableFrom(property.PropertyType))
                    {
                        return instance => instance == null ? null : property.GetValue(instance, null) as BotOwner;
                    }
                }
            }

            return null;
        }
    }

    // Hard-stop vanilla LootPatrol decision for followers if it still leaks through active-layer filtering.
    internal class LootPatrolDecisionBypassPatch : ModulePatch
    {
        private static Func<object, BotOwner> _botOwnerGetter;
        private static float _nextExceptionLogAt;

        protected override MethodBase GetTargetMethod()
        {
            return AccessTools.Method(typeof(LootPatrolLayer), "GetDecision");
        }

        [PatchPrefix]
        private static bool PatchPrefix(LootPatrolLayer __instance, ref AICoreActionResult<BotLogicDecision, CoreActionResultParams> __result)
        {
            try
            {
                if (__instance == null) return true;

                if (_botOwnerGetter == null)
                {
                    _botOwnerGetter = LootPatrolActiveLayerListPatch.BuildBotOwnerGetter(__instance.GetType());
                }

                BotOwner botOwner = _botOwnerGetter?.Invoke(__instance);
                if (botOwner == null)
                {
                    return true;
                }

                if (!LootPatrolActiveLayerListPatch.IsConfirmedFollower(botOwner)) return true;

                __result = new AICoreActionResult<BotLogicDecision, CoreActionResultParams>(
                    BaseLogicLayerSimple.HoldOrCover(botOwner),
                    "pitFireTeam_skipLootPatrol");
                return false;
            }
            catch (Exception ex)
            {
                Logger.LogError("LootPatrolDecisionBypassPatch failed");
                Logger.LogError(ex);
                return true;
            }
        }

        [PatchFinalizer]
        private static Exception PatchFinalizer(
            LootPatrolLayer __instance,
            Exception __exception,
            ref AICoreActionResult<BotLogicDecision, CoreActionResultParams> __result)
        {
            if (__exception == null) return null;

            BotOwner botOwner = null;
            try
            {
                if (_botOwnerGetter == null && __instance != null)
                {
                    _botOwnerGetter = LootPatrolActiveLayerListPatch.BuildBotOwnerGetter(__instance.GetType());
                }

                botOwner = _botOwnerGetter?.Invoke(__instance);
                __result = new AICoreActionResult<BotLogicDecision, CoreActionResultParams>(
                    botOwner != null ? BaseLogicLayerSimple.HoldOrCover(botOwner) : default,
                    "pitFireTeam_lootPatrol_exception_guard");
            }
            catch
            {
                __result = new AICoreActionResult<BotLogicDecision, CoreActionResultParams>(
                    default,
                    "pitFireTeam_lootPatrol_exception_guard_failed");
            }

            if (UnityEngine.Time.time >= _nextExceptionLogAt)
            {
                _nextExceptionLogAt = UnityEngine.Time.time + 1f;
                Logger.LogError("LootPatrol GetDecision exception suppressed to keep AI update alive");
                Logger.LogError(__exception);
            }

            return null;
        }
    }

    // Prevent followers from being trapped in vanilla AdvAssaultTarget due to stale GoalTarget/ZeroGoalTarget.
    internal class AdvAssaultTargetFollowerGuardPatch : ModulePatch
    {
        private static Func<object, BotOwner> _botOwnerGetter;

        protected override MethodBase GetTargetMethod()
        {
            return AccessTools.Method(typeof(AdvAssaultTargetLayer), "ShallUseNow");
        }

        [PatchPrefix]
        private static bool PatchPrefix(AdvAssaultTargetLayer __instance, ref bool __result)
        {
            if (__instance == null) return true;

            _botOwnerGetter ??= LootPatrolActiveLayerListPatch.BuildBotOwnerGetter(__instance.GetType());
            BotOwner botOwner = _botOwnerGetter?.Invoke(__instance);
            if (!LootPatrolActiveLayerListPatch.IsConfirmedFollower(botOwner))
            {
                return true;
            }

            if (botOwner.Memory?.HaveEnemy != true && botOwner.Memory?.GoalTarget?.HaveMainTarget() == true)
            {
                botOwner.Memory.GoalTarget.Clear();
            }

            __result = false;
            return false;
        }
    }
}
