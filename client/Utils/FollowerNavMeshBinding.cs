using System;
using EFT;

namespace pitTeam.Utils
{
    /// <summary>
    /// Keeps the navmesh voxel of a follower in sync with the bot.
    ///
    /// EFT 5.0 hands a bot the voxel it currently stands in twice: the personal voxel
    /// cache keeps it in BotVoxelesPersonalData.CurVoxel and the mover keeps its own copy
    /// in BotMover._lastVoxel. The game refreshes both when a bot walks into a new voxel.
    ///
    /// A follower the mod creates on its own never walks into a voxel on its own, so both
    /// references stay null. BotMover.SetPosition then throws a NullReferenceException
    /// while it tries to place the bot on the navmesh - every frame, from
    /// BotOwner.UpdateManual - and the follower never actually takes a step.
    ///
    /// Binding the voxel the follower stands in is exactly what the game does for its own
    /// bots, so it is safe to repeat whenever the bot was moved by something else.
    /// </summary>
    internal static class FollowerNavMeshBinding
    {
        internal static bool Ensure(BotOwner bot)
        {
            if (bot == null) return false;
            try
            {
                BotMover mover = bot.Mover;
                BotVoxelesPersonalData voxels = bot.VoxelesPersonalData;
                if (mover == null || voxels == null) return false;

                NavGraphVoxelSimple voxel = voxels.CurVoxel;
                if (voxel == null)
                {
                    // The follower may stand slightly off the navmesh (it was placed by the
                    // mod, not by the spawner), so the lookup is best effort.
                    voxel = voxels.GetVoxelSafe(bot.Position, false);
                    if (voxel == null) return false;
                    voxels.SetCurrectVoxel(voxel);
                }

                if (mover._lastVoxel == null) mover.SetMyVoxel(voxel);
                return mover._lastVoxel != null;
            }
            catch
            {
                return false;
            }
        }
    }
}
