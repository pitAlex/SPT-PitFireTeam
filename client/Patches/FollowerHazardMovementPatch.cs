using System.Reflection;
using EFT;
using HarmonyLib;
using pitTeam.Modules;
using SPTushonka.Reflection.Patching;
using UnityEngine;

namespace pitTeam.Patches
{
    internal class FollowerHazardMovementPatch : ModulePatch
    {
        protected override MethodBase GetTargetMethod() => AccessTools.Method(
            typeof(MovementContext), nameof(MovementContext.DirectApplyMotion), new[] { typeof(Vector3), typeof(float) });

        [PatchPrefix]
        private static void Prefix(MovementContext __instance, ref Vector3 motion)
        {
            Player player = __instance._player;
            if (!FollowerHazardAvoidance.ShouldStop(player, motion)) return;
            // Keep the route/objective and vertical physics. The next safe motion resumes normally.
            motion.x = 0f;
            motion.z = 0f;
            player.EnableSprint(false);
            player.Move(Vector2.zero);
        }
    }
}
