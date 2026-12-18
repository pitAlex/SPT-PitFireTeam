# Weapon Pickup: Primary Slot Available

Date: 2026-07-30

Baseline commit: `f16caed` (`Implement limited follower gear swapping`)

## Purpose

This document tracks implementation and runtime verification of the weapon-pickup contract for one narrow scenario:

- the follower's `FirstPrimaryWeapon` slot is empty when pickup evaluation begins
- the candidate is a detachable-magazine weapon or one of the explicitly implemented loose-feed weapon types
- `SecondPrimaryWeapon` may be empty or occupied
- the candidate may come from a searched body, searched container, or commanded loose-item pickup

The destination is decided from the candidate's inserted magazine, compatible magazines in the follower's actual fast-access inventory, compatible magazines acquired with the candidate, and available support/cargo space.

This document preserves the runtime contract and qualification matrix. Completed per-session implementation history is in Git. `docs/Looting.md` remains the broader authority for command assignment, search simulation, generic filtering, voice feedback, and return bookkeeping.

## Scope Boundaries

Included:

- caliber-based actual-round readiness
- inserted-magazine contribution
- compatible fast-access magazine contribution
- body/container magazine-first transfer flow
- promotion of a tracked backpack cargo weapon when a newly found compatible spare completes readiness
- loading a magazine when the candidate has no inserted magazine
- primary, support, backpack, or leave-at-source placement
- later promotion from support to primary
- loose weapon and magazine pickup integration
- internal-magazine readiness, loading, loose-ammunition carry planning, and later promotion
- internal-magazine revolver-cylinder reserve compatibility without requiring a separate chamber slot
- non-launcher `OnlyBarrel` single- and multi-chamber readiness, one-round staging, loose-ammunition carry planning, and later promotion
- non-holster revolver classification by weapon class, including shotgun, launcher, and custom rifle/sniper revolver mechanisms
- first-primary reload from magazines successfully acquired with the looted weapon package
- existing `Restricted` return and `Immersive`/`Realistic` persistence rules

Excluded:

- replacing or comparing against an occupied primary weapon
- choosing between multiple competing candidate weapons
- using a cargo magazine to choose a newly found compatible weapon over an existing cargo weapon; this requires weapon comparison
- choosing between multiple simultaneously ready backpack cargo weapons without a comparison policy
- demoting a primary after ammunition is fired
- detachable-magazine top-off and partial-magazine repacking
- holster-revolver gear policy and launcher-specific hands/combat-reload policy
- general changes to vanilla fast-access or reload behavior outside the accepted looted-primary package

## Terms

`Candidate weapon` is the weapon currently being evaluated.

`Fast access` is the game-owned set of equipment locations searched by vanilla detachable-magazine reload logic. In the current SPT client this is `Pockets` plus `TacticalVest`. Backpack magazines are cargo and never contribute to readiness.

`Compatible magazine` is a magazine accepted by the candidate's current magazine slot whose every loaded cartridge is also accepted by the weapon. Mechanical fit alone is insufficient because shared magazine families can hold ammunition for different weapon calibers. A mixed magazine is operational only when every remaining cartridge is compatible.

`Readiness target` is the minimum actual usable round total for the weapon caliber, resolved by `FollowerWeaponAmmoReadinessPolicy`. Neither compatible templates nor magazine capacity can change it.

`Primary-ready` means the candidate meets its caliber target with immediately usable ammunition. No partial magazine receives fictional rounds or whole-magazine credit.

`Support weapon` is an unready candidate stored in `SecondPrimaryWeapon`. It is an inert holding slot in this scenario, not a custom vanilla main-weapon override. The support slot is never displaced by this feature.

`Cargo` is a weapon or magazine held only for transport. Cargo does not contribute to readiness.

A `recruited backpack spare` is a compatible loose cargo magazine that an active weapon plan can physically move into vest or pockets. It contributes only after that transfer succeeds; while it remains in the backpack it contributes nothing.

## Current Readiness Rules (2026-10-19)

Let `T` be the caliber target:

| Caliber group | Actual usable rounds |
|---|---:|
| Pistol/SMG, intermediate rifle (including .300 BLK) | 60 |
| 9×39, .366 TKM | 40 |
| 7.62×51, 7.62×54R, 6.8×51 | 30 |
| .338 Lapua | 20 |
| 12/20 gauge, 23×75 | 12 |
| Unknown/custom ordinary calibers | 60 |

Loaded contribution:

- no inserted magazine contributes `0`
- every inserted magazine contributes only its actual compatible rounds
- live compatible chamber rounds count once, separately from the magazine
- half-full, nearly full five-round and drum magazines receive no special credit

Fast-access spare contribution:

- every mechanically compatible, non-empty spare whose loaded cartridges all match the weapon contributes its actual rounds
- partial magazines combine by round count
- wrong-caliber, mixed-incompatible, empty, backpack, and failed-transfer magazines contribute `0`
- an incompatible cartridge in the inserted magazine makes the weapon unready until an explicit later operation replaces or unloads that magazine

Decision:

- primary-ready when total contribution is at least `T`
- without an inserted magazine, at least one compatible non-empty fast-access magazine must also be loadable
- a planned transfer never counts until the transaction succeeds
- readiness is recalculated from current inventory state; no historical "magazines still needed" counter is kept

Internal/chamber-fed ordinary weapons use the same caliber target, counting settled loaded rounds and eligible compatible loose reserves. Capacity remains relevant to physical loading, not the minimum. Detachable-feed loose ammo counts only after actual loading; backpack magazines count only after successful fast-access placement. Specialized launcher feeds retain their existing policy (including the M32 two-load cylinder rule); grenade/flare calibers do not enter ordinary detachable readiness.

## Existing Reload-Space Invariant

The looting planner preserves a magazine-shaped landing space for the candidate's inserted magazine before accepting spare magazines into the tactical vest or pockets. This prevents a nominally accessible spare from producing a reload that cannot return the removed magazine to fast access.

Keep this safety invariant while implementing the new readiness calculation unless runtime evidence shows vanilla can complete the reload through another safe destination. Its grid-fit verification is separate from the round-count formula.

## Baseline Behavior

The `f16caed` implementation already provides:

- body/container candidate discovery
- magazine compatibility through the candidate's magazine slot
- magazine-first sequential inventory transactions
- tactical-vest shape simulation with reload landing-space reserve
- full inserted `60+` magazine exception
- empty secondary, backpack, then leave-at-source fallback
- looted-weapon registration and primary weapon-manager rebind
- item presentation refresh
- loadout-mode-specific return/persistence bookkeeping

Known baseline differences from this contract:

- one planned operational vest magazine currently makes the weapon primary regardless of round count
- existing compatible magazines already held by the follower are not counted
- only tactical-vest placement is planned even though vanilla fast access also includes pockets
- the destination is chosen before all planned transfers finish
- a candidate without an inserted magazine is not loaded during pickup handling
- support weapons are not promoted after later compatible-magazine acquisition
- commanded loose weapon pickup still delegates destination selection to EFT's generic pickup placement

## Implementation Phases

