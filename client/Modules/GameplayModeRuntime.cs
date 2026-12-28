using System.Text.Json.Nodes;
using System.Text.Json;
using pitTeam.Utils;
using BepInEx.Configuration;
using SPTushonka.Common.Http;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using UnityEngine;

namespace pitTeam.Modules
{
    public enum GameplayMode { GunsForHire, Allegiance }

    internal static class GameplayModeRuntime
    {
        private static readonly SemaphoreSlim SyncGate = new SemaphoreSlim(1, 1);
        private static readonly List<Task> PendingRosterRequests = new List<Task>();

        internal static Task RunRosterRequest(Action send)
        {
            lock (PendingRosterRequests)
            {
                PendingRosterRequests.RemoveAll(task => task.IsCompleted);
                Task task = Task.Run(send);
                PendingRosterRequests.Add(task);
                return task;
            }
        }

        private static async Task WaitForRosterRequestsAsync()
        {
            Task pending;
            lock (PendingRosterRequests) pending = Task.WhenAll(PendingRosterRequests.ToArray());
            pending = Task.WhenAll(pending, FollowerInsuranceRaidReports.WaitForPendingReportsAsync());
            if (await Task.WhenAny(pending, Task.Delay(TimeSpan.FromSeconds(30))) != pending)
                throw new TimeoutException("Post-raid roster requests are still pending.");
            await pending;
        }
        private static ConfigFile config;
        private static ConfigEntry<string> modeEntry;
        private static Dictionary<ConfigEntryBase, object> lockedValues;
        public static GameplayMode Current { get; private set; }
        public static bool IsAllegiance => Current == GameplayMode.Allegiance;
        public static bool IsGoingRogueActive => IsAllegiance && GameplayModeAddons.HasExtension(GameplayMode.Allegiance);
        public static bool IsApplying { get; private set; }
        public static bool IsSwitching { get; private set; }
        private static string SnapshotPath => config.ConfigFilePath + ".guns-for-hire.json";

        internal sealed class SavedValue
        {
            public string Section;
            public string Key;
            public string Value;
        }

        private sealed class ModeRejectedException : InvalidOperationException
        {
            public ModeRejectedException(string message) : base(message) { }
        }

        private static async Task<bool> IsServerExtensionAvailableAsync()
        {
            string response = await Task.Run(() => RequestHandler.GetJson("/singleplayer/pitfireteam/gameplay-mode"));
            JsonNode root = JsonNode.Parse(response);
            return (bool?)((root["data"] ?? root)["goingRogueAvailable"]) == true;
        }

        public static void Initialize(ConfigFile settings)
        {
            config = settings;
            modeEntry = config.Bind("", "00 GameplayMode", GameplayMode.GunsForHire.ToString(),
                new ConfigDescription(pitFireTeam.GetSocialUiText("SquadControlModeTab"), null,
                    new ConfigurationManagerAttributes { Browsable = false }));
            Current = Enum.TryParse(pitTeam.Shared.GameplayModePolicy.Normalize(modeEntry.Value), out GameplayMode parsed) &&
                Enum.IsDefined(typeof(GameplayMode), parsed) ? parsed : GameplayMode.GunsForHire;
            modeEntry.Value = Current.ToString();
            lockedValues = new Dictionary<ConfigEntryBase, object>
            {
                [pitFireTeam.badGuy] = false,
                [pitFireTeam.pitFireTeamFLAG] = false,
                [pitFireTeam.enemyTracking] = EnemyTrackingMode.Realistic,
                [pitFireTeam.pickupEnabled] = true,
                [pitFireTeam.tieredPickup] = true,
                [pitFireTeam.maximumPickup] = 2,
                [pitFireTeam.recruitPickup] = true,
                [pitFireTeam.teamEscape] = true,
                [pitFireTeam.teamEscapeUseAnyExtract] = false
            };
            modeEntry.SettingChanged -= RejectUncoordinatedModeChange;
            modeEntry.SettingChanged += RejectUncoordinatedModeChange;
            if (IsAllegiance)
            {
                // Older builds persisted forced values; a missing original snapshot
                // still cannot be recreated safely from the current cfg.
                if (!File.Exists(SnapshotPath))
                    pitFireTeam.Log.LogError("Guns for Hire snapshot is missing; mode restoration is unavailable until it is recovered.");
            }
        }

        public static bool IsLocked(ConfigEntryBase entry) => IsAllegiance && entry != null && lockedValues?.ContainsKey(entry) == true;

        internal static bool IsSettingUnavailableInCurrentMode(ConfigEntryBase entry) =>
            entry != null && (IsLocked(entry) || (entry == pitFireTeam.friendlyScavEncounters && !IsAllegiance));

        // Config entries are saved preferences. Gameplay and UI read the active
        // policy here, so editing/reloading the cfg cannot change Allegiance rules.
        internal static object GetEffectiveValue(ConfigEntryBase entry) =>
            IsLocked(entry) ? lockedValues[entry] : entry?.BoxedValue;

        internal static T GetEffectiveValue<T>(ConfigEntry<T> entry, T fallback = default(T)) =>
            entry == null ? fallback : (T)GetEffectiveValue((ConfigEntryBase)entry);

        private static void RejectUncoordinatedModeChange(object sender, EventArgs args)
        {
            if (!IsApplying && modeEntry.Value != Current.ToString()) Apply(() => modeEntry.Value = Current.ToString());
        }

        private static bool IsModeSnapshotEntry(ConfigEntryBase entry) =>
            // Use the fixed-value policy regardless of the currently active mode.
            // Everything outside it is shared, including entries in older snapshots.
            entry != null && lockedValues?.ContainsKey(entry) == true;

