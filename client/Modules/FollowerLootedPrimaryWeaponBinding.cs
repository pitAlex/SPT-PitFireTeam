using Comfort.Common;
using Diz.LanguageExtensions;
using EFT;
using EFT.InventoryLogic;
using pitTeam.Utils;
using System;
using System.Linq;

namespace pitTeam.Modules
{
    internal static class FollowerLootedPrimaryWeaponBinding
    {
        // Manual exchange can remove/replace occupied slots, unlike add-only loot acquisition.
        // Call only after inventory commit, with hands released and native weapon updates held.
        internal static Weapon ReconcileExchangedEquipment(BotOwner bot)
        {
            var manager = bot.WeaponManager;
            var inventory = bot.GetPlayer.InventoryController;
            var equipment = inventory.Inventory.Equipment;
            EquipmentSlot? main = null;
            var bestPriority = DrawPriority.None;
            foreach (EquipmentSlot slot in new[] { EquipmentSlot.FirstPrimaryWeapon, EquipmentSlot.SecondPrimaryWeapon, EquipmentSlot.Holster })
            {
                if (equipment.GetSlot(slot).ContainedItem is Weapon weapon)
                {
                    manager.info[slot] = new BotWeaponInfo(bot, weapon, slot, new System.Func<Weapon.EFireMode, bool>(manager.ChangeToMode));
                    // A stored weapon needs a native record even when it cannot be drawn for combat.
                    // Preserve slot order within each tier, including the all-empty reload fallback.
                    if (bestPriority == DrawPriority.Loaded || weapon.MissingVitalParts.Any()) continue;
                    var priority = DrawPriority.Damaged;
                    if ((weapon.GetItemComponent<RepairableComponent>()?.Durability ?? 1f) > 0f)
                    {
                        var readiness = FollowerWeaponPrimaryReadiness.EvaluateActual(inventory, weapon);
                        priority = readiness.InsertedContribution > 0 ? DrawPriority.Loaded :
                            readiness.TotalContribution > 0 ? DrawPriority.Reloadable : DrawPriority.Empty;
                    }
                    if (priority > bestPriority)
                    {
                        main = slot;
                        bestPriority = priority;
                    }
                }
                else manager.info.Remove(slot);
            }
            if (!main.HasValue) throw new InvalidOperationException("Exchanged equipment has no complete firearm.");
            manager.Selector.UpdateWeaponsList();
            manager.Selector._mainWeapon = main.Value;
            manager.Selector._lastEquipmentSlot = main.Value;
            manager._currentWeaponInfo = manager.info[main.Value];
            manager.Selector._nextChangeTime = 0f;
            manager.Selector.IsWeaponReady = true;
            return (Weapon)equipment.GetSlot(main.Value).ContainedItem;
        }

        private enum DrawPriority { None, Damaged, Empty, Reloadable, Loaded }

        private const int SwitchMaxAttempts = 8;
        private const int TransientSwitchMaxAttempts = 40;
        private const int StuckSelectorRecoveryAttempt = 6;
        private const int StuckSelectorRecoveryInterval = 6;
        private const int PostLootPromotionMaxAttempts = 12;
        private const float SwitchRetryDelaySeconds = 0.45f;
        private const float PostLootSelectionDelaySeconds = 2f;

        internal static void RebindAndSelect(BotOwner bot, Weapon weapon, string context)
        {
            if (!TryRebindWeaponInfo(bot, weapon, context, out string reason))
            {
                Logger.LogInfo($"[LootCommand] Skipped looted primary rebind ({context}): {reason}");
                return;
            }

            TryEnsureSelected(bot, weapon, context, 0);
        }

