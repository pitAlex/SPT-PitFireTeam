using System;
using System.Collections.Generic;
using EFT;
using pitTeam.Modules;
using pitTeam.Patches;

namespace pitTeam.Utils
{
    /// <summary>
    /// Checks that a follower is able to fight.
    ///
    /// EFT 5.0 gives a bot its aiming types through AimingManager.SetWeapon(Weapon). A follower
    /// the mod created never received that call, so the aiming manager keeps an empty table and
    /// the current aim never becomes ready. The mod's own fire safety refuses every trigger
    /// pull while the aim is not ready, which makes the follower look like it ignores enemies.
    ///
    /// This helper rebinds the weapon to the aiming manager when the table is empty and prints
    /// the whole combat readiness of the follower so the remaining blockers (no ammunition,
    /// missing aiming animations, no medical supplies) become visible in one line.
    /// </summary>
    internal static class FollowerCombatReadiness
    {
        private const float LogInterval = 2f;

        private static readonly HashSet<string> WeaponBound = new HashSet<string>(StringComparer.Ordinal);
        private static readonly Dictionary<string, float> NextLogAt = new Dictionary<string, float>(StringComparer.Ordinal);

        internal static void Ensure(BotOwner bot)
        {
            if (bot == null) return;
            try
            {
                var firearm = bot.GetPlayer?.HandsController as Player.FirearmController;
                var weapon = firearm?.Weapon ?? bot.WeaponManager?.ShootController?.Item;
                var aiming = bot.AimingManager;

                if (aiming != null && weapon != null && !HasCurrentAim(aiming))
                {
                    string id = bot.ProfileId ?? bot.Id.ToString();
                    if (WeaponBound.Add(id))
                    {
                        aiming.SetWeapon(weapon);
                        pitTeam.Modules.Logger.LogInfo(
                            $"[FollowerAim] bot={bot.Profile?.Nickname ?? id} rebound weapon={weapon.Name} " +
                            $"currentAim={(HasCurrentAim(aiming) ? "ok" : "null")}");
                    }
                }

                Report(bot, firearm, weapon, aiming);
                EnsureMemory(bot);
                EnsureCovers(bot);
                EnsureGroupCovers(bot);
                DumpNativeComparison(bot);
            }
            catch (Exception ex)
            {
                pitTeam.Modules.Logger.LogError("[FollowerAim] readiness check failed: " + ex.Message);
            }
        }

        private static readonly HashSet<string> GroupCoverFixed = new HashSet<string>(StringComparer.Ordinal);

        /// <summary>
        /// Gives the group of the follower its cover master.
        ///
        /// The cover candidates of a bot come from the cover master of its group
        /// (BotsGroup.CoverPointMaster). The game builds that master when the spawner creates
        /// the group; the mod creates the group of its followers itself, so the master is missing
        /// and the cover search returns nothing. The combat layer then keeps the follower in the
        /// "no cover" recovery state and it never decides to attack.
        /// </summary>
        private static void EnsureGroupCovers(BotOwner bot)
        {
            try
            {
                var group = bot.BotsGroup;
                if (group == null) return;
                if (group.CoverPointMaster != null) return;

                string id = bot.ProfileId ?? bot.Id.ToString();
                if (!GroupCoverFixed.Add(id)) return;

                var zone = bot.SpawnBotZone;
                if (zone == null)
                {
                    pitTeam.Modules.Logger.LogError($"[FollowerGroupCover] bot={bot.Profile?.Nickname ?? id} no bot zone");
                    return;
                }

                var master = CoverPointMaster.Create(zone);
                // BotsGroup.CoverPointMaster is read only; the interop exposes the backing
                // field with a setter.
                group._CoverPointMaster_k__BackingField = master;
                int points = -1;
                try { points = master.GetClosePoints(bot.Position, bot, 30f)?.Count ?? -1; } catch { }
                pitTeam.Modules.Logger.LogInfo(
                    $"[FollowerGroupCover] bot={bot.Profile?.Nickname ?? id} zone={zone.name} " +
                    $"master=created closePoints={points}");
            }
            catch (Exception ex)
            {
                pitTeam.Modules.Logger.LogError("[FollowerGroupCover] init failed: " + ex.Message);
            }
        }

