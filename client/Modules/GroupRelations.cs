using System;
using System.Collections.Generic;
using EFT;
using Il2CppInterop.Runtime;
using Il2CppInterop.Runtime.InteropTypes;
using pitTeam.Components;
using pitTeam.Patches;

namespace pitTeam.Modules
{
    public enum GroupEnemyReason
    {
        Ambient,
        Initial,
        SquadShare,
        Contact,
        Damage,
        Retaliation,
        NativeAggression,
        Btr
    }

    internal static class GroupRelations
    {
        private const string RulePrefix = "pitFireTeam/";
        private static readonly Dictionary<(IntPtr, string), GroupEnemyReason> Enemies = new();
        private static readonly HashSet<(IntPtr, string)> Allies = new();
        private static readonly Dictionary<string, GroupEnemyReason> NativeRules = new(StringComparer.Ordinal);
#if DEBUG
        private static readonly HashSet<(int, int)> LoggedFactionPairs = new();
#endif
        private static IntPtr previousService;
        [ThreadStatic] private static bool readingNative;

        internal static void Reset()
        {
            Enemies.Clear();
            Allies.Clear();
            NativeRules.Clear();
#if DEBUG
            LoggedFactionPairs.Clear();
#endif
            previousService = IntPtr.Zero;
        }

        internal static pitAIBossPlayer? Owner(BotsGroup? group) =>
            group == null ? null : BossPlayers.GetBossByGroup(group.Id);

        internal static BotOwner MemberBot(this BotsGroup group, int index) => group._members[index];

        internal static BotsGroup CreateOwnedGroup(BotOwner bot, BotZone zone, pitAIBossPlayer boss)
        {
            var group = new BotsGroup(zone, bot.BotsController.BotGame, bot,
                bot.BotsController.BotSpawner._deadBodiesController, false);
            group.Side = boss.realPlayer.Side;
            if (group.Side is not (EPlayerSide.Bear or EPlayerSide.Usec)) return group;

            var data = group.BotGroupHostility.InnerHostilityData;
            bool friendly = !Utils.Utils.FlagGet("isBadGuy");
            data.DefaultBearBehaviour = friendly && group.Side == EPlayerSide.Bear
                ? EWarnBehaviour.AlwaysFriends : EWarnBehaviour.AlwaysEnemies;
            data.DefaultUsecBehaviour = friendly && group.Side == EPlayerSide.Usec
                ? EWarnBehaviour.AlwaysFriends : EWarnBehaviour.AlwaysEnemies;
            data.DefaultSavageBehaviour = EWarnBehaviour.AlwaysEnemies;

            var enemies = new Il2CppSystem.Collections.Generic.HashSet<WildSpawnType>();
            foreach (var role in data.EnemiesByDefault)
                if (!Utils.Props.friendlyBotTypes.Contains(role) && role is not (WildSpawnType.pmcBEAR or WildSpawnType.pmcUSEC))
                    enemies.Add(role);
            if (!friendly || group.Side != EPlayerSide.Bear) enemies.Add(WildSpawnType.pmcBEAR);
            if (!friendly || group.Side != EPlayerSide.Usec) enemies.Add(WildSpawnType.pmcUSEC);
            data.EnemiesByDefault = enemies;
            return group;
        }

        private static (IntPtr, string) Key(BotsGroup group, IPlayer player) =>
            (group.Pointer, player.ProfileId);

        internal static GroupEnemyReason Reason(string? rule)
        {
            if (string.IsNullOrEmpty(rule)) return GroupEnemyReason.Ambient;
            if (rule.StartsWith(RulePrefix, StringComparison.Ordinal) &&
                Enum.TryParse(rule.AsSpan(RulePrefix.Length), out GroupEnemyReason reason))
                return reason;
            return NativeRules.TryGetValue(rule, out var native) ? native : GroupEnemyReason.Ambient;
        }

