# Looting

Followers recognize items they currently carry as examined, including reserve ammunition and newly acquired gear. Core scopes this answer to the registered AI follower's own inventory controller and equipment tree; items outside that tree and the human player's encyclopedia are unchanged. See [patrol ammunition maintenance](../Combat-Tactics.md) for native transfer rules and validation boundaries.

Date: 2026-07-30

## Scope

Recruited Scavs return player-commanded loot through Fence when the human extracts successfully with a living Scav still following them: selected Allegiance companions for human PMCs, or native recruits in either mode for player-Scav runs. Starting Scav kit and ambient loot are excluded; see [Friendly Scav cargo](Friendly-Scav-Cargo.md). This separate capture does not expand saved-squadmate return eligibility.

This document tracks pitFireTeam follower-commanded looting behavior.

It covers:

- loose item pickup from `LootGeneric` / `LootWeapon`
- body looting from `Check Him` / `Loot Body`
- container looting from `LootContainer`
- the `Looting Settings` price and category filters
- tracked follower-loot bookkeeping and post-raid implications
- empty-slot acquisition and weapon-readiness rules

It does not cover:

- vanilla NPC patrol looting except as a reference point
- LootingBots implementation except as a reference point
- teammate kit purchase pricing; see `docs/Buy Screen.md`
- teammate loadout ownership modes; see `docs/Loadout-Management.md`
- player-death escape and recovery mail simulation; see `docs/Team-Escape.md`

## Authoritative Files

- `client/Components/AIBossPlayer.cs` - phrase routing, follower selection, distance/free-space gates, loot target reservation.
- `client/Components/BotFollowerPlayer.cs` - command state, active loot command tracking, completion helpers.
- `client/BigBrain/Actions/GestureCommandAction.cs` - movement, search delay, item planning, inventory transactions, cleanup.
- `client/Modules/InteractableObjects.cs` - current loot targets, assigned takers, stored follower loot, looted weapon-tree registration.
- `client/Modules/FollowerLootPriceService.cs` - item-tree rouble pricing, min/max threshold checks, backpack/pocket free-area helper.
- `client/Modules/FollowerLootCategoryService.cs` - food/meds/valuables/gear category filter checks.
- `client/Components/SquadControlMenuUi.Settings.cs` - `Looting Settings` UI rows and numeric input handling.
- `client/friendlyPlugin.cs` - BepInEx config entries and max price range.
- `server/Resources/lang/en.json` and `client/Localization/EmbeddedEnglishLanguageProvider.cs` - localized setting names/descriptions.

Related summaries:

- `docs/Commands.md` - command-facing behavior.
- `docs/Weapon-Pickup-Primary-Slot-Available.md` - empty-primary readiness,
  weapon-feed phases, runtime scenarios, and detailed implementation progress.
- `docs/Weapon-Pickup-Secondary-Slot.md` - support-slot acquisition,
  primary-first ammunition maintenance, ownership boundaries, and secondary tests.
- `docs/My-Squad-Screen.md` - settings UI placement and controls.
- `docs/Loadout-Management.md` - teammate corpse/protected gear semantics.
- `docs/Team-Escape.md` - tracked follower loot during player-death recovery.

## Terms

`Follower loot` means an item tree a follower picked up because the player ordered it through pitFireTeam looting commands.

`Tracked follower loot` means follower loot registered through `InteractableObjects.StoreItem(...)`. Tracked loot is eligible for the mod's return/recovery flows when the owning squadmate survives the relevant flow.

`Equipped gear loot` ordinarily means category-authorized empty-slot acquisition: occupied slots are not replaced for saved teammates or normal loot requests. The explicit recruited-follower upgrade commands below reuse Give Gear and may replace occupied equipment. Equipment filling slots is kept in every loadout mode even if earlier registered as player-owned return cargo. Slotted attachments and seated magazines/ammunition stay with the equipment. Registered spare magazines directly in vest/pocket grids, including their loaded rounds, also stay with a retained equipped weapon; other loose cargo remains separately returnable. Only saved squad members participate in the saved-squad return flow; Scav recruits use their separate Fence cargo flow.

`Protected teammate gear` means saved teammate equipment that should not become free player gear under `Restricted` loadout management. Protected gear cleanup is owned by the loadout-management and escape/recovery systems, not by the looting planner alone.

`Whole tree` means the root item plus all attached/contained child items. A weapon tree includes installed mods. A helmet tree includes attached face shield/night vision/other devices. A container tree includes contents.

## Command Ownership

All looting commands are request-layer commands executed by `GestureCommandAction` out of combat. Optional companion policy can forbid body/container orders independently of saved/recruited classification. Knight forbids them in Going Rogue. The existing `CanHandleBodyContainerLootCommands` gate enforces this before the recruit fallback and is reused by assignment, reservations, execution and command gear replay. Corpse CMD visibility and quick body/container prompts observe the same permission; loose-loot commands retain their existing gates. Fixed-kit loose grenades use the restricted Give Gear transaction and may enter vest/pocket grids without replacing equipment, consuming reload space or using backpack cargo. Actual inventory ownership must be confirmed before pickup success. When no capable follower can take the order, a living active restricted companion responds with native `Negative` before any target reservation or command mutation. An eligible mixed-squad recipient prevents an unrelated refusal. Captured stale CMD callbacks revalidate the target and give the same refusal when appropriate.

Quick-interaction loot selections enter `AIBossPlayer` through the player's `OnPhraseSay` event. Diagnostic builds trace the menu action, current and stored target, phrase arrival, follower eligibility, target reservation, and accepted command state.

Followers with enemies are not eligible for new body/container loot assignment. A follower already handling an active loot/pickup command is skipped so rapid player commands can be assigned to the next available follower.

A body/container reservation is authoritative through the per-follower target map. The mutable quick-menu target and legacy global owner fields are not paired when that owner already has a mapped target; otherwise looking at target two could make it inherit target one's owner and be rejected as already reserved.

Once body/container searching begins, normal replacement commands are ignored until the loot command finishes. Combat, timeout, target invalidation, player death, or safety cleanup can still interrupt the command.

## Loot action menu

EFT builds the action list when the player targets a corpse. The client checks the displayed commands every 250 ms and requests a rebuild only if follower eligibility or weapon availability changes the available rows. It identifies the active menu and corpse by native identity so a new managed wrapper leaves the scrolled selection intact. A command selected after looking away cannot order a search of a different body.

The native center-screen interaction menu appends follower actions only for corpses when the local player has at least one living follower. **CMD : Check Him** and both gear actions always appear, while the two weapon actions appear only while the corpse inventory contains a weapon (including carried guns, excluding knives). Containers and loose items have no added CMD menu actions; their vanilla player interactions and existing follower quick/voice commands remain available. Spawned teammates retain add-only acquisition. Recruited followers have the explicit Give Gear upgrade bridge described below. Visibility refreshes when the target, follower availability, or corpse weapon availability changes. Assignment retains existing follower eligibility, combat, reservation, and reachable-distance checks.

All corpse action labels have a `CMD:` prefix to distinguish follower commands from player interactions. Every mode uses the player `CheckHim` voice. The synchronous player phrase event dispatches the captured target and selected mode exactly once; its temporary routing context clears in `finally`, without changing later quick-menu phrases. Existing container and loose-item quick/voice commands keep their original phrases and behavior.

- **Check Him** uses the existing normal corpse-loot request and saved settings.
- **Loot & Get Weapon** enables the weapon pickup category for this request, processes it first, then continues normal loot.
- **Loot & Get Gear** enables the gear pickup category for this request, processes it first, then continues normal loot.
- **Get Weapon** enables only the weapon category for this request.
- **Get Gear** enables only the gear category for this request; weapon/ammunition maintenance is skipped.

