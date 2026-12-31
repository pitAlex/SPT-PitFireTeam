using System;
using System.Collections.Generic;
using System.Linq;
using EFT;
using EFT.InventoryLogic;
using pitTeam.BigBrain.Actions;
using UnityEngine;
using Grid = EFT.InventoryLogic.Grid;

namespace pitTeam.Modules
{
    /// <summary>Runs only on independent drafts; every accepted operation is replayable.</summary>
    internal sealed class GiveGearPlanner
    {
        internal static readonly EquipmentSlot[] EquipmentSlots = {
            EquipmentSlot.FirstPrimaryWeapon, EquipmentSlot.SecondPrimaryWeapon, EquipmentSlot.Holster,
            EquipmentSlot.ArmorVest, EquipmentSlot.TacticalVest, EquipmentSlot.Headwear,
            EquipmentSlot.Earpiece, EquipmentSlot.FaceCover, EquipmentSlot.Eyewear, EquipmentSlot.Backpack };
        private static readonly EquipmentSlot[] SupportSlots = { EquipmentSlot.SecondPrimaryWeapon, EquipmentSlot.Holster };
        private const float MinimumCadenceMultiplier = 0.75f;
        private const int FastSemiAutoRate = 360;
        private const int NativeMinimumSingleRate = 240;
        private const int MaximumScoredEffectiveRange = 300;
        private const float RangeScorePerMeter = 0.2f;
        private readonly InventoryController _controller;
        private readonly InventoryEquipment _kit;
        private readonly SearchableItem _offer, _overflow;
        private readonly Action<GearSwapEdit> _record;
        private readonly List<IOperationResult> _operations = new List<IOperationResult>();
        private readonly List<GearSwapEdit> _edits = new List<GearSwapEdit>();
        private readonly Item[] _roots;
        private readonly Item[] _offered;
        private readonly Item[] _supplies;
        private readonly Vest[] _vests;
        private readonly Weapon[] _weapons;
        internal readonly HashSet<string> OfferedWeaponIds;
        internal bool OnlyPlateUpgrades { get; private set; }
        private readonly HashSet<string> _playerOwned;
        private readonly BotOwner _bot;
        private readonly CompanionGearPolicy _gearPolicy;
        private readonly HashSet<Item> _temporarySecureItems = new HashSet<Item>();
#if DEBUG
        internal Action<string> Diagnostic;
#endif

        [System.Diagnostics.Conditional("DEBUG")]
        private void Diagnose(Func<string> message)
        {
#if DEBUG
            // Diagnostics must never affect selection, rollback or ownership.
            if (Diagnostic == null) return;
            try { Diagnostic(message()); } catch { }
#endif
        }
        private static string ItemLabel(Item item) => item == null ? "none" : item.GetType().Name + ":" + item.Id;

        internal GiveGearPlanner(InventoryController controller, SearchableItem offer, SearchableItem overflow,
            BotOwner bot, Action<GearSwapEdit> record, IEnumerable<string> playerOwned = null,
            CompanionGearPolicy gearPolicy = null)
        {
            _controller = controller; _kit = controller.Inventory.Equipment;
            _offer = offer; _overflow = overflow; _record = record;
            _bot = bot;
            _gearPolicy = gearPolicy;
            _roots = offer.Grids.SelectMany(g => g.Items).ToArray();
            // Snapshot the original offering depth before planning moves any container.
            // General equipment may use immediate grid contents. Only eligible vests have
            // an extra operational-supply scan; never discover candidates after moving a bag.
            _offered = _roots.Concat(_roots.OfType<SearchableItem>()
                .SelectMany(i => i.Grids).SelectMany(g => g.Items)).Distinct().ToArray();
            _playerOwned = new HashSet<string>(playerOwned ?? _roots.SelectMany(TeammateGearSwap.Tree).Select(i => (string)i.Id));
            OfferedWeaponIds = new HashSet<string>(_offered.OfType<Weapon>().Select(w => (string)w.Id));
            _vests = _offered.Concat(new[] { EquipmentSlot.TacticalVest, EquipmentSlot.Pockets, EquipmentSlot.Backpack }
                .Select(Equipped).SelectMany(GridContents)).OfType<Vest>().Distinct().ToArray();
            _supplies = _offered.Concat(CarriedSupplies()).Concat(_vests.SelectMany(GridContents))
                .Where(i => i is Magazine || i is Ammo).Distinct().ToArray();
            var previous = bot == null ? Enumerable.Empty<Weapon>() : GiveGearHistory.CarriedWeapons(bot, _kit);
            _weapons = _offered.OfType<Weapon>().Concat(previous).Distinct().Where(FunctionalWeapon).ToArray();
        }

        private Item Equipped(EquipmentSlot slot) => _kit.GetSlot(slot)?.ContainedItem;
        private static IEnumerable<Item> GridContents(Item item) => item is SearchableItem container ?
            container.Grids.SelectMany(grid => grid.Items) : Enumerable.Empty<Item>();
        private IEnumerable<Item> CarriedSupplies() => new[] { EquipmentSlot.TacticalVest, EquipmentSlot.Pockets,
            EquipmentSlot.Backpack, EquipmentSlot.SecuredContainer }.Select(Equipped).OfType<SearchableItem>()
            .SelectMany(i => i.Grids).SelectMany(g => g.Items);
        private bool InKit(Item item) => TeammateGearSwap.Tree(_kit).Contains(item);
        private bool InFastAccess(Item item) => new[] { EquipmentSlot.TacticalVest, EquipmentSlot.Pockets }
            .Select(Equipped).OfType<SearchableItem>().Any(r => r.Grids.Any(g => g.Items.Contains(item)));