        internal static void SelectAfterLootCompletion(
            BotOwner bot,
            Weapon weapon,
            string context)
        {
            if (weapon == null)
            {
                return;
            }

            if (bot?.AITaskManager == null)
            {
                RunPostLootSelection(bot, weapon, context);
                return;
            }

            try
            {
                // The item transaction has completed, but EFT can keep the inventory/request
                // controller occupied until the next UI/interaction tick. Wait for that release,
                // then apply the same recovery reset used by the Attention command before asking
                // vanilla BotWeaponSelector to take the new primary.
                bot.AITaskManager.RegisterDelayedTask(
                    bot,
                    PostLootSelectionDelaySeconds,
                    () => RunPostLootSelection(bot, weapon, context));
                Logger.LogInfo(
                    $"[LootCommand][WeaponRegistration] follower='{bot.Profile?.Nickname ?? bot.ProfileId ?? "unknown"}' " +
                    $"weapon={weapon.TemplateId} context={context} result=postLootSelectionQueued " +
                    $"delay={PostLootSelectionDelaySeconds:0.0}");
            }
            catch (Exception ex)
            {
                Logger.LogInfo(
                    $"[LootCommand] Post-loot primary selection could not be queued for " +
                    $"'{bot?.Profile?.Nickname ?? bot?.ProfileId ?? "unknown"}' ({context}): {ex.Message}");
            }
        }

        internal static void PromoteSecondaryAfterLootCompletion(
            BotOwner bot,
            Weapon weapon,
            string context)
        {
            if (weapon == null)
            {
                return;
            }

            if (bot?.AITaskManager == null)
            {
                RunPostLootSecondaryPromotion(bot, weapon, context, 0);
                return;
            }

            try
            {
                bot.AITaskManager.RegisterDelayedTask(
                    bot,
                    PostLootSelectionDelaySeconds,
                    () => RunPostLootSecondaryPromotion(bot, weapon, context, 0));
                Logger.LogInfo(
                    $"[LootCommand][WeaponRegistration] follower='{bot.Profile?.Nickname ?? bot.ProfileId ?? "unknown"}' " +
                    $"weapon={weapon.TemplateId} context={context} result=postLootPromotionQueued " +
                    $"delay={PostLootSelectionDelaySeconds:0.0}");
            }
            catch (Exception ex)
            {
                Logger.LogInfo(
                    $"[LootCommand] Post-loot secondary promotion could not be queued for " +
                    $"'{bot?.Profile?.Nickname ?? bot?.ProfileId ?? "unknown"}' ({context}): {ex.Message}");
            }
        }

