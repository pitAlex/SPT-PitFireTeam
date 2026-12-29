using System;
using System.Collections.Generic;
using System.Reflection;
using EFT;

namespace pitTeam.Utils
{
    /// <summary>
    /// Activates the subsystems of a follower that the game would have activated with the bot.
    ///
    /// EFT 5.0 hands every bot a set of subsystems (mover, tactic data, memory, cover data,
    /// medical items, aiming manager, shoot data, suppress shooter, ...) and activates them
    /// one by one while the bot goes live. A follower the mod activates by hand misses all of
    /// those steps, and every missing one shows up as a symptom: the mover stays inert, the
    /// combat layer finds no cover, and the suppress shooter never pulls the trigger.
    ///
    /// Instead of discovering them one by one, this sweeps the public properties of BotOwner
    /// and calls the parameterless Activate() of every subsystem that has one. Subsystems
    /// that are handled explicitly elsewhere are skipped.
    /// </summary>
    internal static class FollowerSubsystemActivation
    {
        // Already activated explicitly, or activated by the mod's own brain handling.
        private static readonly HashSet<string> Handled = new HashSet<string>(StringComparer.Ordinal)
        {
            "Mover",
            "Tactic",
            "Medecine",
            "Memory",
            "Covers",
            "Brain",
            "Settings",
        };

        private static readonly HashSet<string> Activated = new HashSet<string>(StringComparer.Ordinal);

        internal static void Ensure(BotOwner bot)
        {
            if (bot == null) return;
            try
            {
                string id = bot.ProfileId ?? bot.Id.ToString();
                if (!Activated.Add(id)) return;

                var report = new List<string>();
                foreach (PropertyInfo property in typeof(BotOwner).GetProperties(BindingFlags.Instance | BindingFlags.Public))
                {
                    if (Handled.Contains(property.Name)) continue;
                    // The interop exposes every field twice: the real property and its
                    // "<Name>k__BackingField" twin. Both return the same object, so the
                    // backing fields would activate everything twice.
                    if (property.Name.IndexOf("k__BackingField", StringComparison.Ordinal) >= 0) continue;
                    if (property.GetIndexParameters().Length > 0) continue;

                    object value;
                    try { value = property.GetValue(bot); }
                    catch { continue; }
                    if (value == null) continue;

                    MethodInfo activate;
                    try
                    {
                        activate = value.GetType().GetMethod("Activate",
                            BindingFlags.Instance | BindingFlags.Public, null, Type.EmptyTypes, null);
                    }
                    catch { continue; }
                    if (activate == null) continue;

                    try
                    {
                        activate.Invoke(value, null);
                        report.Add($"{property.Name}:{value.GetType().Name}");
                    }
                    catch (Exception ex)
                    {
                        report.Add($"{property.Name}:FAILED({ex.GetBaseException().Message})");
                    }
                }

                pitTeam.Modules.Logger.LogInfo(
                    $"[FollowerSubsystems] bot={bot.Profile?.Nickname ?? id} " +
                    $"activated=[{string.Join(",", report)}]");
                EnsurePersonalStats(bot);
            }
            catch (Exception ex)
            {
                pitTeam.Modules.Logger.LogError("[FollowerSubsystems] sweep failed: " + ex.Message);
            }
        }

        private static readonly HashSet<string> StatsInitialized = new HashSet<string>(StringComparer.Ordinal);

        /// <summary>
        /// Initializes the personal statistics of the follower.
        ///
        /// BotPersonalStats is set up with Init(BotOwner, String zone) instead of the
        /// parameterless Activate(), so the subsystem sweep does not reach it. Without the
        /// initialization every shot throws a NullReferenceException inside
        /// BotPersonalStats.ShootToTarget, and the statistics stay empty.
        /// </summary>
        private static void EnsurePersonalStats(BotOwner bot)
        {
            try
            {
                var stats = bot.BotPersonalStats;
                if (stats == null) return;
                string id = bot.ProfileId ?? bot.Id.ToString();
                if (!StatsInitialized.Add(id)) return;

                string zone = bot.SpawnBotZone?.name ?? string.Empty;
                stats.Init(bot, zone);
                stats.Enable(true);
                pitTeam.Modules.Logger.LogInfo(
                    $"[FollowerStats] bot={bot.Profile?.Nickname ?? id} initialized=true zone={zone}");
            }
            catch (Exception ex)
            {
                pitTeam.Modules.Logger.LogError("[FollowerStats] init failed: " + ex.Message);
            }
        }
    }
}