        private static List<SavedValue> Capture() => config
            // Shared preferences never participate in mode-specific restoration.
            .Where(pair => IsModeSnapshotEntry(pair.Value))
            .Select(pair => new SavedValue { Section = pair.Key.Section, Key = pair.Key.Key, Value = pair.Value.GetSerializedValue() }).ToList();

        private static List<SavedValue> ReadSnapshot()
        {
            var values = GameJson.Deserialize<List<SavedValue>>(File.ReadAllText(SnapshotPath));
            if (values == null || values.Count == 0) throw new InvalidDataException("Empty Guns for Hire settings snapshot.");
            // Validate every known value before applying any of them.
            foreach (var value in values)
            {
                var definition = new ConfigDefinition(value.Section, value.Key);
                if (config.ContainsKey(definition) && IsModeSnapshotEntry(config[definition]))
                    TomlTypeConverter.ConvertToValue(value.Value, config[definition].SettingType);
            }
            return values;
        }

        private static void Restore(IEnumerable<SavedValue> values)
        {
            foreach (var value in values)
            {
                var definition = new ConfigDefinition(value.Section, value.Key);
                if (config.ContainsKey(definition) && IsModeSnapshotEntry(config[definition]))
                    config[definition].SetSerializedValue(value.Value);
            }
        }

        private static void SaveSnapshot(List<SavedValue> values)
        {
            string temporary = SnapshotPath + ".tmp";
            File.WriteAllText(temporary, GameJson.Serialize(values, new JsonSerializerOptions(GameJson.Options) { WriteIndented = true }));
            if (File.Exists(SnapshotPath)) File.Replace(temporary, SnapshotPath, null);
            else File.Move(temporary, SnapshotPath);
        }

        private static void Apply(Action action)
        {
            bool previousApplying = IsApplying;
            bool previousSave = config.SaveOnConfigSet;
            IsApplying = true;
            config.SaveOnConfigSet = false;
            try { action(); config.Save(); }
            finally { config.SaveOnConfigSet = previousSave; IsApplying = previousApplying; }
        }

        public static async Task ChangeAsync(GameplayMode next)
        {
            if (!GameplayModeAddons.IsAvailable(next)) throw new InvalidOperationException("Gameplay mode addon is unavailable.");
            if (IsSwitching || next == Current) return;
            if (Components.SquadControlMenuUi.IsGameRaidActive()) throw new InvalidOperationException("Cannot change gameplay mode during a raid.");
            IsSwitching = true;
            await SyncGate.WaitAsync();
            GameplayMode previous = Current;
            List<SavedValue> before = null;
            bool refreshSession = false;
            try
            {
                await WaitForRosterRequestsAsync();
                before = Capture();
                var restored = next == GameplayMode.GunsForHire ? ReadSnapshot() : before;
                if (previous == GameplayMode.GunsForHire && next != GameplayMode.GunsForHire) SaveSnapshot(before);
                Apply(() =>
                {
                    Current = next;
                    if (!IsAllegiance) Restore(restored);
                    modeEntry.Value = Current.ToString();
                });
                try { await SendSettingsAsync(); }
                catch (ModeRejectedException) { throw; }
                catch
                {
                    // A lost HTTP response may follow a committed server switch. Query before rolling back.
                    string response = await Task.Run(() => RequestHandler.GetJson("/singleplayer/pitfireteam/gameplay-mode"));
                    JsonNode root = JsonNode.Parse(response);
                    string actual = (root["data"] ?? root)["gameplayMode"]?.ToString();
                    if (!string.Equals(actual, Current.ToString(), StringComparison.Ordinal)) throw;
                }
                refreshSession = GameplayModeAddons.HasSessionRefresh &&
                    await IsServerExtensionAvailableAsync();
                if (refreshSession) await GameplayModeAddons.RefreshSessionAsync();
                await FriendlyEncounterPenaltyRuntime.ReloadAsync();
            }
            catch
            {
                if (before != null)
                {
                    Apply(() => { Current = previous; Restore(before); modeEntry.Value = previous.ToString(); });
                    // Reconcile an ambiguous lost response with the restored client state.
                    try { await SendSettingsAsync(); if (refreshSession) await GameplayModeAddons.RefreshSessionAsync(); }
                    catch (Exception ex) { pitFireTeam.Log.LogError("Mode rollback synchronization failed: " + ex); }
                }
                throw;
            }
            finally { SyncGate.Release(); IsSwitching = false; }
        }

        public static async Task SynchronizeAsync()
        {
            if (IsApplying || IsSwitching || config == null) return;
            if (!GameplayModeAddons.IsAvailable(Current))
            {
                await ChangeAsync(GameplayMode.GunsForHire);
                return;
            }
            await SyncGate.WaitAsync();
            try { await SendSettingsAsync(); await FriendlyEncounterPenaltyRuntime.ReloadAsync(); }
            finally { SyncGate.Release(); }
        }

        private static Task SendSettingsAsync()
        {
            string body = GameJson.Serialize(new
            {
                gameplayMode = Current.ToString(),
                pmcArmbands = pitFireTeam.pmcArmbands.Value,
                loadoutManagementMode = GetEffectiveValue(pitFireTeam.loadoutManagementMode).ToString(),
                restrictedGearMaintenance = GetEffectiveValue(pitFireTeam.restrictedGearMaintenance, false)
            });
            return Task.Run(() =>
            {
                var response = JsonNode.Parse(RequestHandler.PostJson("/singleplayer/pitfireteam/settings", body));
                if (response["err"]?.GetValue<int>() != 0) throw new ModeRejectedException(response["errmsg"]?.ToString() ?? "Mode synchronization failed.");
            });
        }
    }
}