| Phase | Scope | Status |
|---|---|---|
| P1 | Central readiness model, caliber target resolver, actual fast-access scanner, shadow diagnostics, deterministic formula tests | Complete; caliber revision needs raid qualification |
| P2 | Body/container pickup with an inserted magazine; final destination from post-transfer live state | Implemented; runtime testing pending |
| P3 | No-inserted-magazine transaction and mandatory magazine load before primary equip | Implemented for body/container sources; staged insertion and overflow salvage paths passed separately at runtime |
| P4 | Commanded loose weapon/magazine pickup integration without changing non-weapon pickup or voice behavior | Implemented; runtime retest pending |
| P5 | Support-to-primary reevaluation and safe promotion | Implemented; happy-path runtime passed |
| P6 | Failure hardening, ownership/return verification, final player documentation | Not started |
| P7 | Internal-magazine readiness, real tube loading, loose-ammo carry planning, and later promotion | Implemented; ready-primary and partial-fit runtime paths passed |
| P10 | Grenade-launcher secondary-slot preference and forced conventional-primary normalization | Implemented; runtime testing pending |
| P11 | Primary-candidate detachable-magazine top-off from compatible loose source ammunition | Implemented; tracked-secondary top-off and promotion runtime path passed |
| P12 | Equipped-primary tactical loose-ammo weighting and fast-access magazine top-off | Implemented; runtime testing pending; cartridge replacement deferred |

## Phase P1 Contract

P1 must not change live weapon destination decisions.

P1 deliverables:

- one side-effect-free round-contribution calculator
- one caliber-target resolver shared by live and projected evaluation
- one EFT adapter that snapshots compatible magazines from actual `Inventory.FastAccessSlots`
- actual round counts from the inserted magazine, chambers and compatible actual or planned fast-access magazines
- a diagnostic snapshot containing caliber, threshold, inserted state, chamber rounds, spare rounds, total contribution, readiness, and reason
- a projected diagnostic that may include planned fast-access transfers but is clearly labeled as projection rather than actual state
- deterministic Debug-build tests covering the required arithmetic scenarios

P1 acceptance:

- all deterministic formula scenarios pass during Debug plugin initialization
- client builds with no new warnings or errors
- current body/container destination logic remains unchanged
- runtime logs expose both actual readiness and planned projection for a candidate

## Phase P2 Contract

P2 changes primary/support destination decisions only for body/container candidates that already have an inserted detachable magazine. Candidates without an inserted magazine use the separate P3 transaction below.

P2 sequence:

1. plan compatible non-empty source magazines against the follower's tactical vest and pockets
2. preserve one shared fast-access landing space for the candidate's inserted magazine when readiness depends on a spare
3. execute each planned fast-access move as its own live inventory transaction
4. continue the chain when a planned magazine move fails, without counting that failed transfer
5. after all planned fast-access moves settle, recalculate readiness from the follower's actual inventory
6. place the weapon in primary when ready, otherwise use empty secondary; when secondary is occupied, return the weapon to ordinary filtered cargo evaluation

Empty-primary, occupied-secondary branch:

- when projected readiness is insufficient and secondary is occupied, do not move the candidate's magazines into fast access
- when `Pickup Weapons` is enabled and the whole weapon tree passes minimum/maximum price, treat the under-ready candidate and all compatible loaded source magazines as a potential-weapon cargo package
- cargo permission comes from the matching pickup setting or request and ordinary price filters; empty-slot acquisition does not bypass cargo price checks
- preflight the package and move magazines first so later loot can complete the weapon
- if the complete package cannot fit, leave its magazines at the source and try the weapon alone as cargo
- when `Pickup Weapons` is disabled or the weapon fails price, leave the weapon and its package magazines at the source

Working-primary support-add branch:

- when first primary already contains a working weapon and second primary is empty, an accepted long gun with an inserted magazine and usable ammunition may be added directly as the real support weapon
- compatible loaded source magazines join only when they fit in tactical vest or pockets while preserving reload landing space for the inserted magazine
- source magazines that do not fit fast access remain at the source; they are not converted into automatic backpack cargo
- after the weapon reaches second primary, refresh vanilla weapon slots and create `WeaponManager.Info[SecondPrimaryWeapon]` without switching hands away from the working primary
- once first and second primary are occupied, later long guns use ordinary filtered cargo only; their magazines no longer inherit the future-primary package bypass
- an occupied holster applies the same ordinary-cargo rule to later pistols and pistol magazines

Cargo promotion branch:

- a tracked cargo weapon remains inert while only the weapon and its original spare are in the backpack
- discovering a new compatible loose magazine during a body/container search triggers a projected readiness and grid-fit check for that cargo weapon
- the new source magazine moves first, followed by compatible loose cargo magazines
- all required spares must fit in vest/pockets while preserving landing space for the cargo weapon's inserted magazine
- after the transfers settle, actual live readiness is checked again before the cargo weapon moves from backpack to primary
- sources containing another candidate weapon remain outside this promotion scenario; comparing weapons to replace occupied equipment is outside core's acquisition policy

New-weapon backpack-spare branch:

- scan only loose compatible non-empty magazines in the follower backpack; never detach a magazine from another weapon tree
- evaluate source magazines first, then backpack magazines, against shared vest/pocket space and the inserted-magazine landing reserve
- use the combined plan only when its projected fast-access result makes the newly found weapon primary-ready
- when the combined result remains under threshold, retain backpack magazines as cargo and classify the weapon from source-only live state
- when the combined result is ready, move source magazines first, then recruited backpack magazines, and classify the weapon only after the live transactions settle

Secondary-source promotion branch:

- an under-threshold tracked weapon may remain inert in `SecondPrimaryWeapon` while its compatible spare remains backpack cargo
- a newly found compatible source spare triggers a combined source-plus-backpack projection for that support weapon
- the new source spare must start the chain successfully before any backpack cargo is reorganized
- after source and fitting backpack magazines move into fast access, actual live readiness is checked before moving second primary to first primary
- if the immediate slot move is temporarily blocked by hands/reload state, retain that exact validated weapon and retry its slot transaction after loot completion, the two-second Attention-style reset, and bounded hands-state checks; the combat-gated idle watcher remains only a fallback

P2 boundaries:

- existing compatible magazines already in pockets or tactical vest count
- backpack magazines never count
- projected transfers are diagnostic only and never choose the destination
- source magazines that cannot become fast access remain available to ordinary filtered looting except when reserved by the cargo-bundle branch
- no occupied equipment slot is displaced
- body and container commands use the same planner and post-transfer decision
- when a tracked secondary can become ready from newly found compatible magazines, promote it before evaluating any new weapon package from the same source
- after that promotion fills primary, other source weapons fall through to ordinary filtered cargo handling

## Phase P3 Contract

P3 handles a detachable-magazine weapon whose magazine slot is empty when it is found in a body or searchable container.

P3 sequence:

1. scan compatible non-empty loose source magazines without detaching magazines from another weapon
2. prefer the source magazine with the most loaded rounds as the insertion candidate
3. execute a real `InteractionsHandlerClass.Move(...)` into `weapon.GetMagazineSlot().CreateItemAddress()` as a staging transaction
4. leave the weapon unattempted so the next ordinary planning pass sees its live inserted magazine
5. let the existing inserted-magazine planner reserve reload landing space and plan remaining compatible source magazines into fast access
6. evaluate readiness and destination from the same live/projected rules used by every already-loaded weapon
7. move accepted spares one at a time and classify the weapon from settled live inventory
8. move the weapon last, then use the existing primary/support bind path when its destination is usable equipment
9. after normal weapon planning, preflight and salvage ammunition from compatible source magazines that remain behind because no reload-safe fast-access slot was available

P3 boundaries:

- the insertion magazine must come from the same body/container source; manually supplied follower cargo is not borrowed for this first load
- insertion itself is not readiness-gated; the normal loaded-weapon policy decides whether the resulting weapon is primary-ready, held as secondary, or considered for cargo
- under-ready ordinary cargo remains governed by `Pickup Weapons`, whole-tree price, and backpack package fit
- build-time load-operation rejection returns to ordinary cargo planning
- a runtime load failure does not move the remaining magazines or weapon
- overflow-ammo salvage fully preflights destination capacity per magazine before it starts, runs only while the weapon remains in `FirstPrimaryWeapon`, and does not make the loaded source magazine itself into cargo; EFT still commits each generated loose stack as its own inventory transaction, so an interruption or runtime transaction failure stops the remaining salvage rather than pretending the completed transactions can be rolled back atomically
- holster-revolver gear policy, launcher-specific feed, detachable-magazine top-off, and magazine-repacking policies remain deferred
- commanded loose-world weapon pickup does not recruit a separate world magazine; that command still handles only the item explicitly targeted by the player

## Phase P4 Contract

P4 gives commanded loose long guns an explicit destination instead of allowing EFT's generic pickup order to choose the first available weapon slot.

Destination order:

1. if actual readiness passes, reload landing space is safe, and first primary is empty, move to `FirstPrimaryWeapon`
2. otherwise move to empty `SecondPrimaryWeapon` as the visible under-ready holding state
3. otherwise move to backpack cargo
4. if support and backpack are unavailable while first primary is empty, permit `FirstPrimaryWeapon` only when the inserted magazine is not dangerously low
5. otherwise leave the weapon at the source and report negative

The last-resort placement floor is half, rounded up, of the inserted magazine capacity capped at 30. This explicit command-only exception is separate from caliber-based readiness:

- `15/30`, `15/60`, and full `5/5` pass the last-resort floor
- `14/30`, `14/60`, and no inserted magazine fail it

This placement policy is part of the direct player command and does not depend on `Pickup Weapons` or body/container price filters. A long gun physically placed in `FirstPrimaryWeapon` is always registered as the bot's primary so the right-shoulder visual state remains truthful. After pickup ownership clears, selection waits two seconds for inventory and interaction state to settle, applies the same soft recovery reset used by `Attention`, and then enters the vanilla binding/selection path.

## Phase P5 Contract

P5 handles the exact continuation of an under-threshold pickup when both long-gun slots were initially empty:

1. the body/container planner moves compatible spares into fast access while preserving reload landing space
2. if the resulting live ammunition total is still below `T`, the weapon goes into `SecondPrimaryWeapon`
3. the secondary weapon remains a physical holding item; pitFireTeam does not try to make vanilla treat a secondary-only long gun as the bot's main weapon
4. a later inventory change, including a player manually giving the follower another magazine, causes a periodic actual-inventory reevaluation
5. once compatible fast-access ammunition reaches `T`, the primary slot is still empty, and reload landing space remains valid, the tracked weapon moves from second primary to first primary
6. after that transaction succeeds, the shared looted-primary binder refreshes vanilla selector state, rebuilds `WeaponManager.Info[FirstPrimaryWeapon]`, and requests the normal main-weapon switch
7. when a tracked looted weapon already occupies second primary, the binder also creates its missing `WeaponManager.Info[SecondPrimaryWeapon]` after first primary exists, allowing vanilla to treat it as the actual support weapon

Promotion is blocked while the follower is dead, inactive, in combat, teleporting, reloading, changing hands, or executing another loot/pickup command. It never displaces an occupied primary and never counts backpack magazines.

## Historical Formula Scenario Matrix (superseded 2026-10-19)

The matrix below records the retired capacity-credit formula, not current acceptance. Current production formula and adapter checks are in `tests/WeaponReadiness`; all caliber groups are tested immediately below, at and above their targets across 5/20/30/60/100-round capacities. New caliber behavior requires in-raid retesting. Earlier runtime passes below do not qualify the new formula.

| ID | Inserted magazine | Compatible fast-access spares | Expected | Formula | Runtime |
|---|---:|---:|---|---|---|
| WP-01 | 60/60 | none | Primary-ready | Debug passed | P1 shadow and existing path passed; retest P2 |
| WP-02 | 45/45 | none | Not ready | Debug passed | Pending P2 |
| WP-03 | 30/30 | 30 | Primary-ready | Debug passed | Pending P2 |
| WP-04 | 20/30 | 30 | Primary-ready | Debug passed | Pending P2 |
| WP-05 | 15/30 | 30 | Primary-ready | Debug passed | Pending P2 |
| WP-06 | 14/30 | 30 | Not ready | Debug passed | Pending P2 |
| WP-07 | 14/30 | 30 + 16 | Primary-ready | Debug passed | Pending P2 |
| WP-08 | none | 30 + 30 | Primary-ready; load required | Debug passed | Pending P3 |
| WP-09 | none | 20 + 20 + 20 | Primary-ready; load required | Debug passed | Pending P3 |
| WP-10 | 30/30 | backpack 30 only | Not ready | Debug passed | Pending P2 |
| WP-11 | support candidate below threshold, then gains sufficient fast-access rounds | Primary-ready after acquisition | Promote to primary | Debug passed | Runtime passed |
| WP-12 | 12/24 | 24 | Primary-ready with `R=24` | Debug passed | Pending P2 |
| WP-13 | 11/24 | 24 | Not ready with `R=24` | Debug passed | Pending P2 |
| WP-14 | 30/60 | none | Not ready | Debug passed | Pending P2 |
| WP-15 | 31/60 | 29 | Primary-ready | Debug passed | Pending P2 |
| WP-16 | 2/5 | 5 + 5 | Primary-ready with two full spare equivalents | Debug pending | Runtime pending |
| WP-17 | 3/5 | 5 + 5 | Primary-ready with two full spare equivalents | Debug pending | Runtime pending |
| WP-18 | 4/5 | 5 | Primary-ready with inserted plus spare equivalents | Debug pending | Runtime pending |
| WP-19 | 5/5 | 5 | Primary-ready with inserted plus spare equivalents | Debug pending | Runtime pending |
| WP-20 | 5/5 | 4 | Not ready; partial spare does not form an equivalent | Debug pending | Runtime pending |
| WP-21 | 3/5 | 5 | Not ready; only one full equivalent | Debug pending | Runtime pending |

## Integration Scenario Matrix