        private static void RememberRule(string name, object rule)
        {
            if (string.IsNullOrEmpty(name) || rule is not Il2CppObjectBase native) return;
            var reason = IL2CPP.il2cpp_class_get_name_(native.ObjectClass) switch
            {
                nameof(ByHitHostilityRule) or nameof(EnemiesByFollowHostilityRule) => GroupEnemyReason.Damage,
                nameof(RevengeHostilityRule) or nameof(PlaceAllEnemyHostilityRule) => GroupEnemyReason.Retaliation,
                nameof(BtrSupportHostilityRule) => GroupEnemyReason.Btr,
                nameof(CallForHelpHostilityRule) or nameof(GifterHostilityRule) or nameof(KhorovodHostilityRule) or
                nameof(KillaTagillaHostilityRule) or nameof(MarkOfUnknownHostilityRule) or nameof(PairLogicHostilityRule) or
                nameof(GetOffGestureHostilityRule) or nameof(PartisanHostilityRulePlayer) or nameof(RevengeZryachiyHostilityRule) or
                nameof(ZryachiyHostilityRule) => GroupEnemyReason.NativeAggression,
                _ => GroupEnemyReason.Initial
            };
            NativeRules[name] = reason;
        }

        private static void RememberRules(BotHostilityService service)
        {
            if (previousService == service.Pointer) return;
            previousService = service.Pointer;
            foreach (var rule in service.hostilityRuleBot)
                RememberRule(rule.Name, rule);
            foreach (var rule in service.hostilityRulePlayer)
                RememberRule(rule.Name, rule);
        }

        private static HostilityEvaluationResult? ReadNative(BotsGroup group, IPlayer person)
        {
            var hostility = group.BotGroupHostility;
            var service = hostility?._botHostilityService;
            var data = hostility?.InnerHostilityData;
            if (service == null || data == null || person?.AIData == null) return null;
            var previous = readingNative;
            readingNative = true;
            try
            {
                return person.IsAI
                    ? person.AIData.BotHostilityData is { } bot ? service.EvaluateHostility(data, bot) : null
                    : person.AIData.PlayerHostilityData is { } player ? service.EvaluateHostility(data, player) : null;
            }
            finally { readingNative = previous; }
        }

        internal static bool IsPlayerEnemy(this BotsGroup group, IPlayer person) =>
            group != null && person != null && (group.IsEnemy(person) ||
                (!group.IsAlly(person) && ReadNative(group, person)?.Hostility == BotHostilityStatus.Enemy));

        // A missing relationship is not proof of friendship. Use EFT's explicit
        // verdict when it has not populated this group's relationship tables yet.
        internal static bool HasFriendlyPolicy(BotsGroup group, IPlayer person) =>
            ReadNative(group, person)?.Hostility is BotHostilityStatus.Ally or BotHostilityStatus.Neutral;

        private static void Apply(BotGroupHostility hostility, IPlayer person, BotHostilityStatus status, string rule)
        {
            hostility.UpdatePlayerHostilityCollection(person, new HostilityEvaluationResult(status, rule));
            if (status == BotHostilityStatus.Enemy && hostility.Enemies.TryGetValue(person, out var info))
                info.LastHostilityRule = rule;
            hostility.OwnedGroupCalcActionNextFrame();
        }

        internal static bool AddEnemy(this BotsGroup group, IPlayer person, GroupEnemyReason reason)
        {
            if (group?.BotGroupHostility == null || group.MembersCount == 0 ||
                person?.HealthController?.IsAlive != true) return false;
            if (group.IsEnemy(person)) return true;
            if (BotGroupAddEnemyPatch.ShouldBlock(group, person, reason)) return false;

            var key = Key(group, person);
            Apply(group.BotGroupHostility, person, BotHostilityStatus.Enemy, RulePrefix + reason);
            if (!group.IsEnemy(person)) return false;

            Allies.Remove(key);
            if (reason != GroupEnemyReason.Initial && reason != GroupEnemyReason.Ambient)
                Enemies[key] = reason;
            return true;
        }

        internal static void AddAlly(this BotsGroup group, IPlayer person)
        {
            if (group?.BotGroupHostility == null || person?.HealthController?.IsAlive != true) return;
            var key = Key(group, person);
            Enemies.Remove(key);
            Allies.Add(key);
            if (!group.IsAlly(person))
                Apply(group.BotGroupHostility, person, BotHostilityStatus.Ally, RulePrefix + "Ally");
        }

