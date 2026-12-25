using EFT;
using HarmonyLib;
using System;
using System.Collections;
using System.Reflection;
using System.Runtime.CompilerServices;
using UnityEngine;

namespace pitTeam.Modules
{
    /// <summary>
    /// Core-owned access to the external SAIN mod's enemy state. This bridge is reflection-only so
    /// the main plugin remains loadable without SAIN. It can mirror an explicit follower contact
    /// into SAIN and read SAIN's exact retained target/pressure state, but it never grants EFT sight,
    /// aim, or fire permission.
    /// </summary>
    public static partial class SainGoalEnemyBridge
    {
        private static bool sainAccessorResolved;
        private static bool accessorFailureLogged;
        private static MethodInfo? getSainByBotOwnerMethod;
        private static MethodInfo? getSainByProfileMethod;

        private static Type? sainBotType;
        private static PropertyInfo? sainBotHasEnemyProperty;
        private static PropertyInfo? sainBotEnemyControllerProperty;

        private static Type? enemyControllerType;
        private static PropertyInfo? controllerGoalEnemyProperty;
        private static PropertyInfo? controllerVisibleEnemiesProperty;
        private static FieldInfo? controllerGoalEnemyField;
        private static MethodInfo? controllerCheckAddEnemyMethod;
        private static MethodInfo? controllerChooseEnemyMethod;
        private static MethodInfo? controllerGoalEnemySetter;
        private static MethodInfo? controllerSetGoalEnemyMethod;

        private static Type? sainEnemyType;
        private static PropertyInfo? enemyProfileIdProperty;
        private static PropertyInfo? enemyKnownProperty;
        private static PropertyInfo? enemyLastKnownPositionProperty;
        private static PropertyInfo? enemyKnownPlacesProperty;
        private static PropertyInfo? placesLastKnownProperty;
        private static PropertyInfo? placesTimeProperty;
        private static PropertyInfo? placePositionProperty;
        private static PropertyInfo? enemyInfoProperty;
        private static PropertyInfo? enemyLookingAtMeProperty;
        private static MethodInfo? enemyUpdateLastSeenPositionMethod;
        private static readonly ConditionalWeakTable<BotOwner, EnemyLookCache> EnemyLookCaches =
            new ConditionalWeakTable<BotOwner, EnemyLookCache>();

        private sealed class EnemyLookCache
        {
            public EnemyInfo? EnemyInfo;
            public float RefreshAt;
            public bool HasValue;
            public bool LookingAtFollower;
        }

        // Recruitment reads native combat state before a bot becomes a follower. An EFT goal
        // is not required, and this must not select or synchronize a SAIN enemy.
        public static bool HasEnemy(BotOwner owner)
        {
            if (!pitFireTeam.IsSAINInstalled || owner == null)
            {
                return false;
            }

            try
            {
                object? sainBot = TryGetSainBot(owner);
                if (sainBot == null)
                {
                    return false;
                }

                ResolveSainBotAccessors(sainBot.GetType());
                return sainBotHasEnemyProperty?.GetValue(sainBot) is bool hasEnemy && hasEnemy;
            }
            catch (Exception ex)
            {
                LogAccessorFailureOnce(ex);
                return false;
            }
        }

        // Passive social admission only. Never choose, update or synchronize an enemy.
        internal static bool HasVisibleEnemy(BotOwner owner)
        {
            if (owner?.Memory?.GoalEnemy?.IsVisible == true) return true;
            if (owner?.EnemiesController?.EnemyInfos != null)
                foreach (var enemy in owner.EnemiesController.EnemyInfos.Values)
                    if (enemy?.IsVisible == true) return true;
            if (!pitFireTeam.IsSAINInstalled || owner == null) return false;
            try
            {
                object? bot = TryGetSainBot(owner);
                if (bot == null) return false;
                ResolveSainBotAccessors(bot.GetType());
                object? controller = sainBotEnemyControllerProperty?.GetValue(bot);
                if (controller == null) return true;
                ResolveEnemyControllerAccessors(controller.GetType());
                return controllerVisibleEnemiesProperty?.GetValue(controller) is not ICollection visible || visible.Count > 0;
            }
            catch (Exception ex)
            {
                LogAccessorFailureOnce(ex);
                return true; // Unavailable sight state must not authorize social speech.
            }
        }

