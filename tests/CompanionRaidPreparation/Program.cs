using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using pitTeam.Modules;
using SPT = SPTushonka;

int checks=0;
void Check(bool value,string message){checks++;if(!value)throw new Exception(message);}
var settings=new EFT.RaidSettings{IsPmc=true,LocationId="bigmap"};
CompanionRaidPreparation.Prepare(settings,[]);
Check(SPT.Common.Http.RequestHandler.Calls==0,"empty group requires no preparation");
CompanionRaidPreparation.Prepare(settings,["123","456","123"]);
string first=CompanionRaidPreparation.TokenFor("123");
Check(Guid.TryParseExact(first,"N",out _),"fresh matching creates a valid reservation identity");
Check(SPT.Common.Http.RequestHandler.Calls==1 && CompanionRaidPreparation.TokenFor("456")==first,"selected members share one reservation");
Check(CompanionRaidPreparation.TokenFor("foreign")==null,"unselected members do not inherit the reservation");
CompanionRaidPreparation.Prepare(settings,["123","456"]);
Check(SPT.Common.Http.RequestHandler.Calls==1 && CompanionRaidPreparation.TokenFor("123")==first,"returning from profile view does not reroll equipment");
settings.KeyId="new-match-bookkeeping";
CompanionRaidPreparation.Prepare(settings,["123","456"]);
Check(SPT.Common.Http.RequestHandler.Calls==1 && CompanionRaidPreparation.TokenFor("123")==first,"native match bookkeeping does not reroll unchanged gear");
string knightJoin=(string)SPT.Common.Http.RequestHandler.LastRequest["memberRevisions"]["123"];
string pipeJoin=(string)SPT.Common.Http.RequestHandler.LastRequest["memberRevisions"]["456"];
CompanionRaidPreparation.Remove("123");
Check(CompanionRaidPreparation.TokenFor("123")==null && CompanionRaidPreparation.TokenFor("456")==first,"kick removes only that member's reservation");
Check((string)SPT.Common.Http.RequestHandler.LastRequest["memberRevisions"]["456"]==pipeJoin,"kick retains the other member's join identity");
CompanionRaidPreparation.Prepare(settings,["123","456"]);
Check(CompanionRaidPreparation.TokenFor("123")==first && (string)SPT.Common.Http.RequestHandler.LastRequest["memberRevisions"]["123"]!=knightJoin,"rejoining gets a fresh member revision without replacing the whole group token");
Check((string)SPT.Common.Http.RequestHandler.LastRequest["memberRevisions"]["456"]==pipeJoin,"another Goon does not regenerate on rejoin");
int stableCalls=SPT.Common.Http.RequestHandler.Calls;
CompanionRaidPreparation.Prepare(settings,["123","456"]);
Check(SPT.Common.Http.RequestHandler.Calls==stableCalls,"reopening AcceptScreen or a profile preserves the selection");
CompanionRaidPreparation.RemoveAll();
Check(CompanionRaidPreparation.TokenFor("123")==null && CompanionRaidPreparation.TokenFor("456")==null && ((JArray)SPT.Common.Http.RequestHandler.LastRequest["members"]).Count==0,
    "disbanding on AcceptScreen releases every selected kit");