        internal void Build()
        {
            try
            {
                if (_gearPolicy?.KeepEquipment == true)
                {
                    BuildFixedEquipmentPlan();
                    foreach (var edit in _edits) _record(edit);
                    return;
                }
                var primary = Equipped(EquipmentSlot.FirstPrimaryWeapon) as Weapon;
                var originalSupport = SupportSlots.ToDictionary(slot => slot, slot => Equipped(slot) as Weapon);
                bool currentPrimarySupported = ProjectedReady(primary);
                Diagnose(() => $"phase=plan category=primary current={ItemLabel(primary)} ready={currentPrimarySupported} candidates={string.Join(",", _weapons.Select(ItemLabel))}");
                bool checkedCurrentResupply = currentPrimarySupported;
                foreach (Weapon candidate in _weapons.OrderByDescending(WeaponScore).ThenBy(w => (string)w.Id, StringComparer.Ordinal))
                {
                    if (candidate == primary) continue;
                    if (!CanUseSlot(EquipmentSlot.FirstPrimaryWeapon, candidate))
                    {
                        Diagnose(() => $"phase=plan category=primary candidate={ItemLabel(candidate)} rejected=slotFilter");
                        continue;
                    }
                    float candidateScore = WeaponScore(candidate);
                    float currentScore = currentPrimarySupported ? ScorePackage(primary, SupplyBudget()) : WeaponScore(primary);
                    float required = primary == null || (checkedCurrentResupply && !currentPrimarySupported)
                        ? 0f : UpgradeThreshold(currentScore);
                    Diagnose(() => $"phase=plan category=primary candidate={ItemLabel(candidate)} score={candidateScore} current={ItemLabel(primary)} currentScore={currentScore} required={required}");
                    if ((required == 0f || candidateScore > required) && TryPrimary(candidate, required)) break;
                    if (primary == null) continue;

                    // A trial may lose its score advantage once real magazines and space are known.
                    // Waive the comparison only after the current gun fails its own supply trial.
                    if (!checkedCurrentResupply)
                    {
                        checkedCurrentResupply = true;
                        currentPrimarySupported = Try(() => { DeferSupportWeapons(); Support(primary, true); }) ||
                            TryOutfit(primary, armoredRig: false) || TryOutfit(primary, armoredRig: true);
                        required = currentPrimarySupported ? UpgradeThreshold(ScorePackage(primary, SupplyBudget())) : 0f;
                        candidateScore = WeaponScore(candidate);
                        if ((required == 0f || candidateScore > required) && TryPrimary(candidate, required)) break;
                    }
                    if (currentPrimarySupported && candidateScore <= required)
                        Diagnose(() => $"phase=plan category=primary candidate={ItemLabel(candidate)} rejected=notBetter currentReady={currentPrimarySupported}");
                }
                // Armor upgrades are independent of a successful weapon upgrade.
                TryOutfit(null, armoredRig: false);
                TryOutfit(null, armoredRig: true);
                if (Equipped(EquipmentSlot.TacticalVest) == null)
                    foreach (var vest in _offered.OfType<Vest>().OrderByDescending(Capacity).ThenBy(v => (string)v.Id))
                        if (Try(() => { Equip(vest, EquipmentSlot.TacticalVest); RequireReloadSpace(); })) break;
                UpgradeHelmet();
                foreach (EquipmentSlot slot in new[] { EquipmentSlot.Earpiece, EquipmentSlot.FaceCover, EquipmentSlot.Eyewear })
                {
                    if (Equipped(slot) == null)
                    {
                        foreach (Item item in _offered.Where(i => !IsEquipped(i) && CanUseSlot(slot, i)))
                            if (TryEquipEmptyAccessory(item, slot)) break;
                    }
                    else Diagnose(() => $"phase=plan category=accessory slot={slot} current={ItemLabel(Equipped(slot))} policy=emptySlotOnly");
                }

                // Existing primary/support readiness and shared reload-reserve policy own usability.
                // Staging a full vest must not turn a deeper packed weapon into an eligible
                // acquisition. Only the original equipped guns and snapshotted candidates count.
                var supportCandidates = _weapons.Concat(originalSupport.Values).Concat(new[] { primary })
                    .OfType<Weapon>().Where(FunctionalWeapon).Distinct().OrderByDescending(WeaponScore).ThenBy(w => (string)w.Id, StringComparer.Ordinal).ToArray();
                var finalPrimary = Equipped(EquipmentSlot.FirstPrimaryWeapon) as Weapon;
                // A later supply-only handover still supports the retained primary before cargo.
                if (finalPrimary != null) Try(() => Support(finalPrimary, true));
                bool preservePrimaryReadiness = ProjectedReady(finalPrimary);
                foreach (var slot in SupportSlots)
                {
                    if (Equipped(slot) is Weapon retained)
                    {
                        // A later supply-only gift must service a weapon already in this slot,
                        // even when it is not a primary upgrade. Failed support leaves it intact.
                        Try(() => SupportSecondary(retained, finalPrimary, preservePrimaryReadiness));
                        continue;
                    }
                    foreach (Weapon candidate in new[] { originalSupport[slot] }.Concat(supportCandidates)
                        .Where(w => w != null && !IsEquipped(w)).Distinct())
                        if (Try(() =>
                        {
                            Equip(candidate, slot);
                            SupportSecondary(candidate, finalPrimary, preservePrimaryReadiness);
                        })) break;
                }

                // The second shoulder can carry a complete but unsupported gun. Its physical
                // slot still receives a native BotWeaponInfo during committed reconciliation;
                // storing it is not permission to select it or fabricate supplies.
                if (Equipped(EquipmentSlot.SecondPrimaryWeapon) == null)
                    foreach (Weapon candidate in new[] { originalSupport[EquipmentSlot.SecondPrimaryWeapon] }.Concat(supportCandidates)
                        .Where(w => FunctionalWeapon(w) && !IsEquipped(w)).Distinct())
                        if (Try(() =>
                        {
                            Equip(candidate, EquipmentSlot.SecondPrimaryWeapon);
                            if (!GestureCommandAction.CanFitGearSwapReloadReserves(_kit) && candidate.GetCurrentMagazine() != null)
                                Stow(candidate.GetCurrentMagazine());
                            RequireReloadSpace();
                            PreservePrimarySupport(finalPrimary, preservePrimaryReadiness);
                        })) break;

                // Decide equipment first: used items leave an offered bag, while unused
                // contents still consume its storage during the migration trial.
                Item replacedBackpack = UpgradeBackpack();
                // Preserve the operational landing opening while adding ordinary cargo.
                foreach (Item item in _roots.Concat(_overflow.Grids.SelectMany(g => g.Items).ToArray()).Concat(_temporarySecureItems).Distinct().ToArray())
                {
                    if (ReferenceEquals(item, replacedBackpack)) continue;
                    bool temporary = _temporarySecureItems.Contains(item) && ReferenceEquals(item.CurrentAddress?.Container.ParentItem, Equipped(EquipmentSlot.SecuredContainer));
                    if (InKit(item) && !temporary) continue;
                    if (!Try(() => Carry(item), "cargo." + ItemLabel(item)))
                    {
                        MoveToGrids(item, _overflow.Grids);
                        Diagnose(() => $"phase=plan category=disposition item={ItemLabel(item)} destination=dropEscrow");
                    }
                }
                // No offering may survive in the temporary UI container after submission.
                foreach (Item item in _offer.Grids.SelectMany(g => g.Items).ToArray()) Stow(item);
                PreservePrimarySupport(finalPrimary, preservePrimaryReadiness);
                foreach (var edit in _edits) _record(edit);
            }
            catch { Rollback(); throw; }
        }

