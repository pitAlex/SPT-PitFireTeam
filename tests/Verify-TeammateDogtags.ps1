param([string]$RepositoryRoot = (Split-Path $PSScriptRoot -Parent))
$ErrorActionPreference = 'Stop'
$patch = Get-Content -Raw (Join-Path $RepositoryRoot 'client/Patches/TeammateCorpseDogtagPatch.cs')
$identity = Get-Content -Raw (Join-Path $RepositoryRoot 'client/Patches/TeammateCorpseIdentity.cs')
$snapshot = Get-Content -Raw (Join-Path $RepositoryRoot 'client/Modules/FollowerDeathEscapeResolver.GearSnapshot.cs')
function Get-DogtagTestMember($source, $pattern) {
    $match = [regex]::Matches($source, "(?ms)^        $pattern.*?^        \}")
    if ($match.Count -ne 1) { throw "Expected one implementation of $pattern" }
    return $match[0].Value
}
$fixture = @'
using System;
using System.Collections.Generic;

// Model native types behind base wrappers. CLR type tests on these wrappers must fail.
class Il2CppObjectBase
{
    public object Native;
    public T TryCast<T>() where T : class => (Native ?? this) as T;
}
interface IItemOwner { }
class OwnerView : Il2CppObjectBase, IItemOwner { }
class CorpseItemController : Il2CppObjectBase, IItemOwner { public string KilledProfileID; }
class Item : Il2CppObjectBase { public long Pointer; public ItemAddress CurrentAddress; }
class ItemAddress { public ContainerView Container; }
class ContainerView { public Item ParentItem; }
class Slot { public Item ContainedItem; }
class Dogtag : Item { }
enum EquipmentSlot { Dogtag }
class InventoryEquipment : Item
{
    public IItemOwner Owner;
    public Slot Tag = new Slot();
    public Slot GetSlot(EquipmentSlot slot) => Tag;
}
class Follower { public bool IsSquadMate; }
static class BossPlayers
{
    public static object Instance;
    public static Follower GetFollowerByProfileId(string id) =>
        id == "saved" ? new Follower { IsSquadMate = true } : id == "recruit" ? new Follower() : null;
}
static class FollowerDeathEscapeResolver
{
    public class Fallen { public string ProfileId; }
    static readonly object FallenSnapshotLock = new object();
    public static readonly List<Fallen> FallenSquadmateInfos = new List<Fallen> { new Fallen { ProfileId = "fallen" } };
    /* FALLEN */
}
static class TeammateCorpseIdentity
{
    /* IDENTITY */
}
class pitFireTeam
{
    public static pitFireTeam Log = new pitFireTeam();
    public void LogError(object error) => throw new Exception(error.ToString());
}
public static class DogtagChecks
{
    /* GUARD */
    public static void Run()
    {
        int checks = 0;
        var owner = new CorpseItemController { KilledProfileID = "saved" };
        var equipment = new InventoryEquipment { Owner = new OwnerView { Native = owner } };
        var container = new ContainerView { ParentItem = new Item { Native = equipment } };
        var tag = new Item { Native = new Dogtag(), Pointer = 11, CurrentAddress = new ItemAddress { Container = container } };
        equipment.Tag.ContainedItem = new Item { Pointer = 11 };
        void Check(string name, bool expected)
        {
            if (IsTeammateCorpseDogtag(tag) != expected) throw new Exception(name);
            checks++;
        }
        Check("outside raid", false);
        BossPlayers.Instance = new object();
        Check("saved teammate, separate wrappers", true);
        owner.KilledProfileID = "recruit";
        Check("field recruit", false);
        owner.KilledProfileID = "enemy";
        Check("enemy PMC", false);
        owner.KilledProfileID = "fallen";
        Check("fallen teammate after roster removal", true);
        equipment.Tag.ContainedItem.Pointer = 12;
        Check("different item in tag slot", false);
        equipment.Tag.ContainedItem.Pointer = 11;
        container.ParentItem.Native = new Item();
        Check("backpack cargo", false);
        container.ParentItem.Native = equipment;
        equipment.Owner = new OwnerView();
        Check("live inventory", false);
        equipment.Owner = owner;
        Check("concrete corpse owner", true);
        tag.Native = new Item();
        Check("ordinary gear", false);
        tag.Native = new Dogtag();
        FollowerDeathEscapeResolver.FallenSquadmateInfos.Clear();
        Check("raid cleanup", false);
        Console.WriteLine($"{checks} teammate dogtag checks passed with simulated IL2CPP wrappers.");
    }
}
'@
$fixture = $fixture.Replace('/* GUARD */', (Get-DogtagTestMember $patch 'public static bool IsTeammateCorpseDogtag').Replace('public static bool', 'internal static bool'))
$fixture = $fixture.Replace('/* FALLEN */', (Get-DogtagTestMember $snapshot 'internal static bool IsFallenSquadmate'))
$fixture = $fixture.Replace('/* IDENTITY */', ((Get-DogtagTestMember $identity 'public static bool IsTeammateCorpseEquipment') +
    [Environment]::NewLine + (Get-DogtagTestMember $identity 'public static bool IsTeammateCorpseOwner')))
Add-Type -TypeDefinition $fixture
[DogtagChecks]::Run()
