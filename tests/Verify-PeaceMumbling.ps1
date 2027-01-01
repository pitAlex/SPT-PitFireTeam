param([string]$RepositoryRoot = (Split-Path $PSScriptRoot -Parent))
$ErrorActionPreference = 'Stop'
$fallback = Get-Content -Raw (Join-Path $RepositoryRoot 'client/Localization/EmbeddedEnglishLanguageProvider.cs')
foreach ($locale in 'en','ru','chs') {
    $language = Get-Content -Raw (Join-Path $RepositoryRoot "server/Resources/lang/$locale.json") | ConvertFrom-Json -AsHashtable
    if ($language.ContainsKey('peaceMumbling')) { throw "Obsolete toggle in $locale" }
    foreach ($key in 'botTalk','peaceMumblingChance') {
        foreach ($field in 'Name','Description') {
            $value = $language[$key][$field]
            if ([string]::IsNullOrWhiteSpace($value)) { throw "Missing $locale $key $field" }
            if ($locale -eq 'en' -and !$fallback.Contains($value)) { throw "English fallback mismatch for $key $field" }
        }
    }
}
$ui = Get-Content -Raw (Join-Path $RepositoryRoot 'client/Components/SquadControlMenuUi.Settings.cs')
$follow = [regex]::Match($ui, '(?s)language => language\.followSettings\),(.*?)\)\)').Groups[1].Value
$combat = [regex]::Match($ui, '(?s)language => language\.combatSettings\),(.*?)\)\)').Groups[1].Value
if ($follow -notmatch 'pitFireTeam\.peaceMumblingChance\b' -or $ui -match 'pitFireTeam\.peaceMumbling\b' -or
    $follow.Contains('pitFireTeam.botTalk') -or !$combat.Contains('pitFireTeam.botTalk') -or $combat.Contains('pitFireTeam.peaceMumbling')) {
    throw 'Keep only the Peace Mumbling slider in Follow Settings and trash talk in Combat Settings'
}
$plugin = Get-Content -Raw (Join-Path $RepositoryRoot 'client/friendlyPlugin.cs')
if ($plugin -notmatch 'peaceMumblingChance = Config.Bind\("", "24 PeaceMumblingChance", 30, .*AcceptableValueRange<int>\(0, 100\)' -or
    !$ui.Contains('if (entry == pitFireTeam.peaceMumblingChance) return language.peaceMumblingChance;')) {
    throw 'Missing localized 0–100% Peace Mumbling slider with 30% default'
}
$gate = Get-Content -Raw (Join-Path $RepositoryRoot 'client/Modules/FollowerTalkFrequencyGate.cs')
$patch = Get-Content -Raw (Join-Path $RepositoryRoot 'client/Patches/BotTalkPatch.cs')
$prefix = [regex]::Match($patch, '(?ms)^        private static bool PatchPrefix\(Player __instance, EPhraseTrigger phrase\).*?^        \}').Value
if (!$prefix) { throw 'Missing Player.Say hook' }
$fixture = @'
namespace EFT
{
    public enum EPhraseTrigger { None, MumblePhrase, OnMutter, OnFight, OnFirstContact, OnRepeatedContact,
        NoisePhrase, OnBeingHurt, OnWeaponReload, Ready, Roger, Negative, Clear }
    public class Player
    {
        public bool IsAI=true;
        public Player AIData=>this;
        public BotOwner BotOwner=new();
    }
    public class BotOwner
    {
        public bool Follower=true, IsSilenced, HaveEnemy;
        public BotOwner Profile=>this;
        public BotOwner Info=>this;
        public BotOwner Settings=>this;
        public BotOwner BotTalk=>this;
        public BotOwner Memory=>this;
        public string Role="assault", Nickname="Test";
        public EPhraseTrigger Forced;
    }
}
namespace pitTeam.Components { static class BossPlayers { public static bool IsFollower(BotOwner b)=>b.Follower; } }
namespace pitTeam.Utils { static class Props { public static System.Collections.Generic.HashSet<string> BossFollowersType=new(){"bossKnight"}; } }
namespace pitTeam.Patches
{
    static class FollowerForcedPhraseGate
    {
        public static bool TryGetArmedPhrase(BotOwner b,out EPhraseTrigger phrase)
        { phrase=b.Forced; return phrase!=EPhraseTrigger.None; }
    }
}
namespace pitTeam.Modules
{
    static class FollowerPostCombatClearPhraseGate
    {
        public static bool IsAllowed(BotOwner b,EPhraseTrigger p)=>p==EPhraseTrigger.Clear;
        public static void Consume(BotOwner b,EPhraseTrigger p){}
    }
    static class Logger { public static void LogInfo(string text){} }
    class Setting<T> { public T Value; }
    static class pitFireTeam
    {
        public static Setting<int> peaceMumblingChance=new();
        public static Setting<int> botTalk=new();
    }
    // Enumerate the entire percentage range in a fixed order.
    class Random
    {
        public static int Calls;
        public int Next(int lower,int upper)
        {
            if(lower!=1 || upper!=101) throw new Exception("Unexpected range");
            return Calls++%100+1;
        }
    }
    public static class TalkChecks
    {
        /* OUTPUT */
        public static string Run()
        {
            var p=new Player();
            var b=p.BotOwner;
            int checks=0;
            void Expect(bool allowed,EPhraseTrigger phrase)
            {
                if(PatchPrefix(p,phrase)!=allowed) throw new Exception($"Unexpected {phrase} on {b.Role}");
                checks++;
            }
            foreach(var role in new[]{"assault","pmcUSEC","pmcBEAR","bossKnight"})
            foreach(var mumble in new[]{EPhraseTrigger.MumblePhrase,EPhraseTrigger.OnMutter})
            {
                b.Role=role;
                pitFireTeam.botTalk.Value=100;
                pitFireTeam.peaceMumblingChance.Value=0;
                Expect(false,mumble);
                b.Follower=false; Expect(true,mumble); b.Follower=true;
                b.Forced=EPhraseTrigger.MumblePhrase; Expect(true,mumble); b.Forced=EPhraseTrigger.None;
                b.HaveEnemy=true; Expect(true,mumble); Expect(true,EPhraseTrigger.OnFight);
                pitFireTeam.botTalk.Value=0;
                Expect(role=="bossKnight",mumble); Expect(role=="bossKnight",EPhraseTrigger.OnFight);
                b.HaveEnemy=false;
                foreach(var phrase in new[]{EPhraseTrigger.Roger,EPhraseTrigger.Negative,EPhraseTrigger.OnWeaponReload,
                    EPhraseTrigger.NoisePhrase,EPhraseTrigger.OnBeingHurt,EPhraseTrigger.OnFirstContact,
                    EPhraseTrigger.OnRepeatedContact,EPhraseTrigger.Ready,EPhraseTrigger.Clear}) Expect(true,phrase);
                pitFireTeam.peaceMumblingChance.Value=100;
                Expect(true,mumble); // 100% peace, 0% combat
                b.IsSilenced=true; Expect(false,mumble); b.IsSilenced=false;
                b.Forced=EPhraseTrigger.Roger; Expect(false,mumble); b.Forced=EPhraseTrigger.None;
                pitFireTeam.peaceMumblingChance.Value=30;
                Random.Calls=0;
                for(int n=1;n<=100;n++) Expect(n<=30,mumble);
                if(Random.Calls!=100) throw new Exception("Expected exactly one roll per output");
            }
            return $"PASS: {checks} controlled follower speech checks.";
        }
    }
}
'@
Add-Type -TypeDefinition ($gate + [Environment]::NewLine + $fixture.Replace('/* OUTPUT */',$prefix))
[pitTeam.Modules.TalkChecks]::Run()