        private static void RunPostLootSecondaryPromotion(
            BotOwner bot,
            Weapon weapon,
            string context,
            int attempt)
        {
            if (!CanContinueWeaponSwitch(bot, out string inactiveReason))
            {
                LogAbortedSwitch(bot, weapon, context, inactiveReason);
                return;
            }

            InventoryController inventory = bot.GetPlayer?.InventoryController;
            InventoryEquipment equipment = inventory?.Inventory?.Equipment;
            Slot primarySlot = equipment?.GetSlot(EquipmentSlot.FirstPrimaryWeapon);
            Weapon slottedPrimary = primarySlot?.ContainedItem as Weapon;
            if (IsSameItem(slottedPrimary, weapon))
            {
                RebindAndSelect(bot, weapon, context);
                return;
            }

            Weapon slottedSecondary = equipment?.GetSlot(EquipmentSlot.SecondPrimaryWeapon)?.ContainedItem as Weapon;
            if (inventory == null || primarySlot == null || primarySlot.Deleted)
            {
                LogPostLootPromotionStopped(bot, weapon, context, "inventoryMissing");
                return;
            }

            if (slottedPrimary != null)
            {
                LogPostLootPromotionStopped(bot, weapon, context, "primaryOccupied");
                return;
            }

            if (!IsSameItem(slottedSecondary, weapon))
            {
                LogPostLootPromotionStopped(bot, weapon, context, "weaponNotInSecondary");
                return;
            }

            WeaponPrimaryReadinessSnapshot readiness = FollowerWeaponPrimaryReadiness.EvaluateActual(
                inventory,
                weapon,
                ammo => !InteractableObjects.IsStrictCargoItem(bot, ammo));
            if (readiness == null || !readiness.PrimaryReady || readiness.RequiresMagazineLoad)
            {
                LogPostLootPromotionStopped(
                    bot,
                    weapon,
                    context,
                    readiness?.Reason ?? "readinessMissing");
                return;
            }

            if (attempt == 0)
            {
                // Loot completion has cleared request ownership. Apply the same narrow reset used
                // by Attention before attempting the slot move so combat memory cannot postpone a
                // command-owned equip until the fight ends.
                FollowerRecovery.SoftReset(bot);
            }

            BotWeaponManager weaponManager = bot.WeaponManager;
            BotWeaponSelector selector = weaponManager?.Selector;
            Weapon activeWeapon = weaponManager?.ShootController?.Item ?? weaponManager?.CurrentWeapon;
            string busyReason = selector == null
                ? "selectorMissing"
                : selector.IsChanging
                ? "selectorChanging"
                : weaponManager.Reload?.Reloading == true
                ? "reloading"
                : !weaponManager.CanChangeHands()
                ? "handsBusy"
                : IsSameItem(activeWeapon, weapon)
                ? "secondaryInHands"
                : string.Empty;
            if (!string.IsNullOrEmpty(busyReason))
            {
                QueuePostLootPromotionRetry(bot, weapon, context, attempt, busyReason);
                return;
            }

            Error locationError;
            ItemAddress primaryAddress = primarySlot.FindLocationForItem(weapon, out locationError);
            if (primaryAddress == null)
            {
                LogPostLootPromotionStopped(bot, weapon, context, "noPrimaryAddress");
                return;
            }

            Diz.LanguageExtensions.OperationResult<EFT.InventoryLogic.MoveResult> moveResult =
                EFT.InventoryLogic.ItemManipulator.Move(weapon, primaryAddress, inventory, true);
            if (moveResult.Failed ||
                moveResult.Value.ItemsDestroyRequired ||
                !inventory.CanExecute(moveResult.Value))
            {
                QueuePostLootPromotionRetry(bot, weapon, context, attempt, "moveRejected");
                return;
            }

            Logger.LogInfo(
                $"[LootCommand][Readiness] follower='{bot.Profile?.Nickname ?? bot.ProfileId ?? "unknown"}' " +
                $"weapon={weapon.TemplateId} evaluation=postLootSecondaryPromotion " +
                $"destination=FirstPrimaryWeapon decisionReason=ready attempt={attempt} " +
                readiness.ToDiagnosticString());
            inventory.RunNetworkTransaction(
                moveResult.Value,
                new Action<Comfort.Common.IResult>(result =>
                {
                    Weapon completedPrimary = bot.GetPlayer?.InventoryController?.Inventory?.Equipment
                        ?.GetSlot(EquipmentSlot.FirstPrimaryWeapon)?.ContainedItem as Weapon;
                    if (result?.Succeed != true && !IsSameItem(completedPrimary, weapon))
                    {
                        LogPostLootPromotionStopped(bot, weapon, context, "transactionFailed");
                        return;
                    }

                    bot.WeaponManager?.UpdateWeaponsList();
                    RebindAndSelect(bot, weapon, context);
                }));
        }

        private static void QueuePostLootPromotionRetry(
            BotOwner bot,
            Weapon weapon,
            string context,
            int attempt,
            string reason)
        {
            if (attempt >= PostLootPromotionMaxAttempts || bot?.AITaskManager == null)
            {
                LogPostLootPromotionStopped(bot, weapon, context, reason);
                return;
            }

            try
            {
                bot.AITaskManager.RegisterDelayedTask(
                    bot,
                    SwitchRetryDelaySeconds,
                    () => RunPostLootSecondaryPromotion(bot, weapon, context, attempt + 1));
            }
            catch (Exception ex)
            {
                LogPostLootPromotionStopped(bot, weapon, context, ex.Message);
            }
        }

        [System.Diagnostics.Conditional("DEBUG")]
        private static void LogPostLootPromotionStopped(
            BotOwner bot,
            Weapon weapon,
            string context,
            string reason)
        {
            Logger.LogInfo(
                $"[LootCommand] Post-loot secondary promotion stopped for " +
                $"'{bot?.Profile?.Nickname ?? bot?.ProfileId ?? "unknown"}' ({context}): " +
                $"{weapon?.TemplateId ?? "unknown"} reason={reason}");
        }

        private static void RunPostLootSelection(
            BotOwner bot,
            Weapon weapon,
            string context)
        {
            if (!CanContinueWeaponSwitch(bot, out string inactiveReason))
            {
                LogAbortedSwitch(bot, weapon, context, inactiveReason);
                return;
            }

            // Attention uses this soft reset after clearing its command/combat ownership. Loot
            // completion has already cleared the loot command, so this is the equivalent narrow
            // recovery step without erasing enemy memory or playing Attention's voice response.
            FollowerRecovery.SoftReset(bot);
            RebindAndSelect(bot, weapon, context);
        }

