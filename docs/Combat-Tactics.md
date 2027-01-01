# Combat Tactics Notes

Last updated: 2026-10-11

## Scope

- This document covers the core follower combat path under `client/BigBrain`.
- Core is the baseline. See [SAIN addon combat](../addon/docs/Combat.md) for addon-specific behavior and [Core SAIN compatibility](SAIN-Compatibility.md) for external-plugin integration.
- Treat this as current runtime documentation, not a backlog.
- [Enemy Tracking](Enemy-Tracking.md) independently selects Simple live tracking or default Realistic remembered contacts for every tactic, with bounded unfinished-search retention.


## Runtime Ownership

Core combat is objective-routed. An action that should keep running returns `FollowerCombatCommon.Continue()`. The IL2CPP wrapper for `AICoreActionEnd` is a managed reference, so `default` cannot supply the `Value` flag the combat layer reads.

- `FollowerCombatLogicBase` owns objective selection and command handoff.
- Rifleman/default combat is implemented by `FollowerCombatDefaultObjective` plus `FollowerCombatDefault`.
- Marksman combat is implemented by `FollowerCombatSniperObjective` plus `FollowerCombatSniper`.
- Combat regroup is implemented by `FollowerCombatRegroupObjective`.
- Ordered suppression is implemented by `FollowerCombatSuppressionObjective`.
- Launcher suppression intent is implemented by `FollowerCombatGrenadierObjective`.
- Ordered marksman support is implemented by `FollowerCombatNeedSniperObjective`.
- Shared state and primitives live in `FollowerCombatCommon`.
- Push selection and push commitment live in `FollowerCombatPush`.

Objective ownership matters: heal, dogfight, grenade, and immediate fire can interrupt the current objective, but they do not automatically change the owning objective. Explicit combat regroup activates the regroup objective. Explicit suppression activates the suppression objective for eligible followers: Rifleman/default followers by default, and Marksman followers only for the automatic-secondary fallback case. Explicit Need Sniper activates the marksman support objective for Marksman followers. Explicit push returns control to the active tactic's primary objective and lets that tactic build a push plan.

## Map distance profiles

Factory (day/night), Labs and Labyrinth share the compact-map profile in `CombatDistanceConfiguration`. Raid startup also applies `Props.FactoryMapSett`, including the reduced cover-search budget, search radii and player-area distances. The same profile controls cover/healing ranges, close-threat and sound distances, push ranges, regroup completion and player-movement refresh thresholds. Other maps retain their existing profiles. Addon-specific nearby-cover ranking is described in [addon combat](../addon/docs/Combat.md).

## Friendly-fire prevention

Suppression checks both intended and actual muzzle directions, including animated teammate head/body positions and head clearance beside the muzzle. Native trigger/automatic-round admission also respects Core suppression intent. Incoming-fire evidence is separate from hearing/voice orientation: only actual hits and qualified hostile near misses authorize a short blind defensive response. Hearing cannot refresh that permission or pose as recent incoming-fire pressure; source death, despawn or friendship cancels it.


Core owns shared follower firing safety for ordinary fire and suppression, including the optional SAIN brain. `FollowerShootDataSafetyPatch` checks the actual muzzle lane before burst admission and reconciles blocked results after other HarmonyX prefixes run. `FollowerFirearmTriggerSafetyPatch` also guards direct trigger requests. `FollowerFirearmUpdateSafetyPatch` rechecks held fire before the current weapon operation updates, using the live SAIN manual target when available or the ready native aiming endpoint. These guards release fire through the native stop path; ordinary bots and human firing remain outside their scope.

`FollowerAutomaticFireSafetyPatch` additionally checks each automatic/fixed-burst round at `AutomaticFireOperation.InternalOnFireEvent`, before inventory operations consume ammunition. Unsafe rounds use the operation's native `SwitchToIdling` transition. This covers internally reasserted burst triggers and multiple rounds within one update without skipping a late ballistic call or a pending chamber/ejection update. Single-shot operations that already consumed/prepared their cartridge are allowed to complete; projectiles already released cannot be recalled.

