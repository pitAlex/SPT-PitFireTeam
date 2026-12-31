param([string]$RepositoryRoot = (Split-Path $PSScriptRoot -Parent))
$ErrorActionPreference = 'Stop'
# Compile the production request and teardown against a manually pumped Unity loop.
$patch = Join-Path $RepositoryRoot 'client/Patches/OtherPlayerProfileScreenPatch'
function Read-ProfileMethod([string]$Path, [string]$Name) {
    $source = Get-Content -Raw -LiteralPath $Path
    $methods = [regex]::Matches($source, '(?ms)^        (?:private|internal) static [^\r\n]*\b' + $Name + '\(.*?^        \}')
    if ($methods.Count -ne 1) { throw "Expected one production method $Name" }
    return $methods[0].Value
}
$refresh = Read-ProfileMethod "$patch.ProfileOptions.cs" 'RefreshPlayerVisualization'
$read = Read-ProfileMethod (Join-Path $RepositoryRoot 'client/Patches/RaidStartPatch.cs') 'Read'
$clear = Read-ProfileMethod "$patch.cs" 'ClearActiveTeammateProfile'
$fixture = @'
using System;
using System.Collections;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using System.Text.Json;
using OtherProfileResult = ProfileRefreshFixture.OtherPlayerProfileDescriptor;

public static class ProfileRefreshFixture
{
    static int ProfilePreviewGeneration, applied, requests, errors, mainId;
    static object ActiveProfileScreen, ActiveProfileInventoryController, ActiveProfileSession;
    static object ActiveTeammateLoadoutId, ActiveTeammateLoadoutName;
    static ResultProfile ViewedProfile;
    static InventoryPlayerModelWithStatsWindow ActiveProfilePlayerModelWindow;
    static TaskCompletionSource<string> response;
    static readonly Queue<Action> queue = new();
    static readonly List<IEnumerator> routines = new();

    static void Check(bool success, string scenario) {
        if (!success) throw new Exception(scenario);
    }
    static void OnMain() => Check(Thread.CurrentThread.ManagedThreadId == mainId, "EFT access on worker");
    static class MainThread { public static void Post(Action action) => queue.Enqueue(action); }
    static class Time { public static float unscaledTime { get; set; } }
    class pitFireTeam {
        public static readonly pitFireTeam Instance = new(), Log = Instance;
        public void StartCoroutine(IEnumerator routine) { OnMain(); routines.Add(routine); }
        public void LogWarning(string message) => errors++;
    }
    static class Modules { public static class Logger { public static void LogError(string message) => errors++; } }
    class ResultProfile {
        public int Pointer { get { OnMain(); return 1; } }
        public string AccountId { get { OnMain(); return "1355942"; } }
    }
    class InventoryPlayerModelWithStatsWindow {}
    class InventoryController {}
    public class OtherPlayerProfileDescriptor { public string AccountId { get; set; } }
    record FriendlyTeammateBodyResponse<T>(int err, T data);
    static class GameJson {
        public static T Deserialize<T>(string json) { OnMain(); return JsonSerializer.Deserialize<T>(json); }
    }
    static class TeammateProfileRequest {
        public static Task<string> FetchAsync(string accountId) {
            OnMain();
            requests++;
            return response.Task;
        }
__READ__
    }

    __CLEAR__
    __REFRESH__