        internal static void RegisterSupport(
            BotOwner bot,
            Weapon weapon,
            EquipmentSlot supportSlot,
            string context)
        {
            try
            {
                BotWeaponManager weaponManager = bot?.WeaponManager;
                BotWeaponSelector selector = weaponManager?.Selector;
                if (weaponManager == null || selector == null)
                {
                    Logger.LogInfo(
                        $"[LootCommand][WeaponRegistration] follower='{bot?.Profile?.Nickname ?? bot?.ProfileId ?? "unknown"}' " +
                        $"support={weapon?.TemplateId ?? "unknown"} context={context} result=skipped reason=weaponManagerMissing");
                    return;
                }

                // UpdateWeaponsList is the vanilla source of SupportWeapon and
                // CanChangeToSupportWeapons. The per-slot BotWeaponInfo still needs to be created
                // because this weapon was not present when the bot initialized.
                selector.UpdateWeaponsList();
                if (!TryRegisterTrackedSupportWeapon(
                        bot,
                        weaponManager,
                        selector,
                        weapon,
                        supportSlot,
                        context,
                        out string reason))
                {
                    Logger.LogInfo(
                        $"[LootCommand][WeaponRegistration] follower='{bot?.Profile?.Nickname ?? bot?.ProfileId ?? "unknown"}' " +
                        $"support={weapon?.TemplateId ?? "unknown"} context={context} result=skipped reason={reason}");
                }
                else if (supportSlot == EquipmentSlot.SecondPrimaryWeapon)
                {
                    // This is optional maintenance after native registration. A full
                    // vest cannot invalidate a successful pickup or unbind the gun.
                    TryMakeSecondaryReloadSpace(bot, weapon);
                }
            }
            catch (Exception ex)
            {
                Logger.LogInfo(
                    $"[LootCommand][WeaponRegistration] follower='{bot?.Profile?.Nickname ?? bot?.ProfileId ?? "unknown"}' " +
                    $"support={weapon?.TemplateId ?? "unknown"} context={context} result=failed reason={ex.Message}");
            }
        }

        private static void TryMakeSecondaryReloadSpace(BotOwner bot, Weapon weapon)
        {
            try
            {
                var inventory = bot.GetPlayer.InventoryController;
                var applied = FollowerMagazineRearrangement.ApplyPickup(inventory, weapon);
                if (applied == null) return;
                foreach (var result in applied)
                {
                    try { result.RaiseEvents(inventory, CommandStatus.Begin); }
                    catch (Exception ex) { Logger.LogError(ex); }
                    try { result.RaiseEvents(inventory, CommandStatus.Succeed); }
                    catch (Exception ex) { Logger.LogError(ex); }
                }
                Logger.LogInfo($"[LootCommand][ReloadSpace] follower={bot.ProfileId} moved={applied.Count}");
            }
            catch (Exception ex)
            {
                Logger.LogError($"[LootCommand][ReloadSpace] follower={bot.ProfileId} rearrangement failed: {ex}");
            }
        }

        private static bool TryRebindWeaponInfo(
            BotOwner bot,
            Weapon weapon,
            string context,
            out string reason)
        {
            reason = string.Empty;
            if (weapon == null)
            {
                reason = "weaponMissing";
                return false;
            }

            if (bot?.WeaponManager == null)
            {
                reason = "weaponManagerMissing";
                return false;
            }

            try
            {
                BotWeaponManager weaponManager = bot.WeaponManager;
                BotWeaponSelector selector = weaponManager.Selector;
                if (selector == null)
                {
                    reason = "selectorMissing";
                    return false;
                }

                Weapon slottedPrimary = bot.GetPlayer?.InventoryController?.Inventory?.Equipment
                    ?.GetSlot(EquipmentSlot.FirstPrimaryWeapon)?.ContainedItem as Weapon;
                if (!IsSameItem(slottedPrimary, weapon))
                {
                    reason = "weaponNotInPrimarySlot";
                    return false;
                }

                // EFT caches a bot's weapon roles at spawn. Refresh the physical slots, then
                // explicitly create the primary info record for this raid-looted weapon.
                selector.UpdateWeaponsList();
                if (!IsSameItem(selector.FirstPrimaryWeaponItem, weapon))
                {
                    reason = "selectorPrimaryCacheMismatch";
                    return false;
                }

                selector._mainWeapon = EquipmentSlot.FirstPrimaryWeapon;
                BotWeaponInfo mainInfo = new BotWeaponInfo(
                    bot,
                    weapon,
                    EquipmentSlot.FirstPrimaryWeapon,
                    new System.Func<Weapon.EFireMode, bool>(weaponManager.ChangeToMode));
                weaponManager.info[EquipmentSlot.FirstPrimaryWeapon] = mainInfo;

                TryRegisterTrackedSupportWeapon(
                    bot,
                    weaponManager,
                    selector,
                    null,
                    null,
                    context,
                    out _);

                if (weaponManager._currentWeaponInfo == null ||
                    selector.LastEquipmentSlot == EquipmentSlot.FirstPrimaryWeapon)
                {
                    weaponManager._currentWeaponInfo = mainInfo;
                }

                selector.IsWeaponReady = true;
                selector._nextChangeTime = 0f;
                reason = "ok";
                return true;
            }
            catch (Exception ex)
            {
                reason = ex.Message;
                return false;
            }
        }