        // Diagnostics only: read the actual SAIN goal even when it differs from EFT's mirror.
        internal static string DescribeGoalEnemy(BotOwner owner)
        {
            if (!pitFireTeam.IsSAINInstalled) return "sain=absent";
            try
            {
                object? bot = TryGetSainBot(owner);
                if (bot == null) return "sain=unavailable";
                ResolveSainBotAccessors(bot.GetType());
                object? controller = sainBotEnemyControllerProperty?.GetValue(bot);
                if (controller == null) return "sainController=unavailable";
                ResolveEnemyControllerAccessors(controller.GetType());
                object? goal = controllerGoalEnemyProperty?.GetValue(controller) ?? controllerGoalEnemyField?.GetValue(controller);
                if (goal == null) return "sainGoal=none";
                ResolveEnemyAccessors(goal.GetType());
                return $"sainGoal={enemyProfileIdProperty?.GetValue(goal)} sainKnown={enemyKnownProperty?.GetValue(goal)} " +
                       $"sainMirrorMatch={ReferenceEquals(enemyInfoProperty?.GetValue(goal), owner.Memory?.GoalEnemy)}";
            }
            catch
            {
                return "sainGoal=unavailable";
            }
        }

        public static bool TrySyncEnemyState(BotOwner owner, Player enemyPlayer, bool prioritizeAsGoal)
            => TrySyncEnemyState(owner, enemyPlayer, prioritizeAsGoal, enemyPlayer?.Position ?? default, Time.time);

        public static bool TrySyncEnemyState(BotOwner owner, Player enemyPlayer, bool prioritizeAsGoal, Vector3 reportPosition, float observedAt)
        {
            if (!pitFireTeam.IsSAINInstalled ||
                owner == null ||
                enemyPlayer == null ||
                string.IsNullOrEmpty(owner.ProfileId))
            {
                return false;
            }

            try
            {
                object? sainBot = TryGetSainBot(owner);
                if (sainBot == null)
                {
                    return false;
                }

                ResolveSainBotAccessors(sainBot.GetType());
                object? enemyController = sainBotEnemyControllerProperty?.GetValue(sainBot);
                if (enemyController == null)
                {
                    return false;
                }

                ResolveEnemyControllerAccessors(enemyController.GetType());
                if (controllerCheckAddEnemyMethod == null)
                {
                    return false;
                }

                object? sainEnemy = controllerCheckAddEnemyMethod.Invoke(
                    enemyController,
                    new object[] { enemyPlayer });
                if (sainEnemy == null)
                {
                    return false;
                }

                ResolveEnemyAccessors(sainEnemy.GetType());
                if (enemyUpdateLastSeenPositionMethod == null)
                {
                    return false;
                }

                enemyUpdateLastSeenPositionMethod.Invoke(
                    sainEnemy,
                    new object[] { reportPosition, observedAt });

                object? currentGoal = controllerGoalEnemyProperty?.GetValue(enemyController) ??
                                      controllerGoalEnemyField?.GetValue(enemyController);
                if (prioritizeAsGoal || currentGoal == null)
                {
                    SetGoalEnemy(enemyController, sainEnemy);
                }
                else
                {
                    controllerChooseEnemyMethod?.Invoke(enemyController, Array.Empty<object>());
                    currentGoal = controllerGoalEnemyProperty?.GetValue(enemyController) ??
                                  controllerGoalEnemyField?.GetValue(enemyController);
                    if (currentGoal == null)
                    {
                        SetGoalEnemy(enemyController, sainEnemy);
                    }
                }

                return true;
            }
            catch (Exception ex)
            {
                LogAccessorFailureOnce(ex);
                return false;
            }
        }

        public static bool IsEnemyLookingAtFollower(BotOwner owner, EnemyInfo expectedEnemyInfo)
        {
            if (!pitFireTeam.IsSAINInstalled)
            {
                return owner?.IsEnemyLookingAtMe(expectedEnemyInfo) == true;
            }

            if (owner == null || expectedEnemyInfo == null)
            {
                return false;
            }

            EnemyLookCache cache = EnemyLookCaches.GetOrCreateValue(owner);
            if (ReferenceEquals(cache.EnemyInfo, expectedEnemyInfo) && Time.time < cache.RefreshAt)
            {
                return cache.HasValue && cache.LookingAtFollower;
            }

            cache.EnemyInfo = expectedEnemyInfo;
            cache.RefreshAt = Time.time + 0.1f;
            cache.HasValue = TryGetEnemyLookingAtFollower(owner, expectedEnemyInfo, out bool lookingAtFollower);
            cache.LookingAtFollower = lookingAtFollower;
            return cache.HasValue && cache.LookingAtFollower;
        }

        public static bool TryGetEnemyLookingAtFollower(
            BotOwner owner,
            EnemyInfo expectedEnemyInfo,
            out bool lookingAtFollower)
        {
            lookingAtFollower = false;
            try
            {
                if (!TryGetExactSainGoalEnemy(owner, expectedEnemyInfo, out object? sainEnemy) ||
                    enemyLookingAtMeProperty?.GetValue(sainEnemy) is not bool result)
                {
                    return false;
                }

                lookingAtFollower = result;
                return true;
            }
            catch (Exception ex)
            {
                LogAccessorFailureOnce(ex);
                return false;
            }
        }

