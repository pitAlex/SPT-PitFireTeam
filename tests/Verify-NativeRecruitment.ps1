param([string]$RepositoryRoot = (Split-Path $PSScriptRoot -Parent))
$ErrorActionPreference = 'Stop'
# Compile the production admission, acceptance, prompt and detachment methods with
# controlled game relationships. No live EFT objects or raid are required.
function Get-ProductionBlock([string]$Path, [string]$Start, [string]$End) {
    $source = Get-Content -Raw -LiteralPath (Join-Path $RepositoryRoot "client/$Path.cs")
    $from = $source.IndexOf($Start)
    if ($from -lt 0) { throw "Missing $Start" }
    $to = $source.IndexOf($End, $from + 1)
    if ($to -lt 0) { throw "Missing $End" }
    $source.Substring($from, $to - $from)
}
$module = 'Modules/AllegiancePmcFriendship'
$methods = @(
    Get-ProductionBlock $module 'private const float CombatQuietSeconds' 'private static Player Human'
    Get-ProductionBlock $module 'private static bool IsPmc(' 'private static bool IsAllianceRecruit('
    Get-ProductionBlock $module 'private static bool IsCandidate(' '#if DEBUG'
    Get-ProductionBlock $module 'internal static bool IsGrouped(' 'internal static void OnFollowerAdded('
    Get-ProductionBlock $module 'private static bool IsFriendly(' 'internal static bool HasRecruitmentDenial('
    Get-ProductionBlock $module 'internal static bool TryResolveRecruitmentAcceptance(' 'internal static void NoteRequestedRefusal('
    Get-ProductionBlock $module 'internal static void RevokeGroup(' 'private static void Revoke('
    Get-ProductionBlock $module 'private static void Revoke(' '[System.Diagnostics.Conditional'
    Get-ProductionBlock 'Modules/GroupRelations' 'internal static bool HasFriendlyPolicy(' 'private static void Apply('
    Get-ProductionBlock 'Patches/QuickPanelPatch' 'internal static bool CanShowCooperation(' 'internal static void RefreshFollowerQuickCommands('
    Get-ProductionBlock 'Patches/BotGroupRequestPatch' 'internal static bool IsRecruitmentSideAllowed(' 'protected override MethodBase'
    Get-ProductionBlock 'Components/BotFollowerPlayer' 'private static void LeaveNativeGroup(' 'protected virtual void SetFollowerSettings('
    Get-ProductionBlock 'Modules/ScavFenceKarma' 'internal static float RecruitmentAcceptanceChance(' 'internal static void'
) -join [Environment]::NewLine
$fixture = @'
using System;
using System.Collections.Generic;
using AllegiancePmcFriendship = NativeRecruitmentChecks;
using FollowRequestPatch = NativeRecruitmentChecks;
using GroupRelations = NativeRecruitmentChecks;
using ScavFenceKarma = NativeRecruitmentChecks;
using static NativeRecruitmentChecks;