        private void BuildFixedEquipmentPlan()
        {
            if (_gearPolicy.AllowVestPlateUpgrades)
            {
                // Only direct removable plates of the offered wearables are donors. The
                // worn carrier, soft armor and all helmet parts stay put. Compare each
                // removable body plate with the existing condition-aware protection score.
                var plates = _offered.OfType<ArmorPlate>().Concat(_offered.OfType<CompoundItem>()
                    .SelectMany(item => item.Slots).Select(slot => slot.ContainedItem).OfType<ArmorPlate>())
                    .Distinct().Where(plate => plate.GetItemComponent<RepairableComponent>()?.Durability > 0f)
                    .OrderByDescending(Protection).ThenBy(plate => (string)plate.Id).ToArray();
                foreach (var carrier in new[] { EquipmentSlot.ArmorVest, EquipmentSlot.TacticalVest }
                    .Select(Equipped).OfType<CompoundItem>())
                {
                    foreach (var slot in carrier.Slots.OfType<ArmorSlot>())
                    {
                        if (slot.Locked || slot.ContainedItem is not ArmorPlate current) continue;
                        float currentProtection = Protection(current);
                        foreach (var plate in plates.Where(plate => !InKit(plate) && Protection(plate) > currentProtection))
                            if (Try(() =>
                            {
                                MoveToGrids(current, _overflow.Grids);
                                if (!slot.CanAccept(plate)) throw new InvalidOperationException("Plate does not fit the retained vest.");
                                Move(plate, slot.CreateItemAddress());
                            }, "fixedKit.plateUpgrade")) break;
                    }
                }
            }

            int plateEditCount = _edits.Count;
            var primary = Equipped(EquipmentSlot.FirstPrimaryWeapon) as Weapon;
            // Supply-only gifts also service retained firearms, without cycling their
            // inserted magazines or requiring a small useful gift to restore readiness.
            foreach (var slot in new[] { EquipmentSlot.FirstPrimaryWeapon, EquipmentSlot.SecondPrimaryWeapon, EquipmentSlot.Holster })
                if (Equipped(slot) is Weapon retained && _supplies.Any(item => !InKit(item) &&
                    (item is Magazine magazine && FollowerWeaponMagazineCompatibility.IsMechanicallyCompatible(retained, magazine) &&
                        FollowerWeaponMagazineCompatibility.AreLoadedCartridgesCompatible(retained, magazine) ||
                     item is Ammo ammo && FollowerWeaponLooseAmmoSupport.IsCompatible(retained, ammo))))
                    Try(() => Support(retained, slot == EquipmentSlot.FirstPrimaryWeapon, resupplyOnly: true), "fixedKit.weaponSupply");
            bool preservePrimaryReadiness = ProjectedReady(primary);
            if (primary != null && Equipped(EquipmentSlot.SecondPrimaryWeapon) == null)
            {
                float primaryScore = WeaponScore(primary);
                int primarySupply = SupplyBudget().Rounds(primary);
                foreach (var candidate in _weapons.Where(weapon => !IsEquipped(weapon) &&
                        CanUseSlot(EquipmentSlot.SecondPrimaryWeapon, weapon) &&
                        _gearPolicy.AllowsSecondaryScore(primaryScore, WeaponScore(weapon)))
                    .OrderByDescending(WeaponScore).ThenBy(weapon => (string)weapon.Id))
                    if (Try(() =>
                    {
                        Equip(candidate, EquipmentSlot.SecondPrimaryWeapon);
                        SupportSecondary(candidate, primary, preservePrimaryReadiness);
                        if (SupplyBudget().Rounds(primary) < primarySupply)
                            throw new InvalidOperationException("Optional companion weapon consumed the primary's existing supplies.");
                        RequireReloadSpace();
                    }, "fixedKit.secondary")) break;
            }

            // Grenades are consumable resupply, not replacement equipment or cargo.
            // Every accepted throwable must leave the native magazine landing space intact.
            foreach (var grenade in _offered.OfType<ThrowWeap>().OrderBy(item => (string)item.Id))
                if (!InFastAccess(grenade))
                    Try(() => MoveToGrids(grenade, FastGrids(), reserveReloadSpace: true), "fixedKit.grenadeSupply");

            foreach (var medicine in _offered.OfType<Meds>().OrderBy(item => (string)item.Id))
                if (!InKit(medicine)) Try(() => Carry(medicine), "fixedKit.medicalSupply");

            // Classify accepted follower changes, not the offered items. Rejected secondary or
            // grenade trials roll their edits back; disposition below only moves rejected offers.
            OnlyPlateUpgrades = plateEditCount > 0 && _edits.Count == plateEditCount;

            // Rejected offerings use the existing drop escrow, never the companion's
            // backpack. Accepted weapon/plate descendants have already left these roots.
            foreach (var item in _roots.Concat(_temporarySecureItems).Distinct().ToArray())
            {
                bool staged = _temporarySecureItems.Contains(item) && ReferenceEquals(
                    item.CurrentAddress?.Container.ParentItem, Equipped(EquipmentSlot.SecuredContainer));
                if (!InKit(item) || staged) MoveToGrids(item, _overflow.Grids);
            }
        }

        private static float UpgradeThreshold(float currentScore) => currentScore * 1.10f + 1f;

        private bool TryPrimary(Weapon candidate, float required)
        {
            return Try(() =>
            {
                Stow(Equipped(EquipmentSlot.FirstPrimaryWeapon)); DeferSupportWeapons();
                Equip(candidate, EquipmentSlot.FirstPrimaryWeapon);
                Support(candidate, true);
                RequireUpgrade(candidate, required);
            }, "primary.currentOutfit") ||
                TryOutfit(candidate, false, required) || TryOutfit(candidate, true, required);
        }

