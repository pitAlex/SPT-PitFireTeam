using EFT;
using pitTeam.Components;
using pitTeam.Patches;
using System;

namespace pitTeam.Modules
{
    public static class FollowerTalkFrequencyGate
    {
        private static readonly Random Random = new Random();

        public static bool ShouldBlockTalk(BotOwner owner, EPhraseTrigger phrase)
        {
            // Only filter optional chatter. Contact, noise, injury, reload and
            // command responses retain their own priority and cooldowns.
            bool mumble = phrase == EPhraseTrigger.MumblePhrase || phrase == EPhraseTrigger.OnMutter;
            if (!mumble && phrase != EPhraseTrigger.OnFight) return false;
            if (owner == null || !BossPlayers.IsFollower(owner))
            {
                return false;
            }

            if (mumble && owner.Memory?.HaveEnemy != true)
            {
                // A scripted Ready greeting can use a mumble on a boss voice pack.
                // EFT may resolve MumblePhrase to OnMutter before Player.Say.
                if (FollowerForcedPhraseGate.TryGetArmedPhrase(owner, out var armed))
                    return armed != EPhraseTrigger.MumblePhrase && armed != EPhraseTrigger.OnMutter;

                bool enabled = pitFireTeam.peaceMumbling.Value;
                int chance = pitFireTeam.botTalk.Value;
                bool blocked = !enabled || owner.BotTalk?.IsSilenced == true ||
                    ShouldBlockForConfiguredFrequency(chance);
                Logger.LogInfo($"[PeaceMumbling] follower='{owner.Profile?.Nickname}' phrase={phrase} enabled={enabled} chance={chance} allowed={!blocked}");
                return blocked;
            }

            // Allied bosses keep their native combat chatter without the follower percentage roll.
            if (owner.Profile?.Info?.Settings != null &&
                Utils.Props.BossFollowersType.Contains(owner.Profile.Info.Settings.Role))
            {
                return false;
            }

            return ShouldBlockForConfiguredFrequency(pitFireTeam.botTalk.Value);
        }

        private static bool ShouldBlockForConfiguredFrequency(int freq)
        {
            if (freq <= 0)
            {
                return true;
            }

            if (freq >= 100)
            {
                return false;
            }

            lock (Random)
            {
                return Random.Next(1, 101) > freq;
            }
        }
    }
}