        public static bool TryGetTrackingReport(BotOwner owner, EnemyInfo enemy, out Vector3 position, out float observedAt)
        {
            position = default; observedAt = -1f;
            if (!pitFireTeam.IsSAINInstalled) return false;
            try
            {
                if (!TryGetExactSainGoalEnemy(owner, enemy, out var native)) return false;
                var places = enemyKnownPlacesProperty?.GetValue(native);
                if (places == null) return false;
                placesLastKnownProperty ??= AccessTools.Property(places.GetType(), "LastKnownPlace");
                placesTimeProperty ??= AccessTools.Property(places.GetType(), "TimeLastKnownUpdated");
                var place = placesLastKnownProperty?.GetValue(places);
                if (place == null || placesTimeProperty?.GetValue(places) is not float time) return false;
                placePositionProperty ??= AccessTools.Property(place.GetType(), "Position");
                if (placePositionProperty?.GetValue(place) is not Vector3 point || !IsFinite(point)) return false;
                position = point; observedAt = time;
                return true;
            }
            catch (Exception ex) { LogAccessorFailureOnce(ex); return false; }
        }

        public static bool TryGetRetainedSameGoalEnemy(
            BotOwner owner,
            EnemyInfo expectedEnemyInfo,
            out Vector3 lastKnownPosition)
        {
            lastKnownPosition = Vector3.zero;
            string? expectedProfileId = expectedEnemyInfo?.ProfileId;
            if (!pitFireTeam.IsSAINInstalled ||
                owner == null ||
                expectedEnemyInfo == null ||
                string.IsNullOrEmpty(expectedProfileId))
            {
                return false;
            }

            try
            {
                if (!TryGetExactSainGoalEnemy(owner, expectedEnemyInfo, out object? sainEnemy))
                {
                    return false;
                }

                object? lastKnownPositionValue = enemyLastKnownPositionProperty?.GetValue(sainEnemy);
                if (enemyKnownProperty?.GetValue(sainEnemy) is not bool enemyKnown ||
                    !enemyKnown ||
                    lastKnownPositionValue is not Vector3 retainedPosition ||
                    !IsFinite(retainedPosition))
                {
                    return false;
                }

                lastKnownPosition = retainedPosition;
                return true;
            }
            catch (Exception ex)
            {
                LogAccessorFailureOnce(ex);
                lastKnownPosition = Vector3.zero;
                return false;
            }
        }

        private static bool TryGetExactSainGoalEnemy(
            BotOwner owner,
            EnemyInfo expectedEnemyInfo,
            out object? sainEnemy)
        {
            sainEnemy = null;
            string? expectedProfileId = expectedEnemyInfo?.ProfileId;
            if (!pitFireTeam.IsSAINInstalled ||
                owner == null ||
                expectedEnemyInfo == null ||
                string.IsNullOrEmpty(expectedProfileId))
            {
                return false;
            }

            object? sainBot = TryGetSainBot(owner);
            if (sainBot == null)
            {
                return false;
            }

            ResolveSainBotAccessors(sainBot.GetType());
            if (sainBotHasEnemyProperty?.GetValue(sainBot) is not bool hasEnemy || !hasEnemy)
            {
                return false;
            }

            object? enemyController = sainBotEnemyControllerProperty?.GetValue(sainBot);
            if (enemyController == null)
            {
                return false;
            }

            ResolveEnemyControllerAccessors(enemyController.GetType());
            sainEnemy = controllerGoalEnemyProperty?.GetValue(enemyController) ??
                        controllerGoalEnemyField?.GetValue(enemyController);
            if (sainEnemy == null)
            {
                return false;
            }

            ResolveEnemyAccessors(sainEnemy.GetType());
            string? profileId = enemyProfileIdProperty?.GetValue(sainEnemy) as string;
            EnemyInfo? enemyInfo = enemyInfoProperty?.GetValue(sainEnemy) as EnemyInfo;
            return string.Equals(profileId, expectedProfileId, StringComparison.Ordinal) &&
                   ReferenceEquals(enemyInfo, expectedEnemyInfo) &&
                   string.Equals(enemyInfo.ProfileId, expectedProfileId, StringComparison.Ordinal) &&
                   enemyInfo.Person?.HealthController?.IsAlive == true;
        }

        private static bool IsFinite(Vector3 value)
        {
            return !float.IsNaN(value.x) && !float.IsInfinity(value.x) &&
                   !float.IsNaN(value.y) && !float.IsInfinity(value.y) &&
                   !float.IsNaN(value.z) && !float.IsInfinity(value.z);
        }