Category-only requests also exclude food, medicine, valuables and dogtags. Categories retain the existing whole-tree definitions, including weapon supplies and gear contents. Priority defers other categories without marking them rejected. Completed, interrupted, expired or replaced requests discard their override; saved settings and other followers are unaffected. The ordinary pickup path retains price, protected equipment, empty-slot, readiness and placement rules. The recruited upgrade bridge below instead treats the selected kit as an explicit offering, independent of pickup/price settings, and applies Give Gear's readiness, disposition and protected-loan rules. Ordinary looting after that phase still uses its configured filters. Explicit weapon requests can evaluate equipment even when ordinary cargo space is full.

Normal teammate-corpse recovery is unchanged. Specialized actions use filtered looting on teammate corpses too, retaining protected-equipment exclusion, including in recruited upgrade offerings. Manually loaned protected descendants inside an otherwise eligible package retain Give Gear's borrowed-gear cleanup rules, without permanent ownership, return mail or invitation retention.

When saved **Pickup Weapons** is off, **Loot & Get Weapon** and **Get Weapon** use a selective, request-owned choice: the corpse's first-primary gun, or its second-primary gun only when the first is absent, plus its holster pistol only when the follower's holster was empty at search start. The choice stays fixed across transactions and the normal-loot phase; it does not advance to another gun after pickup. Guns carried in the corpse's bags are not extra selections. In the ordinary path, both occupied shoulder slots limit the selected long gun to backpack cargo with its existing attachments/inserted magazine, without additional source supplies; empty-slot, readiness, price, protection and capacity checks remain. Recruited **Loot & Get Weapon** instead evaluates that pinned gun and compatible supplies for a primary upgrade even when both shoulder slots are occupied. The override does not authorize unrelated weapon supplies, attachments or maintenance of other guns. Saved Pickup Weapons on retains the ordinary broad weapon-looting policy after the upgrade phase.

## Loose Item Pickup

### Recruited-follower upgrade bridge

For a field-recruited PMC or Scav, a commanded loose firearm, magazine or ammunition stack uses the existing Give Gear evaluation against its current kit and eligible carried supplies. It does not require Pickup Weapons. A usable upgrade can replace the current primary; a complete unsupported long gun may fill an empty secondary as a registered carried weapon before cargo/drop fallback, without pretending it is ready to use. Later explicit supplies can promote an earlier secondary gift or support it in place, with primary magazines/ammunition taking priority and slot/package registrations rebuilt after commit. Spawned/saved teammates retain the ordinary loose-pickup behavior below. Loose-item assignment can still choose any eligible follower; it does not inherit the body-command spawned-follower restriction. Whole-backpack Take This remains ordinary pickup, not kit unpacking.

For a recruit receiving **Loot & Get Weapon**, offer the existing selective first-primary-or-secondary fallback weapon, an eligible pistol for an empty holster, and compatible source magazines/ammunition to Give Gear. This allows replacement of an occupied primary without collecting every corpse weapon.

For a recruit receiving **Loot & Get Gear**, offer the complete worn kit including both shoulder weapons, holster, armor, rig, helmet, accessories and backpack, plus normal pocket contents. Permanent pocket/secure-container roots and the scabbard are not offerings. Container contents stay with their parent packages; Give Gear's one-level equipment evaluation and deeper-nesting-as-cargo rules remain. After a committed exchange, both `Loot &` commands resume ordinary loot. Standalone Get Weapon/Get Gear and Normal searches retain their existing behavior.

Commanded body recovery still excludes Restricted protected gear roots. Manually taking a fallen teammate's equipment and lending it through Give Gear remains a separate action; this bridge does not turn a corpse command into that loan permission. Non-protected parent packages can contain protected descendants, which retain the existing borrowed-gear cleanup rules.

Body assignment and pre-commit validation require no living spawned teammate under the same boss. Busy, distant or inactive living spawned teammates still block recruits. Spawned teammates never enter this upgrade bridge.

A committed equipment exchange is recorded on its owning loot request, not only the action instance's counters. It survives an action restart, completes the priority phase once, and prevents the same request from offering the kit again. Shared body completion treats that committed exchange as a successful pickup even if later ordinary looting adds nothing; it requests the native `Ready` phrase and follows the normal post-loot movement/Hold restoration. Empty, failed and dogtag-only searches do not gain success credit. The pickup cue uses the existing speech lead before the next body move; native speech admission still decides whether a phrase can play.

The bridge runs after the ordinary approach/search delay and preserves the target reservation. It clones source and recipient through native inventory descriptors with exact identities, runs the same planner and synchronous rollback/replay boundary, validates source ownership/state and recipient snapshots, and uses the existing protected bot-hands/body refresh. The source uses the full item descriptor rather than the convenience item clone, preserving the weapon runtime state also serialized by the Apply validator. The follower inventory controller owns replay/publication. No editor opens, player hands are untouched and the player inventory is not locked or treated as a transaction participant; unrelated player inventory changes do not invalidate a recruit's kit exchange. A busy shared exchange is deferred; stale callbacks cannot finish a replacement command. Committed items use Give Gear's Scav cargo, PMC invitation/slot credit, deferred insurance cancellation and Restricted-loan rules. Rejected planning/replay leaves live source and kit unchanged; a successfully committed offering may place rejected/displaced cargo on the ground under normal Give Gear rules.

### Ordinary pickup path

Inputs:

- `EPhraseTrigger.LootGeneric`
- `EPhraseTrigger.LootWeapon`

Current behavior:

- requires `InteractableObjects.GetCurLootItem()`
- chooses the reachable active eligible follower with the shortest complete NavMesh path to the world item
- reserves ownership through `InteractableObjects.SetTaker(...)`
- sets `FollowerCommandType.TakeLootItem` for 35 seconds
- moves to the item, checks inventory destination, and runs one pickup transaction
- keeps EFT's normal destination selection for non-weapons and pistols
- evaluates commanded loose long guns with the same primary-readiness model, independently of saved pickup filters
- sends a primary-ready long gun to an empty `FirstPrimaryWeapon` slot
- sends an under-ready long gun to empty `SecondPrimaryWeapon`, then backpack cargo
- if support and backpack are unavailable while first primary is empty, permits a last-resort first-primary placement only when the inserted magazine has at least half of its capacity capped at 30; this command-only placement floor is separate from normal readiness
- leaves a dangerously underloaded weapon at the source when no honest support/cargo destination exists
- registers looted weapon trees through `RegisterLootedWeaponTree(...)`
- releases pickup animation/hand ownership before rebuilding a first-primary weapon's bot-manager state and requesting selection
- stores the item through `StoreItem(...)` only when the follower is a spawned squadmate

Loose-item pickup can use any eligible follower. Body/container looting is reserved for spawned teammates while any spawned teammate under the same boss is alive; recruits become eligible when none remain alive, including raids started without spawned teammates. Busy, distant or inactive living spawned teammates still block recruit assignment.

## Body Looting

Inputs:

- `EPhraseTrigger.CheckHim`
- `EPhraseTrigger.LootBody`

Current assignment:

- requires `InteractableObjects.GetCurBodyLootTarget()`
- spawned teammates receive these orders while any spawned teammate is alive; when none remain alive, recruited/picked-up followers may be assigned
- teammate corpses choose the eligible follower with the shortest complete NavMesh path
- non-teammate corpses prefer the eligible loot carrier within a 22m complete NavMesh path that has free backpack/pocket grid area
- when no follower in range has ordinary cargo room and weapon or gear acquisition is enabled by the matching pickup setting or request, assignment falls back to the reachable eligible follower with the shortest path so the real planner can still use an empty weapon slot or operational vest space
- ownership is reserved through `InteractableObjects.SetBodyLootTaker(...)`
- an explicit player `Check Him` / `Loot Body` order may revisit a corpse that a follower already completed
- checked-body history is retained for autonomous `Go loot` selection, which skips completed corpses
- neither path can assign a corpse while another follower actively owns its loot reservation
- command timeout is 75 seconds

Execution:

- moves to the corpse
- starts a search phase before moving items
- says a pickup-confirmation phrase after the simulated search, when the first real non-dogtag loot move is queued
- uses `EPhraseTrigger.LootWeapon` only when the executable plan makes a weapon the follower's combat primary during this search
- uses `EPhraseTrigger.LootGeneric` for ordinary loot and every non-primary weapon result, including second-primary support, holster, backpack cargo, potential-weapon packages, and an under-ready long gun held inert in the left-shoulder slot
- before ordinary gear/cargo can claim the search cue, pre-evaluates executable secondary promotion, source-weapon primary equip, and backpack-cargo promotion paths; a primary-producing path runs first and owns the single `LootWeapon` cue
- waits a short beat after that pickup-confirmation phrase before executing the first move, so it does not run into `Ready`
- says `EPhraseTrigger.Negative` if eligible non-dogtag loot exists but no executable move can be built
- says `EPhraseTrigger.LootNothing` if no eligible non-dogtag item exists
- plays the loot-search sound while waiting
- search delay is based on corpse pockets, backpack, and tactical vest grid cells, with a bounded cap
- briefly moving outside corpse interaction range preserves an already-started search deadline; returning cannot skip the remaining delay. Debug search-start logs include the deadline and request mode
- after the search delay, plans and executes one live inventory transaction at a time
- marks the corpse loot tree searched for the player after normal completion, unless the player is actively viewing/searching that same body
- says `EPhraseTrigger.Ready` when done after at least one successful non-dogtag move

### Teammate Corpses

Teammate corpses use the protected recovery path.

Rules:

- uses empty compatible equipment slots as cargo space when possible
- does not swap or throw away the looting follower's current kit
- tries backpack, tactical vest, and pocket carry containers for remaining body gear
- treats backpacks and rigs as whole cargo if they fit
- does not empty a backpack/rig when the container itself cannot be carried
- pockets are structural and are not moved as a container, so pocket contents are considered individually

Loadout-mode interaction:

- in `Restricted`, protected teammate gear roots are skipped
- non-protected containers may carry protected descendants, and later cleanup strips protected descendants before extraction or return delivery
- in `Immersive` and `Realistic`, protected-equipment skipping is not applied because fallen teammate gear is lootable in those modes

### Non-Teammate Corpses

Non-teammate corpses use filtered looting.

Candidate order:

1. dogtag, when present on a non-teammate USEC/BEAR body
2. backpack contents
3. pockets
4. worn tactical vest, armor, and headwear as whole-tree candidates
5. eligible tactical-vest contents and installed armor-plate fallbacks
6. weapons

Rules:

- dogtags bypass category and price filters, but still need a backpack/pocket destination
- dogtags are moved to backpack or pockets
- dogtag-only body looting still reports `EPhraseTrigger.LootNothing`
- dogtags successfully collected by a saved teammate identify matching victims in both the player's and teammates' kill-result rows; identification survives loot cleanup and transit and resets for a new raid, while opening/searching a body or a failed pickup alone does not identify it
- normal filtered looting does not take the corpse's worn backpack as a container shortcut
- `Pickup Gear` allows worn armor, armored rigs, tactical rigs, and headwear to be evaluated as whole cargo trees before any fallback contents
- backpack contents are checked item by item
- pocket and vest contents skip magazines entirely so follower reload space is not disturbed
- backpack and container magazines can still be looted if filters, price, and fit pass
- loose armor plates are ignored; an installed plate becomes a fallback candidate only after its parent armor/rig stays at the source, and only at 50 percent or better durability
- normal cargo weapons are priced and moved as whole weapon trees; they are not stripped into parts
- ordinary cargo weapon moves first try empty compatible weapon slots, such as second primary or holster, then fall back to backpack/pockets
- non-weapon successful moves target only backpack and pockets, never the follower's tactical vest

## Container Looting

Input:

- `EPhraseTrigger.LootContainer`

Current assignment:

- requires `InteractableObjects.GetCurLootContainerTarget()`
- an explicit player `Loot Container` order may revisit a container that a follower already completed
- checked-container history is retained for autonomous `Go loot` selection, which skips completed containers
- an active reservation still prevents two followers from searching the same container
- spawned teammates receive these orders while any spawned teammate is alive; when none remain alive, recruited/picked-up followers may be assigned
- locked or inactive containers are ignored
- prefers the eligible loot carrier within a 22m complete NavMesh path that has free backpack/pocket grid area
- when no follower in range has ordinary cargo room and weapon or gear acquisition is enabled by the matching pickup setting or request, assignment falls back to the reachable eligible follower with the shortest path so the real planner can still use an empty weapon slot or operational vest space
- ownership is reserved through `InteractableObjects.SetContainerLootTaker(...)`
- command timeout is 75 seconds

Execution:

- moves to the container
- opens the container if shut
- starts a search phase before moving items
- says a pickup-confirmation phrase after the simulated search, when the first real loot move is queued
- uses `EPhraseTrigger.LootWeapon` only when the executable plan makes a weapon the follower's combat primary during this search
- uses `EPhraseTrigger.LootGeneric` for ordinary loot and every non-primary weapon result, including second-primary support, holster, backpack cargo, potential-weapon packages, and an under-ready long gun held inert in the left-shoulder slot
- before ordinary gear/cargo can claim the search cue, pre-evaluates executable secondary promotion, source-weapon primary equip, and backpack-cargo promotion paths; a primary-producing path runs first and owns the single `LootWeapon` cue
- waits a short beat after that pickup-confirmation phrase before executing the first move, so it does not run into `Ready`
- says `EPhraseTrigger.Negative` if eligible loot exists but no executable move can be built
- says `EPhraseTrigger.LootNothing` if no eligible item exists
- plays the loot-search sound while waiting
- search delay is based on total grid cells in the container tree, with a bounded cap
- after the search delay, plans and executes one live inventory transaction at a time
- marks the container loot tree searched for the player after normal completion, unless the player is actively viewing/searching that same container
- closes the container on normal completion
- combat, timeout, or safety interruption can leave the container open
- says `EPhraseTrigger.Ready` when done after at least one successful move

Container contents use the same filtered-loot planner as non-teammate corpse contents.

## Looting Settings

`Looting Settings` appears in `My Squad -> Settings` after `Raid Settings`.

Price controls:

- `Minimum Price`
- `Maximum Price`

Both are integer rouble inputs. The current max configurable value is `99,999,999`. A value of `0` disables that bound.

Category controls:

- `Pickup Food`
- `Pickup Meds`
- `Pickup Valuables`
- `Pickup Weapons`
- `Pickup Gear`

The five pickup category checkboxes default on. There is no separate equipment-acquisition toggle.

Category mapping:

- `Food` covers food and drinks.
- `Meds` covers usable medical items, drugs, stimulators, and med kits.
- `Valuables` covers barter items, keys, special items, info items, money, and other non-gear loot.
- `Weapons` covers weapons, ammunition, magazines, weapon mods, and grenades.
- `Gear` covers helmets, body armor, armored rigs, tactical rigs, and their complete carried trees.

Whole wearable trees are considered before their contents. A qualifying helmet moves with all installed devices. A qualifying armor vest, armored rig, or tactical rig moves with installed plates and carried contents. If armor or a rig cannot be taken as a whole, eligible contents are considered separately. An installed plate is eligible only through this fallback, only when `Pickup Gear` is enabled, only when it passes price, and only when current durability is at least 50 percent of current maximum durability. Loose plates remain excluded.

Empty-slot acquisition has no separate toggle. The obsolete `10 LootAllowGearSwapping` value is no longer read or bound. Post-raid ownership still follows the active loadout management mode.

`Pickup Weapons` enables ordinary weapon cargo, empty-primary acquisition and optional secondary/holster additions. `CMD: Get Weapon` and `CMD: Loot & Get Weapon` enable that same acquisition policy for their request even when the saved checkbox is off, retaining the selective-weapon rules above. Missing-primary equipment plans retain their price bypass; ordinary weapon cargo still passes min/max price. Occupied slots are never replaced.