| ID | Scenario | Expected | Phase | Status |
|---|---|---|---|---|
| WI-01 | More source magazines exist than fast access can hold | Successful fast-access transfers alone determine readiness; search continues | P2 | Implemented; runtime pending |
| WI-02 | One planned magazine transfer fails | Failed magazine contributes nothing; destination uses resulting live state | P2 | Implemented; runtime pending |
| WI-03 | Primary-ready while secondary is occupied | Candidate still goes to primary | P2 | Implemented; runtime pending |
| WI-04 | Not ready and secondary is empty | Candidate goes to support; primary remains empty | P2 | Runtime passed |
| WI-05 | Not ready, secondary occupied, `Pickup Weapons` enabled, whole weapon tree passes price, and package fits | Weapon plus compatible loaded source magazines become filtered backpack cargo | P2 | Implemented; runtime pending |
| WI-06 | Potential package does not fit | Leave package magazines at source, try weapon-only cargo, and leave weapon too when it cannot fit | P2 | Implemented; runtime pending |
| WI-07 | Compatible magazine exists only in backpack | It contributes nothing while in backpack; a successful move into fast access can then make it eligible | P2/P5 | P2 implemented; runtime pending |
| WI-08 | Candidate has no inserted magazine and loading succeeds | Load one, recalculate, then place | P3 | Passed |
| WI-09 | Candidate has no inserted magazine and loading fails | Prefer the weapon-and-compatible-magazine backpack package; if it does not fit, leave the magazines and try the weapon alone; leave the weapon too when it cannot fit | P3 | Cargo safety implemented; runtime pending |
| WI-10 | Compatible magazines arrive one at a time | Same final inventory state produces the same final decision | P4/P5 | Secondary manual-transfer path passed; cargo manual/loose-pickup fix implemented, runtime pending |
| WI-11 | Primary becomes occupied before support promotion | Keep candidate in support | P5 | Implemented; runtime pending |
| WI-12 | Follower dies or enters combat during promotion | Do not start the move; dead/inactive completion does not rebind | P5/P6 | Implemented; runtime pending |
| WI-13 | `Restricted` follower extracts after equip with Field Upkeep off | Tracked weapon and acquired magazines go through the courier, with protected parts excluded | P6 | Implemented, live extraction pending |
| WI-14 | `Immersive` or `Realistic` follower extracts after equip | Accepted equipment remains part of the saved kit | P6 | Not started |
| WI-15 | A newly found weapon and spare are compatible with a loose spare carried beside an existing cargo weapon | No occupied-weapon replacement or upgrade comparison is planned | Weapon comparison | Outside core scope |
| WI-16 | A tracked cargo weapon and spare are in backpack, then a new compatible source spare is found | Move the new spare and loose cargo spare into fast access with reload reserve, then promote the cargo weapon from live state | P2 | Implemented; runtime pending |
| WI-17 | One compatible magazine was manually placed through `View Backpack`, then another was acquired through a command | Only the command-acquired magazine may contribute to readiness; the manually placed magazine remains strict cargo | P2 | Implemented; runtime pending |
| WI-18 | A strict-cargo weapon or magazine is removed through `View Backpack`, then acquired through `Loot This` | Removal clears strict provenance for the complete removed tree; commanded reacquisition may participate in gear readiness | P2 | Implemented; runtime pending |
| WI-19 | Commanded loose long gun is primary-ready and first primary is empty | Move directly to first primary, then release pickup state and bind/select it | P4 | Implemented; runtime pending |
| WI-20 | Commanded loose long gun is under-ready and second primary is empty | Move to second primary; do not register it as current primary | P4 | Implemented; runtime pending |
| WI-21 | Commanded loose long gun cannot use primary and second primary is occupied | Move to backpack cargo when it fits | P4 | Implemented; runtime pending |
| WI-22 | Commanded loose long gun has no support/backpack destination but has a safe inserted-magazine floor | Use first primary as a last resort and register/select it | P4 | Implemented; runtime pending |
| WI-23 | Commanded loose long gun has no support/backpack destination and its inserted magazine is dangerously low or absent | Leave at source and report negative | P4 | Implemented; runtime pending |
| WI-24 | Working primary, `Pickup Weapons` enabled, empty second primary, found usable long gun plus compatible source magazines | Move only fitting reload-safe magazines to fast access, equip/register the weapon as second-primary support, announce `LootGeneric`, and keep the working primary in hand | Support add | Runtime passed |
| WI-25 | First and second primary occupied, found long gun passes ordinary gear/price filters but its magazines do not | Move only the weapon as ordinary cargo; do not grant its magazines the future-primary package bypass | Cargo boundary | Implemented; runtime pending |
| WI-26 | Holster occupied, found pistol passes ordinary gear/price filters but its magazines do not | Move only the pistol as ordinary cargo; magazines retain normal filters | Cargo boundary | Implemented; runtime pending |
| WI-27 | No-inserted-magazine weapon has three compatible source magazines but reload-safe fast access accepts only the insertion magazine and one spare | Equip the ready weapon, leave the third magazine shell at the source, and move its consolidated ammo stacks in secure/pockets/backpack/vest order without consuming reload reserve | P3 ammo salvage | Passed through combined staging and overflow-salvage runtime coverage |
| WI-28 | Follower spawned with a holstered pistol using a two-cell magazine and also has an equipped long gun | Vest-fallback ammo must preserve independent landing footprints for the largest compatible long-gun and pistol magazines; a raid-acquired pistol must not add the second reserve | P3 ammo salvage | Implemented; runtime pending |
| WI-29 | Empty-primary follower finds an internal-magazine weapon with enough compatible loose ammunition for two tube loads | Load the attached magazine first through a real EFT transaction, move fitting loose reserves in secure/pockets/backpack/reload-safe-vest order, then equip and register primary from settled counts | P7 | Runtime passed for loaded M870 plus fitting reserve |
| WI-30 | Internal-magazine weapon plus loose ammunition remains below two-load readiness | Keep the loaded weapon in empty second primary; do not register it as the main weapon | P7 | Implemented; runtime pending |
| WI-31 | Internal-magazine weapon is ready but only some source stacks fit the protected loose-ammo destinations | Count only the rounds loaded into the weapon and loose stacks accepted by the executable carry plan | P7 | Runtime passed |
| WI-32 | Tracked internal-magazine secondary later finds enough compatible loose ammunition | Load the attached magazine first when space remains, carry fitting source rounds, then promote from the final live state | P7 | Implemented; runtime pending |
| WI-33 | Loose ammunition is inside another weapon or magazine, or was manually placed as strict cargo | It does not contribute to internal-feed readiness | P7 | Implemented; runtime pending |
| WI-34 | Accepted detachable-magazine weapon has compatible loose ammunition beside its magazines | Carry fitting loose ammunition in secure/pockets/backpack/reload-safe-vest order, but do not count it toward detachable readiness | P7 loose-ammo support | Implemented; runtime pending |
| WI-35 | Non-Realistic follower already carries the compatible bullet target across mixed loose-ammo stacks | Ignore ordinary source ammunition; count bullets, not stack objects | P7 loose-ammo support | Implemented; runtime pending |
| WI-36 | Saturated non-Realistic follower finds a better same-caliber round | Take the better source stack when it fits; compare penetration, then damage, then armor damage | P7 loose-ammo support | Implemented; runtime pending |
| WI-37 | Realistic follower already carries the normal compatible bullet target | Ignore saturation and take every compatible source stack that fits | P7 loose-ammo support | Implemented; runtime pending |
| WI-38 | Working primary, `Pickup Weapons` disabled, empty second primary, and no one-shot weapon request | Reject the optional support add before moving its weapon, magazines, or loose ammunition; ordinary filtered looting also leaves that gear at the source | Support gate | Historical runtime pass; current request gate fixture covered |
| WI-39 | Empty `OnlyBarrel` double-barrel shotgun and compatible loose shells | Load both chambers through real transactions, keep seven total rounds under-ready, require eight or more for primary readiness, and carry accepted compatible source stacks whole | P8 | Runtime passed |
| WI-40 | Empty non-launcher single-chamber `OnlyBarrel` weapon and compatible loose ammunition | Load `Chambers[0]` through the shared real transaction, require the caliber target, carry accepted source stacks whole, then classify from settled state | P8 | Previous threshold runtime passed; caliber revision pending |
| WI-41 | A `RevolverItemClass` weapon is classified for equipment use | Keep `WeapClass=pistol` revolvers on the holster path; route shotgun, launcher, and custom rifle/sniper revolvers through the shoulder-weapon readiness pipeline | P9 | Implemented; MTs-255 runtime pending |
| WI-42 | A mechanically compatible magazine contains ammunition for another caliber, or a mixed incompatible load | Reject it from support-magazine transfer and readiness; reject an incompatible inserted load as weapon-unready even when good spares exist | Magazine ammunition validation | Implemented; runtime pending |
| WI-43 | A loaded internal-magazine revolver has enough compatible loose reserves but exposes no accepting chamber slot | Treat cylinder compatibility as authoritative, count only reserves proven to fit protected carry space, and classify primary at two cylinder capacities | P9 cylinder readiness | Runtime passed with M32 `6/6` plus six loose grenades |
| WI-44 | A usable launcher is equipped in `FirstPrimaryWeapon` and combat starts | Keep it as the real primary, use the grenadier objective only for explosive safety/positioning, then fire through the ordinary weapon action so repeated shots and reload remain normal combat behavior | P9 launcher combat handoff | Runtime passed under old suppress action; normal-fire runtime retest pending |
| WI-45 | A looted first-primary cylinder launcher becomes empty while compatible grenades remain carried | Store grenades in vest, pockets, backpack, then secure fallback; tolerate the automatic pistol switch, reselect the launcher within a bounded window, and allow this launcher alone through patrol reload maintenance | P9 launcher reload | Implemented; runtime pending |
| WI-46 | A shallow launcher arc reaches an enemy root point on sloping terrain | Treat terrain contact within the grenade's effective and friendly-safe impact tolerance as a valid detonation; reject hard geometry farther up the arc and record its collider geometry | P9 launcher arc lane | Implemented; runtime pending |
| WI-47 | A first-primary launcher cannot produce a safe ordinary shot during its grenadier opportunity | If a loaded non-launcher holster weapon exists, queue and settle a pistol switch before ordinary combat resumes; do not trigger after successful launcher fire or during launcher reload | P9 rejected-launcher fallback | Implemented; runtime pending |
| WI-48 | Missing-primary candidate has partial acquired magazines and compatible loose source ammunition | Top off the fullest operational acquired magazines through settled transactions, then run ordinary readiness from their live counts | P11 magazine top-off | Implemented; runtime pending |
| WI-49 | Missing-primary candidate has no inserted magazine, an empty compatible source magazine, and compatible loose source ammunition | Fill the source magazine when its shape is operational, then let the existing staged insertion path load it into the weapon | P11 magazine top-off | Implemented; runtime pending |
| WI-50 | Candidate has a partial inserted external magazine and the source has compatible loose ammunition plus free grid space | Detach the magazine into the same source, top it off, restore it, then evaluate readiness | P11 inserted-magazine top-off | Implemented; runtime pending |
| WI-51 | Loose ammunition fits the magazine mechanically but is incompatible with the candidate weapon, or top-off transaction fails | Do not load or count those rounds; decide from settled compatible magazine state only | P11 compatibility/failure boundary | Implemented; runtime pending |
| WI-52 | Candidate source has 35-penetration loose ammunition while the follower already carries a two-magazine reserve averaging 45 penetration | Reject the weaker source ammunition; quantity need is zero and power weight is negative | P12 tactical ammo weighting | Implemented; runtime pending |
| WI-53 | Follower has less than one magazine of 45-penetration compatible ammunition and finds 35-penetration rounds | Accept the weaker source because critical need overrides the downgrade | P12 tactical ammo weighting | Implemented; runtime pending |
| WI-54 | Equipped primary is under-ready and has an empty or partial compatible fast-access magazine while `Pickup Weapons` is disabled | Fill only free magazine capacity from carried loose ammunition first; Immersive/Realistic may then use searched-source ammunition | P12 primary top-off | Implemented; runtime pending |
| WI-55 | Equipped primary is sufficiently stocked and finds stronger loose ammunition | Do not unload or replace existing cartridges in this phase; revisit only after top-off scenarios are stable | P12 opportunity swap | Deferred |
| WI-56 | A looted weapon is promoted to first primary with an empty inserted magazine and loaded package magazines in fast access | Permit patrol reload only when EFT selects a magazine recorded from that weapon's accepted package; never consume a compatible spawned magazine | P6 reload hardening | Implemented; runtime pending |
| WI-57 | An acquired weapon package contains a partial inserted magazine and several compatible partial source magazines | Prove operational placement, fill the inserted magazine first, then consolidate fullest accepted spares from least-full donors through settled EFT magazine-load transactions before readiness | P13 donor-magazine consolidation | Passed with `20/30 + 20/30 + 20/30` becoming one inserted `30/30`, one operational `30/30`, and one empty donor left at source |
| WI-58 | Repacking makes a tracked second-primary package ready while the loot transaction still owns the follower's hands | Preserve the validated promotion, finish all remaining loot, then move second primary to first primary through the delayed command-owned binder without waiting for combat memory to clear | P13 promotion completion | Implemented; runtime pending |
| WI-59 | Both shoulder slots are empty; compatible magazines and loose ammunition were manually placed in the follower backpack before a compatible loose detachable-magazine weapon is commanded | Adopt only the compatible backpack support package for this pickup, settle top-off/insertion and reload-safe fast-access moves, then choose first or second primary from live readiness; unrelated backpack cargo remains strict | P14 direct-pickup backpack support | Passed; two `20/30` backpack magazines plus `40` loose rounds supported a `20/30` inserted weapon, settled to `90/60`, equipped first primary, and selected successfully |