        private static bool TryRegisterTrackedSupportWeapon(
            BotOwner bot,
            BotWeaponManager weaponManager,
            BotWeaponSelector selector,
            Weapon expectedSupportWeapon,
            EquipmentSlot? expectedSupportSlot,
            string context,
            out string reason)
        {
            reason = string.Empty;
            Weapon primaryWeapon = bot.GetPlayer?.InventoryController?.Inventory?.Equipment
                ?.GetSlot(EquipmentSlot.FirstPrimaryWeapon)?.ContainedItem as Weapon;
            EquipmentSlot supportSlot = expectedSupportSlot ?? selector._supportWeapon;
            if (supportSlot != EquipmentSlot.SecondPrimaryWeapon &&
                supportSlot != EquipmentSlot.Holster)
            {
                reason = "supportSlotInvalid";
                return false;
            }

            // SupportWeapon is vanilla's singular preferred fallback. When both support slots
            // are populated it normally remains SecondPrimaryWeapon, but the explicitly supplied
            // holster slot still needs its own reload/weapon record.
            if (!expectedSupportSlot.HasValue && selector._supportWeapon != supportSlot)
            {
                reason = "selectorSupportRoleMismatch";
                return false;
            }

            Weapon supportWeapon = bot.GetPlayer?.InventoryController?.Inventory?.Equipment
                ?.GetSlot(supportSlot)?.ContainedItem as Weapon;
            if (primaryWeapon == null)
            {
                reason = "primaryMissing";
                return false;
            }

            if (supportWeapon == null)
            {
                reason = "supportMissing";
                return false;
            }

            if (expectedSupportWeapon != null && !IsSameItem(expectedSupportWeapon, supportWeapon))
            {
                reason = "supportSlotMismatch";
                return false;
            }

            if (supportWeapon.GetItemComponent<KnifeComponent>() != null ||
                !InteractableObjects.IsLootedWeapon(bot, supportWeapon) ||
                InteractableObjects.IsStrictCargoItem(bot, supportWeapon))
            {
                reason = "supportNotEligible";
                return false;
            }

            Item cachedSupport = supportSlot == EquipmentSlot.Holster
                ? selector._holsterItem
                : selector.SecondPrimaryWeaponItem;
            if (!IsSameItem(cachedSupport, supportWeapon))
            {
                reason = "selectorSupportCacheMismatch";
                return false;
            }

            if (weaponManager.info.TryGetValue(
                    supportSlot,
                    out BotWeaponInfo existingInfo) &&
                IsSameItem(existingInfo?.weapon, supportWeapon))
            {
                reason = "alreadyRegistered";
                return true;
            }

            // Vanilla caches support weapon state at spawn. A raid-acquired secondary or holster
            // therefore needs a per-slot reload/weapon record after the physical move settles.
            BotWeaponInfo supportInfo = new BotWeaponInfo(
                bot,
                supportWeapon,
                supportSlot,
                new System.Func<Weapon.EFireMode, bool>(weaponManager.ChangeToMode));
            weaponManager.info[supportSlot] = supportInfo;
            Logger.LogInfo(
                $"[LootCommand][WeaponRegistration] follower='{bot.Profile?.Nickname ?? bot.ProfileId ?? "unknown"}' " +
                $"support={supportWeapon.TemplateId} context={context} result=registered " +
                $"supportSlot={supportSlot} selectorSupport={selector._supportWeapon} " +
                $"canChange={selector._canChangeToSupportWeapons}");
            reason = "registered";
            return true;
        }