`Pickup Gear` or the matching one-request gear command enables existing empty-vest acquisition as well as wearable cargo. Other readiness, protection, loadout-mode and executable-placement checks remain unchanged.

## Price Checks

Filtered body/container looting checks category before price.

Money is still controlled by `Pickup Valuables`, but it ignores `Minimum Price` and `Maximum Price` once that category is enabled.

`FollowerLootPriceService.CalculateItemTreeRoublePrice(...)` prices the whole item tree once:

- uses cached ragfair prices when available
- falls back to handbook base prices
- refreshes market prices at most every 300 seconds
- counts stack sizes
- treats roubles as 1 rouble each
- ignores structural inventory roots such as `InventoryEquipment`, `PocketsItemClass`, and `BuiltInInsertsItemClass`
- floors the final total to a non-negative rouble value

The price service intentionally evaluates the tree as a whole. It should not be used to justify stripping a weapon, helmet, armor item, or container into sub-parts.

## Inventory Destinations

Filtered body/container looting uses these destination rules:

- weapons can use empty compatible weapon slots before backpack/pockets
- non-weapons use the equipped backpack's visible grids first, with pockets only as fallback
- the follower's tactical vest is not used as carry space
- secure container is not used
- eligible installed plate fallbacks use backpack or pockets; loose plates remain excluded

This preserves tactical vest space for magazines and avoids destabilizing combat reload behavior.

## Tracking And Return Bookkeeping

Successful squadmate cargo moves call `InteractableObjects.StoreItem(...)`. Recruit fallback permits searching and physical pickup without turning the recruit into a saved squadmate or enabling saved-squad loot-return tracking.

Items transferred through `View Backpack` have a separate strict-cargo provenance:

- each newly added root and every item currently inside that root are recorded by item id
- strict-cargo weapons are not promoted into primary/support roles
- strict-cargo magazines are not recruited from the backpack for weapon readiness
- provenance is per item tree, so a manually supplied magazine remains strict cargo even when a different compatible magazine was acquired through a command
- taking an item back out of the follower backpack removes its strict-cargo provenance; ordering the follower to pick it up later makes it gear-eligible again
- an explicit loose-item pickup, body search, or container search clears strict-cargo status only for the exact tree acquired by that command
- narrow missing-weapon exception: when both shoulder slots are empty and the player orders a compatible loose detachable-magazine weapon pickup, compatible magazines and loose ammunition already in the follower backpack are adopted as that weapon's support package; unrelated manually placed cargo remains strict
- this exception settles magazine top-off or insertion and reload-safe fast-access moves before the existing live-readiness evaluator selects first primary or second primary
- backpack inspection remains active until this provenance is recorded, preventing the idle weapon evaluator from racing the close callback

Equipped gear and return eligibility

The courier and the escape notification share the sender format from `NpcMessage.PostRaidMember`. Both normal pickup and transit restoration send `member.Info.Side` as a faction name. The server validates this field before it handles the item list.

- Only add into empty equipment slots. Raw acquisition tracking remains available if the item later becomes cargo.
- A seated magazine and its loaded ammunition stay with the weapon. Exact magazines registered to a retained first-primary, second-primary or holster weapon also stay in the kit while directly in the equipped vest or normal pocket grids, even when empty or previously tracked as player-owned cargo. Their loaded rounds follow the magazine. Registration for a weapon no longer equipped does not qualify. Backpack, secure-container, nested-container and unregistered magazines remain cargo; nested-root checks prevent duplicate delivery. The same final filter supplies return mail and equipment/death-escape snapshots, preventing retained magazines from also being returned.
- Saved squad members persist retained equipment through the escaped Default snapshot, including raid wear and consumed supplies in Restricted when Field Upkeep is enabled. Field recruits do not enter the mail-return path.
- In Restricted with Field Upkeep off, a tracked acquired weapon in the primary, secondary or holster slot goes into the normal return flow. Its non-protected attachments, seated magazine and tracked spares follow the same return rules. Original protected parts are filtered before cloning with fresh IDs.

Weapon trees are also registered through `RegisterLootedWeaponTree(...)` so patrol reload maintenance can treat picked-up weapons as carried loot and avoid wasting spawned magazines on them.

Weapon moves refresh the follower weapon list, item icon, and equipped slot model after the bot-side transaction so the assembled weapon tree is rendered from its current parts.

Tracked follower loot is not the same thing as protected teammate gear:

- tracked follower loot belongs to the player-facing return/recovery flow
- protected teammate gear belongs to the loadout-management/extraction cleanup flow
- an item tree can pass through real inventory space, so code touching loot movement must keep physical inventory state and tracking caches aligned

Optional external replacement integrations must preserve physical item state and bookkeeping together; core does not implement occupied-equipment replacement.

## Reference Behavior

### Vanilla

The vanilla patrol real-looting path is a simple state machine:

1. assemble all loot-point items
2. try equipment replacement
3. fallback non-equipped items into cached bot containers

For replacement, vanilla asks `FindEquipmentSlotToReplaceWithBetterItem(...)` for a compatible slot. If a replacement is accepted, vanilla throws the current item first, then moves the new item into the equipment slot.

The helper uses compatible equipment slots and compares occupied-slot replacement candidates by base price and rarity. Patrol real-looting calls it with primary weapon replacement disabled, so generic weapons are considered for secondary/holster instead of first primary.

This is useful as a reference but is too blunt for spawned squadmates because throw-first replacement can break follower loot tracking, protected item ids, and post-raid bookkeeping if copied directly.

### LootingBots

LootingBots uses a richer policy layer:

- optional simulated examine time
- handbook or ragfair prices
- optional weapon value from attachments
- optional weapon attachment stripping
- gear equip/pickup allow-lists
- armor/helmet/armored-rig swaps by armor class
- backpack swaps by container size
- tactical rig swaps by size with armor-class constraints
- weapon swaps by price against equipped weapons
- transfer of loot from old thrown backpacks/rigs after a swap

This is useful as a reference but does not match pitFireTeam's current constraints. pitFireTeam should keep whole-tree handling and should not inherit weapon stripping, plate stripping, or broad throw-first gear replacement.

## Empty-Slot Acquisition Contract

Existing acquisition, readiness, promotion into an empty primary slot, and ammunition maintenance remain supported. Core never replaces an occupied equipment slot. Primary, helmet, armor, vest and backpack replacement plans are cancelled; a future optional addon may integrate other mods' replacement behavior.

General rules:

- use the matching pickup category or one-shot request for empty-slot acquisition; no additional setting is required
- allow additive equipment acquisition in any loadout management mode when the matching category is enabled
- require weapon pickup authorization for all empty weapon slots; retain the existing missing-primary price bypass and ordinary cargo price filters
- in every mode, fill only empty equipment slots. With raid gear persistence enabled, equipped acquisitions stay in the kit. With Restricted Field Upkeep off, tracked equipped firearms are returnable alongside ordinary cargo.
- add easy gear equip as an explicit planner before the current carry-space planner
- never displace occupied gear or throw it away to equip found loot
- compare whole item trees; do not compare a weapon by disassembling it
- do not strip weapons for attachments
- do not strip helmets for accessories
- do not strip plates as part of an equipment acquisition decision; the separate filtered-cargo fallback may take an eligible installed plate after its parent gear remains at the source
- do not use the follower's tactical vest as cargo
- operational magazine moves into the follower's tactical vest are allowed only as part of an accepted weapon equip or ammunition-maintenance plan
- preserve tracked-loot and protected-gear bookkeeping on every successful move/drop
- apply the shared spawned-teammate/recruit eligibility rule at assignment, reservation and execution

### Easy Weapon Equip

This is the preferred first weapon path because it does not displace an existing weapon.

Rules:

- if `FirstPrimaryWeapon` is empty, a detachable-magazine long gun is evaluated from its inserted magazine and all compatible non-empty magazines in vanilla fast access
- vanilla fast access is the follower's tactical vest plus pockets; backpack magazines remain cargo and never contribute
- readiness requires actual usable rounds by caliber: pistol/SMG/intermediate rifle 60; 9×39/.366 TKM 40; 7.62×51/7.62×54R/6.8×51 30; .338 Lapua 20; shotgun 12; unknown/custom ordinary calibers 60
- magazine capacity and theoretical compatible templates never change the target; five-round, half-full and drum magazines receive no artificial credit
- compatible inserted and fast-access magazine rounds combine by actual count, plus live compatible chambered rounds counted once
- specialized launcher feeds retain their separate existing readiness; grenade/flare calibers are outside ordinary detachable readiness
- a detachable-magazine weapon with no inserted magazine first receives the most-loaded compatible magazine from the same body/container through a real transaction
- insertion is a staging step: after it completes, the normal loaded-weapon planner runs again against live inventory, reserves reload landing space, moves fitting spares, and decides primary, secondary, or cargo placement
- a package that remains under-ready after insertion follows the existing secondary and potential-cargo policies; `Pickup Weapons`, whole-tree price, and backpack fit still control ordinary cargo
- a no-inserted-magazine cargo package moves compatible magazines first and the weapon last; if the complete package cannot fit, the magazines stay at the source and the weapon is tried alone as cargo; if the weapon also cannot fit, it stays at the source
- compatible spare magazines from the loot source must physically fit in the vest or pockets as operational magazines, not cargo
- compatible spare magazines must be loaded to count as operational support
- for an empty-primary candidate, magazine maintenance runs only after the planner proves which source magazines can enter operational vest/pocket carry
- the inserted magazine is maintained first; accepted partial spares are then considered from fullest to least full, with equal-shape placement candidates ordered by their live round count
- compatible source magazines may donate their top cartridge stack directly into the inserted magazine or a fuller accepted spare through EFT's real magazine-load transaction; the least-full useful donors are drained first
- a source magazine that cannot itself be carried may still donate good compatible rounds, but accepted spares never pull rounds back out of a fuller accepted spare on a later planning pass
- after donor consolidation, compatible standalone loose source ammunition tops off the remaining useful acquired magazines through the existing real EFT transactions
- empty same-source magazines may enter this top-off plan when their shape can satisfy the operational carry and reload-reserve rules after loading
- empty magazines are admitted only to this provisional placement plan; they are not moved as operational or backpack cargo until a successful top-off gives them usable rounds
- an external inserted magazine is temporarily moved into free grid space on the same body/container, filled there, and restored before normal weapon planning resumes; no source grid space means that inserted magazine is left unchanged
- top-off never modifies the follower's existing pre-raid magazines, preventing found rounds from being merged into an original equipment tree whose Restricted return ownership would be ambiguous
- top-off compares each source cartridge with all compatible ammunition already carried by the follower plus the inserted/source magazines accepted into the operational package; quantity need and the penetration delta against that round-weighted stock jointly decide whether a downgrade is worthwhile
- readiness being satisfied by partial magazines does not skip top-off: the same need/power/opportunity policy may still fill their free capacity with a worthwhile upgrade, while sufficient equal-or-better package ammunition rejects redundant source rounds
- penetration quality is evaluated in five-point steps: `38` accepts down to `35`, while an exact `35` boundary accepts down to `30` when ammunition is needed
- stocked-ammo opportunities score penetration improvement in those five-point steps against the useful source quantity; `50+` penetration is always worth acquiring when the upgrade path is enabled
- this carried-ammunition comparison is broader than immediate reload readiness: strict cargo can prevent collecting redundant weaker rounds, but it still cannot make a detachable-magazine weapon operational until valid magazines occupy fast access
- every top-off transaction must settle before the resulting magazine count participates in readiness; failures leave the weapon decision to the actual live counts
- the same top-off-first order applies when a later body/container search supplies ammunition for a tracked second-primary or backpack-cargo candidate: fill its acquired inserted/source magazines, rerun operational-magazine placement and readiness, then route any remaining accepted loose rounds through reload-safe vest space, pockets, backpack, and finally the secure container
- reload landing space is selected from the compatible magazines actually available for the weapon, not permanently from the inserted magazine
- every new-weapon magazine plan also preserves the equipped weapons' reload reserve, even when an inserted magazine alone satisfies ammunition readiness
- rig/pocket move construction and queued execution check the exact destination against cloned grids: an equipped primary, secondary or holster magazine that can land before the move must still fit afterward. Each shape is checked independently against the same free layout (shared space, not one reserved opening per gun); already-unusable oversized magazines do not block all looting. Moving the inserted magazine itself into storage does not require another opening for that same magazine
- candidate magazine shapes are tested largest first; a shape qualifies as the reload reserve only when fast access can hold one magazine of that shape and still leave room for another of the same shape to land
- if a large shape cannot satisfy that pair test, the planner tries the next smaller shape; after finding a valid reserve, it revisits larger magazines and carries each one that individually fits while preserving the selected smaller landing space
- this permits layouts such as `1x1 magazine | 1x2 magazine | empty 1x1 landing space`: the `1x2` can be used and dropped when it cannot land, while the `1x1` magazine retains a valid reload cycle
- an oversized inserted magazine that cannot land in available fast access does not block the weapon; vanilla may drop it on the first reload, after which the selected fitting magazine shape owns the reload reserve
- the accepted weapon equip queues compatible loaded source magazines one at a time while fast-access space remains valid, then decides the weapon destination from settled live inventory
- support magazines bypass normal loot filters once the weapon itself has been accepted; they still must be loaded, compatible with the accepted weapon, safe to take, not already in the follower inventory, and physically placeable in fast access
- magazine fit must use the actual magazine shape, not just total cell count; two-cell, three-cell vertical, and two-by-two magazines have different practical vest requirements
- oversized compatible spare magazines that cannot fit in vest or pockets do not count as operational spares
- compatible magazines that cannot enter fast access are moved to backpack cargo when space permits; those backpack magazines do not contribute to readiness
- only after an accepted weapon is physically equipped in `FirstPrimaryWeapon`, compatible source magazines that fit neither fast access nor backpack remain at the source and may be emptied for ammunition
- secondary, holster, backpack-cargo, and rejected weapon outcomes do not salvage ammunition; their leftover magazines remain loaded at the source
- left-behind magazine ammo is planned one cartridge stack at a time in this order: reload-safe tactical vest, pockets, backpack, then secure container; oversized internal cartridge groups are split at the ammo template's loose-stack limit, and the complete magazine is capacity-preflighted before its first stack moves, so known insufficient room leaves that magazine loaded at the source; EFT commits generated loose stacks separately, therefore an interruption or runtime transaction failure stops the remaining salvage without claiming cross-transaction rollback
- cartridge groups inside a magazine are never moved as ordinary inventory items; execution follows EFT's unload model by seeding a one-round loose stack through the ammo-to-address operation, filling it through ammo-to-ammo transfers, then advancing to the next internal cartridge group
- tactical-vest ammo placement must still leave an opening for the largest compatible magazine carried for an equipped primary/secondary weapon; an inserted oversized magazine that cannot fit any vest grid is excluded because vanilla must place or drop it elsewhere during reload
- a holstered pistol captured as part of the follower's initial equipment reserves a second, independent vest opening using its largest compatible carried magazine shape; raid-acquired holster weapons do not receive this additional reserve
- ordinary cargo weapons do not receive this ammo-salvage bypass; their weapon and magazine package remains controlled by `Pickup Weapons`, price, and backpack fit
- a weapon that reaches the readiness threshold goes into `FirstPrimaryWeapon`; a weapon still below threshold uses empty `SecondPrimaryWeapon` as an inert support holding slot
- pitFireTeam does not force vanilla to treat a secondary-only long gun as the bot's main weapon
- a compatible loose magazine already in the follower backpack may be moved into vest/pockets for a newly found weapon, but only when the complete combined plan makes that weapon primary-ready
- if the weapon plus backpack spare remain under threshold, the spare stays in the backpack and the weapon goes to secondary
- when a low-loaded found weapon, a found source spare, and a backpack spare collectively pass readiness, the source spare moves first, the backpack spare follows, and the weapon then equips as primary
- when a later compatible magazine raises the actual fast-access total to the threshold, an idle out-of-combat follower promotes the tracked support weapon, or one unambiguous tracked backpack cargo weapon, into the still-empty primary slot and registers it normally
- this idle reevaluation runs after a commanded loose-magazine pickup finishes, so the pickup command keeps its existing placement and voice behavior while the settled inventory can make a carried weapon usable
- a ready tracked secondary keeps priority; if multiple backpack weapons are simultaneously ready, automatic cargo promotion waits for the future weapon-comparison phase
- when settled magazine work makes the tracked secondary ready but EFT still reports busy hands, the command retains that exact promotion through loot completion, waits for the two-second Attention-style reset, and retries the slot transaction without waiting for combat memory to clear
- when that later spare is found during another body/container search, it starts the transfer chain; compatible backpack cargo then moves into fast access before the tracked secondary promotes
- evaluate a tracked secondary against newly found compatible magazines before evaluating another weapon package from the same body/container
- if that secondary becomes ready, promote it to primary; other source weapons then use ordinary filtered cargo handling
- while first primary is empty, if second primary is occupied and a new candidate remains unready, `Pickup Weapons` and the weapon's whole-tree minimum/maximum price decide whether it may become potential-weapon cargo
- after the weapon passes those ordinary cargo filters, compatible loaded source magazines join its backpack package when space permits; magazines move first and the weapon moves last
- if the package cannot fit, leave its magazines at the source and try the weapon alone; if the weapon cannot fit, leave it too
- if weapon pickup is disabled for this request or the weapon fails price, leave both the weapon and its package magazines at the source
- compatible bundle magazines that do not fit in the backpack remain at the source
- if `FirstPrimaryWeapon` is occupied, `Pickup Weapons` is enabled, and `SecondPrimaryWeapon` is empty, a long gun with an inserted magazine and usable ammunition may be added as a real vanilla support weapon
- compatible loaded source magazines for that support add bypass price only while they fit in vest/pockets and preserve landing space for the inserted magazine; because the weapon remains second-primary support, overflow magazines remain loaded at the source
- after that support weapon is moved, announce it with `EPhraseTrigger.LootGeneric`, refresh vanilla slot state, and create `WeaponManager.Info[SecondPrimaryWeapon]` without forcing a hand switch away from the working primary
- once first and second primary are occupied, another long gun is ordinary filtered cargo; it cannot recruit a potential-weapon magazine package
- when holster is occupied, a found pistol is likewise ordinary filtered cargo and its compatible magazines do not inherit a package bypass
- if `Pickup Weapons` is enabled and `Holster` is empty, a valid pistol may be equipped there as a non-primary `EPhraseTrigger.LootGeneric` result
- if the matching slot is occupied, do not replace it
- still register the moved weapon tree as looted so patrol reload maintenance does not feed spawned magazines into cargo/support weapons
- when an accepted looted weapon becomes first primary, patrol reload may use its originally inserted magazine and magazines successfully acquired for that weapon package; mechanically compatible spawned magazines remain excluded
- body/container looting records a newly equipped primary but does not select it while more loot transactions or the request-layer interaction remain active
- after all moves finish and the loot command clears, wait one second for inventory/interaction ownership to close, apply the same `FollowerRecovery.SoftReset(...)` recovery step used by `Attention`, then refresh selector slot caches, rebuild `WeaponManager.Info[FirstPrimaryWeapon]`, and request the normal vanilla main-hand transition
- commanded loose-primary pickup uses the same one-second post-pickup recovery and selection handoff after its pickup state clears
- if a tracked looted weapon was already held inert in second primary, register `WeaponManager.Info[SecondPrimaryWeapon]` once the new first primary exists so vanilla can use it as the real support weapon
- do not pre-gate that request with `CanChangeHands()`: the check includes interaction/controller states that vanilla's scheduled weapon process owns and may not clear until the transition is requested
- if selector state remains mid-transition, retry through the bot delayed-task manager and use a bounded current-state fast-forward only after the ordinary draw window; stop immediately if the follower dies or leaves the active bot state

