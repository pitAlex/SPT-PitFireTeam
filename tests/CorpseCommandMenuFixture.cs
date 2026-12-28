using System;
using System.Reflection;

namespace UnityEngine { static class Time { public static float unscaledTime; } }
class PatchPostfix : Attribute { }
abstract class ModulePatch { protected abstract MethodBase GetTargetMethod(); }
static class AccessTools { public static MethodInfo Method(Type t, string name) => t.GetMethod(name); }
class Native { public IntPtr Pointer; public T TryCast<T>() where T : class => this as T; }
class Corpse : Native { public bool HasWeapon; }
class AvailableInteractionState : Native { public int Selected; }
class Player { public Corpse InteractableObject; }
class Binding { public AvailableInteractionState Value; }
class GamePlayerOwner : Native
{
    public Player Player = new Player();
    public Binding AvailableInteractionState = new Binding();
    public int Refreshes;
    public bool Eligible;
    public void InteractionsChangedHandler()
    {
        Refreshes++;
        AvailableInteractionState.Value.Selected = 0;
        BuildMenu();
    }
    public void BuildMenu()
    {
        var target = Player.InteractableObject;
        FollowerLootInteractionRefreshPatch.TrackMenu(this, target, AvailableInteractionState.Value,
            Eligible, Eligible && target.HasWeapon);
    }
}
class ActionPanel { public GamePlayerOwner _owner; public void Update() { } }
static class FollowerLootInteractionPatch
{
    public static bool CanShow(GamePlayerOwner owner, Corpse target) => owner.Eligible;
    public static bool HasWeapon(Corpse target) => target.HasWeapon;
}
namespace Modules { static class Logger { public static void LogError(string message) => throw new Exception(message); } }

/* REFRESH PATCH */

static class CorpseCommandMenuFixture
{
    static int checks;
    static void Check(bool success, string name) { if (!success) throw new Exception(name); checks++; }
    static void Main()
    {
        var tick = typeof(FollowerLootInteractionRefreshPatch).GetMethod("Postfix", BindingFlags.Static | BindingFlags.NonPublic);
        var owner = new GamePlayerOwner { Pointer = (IntPtr)1, Eligible = true };
        var menu = new AvailableInteractionState { Pointer = (IntPtr)2, Selected = 4 };
        owner.AvailableInteractionState.Value = menu;
        Corpse Body(int id, bool weapon) => new Corpse { Pointer = (IntPtr)id, HasWeapon = weapon };
        void Poll(float delay)
        {
            UnityEngine.Time.unscaledTime += delay;
            // Every tick may receive a new managed ActionPanel for the same native panel.
            tick.Invoke(null, new object[] { new ActionPanel { _owner = owner } });
        }
        owner.Player.InteractableObject = Body(3, true);
        owner.BuildMenu();
        for (int i = 0; i < 12; i++)
        {
            owner.Player.InteractableObject = Body(3, true);
            Poll(0.25f);
            Check(owner.Refreshes == 0 && menu.Selected == 4, "Stable corpse keeps the scrolled command");
        }
        owner.Player.InteractableObject = Body(3, false);
        Poll(0.125f);
        Check(owner.Refreshes == 0, "Weapon checks remain throttled");
        Poll(0.125f);
        Check(owner.Refreshes == 1, "Last weapon removed updates CMD options");
        menu.Selected = 2;
        Poll(0.25f);
        Check(owner.Refreshes == 1 && menu.Selected == 2, "No repeat redraw after rebuilding");
        owner.Eligible = false;
        Poll(0.25f);
        Check(owner.Refreshes == 2, "Losing last eligible follower hides commands");
        owner.Player.InteractableObject = Body(3, true);
        Poll(0.25f);
        Check(owner.Refreshes == 2, "Hidden weapon commands do not cause redraws");
        owner.Eligible = true;
        Poll(0.25f);
        Check(owner.Refreshes == 3, "New eligible follower enables commands");
        owner.Player.InteractableObject = Body(4, false);
        Poll(0.25f);
        Check(owner.Refreshes == 3, "Changing targets leaves the new menu to EFT");
        owner.Player.InteractableObject = Body(3, false);
        owner.AvailableInteractionState.Value = new AvailableInteractionState { Pointer = (IntPtr)5 };
        Poll(0.25f);
        Check(owner.Refreshes == 3, "Stale timer cannot rebuild a different active menu");
        Console.WriteLine($"Corpse command menu: {checks} checks passed.");
    }
}