CompanionRaidPreparation.Prepare(settings,["123","456"]);
Check((string)SPT.Common.Http.RequestHandler.LastRequest["memberRevisions"]["456"]!=pipeJoin,"rebuilding a disbanded group gives every member a fresh join");
settings.LocationId="woods";
CompanionRaidPreparation.Prepare(settings,["123","456"]);
Check(CompanionRaidPreparation.TokenFor("123")!=first,"a changed map configuration cannot reuse earlier equipment");
int calls=SPT.Common.Http.RequestHandler.Calls;
GameplayModeAddons.Current=GameplayMode.GunsForHire;
Check(CompanionRaidPreparation.TokenFor("123")==null,"mode changes hide the old reservation");
CompanionRaidPreparation.Reset();
CompanionRaidPreparation.Prepare(settings,["123"]);
Check(SPT.Common.Http.RequestHandler.Calls==calls,"ordinary modes keep their existing spawn flow");
GameplayModeAddons.Current=GameplayMode.Allegiance;GameplayModeAddons.Available=false;
CompanionRaidPreparation.Prepare(settings,["123"]);
Check(SPT.Common.Http.RequestHandler.Calls==calls,"absent addon does not initialize preparation");
GameplayModeAddons.Available=true;settings.IsPmc=false;
CompanionRaidPreparation.Prepare(settings,["123"]);
Check(SPT.Common.Http.RequestHandler.Calls==calls,"player Scavs keep their existing flow");
settings.IsPmc=true;settings.isInTransition=true;
CompanionRaidPreparation.Prepare(settings,["123"]);
Check(SPT.Common.Http.RequestHandler.Calls==calls,"transit does not generate fresh kits");
settings.isInTransition=false;pitTeam.Utils.Utils.Transit=true;
CompanionRaidPreparation.Prepare(settings,["123"]);
Check(SPT.Common.Http.RequestHandler.Calls==calls,"carried raid flag also excludes preparation");
pitTeam.Utils.Utils.Transit=false;SPT.Common.Http.RequestHandler.Fail=true;
CompanionRaidPreparation.Prepare(settings,["123"]);
string lost=CompanionRaidPreparation.TokenFor("123");
Check(!string.IsNullOrEmpty(lost) && Logger.Errors==1 && SPT.Common.Http.RequestHandler.Calls==calls+2,"two failed attempts retain the token and log one final error");
CompanionRaidPreparation.Prepare(settings,["123"]);
Check(CompanionRaidPreparation.TokenFor("123")==lost && SPT.Common.Http.RequestHandler.Calls==calls+2,"profile redisplay cannot cause endless retries or replace a failed reservation");
string lostJoin=(string)SPT.Common.Http.RequestHandler.LastRequest["memberRevisions"]["123"];
CompanionRaidPreparation.Remove("123");
Check(CompanionRaidPreparation.TokenFor("123")==null && ((JArray)SPT.Common.Http.RequestHandler.LastRequest["members"]).Count==0,"removing the last member submits an empty selection even if its response is lost");
CompanionRaidPreparation.Prepare(settings,["123"]);
Check((string)SPT.Common.Http.RequestHandler.LastRequest["memberRevisions"]["123"]!=lostJoin,"rejoining after a lost release still has a fresh identity");
CompanionRaidPreparation.Reset();SPT.Common.Http.RequestHandler.Fail=false;
CompanionRaidPreparation.Prepare(settings,["123"]);
Check(CompanionRaidPreparation.TokenFor("123")!=lost && CompanionRaidPreparation.TokenFor("123")!=first,"new matching discards the old attempt");
CompanionRaidPreparation.Reset();
Check(CompanionRaidPreparation.TokenFor("123")==null,"raid cleanup removes the token");
CompanionRaidPreparation.Prepare(settings,[],"bossKnight");
string questToken=CompanionRaidPreparation.QuestTokenFor("bossKnight");
Check(!string.IsNullOrEmpty(questToken) && CompanionRaidPreparation.QuestProfile!=null,"solo quest reservation is prepared without a selected account");
Check(CompanionRaidPreparation.TokenFor("123")==null && CompanionRaidPreparation.QuestTokenFor("followerBigPipe")==null,"temporary quest token cannot become a selected-member or other-role reservation");
int questCalls=SPT.Common.Http.RequestHandler.Calls;
CompanionRaidPreparation.Prepare(settings,[],"bossKnight");
Check(SPT.Common.Http.RequestHandler.Calls==questCalls && CompanionRaidPreparation.QuestTokenFor("bossKnight")==questToken,"profile redisplay retains the exact temporary quest reservation");
CompanionRaidPreparation.InvalidateQuest();
Check(CompanionRaidPreparation.QuestTokenFor("bossKnight")==null && CompanionRaidPreparation.QuestProfile==null && SPT.Common.Http.RequestHandler.Calls==questCalls,
    "invitation outside confirmation invalidates automatic Knight immediately without preparing an old-map kit");
