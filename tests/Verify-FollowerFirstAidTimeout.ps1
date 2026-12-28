param(
    [string]$RepositoryRoot = (Split-Path $PSScriptRoot -Parent),
    [string]$GameRoot = 'E:/SPTushanka'
)
$ErrorActionPreference = 'Stop'
Add-Type -Path (Join-Path $RepositoryRoot 'client/libs/Mono.Cecil.dll')
$assembly = [Mono.Cecil.AssemblyDefinition]::ReadAssembly((Join-Path $GameRoot 'BepInEx/interop/Assembly-CSharp.dll'))
try {
    $module = $assembly.MainModule
    $firstAid = $module.GetType('BotFirstAid')
    $scheduler = $module.GetType('AITaskManager')
    $apply = @($firstAid.Methods | Where-Object FullName -eq 'System.Void BotFirstAid::ApplyToSelf(Il2CppSystem.Nullable`1<System.Int32>,Il2CppSystem.Action)')
    $stop = @($firstAid.Methods | Where-Object FullName -eq 'System.Void BotFirstAid::StopUse()')
    $schedule = @($scheduler.Methods | Where-Object FullName -eq 'System.Int32 AITaskManager::RegisterDelayedTask(EFT.BotOwner,System.Single,Il2CppSystem.Action)')
    if ($apply.Count -ne 1 -or $stop.Count -ne 1 -or $schedule.Count -ne 1) {
        throw 'Unexpected first-aid IL2CPP signatures'
    }
} finally { $assembly.Dispose() }

$source = Get-Content -Raw (Join-Path $RepositoryRoot 'client/Patches/FollowerFirstAidTimeoutPatch.cs')
$callback = [regex]::Match($source, '(?ms)^        private static Action WrapTimeout\(.*?^        \}').Value
if (!$callback) { throw 'Production timeout wrapper missing' }
$fixture = @'
#nullable disable
using System;
using System.Runtime.CompilerServices;
public sealed class BotOwner { public bool Surgery; }
public sealed class BotFirstAid {
    public BotOwner Owner;
    public bool Using;
    public int Stops;
    public void StopUse() { Stops++; Using = false; Owner.Surgery = false; }
}
public static class TimeoutChecks {
    private static readonly ConditionalWeakTable<BotFirstAid, object> LatestAttempt = new();
    __CALLBACK__
    private static void Check(bool pass, string label) { if (!pass) throw new Exception(label); }
    public static void Run() {
        var owner = new BotOwner();
        var aid = new BotFirstAid { Owner = owner, Using = true };
        Action completed = WrapTimeout(aid, aid.StopUse);
        aid.Using = false;
        owner.Surgery = true;
        completed();
        Check(owner.Surgery && aid.Stops == 0, "A completed dose cannot interrupt surgery");
        owner.Surgery = false;
        aid.Using = true;
        Action old = WrapTimeout(aid, aid.StopUse);
        Action current = WrapTimeout(aid, aid.StopUse);
        old();
        Check(aid.Using && aid.Stops == 0, "An earlier dose cannot interrupt a later one");
        current();
        Check(!aid.Using && aid.Stops == 1, "The current stuck dose retains its timeout");
        current();
        Check(aid.Stops == 1, "A timeout can only run once");
    }
}
'@
Add-Type -TypeDefinition ($fixture.Replace('__CALLBACK__', $callback)) -Language CSharp
[TimeoutChecks]::Run()
Write-Output 'Passed IL2CPP signature checks and four production first-aid timeout scenarios.'
