using System;
using System.Linq;
using System.Reflection;
using EFT;
using EFT.Interactive;
using EFT.InventoryLogic;
using EFT.UI;
using HarmonyLib;
using pitTeam.Modules;
using SPTushonka.Reflection.Patching;

namespace pitTeam.Patches
{
    internal sealed class FollowerLootInteractionPatch : ModulePatch
    {
        protected override MethodBase GetTargetMethod() => AccessTools.Method(
            typeof(InteractionContextHelper), nameof(InteractionContextHelper.GetAvailableActions),
            new[] { typeof(GamePlayerOwner), typeof(IInteractive) });

        [PatchPostfix]
        private static void Postfix(GamePlayerOwner owner, IInteractive interactive, AvailableInteractionState __result)
        {
            try
            {
                if (__result?.Actions == null || interactive is not Corpse corpse || owner?.Player?.IsYourPlayer != true) return;
                bool visible = CanShow(owner, corpse);
                bool hasWeapon = visible && HasWeapon(corpse);
                FollowerLootInteractionRefreshPatch.TrackMenu(owner, corpse, __result, visible, hasWeapon);
                if (!visible) return;
                Add(FollowerLootMode.Normal, "LootActionCheckHim");
                if (hasWeapon) Add(FollowerLootMode.LootAndGetWeapon, "LootActionAndWeapon");
                Add(FollowerLootMode.LootAndGetGear, "LootActionAndGear");
                if (hasWeapon) Add(FollowerLootMode.GetWeapon, "LootActionWeapon");
                Add(FollowerLootMode.GetGear, "LootActionGear");

                void Add(FollowerLootMode mode, string key)
                {
                    __result.Actions.Add(new InteractionAction
                    {
                        Name = pitFireTeam.GetSocialUiText(key),
                        Action = new System.Action(() => Execute(owner, corpse, mode))
                    });
                }
            }
            catch (Exception ex)
            {
                Modules.Logger.LogError($"Follower loot interaction failed: {ex}");
            }
        }

        internal static bool CanShow(GamePlayerOwner owner, IInteractive target)
        {
            if (target is not Corpse || owner?.Player?.IsYourPlayer != true || owner.Player.HealthController?.IsAlive != true)
                return false;
            return FollowerLootCommandPolicy.HasBodyContainerSupport(BossPlayers.GetBoss(owner.Player.ProfileId)?.FollowerBots);
        }

        internal static bool HasWeapon(Corpse corpse)
        {
            Item root = corpse?.ItemOwner?.RootItem;
            return root is CompoundItem && root.GetAllItems()
                .Any(item => item is Weapon && item.GetItemComponent<KnifeComponent>() == null);
        }

        private static void Execute(GamePlayerOwner owner, Corpse target, FollowerLootMode mode)
        {
            try
            {
                // Capture the displayed target; never dispatch against the mutable quick-menu target.
                if (target == null || owner?.Player?.InteractableObject?.Pointer != target.Pointer) return;
                if (!CanShow(owner, target))
                {
                    if (owner?.Player?.IsYourPlayer == true && owner.Player.HealthController?.IsAlive == true)
                    {
                        var unavailableBoss = BossPlayers.GetBoss(owner.Player.ProfileId);
                        FollowerLootCommandPolicy.TryRefuseBodyContainer(owner.Player, unavailableBoss?.realPlayer, unavailableBoss?.FollowerBots);
                    }
                    return;
                }
                if ((mode == FollowerLootMode.GetWeapon || mode == FollowerLootMode.LootAndGetWeapon) &&
                    !HasWeapon(target)) return;
                var boss = BossPlayers.GetBoss(owner.Player.ProfileId);
                boss.SayLootInteraction(owner.Player, target, mode);
            }
            catch (Exception ex)
            {
                Modules.Logger.LogError($"Follower loot interaction command failed: {ex}");
            }
        }
    }

    internal sealed class FollowerLootInteractionRefreshPatch : ModulePatch
    {
        // The local player has one active action menu. Managed wrappers may change
        // between frames, so bind the displayed options to the native menu itself.
        private static IntPtr ownerId, corpseId, menuId;
        private static float nextCheck;
        private static bool displayed, weaponDisplayed;

        internal static void TrackMenu(GamePlayerOwner owner, Corpse corpse, AvailableInteractionState menu,
            bool visible, bool hasWeapon)
        {
            ownerId = owner.Pointer;
            corpseId = corpse.Pointer;
            menuId = menu.Pointer;
            displayed = visible;
            weaponDisplayed = hasWeapon;
            nextCheck = UnityEngine.Time.unscaledTime + 0.25f;
        }

        protected override MethodBase GetTargetMethod() => AccessTools.Method(typeof(ActionPanel), nameof(ActionPanel.Update));

        [PatchPostfix]
        private static void Postfix(ActionPanel __instance)
        {
            try
            {
                if (menuId == IntPtr.Zero || UnityEngine.Time.unscaledTime < nextCheck) return;
                nextCheck = UnityEngine.Time.unscaledTime + 0.25f;
                var owner = __instance._owner;
                if (owner?.Pointer != ownerId || owner.AvailableInteractionState?.Value?.Pointer != menuId) return;
                var current = owner.Player?.InteractableObject;
                if (current == null || current.Pointer != corpseId) return;
                var target = current.TryCast<Corpse>();
                if (target == null) return;
                bool visible = FollowerLootInteractionPatch.CanShow(owner, target);
                bool hasWeapon = visible && FollowerLootInteractionPatch.HasWeapon(target);
                if (displayed == visible && weaponDisplayed == hasWeapon) return;

                // InteractionsChangedHandler resets the selection. Only a change
                // in the actual CMD rows warrants a rebuild. The builder re-arms us.
                menuId = IntPtr.Zero;
                owner.InteractionsChangedHandler();
            }
            catch (Exception ex)
            {
                Modules.Logger.LogError($"Follower loot interaction refresh failed: {ex}");
            }
        }
    }
}