        private void RequireUpgrade(Weapon candidate, float required)
        {
            if (required <= 0f) return;
            float actual = ScorePackage(candidate, SupplyBudget());
            if (actual <= required)
                throw new InvalidOperationException($"Supported primary score {actual} does not exceed {required}.");
        }

        private bool TryOutfit(Weapon candidate, bool armoredRig, float required = 0f)
        {
            Item oldArmor = Equipped(EquipmentSlot.ArmorVest), oldRig = Equipped(EquipmentSlot.TacticalVest);
            BodyArmorProtection oldProtection = EvaluateBodyProtection(oldArmor, oldRig);
            Item armor = armoredRig ? null : _offered.Where(i => !IsEquipped(i) && CanUseSlot(EquipmentSlot.ArmorVest, i))
                .OrderByDescending(i => EvaluateBodyProtection(i).Score).ThenBy(i => (string)i.Id).FirstOrDefault();
            if (!armoredRig && (armor == null || EvaluateBodyProtection(armor).Score < EvaluateBodyProtection(oldArmor).Score)) armor = oldArmor;
            var rigs = _vests.Where(i => !IsEquipped(i) && (Protection(i) > 0) == armoredRig)
                .OrderByDescending(i => armoredRig ? EvaluateBodyProtection(i).Score : Capacity(i))
                .ThenBy(i => (string)i.Id).Cast<Item>().ToList();
            // Try vests in a stable order with one best armor choice, not a cross-product.
            // Retaining the current rig is also a valid separate-armor arrangement.
            if (!armoredRig) rigs.Add(null);
            var previousPrimary = Equipped(EquipmentSlot.FirstPrimaryWeapon) as Weapon;
            var previousReadiness = previousPrimary == null ? null : FollowerWeaponPrimaryReadiness.EvaluateActual(_controller, previousPrimary);
            // Staging the old rig temporarily removes its spare magazines from the budget.
            // Capture the requirement before that move, including refills from loose rounds.
            bool wasReady = previousReadiness?.PrimaryReady == true || ProjectedReady(previousPrimary);
            bool wasUsable = previousReadiness?.InsertedRounds > 0 || wasReady;
            foreach (Item rig in rigs)
            {
                if (!armoredRig && armor == null && rig == null) continue;
                BodyArmorProtection newProtection = armoredRig ? EvaluateBodyProtection(rig) : EvaluateBodyProtection(armor, rig ?? oldRig);
                bool storageUpgrade = rig != null && Capacity(rig) > Capacity(oldRig) && newProtection.Score >= oldProtection.Score;
                Diagnose(() => $"phase=plan category=outfit candidateWeapon={ItemLabel(candidate)} armor={ItemLabel(armor)} vest={ItemLabel(rig)} armoredRig={armoredRig} incomingFront={newProtection.Front} incomingBack={newProtection.Back} incomingScore={newProtection.Score} currentArmor={ItemLabel(oldArmor)} currentVest={ItemLabel(oldRig)} currentFront={oldProtection.Front} currentBack={oldProtection.Back} currentScore={oldProtection.Score} incomingCells={Capacity(rig)} currentCells={Capacity(oldRig)} storageUpgrade={storageUpgrade}");
                if (candidate != null ? newProtection.Score < oldProtection.Score : newProtection.Score <= oldProtection.Score &&
                    !storageUpgrade && (oldArmor != null || oldRig != null || newProtection.Score > 0))
                {
                    Diagnose(() => "phase=plan category=outfit rejected=protectionOrStorageNotBetter");
                    continue;
                }
                if (Try(() =>
                {
                    // Only this trial defers optional support. A rejected outfit/primary restores it.
                    if (candidate != null || wasUsable) DeferSupportWeapons();
                    // Migrate existing loose contents; do not silently throw the bot's supplies with a shell.
                    var contents = GridContents(oldRig).ToArray();
                    Stow(oldArmor); Stow(oldRig);
                    if (armoredRig) Equip(rig, EquipmentSlot.TacticalVest);
                    else
                    {
                        if (armor != null) Equip(armor, EquipmentSlot.ArmorVest);
                        if (rig != null) Equip(rig, EquipmentSlot.TacticalVest);
                        else if (oldRig != null) Equip(oldRig, EquipmentSlot.TacticalVest);
                    }
                    // A full vest is not an automatic rejection. Stage its direct contents intact,
                    // then place primary support before cargo. This does not unpack deeper bags.
                    foreach (Item content in GridContents(rig).ToArray()) Stow(content);
                    if (candidate != null)
                    {
                        Stow(Equipped(EquipmentSlot.FirstPrimaryWeapon));
                        Equip(candidate, EquipmentSlot.FirstPrimaryWeapon);
                    }
                    var current = Equipped(EquipmentSlot.FirstPrimaryWeapon) as Weapon;
                    bool primaryFirst = current != null && (candidate != null || wasUsable);
                    if (primaryFirst)
                        Support(current, candidate != null || wasReady);
                    foreach (Item item in contents.Where(i => !InKit(i)))
                    {
                        // Do not refill the new vest with the deferred weapon's spares before its
                        // optional support pass. Generic cargo gets another chance after that pass.
                        if (primaryFirst && item is Magazine magazine &&
                            !FollowerWeaponMagazineCompatibility.IsMechanicallyCompatible(current, magazine)) Stow(item);
                        else if (!Try(() => Carry(item))) Stow(item);
                    }
                    RequireReloadSpace();
                    PreservePrimarySupport(current, candidate != null || wasReady);
                    RequireUpgrade(current, required);
                }, "outfit.nativeFitAndPrimarySupport")) return true;
            }
            return false;
        }

        private void DeferSupportWeapons()
        {
            foreach (EquipmentSlot slot in SupportSlots)
                if (Equipped(slot) is Weapon weapon)
                {
                    Stow(weapon);
                }
        }

