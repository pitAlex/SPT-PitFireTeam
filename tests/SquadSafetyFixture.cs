// Simulate distinct EFT keys, the live group roster and a clear muzzle lane.
namespace EFT
{
    using System.Collections.Generic;
    public class IPlayer
    {
        public string ProfileId, GroupId;
        public IPlayer HealthController => this;
        public bool IsAlive = true;
    }
    public class Player : IPlayer
    {
        public object HandsController;
        public class FirearmController { public object CurrentFireport; }
    }
    public class EnemyInfo { public string ProfileId; public Player Person; }
    public class BotMemory
    {
        public BotOwner Owner;
        public EnemyInfo GoalEnemy;
        public void DeleteInfoAboutEnemy(IPlayer key) => Owner.EnemyInfos.Remove(key);
    }
    public class BotsGroup
    {
        public Dictionary<IPlayer,bool> Enemies = new(), Neutrals = new();
        public HashSet<IPlayer> Allies = new();
        public HashSet<string> _enemyPlayerGroups = new();
        public void RemoveEnemy(IPlayer p) => Enemies.Remove(p);
        public void AddNeutral(IPlayer p) => Neutrals[p] = true;
        public void AddAlly(IPlayer p) => Allies.Add(p);
    }
    public enum BotLogicDecision { none, attackMovingWithSuppress, suppressFire }
    public class BotOwner
    {
        public BotOwner(string id) { GetPlayer.ProfileId=id; Memory.Owner=this; }
        public string ProfileId => GetPlayer.ProfileId;
        public Player GetPlayer = new();
        public BotMemory Memory = new();
        public BotOwner BotFollower => this;
        public pitTeam.Components.pitAIBossPlayer BossToFollow;
        public BotsGroup BotsGroup = new();
        public BotOwner EnemiesController => this;
        public Dictionary<IPlayer,EnemyInfo> EnemyInfos = new();
        public bool IsDead, Stopped;
        public string Mission;
        public BotOwner Brain => this;
        public BotOwner Agent => this;
        public BotOwner LastResult() => this;
        public BotLogicDecision Action;
    }
}
namespace pitTeam.Components
{
    public class pitAIBossPlayer { public Player realPlayer; }
    public class BotFollowerPlayer
    {
        public BotOwner Bot;
        public string Locked;
        public pitAIBossPlayer GetBoss() => Bot.BossToFollow;
        public BotOwner GetBot() => Bot;
        public bool TryGetOrderedPushTargetLock(out string id,out int point) { id=Locked;point=0;return id!=null; }
        public void ClearOrderedPushTargetLock(string reason) => Locked=null;
        public static bool IsEnemyInfoAlive(EnemyInfo info) => info!=null;
    }
}
namespace pitTeam.Utils
{
    using pitTeam.Modules;
    readonly struct Vector3(float x)
    {
        public float sqrMagnitude => x * x;
        public static Vector3 Zero => default;
        public static Vector3 UnitX => new(1);
        public static Vector3 operator +(Vector3 a,Vector3 b) => new(a.X + b.X);
        public static Vector3 operator -(Vector3 a,Vector3 b) => new(a.X - b.X);
        public static Vector3 operator *(Vector3 a,float b) => new(a.X * b);
        private float X => x;
    }
    static class FollowerFireSafety
    {
        /* FIRE */
        public static void Stop(BotOwner owner) => owner.Stopped=true;
        static bool Finite(Vector3 point) => true;
    }
    static class FollowerCombatActionBase
    {
        public static bool TryGetActualFirearmShotVector(BotOwner b,out Vector3 o,out Vector3 d)
        {o=Vector3.Zero;d=Vector3.UnitX;return true;}
    }
    static class FollowerShotSafety
    {
        public static bool IsFriendlyInSuppressionLane(BotOwner b,Vector3 o,Vector3 d)=>false;
        public static bool IsFriendlyInAimLane(BotOwner b,Vector3 o,Vector3 d,float distance)=>false;
        public static bool IsFriendlyInShotLane(BotOwner b,Vector3 o,Vector3 d)=>false;
    }
}
namespace pitTeam.Modules
{
    using System.Collections.Generic;
    static class BossPlayers
    {
        public static Dictionary<string,BotFollowerPlayer> Registry = new();
        public static BotFollowerPlayer GetFollowerByProfileId(string id) => Registry.GetValueOrDefault(id);
        public static pitAIBossPlayer ResolveBoss(pitAIBossPlayer boss) => boss;
        public static bool IsFollower(BotOwner b) => Registry.ContainsKey(b.ProfileId);
        public static IEnumerable<BotFollowerPlayer> GetFollowersByBoss(string id) =>
            Registry.Values.Where(f=>f.GetBoss().realPlayer.ProfileId==id);
    }
    static class FactionHostility { /* RELATIONS */ }
    static class Logger { public static void LogError(object error) => throw new Exception(error.ToString()); }
    static class BotMemoryOwnerAccessor { public static BotOwner Get(BotMemory m)=>m.Owner; }
    static class FollowerGoalEnemyTracker
    {
        public static string CurrentReason="unscopedSetter", Last;
        public static IDisposable Begin(string source,string reason)=>null;
        public static void RecordSetter(BotOwner b,EnemyInfo previous,EnemyInfo next,bool allowed,string blockedReason=null)=>Last=blockedReason;
    }
    static class FollowerEnemyTracking
    {
        public static bool IsEligible(EnemyInfo e)=>true;
        public static bool ShouldRetainSearch(EnemyInfo e)=>true;
    }
    static class SainGoalEnemyBridge
    {
        public static bool TryGetRetainedSameGoalEnemy(BotOwner b,EnemyInfo e,out object other){other=null;return false;}
    }
    static class FollowerCombatTargetCommitments
    {
        public static bool IsMissionTarget(BotOwner b,string id)=>b.Mission==id;
        public static void ClearMission(BotOwner b,object kind,string reason)=>b.Mission=null;
        public static bool ShouldAllowGoalEnemySet(BotOwner b,EnemyInfo old,EnemyInfo next,string reason,out string blocked)
        {blocked=null;return true;}
    }
    static class FollowerContactEnemyRetention
    {
        public class Contact {public string EnemyProfileId;}
        public static Dictionary<string,Contact> RetainedByFollowerId=new();
        /* RETENTION */
        public static bool ShouldBlockGoalEnemyClear(BotOwner b,EnemyInfo current)=>true;
        public static bool ShouldAllowGoalEnemySet(BotOwner b,EnemyInfo old,EnemyInfo next,string reason,out string blocked)
        {blocked=null;return true;}
    }
    public static class SquadSafetyFixture
    {
        // Other admission gates allow this visible, recent contact, like the recorded incident.
        static bool ShouldBlockUnscopedMemoryOnlyGoal(BotOwner b,EnemyInfo e,string reason,out string blocked)
        {blocked=null;return false;}
        /* SETTER */
        static int checks;
        static void Check(bool success,string label) { if(!success)throw new Exception(label);checks++; }
        static EnemyInfo Goal(Player p)=>new(){ProfileId=p.ProfileId,Person=p};
        public static string Run()
        {
            var human=new Player{ProfileId="leader"};
            var boss=new pitAIBossPlayer{realPlayer=human};
            var join=new BotOwner("recruit"){BossToFollow=boss};
            var mate=new BotOwner("saved"){BossToFollow=boss};
            var scav=new BotOwner("scav"){BossToFollow=boss};
            var hostile=new Player{ProfileId="enemy"};
            var alias=new IPlayer{ProfileId=human.ProfileId};
            var stale=Goal(human);
            Check(!PatchPrefix(join.Memory,stale),"Leader protected during handoff");
            foreach(var b in new[]{join,mate,scav}) BossPlayers.Registry[b.ProfileId]=new BotFollowerPlayer{Bot=b};
            mate.BotsGroup=join.BotsGroup;
            join.Memory.GoalEnemy=stale;
            join.EnemyInfos[alias]=stale;join.EnemyInfos[human]=stale;join.EnemyInfos[hostile]=Goal(hostile);
            join.BotsGroup.Enemies[alias]=true;join.BotsGroup.Enemies[hostile]=true;
            mate.Memory.GoalEnemy=Goal(hostile);mate.Mission=hostile.ProfileId;
            scav.Memory.GoalEnemy=Goal(join.GetPlayer);scav.Mission=join.ProfileId;
            BossPlayers.Registry[scav.ProfileId].Locked=join.ProfileId;
            var retained=FollowerContactEnemyRetention.RetainedByFollowerId;
            retained[mate.ProfileId]=new(){EnemyProfileId=hostile.ProfileId};
            retained[scav.ProfileId]=new(){EnemyProfileId=join.ProfileId};
            Check(FollowerFireSafety.IsUnsafe(join),"Stale friendly target overrides clear shot");
            Check(PatchPrefix(join.Memory,null),"Retention cannot keep friendly goal");
            FollowerSquadSafety.OnFollowerAdded(join,boss);
            Check(join.Memory.GoalEnemy==null && join.Stopped,"Release recruit's friendly goal and trigger");
            Check(join.EnemyInfos.Count==1 && join.EnemyInfos.ContainsKey(hostile),"Remove personal aliases only");
            Check(join.BotsGroup.Enemies.Count==1 && join.BotsGroup.Enemies.ContainsKey(hostile) && join.BotsGroup.Allies.Contains(human),"Repair group aliases");
            Check(mate.Memory.GoalEnemy.Person==hostile && !mate.Stopped && mate.Mission==hostile.ProfileId && retained.ContainsKey(mate.ProfileId),"Preserve live external target");
            Check(scav.Stopped && scav.Memory.GoalEnemy==null && scav.Mission==null && BossPlayers.Registry[scav.ProfileId].Locked==null && !retained.ContainsKey(scav.ProfileId),"Release reverse friendly target and commitments");
            Check(scav.BotsGroup!=join.BotsGroup && scav.BotsGroup.Allies.Contains(join.GetPlayer) && join.BotsGroup.Allies.Contains(scav.GetPlayer),"Independent companion group");
            Check(!PatchPrefix(join.Memory,stale) && FollowerGoalEnemyTracker.Last=="squadTarget","Reject same-frame visible leader reacquisition");
            Check(!PatchPrefix(join.Memory,new EnemyInfo{Person=mate.GetPlayer}),"Missing ID fallback");
            Check(!PatchPrefix(mate.Memory,Goal(join.GetPlayer)) && !PatchPrefix(join.Memory,Goal(scav.GetPlayer)),"Block both directions");
            Check(PatchPrefix(join.Memory,Goal(hostile)) && !FollowerFireSafety.IsUnsafe(mate),"Real enemy and safe shot still admitted");
            Check(!PatchPrefix(mate.Memory,null),"Preserve ordinary retention");
            Check(PatchPrefix(new BotOwner("ambient").Memory,stale),"Unrelated AI unaffected");
            BossPlayers.Registry.Remove(scav.ProfileId);scav.BossToFollow=null;
            Check(PatchPrefix(join.Memory,Goal(scav.GetPlayer)),"Former member no longer protected by this guard");
            return $"PASS: {checks} squad safety checks with simulated EFT actors.";
        }
    }
}