public enum EPlayerSide { Usec, Bear, Savage }
public enum WildSpawnType { pmcUSEC, pmcBEAR, assault, marksman }
public enum GroupEnemyReason { Contact }
public enum BotHostilityStatus { Undefined, Ally, Neutral, Warn, Enemy, DeadTarget }
namespace Utils { public static class Utils {public static bool Friendly;public static bool FlagGet(string key)=>key=="pitFireTeam" && Friendly;} }
public class IPlayer {
    public string ProfileId=Guid.NewGuid().ToString();
    public EPlayerSide Side;
    public bool IsAI=true, IsAlive=true;
    public IPlayer HealthController=>this;
    public IPlayer AIData=>this;
    public BotOwner BotOwner;
}
public class Player:IPlayer { public IPlayer InteractablePlayer; public Player Transform=>this; public int position; }
public class BotOwner {
    public string ProfileId=>GetPlayer.ProfileId;
    public Player GetPlayer=new();
    public EPlayerSide Side=>GetPlayer.Side;
    public BotOwner Profile=>this;
    public BotOwner Info=>this;
    public BotOwner Settings=>this;
    public WildSpawnType Role;
    public BotOwner SpawnProfileData=>this;
    public BotOwner SpawnParams=>this;
    public BotOwner ShallBeGroup=>this;
    public int StartCount;
    public bool Group, IsDead, Registered, HaveEnemy, IsUnderFire, Shooting;
    public BotOwner ShootData=>this;
    public BotOwner Memory=>this;
    public BotOwner GoalEnemy;
    public IPlayer Person;
    public BotOwner EnemiesController=>this;
    public bool IsEnemy(IPlayer p)=>false;
    public void DeleteInfoAboutEnemy(IPlayer p){}
    public BotsGroup BotsGroup;
    public BotOwner GetBot()=>this;
    public BotOwner Boss=>this;
    public BotOwner BotsController=>this;
    public BotOwner BotSpawner=>this;
    public BotOwner Groups=>this;
    public int BotGame, _deadBodiesController;
    public BotsGroup RegisteredGroup;
    public int GetClosestZone(int p,out int distance){distance=0;return 1;}
    public void AddNoKey(BotsGroup group,int zone)=>RegisteredGroup=group;
    public List<BotOwner> Followers=new();
    public bool HaveFollowers()=>Followers.Count>0;
    public void RemoveFollower(BotOwner m)=>Followers.Remove(m);
    public BotOwner BotFollower=>this;
    public BotOwner BossToFollow;
    public bool IsMe(IPlayer p)=>p==GetPlayer;
}
public class BotsGroup {
    public BotsGroup(){}
    public BotsGroup(int zone,int game,BotOwner owner,int bodies,bool locked){}
    public void AddMember(BotOwner b,bool flag)=>Members.Add(b);
    public List<BotOwner> Members=new();
    public int MembersCount=>Members.Count;
    public int TargetMembersCount;
    public bool Locked, Enemy, Ally, Borrowed;
    public BotHostilityStatus Hostility;
    public Dictionary<IPlayer,bool> Neutrals=new(), Warns=new();
    public bool IsEnemy(IPlayer p)=>Enemy;
    public bool IsAlly(IPlayer p)=>Ally;
    public bool IsPlayerEnemy(IPlayer p)=>Enemy;
    public void Lock()=>Locked=true;
    public BotOwner MemberBot(int i)=>Members[i];
    public bool Contains(BotOwner b)=>Members.Contains(b);
    public void RemoveMember(BotOwner b)=>Members.Remove(b);
    public void RemoveAlly(IPlayer p){}
}
public static class UnityEngine {
    public static class Time {public static float time;}
    public static class Random {public static int Rolls; public static float Next;public static float value {get{Rolls++;return Next;}}}
}
public static class NativeRecruitmentChecks {
    public class AllegianceFriendlyGreeting { public void Cancel(){} public void Update(BotOwner b,Player p){} }
    public class AllegianceCombatGreeting:AllegianceFriendlyGreeting {}
    public class FriendlyEncounterInteraction { public void Cancel(BotOwner b){} }
    static readonly Player Human=new(){IsAI=false};
    const bool IsEnabled=true;
    const string GreetingSubscriber="", LogPrefix="";
    static float GetSelectionChance(EPlayerSide a,EPlayerSide b)=>0.5f;
    static float GetSameSideChance()=>0.8f;
    static bool IsAllianceRecruit(BotOwner b)=>false;
    static bool HasRecruitmentGuardDuty(BotOwner b)=>false;
    static bool BypassesLevelBasedAcceptance(BotOwner b)=>false;
    static float GetLevelBasedAcceptanceChance(BotOwner b,IPlayer p)=>IsRegularScav(b)?throw new Exception("Scav level check"):0.75f;
    static void Neutralize(BotOwner b,IPlayer p)=>b.BotsGroup.Neutrals[p]=true;
    static void RecordSelection(BotOwner bot,string reason,float? roll=null,float? chance=null,string stage=null,int? populationAlive=null,int? populationFriendly=null,int? populationLimit=null,string trigger=null){}
    static class SainGoalEnemyBridge {public static bool HasEnemy(BotOwner bot)=>false;}
    static class BotOwnerUpdateHub { public static void Register(string s,Action<BotOwner> a){} }
    static class FactionHostility { public static void EnsureNeutral(BotsGroup g,IPlayer p){} }
    static class PmcKarmaRuntime { public static void NoteFriendly(BotOwner b){} }
    static class FriendlyEncounterPopulation {
        public static bool Full;
        public static int Calls;
        public static bool CanAdmit(BotOwner b,out int a,out int f,out int l){Calls++;a=f=l=1;return !Full;}
    }
    static class GameplayModeRuntime {public static bool IsAllegiance=true;public static bool GetEffectiveValue(bool v)=>v;}
    static class GameplayModeAddons {
        public static bool HasSelectedBossCompanions=false;
        public static bool RecruitmentAllowed(string r)=>true;
        public static bool? RecruitmentFriendship(string r)=>null;
        public static float? RecruitmentChance(string r)=>null;
    }
    class Setting {public bool Value=true;}
    static class pitFireTeam {public static Setting friendlyScavEncounters=new();public static bool pickupEnabled=true;}
    static object Owner(BotsGroup g)=>null;
    static BotsGroup ReadNative(BotsGroup g,IPlayer p)=>g;
    static class BossPlayers {
        public static string SquadId;
        public static BotOwner[] Members=Array.Empty<BotOwner>();
        public static bool IsFollowerProfileId(string id)=>id!=null && id==SquadId;
        public static bool IsFollower(BotOwner b)=>b.Registered;
        public static BotOwner[] GetFollowersByBoss(string id)=>Members;
    }
    static class AllegianceScavRelations {
        public static bool Broken;
        public static bool RefusesRecruitment(BotOwner b)=>Broken && IsRegularScav(b);
        public static bool IsBorrowedNeutral(BotsGroup g,IPlayer p)=>g.Borrowed;
    }
    static class FollowerGroupHostility {public static bool IsExplicitHostility(GroupEnemyReason reason)=>true;}
    static class Logger {public static void LogInfo(string s){}}
    // PRODUCTION