        private static readonly HashSet<string> CoversInitialized = new HashSet<string>(StringComparer.Ordinal);

        /// <summary>
        /// Initializes the cover data of the follower.
        ///
        /// The game calls BotCoversData.Init() when it activates a bot it created itself; that
        /// call is what fills the cover points the bot may use. A follower without it finds no
        /// cover at all, so the combat layer keeps it in the recovery state (retreat, regroup,
        /// hold position) instead of ever choosing to attack.
        /// </summary>
        private static void EnsureCovers(BotOwner bot)
        {
            try
            {
                var covers = bot.Covers;
                if (covers == null) return;
                string id = bot.ProfileId ?? bot.Id.ToString();
                if (!CoversInitialized.Add(id)) return;

                covers.Init();
                pitTeam.Modules.Logger.LogInfo(
                    $"[FollowerCovers] bot={bot.Profile?.Nickname ?? id} initialized=true " +
                    $"carePositions={covers.CarePositions()?.Count ?? -1}");
            }
            catch (Exception ex)
            {
                pitTeam.Modules.Logger.LogError("[FollowerCovers] init failed: " + ex.Message);
            }
        }

        private static readonly HashSet<string> MemoryActivated = new HashSet<string>(StringComparer.Ordinal);

        /// <summary>
        /// Activates the memory of the follower.
        ///
        /// EFT 5.0 activates BotOwner.Memory when it activates a bot it created itself. The
        /// memory is what records the enemies a bot knows about: without it the follower never
        /// gets a goal enemy, so the combat layer has nothing to aim at and never decides to
        /// shoot - while following works perfectly, because following needs no memory.
        /// </summary>
        private static void EnsureMemory(BotOwner bot)
        {
            try
            {
                var memory = bot.Memory;
                if (memory == null) return;
                string id = bot.ProfileId ?? bot.Id.ToString();
                if (!MemoryActivated.Add(id)) return;

                memory.Activate();
                pitTeam.Modules.Logger.LogInfo(
                    $"[FollowerMemory] bot={bot.Profile?.Nickname ?? id} activated=true " +
                    $"haveEnemy={memory.HaveEnemy} goalEnemy={memory.GoalEnemy != null} " +
                    $"lastEnemy={memory.LastEnemy != null}");
            }
            catch (Exception ex)
            {
                pitTeam.Modules.Logger.LogError("[FollowerMemory] activation failed: " + ex.Message);
            }
        }

        private static bool nativeDumped;

        /// <summary>
        /// Prints the same readiness fields for a few native AI bots. A follower can only be
        /// judged against a bot the game created itself, so the native rows are the reference.
        /// </summary>
        private static void DumpNativeComparison(BotOwner follower)
        {
            if (nativeDumped) return;
            try
            {
                var bots = BotsControllerPatch.Controller?.BotSpawner?._bots?.BotOwners;
                if (bots == null) return;

                int printed = 0;
                foreach (BotOwner bot in bots)
                {
                    if (bot == null || ReferenceEquals(bot, follower)) continue;
                    if (BossPlayers.IsFollower(bot)) continue;
                    var firearm = bot.GetPlayer?.HandsController as Player.FirearmController;
                    var weapon = firearm?.Weapon ?? bot.WeaponManager?.ShootController?.Item;
                    Report(bot, firearm, weapon, bot.AimingManager);
                    printed++;
                    if (printed >= 3) break;
                }
                if (printed > 0) nativeDumped = true;
            }
            catch
            {
                // The comparison rows are a diagnostic only.
            }
        }

        private static bool HasCurrentAim(AimingManager aiming)
        {
            try
            {
                return aiming.CurrentAiming != null;
            }
            catch
            {
                return false;
            }
        }