Missing-primary weapon acquisition ignores min/max price once `Pickup Weapons` or the current weapon request authorizes acquisition. The same authorization applies to optional second-primary or holster additions. Supporting spare magazines bypass the normal loot filters only after the corresponding primary or Pickup-Weapons-authorized support plan is accepted.

### Grenade-Launcher Slot Preference

Standalone grenade and rocket launchers are the exception to the ordinary missing-primary destination policy. The acquisition planner treats them as tactical support weapons and prefers `SecondPrimaryWeapon` whenever a conventional shoulder weapon can occupy `FirstPrimaryWeapon`.

- when the same body/container contains a launcher and a conventional long gun, plan the conventional weapon first, force it into first primary even when it is empty or below the normal readiness threshold, and place the launcher in second primary
- when the follower currently has a launcher in first primary and finds a conventional long gun, move the launcher to empty second primary before processing the new weapon; the conventional weapon then becomes first primary
- when first primary is empty and a conventional weapon is being held in second primary for insufficient ammunition, finding a launcher promotes that conventional weapon to first primary without a readiness gate, then places the launcher in second primary
- when the follower already has a conventional first primary and empty second primary, a found launcher may fill second primary when `Pickup Weapons` or the current weapon request enables acquisition; this support-only result uses `LootGeneric`
- loose-ammunition support is planned in weapon-role order: finish the accepted conventional primary package first, then plan compatible ammunition for the accepted secondary launcher
- accepted launcher grenades use the shared loose-ammunition order of tactical vest, pockets, backpack, then secure container; each follow-up rechecks the settled inventory before choosing its destination
- when no conventional shoulder weapon is carried or found, a launcher may still use first primary through the existing missing-primary path
- these internal slot moves are staging transactions: they do not count the already-carried weapon as newly looted or register it for post-raid return a second time
- once the conventional primary exists, the normal delayed primary registration/selection path also refreshes the launcher as vanilla support weapon state

This is slot-role normalization, not general weapon comparison. It does not compare two conventional primaries, displace an occupied second-primary slot, or select a better launcher.

### Compatible Loose-Ammunition Support

Once a body/container weapon has been accepted as equipment or as filtered weapon cargo, compatible loose ammunition from that same source may accompany it regardless of whether the weapon uses detachable magazines, an internal feed, or supported direct chambers.

- loose ammunition never contributes speculatively to detachable-magazine readiness; only rounds committed by the dedicated top-off path count
- internal-magazine and supported chamber-fed weapons may first load compatible loose ammunition through their dedicated real transactions; only settled loaded rounds and fitting reserve stacks contribute to readiness
- ordinary loose ammunition, including launcher grenades, is placed in reload-safe tactical-vest space, pockets, backpack, then secure container
- loose-ammunition planning and execution both re-evaluate live container occupancy after each move, so later stacks spill into the next normal storage area instead of being sent directly to secure storage
- tactical-vest fallback must preserve the existing long-gun and initial-holster reload landing spaces
- source ammunition inside another weapon or magazine is not loose ammunition and is never selected by this path

### Tactical Primary Ammunition

When `Pickup Weapons` enables normal weapon work, loose ammunition on a searched body/container is evaluated against the equipped detachable-magazine primary before ordinary filtered pickup:

- secure-container room removes the quantity cap, but not ammunition-quality
  judgment: equal ammunition, an already-carried ammunition type, and stronger
  ammunition may continue filling secure storage even when the tactical reserve
  is already sufficient