        private static bool TryEnsureSelected(BotOwner bot, Weapon weapon, string context, int attempt)
        {
            try
            {
                if (!CanContinueWeaponSwitch(bot, out string inactiveReason))
                {
                    LogAbortedSwitch(bot, weapon, context, inactiveReason);
                    return false;
                }

                if (!TryRebindWeaponInfo(bot, weapon, context, out string rebindReason))
                {
                    LogFinalFailure(bot, weapon, context, attempt, rebindReason);
                    return false;
                }

                BotWeaponManager weaponManager = bot.WeaponManager;
                BotWeaponSelector selector = weaponManager.Selector;
                if (IsSelected(weaponManager, selector, weapon))
                {
                    Logger.LogInfo(
                        $"[LootCommand][WeaponRegistration] follower='{bot.Profile?.Nickname ?? bot.ProfileId ?? "unknown"}' " +
                        $"weapon={weapon.TemplateId} context={context} result=selected attempt={attempt}");
                    return true;
                }

                TryRecoverStuckSelectorTransition(bot, selector, attempt);
                string blockReason = GetSwitchBlockReason(weaponManager, selector);
                if (string.IsNullOrEmpty(blockReason))
                {
                    // CanChangeHands is intentionally not a prerequisite here. It includes broad
                    // interaction and controller-state checks which may remain false until EFT is
                    // asked to start a weapon process. ChangeToMain owns that scheduled vanilla
                    // hand-off and its OnWeaponTaken retry path.
                    blockReason = selector.ChangeToMain()
                        ? "switchRequested"
                        : "selectorRejectedChangeToMain";
                }

                // Inventory-driven weapon appearance and the selector callback are asynchronous.
                // Keep the short limit only for a non-transient ChangeToMain rejection.
                int maxAttempts = IsTransientSwitchBlockReason(blockReason)
                    ? TransientSwitchMaxAttempts
                    : SwitchMaxAttempts;
                if (attempt >= maxAttempts)
                {
                    LogFinalFailure(bot, weapon, context, attempt, blockReason);
                    return false;
                }

                QueueRetry(bot, weapon, context, attempt + 1);
                return false;
            }
            catch (Exception ex)
            {
                if (attempt >= SwitchMaxAttempts)
                {
                    LogFinalFailure(bot, weapon, context, attempt, ex.Message);
                }
                else
                {
                    QueueRetry(bot, weapon, context, attempt + 1);
                }

                return false;
            }
        }

        private static bool IsSelected(
            BotWeaponManager weaponManager,
            BotWeaponSelector selector,
            Weapon weapon)
        {
            Weapon activeWeapon = weaponManager?.ShootController?.Item ?? weaponManager?.CurrentWeapon;
            return selector?.LastEquipmentSlot == EquipmentSlot.FirstPrimaryWeapon &&
                   IsSameItem(activeWeapon, weapon) &&
                   IsSameItem(weaponManager?.MainWeaponInfo?.weapon, weapon);
        }

        private static string GetSwitchBlockReason(
            BotWeaponManager weaponManager,
            BotWeaponSelector selector)
        {
            if (weaponManager == null)
            {
                return "weaponManagerMissing";
            }

            if (selector == null)
            {
                return "selectorMissing";
            }

            if (selector.IsChanging)
            {
                return "selectorChanging";
            }

            if (!selector.IsWeaponReady)
            {
                return "weaponNotReady";
            }

            if (weaponManager.Reload?.Reloading == true)
            {
                return "reloading";
            }

            return string.Empty;
        }

        private static bool CanContinueWeaponSwitch(BotOwner bot, out string reason)
        {
            reason = string.Empty;
            if (bot == null)
            {
                reason = "botMissing";
                return false;
            }

            if (bot.IsDead)
            {
                reason = "botDead";
                return false;
            }

            if (bot.BotState != EBotState.Active)
            {
                reason = $"botState:{bot.BotState}";
                return false;
            }

            Player player = bot.GetPlayer;
            if (player == null)
            {
                reason = "playerMissing";
                return false;
            }

            if (player.HealthController?.IsAlive != true)
            {
                reason = "playerDead";
                return false;
            }

            if (player.HandsController == null)
            {
                reason = "handsControllerMissing";
                return false;
            }

            return true;
        }