## Backpack Spare Scenario Matrix

| ID | Starting state | New source | Expected | Status |
|---|---|---|---|---|
| BS-01 | Compatible spare in backpack; primary and secondary empty | Weapon with a full inserted magazine | Move the backpack spare to fast access; equip primary when combined readiness passes | Implemented; runtime pending |
| BS-02 | Compatible spare in backpack; primary and secondary empty | Weapon with a low inserted magazine and no other spare | If combined readiness remains below threshold, keep the spare in backpack and place the weapon in secondary | Implemented; runtime pending |
| BS-03 | Compatible spare in backpack; primary and secondary empty | Weapon with a low inserted magazine plus a compatible source spare | Move source spare first, then backpack spare; equip primary when combined readiness passes | Implemented; runtime pending |
| BS-04 | BS-02 has already placed the tracked weapon in secondary | A later compatible source spare | Move source spare first, then backpack spare; promote secondary to primary after live readiness passes | Implemented; runtime pending |

## Runtime Test Coverage

This ledger records observed in-raid results. `Implemented` elsewhere in this document does not mean runtime-tested unless the scenario is listed as passed here.

| ID | Runtime setup | Observed result | Status |
|---|---|---|---|
| RT-01 | Debug startup readiness formula suite | All 15 deterministic arithmetic scenarios passed | Passed |
| RT-02 | `R=30`, inserted `10/30`, one compatible `30/30` source spare | Projected and final total was `40/60`; spare moved to fast access and weapon went to second primary | Passed |
| RT-03 | Full `60/60` inserted magazine with no compatible spare | Inserted contribution alone reached the threshold and weapon went to primary | Passed |
| RT-04 | Enough vest space for all accepted compatible source magazines | Weapon and all planned magazines moved successfully | Passed on the earlier phase-1 planner |
| RT-05 | Only partial vest space for accepted compatible source magazines | Weapon was accepted and only magazines that fit the operational plan moved | Passed on the earlier phase-1 planner |
| RT-06 | No usable vest space; compatible magazines fell back to backpack | Vanilla bot reload did not use the backpack magazines | Confirmed limitation; policy changed |
| RT-07 | Under-threshold weapon in second primary later received another compatible fast-access spare | Readiness changed from `40/60` to `70/60`; weapon promoted into first primary | Passed |
| RT-08 | RT-07 after promotion | Follower switched to the promoted weapon and used it during combat | Passed |
| RT-09 | Corpse had two weapons; first became under-threshold secondary, second shotgun was also taken | Gear planner incorrectly built an automatic backpack cargo bundle for the shotgun | Bug reproduced; fixed, retest pending |
| RT-10 | Existing secondary had compatible magazines on a corpse that also contained another weapon package | Existing secondary was evaluated first; a newly found `30/30` spare raised readiness from `42/60` to `72/60`, promoted it to primary, and left the other corpse weapons to ordinary cargo rules | Passed |
| RT-11 | Existing secondary had no compatible source magazines; corpse contained a different ready weapon package | Existing `4/10` secondary was left unchanged; new `22/30` weapon moved three compatible `30/30` spares into fast access, reached `120/60`, and entered primary | Passed |
| RT-12 | A tracked looted secondary was physically present when a new first primary became available | Shared binder created `WeaponManager.Info[SecondPrimaryWeapon]`; runtime log reported `supportSlot=SecondPrimaryWeapon` and `canChange=True` | Passed |
| RT-13 | Existing secondary occupied; new weapon had `12/30` inserted and three compatible `30/30` source spares, but no spare could fit fast access with reload reserve | All three spares failed `fastAccessFit`; projected readiness remained `12/60`; gear planner rejected the weapon to ordinary cargo handling | Passed |
| RT-14 | Existing secondary occupied; new weapon had `5/30` inserted and one compatible `30/30` source spare with sufficient fast-access space | Spare successfully planned for the vest, but projected readiness was only `35/60`; gear planner rejected the under-threshold weapon package without moving it | Passed |
| RT-15 | Existing secondary occupied; new weapon had exactly `15/30` inserted and one compatible `30/30` source spare with reload reserve | Half-full inserted magazine contributed `30`; the spare raised readiness to exactly `60/60`; new weapon entered first primary and the prior weapon registered as usable second-primary support | Passed |
| RT-16 | Existing secondary occupied; new weapon had `11/30` inserted plus one compatible `30/30` source spare | Earlier policy moved only the weapon through ordinary cargo and left the spare behind | Superseded by potential-package policy; retest pending |
| RT-17 | Tracked cargo rifle with `7/30` inserted remained in backpack, then two compatible `30/30` magazines reached follower fast access | Idle cargo reevaluation reached `67/60` and moved the uniquely ready tracked cargo weapon to first primary; no promotion failure followed | Passed after fix |
| RT-18 | Corpse shotgun had no inserted magazine and one loose half-loaded `2/4` compatible magazine in its tactical vest | Legacy no-inserted-magazine branch moved the loose magazine to fast access and equipped the shotgun directly into first primary without a final readiness gate | P3 gap reproduced; cargo fix implemented, retest pending |
| RT-19 | Brick received manually placed weapon and magazine trees through `View Backpack`, then inspection remained closed for about 14 seconds | All 15 tree IDs remained strict cargo and no idle readiness promotion occurred | Passed |
| RT-20 | RT-19 trees were taken back out through `View Backpack` | Close bookkeeping logged `removedFromBackpack` and cleared all 15 strict IDs | Passed |
| RT-21 | Removed weapon was reacquired through the old generic `Loot This` path with one full magazine | EFT incorrectly placed it directly in first primary without readiness; selection exhausted retries with `handsBusy` | Bug reproduced; explicit P4 placement/hand-release fix implemented, runtime retest pending |
| RT-22 | Empty-weapon source-magazine staging was already verified; a later ready weapon had one fitting source spare and two additional magazines rejected by reload-safe fast-access fit | The fitting spare moved to the vest, readiness reached `65/60`, the weapon entered first primary and was selected, and both overflow magazines were emptied into the secure container without consuming reload reserve | Passed; together with the earlier staging test, closes WI-27 |
| RT-23 | Empty internal-magazine shotgun plus loose source ammunition | The load reached `8` live rounds, but pre-load source references were then reused as reserve moves; the shotgun appeared empty while the loose ammunition reached the backpack | Bug reproduced; staging now discards the pre-load ammo plan and rebuilds from live state, runtime retest pending |
| RT-24 | Empty-primary follower found a loaded M870 and two compatible 20-round shell stacks, with protected inventory room for only one stack | Planner accepted one stack, rejected the other before execution, calculated `8 + 20 = 28` against the internal-capacity threshold of `14`, moved the accepted stack to tactical vest, equipped first primary, and completed vanilla selection on retry 3 | Passed; closes the loaded form of WI-29 and the partial-fit boundary WI-31 |
| RT-25 | Container search equipped a primary-ready M870, then completed the remaining loot command before requesting the weapon switch | Selection queued with the one-second post-loot delay and completed through the centralized binder on attempt 4 | Passed; post-loot Attention-style handoff verified |
| RT-26 | Working primary and empty second primary with `Pickup Weapons` disabled; corpse contained a usable long gun package plus unrelated eligible loot | Planner repeatedly reported `secondaryAddRejected`, `destination=Source`, `decisionReason=pickupGearDisabled`; the weapon package stayed while unrelated material and money moved normally | Passed; closes WI-38 |
| RT-27 | Same occupied-primary support opportunity after enabling `Pickup Weapons`; candidate had `5/10` inserted plus one compatible `10/10` source magazine | Source magazine moved to reload-safe fast access, readiness reached `20/20`, weapon entered and registered in `SecondPrimaryWeapon`, and both moves used `LootGeneric` without selecting away from the working primary | Passed; closes WI-24 |
| RT-28 | Empty double-barrel shotgun plus 47 compatible loose shells in one searched container | Current planner classified the shotgun as `detachableMagazine`, found no magazine candidates, produced `ordinaryReferenceUnavailable`, then rejected equipment staging with `magazineSlotUnavailable`; loose shells never entered weapon readiness | Expected unsupported baseline; opens WI-39 |
| RT-29 | Same double-barrel test after placing live rounds in its chambers | Planner still classified it as `detachableMagazine`, reported no inserted magazine, and rejected it at `magazineSlotUnavailable`; chamber contents were never read | Baseline reproduced; confirms WI-39 is feed classification rather than reserve quantity |
| RT-30 | Empty-primary follower searched a body containing an empty MP-43-1C double barrel and `47` compatible shells in three source stacks | Planner classified `feed=chamberFed`, staged two one-shell transactions from settled `loadedBefore=0` and `1`, carried all accepted remaining shell stacks, equipped `FirstPrimaryWeapon`, and completed vanilla selection on attempt 4; readiness still used the provisional `47/4` result | Feed transactions, whole-stack carry, and selection passed; threshold superseded |
| RT-31 | Empty MP-43-1C plus only three shells, followed by a later body with compatible shell stacks | First search settled two chambered plus one reserve shell and retained the under-ready weapon in `SecondPrimaryWeapon`; the later search promoted it to `FirstPrimaryWeapon` and vanilla selection succeeded on attempt 4 | Under-ready and later-promotion chain passed; provisional `4`-round threshold superseded by the eight-shell policy |
| RT-32 | Empty MP-43-1C plus exactly seven shells, followed by a later container with two whole 20-shell stacks | Initial staging settled `2` chambered plus `5` reserve against `threshold=8`, retained the weapon in `SecondPrimaryWeapon`, and announced generic loot; the later whole-stack transfer reached `47/8`, promoted to first primary, announced weapon loot, and selected on attempt 4 | Passed; closes WI-39 |
| RT-33 | Empty single-chamber `OnlyBarrel` weapon `61f7c9e189e6fb1a5e3ea78d` with 40 compatible loose rounds | Loaded one round into `Chambers[0]`, moved the remaining 39-round source stack whole, classified `40/8` as primary-ready, equipped `FirstPrimaryWeapon`, and selected it after the pickup reset | Passed |
| RT-34 | M32 equipped in first primary entered combat with six loaded camoras and six compatible grenades stored in secure container | Grenadier objective selected the M32 and fired all six rounds; reload then failed because the revolver-style search saw only fast-access ammo and the selector abandoned the empty launcher | Combat handoff passed; opened WI-45 |
| RT-35 | Loaded first-primary M32 engaged downhill targets at roughly `73m` to `101m` where only a shallow arc was required | Both autonomous and ordered grenadier windows rejected `launcherArcLaneBlocked`, default rifle fire was correctly blocked for the primary launcher, and the follower stood without firing until killed | False arc rejection reproduced; WI-46 arc fix and WI-47 loaded-pistol fallback implemented, runtime pending |
| RT-36 | Loaded `6/6` first-primary M32 engaged a visible target near `81m`; the target later closed to `9.8m` | Grenadier never activated because the early autonomous gate required straight-rifle `CanShoot`; ordinary Default/OrderedPush actions correctly refused to fire an unowned launcher. The follow-up command was recorded as `SetPushEnemy`, not `SetSuppressEnemy` | Regression reproduced; activation gate removed, normal aim worker receives the validated arc point, and close dogfight requests holster fallback; runtime pending |
| RT-37 | Empty-primary follower carried a tracked HK416 in second primary with an empty `0/30` inserted magazine; a later corpse supplied one compatible `30/30` magazine and compatible loose ammunition | The inserted magazine was detached into the corpse vest, filled from `0/30` to `30/30`, restored, and reevaluated from settled state. The source spare moved to operational vest, readiness reached `60/60`, the weapon promoted to first primary with one `LootWeapon` cue, and accepted remaining loose rounds moved to secure storage | Passed; verifies top-off -> magazine plan -> promotion -> loose-ammo carry ordering |
| RT-38 | Follower already had a working primary and empty second primary; a later corpse supplied a ready long gun with `50/50` inserted plus loaded `50/50`, `20/20`, and `20/20` compatible magazines | All three fitting magazines moved to operational vest while preserving reload reserve; projected support readiness reached `140/60`; the weapon entered `SecondPrimaryWeapon`, registered with `canChange=True`, and retained the expected `LootGeneric` cue | Passed; verifies intentional operational-secondary package acquisition |
| RT-39 | Tracked second-primary HK416 had `20/30`; a later corpse supplied `20/30`, `10/30`, one empty compatible magazine after donor consolidation, and `40` accepted loose rounds | Donor consolidation reached settled `60/60`, but the immediate promotion was discarded as `handsBusy`; the idle watcher promoted only after combat ended, and the empty magazine was rejected before top-off placement validation | Regression reproduced; delayed command-owned promotion and provisional empty-mag placement implemented, runtime retest pending |
| RT-40 | Brick had both shoulder slots empty; two compatible `20/30` magazines and `40` compatible loose rounds were manually placed through `View Backpack`, then a compatible loose weapon with a `20/30` inserted magazine was commanded | Only the compatible backpack package was adopted. Repacking/top-off settled the inserted and two operational magazines to `30/30`, readiness reached `90/60`, the weapon entered first primary, and post-loot selection succeeded on attempt 4 | Passed; verifies WI-59 direct-pickup backpack support |