        private static object? TryGetSainBot(BotOwner owner)
        {
            ResolveSainAccessor();
            if (getSainByBotOwnerMethod != null)
            {
                return getSainByBotOwnerMethod.Invoke(null, new object[] { owner });
            }

            if (getSainByProfileMethod == null || string.IsNullOrEmpty(owner.ProfileId))
            {
                return null;
            }

            object?[] arguments = { owner.ProfileId, null };
            bool found = getSainByProfileMethod.Invoke(null, arguments) is bool result && result;
            return found ? arguments[1] : null;
        }

        private static void ResolveSainAccessor()
        {
            if (sainAccessorResolved)
            {
                return;
            }

            sainAccessorResolved = true;
            Type? sainEnableType = FindSainEnableType();
            if (sainEnableType == null)
            {
                return;
            }

            foreach (MethodInfo method in sainEnableType.GetMethods(
                         BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static))
            {
                if (!string.Equals(method.Name, "GetSAIN", StringComparison.Ordinal))
                {
                    continue;
                }

                ParameterInfo[] parameters = method.GetParameters();
                if (parameters.Length == 1 && parameters[0].ParameterType == typeof(BotOwner))
                {
                    getSainByBotOwnerMethod = method;
                }
                else if (parameters.Length == 2 &&
                         parameters[0].ParameterType == typeof(string) &&
                         parameters[1].IsOut)
                {
                    getSainByProfileMethod = method;
                }
            }
        }

        internal static Type? FindSainEnableType() =>
            Type.GetType("SAIN.SAINEnableClass, SAIN") ?? Type.GetType("SAIN.Plugin.SAINEnableClass, SAIN");

        private static void ResolveSainBotAccessors(Type runtimeType)
        {
            if (sainBotType == runtimeType)
            {
                return;
            }

            sainBotType = runtimeType;
            sainBotHasEnemyProperty = AccessTools.Property(runtimeType, "HasEnemy");
            sainBotEnemyControllerProperty = AccessTools.Property(runtimeType, "EnemyController");
        }

        private static void ResolveEnemyControllerAccessors(Type runtimeType)
        {
            if (enemyControllerType == runtimeType)
            {
                return;
            }

            enemyControllerType = runtimeType;
            controllerGoalEnemyProperty = AccessTools.Property(runtimeType, "GoalEnemy");
            controllerVisibleEnemiesProperty = AccessTools.Property(runtimeType, "VisibleEnemies");
            controllerGoalEnemyField = AccessTools.Field(runtimeType, "_goalEnemy");
            controllerCheckAddEnemyMethod = AccessTools.Method(
                runtimeType,
                "CheckAddEnemy",
                new[] { typeof(IPlayer) });
            controllerChooseEnemyMethod = AccessTools.Method(runtimeType, "ChooseEnemy", Type.EmptyTypes);
            controllerGoalEnemySetter = AccessTools.PropertySetter(runtimeType, "GoalEnemy");
            controllerSetGoalEnemyMethod = AccessTools.Method(
                runtimeType,
                "setGoalEnemy",
                new[] { typeof(EnemyInfo) });
        }

        private static void ResolveEnemyAccessors(Type runtimeType)
        {
            if (sainEnemyType == runtimeType)
            {
                return;
            }

            sainEnemyType = runtimeType;
            enemyProfileIdProperty = AccessTools.Property(runtimeType, "EnemyProfileId");
            enemyKnownProperty = AccessTools.Property(runtimeType, "EnemyKnown");
            enemyLastKnownPositionProperty = AccessTools.Property(runtimeType, "LastKnownPosition");
            enemyKnownPlacesProperty = AccessTools.Property(runtimeType, "KnownPlaces");
            enemyInfoProperty = AccessTools.Property(runtimeType, "EnemyInfo");
            enemyLookingAtMeProperty = AccessTools.Property(runtimeType, "EnemyLookingAtMe");
            enemyUpdateLastSeenPositionMethod = AccessTools.Method(
                runtimeType,
                "UpdateLastSeenPosition",
                new[] { typeof(Vector3), typeof(float) });
        }

        private static void SetGoalEnemy(object enemyController, object sainEnemy)
        {
            controllerGoalEnemySetter?.Invoke(enemyController, new[] { sainEnemy });
            if (enemyInfoProperty?.GetValue(sainEnemy) is EnemyInfo enemyInfo)
            {
                controllerSetGoalEnemyMethod?.Invoke(enemyController, new object[] { enemyInfo });
            }
        }

        private static void LogAccessorFailureOnce(Exception exception)
        {
            if (accessorFailureLogged)
            {
                return;
            }

            accessorFailureLogged = true;
            pitFireTeam.Log.LogWarning($"[SAIN] Failed to access follower enemy state: {exception.GetBaseException().Message}");
        }
    }
}
