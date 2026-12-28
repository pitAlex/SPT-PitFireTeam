using EFT;
using HarmonyLib;
using SPTushonka.Reflection.Patching;
using System.Reflection;

namespace pitTeam.Patches
{
    /**
     * Patch for exUsec brain to not add player as an enemy because he just killed an Usec (Goons dependent)
     */
    internal class ExUsecBrainHitPatch : ModulePatch
    {
        protected override MethodBase GetTargetMethod()
        {
            return AccessTools.Method(typeof(ExUsecLayersStrategy), nameof(ExUsecLayersStrategy.OnSomeBodyBeingHit));

        }
        [PatchPrefix]
        private static bool PatchPrefix(ExUsecLayersStrategy __instance, EFT.Ballistics.DamageInfo damageinfo, Player victim)
        {
            if (Modules.GameplayModeAddons.RecruitmentFriendship("exUsec") is bool friendly)
                return !(friendly && damageinfo.Player?.iPlayer?.IsYourPlayer == true &&
                    victim?.Profile?.Info?.Settings?.Role != WildSpawnType.exUsec &&
                    !Utils.Props.BossFollowersType.Contains(victim?.Profile?.Info?.Settings?.Role ?? WildSpawnType.assault));
            EFT.IObserverToPlayerBridge player = damageinfo.Player;
            // this is original condition + does player have knight quest
            if (
                player != null && victim != null && victim.Profile.Side == EPlayerSide.Usec &&
                (
                    (player.iPlayer.Profile.Side != EPlayerSide.Usec && Utils.Utils.PlayerHasKnightQuest(player.iPlayer.Profile)) ||
                    (player.iPlayer.Profile.Side == EPlayerSide.Usec && Utils.Utils.FlagGet("pitFireTeam"))
                )
            )
            {
                return false;
            }

            return true;
        }
    }
}