Not yet runtime-covered:

- `BS-01`: full inserted magazine plus compatible backpack spare recruited into fast access
- `BS-02`: low inserted magazine plus backpack spare remains under threshold, leaving the spare in backpack and weapon in second primary
- `BS-03`: low inserted magazine plus source spare plus backpack spare becomes primary-ready
- `BS-04`: a later source spare recruits backpack cargo and promotes an existing tracked secondary
- equivalent backpack-recruitment and secondary-promotion paths from searchable containers
- occupied-secondary rejection with `Pickup Weapons` disabled, enabled-but-price-rejected, and enabled-with-valid-backpack-cargo cases
- promotion while primary becomes occupied, hands become busy, combat starts, or the follower dies during the sequence
- post-raid return/persistence after a secondary-to-primary promotion in each loadout-management mode
- mixed provenance: one manual strict-cargo magazine plus one command-acquired compatible magazine
- empty internal-magazine staging retest from `RT-23`, plus under-ready and later-promotion scenarios `WI-30` and `WI-32`
- nested/manual strict-cargo exclusion scenario `WI-33`
- loose-ammunition support and saturation scenarios `WI-34` through `WI-37`
- P8 single-chamber runtime passed: one chamber load settled, the accepted source stack moved whole, and 40 total rounds equipped/selected primary
- P9 non-holster revolver classification is implemented; MTs-255 cylinder loading/readiness remains runtime pending
- M32 inventory/readiness passed: its full `6/6` cylinder plus six compatible loose grenades evaluated as `12/12`, equipped in `FirstPrimaryWeapon`, and selected successfully
- M32 previously fired its complete six-round cylinder through launcher suppression; that route was rejected because it completed as a one-shot suppression task. The grenadier objective now returns the ordinary fire action after safety planning, and repeated-fire/runtime reload behavior requires retest.
- M32 reload hardening is implemented and awaits runtime verification: launcher grenades now fill vest, pockets, and backpack before secure fallback; the custom reload search covers those destinations; and an empty first-primary launcher gets bounded combat reselection plus the narrow patrol reload exception
- M32 shallow-arc regression `RT-35` awaits runtime verification: near-target terrain impact now uses the loaded grenade's blast radius constrained by the friendly-clear margin, while earlier hard obstructions remain rejected with detailed arc geometry in the recorder
- M32 rejected-opportunity fallback `WI-47` awaits runtime verification: a loaded holster pistol is queued through a pending selector handoff after the grenadier window fails, preventing ordinary combat from remaining blocked behind a first-primary launcher
- M32 normal-fire regression `RT-36` awaits runtime verification: visible launcher targets can activate without straight-rifle `CanShoot`, the `shootFromPlace` action passes the arc-compensated point to EFT's normal aiming/trigger worker, and point-blank dogfight requests the loaded holster before combat resumes

