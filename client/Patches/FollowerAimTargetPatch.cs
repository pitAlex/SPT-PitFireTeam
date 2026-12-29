using EFT;
using HarmonyLib;
using pitTeam.Modules;
using SPTushonka.Reflection.Patching;
using System;
using System.Linq.Expressions;
using System.Reflection;
using UnityEngine;

namespace pitTeam.Patches
{
    /// <summary>
    /// Lets EFT or SAIN choose the native visible part first, then gives follower Precision one
    /// bounded opportunity to promote a non-head choice to a verified head lane.
    /// </summary>
    internal sealed class FollowerAimTargetPatch : ModulePatch
    {
        protected override MethodBase GetTargetMethod()
        {
            return AccessTools.Method(typeof(EnemyInfo), nameof(EnemyInfo.GetVisiblePartToShoot));
        }

        [PatchPostfix]
        [HarmonyPriority(Priority.Last)]
        private static void PatchPostfix(EnemyInfo __instance, ref Vector3 __result)
        {
            try
            {
                EnemyPart? nativePart = __instance.LastPartToShoot;
                bool nativeSelectedHead = nativePart?.BodyPartType == BodyPartType.head;
                if (FollowerAimTargetPolicy.TryEnhanceFollowerShootPoint(
                        __instance,
                        __result,
                        nativeSelectedHead,
                        nativePart,
                        out Vector3 enhancedPoint))
                {
                    __result = enhancedPoint;
                }
            }
            catch
            {
                // Fail open: retain the point already selected by EFT/SAIN.
            }
        }
    }

}