        private void UpgradeHelmet()
        {
            Item current = Equipped(EquipmentSlot.Headwear);
            foreach (Item helmet in _offered.Where(i => CanUseSlot(EquipmentSlot.Headwear, i))
                .OrderByDescending(Protection).ThenBy(i => (string)i.Id))
            {
                Diagnose(() => $"phase=plan category=helmet candidate={ItemLabel(helmet)} score={Protection(helmet)} current={ItemLabel(current)} currentScore={Protection(current)} faceCover={ItemLabel(Equipped(EquipmentSlot.FaceCover))} faceProtection={Protection(Equipped(EquipmentSlot.FaceCover))}");
                if (Protection(helmet) <= Protection(current))
                {
                    Diagnose(() => "phase=plan category=helmet rejected=notHigherProtection");
                    continue;
                }
                if (Try(() => { Stow(current); Equip(helmet, EquipmentSlot.Headwear); }, "helmet.keepFaceCover")) break;
                Item faceCover = Equipped(EquipmentSlot.FaceCover);
                // Let native equipment admission prove whether this cosmetic item is the blocker.
                // Never strip protective face gear or leave it removed after a failed retry.
                if (faceCover != null && Protection(faceCover) == 0 && Try(() =>
                {
                    Stow(faceCover); Stow(current); Equip(helmet, EquipmentSlot.Headwear);
                }, "helmet.removeNonProtectiveFaceCover"))
                {
                    break;
                }
                else Diagnose(() => $"phase=plan category=helmet rejected=allPermittedTrialsFailed faceCover={ItemLabel(faceCover)} removableCosmetic={faceCover != null && Protection(faceCover) == 0}");
            }
        }

        private bool TryEquipEmptyAccessory(Item item, EquipmentSlot slot)
        {
            if (Try(() => Equip(item, slot), "accessory." + slot)) return true;
            Item headwear = Equipped(EquipmentSlot.Headwear);
            // Mirror the helmet/cosmetic-face-cover retry, without overriding native admission
            // or stripping protective headwear for a mask. Other accessory conflicts stay native.
            if (slot != EquipmentSlot.FaceCover || Protection(item) <= 0 ||
                headwear == null || Protection(headwear) > 0) return false;
            if (!Try(() =>
            {
                Stow(headwear); Equip(item, slot);
            }, "accessory.removeNonProtectiveHeadwear")) return false;
            return true;
        }

        private Item UpgradeBackpack()
        {
            var old = Equipped(EquipmentSlot.Backpack) as SearchableItem;
            foreach (var bag in _offered.OfType<Backpack>().OrderByDescending(Capacity)
                .ThenBy(b => (string)b.Id))
            {
                if (ReferenceEquals(old, bag)) continue;
                Diagnose(() => $"phase=plan category=backpack candidate={ItemLabel(bag)} candidateCells={Capacity(bag)} current={ItemLabel(old)} currentCells={Capacity(old)} currentRoots={GridContents(old).Count()} incomingUnusedRoots={GridContents(bag).Count()}");
                if (Capacity(bag) <= Capacity(old))
                {
                    Diagnose(() => "phase=plan category=backpack rejected=notLarger");
                    continue;
                }
                if (Try(() =>
                {
                    var contents = old?.Grids.SelectMany(g => g.Items).ToArray() ?? new Item[0];
                    // A replaced backpack is always dropped empty, never carried as cargo.
                    // Keep it in private drop escrow until the whole exchange commits.
                    if (old != null) MoveToGrids(old, _overflow.Grids);
                    Equip(bag, EquipmentSlot.Backpack);
                    foreach (Item item in contents) MoveToGrids(item, bag.Grids);
                }, "backpack.nativeEquipAndContentMigration"))
                {
                    Diagnose(() => $"phase=plan category=backpack accepted={ItemLabel(bag)} emptiedOldBagDrop={ItemLabel(old)}");
                    return old;
                }
            }
            return null;
        }

        private void Support(Weapon weapon, bool primary, bool resupplyOnly = false)
        {
            if (!FunctionalWeapon(weapon)) throw new InvalidOperationException("Incomplete or broken weapon.");
            if (primary && !resupplyOnly)
            {
                var retained = new[] { EquipmentSlot.SecondPrimaryWeapon, EquipmentSlot.Holster }
                    .Select(Equipped).OfType<Weapon>().ToArray();
                foreach (var magazine in FastGrids().SelectMany(g => g.Items).OfType<Magazine>().ToArray())
                    if (!FollowerWeaponMagazineCompatibility.IsMechanicallyCompatible(weapon, magazine) &&
                        !retained.Any(w => FollowerWeaponMagazineCompatibility.IsMechanicallyCompatible(w, magazine)))
                        Stow(magazine);
            }
            if (!FollowerWeaponLooseFeedReadiness.IsSupported(weapon))
            {
                var magazines = RankedMagazines(weapon, _supplies.Concat(FastGrids().SelectMany(grid => grid.Items)))
                    .Where(m => !resupplyOnly || !InKit(m)).ToList();
                var current = weapon.GetCurrentMagazine();
                if (!resupplyOnly && current != null && !FollowerWeaponMagazineCompatibility.AreLoadedCartridgesCompatible(weapon, current))
                {
                    Stow(current); current = null;
                }
                if (!resupplyOnly && (current == null || current.Count == 0 && magazines.Any(m => m.Count > 0)))
                {
                    var loaded = magazines.FirstOrDefault(m => m.Count > 0);
                    if (loaded == null && magazines.Count == 0) throw new InvalidOperationException("No compatible magazine.");
                    if (loaded != null)
                    {
                        if (current != null && !magazines.Contains(current)) magazines.Add(current);
                        Stow(current); Move(loaded, weapon.GetMagazineSlot().CreateItemAddress());
                    }
                }
                foreach (var magazine in magazines.Where(m => !ReferenceEquals(m, weapon.GetCurrentMagazine())))
                {
                    // Readiness is the minimum, not a collection cap. Each extra magazine
                    // must independently fit fast access without consuming reload space.
                    if (InFastAccess(magazine)) continue;
                    Try(() =>
                    {
                        if (!InFastAccess(magazine)) MoveToGrids(magazine, FastGrids(), reserveReloadSpace: true);
                        RequireReloadSpace();
                    });
                }
            }
            foreach (var ammo in _supplies.OfType<Ammo>().Where(ammo =>
                FollowerWeaponLooseAmmoSupport.IsCompatible(weapon, ammo) && !AllegianceScavCargo.HasMixedStack(_bot, ammo)))
                if (!InKit(ammo)) Try(() => Carry(ammo));
            var budget = SupplyBudget();
            var seated = weapon.GetCurrentMagazine();
            if (!resupplyOnly && !FollowerWeaponLooseFeedReadiness.IsSupported(weapon) && seated != null &&
                _supplies.OfType<Ammo>().Any(ammo => budget.Fill(seated, ammo) > 0) &&
                !FastGrids().SelectMany(grid => grid.Items).OfType<Magazine>().Any(mag => budget.Owns(weapon, mag)))
            {
                // A lone magazine requiring loose rounds must be reachable by regular maintenance.
                // No refill occurs here: leave it as a spare for native filling, then native reload.
                MoveToGrids(seated, FastGrids(), reserveReloadSpace: true);
                if (!FastGrids().Any(grid => grid.FindLocationForItem(seated) != null))
                    throw new InvalidOperationException("Deferred magazine refill has no reload landing space.");
            }
            RequireReloadSpace();
            if (resupplyOnly) return;
            int projectedRounds = SupplyBudget().Rounds(weapon);
            int threshold = FollowerWeaponAmmoReadinessPolicy.GetRequiredRounds(weapon.AmmoCaliber);
            bool usable = primary ? threshold > 0 && projectedRounds >= threshold : projectedRounds > 0;
            if (!usable) throw new InvalidOperationException($"Weapon package is not supportable: primary={primary} projectedRounds={projectedRounds}.");
        }