## Feed-System Revisit

Ordinary internal-magazine weapons use the shared caliber target. Their contribution is actual rounds in the attached magazine/chamber plus compatible loose reserves already carried or proven to fit in secure container, pockets, backpack, or reload-safe vest space. Specialized internal launchers retain their existing two-capacity rule. Before equipment placement, compatible source ammunition fills the attached magazine through a real EFT load transaction. A failed or interrupted load contributes nothing. For `RevolverItemClass` internal feeds, cylinder compatibility is authoritative because shoulder-fired revolvers such as the M32 may expose no separate accepting chamber slot.

The internal-feed path deliberately excludes loose rounds nested inside another weapon or magazine and strict cargo placed manually through `View Backpack` from readiness. The shared saturation check still counts all compatible loose bullets physically carried by a non-Realistic follower, including strict cargo, so manual cargo can prevent unnecessary collection without silently becoming usable gear. The path supports later source-ammo promotion for one tracked second-primary or backpack weapon. It does not change detachable-magazine fast-access rules.

Non-launcher `OnlyBarrel` weapons use a separate chamber-fed adapter for single- and multi-chamber break actions, with the shared caliber target (12 total shells for shotguns). Only live unspent chamber rounds plus compatible loose reserves already carried or proven to fit can contribute. Empty chambers are loaded one round at a time through vanilla's off-hands `Weapon.Apply(...)` transaction; vanilla selects `Chambers[0]` for a single chamber and the first free slot for multiple chambers. Each transaction must increase the live chamber count before planning continues, preventing speculative rounds or stale split-stack references from entering readiness. The threshold controls weapon classification only; accepted compatible loose-ammo stacks retain the existing whole-stack transfer policy.