- materially worse ammunition still requires the normal shortage justification;
  once secure storage cannot accept the complete stack, all need, quality,
  reserve, and general-inventory-space rules apply normally
- magazine top-off uses weapon pickup authorization but bypasses ordinary price filters; selective weapon requests prepare only their chosen package, not unrelated equipped weapons
- if the primary is not ready, compatible empty or partial magazines already in vest/pockets are filled before source-ammo acquisition is considered; the inserted magazine is not modified by this phase
- carried loose ammunition is preferred as the top-off supply; this includes the managed primary-ammo stacks injected into the secure container in every non-Realistic mode
- `Immersive`/`Realistic` may use compatible searched-source ammunition after carried supply; `Restricted` do not merge searched rounds into protected spawned magazines and may only carry accepted source ammunition as returnable cargo
- top-off only fills free capacity: it never unloads, replaces, or rearranges cartridges that are already inside a magazine
- after existing magazines are topped off, compatible source magazines are assigned to reload-safe vest or pocket space before remaining loose ammunition is judged as surplus; an empty source magazine participates only when compatible loose ammunition is available to fill it
- **need weight** is the compatible carried-round deficit against the weapon's caliber-based reserve target
- **power weight** is source penetration versus the round-weighted penetration of all compatible rounds already carried, including loaded magazines, chambers, loose stacks, and strict cargo
- below half the reserve target, critical need accepts any mechanically compatible source round
- between half and the full reserve target, need weight and the relative penetration gain/loss are combined; severe downgrades can be rejected when the remaining shortage is small
- at or above reserve, additional ammunition is limited to the secure-storage
  rule above; otherwise the existing tactical upgrade decision applies
- these tactical decisions supersede ordinary price/category pickup only for loose rounds compatible with the equipped primary; unrelated ammunition remains under normal filters
- compatible loose ammunition accompanying an accepted weapon package reuses this evaluator; accepted source stacks are counted sequentially so crossing the reserve target can stop later redundant stacks in the same search
- penetration drives the weighted decision; damage and armor damage are deterministic ordering tie-breaks between otherwise equal source cartridges

### Tactical Secondary Ammunition

An already-equipped detachable-magazine secondary receives ammunition maintenance only after the working primary has had first claim on the searched source:

- when `SecondPrimaryWeapon` is empty, an executable shoulder-weapon package
  receives the remaining fast-access space before holster maintenance begins
- secondary maintenance follows weapon pickup authorization; selective requests do not maintain unrelated weapons
- the secondary remains in `SecondPrimaryWeapon`, the primary remains selected, and this phase performs no promotion or replacement
- maintenance tops off the magazine inserted in the equipped support weapon
  before collecting compatible spare magazines or carrying remaining loose rounds
- primary, secondary, and holster magazine maintenance all use that same order, preventing usable primary magazines from falling through into ordinary backpack cargo
- a looted secondary may top off only fast-access magazines registered to that weapon's accepted package; compatibility alone cannot make it consume the primary's magazines
- a non-looted secondary may use the follower's ordinary compatible fast-access magazines from the original loadout
- carried compatible loose ammunition is used before searched ammunition
- searched rounds may fill registered looted-secondary magazines in every loadout mode; protected original magazines accept searched rounds only in `Immersive` or `Realistic`
- remaining searched stacks use the existing need/power policy and protected loose-ammo storage order
- compatible loaded source magazines are then considered one at a time for tactical vest or pockets; magazine and loaded cartridges must both match the secondary
- each accepted source magazine is registered to the secondary and the next move is rebuilt from settled inventory
- source-magazine placement preserves one shared reload landing opening sized for the largest relevant magazine across the equipped long guns; overflow remains at the source and cannot fall through into ordinary cargo
- fast-access placement prefers the smallest compatible vest grid, so 1x1 pistol
  magazines and loose-ammo stacks use 1x1 cells before consuming larger grids
- a direct `Loot This` magazine pickup is assigned primary-first to a compatible equipped long gun only when it lands in vest or pockets; backpack and View Backpack magazines remain cargo
- internal-magazine and chamber-fed secondaries use the same primary-first source
  ownership, tactical-ammunition policy, real feed-loading transactions, and
  protected reserve storage; they remain in the support slot while a working
  primary exists
- shotguns continue acquiring useful loose shells until three full ammunition
  stacks are represented; their small tube or chamber capacity does not lower
  that tactical reserve target
- holster acquisition reuses the same support-package path even when a
  second-primary weapon exists; when both support slots are occupied, all
  secondary maintenance completes before holster ammunition is considered

### Internal-Magazine Weapon Readiness

Tube-fed and other `InternalMagazine` weapons use a separate loose-ammunition path:

- ordinary internal-magazine weapons use the shared caliber target; attached feed capacity affects loading only, while specialized launchers retain their separate two-load rule
- loaded contribution is the live rounds in the attached magazine plus live rounds in the chamber
- reserve contribution comes only from compatible loose ammunition already carried in vanilla reload-search locations, or source stacks proven to fit in secure container, pockets, backpack, or reload-safe vest space
- loose ammunition inside another magazine or weapon never counts
- ammunition manually placed as strict cargo through `View Backpack` never counts until it is removed and reacquired through a command
- if the attached magazine has room, the planner loads compatible source ammunition into it first through a real EFT transaction
- the load transaction is verified by an increased live loaded-round count before reserve moves or weapon placement continue
- internal-magazine revolvers use the cylinder's ammunition compatibility directly; they do not require a separate chamber slot to accept loose reserves
- compatible source reserves bypass price/category filters only inside the accepted internal-weapon plan; stacks that do not fit the shared loose-ammo destination policy remain at the source and contribute nothing
- after all transactions settle, a ready weapon enters first primary; an under-ready loaded weapon uses empty second primary; with no equipment destination, ordinary `Pickup Weapons` and price rules own cargo
- when the follower already has a working primary and `Pickup Weapons` is enabled, a loaded internal-magazine weapon may be added to empty second primary as usable support and announces `EPhraseTrigger.LootGeneric`
- later compatible source ammunition may complete and promote one tracked internal-magazine secondary or backpack weapon

### Chamber-Fed Weapon Readiness

Supported non-launcher `OnlyBarrel` weapons, including single-shot and double-barrel break actions, use their live chambers as the attached feed:

- readiness uses the shared caliber target; a two-chamber shotgun needs 12 total usable shells
- only live, unspent chamber rounds contribute as loaded ammunition
- compatible loose reserve rounds use the same strict-cargo exclusion and secure-container, pockets, backpack, reload-safe-vest placement rules as internal-magazine reserves
- an empty or partially loaded weapon fills one empty chamber at a time through vanilla's off-hands `Weapon.Apply(...)` inventory transaction
- every chamber transaction must settle and increase the live chamber count before another shell, reserve stack, or weapon destination is planned
- the caliber target is only the primary-readiness threshold; accepted compatible source stacks still move whole through the established loose-ammo policy
- a ready chamber-fed weapon enters first primary; an under-ready loaded weapon may use empty second primary; ordinary `Pickup Weapons` and price rules own cargo when no equipment destination is available
- with a working primary, an optional chamber-fed support add still requires `Pickup Weapons` and announces `EPhraseTrigger.LootGeneric`
- later compatible source shells may complete and promote one tracked chamber-fed secondary or backpack weapon

Still deferred weapon-feed cases:

- holster-revolver cylinder transactions that cannot use the shared internal-magazine path
- equipped-primary donor-magazine consolidation remains separate from the acquired-weapon package path
- keep each feed system separate from detachable-magazine handling and implement/test it as its own scenario

### Empty Tactical-Vest Slot

With `Pickup Gear` or a gear request enabled, a found tactical vest may equip into an empty compatible vest slot in any loadout mode. An occupied vest is retained, regardless of protection or capacity. There is no old-vest transfer, content migration or replacement transaction. Ordinary gear cargo still follows its category, price and capacity filters.