        private FollowerWeaponSupplyBudget SupplyBudget() => FollowerWeaponSupplyBudget.Build(_kit,
            ammoAllowed: ammo => !AllegianceScavCargo.HasMixedStack(_bot, ammo));
        private void SupportSecondary(Weapon weapon, Weapon primary, bool preservePrimaryReadiness)
        {
            Support(weapon, false);
            PreservePrimarySupport(primary, preservePrimaryReadiness);
        }
        private void PreservePrimarySupport(Weapon primary, bool preservePrimaryReadiness)
        {
            if (preservePrimaryReadiness && !ProjectedReady(primary))
                throw new InvalidOperationException("Equipment change consumed required primary supplies.");
        }
        private bool ProjectedReady(Weapon weapon) => weapon != null &&
            FollowerWeaponAmmoReadinessPolicy.GetRequiredRounds(weapon.AmmoCaliber) > 0 &&
            (FollowerWeaponLooseFeedReadiness.IsSupported(weapon) || weapon.GetCurrentMagazine() == null ||
             FastGrids().Any(grid => grid.FindLocationForItem(weapon.GetCurrentMagazine()) != null)) &&
            SupplyBudget().Rounds(weapon) >= FollowerWeaponAmmoReadinessPolicy.GetRequiredRounds(weapon.AmmoCaliber);