The shared vector helper uses the current main/underbarrel fireport or native eye-origin mode, applies `AdjustShotVectors`, and retains vertical direction. The actual muzzle lane checks all forward squad members rather than stopping at the intended target distance. Existing intended-target, wider suppression and launcher-impact policies remain. `FollowerSainManualFireSafety` applies ordinary/wide intended-lane checks before every follower manual-fire attempt and clears native manual/suppression state on rejection; it has no addon dependency or repeated reflection. See [SAIN compatibility](SAIN-Compatibility.md#friendly-fire-analysis).

Qualification: `tests/Verify-FollowerFireSafety.ps1` checks installed/reference entry points and runs production hooks, vector calculation and lane geometry with real Harmony interception. Coverage includes competing SAIN-style prefixes, ordinary/manual/automatic/fixed-burst firing, moving squadmates, target changes, vertical and underbarrel directions, ammunition preservation, scope/lifecycle and no new recording events. Current-position geometry does not guarantee safety against later ally movement, arbitrary spread or ricochets. Raid behavior and frame time still require qualification.

## Friendly-fire damage

Core halves direct damage between the human leader and that player's currently registered followers in both directions, including saved squadmates and field recruits. This applies to every tactic, with or without the external SAIN plugin or addon. `FollowerFriendlyFireDamagePatch` intercepts `Player.ApplyDamageInfo` after native armor processing and multiplies only that call's `DamageInfo.Damage` by `0.5` before native health processing. Attributed bullets, fragments, explosions and melee use the same boundary. A reused explosion payload remains unchanged for subsequent victims because `DamageInfo` is a value type.

The exact registered bot/player and live boss ownership must match. Unrecruited friendlies, dismissed followers, another player's followers, follower-to-follower hits, self damage and unattributed/environmental damage do not receive this reduction. Native armor durability/penetration, attacker attribution, injury rules and later bleeding remain native. Health overflow is calculated from the reduced hit without applying the multiplier again; this is not a promise to halve all eventual health loss from secondary effects.

### Neutral AI chip damage

Core tolerates up to **10 cumulative HP of actual body damage** from each currently neutral outside AI profile across all registered followers of the same leader, per raid. At exactly 10 HP the relationships remain unchanged; the first hit that takes the total above 10 HP immediately follows the normal reciprocal hostility path. Different attackers have independent allowances; healing and waiting do not restore them. The allowance resets with raid ownership. A lethal hit, a pre-existing hostile group/individual enemy relationship or an existing enemy goal is never tolerated. Player damage (in either direction), outgoing follower damage and explicit Contact retain their existing semantics.

`BotMemoryDamagePatch` reads native post-health `DamageInfo.DidBodyDamage`, before our damage-driven `FollowerGroupHostility.OnDamage` and `FollowerAwareness.FollowerHit`. Tolerated hits skip those two hostility/reaction publishers, not the native hit callback, and do not modify HP, armor, injury, or treatment. Native AI retaliation uses the existing ambient `checkAddTODO` relationship gates, with the same narrow tolerance extended to independent recruited Scav groups. This also covers delayed native hit processing without suppressing explicit hostility causes or clearing enemy memory. In Allegiance, tolerated hits do not revoke selected friendship or companion-granted Scav neutrality.

2026-10-11 source qualification: `tests/Verify-FriendlyFireDamage.ps1` validates the compile-reference and installed damage signatures, armor-before-health ordering and nonrecursive health boundary, then runs 26 checks using the production patch and real Harmony argument interception. Scope, both directions, per-victim value copies, lookup failures and lifecycle exclusions pass. In-raid health/armor/effect behavior still requires qualification. See [external SAIN firing safety](SAIN-Compatibility.md#friendly-fire-analysis) for the separate prevention analysis.

## Enemy Acquisition And Retention

Enemy acquisition, squad enemy sharing, target commitments, and retained-contact stabilization are separate responsibilities.

`FollowerSquadSafety` identifies the leader and followers by profile ID under the same boss, including Scav companions in their own native groups. Registration repairs the recruit's relationship with the leader and both directions with existing followers. It releases only goals, retained contacts, missions and push orders targeting the new allies. Other enemies stay eligible. The goal setter rejects a squad target even with direct sight (`squadTarget` in the battle record). Tracking allows stale friendly goals to clear, and the firing guard blocks shots while one is still selected. Run `tests/Verify-SquadSafety.ps1` for the simulated handoff.

Acquisition and sharing sources:

- `AIBossPlayer.ReportEnemyToIdleFollowers()` checks every 0.5 seconds for a stable accepted squadmate goal (0.75-second stability gate), then uses the scoped contact path to refill eligible followers whose goal is null. Core and addon followers share this path. `FollowerRecovery.ClearInvalidGoalEnemy` removes dead/removed EFT goal references for every follower brain, allowing those recipients to become eligible without clearing living memory or replacing living goals. Attention suppression and reporter eligibility remain authoritative.
- `FollowerCalcGoalEnemyAcquire.HandleCalcGoal(...)` is the idle/sibling sync path. It runs from the core `BotCalcGoal.CalcGoalForBot()` postfix for followers that are not attention-suppressed and do not already have an enemy. When one follower sees a valid forward candidate, it promotes that enemy for itself, then tries to create and promote the same enemy for sibling followers that have no current/live goal enemy. This path registers non-prioritized retention after promotion, but `FollowerContactEnemyRetention` does not perform the squad fan-out itself.
- `AIBossPlayer.RegisterContactEnemyForFollower(...)` is the boss-contact injection path. Contact/OverThere-style cues, NeedHelp fallback, and ordered launcher target resolution can report and create `EnemyInfo` records for followers, optionally promote one contact as the goal, and register retention with the command-priority flag.
- `FollowerAwareness` is the reaction path. Direct hits and close incoming fire can create/promote the immediate hostile attacker when the current goal is missing, dead, stale/non-shootable, or clearly farther than the incoming threat. When no push mission is active this retarget clears retained contact once before installing the new goal, so a stale far contact cannot immediately restore over the immediate attacker. When a push mission is active, direct-hit interruption is registered as a temporary target instead of cancelling or replacing the mission.
- Personal contact is separate from squad/shared memory. `EnemyInfo.HaveSeen` or group sense/real-memory may keep an enemy known, but repair and promotion paths must not treat that flag alone as the follower personally seeing the enemy. Personal seen timestamps are written from direct visible/can-shoot contact or an explicit player-visual contact report. For a player-visual report, core seeds the complete personal history at the promotion timestamp but preserves the follower's pre-existing EFT `IsVisible` state and never grants `CanShoot`; current sight and fire permission remain follower-sensor-owned. Sense-only setup/soft acquisitions still cannot fabricate personal sight or start proactive auto-push or marksman close-search by themselves.
- `addPlayerToBoss` is treated as hostile relationship sharing, not contact proof. Unscoped `GoalEnemy` setter attempts from that cause are blocked for followers until direct/personal contact exists, including when external SAIN is installed; explicit boss-command, direct-hit, and group-attacker paths remain scoped reaction inputs. Only the incomplete vanilla look-check deferral is disabled with SAIN. The core follower update separately clears a dead/removed current goal through the scoped setter, without acquiring a replacement or clearing living enemy memory; dead goals cannot veto their own removal through retention.
- Scav hostility is intent-gated at the follower boundary. A follower group does not accept a Scav merely because PMC-versus-Scav faction repair or a different-side scan supplied the candidate. The Scav must have the player or any follower in its enemy relationship, actively target one of them, or arrive through a direct aggression cause. The check covers the whole squad so a Scav hostile only to the player is still recognized by nearby followers.
- Automatic relationships with outside AI use that group's status toward the human leader first, in both directions. A follower's different faction or PMC role cannot independently make a neutral Rogue hostile. Actual enemy membership wins; otherwise explicit ally/neutral status, player quest/friendly-side protections and native player policy apply. The existing stricter neutral-Scav intent gate remains in place.
- Successful hostility toward a player/follower is shared back into the outside group's enemy relationships for the living squad, including the player, and reciprocally into the follower group. Direct damage causes override neutrality except for the scoped [neutral AI chip damage allowance](#neutral-ai-chip-damage); accepted prioritized Contact always overrides neutrality. Background sibling reports do not declare hostility; native rejection and deferred group construction remain authoritative. Sharing is synchronous, reentrancy-guarded and skips existing relationships; it never assigns goals, sight or fire permission.
- On the no-SAIN path, an awareness-gated unscoped `GoalEnemy` setter that occurs inside `EnemyInfo.CheckLookEnemy` is deferred. Vanilla can temporarily set `IsVisible`/`PersonalSeenTime` and synchronously calculate a goal before it finishes `VisibleType` and `PersonalLastSeenTime`; the normal post-look recalculation runs after follower visibility correction and may then acquire genuine contact. Memory-only goals also cannot qualify as stable follower reporters for sibling fan-out. Neither safeguard uses a distance or floor heuristic.

`FollowerCombatTargetCommitments` owns mission-versus-temporary target arbitration:

- Ordered push registers the ordered kill target as an `OrderedPush` mission. Auto-push registers the first committed push target as an `AutoPush` mission.
- Auto-push mission creation rejects memory-only setup/soft targets that have no personal contact record. The enemy can stay in memory for later validation, but the bot should hold, rescan, support, or regroup until there is actual contact or an explicit order.
- A mission is separate from `Memory.GoalEnemy`. `GoalEnemy` may temporarily point at another valid threat, but the mission target remains recoverable until it dies, becomes unrecoverable, or an explicit new combat order clears the mission.
- Non-null `GoalEnemy` setter attempts are gated while a mission exists. The mission target is allowed, a currently accepted temporary target is allowed, and unrelated switches are blocked and recorded as `targetCommitmentBlocked:*`.
- Temporary targets are accepted for local self-defense, visible shootable contact, close visible contact, or direct-hit interruption. When the temporary target dies or stays hidden/unengageable past its short grace window, combat restores the mission target and resumes the push.
- Boss-under-attack support uses the same temporary-target path while a mission exists. It can interrupt for a valid engagement opportunity, but it does not force a hidden or weak boss attacker over an active mission.
- Retention may yield while an accepted temporary target is active, but it must not adopt that temporary target as the retained mission contact.

`FollowerContactEnemyRetention` is a per-follower stabilizer, not the owner of target selection:

- It stores at most one retained contact per follower profile id.
- `RegisterCurrentGoal(...)` only retains a live current goal if it has fresh visible/can-shoot contact or personal seen timestamps still inside `enemyRemember`; stale unseen goals are not retained.
- A prioritized retained contact cannot be replaced by a different non-prioritized contact while the retained window is active.
- Invisible bookkeeping refreshes do not extend retention forever; non-visible refreshes are capped by the original last-contact window.
- `ShouldBlockGoalEnemyClear(...)` intercepts `GoalEnemy = null` for followers and blocks the clear only while the retained enemy is still live, still inside its retention window, and still matches the current goal.
- Unscoped non-null `GoalEnemy` setter attempts also consult retention while a retained contact is active. SAIN/vanilla can switch to a different goal only when that candidate is a live visible/can-shoot contact that retention would adopt; otherwise the set is blocked before the follower flickers away and then restores back.
- `TryRestore(...)` recreates/promotes the retained enemy as `Memory.GoalEnemy`, sets `PriorityIndex = 0`, repairs personal memory, and forces `Memory.IsPeace = false`.
- Retention yields when the follower already has a different live visible/can-shoot goal enemy, when the retained enemy dies/expires, or when code calls `ClearAndAllowNextGoalClear(...)` for explicit reset/retarget. If a target mission is active, yielding to a different enemy requires `FollowerCombatTargetCommitments` to accept that enemy as a temporary target.

Current consumers:

- Core combat uses retention to keep combat active briefly after vanilla memory clears, to restore committed push targets, and to let immediate-fire actions finish when short visibility/memory flicker would otherwise end them.
- Ordered/explicit retarget paths use `ClearAndAllowNextGoalClear(...)` before installing a new goal so the old retained contact cannot bounce the follower back.
- The SAIN addon layer may request retained-contact synchronization through core-owned `SainGoalEnemyBridge.TrySyncEnemyState(...)`, but the synchronization service itself is part of the main plugin and works whenever external SAIN is installed. The addon does not own general enemy-state compatibility or core target selection.
- When SAIN is installed without the addon, the core SAIN patches can block SAIN enemy-clear behavior while a core retained contact is active.
- When SAIN is installed and core combat owns the follower, an unscoped vanilla `GoalEnemy` clear is checked against SAIN's independently retained `EnemyController.GoalEnemy` before EFT mutates the mirror or resets aim. The clear is blocked only when SAIN still owns the exact same `EnemyInfo`, marks it known with a last-known position, and the player remains alive; a null, invalid, different, or explicitly cleared SAIN target follows the normal combat-end or target-change path. That exact SAIN last-known point may also supply the missing anchor for core memory-only search and the close ordered-search phase. It remains position memory only: it cannot create/acquire a target, fabricate personal sight, or authorize aiming/firing, and the bridge never scans SAIN's known-enemy list.

Implementation rule:

- New enemy-sharing logic should live in acquisition/contact/reaction code, not inside `FollowerContactEnemyRetention`.
- New mission/temporary target policy should live in `FollowerCombatTargetCommitments`, not in retention or individual action classes.
- New combat actions should register or refresh retention only after a real goal enemy is selected or explicitly assigned.
- New retarget/reset logic must either use the existing force-goal helpers or clear retention before setting `GoalEnemy = null`, otherwise the retained contact can restore the old target on the next combat check.
- Do not use retention to keep a non-visible stale target alive indefinitely. Fresh visible/can-shoot contact, explicit command priority, or a still-recent personal seen timestamp must justify the retained window.

## Boss Combat Commands

Combat command state lives on `BotFollowerPlayer` and is intentionally separate from persisted profile settings.

- `EPhraseTrigger.HoldPosition` applies a temporary `0%` effective combat-aggression override in combat.
- `EPhraseTrigger.Gogogo` clears that temporary override and returns each follower to its saved aggression.
- `EPhraseTrigger.GoForward` becomes `PushEnemy` when the follower has an active combat enemy.
- `EPhraseTrigger.Suppress` targets the visible enemy under the boss's crosshair, choosing the closest available follower with the same `GoalEnemy` or a nearby follower whose own contact is stale; without a crosshair target it becomes follower-local `SuppressEnemy` for eligible squad suppressors.
- `EPhraseTrigger.NeedSniper` becomes `NeedSniper` for Marksman combat.
- `EPhraseTrigger.NeedHelp` fakes a boss-under-attack event against the closest valid enemy.
- `EPhraseTrigger.ExitLocated` orders eligible active followers into a tight extraction regroup. It keeps normal regroup's combat ownership, same-level/NavMesh checks, cross-floor routing, threat-facing movement, and safety interruptions, but completes around `4m` in core combat (`2.5m` out of combat) and skips the final boss-local cover acquisition.
- Picked-up followers use a personality/odds gate before accepting combat `HoldPosition` and ordered `GoForward` push. Saved squadmates obey normally.
- Picked-up followers also use that personality model for autonomous protection willingness. Low-protection pickups behave closer to `On Your Own`: they tolerate more boss distance before regrouping and can skip boss-under-attack protection routes.
- Core combat reads `EffectiveCombatAggression` through `FollowerCombatCommon.GetAggression01()`.
- Tactic changes reset saved aggression to that tactic's default: Rifleman uses `50%`, Marksman uses `30%`.
- The override is cleared when the follower is safely out of combat and patrol can resume.
- `BotReceiverPhraseOverridePatch` suppresses vanilla follower receiver handling for `Stop`, `HoldPosition`, and `Gogogo`, so `AIBossPlayer` owns these commands.

Addon aggression mapping is documented in [Personalities and aggression](../addon/docs/Personalities-and-Aggression.md).

### Hold Position

Combat `HoldPosition` is not a normal movement hold. It temporarily sets effective aggression to `0%`.

Expected behavior:

- Rifleman suppresses proactive push/search pressure.
- Rifleman can still take a small local firing-position move behind or lateral to the boss line when the current hold spot has no shot. This is not a push: it avoids forward positions and stays on a short local route.
- Marksman suppresses proactive automatic close-search/auto-search.
- Defensive behavior still works: immediate fire, dogfight, heal, boss protection, and survival can still interrupt.
- The saved aggression value is not changed.
- `Gogogo` clears the override immediately.
- The override also clears after combat when the follower is safe to return to patrol.
- Picked-up followers may reject the hold with `Negative`. Higher-level recruits are more likely to act independent, while lower-level recruits are more likely to accept.
- Their stable independence bias also lowers autonomous boss protection, so a pickup who dislikes being commanded is also less likely to abandon their own fight just because the player was hit.

Out of combat, `HoldPosition` is handled by the request layer as a normal hold command and can crouch/hold in place depending on how the command was issued.

### Go Forward / Push Enemy

Combat `GoForward` reaches `SetPushEnemy` when the follower has an active enemy. Core combat uses the durable push below; the readiness-gated addon dispatch is described in [SAIN addon commands](../addon/docs/Commands.md#go-forward).

Picked-up follower behavior:

- Picked-up followers evaluate the order before accepting it.
- Better follower gear versus the current enemy's gear increases acceptance.
- Lower-level recruits are more likely to refuse because pushing feels dangerous.
- Higher-level recruits can also refuse from cockiness/independence rather than fear.
- Refusal responds with `Negative`; acceptance uses the same tactic-specific push handling as a saved squadmate.
- The same protection willingness affects non-command rifleman decisions: low-protection pickups are slower to regroup to the player and may skip boss-under-attack support unless their personality is more loyal.

Rifleman/default behavior:

- The command is consumed into a durable ordered-push objective.
- The objective latches the current combat enemy as the ordered kill target and registers it as a target mission. It keeps pursuing until that target dies, becomes unrecoverable, or an explicit new combat order cancels/replaces the mission.
- Ordered push runs as full ordered pressure rather than a timed aggression pulse; medical, reload, and immediate survival actions can interrupt the current action, but they do not clear the ordered target. Active or pending medical work blocks new push phases until heal logic starts or the medical work clears.
- Incoming fire interrupts an advancing ordered-push phase once and arms a three-second objective-owned recovery window. During that window the follower keeps the ordered kill target but commits to recovery cover, suppression, or threat-facing hold instead of ending and recreating the same push every frame; once stable, the same ordered push resumes.
- Boss-under-attack/help retargets do not cancel ordered push. If another enemy becomes a valid temporary target, such as a direct-hit interruption, close visible threat, or visible shootable engagement opportunity, the follower can handle that immediate fight and then resume the ordered target.
- Explicit new boss orders cancel ordered push. Combat `CoverMe` and `NeedHelp` request ordered-push cancellation before applying their own boss-protection/support behavior; regroup, suppression, and Need Sniper interrupt through their normal objective handoff.
- Ordered push first tries to build a committed firing-position move using the enemy's current body position.
- When an ordered firing-position move reaches a reachable pressure point, the ordered-push objective honors the shared arrival hold before selecting another point. This lets the follower hold, face, and fight from the best reached pressure point instead of reselecting tiny adjacent firing points every tick against an unreachable or marksman-style target.
- If no firing position exists, it falls back to `FollowerCombatPush.EngageEnemy(true, ...)`.
- A physical cluster of two or more enemies makes both automatic and ordered rifleman pushes cautious. The ordered kill mission remains active, but the approach first attempts cover/firing-position movement instead of treating a two-enemy room as a direct single-target rush.
- The selected push is committed as `push.*`, so the bot should finish the chosen push phase unless interrupted by real danger, enemy loss, enemy change, or another explicit command.
- Ordered push refreshes enemy retention during the committed push so it should not forget the enemy mid-route.
- If the enemy becomes visible/shootable during direct movement, the push can convert into immediate fire or short suppression rather than churn into unrelated movement. Direct and fire-while-moving push phases require a short push-local stable-contact lease before breaking; raw single-frame visibility/can-shoot does not end the advance without that fire handoff, while an already-active point-blank dogfight remains immediate. Global visibility truth is not smoothed.
- Riflemen with a shotgun first primary can latch a loaded automatic second primary for mid-or-farther fights; once latched it stays through the fight to avoid distance-bucket weapon churn, unless the automatic secondary runs dry with no reload ammo, at which point the fight is locked back to first primary.
- Automatic-secondary switching is penetration-guarded against the first primary's current ammo: the secondary ammo may trail by up to 15 penetration, matching EFT's armor-resistance penetration window, so small gaps like 35 vs 40 still allow rate of fire to compensate while gaps like 20 vs 40 stay on the primary.
- Rifleman weapon switching is owned by combat decisions. A push requires at least `10` loaded rounds in a first/second primary, or `6` in a shotgun; automatic push is rejected without that long-gun readiness. Ordered push keeps its kill mission but holds while a first/second primary is selected and reloaded instead of advancing with the holster weapon. Outside an immediate local fight, a pistol fallback also triggers the same primary selection/reload recovery so the bot cannot remain in a low-ammo pistol dead zone while a long gun is available. This preparation is slot-owned: its wait ends only after the intended primary is actually active, and a settled reload rejection blocks that exact weapon/loaded-round state for 30 seconds instead of repeatedly reclaiming it from EFT's fallback weapon choice. Another carried long gun may still qualify immediately; changed loaded ammo clears the rejection early.
- Follower reload speech remaps vanilla `NeedAmmo` calls made during an active `BotReload` transaction to `OnWeaponReload`; genuine `NeedAmmo` calls outside an active reload remain unchanged.
- Riflemen with a usable grenade or rocket launcher in either primary slot use the shared grenadier objective. It commits impact points and an optional firing position before drawing the launcher, then executes `suppressFire` against those retained points. Losing enemy visibility during the draw or burst does not discard the plan; range, friendly impact safety, and the ballistic arc remain mandatory.
- A launcher in `FirstPrimaryWeapon` is a real combat primary and uses the same retained suppression-point execution. If it is empty, cooling down, lacks a safe opportunity, or combat hands off to dogfight/healing/retreat, the existing loaded-holster fallback remains available.
- A launcher in `SecondPrimaryWeapon` remains a temporary suppression weapon with its opportunity, cooldown, and return-to-primary lifecycle. Vanilla `ShallChangeIfNoAmmo` and rejected-reload fallback temporarily exclude this launcher from the support candidate; they cannot draw it just because the rifle needs reloading. Explicit launcher selection and ordinary non-launcher support/holster selection retain their existing capabilities.
- Heal retreat movement is weapon-independent: reaching the committed heal destination ends movement even when EFT's `IsInCover` flag is late, while a four-second no-progress retreat invalidates that destination and replans instead of leaving the follower stationary.
- Launcher loaded-round checks include revolver/cylinder camoras and chamber-only launchers. Empty but reloadable equipped launchers stay combat-usable: preparation owns a bounded loose-ammo reload before suppression starts. A single-shot launcher completes after one discharged round; a cylinder launcher finishes its loaded burst before another objective can reload it. Rocket launchers such as the RShG-2 are single-use and never enter reload preparation.
- During safe patrol, an owned reusable launcher in `SecondPrimaryWeapon` may refill missing rounds from compatible carried ammunition after `FirstPrimaryWeapon` maintenance reaches its normal completion/terminal decision. The existing bounded patrol reload queue owns the draw, native loose-ammunition reload, full hands/weapon completion and return to the previous rifle; the post-combat launcher fallback defers while that transaction owns the weapon. Live/visible enemies, under-fire/recent-hit state, explosive danger, medicine, player commands and backpack inspection defer this optional work without consuming its slot. Lost safety during the draw queues the rifle return; an already-started native reload is not cancelled. Single-use launchers, generic rifle top-off admission and acquired-weapon restrictions remain unchanged.
- Confirmed launcher fire emits a short squad danger event. While that event is active, other followers do not start or continue autonomous pushes around the same impact area, even if their current enemy identity is different. Explicit player push orders still remain command-owned.
- Other nearby Riflemen can react to the push event as support instead of starting a duplicate independent push: shoot from current cover, take a support shot, move to push-support cover, or move to a firing point.

Marksman behavior:

- Generic `GoForward`/push is not a marksman assault order.
- Marksman supports team push/search by finding a shooting position or support cover.
- Marksman support positions reject wrong-level candidates when the boss/team is vertically separated, and reject directly close candidates that are actually path-separated from the boss.
- If close automatic support is allowed by marksman aggression and safety checks, marksman can use an eligible automatic support weapon from either `SecondPrimaryWeapon` or `Holster`.
- At support/reposition ranges, marksman switches back to the primary rifle instead of keeping an automatic support weapon selected after the enemy leaves close-quarter danger.
- If a nearby Rifleman can reasonably take the push, marksman should prefer support/reposition instead of becoming the primary pusher.

### Suppression Order

Combat `Suppress` becomes `SuppressEnemy` and is consumed by `FollowerCombatSuppressionObjective` for eligible followers.

Objective behavior:

- A visible enemy inside the boss's tight crosshair cone creates a directed order for the closest available follower already holding that exact profile as `GoalEnemy`.
- If no follower owns the directed enemy, one follower within `30m` may be retasked only when his own enemy is missing/dead or has not been personally seen for more than two seconds. If neither path can accept and plan the order, one follower answers `Negative`.
- With no crosshair enemy, the order can fan out to eligible suppressors, but each follower uses only his own living `GoalEnemy`; it never falls back to an arbitrary boss-visible target or a raw point along the boss look ray.
- Squad suppression skips followers already healing, recently damaged, under fire, dogfighting, actively shooting, in close visible contact, or already committed to emergency/fight movement.
- Squad suppression allows no more than one grenadier. The grenadier is chosen from launcher-capable Rifleman/default followers by its own usable hostile target distance, direct launch lane, friendly impact safety, and friendly lane safety.
- Rifleman/default followers suppress with suppress-capable current weapons. A directed same-target Marksman may accept with a loaded eligible automatic support weapon in either the second-primary or holster slot; without a crosshair target, a Marksman joins only when there is no active Rifleman/default in the squad.
- Ordered Marksman automatic-support selection and settling use the same shared `3s` readiness allowance as autonomous close-support preparation, including automatic holster weapons. A timeout completes the failed order instead of retrying it indefinitely.
- The command is consumed into an objective, like regroup, so it is not polled inside the normal Default decision tree.
- It does not interrupt active healing or an already active fight action; it waits until that action's normal end logic allows a switch. The directed target profile is retained with the command so a later `GoalEnemy` setter change cannot silently redirect the suppression objective.
- Rifle suppression uses the current visible target or the newest personal/group position report no older than two seconds. Each remembered position is checked against its own report timestamp; retained enemy ownership and an active action do not renew contact. Selection, firing updates, and end checks share this policy, so fresh reports update the aim point and stale contact stops blind fire even during a protected burst. Launcher impact plans keep their separate bounded lifetime; a rifle fallback from a launcher requires fresh rifle contact.
- Ordered-push pressure-recovery and no-cover suppression use the same target initialization and custom suppression action as other follower rifle bursts. A prepared suppress-from point still permits fire while moving after alignment and stable-lane checks. Pressure recovery honors suppression expiry, completion, and safety end reasons, then reassesses under the same ordered-push objective.
- Launcher-capable ordered suppression first checks whether the launcher can fire safely from the current position, then whether it can move to a suppress-from point and fire.
- If launcher support is unavailable, primary weapon suppression first checks whether the bot already has a safe lane from place.
- If a better suppress-from point exists, primary weapon suppression can move there and suppress from that point.
- If direct primary fire is blocked only by foliage, explicitly ordered suppression may still fire through that soft obstruction after friendly safety passes.
- The foliage check and each launcher arc segment must have room for all returned hits. A full buffer can hide a solid obstacle, so that check cannot authorize the shot.
- A hard wall, vehicle, or building rejects the suppress decision. The firing action revalidates direct-or-foliage geometry immediately before every ordinary suppress shot, including after movement to a suppress-from point.
- The objective has an ordered-suppression protected window so one short obstruction or controller completion does not instantly cancel it.
- Ordered weapon suppression has a hard 2-second cap. It should create a burst of pressure, not keep firing until EFT's suppression controller empties magazines.
- Explicit follow-up combat orders, such as Push Enemy, break the suppression action immediately instead of waiting for that protected window.
- Ordered grenade-launcher suppression activates the grenadier objective. It prepares and retains the target points before switching, waits for readiness, and has a `5s` window to reach/confirm the firing position and start suppression. It rechecks the stored launch point without requiring current visibility or the straight-rifle `GoalEnemy.CanShoot` flag.
- If the grenadier objective starts suppression, the follower says `GetInCover`; if an ordered attempt cannot form a safe plan or its start window expires, it says `Negative`, releases any owned support-launcher switch, and returns to the combat router.
- Emergency actions such as dogfight, healing, and reload-retreat discard the active grenadier objective and return control to the normal combat router. A point-blank dogfight with a first-primary launcher first requests the loaded holster fallback and holds while the asynchronous hands switch settles.
- Launcher voice lines, artillery warnings for the planned points, squad danger events, and `launcherInit` recorder events happen after the firing position is confirmed and suppression can start. `launcherPlan` is recorded before drawing.
- Multi-shot and cylinder launchers cycle the retained points on observed ammo decrements, not trigger attempts; a single-shot launcher ends after its first discharged round. The follower owns the point list because native `InitToPoints` clears it through `InitToPoint`. The existing `4.5s` no-shot commitment and bounded post-shot burst prevent indefinite suppression; the rifle-only `3s` autonomous suppression cap does not truncate launcher aiming.
- Launcher preparation owns one hold with readiness/reload probes every `0.15s`. Its deadline is armed once: `3s` for a loaded launcher, or a `9s` total reload backstop with the shared `6s` reload limit. An accepted asynchronous draw keeps the old `LastEquipmentSlot` until its callback; a temporarily unready selector is a wait, not a failed switch. Partial cylinder reloads wait for reloading to finish and both readiness flags. Enemy loss, explicit commands, real preparation failure, and prepared survival actions can still release the wait.
- If the selected launcher impact becomes unsafe, no launch lane exists from the reached position, or the launcher action cannot start, ordered suppression falls back to weapon suppression instead of completing the order as failed. If weapon suppression cannot be created either, the suppression objective completes as no-action and answers `Negative`.
- When a launcher in `FirstPrimaryWeapon` exhausts its grenadier opportunity without a safe shot, or a point-blank dogfight makes the launcher unusable, a loaded non-launcher holster weapon becomes a pending combat fallback. The objective router holds ordinary rifle decisions while EFT's asynchronous hands switch settles, then normal combat continues with the pistol. Successful launcher fire, active launcher reload, an empty holster, and unrelated objective interruption do not request this fallback.
- Successful first-primary launcher fire, enemy loss, healing, and normal objective interruption do not start the old autonomous suppression cooldown. A genuine `5s` failure still starts the retry cooldown before requesting the pistol fallback so the router cannot immediately select the rejected launcher again. Support launchers retain their temporary-use cooldown and pending return to the main weapon.
- A requested support-launcher fallback survives an accepted draw even before the launcher reaches the hands. It completes only after the launcher is no longer selected/active and the transition settles. If combat ends during that switch, patrol finishes returning to the primary before reload maintenance. A concrete ordinary-fire fallback can return to the rifle even while the enemy remains visible.
- Completed support-launcher attempts request primary fallback before normal combat resumes; ordinary actions also guard against a delayed unowned launcher draw. A first-primary launcher remains the main weapon, but only the dedicated suppression action may fire its committed plan. Cylinder reload-retreat checks and recorder diagnostics use camora counts.
- Before each launcher suppression update, the action checks friendly impact safety, the sampled ballistic arc, weapon readiness, and aim alignment. It passes the retained ballistic point explicitly to EFT's suppression aiming/trigger worker, so a visible enemy cannot replace it with a live body-part target. `launcherHold`, `launcherReject`, `launcherShootAttempt`, `launcherShotObserved`, and `launcherNextPoint` distinguish waiting, safety rejection, trigger execution, actual rounds, and point advancement.
- If the bot is already holding a second-primary grenade launcher when ordered suppression falls back to weapon fire, the objective switches back to the primary and retries briefly instead of completing as no-action.
- Launcher planning validates a raised ballistic path: a blocked straight ray to the impact may still allow a clear or soft-foliage arc. Terrain contact near the target is accepted only within the loaded grenade's explosion radius and friendly-clear tolerance; earlier hard geometry blocks fire. The suppression action uses the same raised point and does not apply an additional straight-rifle lane gate.

Autonomous suppression remains separate:

- Default can still choose `autoSuppress.*` as a normal tactical branch.
- Autonomous suppression is shorter and more conservative than ordered suppression.
- Autonomous suppression requires a personal contact record. An explicitly prioritized or shared-memory enemy may remain the combat goal, but cannot authorize autonomous fire until the follower personally acquires it; explicit suppression orders remain objective-owned and separate.
- When suppression selects a future suppress-from point, weapon fire during the approach requires the current direct/soft-obstructed lane to remain continuously valid for `0.2s`. A blocked or flickering lane resets that lease, so the follower moves first instead of snapping off shots through intermittent hard geometry.
- Point-blank suppression is not allowed to continue just because visibility/shootability is flickering. If the target is within point-blank contact range and there is no confirmed foliage obstruction near the lane, follower suppression clears instead of blind-firing around hard geometry.
- Ordered/objective suppression can be interrupted after its protected opening burst when the follower needs healing or reload-retreat. The order should create pressure, not pin the follower in place while hurt or empty.

Follower reload admission clears an already-active relaxed patrol stance through native `MovementContext.SetPatrol(false)` when the active `BotReload.Reloading` setter accepts a reload. This happens before both magazine and loose-ammo reload animation starts, for registered followers using their active firearm only. Native `BlockFirearms` restrictions remain authoritative. External SAIN 4.5.1 only calls its reload-aware `CanSetPatrol()` when the desired patrol stance differs from the current stance; an already-relaxed stationary or walking follower can otherwise stay lowered during a reload until sprint/combat changes the desired stance. Once cleared at reload admission, SAIN's normal guard prevents re-entering patrol stance until reload completion. No typed SAIN dependency, hands fast-forward, reload-flag reset or movement command is added. The ineffective one-second patrol brain-reset workaround was removed. Native callbacks and existing bounded skipped-start retries still own reload completion/failure; patrol completion additionally checks `ShootController.IsInReloadOperation()` so a native watchdog timeout cannot masquerade as settled hands and trigger refill/weapon return during a live animation.

Out of combat, patrol processes first primary, secondary and holster maintenance with the existing native hands, medical, retry and cooldown gates. Acquired external-magazine weapons are no longer blanket-excluded: registered operational magazine packages may refill and reload when they do not consume the primary's allocation. `FollowerWeaponSupplyBudget` claims each fast-access magazine once, prioritizes the primary's fills and tactical reserve (1.5 times caliber readiness), and allocates only surplus/shared-safe loose rounds to support weapons. Ammunition may come from vest, pockets, backpack or secure container. Reachable spares fill before inserted-magazine requests so native reload can cycle prepared magazines; magazines installed in other weapons are never spares. A reload candidate must have at least two more rounds than the current magazine and pass both native placement and the same resource allocation. Native combat `BotReload.AddAmmoToMag` requests reuse the bounded real refill helper for followers only; ordinary bots retain native behavior. Give Gear notifies a successful supply change, and outstanding reachable refill work may re-arm a completed maintenance window after the existing cooldown. There is no refill during staged Give Gear or protected Apply. Launcher-specific and existing loose-feed reload paths remain separate. Each completed slot decision retains its two-second delay; failed starts retain the existing bounded give-up window rather than forcing reloads.

Combat hold actions suppress the inherited vanilla `HoldPosition` reload check so the shared combat router remains the only owner of combat reloads and emergency support-weapon changes. Follower-owned combat reload probes also suppress EFT's rejected-reload weapon fallback: a failed reload remains on the current weapon and enters the router's bounded retry instead of silently selecting a support weapon. An explicit out-of-combat Hold command preserves an active primary and returns actual pistol hands to the configured usable main without interrupting reload or medical work. Patrol confirms both entry into each maintenance slot and every post-top-off return against the actual hands weapon instead of relying only on transient selector/readiness flags; when patrol begins with a holster weapon selected, it still processes every eligible carried weapon before settling on the usable main long gun.

Follower detachable-magazine reload starts also complete EFT's missing failure callback when the native `FirearmController.ReloadMag` method ran but returned with the exact same idle operation, no callback, and either blindfire or a surviving animated interaction. Only that proven no-start branch is repaired; genuine reloads, unknown/deferred starts, other patches skipping the original, and ordinary bots retain their ownership. EFT's own failure callback releases `BotReload.Reloading` and applies its cooldown; core never force-clears that flag or fast-forwards/cancels hands here. A peaceful skipped start carries its weapon identity into patrol's existing two-failure budget: one stationary retry after two seconds, then the normal give-up/return behavior. A genuine start clears older skipped-start evidence, and active reload work cannot consume a pending retry. Temporary reload-start traces were removed after investigation; native completion failure still logs an error.

2026-10-09 source qualification: `tests/Verify-FollowerReloadStart.ps1` extracts the unchanged native reload method and the production admission/retry methods, compiling the production callback patch and weak-state helper. It reproduces both the original stale-stowed gate and native missing-callback branch; 21 admission plus 28 reload-start assertions cover real/deferred operations, single native rejection/completion, other-mod skipped originals, ordinary bots, combat, identity changes, bounded stationary retries and logging faults. Installed native signatures and reload calls match the source boundary. This is not evidence of the state during Mattdokn's unrecorded opening attempts; live animation/reload behavior remains to be qualified.

Spare-magazine maintenance collects reachable loose partial magazines before running native move compatibility checks. Those checks temporarily move and roll back items; executing them during the live inventory scan invalidates its enumerator and aborts refill. Installed-magazine exclusions, compatibility admission, reserve consumption and bounded patrol reload attempts retain their existing rules.

After a patrol-owned reload finishes and the weapon is ready, maintenance performs one additional refill pass before marking that weapon complete. The removed magazine is now a loose spare and can consume compatible reserve ammunition; no new reload attempt or retry budget is added. Active reloads and unsettled hands retain ownership, and existing medical priority still gates this completion path.

Followers treat every item currently inside their own equipment tree as examined through `FollowerInventoryKnowledge` and the existing `TeammateBackpackExaminedPatch`. This covers spawned/recruited PMC and Scav followers, secure reserve ammo and items acquired during the raid. The controller must be the registered AI follower's actual controller and the item must still belong to its equipment tree. Player/menu controllers, other bots and detached items retain native examination rules; this override does not write encyclopedia entries or award examination XP. Native ammo filters, inserted-magazine restrictions, ownership and network transaction admission remain authoritative.

### Need Sniper Order

`NeedSniper` is a marksman-only combat objective implemented by `FollowerCombatNeedSniperObjective`.

Objective behavior:

- The command is consumed by `FollowerSniperCombatLogic`, not by `FollowerCombatSniper`'s normal autonomous router.
- It does not pollute normal marksman support/reposition branches.
- The sniper rejects or ignores the order when self-preservation must win: active/pending heal work, under fire, recent hit, or point-blank visible shootable threat.
- If accepted, it tries immediate fire first.
- If current cover can shoot, it shoots from cover.
- It switches back to the marksman primary at support ranges so an earlier close-quarter secondary does not degrade ordered support.
- Otherwise it finds a firing cover or firing position using the enemy's current position when possible.
- Ordered and autonomous searches can fire from beside or ahead of the player. Need Sniper retries shift the lateral search row every 0.35 seconds for up to 2.5 seconds. When the current and tracked positions agree, one scan covers both.
- On arrival, it arms a short committed `sniper.NeedSniper.positionHold` settle window before reassessing.
- It completes when it reaches a valid shot, movement ends for stable immediate fire, settles without a lane, the enemy disappears, or a stronger interruption takes over.
- If it cannot build a lane, the battle recorder emits `objectiveDiagnostic` entries with support-cover rejection, current-position rejection, support-position rejection, and boss direct/path/vertical separation context.

### Need Help Order

`NeedHelp` is not a normal follower command and does not activate its own combat objective. It is a boss-side emergency support signal handled in `AIBossPlayer`.

Runtime behavior:

- The boss selects the closest valid enemy relative to the boss/player.
- Candidate enemies are gathered from boss-tracked enemies, boss-group enemies, visible contact enemies, and SAIN contact fallback enemies when SAIN is installed.
- Invalid candidates are ignored: dead/inactive bots, the player, followers, and friendly bot roles.
- The boss logic is marked as manually under attack by that enemy.
- Each active follower is told to prioritize that enemy through `PrioritizeEnemy(...)`, which either promotes an existing `EnemyInfo` or adds the enemy to follower memory.
- The normal combat router then reacts through existing boss-under-attack support/protection logic.

Expected behavior:

- Rifleman/default followers can break passive hold into boss protection/support if a valid protection decision can be prepared.
- Marksman followers can react through their boss-under-attack/support scan, unless self-preservation, healing, or a stronger current fight wins.
- Because this is a fake boss-under-attack signal, it intentionally reuses existing protection/support decision rules instead of creating a separate "NeedHelp" movement mode.
- If no valid enemy can be found, the phrase does nothing and does not disturb current follower decisions.

## Shared Commitment Model

The new stabilization model is based on commitments. A commitment means "keep doing this unless a real interrupt happens", not "ignore combat".

Commitment types:

- `initialDecision`: one-shot opener prepared when combat starts.
- `committedGrenadeDecision`: active grenade throw sequence; stays latched until throw completes or is canceled for immediate danger.
- Regular follower grenade throws keep a hard `15m` minimum and a `40m` outer envelope, but the usable far limit is selected-grenade aware: impact grenades can use the full envelope, while timed grenades scale by fuse length so short `1.5s` fuses do not try far throws that longer `3s` to `3.5s` fuses can support. Direct visibility is not required, but the follower must have a known enemy position and the throw must pass friendly safety checks. Launcher suppression owns longer grenade-like pressure.
- `suppressionObjective`: ordered Rifleman suppression state; owns ordered suppress-fire setup and completion.
- `needSniperObjective`: ordered Marksman support state; owns ordered firing-position search and settle.
- `committedPushDecision`: push/search pressure chosen by `FollowerCombatPush`.
- `committedMovementDecision`: non-push movement chosen by a tactic.
- `committedCoverPoint`: selected cover point reused across movement and cover-fire checks.
- `committedPositionDecision`: arrival hold after reaching cover or a point.
- `committedHealCover`: selected safe/heal cover reused until healing can start or becomes invalid.

Shared rule: movement and cover commitments stabilize travel; arrival holders stabilize the moment after travel. Tactics decide which tactical reasons are allowed to break those commitments. Arrival holds only become cover holds when the bot is actually in or near that cover; plain path-end arrival falls back to a position hold so a stale remembered cover cannot invalidate the hold and immediately recommit another `runToCover`.

## Rifleman Router Order

Optional companion brains may supply an admitted commander advance to the shared Rifleman engagement calculation. This replaces individual aggression willingness and personal-sighting requirements only for a live, known, same-target directive; survival, weapon, navigation and firing safety remain owned by Core. Cache identity includes the live directive and cohesion state, so withdrawal is immediate. Engagement distance/pull use the valid companion commander when present, with the real human as fallback. Independent members retain commander cohesion while dropping human pull. Ordinary Riflemen have no commander callback. See [exUsec combat](../going-rogue/docs/ExUsec-Combat.md).

Rifleman/default combat currently routes in this order:

1. Refresh shooting-cover state and validate committed cover.
2. Immediate fight: dogfight and direct in-fight shooting, unless damage pressure should defer exposed fire into recovery.
3. Continue committed grenade throw.
4. Consume combat-start `initialDecision`.
5. Medical decision: heal, stim, or move to heal cover.
6. Recovery decision when exposed, under fire, or recently damaged.
7. Balanced Rifleman autonomous engagement/regroup precheck, or the legacy Protector boss-distance precheck; both defer while protected commitments are active.
8. Continue committed arrival hold.
9. Continue committed push.
10. Continue committed non-push movement.
11. Continue committed cover movement/fire setup.
12. Repeat the Balanced engagement/regroup arbitration, or Protector boss-distance check, after commitments are checked.
13. Protector-only legacy low-aggression regroup. Balanced Rifleman aggression is already represented by the centralized arbitration.
14. Combat `HoldPosition` local support: a bounded behind/lateral firing-position move if the follower can improve its angle without advancing toward the enemy.
15. Boss-under-attack protection.
16. Ally support, but only if a valid support decision can be prepared.
17. Autonomous suppression.
18. New grenade activation.
19. Ordered push.
20. Visible enemy handling.
21. Generic advance/push.
22. Cover hold, fallback shoot, suppress, or boss hold.

Explicit command objectives sit above this tactic router in `FollowerCombatLogicBase`:

- explicit regroup can switch to regroup objective
- explicit Rifleman suppression can switch to suppression objective
- explicit Need Sniper can switch to NeedSniper objective for Marksman
- explicit push switches into the ordered-push objective
- NeedHelp does not switch objectives directly; it marks boss-under-attack and lets each active tactic's protection/support branch respond.

Important policy:

- Balanced Riflemen do not treat crossing the boss-distance threshold as a sufficient reason to regroup. One cached autonomous-engagement evaluation compares effective aggression with enemy route distance, enemy threat, and how much the engagement would pull the follower farther from the player. A passed engagement remains eligible even beyond the ordinary regroup trigger; a failed evaluation regroups only when the follower is outside that trigger, otherwise it holds/reassesses locally.
- The arbitration never ends an active move-to-cover, push, search, shoot, suppression, retreat, heal, or other protected action. Those actions finish through their own end contracts; an accepted push is latched until its existing hard interrupt or completion rather than being rescored while moving. Once the regroup objective is active, reaching its boss-distance completion envelope ends regroup-owned movement and enters the arrival settle phase. Leaving regroup clears only the `GoToSomePointData` destination still matching that objective's local target. Ordered pushes remain distance-independent.
- A failed Balanced engagement evaluation and the legacy autonomous boss-distance paths still defer briefly after recent personal contact so a follower can finish or stabilize a local fight before retreating to the boss.
- Explicit regroup breaks ordered push; explicit push refreshes/restarts the ordered-push objective for the current target.
- Explicit suppression is objective-owned and does not live as a Default-local router branch.
- Ally support does not break a hold unless the support decision can be prepared first.
- Hold breakers prepare the next action when possible, so the router does not break into a branch that cannot actually execute.

## Push Model

`FollowerCombatPush` owns push decisions and push commitment lifecycle.

Default and marksman can ask push code for a pressure plan, but they still keep tactic-specific policy:

- Default push means assault pressure toward the enemy, an approach cover, or a search point.
- Marksman push support means finding a better shooting/support position, not rushing like default.
- Rifleman push support uses the same push event but keeps Rifleman policy: eligible nearby helpers support from cover or a nearby firing point and avoid duplicating the active pusher's destination.
- Push events are globally locked: one emitter owns the active push event, helpers cannot emit their own push while that event is active, and a short cooldown prevents emit/release/emit chains.
- Auto-push registers the first committed push target as an `AutoPush` mission. Temporary threats can pause the push and take `GoalEnemy`, but they do not overwrite that mission; when the temporary target clears, the original push target is restored if still alive.
- Against marksman enemies, push does not manufacture a fake hold if no valid firing-position push exists. It returns no push decision and lets the tactic continue routing.
- Ordered push is allowed to reach a pressure/firing point and hold it briefly through the shared committed-position hold, so unreachable marksman-style contacts become "fight from here and rescan" instead of repeated adjacent point selection.
- A push cover that produces no mover path for `1.25s`, makes no progress for the ordinary stall window, or has already completed its arrival hold is temporarily excluded for that same enemy geometry. The exclusion is an ID lookup during the existing cover pass, is bounded to eight covers for ten seconds, and releases early when the target changes or its anchor moves at least four meters. Recovery/heal cover selection does not consume this push-only exclusion.
- The legacy Protector/Marksman boss-leashed bounded search does not emit another cover movement when the selected shooting cover is already inside the shared two-meter arrival-hold envelope. Balanced Rifleman search is authorized by the centralized engagement evaluation instead.

Committed push breaks for:

- missing/dead mission enemy that cannot be restored from retention or target commitment
- enemy identity change, unless the new goal is an accepted temporary target that pauses the mission
- stable visible/shootable contact when the push action cannot safely keep moving and firing
- under-fire/recent-hit pressure
- explicit non-push command override
- run-to-enemy when sprint is impossible or the bot is not actually sprinting
- unseen push/search routes that become urban NavMesh detours away from the boss

Push enemy retention is refreshed during committed push so a contact/order push does not forget the enemy mid-route.

Balanced automatic unseen search uses the same engagement evaluation as combat start, ordinary advance, and hold breaks. The old requirement that both follower and enemy anchor remain inside `regroup trigger + 12m` does not apply to Riflemen because it made the distance-scaled search allowance largely unreachable. Protector/Marksman retain their existing boss-leashed bounded-search behavior until their own policies are redesigned. Ordered pushes remain command-owned. Urban route protection is still applied while selecting cover on Streets and Ground Zero: a candidate whose NavMesh route is a major detour compared with the direct route to that same candidate is rejected before commitment.

Memory-only automatic search has a stricter target contract than ordinary personal-contact search. It commits a credible personal/shared last-known position rather than the hidden target's live `CurrPosition`, walks without delegating target mutation to vanilla search, and refreshes only when the same enemy receives a newer real group sighting at a meaningfully different position. When SAIN is installed, the exact same retained, known, living SAIN goal may supply a missing EFT last-known point; this fallback is identity-gated and cannot grant vision or fire permission. Distant or positionless memory reports retain the bounded hold/regroup fallback instead of creating a blind route.

## Movement And Arrival Holds

Non-push movement commitments are shared in `FollowerCombatCommon`.

Movement commitment is used for travel actions such as:

- `runToCover`
- `goToPoint`
- `goToPointTactical`
- `attackMoving`
- `attackMovingWithSuppress`
- `attackRetreat`
- `runToEnemy` / `goToEnemy` when not owned by push

Movement breaks for:

- under fire or recent hit
- visible shootable contact
- close visible contact
- boss-under-attack when the movement is not itself the selected `protectBoss*` response and is not protected by active push/help policy
- arrival at the destination
- sprint impossibility for `runToEnemy`

The synthetic `moveToHealPoint.attackRetreat` escape is the pressure exception: normal visibility, incoming fire, and recent damage keep the committed point active while the retreat action continuously owns threat-facing independently of forward/backward/side path steering. Its moving-fire overlay takes safe direct shots or tightly gated recent-contact suppression. Explosive danger and true point-blank contact can still force an immediate survival handoff.

Recent incoming-fire suppression records the player source when EFT provides one. A temporary `GoalEnemy` or visibility gap does not interrupt fire while that source remains alive, but a known source dying or despawning immediately invalidates fire permission and releases the trigger. The recovery movement may still finish from the remaining threat evidence; source life gates shooting, not the committed escape route. Unknown-source evidence retains only its existing short timeout.

When a movement action reaches cover or a point, common end logic arms a committed holder. The holder returns `holdPosition` for a short think window so the bot does not immediately reselect the same cover or churn into another travel action.

Arrival holders break for:

- explicit push order
- recent hit/damage
- under fire only when the follower is not actually in cover
- settled boss-under-attack support
- settled ally support when a valid support action can be prepared
- real enemy contact
- boss-distance regroup only when the hold reason is not protected
- timer expiry

If the follower is in cover and only under fire, the hold is extended instead of ended. Suppression against valid cover is treated as a reason to stay down, rescan, and look toward recent incoming-fire points, not as proof that the cover failed.

Hold-facing in Realistic tracking uses the same eligible reported contact as pursuit, including native hearing reports. It does not expire that look solely because the short attack-movement steering freshness window elapsed. Visible enemies retain visible-body targeting; expired/searched/dead contacts and already-visited remembered points cannot regain hold-facing without new evidence. Command looks, target handoff and urgent threat priorities remain above this look. This changes orientation only, preserving arrival-hold duration, posture and permission to fire.

Knight and Big Pipe face their route during marked `.walkToPoint` and `.runToPoint` approaches only when the current target has no personal contact record. A shared report alone can guide movement. Once `Enemy.HasPersonalContactRecord` is true, EFT controls facing even after sight is lost, so a follower can watch the last sighting while moving diagonally. Active door handling also retains native facing. The correction runs after the native movement update and leaves other point actions, destinations, sprint decisions and arrival holds unchanged. See [point-movement facing validation](validation/Combat-Point-Facing.md).

Recorded examples and qualification are in hold-facing validation (historical notes retained in Git).

## Cover Contract

Core splits existing contact advance into a non-publishing `TryPlanContactAdvanceDecision` and explicit `CommitContactAdvancePoint`; ordinary callers retain the same create-and-publish wrapper. Optional companion hold handoffs can therefore prepare a successor before releasing existing commitments. The planner retains known-contact admission, projected 20m steps, standoff, floor, complete-path and teammate fire-lane gates; it does not grant sight or permission to fire.

Core also supplies `TryPlanCombatFollowDecision` for optional companion squad-search policies. This only plans a bounded, complete-path movement point behind an allied leader using admitted enemy memory; it never grants personal sight, shot permission or a firing position. Both this planner and short contact-advance planning require physical floor support within half a meter of the sampled destination, using the native player-collision mask, ignoring triggers and rejecting steep faces. A complete NavMesh path alone does not establish physical support. Going Rogue owns its [Knight/Pipe group-search policy](../going-rogue/docs/BigPipe-Combat.md#joining-knights-search).

Marksman accepts an optional companion support owner without a typed addon dependency. With that callback installed, generic ally/push support cannot choose a competing fight; urgent work, current commitments and existing player-help handling retain precedence. A bounded no-action hold can expire into fresh companion planning. An optional active-support signal permits this planning despite automatic player-distance regroup; explicit Regroup remains authoritative. Ordinary Marksmen retain their existing support and distance policies. Going Rogue owns [Birdeye's hierarchy](../going-rogue/docs/BirdEye-Combat.md#team-engagement).

Companion support resolves only the actor's existing tracked enemies. After a valid movement plan, `TryCommitCompanionSupportPoint` checks contact eligibility, known position and mission ownership, attempts the normal scoped goal setter without clearing memory, and publishes the destination only if that setter accepted the exact enemy. This transaction never grants visibility, personal contact or firing permission. Rejected target changes retain the previous goal and movement.

[Self-Determination](Self-Determination.md) supplies shared combat dependence, ordinary player-separation/cover weighting and automatic regroup calibration independently of Aggression. Automatic regroup and Cover Me capture their completion envelope on activation; explicit normal/tight orders retain their own distances. Productive commitments, medical arrival and real shot safety retain the lifecycle below.

Cover is a shared lifecycle, not tactic-local geometry.

Cover lifecycle:

1. Select a candidate cover.
2. Commit that cover.
3. Move to the committed cover.
4. Detect arrival using EFT cover state, committed-cover proximity, or a go-to-point arrival that still matches the exact committed destination. Cover arrival, arrival-hold proximity, and committed-cover retention share the same two-meter distance check. A stale `GoToSomePointData.IsCome()` or merely assigned cover id cannot complete another cover-bound action.
5. Arm an arrival hold.
6. During hold, scan for immediate fire, damage pressure, suppression direction, support, protection, and regroup.
7. Keep holding if nothing stronger wins.

Cover selection is planner-owned and performance-bounded:

- `Covers.GetCoverPoints(...)` supplies one broad local candidate pool for a follower's combat evaluation frame.
- `FollowerCombatCommon` reuses that pool across later decision branches, including an empty result, instead of enumerating EFT cover again in the same frame.
- Navigation distance is memoized per candidate for the frame; intent-specific selectors rank the retained candidates for shooting, advance, retreat/heal, support, or bossward movement.
- Threat-relative safe-cover selectors test hard geometry first with deterministic standing chest and head rays against EFT's high-poly/terrain mask. Foliage never counts as hard cover, and the blocking geometry must be within 3m of the candidate so a distant wall elsewhere on the threat lane cannot validate an exposed point.
- Hard-cover results are cached for one second while the threat and cover stay in the same local area, and each follower may run at most eight new collision probes in one frame. If no hard candidate survives, ordinary recovery/boss movement may reuse a weak candidate from the same pool; it does not enumerate cover again.
- Recovery retreat ranking excludes the existing temporarily blocked cover. If the best candidate's route is unsafe, it excludes that candidate for this scan and tries another from the same cached pool, testing at most four ranked candidates before falling back. Rejected candidates never publish native cover memory. Ordinary non-recovery ranking and the existing final route/claim/arrival checks remain in force.
- Medical cover is the strict exception: a heal retreat may commit only hard threat-relative cover. It falls through to the existing hidden-point or no-safe-retreat handling instead of treating foliage or another weak point as safe enough to heal.
- On Streets and Ground Zero only, the same cached navigation distance rejects a cover candidate when reaching that cover would require a major building-scale detour relative to the direct distance to that cover.
- `GetClosestCoverPoint(...)` remains a convenience API outside this combat evaluation path; core combat does not use it as its final tactical selector.
- Cover-affined actions execute the committed cover or explicit point. `attackMoving` must not run its own vanilla `TryPointGetting` search and overwrite the planner's destination.

Cover intent matters:

- Shooting cover can stand up if a standing-height shot lane exists.
- Safe/retreat cover should not force standing fire unless a real lane is verified.
- Cover move actions should not keep running after proximity/arrival says the destination was reached.
- Weak retreat fallback is tagged as `retreatWeakCover` (and no-enemy fallback as `recovery.noEnemyThreatCover.weak`). Battle snapshots include the selected EFT cover type, cover level, defence level, danger coefficient, hide level, and wall direction so weak selections can be verified from the recorder.

## Grenades

A final release veto preserves the grenade item and queues follower-local recovery for the exact vetoed high-throw operation. On a later follower update (after 0.2 s), the native `OnDropFinishedAction` completes that operation without re-running grenade spawning. Native `EndAll` releases throw ownership. Recovery lets the previous-weapon transition settle, then makes at most one main-weapon request. Polls are limited to 0.25 s within a five-second window; different hands/operations, medical ownership, death and expiry prevent interference. Core and addon followers share this cleanup. A blocked release never starts a successful-throw cooldown.

The optional SAIN tactics use native grenade planning with the shared follower toggle, cooldowns and release safety; see [addon grenade throwing](../addon/docs/Combat.md#grenade-throwing). The committed planner below describes Core combat.

Grenade use is now an explicit committed branch.

New grenade activation is checked after support/protection and before push. Once a grenade starts, the committed grenade decision moves near the top of routing so out-of-bounds, push, or cover replanning cannot cancel it accidentally.

Grenade activation requires:

- grenade config enabled
- valid combat enemy with a known position/person
- distance at least 15m, with the far limit decided from the selected grenade's timer/fuse up to the 40m outer envelope
- no active bot request or medical use
- safe throw position: the follower must be settled in cover that hides from the target, rather than using `cannot shoot` alone as permission to throw
- cooldown reservation
- not dogfighting, under fire, recently hit, or in a fresh first-seen window
- not already holding a reliable immediate-fire lane
- boss/followers not too close to the target

Committed grenade can still cancel if the throw becomes unsafe before release, the current throw arc no longer validates from the live weapon-root origin, combat enemy disappears before release, the grenade controller disappears, or the sequence times out. Regular grenade accepts and rejects are recorded as `grenadeEvent` entries so battle records can distinguish distance, timer/fuse, pressure, cover, cooldown, controller, and trajectory failures.

Cooldown is tied to physical grenade creation, not decision initialization or the later animation-completion callback. The explicit runtime gate allows the chosen grenade action to attempt the throw, but `DoThrow` still respects follower individual and group cooldowns so one suppress-grenade action cannot chain multiple throws.

The shared final veto runs at `Player.BaseGrenadeHandsController.ThrowGrenade`, before inventory consumption and grenade creation. It checks current boss/follower positions against the planned impact's existing 8 m exclusion radius and retains thrower/trajectory safety. Revoked permission, missing throw data, a stale hands controller or a duplicate release also blocks. A veto leaves the executing animation to finish through its normal callback and restore the weapon; it consumes no grenade and starts no successful-throw cooldown. `CreateAndRegisterGrenade` records successful release and its planned target. This boundary protects Core and addon followers without altering ordinary bots or human throws. The later `BotGrenadeController.CG_method_11` callback only completes native cleanup; it cannot veto an already-spawned grenade.

## Post-Combat Linger

The temporary Core `nullEnemy` hold remains stable even outside cover while combat readiness has not yet released the layer. Missing enemy/cover alone cannot end and recreate it every frame. Renewed goals, incoming-fire/recent-damage pressure, explicit combat orders and existing hold expiry still interrupt; the layer retains normal medical/linger/patrol handoff ownership.

Core combat uses a dedicated `CombatPostCombatLingerAction` for the three-second handoff after the last valid enemy disappears. `linger` is no longer executed through the shared vanilla `HoldPosition` node, so post-combat presentation cannot inherit its no-enemy prone policy, reload policy, fire overlay, or enemy-facing hold selection.

- Entry stops inherited movement, sprint, and firearm use, then preserves the live horizontal look direction and current non-prone pose for a short randomized `0.35-0.6s` transition.
- Each linger samples its presentation once in `Start()`: standing (`1.0`), half stance (`0.5`), or full crouch (`0.0`), plus one left/right horizontal glance `35-75` degrees from the inherited look direction. These values are held for the action; they are not rerolled per update.
- Pose level `0.0` is crouch, not prone. The dedicated action never requests prone. If the preceding combat action legitimately ended prone, linger repeatedly requests EFT's normal get-up transition and applies the sampled stance after the bot is no longer prone.
- Peaceful follow, patrol, and Hold retry the native get-up transition and release lingering aim down sights when safe after handoff. Aim recovery waits for reloads and weapon changes to finish and preserves deliberate patrol watch actions during their timed stop. Hold resumes its ordered stance in place.
- Renewed combat, pending medical work, force release, and ordinary request-layer command handoff retain their existing layer-level priority and can end linger immediately. The presentation action does not own those lifecycle decisions.
- Post-combat `EPhraseTrigger.Clear` is squad-scoped. `pitAIBossPlayer` tracks which followers participated in the combat episode and waits until the last tracked core combat layer releases through normal `lingerExpired`. It then performs one `35%` roll for the squad, chooses one living/non-busy participant, and calls `TrySay(Clear, true)` so at most one follower is selected and EFT's group delay remains a second safeguard.
- Vanilla and external-SAIN automatic `Clear`/lost-visual requests remain muted. The selected speaker receives a short owner-specific `Clear` permit that survives the `BotTalk` query path and is consumed at actual `Player.Say` output. General speech compatibility with external SAIN remains core-owned; the same permit applies through the core SAIN speech hook.
- Autonomous `OnFirstContact` / `OnRepeatedContact` requests use a separate anti-flicker confirmation: the first request records the selected enemy and phrase, waits one second without restarting that timer on repeated requests, and speaks only if the same living `GoalEnemy` is still retained. The confirmed call bypasses only the follower's ordinary speech cooldown, still reserves EFT's group phrase delay, and does not override player-issued Contact / Over There suppression.

## Healing And Stims

`medicalRetryHold` is the shared Core pause after a healing attempt cannot yet produce a safe successor; it is not a treatment action. Rifleman and Marksman have dedicated end handlers, and Going Rogue Knight uses the same recovery helper. Each evaluation probes the medical provider at most once when a retry is due or treatment is already active. Active treatment and reached safe medical cover retain ownership. A failed due retry while exposed may select committed recovery cover or Core's bounded no-cover fallback even after immediate incoming-fire pressure fades. The due flag is captured before the provider can rearm its cooldown; otherwise a failed search could repeatedly postpone relocation. Treatment admission, native controllers and actual medical progress remain separate gates. The SAIN addon uses its own native SAIN medical decisions and does not emit this Core hold reason.

Rifleman passive `bossHold`, `bossHoldOpen` and `coverHold` end checks also use that medical retry handler when treatment becomes pending or active. Native completion can briefly clear pending work before another body part qualifies; the resulting passive hold must reconsider medicine before its advance-retry gate can retain it. The handler prepares the medical/recovery successor before releasing the hold and preserves existing retry cooldowns and safe-treatment ownership. Specialized arrival, recovery, reload and weapon-preparation holds keep their own end handlers. This does not change shooting-cover selection or autonomous advance policy.

First-aid HP attempts share follower-local, per-part failure tracking across native `BotFirstAid.ApplyToSelf` and manual top-offs. When actual use ends without at least 0.5 HP improvement on its target, the first failed attempt waits three seconds and the second waits thirty seconds. Continuing HP loss or spent supplies cannot rearm that budget. Other damaged parts remain eligible; living goal enemies and treatable bleeding/fractures retain emergency priority. This does not cancel an active treatment. The existing watchdog now counts HP/max-HP increases and completion signals as progress; decreasing HP/maxima and newly advertised work are not successful recovery.

When a follower's treatment stops their last active bleed, Core also restores the outstanding HP lost to light and heavy bleeding across their living body parts. Actual HP changes track that loss, and HP already restored by another source reduces it. The item pays its normal native cost. Direct damage, destroyed parts and fractures still require their own treatment. An interrupted application that leaves bleeding active grants no extra healing.

Emergency blacked-part restoration waits while any native bleeding effect remains. Native first aid can stop bleeding on a blacked limb before the next bleed tick can undo the recovery. With a usable surgery kit, medical refresh and the timed post-combat finish leave destroyed stomach and limb targets for native surgery. Without a usable kit, the existing emergency restoration to 1 HP and its maximum-HP penalty still apply. `tests/Verify-FollowerSurgeryNormalization.ps1` exercises the production restoration gate.

Followers are immune to ordinary and lethal intoxication through follower-only guards on EFT's `ActiveHealthController.DoIntoxication` and `DoLethalIntoxication`. Native environmental and stimulant toxin dispatch enters those methods, so blocked poison never creates a health effect or starts ongoing toxin damage. Player and ordinary-bot poisoning remains native; dismissal immediately restores normal admission. Recruitment removes every inherited ordinary/lethal poison instance, including effects on non-default body parts, without changing HP, other effects, bot roles or shared settings. No per-frame poison polling is added.

Antidote-directed treatment and its completion/retry state have been removed from Core combat, peaceful patrol and the addon. Follower-native `FindMeds` and final `TryApply` selection skip injectors advertising a positive-chance `Antidote` buff, including items cached before recruitment. Both reuse EFT's slot-filtered medicine list; unrelated stims keep their native order and availability, and no extra inventory search runs. Shared pain/health stim selection also excludes these injectors. Carried antidotes are retained. `tests/Verify-FollowerPoisonImmunity.ps1` executes the production admission/filter hooks with native poisoning/selection methods and verifies compile-reference/installed toxin entry points; this does not establish live Unity healing behavior.

Debug peaceful inventory observations now also read limb HP/maxima, poison effects, pending/active antidote buffs, actual hands, current stim/first-aid targets and carried medicine resources. These use the existing five-second observation and lazy recording gate; they do not evaluate medical providers or start treatment.

Medical decisions are shared in `FollowerCombatCommon`. Effect-based stim selection and pain-need predicates live in `FollowerStimulatorPolicy`, reused by the optional addon; each brain retains its own treatment timing and safety.

EFT schedules a 30-second first-aid timeout on each start. For followers the callback is scoped to that attempt, so a completed or superseded dose cannot return the weapon during another first-aid dose or surgery. The current active attempt retains its native timeout.

EFT marks first aid and surgery active before drawing the medical item. A rejected draw releases that attempt's flags and permits a retry after a short delay. If the callback is lost, recovery requires 1.5 seconds with no pending or executing hands transition and no matching item in the hands or running medical effect. Late draw and completion callbacks from replaced attempts cannot change the new attempt. Real procedures and hands transitions retain the existing tactical interruption and watchdog rules.

When treatment starts under Core combat ownership, enemy loss cannot hand the actor to peaceful patrol while native first aid, surgery or injector use is still active. This applies to all Core tactics and the Going Rogue drivers. Active use takes precedence over linger expiry and the seven-/twenty-second pending-work windows, including a window that previously expired. Those windows still bound unstarted or stale pending work. Completion, explicit cancellation, tactical action-end safety and the existing progress watchdog retain ownership; death, dismissal and explicit lifecycle release still release the layer. The SAIN addon independently preserves native treatment through its existing combat handoff.

Current behavior:

- Emergency healing can move to committed heal cover.
- Heal cover is reused instead of repeatedly selecting new cover.
- Heal action and stim action have timeout exits.
- Black limb pain during combat can prefer painkiller/stim use when available.
- Badly injured state can use health-support stims when available.
- Heal completion refreshes movement penalties from actual destroyed/fractured leg state without restoring full max health. Cancellation or HP recovery cannot clear an untreated fracture's movement penalty; native treatment or the explicit heal key must cure it.
- The explicit force-heal hotkey finishes actual medical hands, cancels medicine and clears follower watchdog, post-combat, top-off and per-part retry state. It removes negative effects and every poison instance before restoring HP/black limbs and movement. Native weapon-return/hide callbacks retain ownership; the key no longer runs broad fast-forward/inventory-event deletion against the resulting weapon transition. A lost cancelled callback is reconciled only after actual medical hands and active/pending controllers have released ownership. New treatments remain untouched. The key consumes no supplies and applies no emergency-surgery maximum-health penalty; existing reduced maxima are retained. Automatic HP/bleeding recovery retains its separate behavior.
- First-aid refresh corrects vanilla med selection for active bleeding: if the selected med advertises bleed treatment but lacks enough remaining resource for the bleed-removal cost, followers prefer another usable med instead of looping the depleted one.
- Follower-only first-aid selection adds fracture work after native bleeding/low-HP selection has no target, including fractures on full-HP limbs. It preserves native part order and selects an owned applicable item from EFT's slot-filtered medicine cache whose advertised fracture-removal cost can be paid (including an exactly sufficient Grizzly). Fracture-only medical items are eligible too. No carried treatment means no advertised fracture work. Selection does not cure effects or spend resources; native first-aid timing, medical permission, safety and application own execution and item costs. Core combat/patrol's existing one-second medical refresh also recognizes fractured limbs while health status is Healthy. Shared EFT first aid serves both Core and addon followers; ordinary bots retain native selection. The hook adds no inventory discovery or geometry queries.
- Shared follower medicine hooks apply to Core tactics and addon followers through EFT's native medical controllers. Cancelling an active first-aid, surgery or stim procedure marks only the matching in-hands medical operation failed/finished before native cancellation returns to the weapon; its existing hide/use callback clears medical ownership. Already finished, unrelated, idle and non-follower procedures retain native behavior. The progress-aware watchdog remains the fallback for missing operations/callbacks.
- Native first-aid selection admits living follower body parts below 5% health by lowering only its minimum threshold to zero. Zero-health parts remain ineligible for first aid; item applicability, upper treatment threshold, cooldowns and tactical safety remain native. The previous artificial 6% limb/stomach health floor is removed; existing emergency surgery recovery and impossible-health clamping remain. Surgery selection skips head/chest when either would block a destroyed stomach/limb, preserving the native part order and leaving the parts array untouched. These narrow fixes were informed by [Bot Healing Fixes](https://github.com/ozen-m/SPT-BotHealingFixes/tree/87bd68d14bab24d7d13e1c7b74a214e642fbab07); no external healing plugin or replacement asynchronous executor is required. `tests/Verify-FollowerMedicine.ps1` exercises the production hooks against native EFT selection, cancellation and medical-hide methods; Unity item transitions still need raid qualification.
- Peaceful manual first-aid top-off no longer requires a preceding combat episode. Outside post-combat full recovery, a non-destroyed head/chest below 95% or other part below 90% qualifies when at least 2 HP is missing. Head/chest take priority, then lowest normalized health; the selected treatment uses real medical supplies and native item applicability/cooldowns. Small residual damage does not repeatedly stop following. `FollowerFirstAidTopOffPolicy` bounds each part to two consecutive manual attempts without more than 0.5 HP gain, with a three-second stationary retry wait after the first failure. A failed part reopens only after more than 1 HP of new damage, more than 0.5 HP of recovery, or more than 1 HP of added accessible medical resource; elapsed time and resource consumption alone cannot rearm it. Blocked parts do not prevent treating other eligible parts. Per-player weak state reuses its medical buffer and caches selection/empty results for half a second; healthy patrol never enumerates inventory. Living goals/visible threats, bleeding, surgery, native med permission, reload/grenade work and active medical use retain their gates. This does not arm post-combat force restoration or change combat medical thresholds; Core and ready addon followers share this patrol path.
- Out of combat, patrol healing looks for a nearby cover point once before starting `HealAction`, then uses the same sprinting `runToHeal` cover action as combat healing. If no valid cover is found within 60m, healing can fall back to the current position. The cover search result is kept for the whole post-combat recovery sequence, including multiple first-aid/surgery actions, so patrol does not re-search or move to a different cover between med uses. Followers say `StartHeal` once per patrol heal sequence: when they start moving to found cover, or when they start healing if no cover movement is available.
- Between out-of-combat med uses, patrol treats `FirstAid.Damaged + HaveSmth2Use`, pending surgery, and recoverable top-off work as predicted future healing even while vanilla's `HEAL_DELAY_SEC` makes `Have2Do`/`ShallStartUse()` temporarily false. A completed `HealAction` ends normally, then a stationary `PatrolHealWaitAction` owns the cooldown until a fresh heal node can actually start; `FollowAction` only resumes after no treatable medical work remains. If the post-combat sequence cannot restart or finish within its bounded recovery window, the existing force-heal path clears the stuck medical state instead of holding patrol forever.
- A combat `healIdleTimedOut` result preserves its retry cooldown after enemy loss instead of immediately selecting the same inactive heal node again. Post-enemy combat-layer medical retention is also one-shot per activation: a stale EFT `Have2Do`/`HaveWork` flag cannot restart the retention window after its timeout.
- Patrol preserves ownership only while a medical item is actually in use. A stale `HealAction` or BigBrain `heal` result with no active medical use must pass through normal enemy, command, and post-combat readiness checks so it cannot block combat or squad commands indefinitely.
- During an ordered push, pending medical work that is temporarily retry-blocked keeps one stable hold decision until the retry becomes available. It can still break immediately for a point-blank self-defense threat instead of ending and recreating the same hold every frame.
- Ordered-push arrival holds use the same committed-position lifecycle for tactical firing points and recovery cover. They remain stable until their exact commitment expires or a real medical/immediate-threat interrupt is ready, rather than falling through the generic unsupported-action end path.
- Post-combat full recovery uses vanilla first-aid/surgery plus the manual first-aid top-off path during a bounded recovery window. The first executing `HealAction.Update()` after recovery is armed starts a 12 second timer, including when BigBrain reuses the combat heal action without calling `Start()`; repeated handoff notifications preserve that timer; during that window top-off can keep starting med animations for damaged limbs. Once the timer elapses, patrol stops starting new top-off actions, waits until medical use has ended and the main weapon is selected and ready, force-restores health through the shared HP/bleeding recovery path without the hotkey's negative-effect reset, clears the post-combat flag, and resumes movement.
- On the core path, a follower whose own combat has ended remains eligible for patrol ownership while personal/group/squadmate readiness blocks normal following. Patrol selects `postCombatWait`, an explicit stationary action preserving pose/look, until the existing readiness checks pass. Live goal/visible-enemy and request-command priority gates remain in force, committed patrol medical cover/treatment and active medical use can finish, and the optional addon retains its existing readiness gate.
- Idle patrol `HealAction` and `healCooldownWait` share the same 20 second fallback budget. Rechecking an advertised treatment cannot renew that budget. Active medical/stimulator use is never cancelled by this idle timeout; the separate progress-aware medical watchdog owns stuck procedures.
- Release builds emit bounded `[PostCombat]` diagnostics for stationary post-combat waits with no active medical use: first after 15 seconds, at most four entries spaced 30 seconds apart until movement/use resumes. Entries include readiness cause, actual layer/action, EFT and SAIN goal identity, recovery timer, medical flags, hands interaction, weapon readiness and mover pause. Diagnostics do not reset behavior and do not require the battle recorder.
- Debug battle snapshots continue outside combat only while post-combat full healing or an active follower command is present. These bounded snapshots include the live BigBrain layer/node/last result and the post-combat full-heal flag, allowing medical handoff and command starvation to be diagnosed without enabling continuous out-of-combat recording.
- Post-combat patrol, command enemy recognition, and manual first-aid top-off use the same living-enemy check as shared combat readiness. A stale dead `GoalEnemy` (`HaveEnemy` only means the reference exists), a removed player, or a dead entry with `IsVisible` still set cannot block these handoffs. Living threats, actual medical use, squad combat readiness, and command ownership retain their existing gates. This prevents BigBrain retaining the last linger/heal node when combat has released but patrol rejects the dead target.
- If post-combat linger releases the core combat-active marker but BigBrain retains the same physical layer through the handoff, a valid enemy returning before `Stop()` / `Start()` must make `GetNextAction()` rearm the shared combat activation state before selecting its decision. This cancels the premature post-combat heal sequence, restores combat/patrol ownership, resets and starts fresh combat logic, and records a matching new combat episode instead of fighting while reported out of combat.
- When retreating to heal but sprint/mobility is poor, a usable medical route takes priority over stationary fire/suppression. Recent contact first gets one shared heal-cover/hide-point search; the committed retreat uses the moving-fire overlay, and in-place fire/suppression remains a fallback only when no usable medical destination exists. Medical suppression uses the same shared recent-contact eligibility window as the suppress action and its end conditions.
- A selected, still-valid heal-cover/hide-point route is continued before heal-start retry cooldowns or contact-fire fallbacks. Minor first-aid deferral cannot discard that commitment after movement has started. Close visible contact during `runToHeal` retains the exact medical destination and prepares `moveToHeal.retreatSuppress` before ending the run, rather than dropping into ordinary recovery. Arrival, invalid destinations, real movement stalls, and the existing point-blank self-defense gates still apply; rejected shots never require a replacement movement decision.
- Core running and walking heal retreats release their medical destination with `healRetreatThreatCleared` when the goal is no longer living and incoming-fire/recent-hit/damage/threat pressure has cleared. The existing two-second recent-hit window and immediate explosive danger still protect the retreat. Normal medical selection can then begin treatment in place without waiting for the four-second movement-stall timeout; living goals, treatment retry delays and native medical ownership remain unchanged. `tests/Verify-CombatHealHandoff.ps1` exercises the production retreat and missing-enemy hold boundaries.
- A synthetic heal hide point uses one committed `moveToHealPoint.attackRetreat` action. The follower keeps moving to that exact point under ordinary visibility/fire pressure, keeps its weapon/threat facing locked after every path-steering update, and uses the shared moving-fire overlay for safe direct shots or recent-contact suppression; it does not end and recreate a plain `goToPoint` every time the enemy becomes shootable.
- Objective end routing classifies medical decisions from both `Action` and `Reason`. Generic movement actions with `runToHeal`, `moveToHeal`, or `moveToHealPoint` reasons and threat-facing `healRetreat*` fire/suppression fallbacks remain medical work and must reach their shared end checks before regroup, push, or combat-release logic can end them.
- Heal-cover arrival is distance/cover-id validated; a stale `GoToSomePointData.IsCome()` from an older destination cannot start `healInCover`. Active healing is cancelled when a visible enemy has a shootable lane, or when incoming-fire pressure catches the follower outside real cover.
- Medical-hands recovery watches controller, item, hands, pending-work, and health progress instead of cancelling every heal after one shared wall-clock timeout. A blocked combat-heal retry owns `medicalRetryHold` until it can transactionally hand off to healing or an appropriate fallback. Once the retry is due, default and marksman tactics attempt the medical successor before ordinary fire, danger recovery, or boss support; repeated `recovery.noCoverSuppress.*` decisions must not starve medical replanning. Autonomous engagement arbitration remains below those medical gates.

Heal-cover exception: arriving at heal cover hands off to healing instead of normal cover hold.

## Rifleman Combat Behavior

Rifleman/default tactic is built around two main objectives:

- stay in useful cover near the boss when there is no good attack opportunity
- push/search/pressure when enemy state and aggression justify it

Rifleman aggression:

- `50%` is the default balanced baseline.
- Weapon aggression overrides can multiply the saved/effective aggression at combat read time. Current list: SR-2M Veresk uses `0.6x`, so saved `50%` behaves as `30%` while that weapon is active.
- Balanced autonomous engagement uses `required aggression = route-distance requirement + threat adjustment + player-pull adjustment`. Its neutral route component is linear against the shared Core/addon `150m` reference: `20` at `30m`, `40` at `60m`, `60` at `90m`, `80` at `120m`, and `100` at `150m`. Threat then scales the final allowable route: `1.2x` for low threat, `1x` for ordinary threat and `0.75x` for high threat. Equivalently, the score uses `route / (150 * multiplier) * 100 + threat + playerPull`; it does not multiply aggression. Existing additive threat and player separation remain.
- Threat is independent of the aggression slider. It combines the enemy/follower equipment-power ratio, a combat-safe role multiplier, nearby living members of the target's known bot group, and the existing ammunition/armor push policy. One isolated enemy contributes `-5`; two contribute `+2`, three `+7`, and four or more `+12`. Equipment, role, group, and weapon adjustments are clamped to a combined `-12..+30` range. Extraction-only zero role weights are never interpreted as harmless in combat, and exposed marksmen receive a small threat premium.
- Shared distance threat classification gives dangerous roles (role multiplier above `1.1`), non-normal ammunition policy, or a positive combined threat score priority: these use `0.75x`. Otherwise a combined threat below `-2` uses `1.2x`; `-2..0` uses `1x`. Thus weak equipment cannot turn a boss into a low-threat range bonus. Enemy numbers and relative equipment feed the existing combined score. No extra cautious behavior or hard-gate bypass is introduced.
- Player pull compares the follower's current complete NavMesh route to the real player with the projected enemy-anchor-to-player route. Moving toward the player reduces the requirement by at most `8`; moving away adds a distance-sensitive penalty capped at `20`, with close enemies attenuating that penalty on its separate, unchanged `80m` weighting curve. `On Your Own` / combat-independent followers set this term to zero.
- Automatic engagement requires complete sampled NavMesh paths to the enemy and, outside combat-independent mode, for both player-distance comparisons. Missing/incomplete paths cannot authorize a blind push. The snapshot is cached for `0.5s` and invalidates early when target, positions, aggression, visibility/shootability, safety, or enemy-location reliability materially changes.
- The evaluation has three results: `Engage` authorizes the existing push/search planner, `Hold` keeps local pressure while inside the escort envelope, and `Regroup` activates the shared regroup objective after a failed score outside that envelope. Medical work, critical wounds, incoming fire/recent hits, unreliable memory-only locations, and severe ammunition/armor mismatch remain hard safety gates rather than score bonuses.
- Ammo penetration affects proactive automatic pushes against PMCs, raiders, bosses, and boss followers. Under `30` pen only allows proactive auto-push at very close range, unless it is early PMC gameplay around player level `22` or lower; bosses/raiders are always treated as high-level. High-capacity armor-wear setups can soften this from blocked to cautious only when the current ammo has at least `26` pen, high armor damage, and a drum-sized rifle/heavy-caliber magazine. `30-38` pen is normal until around player level `28`, then switches to cautious push style unless magazine capacity, caliber, and armor-damage score are high enough to plausibly wear armor down.
- High-capacity armor-wear logic is conservative: rifle/heavy calibers such as `5.45`, `5.56`, `7.62`, `.300`, `9x39`, and `.366` can benefit from `45+` round mags against PMCs and usually need `60+` against bosses/raiders; small calibers such as `9x19`, `9x21`, `4.6`, and `5.7` need much larger capacity and only normalize against PMCs, not bosses/raiders.
- Low-capacity weapons below the standard `30`-round rifle baseline can dampen proactive auto-push. Shotguns are handled by their close-range exception, and DMR/sniper-class weapons with a `20`-round magazine are not penalized for capacity, so their proactive push behavior is governed by ammo penetration and actual remaining ammo.
- Lower values bias toward boss-local cover, support, and regroup.
- `0%` suppresses proactive push/search pressure and is also the temporary behavior used by the combat `HoldPosition` command.
- Higher values allow farther and more frequent push/search/pressure decisions when threat checks allow them.

Default situational behavior:

- under damage/incoming-fire pressure, use one shared recovery predicate before both support selection and hold termination, then commit to one recovery maneuver before support, protection, regroup, or autonomous push can redirect the bot: sprint to credible cover within `12m` only when its route is screened from the enemy, otherwise move to the exact committed cover while facing and suppressing the threat; reject routes that cut through close enemy space or advance through an exposed fire lane
- sprint movement treats EFT's transient door status `0` as pending rather than as a closed-door veto, and only reports sprint engaged from the player's real movement context; if sprint never physically engages, recovery hands off to threat-facing moving fire
- moving/hold fire smooths the live enemy target across action changes and validates alignment against EFT's adjusted firearm fire-port vector rather than the perpendicular `WeaponRoot.forward` transform axis
- recovery movement ignores `bossUnderAttack` and boss-distance breaks until it reaches cover, becomes invalid/stalled, or a point-blank fight forces local self-defense; normal committed retreat movement recognizes physical/path arrival even when EFT's `IsInCover` flag is late
- recovery cover movement preserves its `recovery.*` commitment reason through arrival, so continuing threat awareness and a delayed/flickering EFT `IsInCover` flag cannot release the arrival hold and reselect the same already-reached cover
- if no credible cover exists, stand and fight a visible shootable enemy, otherwise suppress or threat-face in place for a `2.5s` commitment before retrying cover instead of ending and reselecting every frame
- exposed Rifleman `shootFromPlace`, including ordered-push fire, uses one shared narrow return-fire lease against a visible, shootable enemy beyond `8m`: a follower that has not returned fire gets `0.55s`, one that has fired gets `0.9s`, and actual new damage can trigger recovery immediately even when EFT's enemy-looking flag is false. Without fresh damage, the enemy-looking requirement remains. Recovery performs one hard-cover pass over the map profile's full combat-cover radius and requires the destination to increase distance from the enemy, without also requiring a firing lane there. Its movement action is sampled once and then committed: at `15m` NavMesh distance or less it uses threat-facing `attackRetreat`, at `35m` or more it uses `runToCover` when sprint is available, and between those distances a smooth curve gradually increases the sprint chance instead of imposing a hard cutoff. The stationary action ends only after that exact successor is prepared for the next decision pass. If the maximum-radius pass finds nothing, the follower keeps aggressive `shootFromPlace` fire and does not scan again until new damage or at least `3m` of follower/enemy displacement changes the geometry.
- a threat-facing no-cover hold preserves that anti-churn commitment while pressure is unchanged, but a different active enemy or actual new hit after the hold began interrupts it once for fresh cover/fight selection; if that scan still finds nothing, the next hold captures the new evidence baseline and remains committed instead of repeatedly reacting to persistent under-fire/recent-damage flags
- if vanilla clears `GoalEnemy` between clustered contacts while recent incoming-fire awareness remains, keep the core combat layer active, select hidden lateral/backward cover from the existing per-frame candidate pool, and use committed `attackMovingWithSuppress`; do not fall into crouched post-combat linger in the open. Candidate eligibility requires a complete NavMesh route no longer than the recovery search envelope (`50m`), so apparent nearby cover across walls or other long detours cannot pull the follower far out of position. The same candidate pass also rejects a destination that would move materially closer than `12m` to one of at most four living same-floor enemies sensed by the group in the last four seconds. Those frozen memory positions are safety vetoes only: they never promote a target, grant sight, aim, or authorize fire.
- a memory-only contact cannot create an autonomous push mission or direct `runToEnemy` / `goToEnemy` advance, but it can use cautious cover/simple-search movement to investigate the reported position. Reaching that point records the enemy/report/position transaction; the same completed report cannot recreate search until both a newer report and a materially changed position arrive. If search cannot produce movement, it uses the bounded stable no-cover hold contract instead of ending as `notInCover` every frame
- low-threat and cautious-push cluster checks combine a short-lived physical overlap count with the target bot's living `BotsGroup` members inside the same proximity radius. Group membership supplies only a threat-count floor: it does not register unseen teammates as follower enemies, grant visibility, or permit shooting. This prevents an initially empty cached overlap from treating one member of a nearby squad as isolated.
- if visible and shootable, shoot immediately using the corrected follower `EnemyInfo` senses
- if visible but not shootable, prefer firing cover or pressure movement
- dogfight ownership follows vanilla-style exit rules: do not end dogfight just because visibility/shootability flickers. The action clears stale movement on entry, then stays responsible for facing the threat, stopping unsafe fire, and micro-repositioning until the enemy is gone, out of dogfight range, or reload/cover-after-leave rules end it. A newly entered dogfight has a one-second opening commitment while the same living close enemy remains directly shootable or eligible for the existing geometry-verified loaded-weapon continuity fire; fresh damage cannot immediately replace that viable return-fire window with injured suppression-retreat. Dogfight reload-retreat and injured suppression-retreat endings use the shared one-shot transition context: the end condition records its source action/reason, end reason, target, and concrete successor, and the next decision pass consumes that successor before ordinary objective routing. If low-ammo reload-retreat cannot produce a real reload/cover action because usable loaded fire should continue or reload setup is not ready, dogfight does not end for that reason and the same transition is not retried for one second. The special `pointBlankContactDogFight` / `pushPointBlankContactDogFight` entries additionally revalidate the contact that justified them: after neither hard-separated point-blank contact nor another live/recent close dogfight condition remains for `0.75s`, they release with `pointBlankContactLost` so the owning default or ordered-push objective can resume instead of backing away until the generic dogfight-out radius. An injured suppression-retreat may end dogfight only after the opening commitment has elapsed and its suppression target, safety lane, optional cover, and suppress controller have all initialized; that prepared decision is consumed by the next selection. Point-blank contact blocks this retreat handoff so injury cannot turn a live muzzle-range fight into per-frame dogfight/suppression churn. While dogfight is active, movement may step forward, backward, or sideways; look/aim follows current sight, a fresh real report, or recent incoming-fire evidence. Without valid threat evidence it releases the fixed gaze to level movement-facing instead of reading the unseen enemy live transform. At point-blank range, if normal `CanShoot` flickers off but the muzzle has no hard obstruction to the live target chest, dogfight can use a direct close-contact shot after aim alignment and friendly-lane safety pass. In the close visible dogfight window, recent personal contact can also use a short SAIN-like continuity shot toward the last known/contact chest point when the enemy flickers out of `IsVisible`/`CanShoot`, but only if the weapon lane has no hard obstruction and friendly-lane safety passes. Dogfight normally uses standing posture for mobile strafe/back-out movement; within 8 meters, if no movement path is accepted or an accepted dodge is immediately cancelled, it preserves the incoming settled pose while firing and retries movement instead of standing exposed in place.
- for injured dogfight suppression-retreat specifically, cover is mandatory rather than optional: dogfight ends only after a concrete close heal-cover destination and moving-suppression successor are both initialized. Reload-retreat remains the first recovery choice; if neither recovery branch can prepare a concrete successor, loaded dogfight fire remains active and their shared transition defer limits the whole ordered retry to once per one-second window.
- when a committed run-to-cover temporarily loses `GoalEnemy`, recent incoming-fire direction keeps the walking fallback combat-facing and permits safety-gated suppression. If sprint becomes physically available again under pressure, the action retries it at a bounded one-second cadence instead of waiting for combat pressure to disappear.
- heal-cover movement is sticky against non-visible recent-hit pressure; it only breaks for immediate fire on a true point-blank visible shootable threat.
- if heal-cover movement reaches its committed cover but EFT has not yet marked the bot in cover and the bot is still under fire, keep the `runToHeal` action alive instead of ending/reselecting it every tick. Existing stall handling can still reject the cover if it remains ineffective.
- if enemy is unseen but recent enough, push/search can continue using retained enemy memory
- automatic unseen search applies the boss leash to the follower's selected destination rather than to the enemy anchor: when a direct `runToEnemy` would exceed the leash, an in-range follower first commits a shoot-capable boss-local cover and otherwise searches toward one bounded step inside the leash. Only a follower already outside the actual regroup trigger activates regroup; ordered push remains unrestricted. The old `push.search.blocked` recurring hold is not a valid tactical outcome.
- ordered push uses forward cover-to-cover planning only outside the existing `Close` enemy band (`31m`): candidate cover must lie in the forward sector, reduce enemy distance, have a complete route no longer than `30m`, and provide a geometric firing lane. If no such cover exists, the follower uses committed `push.ordered.provisionalAdvance` `goToEnemy` movement and rescans every `2s`; finding a new forward shooting cover prepares a one-shot `attackMoving` transition before ending the advance, so the selected cover survives the action handoff. Crossing into `Close` transactionally ends either approach action and restores the normal ordered-push planner, including its cautious fire, close movement, dogfight, cover, and stalled suppression/search choices. Ordered push does not use the generic synthetic firing-position/arrival-hold loop during the outer approach.
- moving push look control uses the enemy body only for direct sight and otherwise requires a follower-owned reliable known position. When neither exists, `attackMoving` faces its active route and tactical movement keeps its destination/corner look instead of aiming at a stale group-sense point, hidden live transform, or zero/world-origin position. A valid threat point remains preferred so this fallback does not weaken threat-facing retreat or moving fire.
- Hold fallback looks toward the nearest living follower at least `3m` away horizontally, using weapon/upper-body height. If no follower qualifies, it chooses a horizontal random direction for `2–4s` before changing it; valid enemy/threat look retains priority. Nearby followers cannot pin each other into a downward stare.
- Cover movement cannot break for `stableImmediateFire` from threat pressure alone: current visibility, shootability, and the physical firing lane are required. The default tactic prepares and consumes a concrete fire/dogfight successor for both immediate-fire and close-visible cover breaks; failed preparation preserves the committed route.
- Shared look validity lives in `CombatAttackMoveLook`. Walking/running pursuit, ordinary attack movement, tactical movement, cover arrival, search look and hold look can use real personal/shared reports for up to `12s`; dedicated dogfight/forced threat-facing requires current sight, a real report from the last `2s`, or the existing short incoming-fire bearing. No look path substitutes an unseen live enemy transform. A remembered location remains usable for navigation after it ceases to be a gaze target.
- Dogfight movement requires a credible threat-facing bearing or admitted fire contact. Losing both stops the mover; outside the special point-blank contact contract, the dogfight ends for ordinary tactical/search reevaluation instead of backing away until the distance cutoff. The back-facing movement veto covers the full `18m` close-contact range, and action Stop releases its old movement before a successor takes over. This does not grant fire permission or clear living enemy memory.
- Rifle suppression releases for reload retreat only after the shared reload provider prepares a different concrete successor. Unavailable/identical successors retain the current action and use the existing failed-transition retry interval, rather than ending and recreating the same suppression every frame. Launcher suppression retains its separate lifetime and weapon handoff.
- Remembered gaze points are released when the follower reaches within `2m` or crosses that area on the same floor (`2m` vertical tolerance). A fresh `2s` contact can still justify close facing; after that freshness expires, the reached report stays released across action changes and movement away until a newer report arrives. Visible enemies and reports on another floor preserve their legitimate vertical direction.
- Direction-based threat looking measures from the weapon origin, with a standing-height fallback. Once memory gaze is invalid, walking/running pursuit and attack movement use level route-facing, search/tactical movement use route/corner look and release nearby destination gazes, cover arrival levels or faces fresh incoming fire, and holds discard cached enemy/corner look before ally-facing or scanning. Dogfight keeps facing current sight or fresh threat evidence, then uses level movement-facing if none remains. The walking-only stale-personal-position/backpedal guard is removed; the shared report lifecycle handles all consumers. Launcher impact points and rifle firing permission retain their separate safety/lifetime rules.
- Run-to-enemy approach sampling returns the validated NavMesh point itself; rejected samples never publish a movement destination. The existing enemy standoff and vertical checks remain required.
- completed, unusable, or too-distant memory-only reports retain their separate bounded think-window contract instead of ending and recreating the same stale investigation every frame; pending medical work prevents automatic or ordered push phases from reopening until healing/recovery can take ownership
- a close unseen `runToEnemy` / `goToEnemy` push that makes no progress transitions once into safe suppression when a valid lane exists, otherwise into a committed tactical/simple search around the last-known enemy position; movement fallback cannot claim success during its path-reuse grace unless a matching active path still exists
- `runToEnemy` distinguishes EFT's requested sprint flag from actual player sprint/path engagement. After the startup grace, repeated loss of either actual sprint or the active path accumulates across brief false recoveries; only a stable real sprint clears that evidence. A failed run enters the action's walking `goToEnemy` fallback for at least the existing three-second recovery window instead of reasserting sprint every frame, preventing route-corner run/stop loops and sprint-forced jerk turns.
- with SAIN installed, a close ordered advance against a memory-only exact retained target uses SAIN's last-known point for one committed search/hold phase instead of repeatedly advancing against the hidden live transform; the ordered kill objective remains active and resumes immediately for real contact or changed retained position
- ordered-push stall suppression uses the same bounded autonomous-suppression lifecycle as the default tactic, so a blocked standing lane exits after its protected opening window and the fallback cannot pin the follower in place indefinitely
- controlled `goToEnemy` sprint is re-evaluated against the live enemy anchor every update and drops to weapon-ready movement within `15m`, or immediately on visible/shootable contact, instead of carrying a far-route sprint commitment through the blind final approach
- committed `attackMoving` ends on exact committed-point/cover proximity even when EFT delays `IsInCover`, then hands off to the normal arrival hold instead of remaining stationary in a completed movement action
- survival/reload-retreat holds are only emitted after a reload actually starts; active reloads retain the hold, while transient rejected/completed reloads use a three-second retry cooldown so visible contact cannot create start/end churn. Physical arrival within the existing committed-cover tolerance counts even while EFT's `IsInCover` flag is late, so reload retreat starts the reload instead of reissuing the already-completed cover run. If EFT left a Rifleman holding a pistol, combat first selects a usable first/second primary; when neither has push-ready loaded ammo, long-gun preparation waits for the intended slot and proves a reload before starting it. A settled no-reload result never calls vanilla's `TryReload()` weapon-fallback path: that weapon/ammo state is skipped for 30 seconds, or until its loaded rounds change, and an ordered push uses one bounded no-long-gun hold rather than a switch/reload loop. Live loaded fire and enemy loss still break the preparation hold immediately. No-push cover fire uses the same live visible/shootable cover-lane predicate as its action end condition, and the fallback `longGunAmmoHold` honors the bounded no-push hold window.
- every objective that can own a reload hold, including ordered push, routes it through the shared `EndReloadHold()` lifecycle. An active reload therefore keeps one stable decision instead of falling through the generic hold dispatcher and ending with an empty reason.
- if a `reloadNoCover` follower has a visible, shootable enemy within `18m`, the reload continues inside a threat-facing close-evasion action. It may accept backward/lateral dogfight movement, but it cannot advance toward the enemy and cannot fire until the reload ends; when no safe dodge is available, it preserves posture and retries movement on the bounded dogfight cadence.
- a verified standing shot from committed shooting cover uses the same raised-lane predicate for both `shootFromCover` selection and action completion. EFT's still-crouched `CanShoot` flag cannot make a valid raise-to-fire decision immediately end and restart.
- patrol and medical actions enforce a released firearm trigger, and `ShootData.Shoot()` is rejected only when a follower has neither live core-combat ownership nor a living goal enemy; the optional SAIN follower-combat path remains exempt
- core combat and patrol poll EFT's own 16-second magazine / 40-second loose-ammo reload watchdog so a lost reload callback cannot leave the follower permanently unable to fire
- if too far from boss and not protected by push/help/heal, switch to regroup objective
- if boss is attacked, end the passive action once and run normal protection selection; when no protection decision is produced, wait three seconds before another break, retry early only after meaningful follower/boss/attacker movement, bearing, attacker identity, or visibility changes, and force a fresh attempt after nine seconds even when geometry stays static
- boss-protection weapon suppression (`protectBossSuppress*`) is follower-owned autonomous suppression, so it uses the same bounded protected burst and timeout lifecycle instead of falling through the vanilla unseen-enemy end rule
- passive `coverHold` / `bossHold*` / no-push holds only end after the router has prepared a different actionable reaction. A recent hit first prepares an immediate fight handoff. If EFT no longer reports the follower in cover and no fight handoff exists, it must prepare a concrete recovery movement before ending; a failed recovery scan retains the hold under the same three-second/geometry retry instead of recreating `coverHold`. Failed visible or advance scans follow that same bounded retry, and cached per-frame cover evaluation prevents duplicate candidate passes.
- when a killed or cleared `GoalEnemy` leaves a short target-handoff gap, core combat may hold for at most `0.4s` and scan up to four living enemies from the follower's own recent personal-contact records. It turns only toward frozen `PersonalLastPos` bearings, probes one candidate every `0.1s`, and promotes only after the existing direct-contact verifier confirms current vision. New damage interrupts the scan; an unchanged failed set is blocked for one second before another scan, and memory-only/group contacts are never eligible.
- close visible followers under active incoming/damage pressure use a narrow emergency fire gate when EFT's aim direction is aligned but `IBotAiming.IsReady` remains false for `0.75s`. Weapon readiness, cadence, direct/suppression lane, and both friendly-fire gates still apply; only the stuck readiness boolean is bypassed through `ShootData.Shoot()`.
- if ally is engaged, prepare support before breaking passive holds; a support firing point must have a complete NavMesh path and share the follower's or boss's current floor, and a point that makes no progress for four seconds is excluded briefly so deterministic scoring cannot select it again immediately
- Rifleman team-search support honors an existing committed arrival hold before generating another support point. Current-cover fire and immediate fire still preempt the hold, while normal commitment invalidation, pressure, contact, and explicit commands retain their existing break rules.
- the shared combat-posture policy rejects crouch below `50m` for a living visible/shootable threat, fresh personal contact, or incoming damage pressure. It reasserts standing after vanilla hold, regroup-arrival, recovery, search, suppression, smoke-fire, flank, and attack-moving updates so their firing overlays cannot bypass the rule. Search translation also stays standing while the enemy is at least `25m` away, and the first `0.75s` of a push-search arrival hold preserves that standing pose so deceleration cannot appear as crouch-walking. This movement-only rule does not remove distant stationary crouched fire. Crouch fire is only eligible at `50m+`, with a living visible shootable enemy, no current/recent damage pressure, a stable distant firing situation (cover or no recent incoming threat), and both crouch-height lanes clear. Shoot-from-place and shoot-from-cover retain their lane-aware distant crouch checks; prone remains limited to `80m+` and inherits the same stable distant-fire gate. The point-blank dogfight no-path exception remains separate: within `8m`, it may preserve an already-settled covered firing pose only until a real dodge path is accepted.

## Marksman Combat Behavior

Marksman is not default with different numbers. It has separate policy but shares common commitments.

Marksman aggression is tactic-relative:

- `30%` is the default marksman baseline.
- Weapon aggression overrides still apply at combat read time, after temporary command overrides. SR-2M Veresk currently uses `0.6x`.
- Marksman close automatic search uses the same ammo penetration push gate as Rifleman. Low-pen weapons do not proactively close on high-armor targets except at very close range, and mid-pen weapons switch to cautious close support after the player reaches later progression.
- `0%` blocks proactive automatic close-search/auto-search behavior, but does not block defensive automatic secondary use in close-quarter danger.
- Proactive automatic-search enemy range uses a continuous base curve: with aggression `a` clamped to `0..1`, the enemy must be closer than `(100a + 20a^2) * threatRangeMultiplier` metres. The neutral curve gives `10.2m` at 10%, `20.8m` at 20%, `31.8m` at 30%, `43.2m` at 40%, `55m` at 50%, `67.2m` at 60%, `79.8m` at 70%, `92.8m` at 80%, `106.2m` at 90% and `120m` at 100%, without distance-band jumps. The final distance uses the same low/ordinary/high threat multipliers as Rifleman. Core reads its existing living-group count within `35m`, caching the threat factor for `0.5s` and invalidating on enemy or anchor change. SAINShooter shares the pure curve and threat policy with its own known-contact count. Existing positive-aggression, loaded automatic weapon, contact, threat and enemy-count conditions remain. Automatic destination routes retain their separate `90m` maximum.
- Higher values can make marksman use automatic-weapon offensive search more like Rifleman in distance and threat tolerance.
- Aggression also adjusts how much range a sniper can give up to find a shot. Defensive secondary switching keeps its own distance check.

### Marksman firing positions

The sniper prefers rear or lateral firing lanes when travel costs are similar. A point more than 1.5 m past the player along the target direction costs two extra metres in support scoring. A clear lane past the player can still win. The search includes positions 4, 8 and 12 m to either side of the player and a short forward row at 3 m.

For each enemy, the planner remembers where the sniper first evaluated a firing position until combat resets. It measures the current and original positions against the same tracked enemy location. A move that closes distance must retain at least `75% - 20% × aggression` of the greater of those ranges, using aggression from 0 to 1. It must also leave at least the map's close-quarter distance plus 5 m. This keeps successive moves from spending the same allowance again. A move that increases range can still help a sniper already inside that minimum.

The same range rule applies to Need Sniper, ordinary marksman repositioning and shooting support cover. Automatic close search retains its separate eligibility and distance rules. Manual movement orders keep their existing behavior.

Marksman behavior:

- prefers firing positions and support cover
- uses committed movement and arrival holds like default
- uses the shared recovery predicate, recovery-qualified cover selection, recovery movement/arrival contract, and bounded no-cover fight/suppress/hold retry instead of treating a firing position as survival cover
- Recovery arrival holds use the same exact committed target, physical-arrival envelope, and timer for selection and termination, rather than falling through to the generic EFT `IsInCover` hold exit. Stale incoming-fire flags cannot recreate the same hold each frame; a prepared shot, a concrete exposed recovery after a new post-arrival hit, invalid arrival, expiry, or an explicit command can release it.
- Marksman arrival selection defers pressure/contact breaks to its transactional hold handlers. Repositioning cannot issue travel to a cover already inside the shared arrival envelope: it must commit a different, not-yet-reached firing cover or promote the current destination into its arrival hold/cooldown.
- uses prepared-break decisions so support/protection, renewed pressure, and immediate fire only break hold when the concrete successor is retained for the next decision pass
- ignores generic assault push behavior unless marksman policy asks for close support/search
- can use automatic-support close search only when the same loaded-ammo and penetration policy used by automatic push accepts a full-auto weapon in either `SecondPrimaryWeapon` or `Holster`
- close automatic-support preparation is transactional: a viable visible shot keeps the current weapon, while unseen close-search intent waits for up to `3s` in an enemy-facing hold until the selected support weapon is active and both selector and weapon manager report it ready
- close automatic search uses a concrete cover-backed tactical destination at least `16m` from the enemy anchor; it does not fall back to the shared simple-search action that walks directly to the enemy position
- Proactive automatic search uses the same aggression/threat eligibility during selection and preparation, rather than being silently capped by the defensive close-quarter radius. A distinct destination with a complete route of at most `90m` is validated before drawing, retained through the `3s` preparation, and handed directly into movement when the weapon is ready; invalidated plans retry on a bounded cooldown. Automatic second-primary and holster support, immediate current-weapon fire, and close-only defensive suppression remain separate from this offensive range policy.
- does not run proactive automatic close-search while temporary boss `HoldPosition` aggression override is active
- keeps an automatic second-primary or holster weapon while the active enemy remains inside close-quarter danger, including support/reposition/no-action holds at the same position; switches back to primary only after the enemy leaves close-quarter range, becomes invalid, or combat drops before patrol reload maintenance starts
- supports team push/search through firing-position support, not blind rushing
- consumes ordered suppression only for the boss-selected automatic-secondary fallback; ordinary generic Marksman suppression orders remain rejected
- initializes autonomous `autoSuppress.sniper.*` through the shared bounded suppression lifecycle, including its protected opening, shot/timeout accounting, and restart guard
- close visible contact can end committed cover travel only after a concrete stationary-fire successor is prepared; without one, movement remains committed and retries instead of ending in hope
- Autonomous firing-position arrivals (`runToCover / sniper.reposition.*` and related firing-cover runs, `goToPoint / sniper.position.*` or `sniper.FireSupport.position.*`, and `goToPointTactical / sniper.closeSearch` or `sniper.startCloseSearch`) recheck an actual shot before resuming ordinary decisions. Without a shot they perform one local firing-point search within `15m` of the original arrival, using the shared firing-lane, complete-path, same-level and alternate-threat checks. Sampled points must stay inside that radius, move more than `2m`, and have a route no longer than `30m`; automatic support retains its `16m` horizontal enemy standoff. A valid candidate becomes one walking `*.arrival.adjust` decision, preserving automatic second-primary/holster intent when applicable.
- If no local point exists, or the adjustment reaches its point, stalls, or loses its destination without obtaining a shot, the same arrival transaction enters one randomly sampled `1.5–2.5s` `*.arrival.wait`. Adjustment cannot recenter/restart the search, and waiting cannot renew the deadline. Real fire, explicit commands, pending medical work and concrete emergency recovery/boss-support successors can interrupt; ordinary boss-distance regroup cannot. Wait expiry releases the commitment to ordinary routing, with fire/recovery and then distance regroup considered before another opportunistic search. Recorder diagnostics distinguish the source move, local candidate rejection, adjustment completion and final release. Ordered `NeedSniper`, recovery/heal movement and regroup keep their separate arrival contracts.
- Other Marksman cover holds retain the shared `10s` tactical window; an expired travel lease cannot discard their cover on arrival. An unproductive hold attempts an eligible automatic search, a different cached shooting cover, then the wider shared firing-position search even while the current cover remains valid. Point candidates inside the `2m` arrival envelope are excluded, and complete-route, firing-lane, marksman-position and threat filters remain required. A successful search retains a concrete move successor; failure keeps the hold for another bounded retry and records candidate rejection reasons. No-action holds retry every `4s` after their initial `1s` check without restarting the action; boss-distance regroup retains priority.
- the Rifleman-specific exposed `shootFromPlace` return-fire lease remains default-tactic policy; Marksman static fire still uses shared fire end conditions so ordinary long-range firing lanes are not converted into nearest-cover movement without battle-record evidence
- hands boss-distance regroup to the shared regroup objective

Marksman hold behavior periodically evaluates:

- a verified shooting-position refresh; a candidate that cannot be committed leaves the current hold running instead of ending/reselecting it
- push support
- boss-under-attack support
- ally support
- boss-distance regroup
- timeout

## Regroup Objective

Combat regroup is objective-owned.

Combat independence suppresses automatic distance-regroup toward the human. A validated, living companion leader other than the actor retains positional cohesion: `FollowerCombatAnchor.CanAutomaticallyRegroup` allows the existing distance fallback toward that leader without lowering combat independence. A commander anchored to himself and an independent actor without a valid companion leader remain free of automatic regroup. Explicit player commands retain their human-anchor routing. Selection and automatic-objective release use the same predicate, so a companion-bound regroup is not immediately cancelled as independent; protected work and existing arrival/navigation semantics remain authoritative.

Regroup behavior:

- explicit combat regroup activates the regroup objective
- `ExitLocated` activates the same objective in tight mode: it must reach the smaller extraction envelope, cannot use the urban-detour early settle, and completes without the normal final arrival-cover scan
- explicit push can leave regroup and activate the ordered-push objective
- a failed Balanced autonomous-engagement evaluation waits through the same short recent-fight grace when the follower still has fresh personal enemy contact, recent follower fire, recent hit/damage pressure, visible contact, or shootable contact; the follower-fire signal survives a same-fight `GoalEnemy` change
- legacy Protector/Marksman boss-distance routing still uses its extreme-separation bypass; Balanced Riflemen can continue a score-approved local engagement beyond that former hard cutoff
- hot contact regroup stays combat-active and moves bossward using withdraw-style movement
- cooled contact regroup runs directly toward boss / sampled boss position
- regroup may use bossward cover, but reaching that cover is only an intermediate step
- entering the boss-distance arrival envelope does not immediately create `regroup.arrived`; an exposed follower performs one capped cover acquisition centered on the boss, then commits `regroup.arrivalCover` to the best valid threat-aware result. This terminal scan is independent of the ordinary follower-centered per-frame candidate pool, so dense maps cannot omit nearby boss-local cover merely because that shared pool filled with points around the follower
- an arrival scan is capped once per materially distinct boss sector, not once for the entire objective: reaching or exhausting a cover in one sector does not prevent one fresh scan after the boss moves beyond the normal regroup-sector refresh distance, while repeated decisions inside the same sector remain scan-free
- the arrival-cover commitment survives temporary medical/dogfight interruptions and is not ended merely because movement remains inside the regroup radius
- `regroup.arrived` is used only when the follower is already in cover, has physically reached the selected arrival cover, no valid boss-local cover was found, or the one committed arrival-cover move stalled; its short settle ends immediately for a visible shootable enemy or exposed incoming-fire/recent-hit pressure so the primary tactic can produce the concrete fire/recovery successor
- regroup completion is based on reaching the boss/bossward objective and resolving that single arrival-cover attempt
- cooled `regroup.run` ignores `GoToSomePointData.IsCome()` from an older route and remains owned until the boss-distance arrival check succeeds; objective-owned withdraw targets only accept `IsCome()` when the active point still matches their exact target
- the run action refreshes its own sampled bossward point after exact arrival, at a bounded cadence, so a boss who changes floors or moves inside the broad anchor-refresh threshold cannot leave the follower standing at a completed intermediate point

Regroup movement also has its own short commitment so the bot does not recalculate bossward movement every tick.

## Battle Recorder

Rejected magazine transfers record the native `OperationResult.Error` type/message, controller type, examination flags and source/target parents. The wrapper's default `ToString()` only names `OperationResult` and is not a rejection reason. Inventory scan failures include their existing exception stack; diagnostics do not bypass examination, inventory admission or transfer errors.

Debug `ammoRefill` events retain actual maintenance-pass, native rejection and transfer-callback outcomes. Temporary five-second inventory/medical dumps and repeated patrol-gate snapshots have been removed. Event payloads only read already-published state and never invoke decision/medical providers, select weapons, refill magazines or change retry budgets. Inventory-view failures discard only that diagnostic payload.

[Addon recording](../addon/docs/Combat.md#recording-and-cost) extends this core recorder contract with native decision/action/path data.

The battle recorder is separate from normal plugin logging.

Schema 14 adds passive `patrolCombatWait` events outside combat: entry, blocker changes, five-second heartbeats and exit, sampled every half second. Each contains the current action snapshot, Core readiness reason, native goal description, recovery state, configured tracking duration and EFT forget duration, plus up to 32 group contacts with their identity, liveness, source cause, personal sight/fire flags, group timestamps and existing tracking cache. It never samples tracking evidence or invokes decision/medical selection for diagnostics. These events continue after full-heal state clears and also capture waits before the first combat episode.

Debug-only `groupSightTimestamp` hooks capture actual writes to the follower group's global sight timestamp, including previous/new values, raw values for NaN/future-time diagnosis, reporting enemy/follower when available, and a sampled writer stack. Native report and visible-position setter scopes preserve attribution through nested calls and exceptions; direct writes have unknown identity plus their stack. Recording-disabled and ordinary-group paths produce no events. Each enemy/reporter pair emits at most once per two seconds with suppressed-write counts; the per-group bucket map is capped at 16 pairs plus one overflow bucket. Group payloads disclose truncation. These observations do not change reporting, acquisition, memory, or readiness policy.

Debug builds also install passive `RuntimeFailureDiagnostics` hooks in the normal plugin log. Follower medicine keeps the latest eight drain-event observations and logs up to three unmatched completions per inventory controller, with medical/hands state and the call stack. EFT's "No parent inventory ... activity" warning means no matching active event of the same type and item; it does not by itself establish a detached inventory item. Preview weapon creation and aiming-reset exceptions log owner/item/animator context at most three times per loader or hands controller. These hooks preserve original processing and exceptions, never evaluate medical or decision providers, and are absent from Release builds.

It records combat-only JSONL timelines under the live client plugin folder's `BattleRecords/` directory. See `LOCAL.md` for the machine-local live client plugin folder.

It is intended to compare observed behavior with code behavior:

- decision changes
- action phases
- movement and aim/look state
- enemy/boss positions
- visibility and shootability
- source-tagged `GoalEnemy` transitions, including allowed sets, allowed clears, and retention-blocked clears
- grenades
- health/healing state
- churn and bad transition clusters
- recovery cover commitments/no-cover retry windows and distance-aware `posturePolicy` allow/veto events
- bounded target-handoff scan begin/look/probe/end events, including direct-contact promotion or failed grace expiry
- source-tagged temporary combat-aggression override set/clear transitions
- transition-only Balanced `autonomousEngagement` diagnostics with effective/required aggression, complete route distances, distance/threat/player-pull components, group/equipment/role/weapon inputs, and the final Engage/Hold/Regroup result

Use it to validate whether a bug is tactical routing, action execution, perception, or visual/player interpretation.


Schema version 12 adds `lookControl`: unflattened look direction, upward-positive pitch, steering mode, requested point/direction, last steering direction, and weapon origin. Combat activity also records the real and final aim targets alongside aim status, so inactive cached aim points can be distinguished from current aiming. Existing planar direction/angle fields remain unchanged.

Schema version 15 adds hands-operation and patrol-stance transitions to the existing 10 Hz `followerWeaponActivity` probe. Current state also records the native reload-operation predicate and `BlockFirearms`; `ammoRefill` records a `stance/reloadStart` event when admission actually clears the relaxed stance. These are passive reads, including out of combat, without rerunning a reload/medical/decision provider. Inventory round counts can change at native operation admission, before animation completes, so they are not completion proof.

Schema version 9 retains version 8's follower-only scope and further removes recorder hot-path waste. The recorder subscribes to follower manual updates directly, so ordinary bots no longer enter its update callback. Burst-identical `goalEnemyTransition` outcomes are grouped into one-second windows: the first occurrence keeps its full transition/geometry context, while suppressed repeats become one lightweight `goalEnemyTransitionRepeat` event with their count and time span. Changes in target, source/reason, visibility/shootability, combat state, memory pressure, objective, or decision produce a new full event immediately. Follower snapshots, `combatAggressionOverride`, and 10 Hz transition-only `followerWeaponActivity` records remain unchanged. Follower combat/fire snapshots include `combatActivity.aimPlan`: controller type, status, readiness, elapsed time, current planned duration, last base duration, remaining time, and normalized progress. Weapon activity records capture trigger, shooting, reload, active-weapon, and loaded-round changes without enabling full patrol snapshots. A throttled `followerWeaponSafety` event records rejected no-enemy shot requests.

Enemy provenance fields record the `BotSettingsClass.Cause` stored in `EnemyInfo.GroupInfo`, a coarse cause category, and whether that cause normally needs an awareness gate. Treat this as acquisition provenance rather than final truth: the cause is usually the first group-add reason and later reports may update enemy memory without changing the cause. `contact` fields compare personal seen timestamps with group sense/real-visibility timestamps, and `geometry` fields record straight distance, planar distance, and vertical delta so wall/building separation can be distinguished from pure floor separation.

Enemy visibility fields in snapshots include the corrected follower-facing `EnemyInfo` values plus validation context. Follower `isVisible`, `canShoot`, and `distance` are normalized after `EnemyInfo.CheckLookEnemy`; combat read paths also refresh distance/direction from the live enemy transform so stale retained enemies do not carry `float.MaxValue` distances into decisions. Stale `isVisible` / `canShoot` flags are cleared if their personal seen timestamps are not fresh, which prevents old room-to-room contacts from re-entering close visible dogfight. `isVisible` means direct follower-visible contact rather than sense/green-sense memory, and `canShoot` means a verified fire lane from the follower. `visibleType` is recorded for context, and `reliableShootLane` is a diagnostic hard-lane check for comparing corrected senses against the stricter head/body fire policy.

Sense correction owns general `EnemyInfo` truth. Keep extra checks only when they validate action-local constraints the corrected senses do not express: friendly fire lanes, crouch/prone weapon height, current aim-lane safety, soft foliage/grass suppression lanes, and short recent-contact continuity. Do not add new decision-level "is the visible/canShoot flag really true?" gates unless the correction layer cannot represent that condition.

Recent-contact suppression revalidates its physical firing lane at execution time. It may continue through an explicitly verified soft foliage/grass obstruction, but hard world geometry such as vehicles, walls, and buildings blocks the trigger even while the personal last-seen window is fresh.

Incoming-fire suppression uses a frozen estimate at firing height, preserving the existing horizontal uncertainty and three-second evidence lifetime. Rifle suppression planning and execution may use that evidence when visual/group reports have expired, only for the same living, active, hostile source as the selected enemy. A sound-only bearing or another attacker's report cannot renew that action. This also lets the existing standing-fire/suppress-from planner seek a safe alternative firing position. Hold overlays may respond during recent incoming-fire pressure even after EFT's shorter `IsUnderFire` flag drops; actual friendly lanes, geometry, aim, weapon and sprint gates still apply. These shared Core changes cover ordinary followers and managed Goons without changing native SAIN suppression ownership. See incoming-fire recovery validation (historical notes retained in Git).

Performance boundary: correction is a hot path because it runs after follower `EnemyInfo.CheckLookEnemy`. It only performs line probes for plausible visibility candidates: close contacts where foliage matters, raw visible/shootable contacts, raw direct-visible contacts, or contacts that were directly visible on the previous tick. Distant non-visible enemies are demoted using corrected distance without additional raycasts.

## Implementation Boundaries

Keep these boundaries stable:

- `FollowerCombatLogicBase`: objective routing and command handoff.
- `FollowerCombatDefault`: default tactic policy and default-only break choices.
- `FollowerCombatRiflemanEngagement`: the one Balanced/Rifleman automatic Engage/Hold/Regroup score, short NavMesh cache, and transition diagnostics.
- `FollowerCombatSniper`: marksman tactic policy and marksman-only break choices.
- `FollowerCombatPush`: push decision setup and committed push lifecycle.
- `FollowerCombatCommon`: shared commitments, cover, heal, grenade, visibility, support helpers, common end conditions, and the small facade used by shared start/search paths to query Rifleman engagement policy.
- Actions under `client/BigBrain/Actions`: execute a chosen decision; avoid moving planning policy here unless the action owns a runtime destination refresh.

## Future Guidance

- Do not add tactic-local state when the behavior is a shared commitment primitive.
- Do not break holds just because an opportunity might exist; prepare the next decision first.
- Do not emit movement decisions without a valid destination already assigned.
- Do not let boss-distance regroup interrupt push/help/heal commitments.
- Do not add another Balanced aggression, weak-enemy, or boss-leash authorization gate beside `FollowerCombatRiflemanEngagement`; extend that one snapshot and its recorder payload instead.
- Do not let `Enemy.IsVisible()` alone break push instantly; use stable visible plus shootable/contact gates.
- Prefer small, explicit interrupt reasons so battle records can explain churn.
- Keep comments focused on why a branch exists, not what the next line literally does.

#### Optional-SAIN Pressure Bridge Boundary

Core and external-SAIN runtime paths must remain separate:

- Without the SAIN plugin, pressure must come from verified core signals such as `Memory.IsUnderFire`, recent hit/damage state, and existing threat state.
- With the SAIN plugin installed, the implemented compatibility bridge reads `EnemyLookingAtMe` only from the follower's exact SAIN `GoalEnemy`. A future extension may additionally read opponent current-target/firing state, but only as a **pressure-only** signal when identity is equally strict.
- That bridge must not create or promote an enemy, write personal sight timestamps, set `IsVisible`/`CanShoot`, authorize aim/trigger, or bypass physical/friendly shot safety. Existing SAIN retained-target/last-known-position integration remains identity and memory support, not sight permission.
- The current looking signal is cached for 0.1 seconds, below SAIN's own 0.25-second status update interval, and expires immediately on exact-target mismatch. Any broader firing-pressure extension needs its own bounded debounce/expiry contract.

Any implementation must be validated twice: once against vanilla opponents with external SAIN absent, and once with external SAIN installed. Preserve the group-fighting behavior established in Labs while testing open terrain, interrupted medical handoffs, actual-hit versus near-miss pressure, missing/blocked cover, and perception asymmetry.

## Switch-controlled Labyrinth hazards

Core owns shared follower movement safety for both brains. `FollowerHazardAvoidance` discovers switch-controlled damage entry zones once per raid/world, including the toxic water and gun-trap triggers missing from the installed map's native danger markers. It matches native `HandlerTriggerState` disable targets to `HandlerDamage` start IDs and gun-trap entry IDs; alarms, ordinary bots, the player and other maps are excluded.

`FollowerHazardMovementPatch` checks actual world-space motion at `MovementContext.DirectApplyMotion`, used by both native and SAIN locomotion. An oriented collider check covers the standing body plus one metre below the feet, so the water collider below the walkway blocks approach before a follower steps off the ledge. It stops horizontal motion before an enabled zone; vertical physics and the current route, enemy and objective remain owned by their normal systems. Followers wait rather than receiving a new path or combat order. They may retreat from a zone if already inside. No damage, immunity, settings or trigger state is changed.

The guard reads each collider/component's live enabled state and the native emitter's disabled-trigger set. Draining the water or switching a trap off releases its entry boundary automatically; reactivation restores it. Scene discovery happens once, the small cached volume list uses a bounds prefilter before oriented math, and raid teardown clears scene references. Fixtures and build checks do not prove live edge stopping, resume behavior, animation or frame time.

### Wire awareness

Core's `FollowerWireLayer` supplies a shared local movement response for every follower tactic, including the addon, **only on Labyrinth** (case-insensitive map name or native location ID). The cached world/location guard runs before discovery, contact registration, layer activity, geometry, cover filtering or route planning. Other maps perform no wire/trap scene scans, collider queries, SAIN path reads or wire NavMesh work; they retain their normal movement and cover eligibility. World/location changes and teardown clear cached volumes and unsafe-cover results.

On Labyrinth, ordinary barbed-wire colliders and damaging `wire_enter_zone_*` spike colliders are cached once per world. A passive native `BarbedWire.AddPenalty` postfix registers wires spawned later on this map only. This does not change wire damage, trigger admission, immunity, global navigation or ordinary bots.

Before contact, the layer attempts a short bypass only when the current route crosses nearby wire. It checks two sides of the collider envelope, complete NavMesh legs, floor height and every resulting segment against active wire geometry. Core uses its current mover corner; the ready addon supplies its already-computed SAIN corner through a passive optional callback, with an authoritative empty result when SAIN has no usable path. A failed bypass keeps existing movement rather than making wire a permanent barrier.

A follower already overlapping wire retains an ordinary moving crossing. If it settles with pending treatment or is already using medicine, it attempts the shortest of four complete local exits. Medical use is cancelled through the existing native cancellation path once when the escape action begins; standing movement continues until the body is clear, then normal medical/combat ownership resumes. A near-destination flag cannot release an escape while still overlapping wire.

Core combat/patrol medical cover and addon cover selection reject wire-covered positions. The addon releases an unsafe native cover latch on medical escape, so it cannot immediately send the follower back to the same wire point. Stationary candidate checks share a bounded 128-position/one-second cache; actual body overlap and wire enabled state for movement are checked live.

The layer sits above follower combat/request layers and below native danger escape. It preserves orders, enemies and tracking, yields to grenade/BTR escape and throwing hands, and lets new player orders or active medical use interrupt proactive bypasses. Probes run at most twice per second, navigation attempts at most once per two seconds, and committed paths are not rebuilt per frame. No-progress and total-time limits release failed movement. `tests/Verify-FollowerHazardAvoidance.ps1` covers production discovery, geometry, planning and layer/action boundaries; live native movement, SAIN handoff and medical animation still require a raid test.

## Peaceful sound orientation

All registered followers, including saved/recruited PMCs, Scavs and allied bosses, suppress native random patrol head scanning. `FollowerPatrolHeadLookPatch` centres only `BotHeadData`'s horizontal target while the actor is active, peacefully in Patrol state and still registered as that exact follower. Native head rotation centres smoothly; native enemy-visibility and combat-state transitions retain ownership. Ordinary bots, dismissed/pending/foreign actors and other head states stay native. This is Core behavior independent of gameplay mode, tactic or optional addons. It does not change peaceful flags, body/weapon steering, command looks, hearing or shared presets. Validation (historical notes retained in Git) distinguishes controlled native-controller checks from live presentation.

Core followers briefly hold a bearing toward personally heard movement, bushes and voices within 25 m. Audible gunfire qualifies only when the shooter faces the follower, player or a living squadmate (30-degree half-cone including elevation); distant unrelated gunfire does not turn them. Core observes the external SAIN plugin's actual audibility result when installed, including without the addon. Without SAIN, existing game hearing events supply audibility. These peaceful reactions do not acquire targets, pursue sounds or grant firing permission. Actual bullet-impact and damage reactions remain separate.

A follower without an active enemy can request EFT's `NoisePhrase` when a new nearby hostile sound passes those checks. Repeated sounds from the same source refresh the three-second bearing without another request. Directed gunfire keeps its own response. The squad shares a ten-second cooldown between requests. Silence, busy speakers, reserved replies and EFT's normal speech scheduling still apply. The Debug marker `[FollowerHearing]` with `requested=NoisePhrase` records a request. The voice pack determines the actual line.

Attention suppresses local heard identities until the player changes sector (10 m, or 8 m on Factory/Labs/Labyrinth). Directed shots can renew orientation after the immediate Attention suppression expires. Explicit look commands, sprinting, medical use and other active interactions retain control. Ready addon tactics retain their native preparation and sound owner; see [addon combat](../addon/docs/Combat.md).
