using System;
using System.Reflection;
using EFT;
using EFT.Ballistics;
using EFT.HealthSystem;
using HarmonyLib;
using pitTeam.Modules;
using SPTushonka.Reflection.Patching;

namespace pitTeam.Patches
{
    /// <summary>
    /// Prints every hit the local player takes, including who fired it.
    ///
    /// The follower can now take part in a firefight, and the mod only halves friendly fire
    /// instead of blocking it. Without this log there is no way to tell a stray AI round from
    /// a round fired by the player's own teammate.
    /// </summary>
    internal sealed class FollowerPlayerDamageDiagnostics : ModulePatch
    {
        protected override MethodBase GetTargetMethod() => AccessTools.Method(
            typeof(Player), nameof(Player.ApplyDamageInfo),
            new[] { typeof(DamageInfo), typeof(EBodyPart), typeof(EBodyPartColliderType), typeof(float) });

        [PatchPrefix]
        private static void PatchPrefix(Player __instance, DamageInfo damageInfo, EBodyPart bodyPartType)
        {
            try
            {
                if (__instance == null || !ReferenceEquals(__instance, GamePlayerOwner.MyPlayer)) return;
                if (damageInfo.Damage <= 0f) return;

                IPlayer attacker = damageInfo.Player?.iPlayer;
                string nickname = attacker?.Profile?.Nickname ?? "<none>";
                string profileId = attacker?.ProfileId ?? "<none>";
                bool fromFollower = !string.IsNullOrEmpty(profileId) &&
                                   BossPlayers.IsFollowerProfileId(profileId);
                bool fromHuman = attacker != null && !attacker.IsAI;

                bool alive = true;
                try { alive = __instance.HealthController?.IsAlive ?? true; } catch { }

                pitTeam.Modules.Logger.LogInfo(
                    $"[PlayerHit] attacker={nickname} id={profileId} follower={fromFollower} " +
                    $"human={fromHuman} damage={damageInfo.Damage:F1} part={bodyPartType} alive={alive}");
            }
            catch
            {
                // A diagnostic must never interfere with the damage pipeline.
            }
        }
    }
}