        private IEnumerable<Grid> FastGrids() => new[] { EquipmentSlot.TacticalVest, EquipmentSlot.Pockets }
            .Select(Equipped).OfType<SearchableItem>().SelectMany(i => i.Grids);
        private void RequireReloadSpace()
        {
            if (!GestureCommandAction.CanFitGearSwapReloadReserves(_kit))
                throw new InvalidOperationException("Weapon magazine cannot land during reload.");
        }
        private void Carry(Item item)
        {
            if (_gearPolicy?.KeepEquipment == true)
            {
                if (!(item is Ammo) && !(item is Meds))
                    throw new InvalidOperationException("Fixed companion equipment does not accept cargo.");
                if (Try(() => MoveToGrids(item, FastGrids(), reserveReloadSpace: true))) return;
                var bossSecure = Equipped(EquipmentSlot.SecuredContainer) as SearchableItem;
                if (bossSecure == null) throw new InvalidOperationException("No fitting medical/ammunition supply location.");
                MoveToGrids(item, bossSecure.Grids);
                RequireReloadSpace();
                return;
            }
            var roots = new[] { EquipmentSlot.Backpack, EquipmentSlot.TacticalVest, EquipmentSlot.Pockets }
                .Select(Equipped).OfType<SearchableItem>().Where(r => !ReferenceEquals(r, item));
            if (item is Ammo)
            {
                if (Try(() => MoveToGrids(item, roots.SelectMany(i => i.Grids), reserveReloadSpace: true))) return;
                var secure = Equipped(EquipmentSlot.SecuredContainer) as SearchableItem;
                if (secure != null)
                {
                    if (!Try(() => MoveToGrids(item, secure.Grids)))
                    {
                        // Scratch gear cannot veto the ammunition we intend to retain there.
                        // Evacuate only this trial's temporary items, never existing secure cargo.
                        foreach (Item staged in _temporarySecureItems.Where(staged => ReferenceEquals(staged.CurrentAddress?.Container.ParentItem, secure)).ToArray())
                            MoveToGrids(staged, _overflow.Grids);
                        MoveToGrids(item, secure.Grids);
                    }
                    RequireReloadSpace(); return;
                }
            }
            MoveToGrids(item, roots.SelectMany(i => i.Grids), reserveReloadSpace: true);
        }
        private void MoveToGrids(Item item, IEnumerable<Grid> grids, bool reserveReloadSpace = false)
        {
            foreach (var grid in grids)
            {
                ItemAddress address = grid.FindLocationForItem(item);
                if (address != null && Try(() =>
                {
                    // Native grid search ignores the item being relocated and can return
                    // its existing address. That is already satisfied, not a failed move.
                    if (!address.Equals(item.CurrentAddress)) Move(item, address);
                    if (reserveReloadSpace) RequireReloadSpace();
                })) return;
            }
            throw new InvalidOperationException("No fitting grid location.");
        }
        private void Stow(Item item)
        {
            if (item == null || _overflow.Grids.Any(g => g.Items.Contains(item))) return;
            var secure = Equipped(EquipmentSlot.SecuredContainer) as SearchableItem;
            if (secure != null && !ReferenceEquals(item, secure) && !TeammateGearSwap.Tree(item).Contains(secure) &&
                Try(() => MoveToGrids(item, secure.Grids)))
            { _temporarySecureItems.Add(item); return; }
            MoveToGrids(item, _overflow.Grids);
        }
        private void Equip(Item item, EquipmentSlot slot)
        {
            if (item == null || Equipped(slot) != null || !CanUseSlot(slot, item))
                throw new InvalidOperationException("Equipment slot is unavailable or incompatible.");
            Move(item, _kit.GetSlot(slot).CreateItemAddress());
            if (slot != EquipmentSlot.SecondPrimaryWeapon || item is not Weapon weapon) return;
            // Trial only. A failed rearrangement must leave the existing support
            // and storage fallbacks with the same draft they had before.
            Try(() =>
            {
                var moves = FollowerMagazineRearrangement.Plan(_kit, weapon);
                if (moves == null) return;
                foreach (var move in moves)
                    Move(move.Item, move.Destination.FindLocationForItem(move.Item)
                        ?? throw new InvalidOperationException("Vest destination unavailable."));
                RequireReloadSpace();
                Diagnose(() => $"phase=plan category=reloadSpace moved={moves.Count}");
            });
        }
        private bool CanUseSlot(EquipmentSlot slot, Item item) => item != null && _kit.GetSlot(slot)?.CanAccept(item) == true;
        private bool IsEquipped(Item item) => EquipmentSlots.Any(s => ReferenceEquals(Equipped(s), item));
        private void Move(Item item, ItemAddress address)
        {
            var operation = ItemManipulator.Move(item, address, _controller, false);
            if (operation.Failed)
            {
                Diagnose(() => $"phase=plan category=nativeMove item={ItemLabel(item)} from={item.CurrentAddress} to={address} errorType={operation.Error.GetType().Name} error={operation.Error}");
                throw new InvalidOperationException(operation.Error.ToString());
            }
            Record(operation.Value);
        }
        private void Record(IOperationResult operation)
        {
            try
            {
                var edit = GearSwapEdit.Capture(operation);
                edit.ValidateProvenance(_playerOwned);
                edit.UpdateProvenance(_playerOwned);
                _edits.Add(edit); _operations.Add(operation);
            }
            catch { operation.RollBack(); throw; }
        }
        private bool Try(Action action, string diagnosticContext = null)
        {
            int checkpoint = _operations.Count;
            var stagedBefore = new HashSet<Item>(_temporarySecureItems);
            try
            {
                action();
                if (diagnosticContext != null) Diagnose(() => $"phase=plan trial={diagnosticContext} result=accepted");
                return true;
            }
            catch (InvalidOperationException ex)
            {
                RollbackTo(checkpoint); _temporarySecureItems.Clear(); _temporarySecureItems.UnionWith(stagedBefore);
                if (diagnosticContext != null) Diagnose(() => $"phase=plan trial={diagnosticContext} result=rejected error={ex.Message}");
                return false;
            }
            catch { RollbackTo(checkpoint); _temporarySecureItems.Clear(); _temporarySecureItems.UnionWith(stagedBefore); throw; }
        }
        internal void Rollback()
        {
            OnlyPlateUpgrades = false;
            RollbackTo(0);
        }
        private void RollbackTo(int checkpoint)
        {
            for (int index = _operations.Count - 1; index >= checkpoint; index--)
            {
                _operations[index].RollBack(); _operations.RemoveAt(index); _edits.RemoveAt(index);
            }
        }
        internal static int Capacity(Item item) => item is SearchableItem container ?
            container.Grids.Sum(g => g.GridWidth * g.GridHeight) : 0;
        private static IEnumerable<Item> InstalledTree(Item item)
        {
            if (item == null) yield break;
            yield return item;
            if (item is CompoundItem compound)
                foreach (var slot in compound.Slots)
                    foreach (Item child in InstalledTree(slot.ContainedItem)) yield return child;
        }
        internal static float Protection(Item item) => item == null ? 0 : InstalledTree(item)
            .Select(i => new { Armor = i.GetItemComponent<ArmorComponent>(), Repair = i.GetItemComponent<RepairableComponent>() })
            .Where(c => c.Armor != null && (c.Repair == null || c.Repair.Durability > 0))
            .Select(c => c.Armor.ArmorClass * 100f * (c.Repair == null ? 1f :
                0.25f + 0.75f * Mathf.Clamp01(c.Repair.Durability / Math.Max(1f, c.Repair.TemplateDurability))))
            .DefaultIfEmpty(0).Max();

        internal readonly struct BodyArmorProtection
        {
            internal readonly float Front, Back;
            // Initial kit-comparison calibration, not a simulation of penetration probability.
            internal float Score => Front * 0.75f + Back * 0.25f;
            internal BodyArmorProtection(float front, float back) { Front = front; Back = back; }
        }

        internal static BodyArmorProtection EvaluateBodyProtection(params Item[] items)
        {
            float front = 0f, back = 0f;
            foreach (Item item in items.Where(i => i != null).SelectMany(InstalledTree).Distinct())
            {
                ArmorComponent armor = item.GetItemComponent<ArmorComponent>();
                RepairableComponent repair = item.GetItemComponent<RepairableComponent>();
                if (armor == null || (repair != null && repair.Durability < 0.01f)) continue;
                float score = armor.ArmorClass * 100f * (repair == null ? 1f :
                    0.25f + 0.75f * Mathf.Clamp01(repair.Durability / Math.Max(1f, repair.TemplateDurability)));
                // These properties include the actual installed ArmorSlot coverage restrictions.
                EArmorPlateCollider plates = armor.ArmorPlateCollidersMask;
                var soft = armor.ArmorColliders?.ToArray() ?? new EBodyPartColliderType[0];
                if ((plates & (EArmorPlateCollider.Plate_Granit_SAPI_chest | EArmorPlateCollider.Plate_Korund_chest)) != 0 ||
                    soft.Contains(EBodyPartColliderType.RibcageUp) || soft.Contains(EBodyPartColliderType.RibcageLow))
                    front = Math.Max(front, score);
                if ((plates & (EArmorPlateCollider.Plate_Granit_SAPI_back | EArmorPlateCollider.Plate_6B13_back)) != 0 ||
                    soft.Contains(EBodyPartColliderType.SpineTop) || soft.Contains(EBodyPartColliderType.SpineDown))
                    back = Math.Max(back, score);
            }
            return new BodyArmorProtection(front, back);
        }
        private static IEnumerable<Magazine> RankedMagazines(Weapon weapon, IEnumerable<Item> supplies)
        {
            // A previous trial may have seated a magazine from the original supply snapshot.
            // Never remove it to support a different gun, even if its rounds still count as spares.
            return supplies.OfType<Magazine>().Distinct().Where(m =>
                    m.CurrentAddress?.Container.ParentItem is not Weapon &&
                    FollowerWeaponMagazineCompatibility.IsMechanicallyCompatible(weapon, m) &&
                    FollowerWeaponMagazineCompatibility.AreLoadedCartridgesCompatible(weapon, m))
                .OrderByDescending(m => m.Count)
                .ThenByDescending(m => AmmoQuality(m.Cartridges.Items.OfType<Ammo>()))
                .ThenBy(m => (string)m.Id, StringComparer.Ordinal);
        }