        internal static void AddNeutral(this BotsGroup group, IPlayer person)
        {
            if (group?.BotGroupHostility == null || person?.HealthController?.IsAlive != true) return;
            var key = Key(group, person);
            Enemies.Remove(key);
            Allies.Remove(key);
            if (!group.Neutrals.ContainsKey(person))
                Apply(group.BotGroupHostility, person, BotHostilityStatus.Neutral, RulePrefix + "Neutral");
        }

        internal static void RemoveEnemy(this BotsGroup group, IPlayer person)
        {
            if (group == null || person == null || !group.IsEnemy(person)) return;
            if (person.HealthController?.IsAlive == true)
                group.AddNeutral(person);
            else
            {
                var key = Key(group, person);
                Enemies.Remove(key);
                Allies.Remove(key);
                Apply(group.BotGroupHostility, person, BotHostilityStatus.DeadTarget, RulePrefix + "DeadTarget");
            }
        }

        internal static void RemoveAlly(this BotsGroup group, IPlayer person)
        {
            if (group == null || person == null) return;
            Allies.Remove(Key(group, person));
            if (group.IsAlly(person)) group.AddNeutral(person);
        }

        internal static void Evaluate(BotHostilityService service, BotGroupInnerHostilityData data,
            IPlayer? person, ref HostilityEvaluationResult result)
        {
            if (readingNative || BossPlayers.Instance == null || person == null || data == null ||
                result == null || result.Hostility == BotHostilityStatus.DeadTarget) return;
            var group = (data.OwnedGroup as Il2CppObjectBase)?.TryCast<BotsGroup>();
            if (group == null) return;
            var boss = Owner(group);
            var key = Key(group, person);
            if (boss == null && !Allies.Contains(key) && !Enemies.ContainsKey(key) &&
                !person.IsYourPlayer && !BossPlayers.IsFollowerProfileId(person.ProfileId))
            {
                if (result.Hostility != BotHostilityStatus.Enemy &&
                    FactionHostility.IsHostileBotPair(group, person) &&
                    !BotGroupAddEnemyPatch.ShouldBlock(group, person, GroupEnemyReason.Initial))
                {
#if DEBUG
                    var targetGroup = person.AIData.BotOwner.BotsGroup;
                    if (LoggedFactionPairs.Count < 32 && LoggedFactionPairs.Add((group.Id, targetGroup.Id)))
                        Logger.LogInfo($"[FactionHostility] group={group.Id} role={group.InitialBotType} targetGroup={targetGroup.Id} target={person.ProfileId} role={person.Profile.Info.Settings?.Role} previous={result.Hostility} rule={result.Rule} applied=Enemy");
#endif
                    result = new HostilityEvaluationResult(BotHostilityStatus.Enemy, RulePrefix + nameof(GroupEnemyReason.Initial));
                }
                return;
            }
            RememberRules(service);
            var reason = Reason(result.Rule);

            if (boss != null && (person.ProfileId == boss.realPlayer.ProfileId ||
                FollowerGroupHostility.FindBoss(person) == boss))
            {
                result = new HostilityEvaluationResult(BotHostilityStatus.Ally, RulePrefix + "SquadAlly");
                return;
            }

            if (result.Hostility == BotHostilityStatus.Enemy && !group.IsEnemy(person) &&
                BotGroupAddEnemyPatch.ShouldBlock(group, person, reason))
            {
                result = new HostilityEvaluationResult(BotHostilityStatus.Neutral, RulePrefix + "Neutral");
                return;
            }

            if (Enemies.TryGetValue(key, out var carried))
            {
                if (!BotGroupAddEnemyPatch.ShouldBlock(group, person, carried))
                    result = new HostilityEvaluationResult(BotHostilityStatus.Enemy, RulePrefix + carried);
                return;
            }

            if (Allies.Contains(key) && (result.Hostility != BotHostilityStatus.Enemy ||
                !FollowerGroupHostility.IsExplicitHostility(reason)))
            {
                result = new HostilityEvaluationResult(BotHostilityStatus.Ally, RulePrefix + "Ally");
            }
        }
    }
}