        private static void Report(BotOwner bot, Player.FirearmController? firearm,
            EFT.InventoryLogic.Weapon? weapon, AimingManager? aiming)
        {
            try
            {
                string id = bot.ProfileId ?? bot.Id.ToString();
                float now = UnityEngine.Time.time;
                if (NextLogAt.TryGetValue(id, out float nextAt) && now < nextAt) return;
                NextLogAt[id] = now + LogInterval;

                string weaponName = weapon?.Name ?? "<none>";
                int magazine = -1;
                int chamber = -1;
                try { magazine = weapon?.GetCurrentMagazineCount() ?? -1; } catch { }
                try { chamber = weapon?.ChamberAmmoCount ?? -1; } catch { }

                string currentAim = "<null>";
                bool aimReady = false;
                int aimTypes = -1;
                string aimType = "<null>";
                try
                {
                    if (aiming?.CurrentAiming != null)
                    {
                        currentAim = "ok";
                        aimReady = aiming.CurrentAiming.IsReady;
                    }
                    aimTypes = aiming?._aimingTypes?.Count ?? -1;
                    aimType = aiming?._current.ToString() ?? "<null>";
                }
                catch { }

                string aimDevices = "<null>";
                try { aimDevices = firearm?.AimingDevices == null ? "<null>" : firearm.AimingDevices.Length.ToString(); }
                catch { }

                string fireAnimator = "<null>";
                try { fireAnimator = firearm?.FirearmsAnimator == null ? "<null>" : "ok"; }
                catch { }

                int meds = -1;
                bool haveHealWork = false;
                bool haveMedToUse = false;
                try
                {
                    meds = bot.Medecine?.FirstAid?._medsList?.Count ?? -1;
                    haveHealWork = bot.Medecine?.FirstAid?.Have2Do == true;
                    haveMedToUse = bot.Medecine?.FirstAid?.HaveSmth2Use == true;
                }
                catch { }

                bool unsafeFire = FollowerFireSafety.IsUnsafe(bot);
                float pose = bot.Mover?.TargetPose ?? -1f;

                bool haveEnemy = false;
                bool goalEnemy = false;
                bool lastEnemy = false;
                int coverCount = -1;
                bool groupMaster = false;
                int groupPoints = -1;
                try
                {
                    haveEnemy = bot.Memory?.HaveEnemy == true;
                    goalEnemy = bot.Memory?.GoalEnemy != null;
                    lastEnemy = bot.Memory?.LastEnemy != null;
                    coverCount = bot.Covers?.CarePositions()?.Count ?? -1;
                    groupMaster = bot.BotsGroup?.CoverPointMaster != null;
                    groupPoints = bot.BotsGroup?.CoverPointMaster?.GetClosePoints(bot.Position, bot, 30f)?.Count ?? -1;
                }
                catch (Exception ex)
                {
                    groupPoints = -2;
                }

                pitTeam.Modules.Logger.LogInfo(
                    $"[FollowerAim] bot={bot.Profile?.Nickname ?? id} native={!BossPlayers.IsFollower(bot)} " +
                    $"weapon={weaponName} " +
                    $"mag={magazine} chamber={chamber} " +
                    $"aimMgr={(aiming == null ? "null" : "ok")} currentAim={currentAim} aimReady={aimReady} " +
                    $"aimTypes={aimTypes} aimType={aimType} " +
                    $"hands={bot.GetPlayer?.HandsController?.GetType().Name ?? "<null>"} " +
                    $"aimDevices={aimDevices} fireAnim={fireAnimator} " +
                    $"shootData={(bot.ShootData == null ? "null" : "ok")} shooting={bot.ShootData?.Shooting} " +
                    $"fireUnsafe={unsafeFire} " +
                    $"memEnemy={haveEnemy} memGoal={goalEnemy} memLast={lastEnemy} covers={coverCount} " +
                    $"groupMaster={groupMaster} groupPoints={groupPoints} " +
                    $"meds={meds} healWork={haveHealWork} medToUse={haveMedToUse} " +
                    $"pose={pose:F2}");
            }
            catch (Exception ex)
            {
                pitTeam.Modules.Logger.LogError("[FollowerAim] report failed: " + ex.Message);
            }
        }
    }
}