        private static float AmmoQuality(IEnumerable<Ammo> ammo, Func<Ammo, int> allocated = null)
        {
            float total = 0f;
            int rounds = 0;
            foreach (var stack in ammo)
            {
                int count = allocated?.Invoke(stack) ?? stack.StackObjectsCount;
                if (count <= 0) continue;
                total += count * (stack.PenetrationPower * 2f + stack.Damage * 0.2f);
                rounds += count;
            }
            return rounds > 0 ? total / rounds : 0f;
        }

        private float WeaponScore(Weapon weapon) => ScorePackage(weapon, null);

        private float ScorePackage(Weapon weapon, FollowerWeaponSupplyBudget budget)
        {
            if (!FunctionalWeapon(weapon)) return 0;
            // Rank offers with the same magazine preference used by Support. Once fitted,
            // score only supplies allocated to this gun in the actual draft.
            var supplies = budget == null ? _supplies : CarriedSupplies().ToArray();
            var magazines = RankedMagazines(weapon, supplies)
                .Where(m => budget == null || budget.Owns(weapon, m)).ToArray();
            var seated = weapon.GetCurrentMagazine();
            var loaded = seated?.Count > 0 && FollowerWeaponMagazineCompatibility.AreLoadedCartridgesCompatible(weapon, seated)
                ? seated : magazines.FirstOrDefault(m => m.Count > 0);
            bool looseFeed = FollowerWeaponLooseFeedReadiness.IsSupported(weapon);
            var loose = supplies.OfType<Ammo>().Where(a => !AllegianceScavCargo.HasMixedStack(_bot, a) &&
                (looseFeed ? FollowerWeaponLooseFeedReadiness.IsCompatibleLooseAmmo(weapon, a) :
                    FollowerWeaponLooseAmmoSupport.IsCompatible(weapon, a)));
            var installed = TeammateGearSwap.Tree(weapon).OfType<Ammo>()
                .Where(a => FollowerWeaponLooseAmmoSupport.IsCartridgeCompatible(weapon, a));
            int rounds = budget?.Rounds(weapon) ?? loose.Concat(magazines.SelectMany(m => m.Cartridges.Items).OfType<Ammo>())
                .Concat(installed).Distinct().Sum(a => a.StackObjectsCount);
            if (rounds <= 0) return 0;
            float quality;
            if (loaded != null)
                quality = AmmoQuality(loaded.Cartridges.Items.OfType<Ammo>());
            else if (budget != null && !looseFeed)
                quality = AmmoQuality(loose.Concat(installed), a => FollowerWeaponLooseAmmoSupport.IsCompatible(weapon, a)
                    ? budget.Fill(seated, a) + magazines.Sum(m => budget.Fill(m, a)) : a.StackObjectsCount);
            else
                quality = AmmoQuality(loose.Concat(installed));
            // Combat capability, not market value. Bounded ammo quantity cannot outweigh
            // ammunition quality indefinitely; native readiness remains a separate hard gate.
            float score = Math.Max(1, quality +
                Math.Min(90, rounds) * 0.4f +
                weapon.ErgonomicsTotal * 0.4f - weapon.RecoilTotal * 0.05f);
            return Math.Max(1, score * GetWeaponCadenceMultiplier(weapon, out _) +
                GetWeaponRangeBonus(weapon, out _));
        }

        internal static float GetWeaponRangeBonus(Weapon weapon, out int rangeMeters)
        {
            // This is EFT's native effective-distance attribute, not sight zeroing or maximum
            // projectile travel. Value useful general-purpose reach without rewarding infinity.
            rangeMeters = Math.Max(0, (weapon?.Template as WeaponTemplate)?.bEffDist ?? 0);
            return Math.Min(MaximumScoredEffectiveRange, rangeMeters) * RangeScorePerMeter;
        }

        internal static float GetWeaponCadenceMultiplier(Weapon weapon, out string reason)
        {
            reason = "unknownCadence";
            if (weapon?.Template is not WeaponTemplate template) return 1f;
            if (template.BoltAction)
            {
                reason = "boltAction";
                return MinimumCadenceMultiplier;
            }
            Weapon.EFireMode[] modes = template.weapFireType;
            if (modes == null || modes.Length == 0) return 1f;
            // Judge available capability, not whichever mode happens to be selected in the draft.
            if (modes.Contains(Weapon.EFireMode.fullauto) || modes.Contains(Weapon.EFireMode.burst))
            {
                reason = "fastModeAvailable";
                return 1f;
            }
            if ((!modes.Contains(Weapon.EFireMode.single) && !modes.Contains(Weapon.EFireMode.semiauto)) ||
                template.SingleFireRate <= 0) return 1f;
            // Match EFT's cooldown floor without invoking Weapon.SingleFireRate, whose getter
            // repairs invalid shared templates. bFirerate is not the semi-auto cooldown limit.
            int rate = Math.Max(NativeMinimumSingleRate, template.SingleFireRate);
            if (rate >= FastSemiAutoRate)
            {
                reason = $"singleShotCooldown rpm={rate}";
                return 1f;
            }
            reason = $"slowSingleShotCooldown rpm={rate} templateRpm={template.SingleFireRate}";
            return MinimumCadenceMultiplier + (1f - MinimumCadenceMultiplier) *
                (rate - NativeMinimumSingleRate) / (FastSemiAutoRate - NativeMinimumSingleRate);
        }

        private static bool FunctionalWeapon(Weapon weapon) => weapon != null && !weapon.MissingVitalParts.Any() &&
            (weapon.GetItemComponent<RepairableComponent>() == null || weapon.GetItemComponent<RepairableComponent>().Durability > 0);
    }
}
