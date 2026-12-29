using System;
using System.Collections.Generic;
using EFT;

namespace pitTeam.Utils
{
    /// <summary>
    /// Brings the medical handling of a follower online.
    ///
    /// EFT 5.0 keeps the medical items of a bot in BotOwner.Medicine (BotMedecine). Each item
    /// needs the health controller and the list of body parts it may treat, and the game fills
    /// both when it activates the items with BotMedecine.Activate(). The item then uses them in
    /// BotFirstAid.FindDamagedPart() / BotSurgicalKit.FindDamagedPart().
    ///
    /// A follower the mod activates by hand never got that call, so the parts list stayed
    /// empty and every healing attempt threw a NullReferenceException - thousands of times per
    /// raid. The follower was then stuck in the healing node, kneeling on the spot while it
    /// never managed to heal.
    /// </summary>
    internal static class FollowerMedicalSetup
    {
        private const float LogInterval = 60f;

        private static readonly HashSet<string> Activated = new HashSet<string>(StringComparer.Ordinal);
        private static readonly HashSet<string> Reported = new HashSet<string>(StringComparer.Ordinal);
        private static readonly Dictionary<string, float> NextLogAt = new Dictionary<string, float>(StringComparer.Ordinal);

        /// <summary>
        /// Activates the medical items of the follower once.
        /// </summary>
        internal static bool Ensure(BotOwner bot)
        {
            if (bot == null) return false;
            try
            {
                BotMedecine medicine = bot.Medecine;
                if (medicine == null)
                {
                    Log("setup:" + (bot.ProfileId ?? "unknown"),
                        $"[FollowerMedical] bot={bot.Profile?.Nickname ?? "unknown"} hasNoMedicineObject");
                    return false;
                }

                string id = bot.ProfileId ?? bot.Id.ToString();
                if (Activated.Contains(id)) return true;
                Activated.Add(id);

                medicine.Activate();
                bool ready = medicine.FirstAid != null && medicine.SurgicalKit != null && medicine.Stimulators != null;
                Log("setup:" + id, $"[FollowerMedical] bot={bot.Profile?.Nickname ?? id} activated={ready} " +
                        $"firstAid={medicine.FirstAid != null} surgical={medicine.SurgicalKit != null} " +
                        $"stimulators={medicine.Stimulators != null}");
                return ready;
            }
            catch (Exception ex)
            {
                Log("setup:" + (bot.ProfileId ?? "unknown"), "[FollowerMedical] activation failed: " + ex.Message);
                return false;
            }
        }

        /// <summary>
        /// Makes sure a first aid item has the health controller it needs before it looks for a
        /// damaged body part. The call happens right before the native lookup, so a follower
        /// that missed the activation still heals instead of throwing every frame.
        /// </summary>
        internal static void EnsureFirstAid(BotFirstAid firstAid)
        {
            if (firstAid == null) return;
            try
            {
                BotOwner owner = firstAid._owner;
                if (owner == null) return;
                if (firstAid._health == null)
                {
                    firstAid._health = owner.HealthController;
                    Report(owner, "health");
                }
                if (firstAid.parts == null)
                {
                    firstAid.CheckParts();
                    if (firstAid.parts == null) Report(owner, "parts");
                }
            }
            catch (Exception ex)
            {
                Log("unknown", "[FollowerMedical] first aid setup failed: " + ex.Message);
            }
        }

        /// <summary>
        /// The surgical counterpart of <see cref="EnsureFirstAid"/>.
        /// </summary>
        internal static void EnsureSurgicalKit(BotSurgicalKit surgicalKit)
        {
            if (surgicalKit == null) return;
            try
            {
                BotOwner owner = surgicalKit._owner;
                if (owner == null) return;
                if (surgicalKit._health == null)
                {
                    surgicalKit._health = owner.HealthController;
                    Report(owner, "health");
                }
                if (surgicalKit.parts == null)
                {
                    // BotSurgicalKit has no CheckParts of its own; the parts list is filled
                    // when the game activates the medical items.
                    Report(owner, "surgicalParts");
                }
            }
            catch (Exception ex)
            {
                Log("unknown", "[FollowerMedical] surgical kit setup failed: " + ex.Message);
            }
        }

        private static void Report(BotOwner owner, string missing)
        {
            string id = owner?.ProfileId ?? "unknown";
            if (!Reported.Add(id + ":" + missing)) return;
            Log("report:" + id, $"[FollowerMedical] bot={owner?.Profile?.Nickname ?? id} missing={missing}");
        }

        private static void Log(string key, string message)
        {
            try
            {
                float now = UnityEngine.Time.time;
                if (NextLogAt.TryGetValue(key, out float nextAt) && now < nextAt) return;
                NextLogAt[key] = now + LogInterval;
                pitTeam.Modules.Logger.LogInfo(message);
            }
            catch
            {
                // A diagnostic must never break the raid.
            }
        }
    }
}