    static void ApplyPlayerVisualization(ResultProfile profile, InventoryController inventoryController,
        InventoryPlayerModelWithStatsWindow window, OtherPlayerProfileDescriptor updated) {
        OnMain();
        Check(profile == ViewedProfile && window == ActiveProfilePlayerModelWindow, "stale preview");
        applied++;
    }
    static void Frame() {
        while (queue.Count > 0) queue.Dequeue()();
        routines.RemoveAll(routine => !routine.MoveNext());
    }
    static void Open() {
        ActiveProfileScreen = new object();
        ViewedProfile = new();
        ActiveProfilePlayerModelWindow = new();
    }
    static void Start() {
        response = new();
        RefreshPlayerVisualization(ViewedProfile, new(), ActiveProfilePlayerModelWindow);
    }
    static string Data(string id = "1355942") => JsonSerializer.Serialize(new { err = 0, data = new { AccountId = id } });
    public static void Run() {
        mainId = Thread.CurrentThread.ManagedThreadId;
        Open();
        Task.Run(Start).GetAwaiter().GetResult();
        Check(requests == 0 && queue.Count == 1, "request bypassed Unity dispatch");
        Frame(); Frame();
        Check(requests == 1 && applied == 0 && routines.Count == 1, "pending request");
        Task.Run(() => response.SetResult(Data())).GetAwaiter().GetResult();
        Check(applied == 0, "worker applied result");
        Frame();
        Check(applied == 1 && errors == 0 && routines.Count == 0, "delayed success");

        Start(); ClearActiveTeammateProfile(); Open(); Frame();
        Check(requests == 1, "closed before dispatch");
        Start(); Frame();
        var profile = ViewedProfile;
        var window = ActiveProfilePlayerModelWindow;
        ClearActiveTeammateProfile(); Open();
        ViewedProfile = profile;
        ActiveProfilePlayerModelWindow = window;
        response.SetResult(Data()); Frame();
        Check(applied == 1 && routines.Count == 0, "reopened same profile");

        Start(); Frame();
        var old = response;
        Start(); response.SetResult(Data()); Frame();
        old.SetResult(Data()); Frame();
        Check(applied == 2 && errors == 0 && routines.Count == 0, "newest request must win");

        Start(); response.SetCanceled(); Frame();
        Start(); response.SetException(new Exception("request failed")); Frame();
        Start(); response.SetResult("{\"err\":1}"); Frame();
        Start(); response.SetResult("{\"err\":0,\"data\":null}"); Frame();
        Start(); response.SetResult(Data("wrong teammate")); Frame();
        Start(); Frame(); Time.unscaledTime += 21; Frame();
        Check(applied == 2 && errors == 6 && routines.Count == 0, "failed, invalid or expired request");
    }
}
'@
Add-Type -TypeDefinition $fixture.Replace('__CLEAR__', $clear).Replace('__REFRESH__', $refresh).Replace('__READ__', $read) -CompilerOptions '/nowarn:0414'
[ProfileRefreshFixture]::Run()
Write-Output 'Teammate preview dispatch, cancellation, stale profile and failure checks passed.'

$clothing = Read-ProfileMethod "$patch.ProfileOptions.cs" 'GetTeammateClothingOptions'
$clothingFixture = @'
using System;
using System.Collections.Generic;
using System.Linq;
using MongoID = System.String;
using dropDownItem = EFT.Customization.Suite;
enum EPlayerSide { Bear, Usec, Savage }
namespace EFT.Customization
{
    class Suite
    {
        public string Id, MainBodyPartItem;
        public T TryCast<T>() where T : class => this as T;
    }
    class UpperBodySuit : Suite { }
    class LowerBodySuit : Suite { }
}
namespace EFT
{
    class CustomizationSolver
    {
        public Dictionary<string, dropDownItem> _customizationSuiteTemplates = new();
        public Dictionary<EPlayerSide, List<dropDownItem>> Unlocked = new();
        public IEnumerable<dropDownItem> GetAvailableSuites(EPlayerSide side, string version) => Unlocked[side];
    }
}
public static class TeammateClothingFixture
{
    __CLOTHING__
    public static void Run()
    {
        var solver = new EFT.CustomizationSolver();
        var jacket = new EFT.Customization.UpperBodySuit { Id = "jacket", MainBodyPartItem = "body" };
        var pants = new EFT.Customization.LowerBodySuit { Id = "rangemaster", MainBodyPartItem = "feet" };
        var shirt = new EFT.Customization.UpperBodySuit { Id = "shirt", MainBodyPartItem = "shirtBody" };
        var jeans = new EFT.Customization.LowerBodySuit { Id = "jeans", MainBodyPartItem = "jeansFeet" };
        foreach (var item in new dropDownItem[] { jacket, pants, shirt, jeans })
            solver._customizationSuiteTemplates.Add(item.Id, item);
        solver.Unlocked[EPlayerSide.Bear] = new() { shirt };
        solver.Unlocked[EPlayerSide.Usec] = new() { jeans };
        solver.Unlocked[EPlayerSide.Savage] = new() { shirt };
        void Check(string body, string feet, params string[] expected)
        {
            var ids = GetTeammateClothingOptions(solver, "test", body, feet).Select(s => s.Id).ToArray();
            if (ids.Length != expected.Length || !new HashSet<string>(ids).SetEquals(expected))
                throw new Exception($"Unexpected clothing for {body}/{feet}: {string.Join(", ", ids)}");
        }
        Check("body", "feet", "jacket", "rangemaster", "shirt", "jeans");
        Check("body", "jeansFeet", "jacket", "shirt", "jeans");
        Check("shirtBody", "feet", "rangemaster", "shirt", "jeans");
        Check("shirtBody", "jeansFeet", "shirt", "jeans");
        solver.Unlocked[EPlayerSide.Usec].Add(pants);
        Check("shirtBody", "jeansFeet", "shirt", "jeans", "rangemaster");
    }
}
'@
Add-Type -TypeDefinition $clothingFixture.Replace('__CLOTHING__', $clothing)
[TeammateClothingFixture]::Run()
Write-Output 'Teammate clothing checks passed for equipped pieces, replacements, duplicates and later unlocks.'
