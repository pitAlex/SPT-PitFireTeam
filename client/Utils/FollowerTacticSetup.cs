using System;
using System.Collections.Generic;
using EFT;

namespace pitTeam.Utils
{
    /// <summary>
    /// Brings the tactical data of a follower online.
    ///
    /// EFT 5.0 keeps the per bot tactic in BotOwner.Tactic (BotTacticData). The game calls
    /// BotTacticData.Activate() when it activates a bot it created itself, and that call is
    /// what creates the BotSubTactic every cover decision needs.
    ///
    /// A follower the mod activates by hand never reaches that step, so the sub tactic stays
    /// null. The first cover decision then throws a NullReferenceException inside
    /// FollowerCombatCommon.SetCoverTacticAndGetSearchType, the exception escapes the combat
    /// layer, the brain stops dispatching nodes and the follower neither fights nor follows
    /// any more.
    /// </summary>
    internal static class FollowerTacticSetup
    {
        private const float RetryInterval = 2f;
        private const float LogInterval = 30f;

        private static readonly Dictionary<string, float> NextAttemptAt = new Dictionary<string, float>(StringComparer.Ordinal);
        private static readonly Dictionary<string, float> NextLogAt = new Dictionary<string, float>(StringComparer.Ordinal);

        internal static bool Ensure(BotOwner bot)
        {
            if (bot == null) return false;
            try
            {
                BotTacticData data = bot.Tactic;
                if (data == null) return false;
                if (data.SubTactic != null) return true;

                string id = bot.ProfileId ?? bot.Id.ToString();
                float now = UnityEngine.Time.time;
                if (NextAttemptAt.TryGetValue(id, out float nextAt) && now < nextAt) return false;
                NextAttemptAt[id] = now + RetryInterval;

                data.Activate();
                bool ready = data.SubTactic != null;
                if (NextLogAt.TryGetValue(id, out float logAt) && now < logAt) return ready;
                NextLogAt[id] = now + LogInterval;
                pitTeam.Modules.Logger.LogInfo(
                    $"[FollowerTactic] bot={bot.Profile?.Nickname ?? id} subTacticReady={ready} " +
                    $"tactic={data.Tactic}");
                return ready;
            }
            catch (Exception ex)
            {
                pitTeam.Modules.Logger.LogError("[FollowerTactic] activation failed: " + ex.Message);
                return false;
            }
        }
    }
}
