using System;
using System.Collections.Generic;
using System.Linq;
using EFT;
using EFT.InventoryLogic;

namespace pitTeam.Modules
{
    internal static class FollowerLootedPrimaryWeaponBinding
    {
        /* RECONCILE */

        private static void Check(bool condition, string message)
        {
            if (!condition) throw new Exception(message);
        }
        internal static void Main()
        {
            int checks = 0;
            foreach (bool supplied in new[] { false, true })
            foreach (bool promote in new[] { false, true })
            {
                var bot = new BotOwner();
                var first = new Weapon { Rounds = 30 }; var second = new Weapon { Rounds = supplied ? 60 : 0 };
                var kit = bot.GetPlayer.InventoryController.Inventory.Equipment;
                kit.GetSlot(EquipmentSlot.FirstPrimaryWeapon).ContainedItem = promote ? second : first;
                kit.GetSlot(EquipmentSlot.SecondPrimaryWeapon).ContainedItem = promote ? first : second;
                bot.WeaponManager.info[EquipmentSlot.Holster] = new BotWeaponInfo(bot, new Weapon(), EquipmentSlot.Holster, null);
                var draw = ReconcileExchangedEquipment(bot);
                foreach (var slot in new[] { EquipmentSlot.FirstPrimaryWeapon, EquipmentSlot.SecondPrimaryWeapon })
                {
                    Check(bot.WeaponManager.info[slot].weapon == kit.GetSlot(slot).ContainedItem,
                        "Every occupied shoulder is registered against its actual weapon, including zero-ammo weapons"); checks++;
                    Check(bot.WeaponManager.info[slot].Slot == slot, "Re-registration must update the native record's slot"); checks++;
                }
                Check(!bot.WeaponManager.info.ContainsKey(EquipmentSlot.Holster), "Removed slots cannot retain a stale weapon record"); checks++;
                var expected = promote && supplied ? second : first;
                Check(bot.WeaponManager.Selector.Updates == 1 && draw == expected &&
                    bot.WeaponManager._currentWeaponInfo.weapon == expected,
                    "Selector and current weapon are refreshed after final slot assignment"); checks++;
            }
            foreach (int pistolRounds in new[] { 0, 15 })
            foreach (int rifleReserve in new[] { 0, 30 })
            {
                var bot = new BotOwner();
                var kit = bot.GetPlayer.InventoryController.Inventory.Equipment;
                var rifle = new Weapon { Reserve = rifleReserve };
                var pistol = new Weapon { Rounds = pistolRounds, Reserve = 15 };
                kit.GetSlot(EquipmentSlot.SecondPrimaryWeapon).ContainedItem = rifle;
                kit.GetSlot(EquipmentSlot.Holster).ContainedItem = pistol;
                var expected = pistolRounds > 0 || rifleReserve == 0 ? EquipmentSlot.Holster : EquipmentSlot.SecondPrimaryWeapon;
                var draw = ReconcileExchangedEquipment(bot);
                Check(bot.WeaponManager.info[EquipmentSlot.SecondPrimaryWeapon].weapon == rifle,
                    "Storage-only rifle stays registered"); checks++;
                Check(bot.WeaponManager.Selector._mainWeapon == expected && bot.WeaponManager.Selector._lastEquipmentSlot == expected &&
                    bot.WeaponManager._currentWeaponInfo.Slot == expected && draw == kit.GetSlot(expected).ContainedItem,
                    "Hands and selector prefer loaded, then reloadable weapons over empty storage"); checks++;
            }
            foreach (bool damaged in new[] { false, true })
            {
                var bot = new BotOwner();
                var kit = bot.GetPlayer.InventoryController.Inventory.Equipment;
                var rifle = new Weapon { Rounds = damaged ? 30 : 0 };
                if (damaged) rifle.Repair.Durability = 0;
                var pistol = new Weapon();
                kit.GetSlot(EquipmentSlot.FirstPrimaryWeapon).ContainedItem = rifle;
                kit.GetSlot(EquipmentSlot.Holster).ContainedItem = pistol;
                Check(ReconcileExchangedEquipment(bot) == (damaged ? pistol : rifle),
                    "All-empty fallback preserves slot order and avoids destroyed guns when possible"); checks++;
            }
            Console.WriteLine("Gear Swap native weapon-record reconciliation: " + checks + " production-method checks passed; not live selector behavior.");
        }
    }
    internal static class FollowerWeaponPrimaryReadiness
    {
        internal static (int InsertedContribution, int TotalContribution) EvaluateActual(InventoryController inventory, Weapon weapon) =>
            (weapon.Rounds, weapon.Rounds + weapon.Reserve);
    }
}
namespace EFT
{
    public enum EquipmentSlot { FirstPrimaryWeapon, SecondPrimaryWeapon, Holster }
    public sealed class BotOwner { public BotWeaponManager WeaponManager = new BotWeaponManager(); public Player GetPlayer = new Player(); }
    public sealed class Player { public InventoryController InventoryController = new InventoryController(); }
    public sealed class InventoryController { public Inventory Inventory = new Inventory(); }
    public sealed class Inventory { public InventoryEquipment Equipment = new InventoryEquipment(); }
    public sealed class BotWeaponInfo
    {
        public Weapon weapon; public EquipmentSlot Slot;
        public BotWeaponInfo(BotOwner bot, Weapon item, EquipmentSlot slot, Func<Weapon.EFireMode, bool> mode) { weapon = item; Slot = slot; }
    }
    public sealed class BotWeaponManager
    {
        public Dictionary<EquipmentSlot, BotWeaponInfo> info = new Dictionary<EquipmentSlot, BotWeaponInfo>();
        public BotWeaponSelector Selector = new BotWeaponSelector(); public BotWeaponInfo _currentWeaponInfo;
        public bool ChangeToMode(Weapon.EFireMode mode) { return true; }
    }
    public sealed class BotWeaponSelector
    {
        public int Updates; public EquipmentSlot _mainWeapon, _lastEquipmentSlot; public float _nextChangeTime;
        public bool IsWeaponReady; public void UpdateWeaponsList() { Updates++; }
    }
}
namespace EFT.InventoryLogic
{
    public class RepairableComponent { public float Durability = 100; }
    public class Weapon
    {
        public enum EFireMode { Single }
        public int Rounds, Reserve;
        public List<object> MissingVitalParts = new List<object>();
        public RepairableComponent Repair = new RepairableComponent();
        public T GetItemComponent<T>() where T : class => Repair as T;
    }
    public sealed class Slot { public object ContainedItem; }
    public sealed class InventoryEquipment
    {
        private readonly Dictionary<EquipmentSlot, Slot> _slots = Enum.GetValues(typeof(EquipmentSlot)).Cast<EquipmentSlot>().ToDictionary(slot => slot, _ => new Slot());
        public Slot GetSlot(EquipmentSlot slot) => _slots[slot];
    }
}