    static int checks;
    static void Check(bool ok,string name){if(!ok)throw new Exception(name);checks++;}
    static BotOwner Spawn(BotsGroup g, EPlayerSide side, WildSpawnType role) {
        var b=new BotOwner{BotsGroup=g,Role=role};
        b.GetPlayer.BotOwner=b;b.GetPlayer.Side=side;g.Members.Add(b);Apply(b);return b;
    }
    static void Tick(BotOwner b,float elapsed=1f) { UnityEngine.Time.time+=elapsed;UpdateGreeting(b); }
    static void Fight(BotOwner b,IPlayer target) {
        b.HaveEnemy=true;b.GoalEnemy=new BotOwner{Person=target};Tick(b);
        b.HaveEnemy=false;b.GoalEnemy=null;Tick(b);Tick(b,20);
    }
    static void SurvivorChecks(EPlayerSide side,WildSpawnType role) {
        UnityEngine.Random.Next=0.9f;
        int rolls=UnityEngine.Random.Rolls;
        var g=new BotsGroup{TargetMembersCount=3};
        var b=Spawn(g,side,role); b.Group=true;b.StartCount=3;
        Tick(b);Tick(b,5);
        b.Group=false;g.TargetMembersCount=1;Tick(b);Tick(b,5);
        b.Group=true;g.TargetMembersCount=3;
        Check(UnityEngine.Random.Rolls==rolls,"Pending group never rolls while spawning");
        var peer=Spawn(g,side,role);OnMemberAdded(g);
        var other=new Player();
        Fight(b,other);
        Check(UnityEngine.Random.Rolls==rolls,"No group lottery even after combat");
        b.HaveEnemy=true;b.GoalEnemy=new BotOwner{Person=other};
        if(side==EPlayerSide.Savage)peer.IsDead=true;else g.RemoveMember(peer);
        Tick(b);Tick(b,5);
        Check(UnityEngine.Random.Rolls==rolls,"Sole survivor still fighting");
        b.HaveEnemy=false;b.GoalEnemy=null;b.IsUnderFire=true;Tick(b);Tick(b,5);
        b.IsUnderFire=false;b.Shooting=true;Tick(b);Tick(b,5);
        b.Shooting=false;Tick(b);Tick(b,19.5f);b.HaveEnemy=true;Tick(b);
        Check(UnityEngine.Random.Rolls==rolls,"No roll during fire or brief loss of target");
        b.HaveEnemy=false;Tick(b);Tick(b,19.75f);
        Check(UnityEngine.Random.Rolls==rolls,"A second enemy restarts the full 20 seconds");
        Tick(b,0.25f);
        Check(UnityEngine.Random.Rolls==rolls+1 && Decisions[b.ProfileId].FriendshipRolls==1,"Exactly one roll after 20 quiet seconds");
        Tick(b,60);Apply(b);
        Check(UnityEngine.Random.Rolls==++rolls && !IsGrouped(b) && !IsSelectedFriendly(b,Human),"One survivor roll, no idle or reactivation roll");
        UnityEngine.Random.Next=0;
        FriendlyEncounterPopulation.Full=true;Fight(b,other);
        Check(UnityEngine.Random.Rolls==++rolls && !IsSelectedFriendly(b,Human),"Cap still applied on new fight");
        FriendlyEncounterPopulation.Full=false;Tick(b,60);
        Check(UnityEngine.Random.Rolls==rolls,"New capacity does not trigger a roll");
        Fight(b,other);
        Check(UnityEngine.Random.Rolls==++rolls && IsSelectedFriendly(b,Human) && HasPopulationFriendship(b) &&
            g.Locked && g.Neutrals.ContainsKey(Human),"New fight, new chance and friendship counted");
        Fight(b,other);
        Check(UnityEngine.Random.Rolls==rolls,"Existing friend never rerolls");
        foreach(var target in new[]{Human,new Player()}) {
            UnityEngine.Random.Next=0.9f;
            var hostile=Spawn(new BotsGroup(),side,role);
            BossPlayers.SquadId=target==Human?null:target.ProfileId;
            UnityEngine.Random.Next=0;Fight(hostile,target);Fight(hostile,other);
            Check(UnityEngine.Random.Rolls==++rolls && !IsSelectedFriendly(hostile,Human),"No friendship after fighting player or follower");
        }
        BossPlayers.SquadId=null;
        var revoked=Spawn(new BotsGroup{TargetMembersCount=2},side,role);
        var partner=Spawn(revoked.BotsGroup,side,role);OnMemberAdded(revoked.BotsGroup);
        RevokeGroup(revoked.BotsGroup,GroupEnemyReason.Contact);
        revoked.BotsGroup.RemoveMember(partner);Fight(revoked,other);
        Check(UnityEngine.Random.Rolls==rolls,"Prior squad hostility survives loss of team");
        UnityEngine.Random.Next=0.9f;
        var lone=Spawn(new BotsGroup{Enemy=true},side,role);
        UnityEngine.Random.Next=0;Fight(lone,other);
        Check(UnityEngine.Random.Rolls==rolls+2 && IsSelectedFriendly(lone,Human),"Faction hostility alone does not disqualify an original solo");
        var quiet=new BotsGroup{TargetMembersCount=2};
        var last=Spawn(quiet,side,role);
        var lost=Spawn(quiet,side,role);OnMemberAdded(quiet);quiet.RemoveMember(lost);
        Tick(last);Tick(last,19);Check(!IsSelectedFriendly(last,Human),"Quiet survivor still waits 20 seconds");
        Tick(last);
        Check(IsSelectedFriendly(last,Human),"Last living group member gets a chance even if already peaceful");
        UnityEngine.Random.Next=0.9f;
        var threatened=Spawn(new BotsGroup(),side,role);
        BossPlayers.Members=new[]{new BotOwner{GoalEnemy=new BotOwner{Person=threatened.GetPlayer}}};
        rolls=UnityEngine.Random.Rolls;
        UnityEngine.Random.Next=0;Fight(threatened,other);
        BossPlayers.Members=Array.Empty<BotOwner>();Fight(threatened,other);
        Check(UnityEngine.Random.Rolls==rolls,"A squadmate targeting this bot prevents later rolls");
        var ally=Spawn(new BotsGroup{Ally=true},side,role);
        Fight(ally,other);
        Check(UnityEngine.Random.Rolls==rolls && !HasPopulationFriendship(ally),"Native friendship stays outside the budget");
    }
    static void AcceptanceChecks(EPlayerSide side,WildSpawnType role,float baseline) {
        foreach(int attempt in new[]{1,2,3,7}) {
            UnityEngine.Random.Next=attempt==1?0f:0.9f;
            var bot=Spawn(new BotsGroup(),side,role);
            for(int i=2;i<=attempt;i++){
                UnityEngine.Random.Next=i==attempt?0f:0.9f;
                Fight(bot,new Player());
            }
            var d=Decisions[bot.ProfileId];
            Check(d.Friendly && d.FriendshipRolls==attempt && d.SelectionChance==0.5f,"Only actual rolls count and friendship odds stay fixed");
            float expected=Math.Min(1f,baseline+(attempt-1)*0.1f);
            UnityEngine.Random.Next=baseline+0.05f;
            int rolls=UnityEngine.Random.Rolls;
            bool proactive=TryResolveRecruitmentAcceptance(bot,Human,true,out bool accepted);
            Check(proactive==(expected>=0.6f),"Adjusted odds control proactive invitation eligibility");
            if(!proactive)Check(TryResolveRecruitmentAcceptance(bot,Human,false,out accepted),"Manual request below threshold");
            Check(accepted==(attempt>1) && d.RecruitmentChance.HasValue &&
                Math.Abs(d.RecruitmentChance.Value-expected)<0.00001f,"+10 points after first, capped at 100%");
            UnityEngine.Random.Next=0;
            Check(TryResolveRecruitmentAcceptance(bot,Human,false,out bool repeated) && repeated==accepted &&
                UnityEngine.Random.Rolls==rolls+(expected<1f?1:0) && d.RecruitmentChance.Value==expected,
                "Repeated requests reuse the adjusted answer and never compound the bonus");
        }
    }
    public static int Run() {
        SurvivorChecks(EPlayerSide.Savage,WildSpawnType.assault);
        SurvivorChecks(EPlayerSide.Bear,WildSpawnType.pmcBEAR);
        AcceptanceChecks(EPlayerSide.Savage,WildSpawnType.assault,0.5f);
        AcceptanceChecks(EPlayerSide.Bear,WildSpawnType.pmcBEAR,0.75f);
        foreach (var side in new[]{EPlayerSide.Usec,EPlayerSide.Bear,EPlayerSide.Savage}) {
            var role=side==EPlayerSide.Usec?WildSpawnType.pmcUSEC:side==EPlayerSide.Bear?WildSpawnType.pmcBEAR:WildSpawnType.assault;
            var g=new BotsGroup{TargetMembersCount=2};
            int rolls=UnityEngine.Random.Rolls;
            var a=Spawn(g,side,role);var b=Spawn(g,side,role);
            Human.InteractablePlayer=a.GetPlayer;
            Check(!CanRecruit(a,Human) && !CanShowCooperation(Human),"Unknown relation");
            foreach(var verdict in Enum.GetValues<BotHostilityStatus>()){
                g.Hostility=verdict;
                bool friendly=verdict==BotHostilityStatus.Ally || verdict==BotHostilityStatus.Neutral;
                Check(CanShowCooperation(Human)==friendly && CanRecruit(a,Human)==friendly,"Native policy "+verdict);
            }
            g.Hostility=BotHostilityStatus.Enemy;
            g.Neutrals[Human]=true;
            Check(CanShowCooperation(Human) && CanRecruit(a,Human),"Direct neutral interaction");
            g.Warns[Human]=true;Check(!CanRecruit(a,Human) && !CanShowCooperation(Human),"Warning");g.Warns.Clear();
            g.Borrowed=true;Check(!CanRecruit(a,Human) && !CanShowCooperation(Human),"Temporary diplomacy");g.Borrowed=false;
            g.Neutrals.Clear();g.Ally=true;
            Check(CanShowCooperation(Human) && CanRecruit(b,Human),"Both allies can receive requests");
            Check(!IsSelectedFriendly(a,Human) && !HasPopulationFriendship(a) && !g.Locked,"No artificial friendship");
            Check(!TryResolveRecruitmentAcceptance(a,Human,true,out _) && UnityEngine.Random.Rolls==rolls,"No group lottery or invitation");
            UnityEngine.Random.Next=0.1f;
            Check(TryResolveRecruitmentAcceptance(a,Human,false,out var yes) && yes && AcceptedNativeRecruit(a),"Accepted");
            UnityEngine.Random.Next=0.99f;
            Check(TryResolveRecruitmentAcceptance(a,Human,false,out yes) && yes && UnityEngine.Random.Rolls==rolls+1,"One answer");
            Check(TryResolveRecruitmentAcceptance(b,Human,false,out var other) && !other && !AcceptedNativeRecruit(b),"Independent groupmate");
            g.Enemy=true;Check(!CanRecruit(a,Human) && !CanShowCooperation(Human),"Late hostility");g.Enemy=false;
            if(side==EPlayerSide.Savage){
                AllegianceScavRelations.Broken=true;Check(!CanRecruit(a,Human),"Trust");AllegianceScavRelations.Broken=false;
                pitFireTeam.friendlyScavEncounters.Value=false;Check(CanRecruit(a,Human) && CanShowCooperation(Human),"Toggle governs selection only");pitFireTeam.friendlyScavEncounters.Value=true;
            }
            a.Followers.Add(b);b.BossToFollow=a;
            if(side==EPlayerSide.Savage){
                MoveToOwnScavGroup(a);
                Check(a.BotsGroup!=g && a.RegisteredGroup==a.BotsGroup && a.BotsGroup.Locked && a.BotsGroup.TargetMembersCount==1 &&
                      a.BotsGroup.MembersCount==1 && a.BotsGroup.Contains(a) && b.BotsGroup==g,"Isolated Scav companion");
            } else LeaveNativeGroup(a);
            Check(g.MembersCount==1 && g.Contains(b) && b.BossToFollow==null && !g.Locked,"Only requester leaves");
            RevokeGroup(g,GroupEnemyReason.Contact);
            Check(!CanRecruit(b,Human),"Explicit hostility stays revoked");
        }
        var guard=Spawn(new BotsGroup{Ally=true},EPlayerSide.Savage,WildSpawnType.marksman);
        Human.InteractablePlayer=guard.GetPlayer;
        Check(!CanRecruit(guard,Human) && !CanShowCooperation(Human),"Special role");
        UnityEngine.Random.Next=0;
        var solo=Spawn(new BotsGroup(),EPlayerSide.Bear,WildSpawnType.pmcBEAR);
        Check(IsSelectedFriendly(solo,Human)&&solo.BotsGroup.Locked&&CanRecruit(solo,Human),"Solo selection retained");
        FriendlyEncounterPopulation.Full=true;
        foreach (var side in new[]{EPlayerSide.Usec,EPlayerSide.Bear,EPlayerSide.Savage}) {
            var role=side==EPlayerSide.Usec?WildSpawnType.pmcUSEC:side==EPlayerSide.Bear?WildSpawnType.pmcBEAR:WildSpawnType.assault;
            int calls=FriendlyEncounterPopulation.Calls, rolls=UnityEngine.Random.Rolls;
            var ally=Spawn(new BotsGroup{Ally=true},side,role);
            Human.InteractablePlayer=ally.GetPlayer;
            Check(CanShowCooperation(Human) && CanRecruit(ally,Human) && !HasPopulationFriendship(ally),"Native solo bypasses full cap");
            Check(calls==FriendlyEncounterPopulation.Calls && rolls==UnityEngine.Random.Rolls && !ally.BotsGroup.Locked,"No slot, roll or lock");
            var blocked=Spawn(new BotsGroup(),side,role);
            Human.InteractablePlayer=blocked.GetPlayer;
            Check(!CanShowCooperation(Human) && FriendlyEncounterPopulation.Calls==calls+1,"Cap still blocks creation");
            blocked.BotsGroup.Ally=true;
            Check(CanShowCooperation(Human) && CanRecruit(blocked,Human),"Live friendship after failed admission");
            blocked.GoalEnemy=new BotOwner{Person=Human};
            Check(!CanShowCooperation(Human),"Personal hostility");
        }
        pitFireTeam.friendlyScavEncounters.Value=false;
        var off=Spawn(new BotsGroup{Ally=true},EPlayerSide.Savage,WildSpawnType.assault);
        Human.InteractablePlayer=off.GetPlayer;
        Check(CanShowCooperation(Human) && !Decisions.ContainsKey(off.ProfileId),"No selection record required");
        Check(TryResolveRecruitmentAcceptance(off,Human,false,out var answer) && answer && AcceptedNativeRecruit(off),"Native Scav without lottery");
        GameplayModeRuntime.IsAllegiance=false;
        Check(!CanShowCooperation(Human),"Guns for Hire PMC cannot hire Scav");
        var same=Spawn(new BotsGroup{Ally=true,TargetMembersCount=3},EPlayerSide.Usec,WildSpawnType.pmcUSEC);
        Human.InteractablePlayer=same.GetPlayer;
        Check(CanShowCooperation(Human),"Same faction in Guns for Hire");
        same.BotsGroup.Ally=false;Utils.Utils.Friendly=true;
        Check(CanShowCooperation(Human),"Friendly PMC Side");
        same.BotsGroup.Enemy=true;
        Check(!CanShowCooperation(Human),"Aggression overrides Friendly PMC Side");
        var opposing=Spawn(new BotsGroup{Ally=true},EPlayerSide.Bear,WildSpawnType.pmcBEAR);
        Human.InteractablePlayer=opposing.GetPlayer;
        Check(!CanShowCooperation(Human),"Opposite faction in Guns for Hire");
        return checks;
    }
}
'@
Add-Type -TypeDefinition ($fixture.Replace('// PRODUCTION',$methods))
$count=[NativeRecruitmentChecks]::Run()
"PASS $count native recruitment checks with simulated EFT groups."