The first detachable-magazine top-off slice is implemented for a missing-primary candidate:

- compatible ammunition may come from a source magazine's top cartridge stack or exist loose in the same body/container; it must be accepted by both the weapon and target magazine
- targets are the acquired weapon's inserted magazine plus same-source partial or empty magazines whose shapes are selected for operational fast-access carry
- the inserted magazine is filled first; remaining accepted targets are filled from the highest fill ratio downward, while donor magazines are drained from least-full upward
- the follower's full compatible cartridge stock, including rounds loaded in carried weapons and magazines, establishes quantity and round-weighted penetration; the shared tactical policy balances reserve deficit against the source penetration delta
- an inserted external magazine is staged into free space on the same source, topped off, and restored before the ordinary planner resumes
- every transaction settles before planning continues; no projected cartridge contributes to readiness
- existing follower magazines are deliberately excluded so found ammunition cannot merge into pre-raid magazine ownership in `Restricted`

Later phases still need these distinct ownership and transaction models:

- first-primary grenade and rocket launchers enter the grenadier combat objective only when no conventional long gun is available; body/container gear planning now prefers launcher-as-secondary and can force an empty or under-ready conventional weapon into primary, while launcher-versus-launcher comparison and occupied-secondary displacement remain separate
- non-pistol revolvers now enter the shoulder-weapon pipeline by `WeapClass`; the MTs-255 cylinder must verify the shared internal-magazine transaction path in raid, while holster-revolver gear behavior remains separate
- equipped-primary donor consolidation remains separate from the acquired-package implementation

P12 equipped-primary top-off fills free capacity in compatible vest/pocket magazines, prefers loose ammunition already carried by the follower, and allows Immersive/Realistic to use searched-source rounds when weapon pickup is authorized by the current setting/request. Weapon readiness uses the caliber target; ordinary tactical loose-ammunition stocking continues to 1.5 times that target. Shotgun tactical stocking retains its separate three-stack policy. High-penetration ammunition at `50+` remains an upgrade opportunity even above that stock target. It does not unload or replace existing cartridges. Acquired-package donor consolidation is implemented separately; applying the same ownership model to spawned primary magazines remains deferred.

Acquired-package repacking uses real EFT magazine-load transactions and settled counts. It tops off the inserted magazine first, then the fullest useful accepted targets from the least-full donors, and reruns caliber-based actual-round readiness after each transfer. Donor rounds cannot count twice; a failed or interrupted transfer leaves readiness based only on the magazine states that actually settled.

Loose cartridges must not contribute speculatively. Compatibility, available stack count, magazine capacity, inventory ownership, and every real load, top-off, or repacking transaction must succeed before the resulting loaded rounds count toward primary readiness. These feed systems require their own scenario matrices and runtime tests rather than being folded into the current magazine-move logic.

The explicit [Give Gear exchange](../Give-Gear-Spec.md#43-primary-magazines-take-priority), also used by recruited command upgrades, has a separate handover admission projection: it may transfer an intact supported kit before magazine filling. This projection allocates compatible finite rounds to actual retained magazine capacity without changing stacks; it is not actual loaded-round readiness. Later maintenance performs the real fills/reloads. The ordinary acquisition/promotion readiness above remains settled-state based.

## Diagnostic Contract

Readiness diagnostics use the `[LootCommand][Readiness]` prefix.

Each snapshot should identify:

- follower and candidate weapon
- evaluation kind: `actual` or `plannedProjection`
- caliber and threshold
- inserted rounds, capacity, and contribution
- compatible fast-access magazine count and total rounds
- projected additional fast-access rounds, when applicable
- total contribution
- `primaryReady`
- `requiresMagazineLoad`
- stable reason code

The final placement phases must log one additional post-transfer `actual` snapshot immediately before selecting primary, support, backpack, or leave-at-source.