CompanionRaidPreparation.Prepare(settings,["123"],"bossKnight");
Check(CompanionRaidPreparation.QuestTokenFor("bossKnight")==null && CompanionRaidPreparation.QuestProfile==null && SPT.Common.Http.RequestHandler.LastRequest["questCompanionRole"].Type==JTokenType.Null,"inviting a member suppresses and releases automatic Knight");
CompanionRaidPreparation.Prepare(settings,[],"bossKnight");
Check(CompanionRaidPreparation.QuestProfile!=null,"removing the selected party restores eligible automatic preparation");
CompanionRaidPreparation.Prepare(settings,[]);
Check(CompanionRaidPreparation.QuestTokenFor("bossKnight")==null && CompanionRaidPreparation.QuestProfile==null,"quest eligibility loss releases temporary preview");
CompanionRaidPreparation.Prepare(settings,[],"bossKnight");
settings.LocationId="factory4_day";
CompanionRaidPreparation.Prepare(settings,[]);
Check(CompanionRaidPreparation.QuestTokenFor("bossKnight")==null && CompanionRaidPreparation.QuestProfile==null,"back to a non-quest map discards the previous quest profile and token");
CompanionRaidPreparation.Reset();SPT.Common.Http.RequestHandler.Fail=true;
CompanionRaidPreparation.Prepare(settings,[],"bossKnight");
Check(CompanionRaidPreparation.QuestProfile==null && !string.IsNullOrEmpty(CompanionRaidPreparation.QuestTokenFor("bossKnight")),"failed quest preparation has no fabricated preview and retains a strict spawn token");
CompanionRaidPreparation.Reset();SPT.Common.Http.RequestHandler.Fail=false;
CompanionRaidPreparation.Prepare(settings,[],questRoles:new[]{"bossKnight","followerBigPipe","followerBirdEye"});
Check(new[]{"bossKnight","followerBigPipe","followerBirdEye"}.All(role=>CompanionRaidPreparation.QuestProfileFor(role)!=null && CompanionRaidPreparation.QuestTokenFor(role)!=null),"all three Goons receive distinct prepared profiles under the same raid token");
var preparedPipe=CompanionRaidPreparation.QuestProfileFor("followerBigPipe").ToString();
int threeCalls=SPT.Common.Http.RequestHandler.Calls;
CompanionRaidPreparation.Prepare(settings,[],questRoles:new[]{"followerBirdEye","bossKnight","followerBigPipe"});
Check(SPT.Common.Http.RequestHandler.Calls==threeCalls && CompanionRaidPreparation.QuestProfileFor("followerBigPipe").ToString()==preparedPipe,"changing role iteration order cannot reroll reserved quest kits");
CompanionRaidPreparation.InvalidateQuest();
Check(new[]{"bossKnight","followerBigPipe","followerBirdEye"}.All(role=>CompanionRaidPreparation.QuestProfileFor(role)==null && CompanionRaidPreparation.QuestTokenFor(role)==null),"invitation clears every quest companion reservation locally");
CompanionRaidPreparation.Reset();
int retryCalls=SPT.Common.Http.RequestHandler.Calls, retryErrors=Logger.Errors;
SPT.Common.Http.RequestHandler.FailuresRemaining=1;
SPT.Common.Http.RequestHandler.Requests.Clear();
CompanionRaidPreparation.Prepare(settings,[],questRoles:new[]{"bossKnight","followerBigPipe","followerBirdEye"});
Check(SPT.Common.Http.RequestHandler.Calls==retryCalls+2 && Logger.Errors==retryErrors,"a transient failure recovers once without logging an error");
Check(SPT.Common.Http.RequestHandler.Requests.Distinct().Count()==1,"retry preserves the exact token, joins, map and roles even after a lost response");
Check(new[]{"bossKnight","followerBigPipe","followerBirdEye"}.All(role=>CompanionRaidPreparation.QuestProfileFor(role)!=null),"successful retry restores every temporary Goon preview");
CompanionRaidPreparation.Prepare(settings,[],questRoles:new[]{"bossKnight","followerBigPipe","followerBirdEye"});
Check(SPT.Common.Http.RequestHandler.Calls==retryCalls+2,"successful retry stays acknowledged on subsequent views");
CompanionRaidPreparation.Reset();
SPT.Common.Http.RequestHandler.Fail=true;
CompanionRaidPreparation.Prepare(settings,[],questRoles:new[]{"bossKnight","followerBigPipe","followerBirdEye"});
Check(new[]{"bossKnight","followerBigPipe","followerBirdEye"}.All(role=>CompanionRaidPreparation.QuestTokenFor(role)!=null && CompanionRaidPreparation.QuestProfileFor(role)==null),"lost multi-Goon response retains strict tokens for all roles, preventing generation at spawn");
SPT.Common.Http.RequestHandler.Fail=false;
Console.WriteLine($"PASS: {checks} production client reservation checks; controlled HTTP/raid-setting doubles, not Unity loading behavior.");

namespace EFT {internal class RaidSettings {[JsonIgnore] public bool IsPmc,isInTransition;[JsonProperty("location")] public string LocationId;[JsonProperty("keyId")] public string KeyId;}}
namespace pitTeam.Utils {
    internal static class GameJson {
        internal static string SerializeNative(object value)=>JsonConvert.SerializeObject(value);
        internal static string Serialize(object value)=>System.Text.Json.JsonSerializer.Serialize(value);
    }
    internal static class Utils {internal static bool Transit;internal static bool FlagGet(string key)=>Transit;}}
namespace pitTeam.Modules
{
    internal enum GameplayMode {GunsForHire,Allegiance}
    internal static class GameplayModeAddons
    {
        internal static GameplayMode Current=GameplayMode.Allegiance;
        internal static bool Available=true;
        internal static bool IsAvailable(GameplayMode mode)=>true;
        internal static bool HasExtension(GameplayMode mode)=>Available;
    }
    internal static class Logger {internal static int Errors;internal static void LogInfo(string value){} internal static void LogError(string value){Errors++;}}
}
namespace SPTushonka.Common.Http
{
    internal static class RequestHandler
    {
        internal static int Calls,FailuresRemaining;internal static bool Fail;internal static JObject LastRequest;
        internal static readonly List<string> Requests=new();
        internal static string PostJson(string url,string request)
        {
            Calls++;Requests.Add(request);
            var data=JObject.Parse(request);LastRequest=data;
            if(Fail)throw new Exception("Lost preparation response");
            if(FailuresRemaining>0){FailuresRemaining--;throw new Exception("Lost preparation response");}
            var companions=new JArray((data["questCompanionRoles"] as JArray ?? new JArray()).Select(role=>new JObject{["_id"]="reserved-"+(string)role,["Info"]=new JObject{["Settings"]=new JObject{["Role"]=role.DeepClone()}}}));
            return new JObject{["err"]=0,["data"]=new JObject{["Token"]=data["token"], ["QuestCompanions"]=companions, ["QuestCompanion"]=data["questCompanionRole"]?.Type==JTokenType.String ? new JObject{["_id"]="reserved-knight"} : JValue.CreateNull()}}.ToString(Formatting.None);
        }
    }
}
