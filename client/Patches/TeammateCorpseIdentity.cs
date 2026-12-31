using EFT.InventoryLogic;
using Il2CppInterop.Runtime.InteropTypes;
using pitTeam.Modules;

namespace pitTeam.Patches
{
    internal static class TeammateCorpseIdentity
    {
        public static bool IsTeammateCorpseEquipment(InventoryEquipment equipment)
        {
            return IsTeammateCorpseOwner(equipment?.Owner);
        }

        public static bool IsTeammateCorpseOwner(IItemOwner owner)
        {
            var corpseOwner = (owner as Il2CppObjectBase)?.TryCast<CorpseItemController>();
            if (corpseOwner == null)
            {
                return false;
            }

            string profileId = corpseOwner.KilledProfileID;
            return BossPlayers.GetFollowerByProfileId(profileId)?.IsSquadMate == true ||
                   FollowerDeathEscapeResolver.IsFallenSquadmate(profileId);
        }
    }
}