Occupied primary, secondary, holster, headgear, armor, vest and backpack replacement is outside core. The proposed upgrade-evaluation version of `CMD: Get Weapon` is abandoned; existing CMD weapon requests remain category-specific loot requests.

## Return-policy qualification

2026-10-15 registered magazine retention: `Verify-FollowerReturnPolicy.ps1` passes 426 assertions covering primary, secondary and holster registrations, loaded/empty magazines in vest and pockets, backpack/secure/nested/special-slot exclusions, cargo weapons, unregistered magazines, loaded-round descendants, duplicate tracking and squad admission before lookup. The shared production filter supplies both mail and equipment/death-escape snapshots. Gear Swap passes 313 assertions, Apply protection 66 and Restricted magazine recovery 20. The Debug core build passes with zero warnings/errors. These fixtures do not establish live extraction, retained loadout or mail behavior; fresh raid testing remains required.

## Test Checklist

Body/container basics:

- no eligible non-dogtag items -> `LootNothing`
- eligible item but no backpack/pocket/equipment destination -> `Negative`
- eligible non-dogtag items -> search sound, wait, pickup-confirmation phrase, short beat, move items, `Ready`
- weapon becomes the follower's combat primary during this search -> pickup confirmation is `LootWeapon`
- weapon becomes second-primary support, enters holster, remains backpack cargo, or stays an under-ready left-shoulder candidate -> pickup confirmation is `LootGeneric`
- search sound stops when search ends
- completed container closes
- interrupted container may remain open
- command replacement is ignored while searching
- combat interruption stops looting

Assignment:

- body/container commands exclude recruits while any spawned teammate is alive, then enable recruits after the last spawned death or in a recruit-only raid
- non-teammate body/container assignment only picks followers with a complete NavMesh path of 22m or less
- followers with active/pending loot commands are skipped so rapid commands split across followers
- an assigned pickup/body/container looter is command-locked until cleanup; later boss commands skip that follower and select another eligible teammate
- followers with no backpack/pocket free area are skipped for filtered body/container looting
- explicitly ordering a completed corpse searches it again; autonomous `Go loot` skips completed corpses
- an active body reservation still prevents a second follower from looting the same corpse

Filtered body/container rules:

- dogtag is moved before any vest, magazine, or weapon transaction on non-teammate USEC/BEAR bodies
- dogtag-only body looting still says `LootNothing`
- a fallen saved teammate's equipped dogtag stays on the body in every loadout mode, including after removal from the active squad. This applies to player transfers and follower loot orders. Tags carried as cargo and dogtags on field recruits or other PMCs remain lootable.
- backpack magazines can be looted if eligible
- pocket and vest magazines are skipped
- loose armor plates are ignored; installed plates may be taken as price-qualified, 50-percent-durability fallbacks after their parent armor/rig stays behind
- tactical vest is not used as follower carry space, except operational magazine placement during an accepted weapon equip or ammunition maintenance
- ordinary cargo price minimum and maximum apply to whole item trees
- ordinary cargo category filters apply before price
- missing-primary and optional support/holster acquisition require `Pickup Weapons` or the matching one-shot weapon request; there is no extra toggle
- support acquisition shares one planner, but slot ownership remains explicit:
  shoulder weapons use second primary and pistols may independently use an
  empty holster after the shoulder package has had first claim on fast access

Empty-slot acquisition and weapon-support tests:

- missing-primary weapon equip uses the centralized caliber-based actual-round readiness formula after all planned fast-access transfers settle
- ordinary tube-fed/internal-magazine weapons load the attached magazine first, then count only settled loaded rounds and fitting loose reserves toward their caliber target
- supported single- and multi-chamber break-action weapons load empty chambers one real round transaction at a time and use the caliber target (12 total shells for shotguns); accepted compatible loose-ammo stacks still move whole
- internal-feed loose ammunition nested in magazines/weapons or marked as strict cargo is ignored
- accepted weapon-support loose ammunition uses secure container, pockets, backpack, then reload-safe vest space; detachable-magazine readiness remains magazine-only
- detachable-magazine loose-ammo top-off fills acquired inserted/source magazines before readiness and never counts uncommitted loose cartridges
- an EFT-rejected loose-ammo top-off restores an inserted magazine once, marks that exact ammo source terminal for the current search, and continues planning instead of repeating the detach/restore cycle until timeout
- acquired detachable-magazine packages consolidate compatible partial donor magazines before loose-ammo top-off and readiness; every donor transfer must settle before the next planning pass
- tracked-secondary top-off runtime passed with an empty `0/30` inserted magazine, one `30/30` source spare, and compatible loose ammunition: settled readiness reached `60/60`, promotion used `LootWeapon`, and remaining accepted rounds entered protected storage
- a later donor-consolidation test exposed two ordering gaps now awaiting retest: loot-time `handsBusy` discarded a ready promotion until combat ended, and a refillable empty source magazine was rejected before top-off; both are now preserved through command-owned post-loot promotion and provisional empty-mag placement
- after magazine maintenance, remaining source-ammo pickup uses the shared need/power model against the follower's complete compatible cartridge stock; top-off itself is driven by missing operational magazine capacity
- an equipped primary with a critical shortage accepts weaker compatible ammunition; a small shortage can reject a large penetration downgrade; sufficient stock rejects equal/weaker ammunition
- normal equipped-primary top-off follows `Pickup Weapons`, uses carried loose supply before searched rounds, and never removes existing magazine cartridges
- large compatible spare magazines that do not fit the vest/pocket grids while preserving reload landing space do not count as operational spares
- a usable pistol package with working primary and empty holster uses the same
  support magazine/readiness planner, then registers the
  pistol in `BotWeaponManager.Info[Holster]`
- an occupied second primary does not block holster acquisition; it remains
  vanilla's preferred support role, and its ammunition is maintained before
  the holstered weapon receives compatible source supplies
- an under-threshold weapon uses empty secondary; with secondary occupied, only ordinary filtered cargo rules may move it into the backpack
- with `Pickup Weapons` disabled and no weapon request, no new primary/support weapon package is acquired
- with a working primary and weapon pickup authorized by setting or request, an accepted second-primary support weapon uses `LootGeneric` and does not take the current primary out of hand
- a ready second-primary package may take every compatible loaded source magazine that fits operational fast access while preserving reload reserve; the runtime `50/50 + 50/50 + 20/20 + 20/20` package registered successfully as support
- equipped detachable-magazine secondary maintenance runs only after primary maintenance, preserves both weapon slots and current hands, and limits a looted secondary to its registered package magazines
- commanded fast-access magazine pickup registers primary-first, and later body/container searches may add cartridge-compatible secondary magazines only while preserving the shared largest-magazine reload opening
- equipped internal-magazine and chamber-fed secondaries load useful searched
  rounds before carrying the remainder, without displacing or deselecting the
  working primary
- a tracked under-threshold secondary weapon promotes into empty primary after later compatible fast-access ammunition makes it ready
- newly found weapons recruit compatible backpack cargo only when the executable combined fast-access plan reaches readiness
- a later source spare can recruit the backpack spare for a tracked secondary, then promote that weapon from settled live state
- a found vest can fill an empty compatible tactical vest slot
- occupied vest replacement is refused in every loadout mode
- looted weapon does not trigger patrol reload maintenance with spawned magazines
- after a retained weapon reloads, its registered ejected magazine stays in the kit when in vest/pocket grids; if the weapon or magazine becomes cargo instead, ordinary return filtering applies
- loose weapon pickup into `FirstPrimaryWeapon` registers as the combat primary, and a pending weapon-taken callback cannot fault after that follower dies
- a looted launcher in `FirstPrimaryWeapon` remains the follower's real primary and enters the grenadier objective for eligible combat targets; only a launcher used from `SecondPrimaryWeapon` returns to another main weapon after the attempt
- rejected acquisition leaves current follower gear untouched
- accepted acquisition updates tracking and does not duplicate or orphan gear
- rig magazine space remains stable