        private static void TryRecoverStuckSelectorTransition(
            BotOwner bot,
            BotWeaponSelector selector,
            int attempt)
        {
            if (selector?.IsChanging != true ||
                attempt < StuckSelectorRecoveryAttempt ||
                (attempt - StuckSelectorRecoveryAttempt) % StuckSelectorRecoveryInterval != 0)
            {
                return;
            }

            try
            {
                // LootingBots uses the same recovery after inventory-driven weapon changes. Give
                // the normal draw animation several ticks first, then finish only a stuck current
                // hands state so EFT's pending selector callback can complete normally.
                bot.GetPlayer.HandsController.FastForwardCurrentState();
                Logger.LogInfo(
                    $"[LootCommand][WeaponRegistration] follower='{bot.Profile?.Nickname ?? bot.ProfileId ?? "unknown"}' " +
                    $"result=selectorRecovery attempt={attempt}");
            }
            catch (Exception ex)
            {
                Logger.LogInfo(
                    $"[LootCommand][WeaponRegistration] follower='{bot?.Profile?.Nickname ?? bot?.ProfileId ?? "unknown"}' " +
                    $"result=selectorRecoveryFailed attempt={attempt} reason={ex.Message}");
            }
        }

        private static void QueueRetry(BotOwner bot, Weapon weapon, string context, int attempt)
        {
            try
            {
                if (bot?.AITaskManager == null)
                {
                    Logger.LogInfo(
                        $"[LootCommand] Looted primary switch retry unavailable for " +
                        $"'{bot?.Profile?.Nickname ?? bot?.ProfileId ?? "unknown"}' ({context}): taskManagerMissing");
                    return;
                }

                bot.AITaskManager.RegisterDelayedTask(
                    bot,
                    SwitchRetryDelaySeconds,
                    () => TryEnsureSelected(bot, weapon, context, attempt));
            }
            catch (Exception ex)
            {
                Logger.LogInfo(
                    $"[LootCommand] Looted primary switch retry failed for " +
                    $"'{bot?.Profile?.Nickname ?? bot?.ProfileId ?? "unknown"}' ({context}): {ex.Message}");
            }
        }

        [System.Diagnostics.Conditional("DEBUG")]
        private static void LogFinalFailure(
            BotOwner bot,
            Weapon weapon,
            string context,
            int attempt,
            string reason)
        {
            int maxAttempts = IsTransientSwitchBlockReason(reason)
                ? TransientSwitchMaxAttempts
                : SwitchMaxAttempts;
            if (attempt < maxAttempts)
            {
                return;
            }

            Logger.LogInfo(
                $"[LootCommand] Looted primary switch did not complete for " +
                $"'{bot?.Profile?.Nickname ?? bot?.ProfileId ?? "unknown"}' ({context}): " +
                $"{weapon?.TemplateId ?? "unknown"} reason={reason}");
        }

        [System.Diagnostics.Conditional("DEBUG")]
        private static void LogAbortedSwitch(
            BotOwner bot,
            Weapon weapon,
            string context,
            string reason)
        {
            Logger.LogInfo(
                $"[LootCommand] Looted primary switch stopped for " +
                $"'{bot?.Profile?.Nickname ?? bot?.ProfileId ?? "unknown"}' ({context}): " +
                $"{weapon?.TemplateId ?? "unknown"} reason={reason}");
        }

        private static bool IsTransientSwitchBlockReason(string reason)
        {
            return string.Equals(reason, "selectorChanging", StringComparison.Ordinal) ||
                   string.Equals(reason, "weaponNotReady", StringComparison.Ordinal) ||
                   string.Equals(reason, "reloading", StringComparison.Ordinal) ||
                   string.Equals(reason, "switchRequested", StringComparison.Ordinal);
        }

        private static bool IsSameItem(Item first, Item second)
        {
            if (ReferenceEquals(first, second))
            {
                return true;
            }

            return !string.IsNullOrEmpty(first?.Id) &&
                   !string.IsNullOrEmpty(second?.Id) &&
                   string.Equals(first.Id, second.Id, StringComparison.Ordinal);
        }
    }
}
