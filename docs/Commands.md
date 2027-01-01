# Core commands

Addon adaptations are in [SAIN addon commands](../addon/docs/Commands.md). Shared input, command state and peaceful execution stay here.

## Scope

This document summarizes boss-issued follower commands as implemented in the client runtime.

Detailed looting behavior, the five corpse-only CMD action-menu requests, filtered-loot rules, and empty-slot acquisition rules are tracked in [Looting](looting/Looting.md). Containers and loose items retain their normal player interactions and existing follower quick/voice commands; no CMD actions are appended to their interaction menus. Knight's Going Rogue policy excludes body/container orders: a Knight-only squad hides corpse CMD rows and the body/container quick prompts, while loose-loot prompts remain available. Explicit unsupported orders receive his native Negative response; eligible other followers in a mixed squad can still perform the order.

Authoritative files:

- `client/Components/AIBossPlayer.cs` - boss-side phrase/gesture router and command producers.
- `client/Components/BotFollowerPlayer.cs` - per-follower command state.
- `client/BigBrain/FollowerRequestLayer.cs` - out-of-combat command layer gate.
- `client/BigBrain/Actions/GestureCommandAction.cs` - out-of-combat command execution.
- `client/BigBrain/FollowerCombatLogicBase.cs` - core combat objective/command handoff.
- `client/BigBrain/FollowerCombatDefault.cs` - rifleman/default combat handling.
- `client/BigBrain/FollowerCombatSniper.cs` - marksman combat handling.
- `client/BigBrain/FollowerCombatRegroupObjective.cs` - core combat regroup.
- `client/BigBrain/FollowerCombatSuppressionObjective.cs` - core ordered suppression.
- `client/BigBrain/FollowerCombatNeedSniperObjective.cs` - core marksman support order.
- `client/Patches/BotReceiverPhraseOverridePatch.cs` and `client/Patches/BotReceiverGestureOverridePatch.cs` - vanilla receiver suppression for mod-owned commands.
- `client/Patches/GestureMenuPatch.cs` - command menu injection/localization/filtering.

## Runtime Ownership

Command input starts in `pitAIBossPlayer.PhraseSaid(...)` or `pitAIBossPlayer.GestusShown(...)`.

Most durable commands are stored on `BotFollowerPlayer` as a single active `FollowerCommandType`. This state is intentionally simple: one command, one optional target, and either a timeout or a combat-objective handoff. New timed commands usually replace any previous active command unless they are the same command type.

There are three execution paths:

1. **Request layer / out of combat**
   - `FollowerRequestLayer` activates only when the follower has an active command and is ready for patrol after combat.
   - It rejects combat-only orders such as `PushEnemy`, `SuppressEnemy`, and `NeedSniper`.
   - It clears most request-layer commands when the follower acquires a known enemy.
   - `GestureCommandAction` executes the actual hold, move, regroup, loot, and door behavior.

2. **Core combat**
   - `FollowerCombatLogicBase` owns objective selection and command handoff.
   - `RegroupNearBoss`, `SuppressEnemy`, and `NeedSniper` are consumed into combat objectives.
   - A committed recovery action may retain its `noEnemyThreatCover` reason after contact returns. Once a real active enemy is present, normal command/objective interrupts own it again; that historical reason cannot bypass Regroup. Actual no-enemy recovery retains its shared survival handling.
   - `PushEnemy` is consumed into the ordered-push objective.
   - Combat gesture commands (`CombatComeToBossCover`, `CombatMoveToPointTactical`) break hold commitments and ordinary combat movement, while protected movement such as heal relocation is allowed to finish.

3. **Optional addon combat**
   - Core dispatches through the readiness-gated bridge; see [addon command handling](../addon/docs/Commands.md).

## Command State

`FollowerCommandType` currently contains:

| Command | Stored target | Timeout behavior | Primary consumer |
| --- | --- | --- | --- |
| `HoldPosition` | none | infinite | `GestureCommandAction` |
| `MoveToPoint` | sampled world/nav point | infinite | `GestureCommandAction` |
| `ComeCloser` | boss position snapshot owned by action | timed unless resuming a hold | `GestureCommandAction` |
| `ContactApproach` | boss position and Contact bearing snapshots | timed | `GestureCommandAction` |
| `RegroupNearBoss` | normal or tight mode | timed | `GestureCommandAction`, core combat regroup, or the addon squad regroup objective |
| `TakeLootItem` | reserved current loot item, not `_commandTarget` | timed | `GestureCommandAction` |
| `OpenDoor` | reserved current door, not `_commandTarget` | timed | `GestureCommandAction` |
| `PushEnemy` | current combat enemy | consumed into objective | core ordered-push objective |
| `SuppressEnemy` | current combat enemy | timed | core rifleman suppression objective |
| `NeedSniper` | current/support enemy | timed | core marksman support objective |
| `CombatComeToBossCover` | none | timed | core combat gesture handoff |
| `CombatMoveToPointTactical` | sampled world/nav point | timed | core combat gesture handoff |

`TryGetActiveCommand(...)` is not a pure read. It clears the current command when:

- the follower is actively using first aid or surgery
- the current BigBrain decision is `heal`
- the command timeout has expired

`TryPeekActiveCommand(...)` is a pure peek and does not clear timed-out or healing-interrupted state.

## Phrases And Gestures

### Team Split / Team Combine

Going Rogue supplies two fixed-ID, assignable phrases under Command. Both remain visible whenever the local squad has a living Knight (otherwise Big Pipe), at least one living Goon/Rogue subordinate and at least one living player-side member. Changing split state or menu visibility never rewrites native key bindings.

Team Split arms a raid-local latch at any time. Its effects apply only during the shared combat episode, including existing handoff signals. Peaceful follow, patrol and commands retain their existing behavior. During combat the commander and his Goons/Rogues use independent unit control: Goons receive the existing 70% aggression/100% determination behavior; Rogues retain their role aggression and receive 100% determination. Combat anchoring follows the commander, with a self-anchor for the commander. Explicit combat gestures retain their existing targeting and safety gates.

Ordinary player phrases, including Regroup, Go Forward, Hold, Suppress and Cover Me, exclude the detached unit before command state or percentages change. Attention always uses the existing global reset for all followers and their shared enemy cache, regardless of split state; it does not issue Combine or discard the split latch. Status Report still includes everyone. Birdeye accepts Need Sniper through the existing Marksman handler with its normal target, availability and firing-safety gates. This exception does not admit Knight, Pipe or Rogues or inherit Need Help's distance limit. Need Help is admitted separately for each detached member within 40m of the player; its eight-second, living-target support request temporarily uses the real player anchor and then returns to commander control. Normal player-side support is unchanged. Native phrase receivers share the same admission policy.

Team Combine removes the latch and split runtime layer, then issues one ordinary Regroup toward the player to the reunited squad. Combat Regroup explicitly uses the real player anchor rather than the Goon commander; peaceful Regroup retains its existing handling. Repeating Combine while already combined does not restart the regroup. Ending a fight only suspends its effects, so the next fight remains split. Loss/removal of the commander, last subordinate or last player-side member, commander replacement, mode exit and raid teardown discard it. Obsolete pre-split commands hand back through Core's protected combat transition; healing, weapon/grenade work, close defense and airborne movement retain priority. See [Going Rogue unit command policy](../going-rogue/docs/Knight-Combat.md#team-split).

### Team Status

Input:

- custom phrase `CustomPhrases.TeamStatus` (ID `10001`). Both the gesture menu row and the binding name use the localized `TeamStatus` entry.

Behavior:

- Debounced in `AIBossPlayer`.
- Calls `PingTeamates.Instance.Ping(this)`.
- Highlights each living teammate with an outline for the configured Status Report display time when the highlight option is enabled.
- The outline color is configurable with a `#RRGGBB` value and defaults to green (`#00FF00`).
- Name, distance, combat status, HP, and tactic (`MD`) can each be toggled under `My Squad > Settings > Base Settings`.
- Disabling every text field while leaving the highlight enabled produces a highlight-only Status Report.
- Enemy markers are grouped by enemy profile, so multiple followers reporting the same contact produce one marker. During the Status Report display, the active marker set follows each follower's current enemy selection: switching targets adds the newly selected enemy and removes an old contact once no follower targets it. `Auto Display Enemy Marker` keeps this marker set active independently for the full live contact without automatically playing the report sound or voice line. On the core combat path, contacts use the permitted [Enemy Tracking](Enemy-Tracking.md) position: the last accepted report in Realistic (default), or live accepted-enemy coordinates in Simple. A reliably visible enemy uses a steady `27x27` red reticle that follows the live position every frame; an enemy that is not reliably visible uses a vertically bobbing `30.6x30.6` yellow `!` whose position refreshes every five seconds; and a killed enemy uses a steady `27x27` grey skull at its remembered death position. `Auto Display Kill Marker` can open the independent skull display immediately, `Kill Display Time` requests its duration, and `Kill Remember Time` caps that duration and disables killed-enemy markers when set to `0`. The spatial location sound and spoken direction use the position captured when Status Report was triggered.
- Ready SAIN addon contact/status behavior is documented in [addon status reporting](../addon/docs/Commands.md#status-report-and-enemy-markers).
- Nearby active followers without enemies play `FriendlyGesture`.
- The client ships `NVorbis.dll` and `NVorbis.LICENSE.txt` alongside the plugin. Radio and location pings decode the existing OGG files on workers. Unity creates and plays the clips on its main thread. Local audio sources use the master mixer and keep directional cues for radio replies and enemy locations. If a source stays stopped without advancing, Windows can play the decoded cue through its default output while the game is focused. This fallback applies the ping and overall volume settings and stereo direction. Other platforms use EFT's UI mixer fallback.
- When no living teammate exists, Status Report plays `radiobeep.ogg` instead of the normal `radiochat.ogg` response.
- Does not create `FollowerCommandType` state.

### Contact / Over There

An accepted prioritized Contact target overrides a neutral relationship for all tactics. The target's group then recognizes the player and living followers as enemies; ordinary shared contact reports do not perform this override. Relationship changes do not grant visibility or firing permission.

Automatic Contact candidate collection excludes selected friendly PMC/Scav encounters and ordinary/sniper Scav groups calmed by a living Scav companion, alongside existing follower/faction protections. A friendly standing in the same view cone as a hostile cannot become a Contact target. Real aggression can revoke that friendship/calming; hostile former allies remain eligible.


Input:

- `EPhraseTrigger.OnRepeatedContact`
- custom gesture `CustomGestures.OverThere`

Behavior:

- Calls `ProcessContactCommand(...)`.
- Builds candidate enemies from the seen-enemy cache, boss visible enemies, SAIN contact fallback and a directed scan of living players. The directed scan checks line of sight from the weapon or player view so a low weapon behind cover does not hide a visible target.
- Registers valid enemies into follower memory and can promote a prioritized enemy as `GoalEnemy`.
- Applies a short look override toward the boss's look direction for followers without their own visible goal.
- The first Contact phrase keeps this existing look-only behavior. A second Contact phrase issued between `0.35s` and `5s` later consumes the pair and asks eligible out-of-combat followers to check from the boss's position snapshot while keeping the Contact bearing.
- The repeated-Contact approach is phrase-only; the custom `OverThere` gesture does not arm or consume the pair.
- The approach reuses request-layer Come Closer movement: it only starts for a same-floor follower with a complete NavMesh path, walks or runs according to distance, and stops within about `1.5m` of the boss snapshot.
- A repeated Contact replaces any prior Hold order. After checking from the reached position, the follower returns to normal follow instead of holding at either the original or new position.
- Followers do not start the approach while combat handoff is active, healing, inspecting a backpack, committed to loot work, already close enough, on another floor, or unable to build a complete path.
- Custom `OverThere` also forwards an `OnRepeatedContact` phrase event to visible followers so they can play normal voice/receiver feedback.
- The normal Contact cue does not create command state; only the valid second phrase creates `FollowerCommandType.ContactApproach`.
- Contact injection clears most active request-layer commands after the follower now has an enemy, except `PushEnemy` and `SuppressEnemy`.
- If the contact enemy and player can see each other, Contact acts as a quick Need Help cue for nearby followers: followers within `50m` of the player cancel ordered push and prioritize that enemy through the boss-under-attack/help path.

### Directional Look

Input:

- `EPhraseTrigger.InTheFront`
- `EPhraseTrigger.LeftFlank`
- `EPhraseTrigger.RightFlank`
- `EPhraseTrigger.OnSix`

Behavior:

- Applies a short command look override to active followers within phrase range.
- Direction is relative to the boss planar look direction.
- Does not create `FollowerCommandType` state.

### Attention / Look

Core also remembers dismissed local-sound identities until the player moves into a new sector (10 m, or 8 m on Factory/Labs/Labyrinth). Repeated nearby movement/voice from those identities cannot restart peaceful facing in that sector. Directed gunfire can turn followers again after the immediate command suppression expires; real sight and damage remain separate combat inputs. See [peaceful sound orientation](Combat-Tactics.md#peaceful-sound-orientation).

Input:

- `EPhraseTrigger.Look`

Behavior:

- Debounced in `AIBossPlayer`.
- Clears active command state and immediately restores both Aggression and Self-Determination to their configured values by clearing command overrides.
- Temporarily suppresses enemy enforcement.
- Clears current goal enemy and known enemy memory.
- Soft-resets follower recovery. Followers whose squad was already out of combat get up from prone and stand when safe to do so.
- If SAIN addon combat is active, asks the addon bridge to force-release follower combat state.
- Followers answer `Roger`.
- Does not create new command state.

### Follow Me / Cooperation

Allegiance also admits friendly regular Scavs. A grouped recruit leaves his former group and follows the human in his own Scav group, with reciprocal allies in the PMC group. Three intentional post-recruitment neutral Scav kills end Scav recruitment and make ordinary Scavs hostile for the raid. PMC follower kills count only when the player initiated damage or explicitly designated that victim with Contact. See [Scav groups and trust](Allegiance.md#scav-groups-and-trust).

In Allegiance, solo BEARs, USECs and regular Scavs can roll for friendship. Already friendly bots can be approached individually even in groups. Friendly Encounter Chance ranges from 5% to 80%, default 30%. Same-side PMCs use that value. Opposite-side PMCs converge to the same chance at 10% or below and use half at 30% or above. Fence standing modifies the Scav chance up to twice that base. There is no lifetime encounter cap. Requests never reroll a profile. Group exclusions apply to the roll. Aggression revocations persist for the raid. The guard repeats before deferred conversion. Combat and active pickup limits apply. Guns for Hire selects only same-side PMCs. Player-Scav recruitment has a Fence-based capacity in Allegiance and uses configured Maximum Pickup in Guns for Hire, where Tiered Pickup can also apply the Fence cap. See [player-Scav capacity](Fence-Karma.md#player-scav-recruitment-capacity) and the [Allegiance selection curve](Allegiance.md#finding-friendly-pmcs).

Input:

- `EPhraseTrigger.FollowMe`
- `EPhraseTrigger.Cooperation`

Behavior:

- Calls `ClearFollowerCommands()`.
- Clears active `FollowerCommandType` state on all active followers.
- Disables patrol-radius mode by setting `CanPatrol` false.
- Does not otherwise change combat objective state directly.
- Only Cooperation attempts in-raid recruitment for a friendly non-follower, including already friendly groups in Allegiance. Follow Me resumes squad following and never requests recruitment, including through the native receiver fallback.
- Cooperation always appears in the gesture menu's Help category with either setting of Hide Unsupported Commands. It is a regular, assignable phrase: right-click assignment, menu playback and bound keys work without a contextual target, and the situational exclamation marker is absent. Native `Player.Say` pairs Cooperation with the Hello (`FriendlyGesture`) gesture; no extra gesture is injected.
- `AIBossPlayer.PhraseSaid` owns Cooperation recruitment dispatch. Phrase playback is independent of recruitment eligibility. An interacted bot is the exclusive target; without one, the receiver checks living raid players for bots within the player's 18-degree interaction view cone. Receiving candidates must be active non-followers within 5m and pass the shared Come Here unobstructed sight gate to the player's head or body using the high-poly/terrain check. Requests then use the existing recruitment controller for faction, combat, tiered acceptance and capacity checks. The native per-bot phrase route is suppressed to avoid duplicates and rejected-request fallback. The contextual quick prompt retains its normal 2.5m interaction range. The prompt checks current friendship for ordinary PMCs and regular Scavs. It does not require the mod to have selected the bot. A warning, hostility or temporary companion neutrality alone cannot enable it. Need Help retains its combat-support behavior.
- Recruitment during combat answers `EPhraseTrigger.DontKnow` without rolling or remembering a refusal. Combat means EFT `Memory.HaveEnemy` or the external SAIN plugin's native `HasEnemy`, even without an EFT goal and with the addon absent. The initial request and deferred conversion checks give combat priority over an existing cached refusal; that earlier level refusal still applies after combat ends.
- During the selected friendly's 20-second close-interaction wait, directed Cooperation reaches that bot within 17 m; outside it, the normal 5 m receiver applies. Recruitment acceptance is shared with its proactive roll when the chance is at least 60%. Roger/Negative and OK/No gestures answer only the single pending bot invitation with close clear sight. The Reaction category retains Affirmative (`Roger`) and Negative when Show Only Supported Commands is enabled. Player rejection suppresses repeat offers but permits a later Cooperate request. Actual bot refusal ends further waits; temporary combat/capacity refusals do not. See [invitations](Allegiance.md#bot-invitations-and-saved-acceptance).
- Tiered Pickup uses the [level and PMC karma curve](PMC-Karma.md#tiered-pickup) to decide PMC acceptance. It is locked on in Allegiance and configurable in Guns for Hire. Scavs use the raw Friendly Encounter Chance slider saved at registration or the first eligible request. Scav acceptance goes from 100% at slider values up to 15% to 50% at 50% and higher. Rolled answers are saved per candidate for the raid. See [Allegiance recruitment](Allegiance.md#recruiting-and-squad-relationships).
- Active pickup capacity is counted consistently at request, manual update and final conversion, including after the first-group delay. Queued requests cannot exceed the limit or convert the same bot twice; capacity refusal is not cached as a tiered denial. Cross-faction recruitment is restricted to human PMC players, preserving same-side Scav/Fence eligibility.
- After group reassignment and follower registration, Allegiance repairs stale hostility in both directions with remaining living, unrevoked friendly candidates, regardless of faction. Native removal notifications also clear external SAIN contacts; this does not reroll friendship or erase unrelated hostility. See [Allegiance relationships](Allegiance.md#recruiting-and-squad-relationships).
- Successful pickup captures native SAIN personality before follower conversion or addon initialization. Saved aggression is Coward 0%, Timmy 20%, Rat 30%, SnappingTurtle 40%, Normal 50%, Chad 70%, GigaChad/Wreckless 100%. Without a recognized native personality, recruitment retains the 20–60% random fallback. These values affect combat willingness, not tiered recruitment acceptance. The base aggression travels with the post-raid invitation and becomes the accepted teammate's saved aggression; command overrides are excluded.
- With external SAIN installed, the candidate's exact recruitment reply uses immediate EFT speech rather than SAIN's suppressed EFT queue. A timed scope protects refusal replies for 1.5 seconds and pending acceptance for the existing 2.5-second conversion window, including before follower registration. Only that candidate's SAIN mumbling/taunting is suppressed during the scope; other bots, native warnings and recruitment eligibility remain unchanged.
- Immediate recruitment replies expire the native silence deadline before calling `Say`. EFT's zero-duration silence remains active in the current frame, so `SetSilence(0)` cannot unmute an immediate negative or affirmative reply. Delayed acceptance uses the same preparation after the conversion silence.

### On Your Own

Input:

- `EPhraseTrigger.OnYourOwn`

State:

- Does not create `FollowerCommandType` state.
- Sets `BotFollowerPlayer.CanPatrol` true for selected out-of-combat followers.
- In combat, sets effective Self-Determination to 100%. Aggression stays unchanged for ordinary followers; Going Rogue Goons receive a 70% temporary override; see [shared settings and lifetime](Self-Determination.md#settings-and-commands).

Targeting:

- Looking directly at a visible follower within 30 m selects only that follower, using the same narrow sight/aim test as Hold Position and Go Go Go (0.15 m sphere, 4-degree alignment). With no looked-at follower, broadcasts to all eligible active followers. If the selected recipient fails eligibility or is loot-locked, the order does not redirect to the rest of the squad.

Behavior:

- Peaceful use clears current request command state and temporary combat aggression override. Combat use sets determination to 100%; Going Rogue Goons additionally receive the addon-owned 70% temporary aggression override.
- Enables patrol-radius intent in `FollowAction`.
- `FollowMe` / `Cooperation` clears this mode.
- Combat use does not create a request command; it only asks the current combat layer to stop anchoring behavior around the boss.
- Going Rogue Goons use that independence to pursue admitted contacts beyond normal escort caution. Knight leads, Pipe follows his published advance, and Birdeye closes to native sniper distance. Safe settled idle holds require a prepared navigation successor; useful fire, medicine, reloads, danger and explicit commands retain priority. Peaceful patrol and battle-wide override/reset lifetimes are unchanged.

### Cover Me

Input:

- `EPhraseTrigger.CoverMe`

Behavior:

- Broadcast to all active followers.
- Outside combat, disables patrol-radius mode by setting `CanPatrol` false.
- In combat, sets Self-Determination to exactly 20% without changing Aggression, cancels conflicting push pressure and issues one regroup using that determination's completion envelope.
- Repeating the same override does not rearm its destination/hold. Survival and medicine retain priority; peaceful use retains its existing patrol meaning.

Execution:

- `FollowAction` checks `followerData.CanPatrol` every update.
- When disabled, the action uses normal close follow/settle behavior.
- Normal automatic settling accepts cover and sampled fallback points only within `1.75m` vertically of both the boss and follower, matching peaceful Regroup's same-level tolerance. A follower on another floor keeps following toward the boss even inside the straight-line follow radius; a committed settle cover on the wrong level is released before selecting another point.
- If the direct chase request fails, follow retries at the sampled NavMesh point within `1.75m` vertically of the leader. The retry requires a complete NavMesh route. An active route can continue if the retry fails. Nearby cover is a fallback only when the follower has no active route, and it uses the same height and route checks.
- Before replacing a chase route that starts by pointing backward, follow checks whether it can safely join one of the first forward corners of the new route. If the connection is blocked and the follower is still advancing, it keeps its current route for up to 0.4 seconds and retries. A genuine leader reversal can take effect immediately. Door approaches use native path handling.
- Staggered follow starts after sustained travel of at least 4m while sprinting or 6m while walking. Short movements in place keep the existing settle behavior. While the player runs, followers refresh a nearby destination early and use the player's forward progress to decide when to slow down. When the player slows or stops, followers can keep sprinting inside the follow radius and walk the final 3.5m to their position. Doorways and unreachable offsets use the ordinary follow route.
- After the player stops, a follower within the follow radius can finish approaching its position for up to three seconds before returning to ordinary settling. The formation applies to peaceful follow of the human player. The Debug recorder captures the selected position, actual speed and native foliage contact.
- During peaceful follow or patrol, a follower walks a short step sideways when the player holds movement toward them at close range, including when their body blocks the player's movement. The step requires a clear route on the same level with room for the follower to stop. The follower pauses briefly to let the player pass before resuming their usual behavior.
- When enabled, `CanPatrol` is treated as patrol intent, not immediate patrol ownership:
  - before patrol arms, boss/player movement resets the patrol runtime gate and the follower behaves like normal follow
  - if the follower is outside normal follow range, the follower catches up with normal follow behavior before patrol can arm
  - after the boss/player has been still for about 5 seconds and the follower is in range, patrol runtime arms
  - once armed, the follower patrols around the current area using `patrolRadius`
  - while armed, small boss/player movement inside the patrol anchor radius does not cancel the current patrol point
  - if the boss/player moves about 20m from the patrol anchor, patrol runtime reanchors and the follower returns to normal follow until the stillness/range checks pass again
  - choose random reachable nav points inside the configured `patrolRadius`
  - avoid points too close to the boss or other followers
  - walk slowly between patrol points and pause 6-10 seconds at each point
  - run peaceful look/actions while waiting when available

## Out-Of-Combat Commands

### Hold Gesture

Input:

- `EInteraction.HoldGesture`

Command state:

- `SetHoldPosition(float.PositiveInfinity, crouch: true)`

Targeting:

- If boss is looking at a valid follower within hold distance, only that follower is commanded.
- Otherwise broadcasts to nearby visible active followers without enemies.

Execution:

- `GestureCommandAction.HandleHoldPosition()`
- Stops movement and keeps the follower in place while Hold is active.
- Forces crouch when configured by command state.
- Applies command look override if present; otherwise random look-around.
- Persistent until replaced, cleared, or interrupted by command management.

Picked-up follower behavior:

- Out of combat, recruited/picked-up followers obey without a personality acceptance roll, just like saved squadmates. Normal targeting, availability and safety gates still apply.
- Only in combat (including the existing combat handoff signals) do picked-up followers roll acceptance. Higher-level recruits are more likely to refuse with `Negative`; lower-level recruits are more likely to accept, with a small stable personality bias per follower.
- The same personality bias also feeds autonomous combat protection: less loyal pickups tolerate more distance from the player and are less likely to break their own fight to protect the boss.

2026-10-19 qualification: `tests/Verify-PeacefulCommandAcceptance.ps1` runs the production hold and aggression handlers with controlled combat/admission stand-ins (332 checks). Peaceful Stop/Hold and combat refusal paths are covered for recruits and saved squadmates; live three-follower command behavior remains to be retested.

### Stop Phrase

Input:

- `EPhraseTrigger.Stop`

Command state:

- `SetHoldPosition(float.PositiveInfinity, crouch: false)`

Targeting:

- Similar focused-then-broadcast routing to hold gesture, but phrase range is larger and uses phrase reaction checks.

Execution:

- Same `HoldPosition` request-layer action as hold gesture.
- Does not force crouch.

Picked-up follower behavior:

- Obeys without a personality roll out of combat. In combat, uses the same level/personality acceptance roll as the hold gesture.

Vanilla handling:

- Suppressed by `BotReceiverPhraseOverridePatch` for player-boss followers, so pitFireTeam owns the command.

### Come With Me Gesture

Input:

- `EInteraction.ComeWithMeGesture`

Out-of-combat command state:

- `SetComeCloser(10f)`

Targeting:

- Focused only. Boss must be looking at one valid follower within max distance and gesture visibility gates.

Execution:

- `GestureCommandAction.HandleComeCloser()`
- Snapshots boss position and boss pose at command start.
- Moves to within about 1.5m of the snapshotted boss position.
- If issued while the follower was in `HoldPosition`, `CompleteComeCloser()` restores `HoldPosition` after arrival.
- Otherwise it clears the command after a short arrival pause.

Combat variant:

- If the selected follower has an active combat enemy, the gesture stores `CombatComeToBossCover` instead of `ComeCloser`.

### There Gesture

Input:

- `EInteraction.ThereGesture`

Out-of-combat command state:

- `SetMoveToPoint(commandTarget, 0f)`

Targeting:

- Chooses the closest active follower within gesture command distance that can react to the boss gesture.
- Samples the boss interaction ray or planar look direction to a nav point.
- Uses `pitFireTeam.goToDistance` for normal out-of-combat target range.

Execution:

- `GestureCommandAction.HandleMoveToPoint(target)`
- Walks to the target.
- Validates path periodically.
- On arrival, stops and performs a short look-around before clearing the command.
- If a command look override exists, it looks at that override instead of random scanning. Normal out-of-combat movement uses a level forward bearing toward the NavMesh destination rather than staring at the ground point itself.

Combat variant:

- If the selected follower has an active combat enemy, the gesture stores `CombatMoveToPointTactical`.
- Combat target range is hard-limited to 30m from the boss and does not use `goToDistance`.

### Go Forward Phrase Outside Combat

Input:

- `EPhraseTrigger.GoForward`

Out-of-combat command state:

- Falls back to `SetMoveToPoint(commandTarget, 0f)` when the follower does not have an active combat enemy.

Targeting:

- Optional focused follower if boss is looking at one within phrase range.
- Otherwise iterates active followers.
- Uses the same point sampling as normal `There`.

Combat variant:

- Becomes `PushEnemy` when the follower has active combat enemy state. Ready SAINGrunts also accept a squad-selected, already-admitted target; see [addon Go Forward](../addon/docs/Commands.md#go-forward). Core tactics keep their per-follower target.
- An accepted combat Go Forward sets effective Aggression to 100% without changing Self-Determination. Go Go Go or aggregate combat end restores the saved value.
- Optional companion leadership may share a verdict across one command broadcast and replace an accepted push through a prepared, admitted-target handoff. Going Rogue gives Knight push leadership with local Big Pipe delegation; player Need Help and Regroup retain priority. See [Going Rogue command hierarchy](../going-rogue/docs/Knight-Combat.md#combat-command-willingness).
- Marksman/SAINShooter followers explicitly refuse combat Go Forward rather than acknowledging an unsupported push. Optional companion policy may define role-specific willingness and target-role relative combat power; Going Rogue Knight/Big Pipe factor their boss advantage against ordinary PMCs/Scavs into equipment confidence and known enemy threat. Birdeye refuses assault pushes. The addon owns the role factors; actual equipment, skills and health are unchanged.

### Regroup Phrase Outside Combat

Input:

- `EPhraseTrigger.Regroup`

Command state:

- `SetRegroup(20f)`
- Disables patrol-radius mode by setting `CanPatrol` false.

Targeting:

- Broadcast to active followers.
- Ignored for followers already close enough to boss on the same level, or healing.
- Patrol-radius mode is disabled before this ignore check, so `Regroup` still returns followers to normal follow mode even when no regroup movement command is created.

Execution:

- `GestureCommandAction.HandleRegroupNearBoss()`
- Picks a boss-near regroup target, preferring cover points near boss and falling back to spread destinations.
- Reserves regroup destinations through `CombatEvents` to reduce crowding.
- Runs when far enough, otherwise walks.
- Completes when within close nav distance and same-level tolerance.
- When peaceful regroup arrives or expires, the patrol layer selects a fresh action and resumes following when safe. This also applies to the regroup issued by Team Combine.

Combat variant:

- Core combat consumes `RegroupNearBoss` into `FollowerCombatRegroupObjective`.
- Combat dispatch may be handled by the [addon regroup adapter](../addon/docs/Commands.md#regroup-and-exit-located).

### Exit Located Phrase

Input:

- `EPhraseTrigger.ExitLocated`

Command state:

- `SetRegroup(20f, tightRegroup: true)`
- Uses the same ownership, interruption, same-level, and NavMesh safety rules as normal regroup.

Execution:

- Assembles eligible followers inside a tight extraction envelope around the boss.
- Prefers a nearby spread destination; if none is valid, moves directly toward the boss instead of selecting normal boss-near cover.
- Completes at `2.5m` NavMesh distance out of combat; core combat uses a `4m` tight envelope with path/floor arrival checks. The addon references this same base contract.
- Skips normal regroup's final boss-local cover acquisition.

### Loot Phrases

Field-recruited PMC/Scav loose firearm orders reuse [Give Gear upgrade evaluation](looting/Looting.md#recruited-follower-upgrade-bridge), including comparison against an occupied primary. Spawned/saved teammates retain the ordinary pickup path described below. Loose assignment may still choose any eligible follower, regardless of whether spawned teammates remain alive.

Loot and pickup selections enter `AIBossPlayer` through the player's `OnPhraseSay` event. Assignment diagnostics record the quick-menu action, live and stored targets, phrase arrival, follower eligibility, reservation, and final command state so a lost order can be located at its exact boundary.

A follower with an assigned pickup, body-loot, or container-loot reservation is command-locked until that work finishes or is interrupted. New boss orders skip that follower, so proximity selection such as `There` can choose the next available teammate instead.

Input:

- `EPhraseTrigger.LootGeneric`
- `EPhraseTrigger.LootWeapon`

Command state:

- `SetTakeLootItem(35f)`

Targeting:

- Requires `InteractableObjects.GetCurLootItem()`.
- Chooses the active follower with the shortest complete NavMesh path to the loot item.
- Ignores followers with enemies or active loot/pickup commands.
- Reserves taker ownership through `InteractableObjects.SetTaker(...)`.

Execution:

- `GestureCommandAction.HandleTakeLootItem()`
- Moves to loot.
- Checks inventory space and executes one pickup transaction.
- The follower acknowledges a reserved pickup with Roger and an OK gesture. If a loose weapon cannot be taken, the follower pauses at the weapon and says Negative about 2.5 seconds after arrival. Successful pickups proceed without that extra wait. Interrupting the order cancels the pending reply.
- For a commanded loose long gun, uses explicit destination order: ready first primary, otherwise empty second primary, otherwise backpack.
- When both shoulder slots are empty, a commanded loose detachable-magazine long gun may adopt only its compatible magazines and loose ammunition already carried in the follower's backpack. Magazine top-off or insertion and reload-safe vest/pocket placement settle before the normal live-readiness destination check; unrelated backpack cargo remains strict.
- If those fallback destinations are unavailable and first primary is empty, a non-dangerously-low inserted magazine permits last-resort first-primary placement; that visible right-shoulder weapon is always registered as the bot's usable primary.
- Releases pickup hand state before registering/selecting a first-primary weapon.
- Stores item through `InteractableObjects.StoreItem(...)` for squadmates.
- After a successful pickup, walks to a reachable uncrowded same-level point within 3m of the loot position before resuming normal follow or the previous hold order.
- Clears the command after a refusal or immediately if the order becomes invalid.

### Body Loot Phrases

For eligible field recruits, **Loot & Get Weapon** evaluates its selected weapon package through Give Gear, while **Loot & Get Gear** evaluates the corpse's complete offered kit, including weapons. Both then continue ordinary looting. The source exchange is staged and validated without opening an editor or changing player hands. These routes require no living spawned teammate; spawned teammates, normal searches and standalone Get Weapon/Get Gear keep their existing behavior. See the [command-loot contract](looting/Looting.md#recruited-follower-upgrade-bridge).

Input:

- `EPhraseTrigger.CheckHim`
- `EPhraseTrigger.LootBody`

Command state:

- `SetTakeBodyGear(75f)`

Targeting:

- Requires `InteractableObjects.GetCurBodyLootTarget()`.
- While any spawned teammate is alive, only spawned teammates can receive body-loot commands. If none remain alive, including raids started without spawned teammates, recruited/picked-up followers may receive them. Busy or distant living spawned teammates still block recruit assignment.
- Chooses the active follower with the shortest complete NavMesh path for teammate corpses.
- Chooses the active follower with the shortest complete NavMesh path of 22m or less for non-teammate corpses, ignoring followers with no free backpack/pocket grid space.
- Ignores followers with enemies or active loot/pickup commands.
- Reserves corpse ownership through `InteractableObjects.SetBodyLootTaker(...)`.
- Direct `Check Him` / `Loot Body` orders may revisit a corpse after a previous follower search completed.
- The completed-body marker is reserved for autonomous `Go loot` filtering, so automatic selection skips corpses already searched by a follower.
- A live corpse reservation still blocks duplicate assignment while another follower is approaching or looting it.

Execution:

- `GestureCommandAction.HandleTakeBodyGear()`
- Moves to the corpse.
- Checks whether at least one eligible item can be moved, plays the loot search sound, and waits briefly before moving items. Delay is based on the total grid cells searched from corpse pockets, backpack, and vest containers, with a short bounded cap so it reads as searching without matching full player search time.
- After the search delay, says one pickup-confirmation phrase when the first real non-dogtag loot move is queued, then waits a short beat before executing that move so the pickup confirmation does not run into `Ready`. `EPhraseTrigger.LootWeapon` means the executable plan makes a weapon the follower's combat primary during this search. Every non-primary weapon result, including second-primary support, holster, backpack cargo, future-potential packages, and under-ready left-shoulder holders, uses `EPhraseTrigger.LootGeneric`.
- Plans one live inventory transaction at a time.
- Teammate corpses use the protected recovery path:
    - uses empty compatible equipment slots as cargo space when possible, but does not swap or throw away the follower's current kit
    - tries backpack, rig, and pocket carry containers for the remaining body gear
    - treats backpacks and rigs as whole cargo: if the follower can carry the container, its contents ride with it; if the container cannot be carried, the command does not pull items out of it
    - pockets are not a movable cargo container, so pocket contents are still considered individually
    - in `Restricted`, skips roots that are protected follower equipment. Non-protected containers may carry protected descendants, and post-raid filtering strips those protected descendants before extraction or return delivery
- In `Immersive` and `Realistic`, protected-equipment skipping is not applied because fallen teammate gear is lootable in those modes.
- Non-teammate corpses use filtered looting:
    - tries to take the corpse dogtag first only for non-teammate USEC/BEAR bodies; dogtags bypass the min/max price filter but still require a valid backpack/pocket move
    - dogtag-only body looting still says `EPhraseTrigger.LootNothing`
    - checks backpack contents first, then pockets, then vest contents
    - normal filtered carry looting does not take the corpse's worn backpack as a container shortcut
    - when `Pickup Gear` is enabled, worn armor, armored rigs, tactical rigs, and headwear are priced and moved as whole trees before eligible fallback contents are considered
    - pocket and vest contents skip magazines during normal filtered looting so follower reload space is not disturbed; when `Pickup Weapons` or the weapon request enables acquisition, compatible loaded magazines from the loot source may move into tactical vest or pockets for the accepted weapon
    - loose armor plates remain excluded; an installed plate is a fallback candidate only after its parent armor/rig remains at the source, it passes `Pickup Gear` and price, and current durability is at least 50 percent of maximum
    - normal cargo weapons are priced and moved as whole weapon trees, including attached mods, instead of being stripped part by part; missing-primary acquisition ignores min/max price; all primary/secondary/holster acquisition requires `Pickup Weapons` or the matching one-shot request, with no extra toggle
    - with weapon pickup enabled by setting or request, an empty-primary long gun equips only when its inserted magazine plus compatible loaded fast-access magazines satisfy the readiness policy
    - if the found detachable-magazine weapon has an empty magazine slot, the most-loaded compatible source magazine is inserted through a real inventory transaction before normal weapon planning resumes; the existing loaded-weapon rules then decide fitting spares and weapon destination from live inventory
    - an under-ready empty-magazine package remains ordinary potential cargo and still requires `Pickup Weapons`, whole-tree price, and backpack fit
    - successful empty-primary weapon equip rebuilds the follower weapon-manager primary info and requests a main-hand switch so combat can use the new weapon
    - with `Pickup Weapons` enabled, a working first primary, and an empty second primary, a usable found long gun becomes a registered vanilla support weapon; only compatible source magazines that fit fast access while preserving reload landing space join it, and this non-primary result uses `EPhraseTrigger.LootGeneric`
    - once first and second primary are occupied, later long guns are ordinary filtered cargo and cannot recruit compatible magazines through the future-primary package bypass; an occupied holster applies the same boundary to pistols
    - other weapons that do not qualify for equipment still try an empty compatible slot, such as holster, then fall back to backpack/pocket space
    - tactical vests may fill an empty compatible slot when `Pickup Gear` or the matching gear request is active; occupied equipment is never replaced in any loadout mode
    - category filters from `Looting Settings` are checked before price for ordinary cargo: `Pickup Food`, `Pickup Meds`, `Pickup Valuables`, `Pickup Weapons`, and `Pickup Gear`; corpse dogtags and missing-primary acquisition bypass these category filters, but all weapon acquisition still requires `Pickup Weapons` or the matching request
    - compatible loaded magazines moved as support for an accepted weapon equip bypass the normal loot filters entirely; they must be loaded, safe to take, and able to fit in tactical vest or pockets with the shared reload reserve preserved; overflow stays at the source
    - with normal weapon work authorized by `Pickup Weapons`, equipped detachable-magazine weapons may top off empty or partial compatible vest/pocket magazines; selective requests prepare only their chosen package; the primary is maintained first, then an equipped secondary may use unresolved ammunition without changing slots or hands
    - a looted secondary may top off only magazines registered to its accepted weapon package, so shared magazine compatibility cannot make it consume the primary weapon's magazines; carried loose ammunition is used first, and searched-source rounds follow the loadout ownership rules
    - an equipped secondary may also take compatible loaded source magazines into tactical vest or pockets; loaded cartridges must match the weapon, every successful move registers the magazine to the secondary, and combined primary/secondary reload landing space is preserved
    - compatible secondary magazines that cannot pass the reload-safe fast-access plan remain at the body instead of becoming ordinary backpack cargo
    - ordinary cargo item price is compared once against `Looting Settings -> Minimum Price` and `Maximum Price`; `0` disables that bound; money ignores these price bounds when `Pickup Valuables` is enabled
    - non-weapon successful moves only target the follower's backpack and pockets, never the follower's rig
- Stores successful cargo moves through `InteractableObjects.StoreItem(...)` for squadmates. Additive equipped gear moves are also stored in `Restricted`; Immersive/Realistic equipped gear can persist as the teammate's kit instead.
- On completion, says `EPhraseTrigger.Ready` when at least one non-dogtag item was moved, `EPhraseTrigger.Negative` when eligible loot existed but no executable move could be built, or `EPhraseTrigger.LootNothing` when no eligible non-dogtag item existed.
- Once searching starts, normal replacement commands are ignored until the loot command completes; combat, timeout, and safety invalidation can still stop the command.
- After successful looting, walks to a reachable uncrowded same-level point within 3m of the corpse before resuming normal follow or the previous hold order.
- Clears command immediately on failure or invalid state.

### Container Loot Phrase

Input:

- `EPhraseTrigger.LootContainer`

Command state:

- `SetTakeContainerLoot(75f)`

Targeting:

- Requires `InteractableObjects.GetCurLootContainerTarget()`.
- Direct `Loot Container` orders may revisit a container after a previous follower search completed.
- Autonomous `Go loot` selection skips containers marked completed by a follower.
- A live container reservation still blocks duplicate assignment while another follower is approaching or looting it.
- Container-loot commands follow the same roster rule as body-loot commands: spawned teammates only while any is alive; recruits are eligible once none remain alive.
- Chooses the active follower with the shortest complete NavMesh path of 22m or less, ignoring followers with no free backpack/pocket grid space.
- Ignores followers with enemies or active loot/pickup commands.
- Reserves container ownership through `InteractableObjects.SetContainerLootTaker(...)`.

Execution:

- `GestureCommandAction.HandleTakeContainerLoot()`
- Moves to the container.
- Opens the container if it is shut.
- Checks whether at least one eligible item can be moved, plays the loot search sound, and waits briefly before moving items. Delay is based on the total grid cells in the container tree, with a short bounded cap so it reads as searching without matching full player search time.
- After the search delay, says one pickup-confirmation phrase when the first real loot move is queued, then waits a short beat before executing that move so the pickup confirmation does not run into `Ready`. `EPhraseTrigger.LootWeapon` means the executable plan makes a weapon the follower's combat primary during this search. Every non-primary weapon result, including second-primary support, holster, backpack cargo, future-potential packages, and under-ready left-shoulder holders, uses `EPhraseTrigger.LootGeneric`.
- Searches container contents through the same filtered-loot planner used for non-teammate bodies.
- Applies `Looting Settings` category filters before price for ordinary cargo: `Pickup Food`, `Pickup Meds`, `Pickup Valuables`, `Pickup Weapons`, and `Pickup Gear`.
- Compares each ordinary cargo candidate item tree against `Looting Settings -> Minimum Price` and `Maximum Price`; `0` disables that bound. Money ignores these price bounds when `Pickup Valuables` is enabled.
- With `Pickup Gear` enabled, helmets, armor, armored rigs, and tactical rigs found in a container are tried as complete cargo trees first. If armor or a rig stays at the source, its eligible contents are reconsidered individually; installed plates additionally require at least 50 percent durability, while loose plates remain excluded.
- Moves non-weapon candidates only into the follower's backpack and pockets, never the follower's rig.
- Normal cargo weapons are priced and moved as whole weapon trees. With weapon pickup authorized by setting or request, a long gun can equip into an empty first-primary slot without min/max price when its loaded state and compatible fast-access magazines satisfy readiness. A working-primary follower may add a registered second-primary support weapon only when weapon pickup is authorized and second primary is empty. For an empty magazine slot, the most-loaded compatible body/container magazine is inserted first as a staging transaction, then the same live loaded-weapon planner decides its destination. Once a primary or Pickup-Weapons-authorized support plan is accepted, compatible loaded source magazines bypass normal loot filters only while they fit reload-safe fast access.
- Equipped-weapon magazine top-off follows the same body-loot rule: `Pickup Weapons` authorizes normal weapon maintenance; selective requests prepare only their selected package; the primary is maintained first, then an equipped secondary may use unresolved ammunition without changing slots or hands.
- A looted secondary may top off only magazines registered to its accepted weapon package. Carried loose ammunition is preferred; searched rounds may fill tracked looted magazines in every mode, while protected original magazines accept searched rounds only in Immersive/Realistic. No loaded cartridge is removed or replaced.
- An equipped secondary may take compatible loaded container magazines into tactical vest or pockets after loose-ammo maintenance. Every move is recalculated from settled inventory, preserves primary and secondary reload landing space, and registers the moved magazine to the secondary; overflow remains in the container.
- When a later search supplies compatible ammunition for a tracked secondary or backpack weapon candidate, acquired inserted/source magazines are topped off first, operational magazine placement and readiness are then recalculated, and only the remaining accepted loose rounds enter the normal protected ammo-storage order.
- Successful empty-primary weapon equip rebuilds the follower weapon-manager primary info and requests a main-hand switch so combat can use the new weapon.
- Once first and second primary are occupied, later long guns are ordinary filtered cargo and do not automatically take compatible magazines. An occupied holster applies the same rule to later pistols. With `Pickup Weapons` enabled, other eligible weapons may still use an empty compatible slot before backpack/pocket fallback.
- Tactical vests follow the same narrow gear rule: fill an empty tactical vest slot directly in any mode, or replace an occupied vest only in Immersive/Realistic when the found vest is a protection upgrade, the old vest has no non-plate contents, and the old vest can be moved as a whole tree into the backpack first.
- Missing-primary acquisition and implemented true swaps bypass min/max price and the `Pickup Weapons` category filter. Optional second-primary/holster weapon additions require `Pickup Weapons`; ordinary weapon and wearable cargo fallbacks respect their separate category filters plus price.
- Closes the container on normal completion. Combat, timeout, or safety interruption can leave it open.
- Stores successful cargo moves through `InteractableObjects.StoreItem(...)` for squadmates. Additive equipped gear moves are also stored in `Restricted`; Immersive/Realistic equipped gear can persist as the teammate's kit instead.
- On completion, says `EPhraseTrigger.Ready` when at least one item was moved, `EPhraseTrigger.Negative` when eligible loot existed but no executable move could be built, or `EPhraseTrigger.LootNothing` when no eligible item existed.
- Once searching starts, normal replacement commands are ignored until the loot command completes; combat, timeout, and safety invalidation can still stop the command.
- After successful looting, walks to a reachable uncrowded same-level point within 3m of the container before resuming normal follow or the previous hold order.
- Clears command immediately on failure or invalid state.

### View Backpack Quick Interaction

Input:

- custom `EPhraseTrigger` value `CustomPhrases.ViewBackpack`
- exposed through the lower-left quick interaction panel as `View Backpack`

Targeting:

- Uses `TeammateBackpackInspection.CanShowQuickInteraction(...)`.
- Requires the player to look at an alive spawned squadmate within the close interaction range.
- Filters to `BotFollowerPlayer.IsSquadMate`, so recruited/picked-up allies are not valid backpack targets.
- Requires the target to have a searchable item in the `Backpack` equipment slot.
- Does not overlap with follower healing or active/pending follower loot-pickup work.

Execution:

- `QuickPanelPatch` keeps the custom phrase available and refreshes whether it can be shown.
- `QuickMumbleStartViewBackpackPatch`, the native dropdown selection callback, and `PlayerPatch.PlayPhraseOrGesture` share `FollowerQuickInteractionRouter`, routing the phrase to `TeammateBackpackInspection.TryOpenFromQuickInteraction(...)` without voice playback.
- Keybindings and press/release/continuous configuration belong to EFT's Controls settings. No shared-key customization is added; the existing custom quick-action dispatch is retained.
- Opens the target follower's live backpack through `GamePlayerOwner.ShowInventoryScreenLoot(...)`.
- Marks the backpack tree searched/known for the local raid session, without permanently examining unknown templates for the player.
- Persists raid-local searched/known state for item trees moved into the open backpack, so a nested container keeps its revealed contents if it is later moved back to the player.
- Sets `BotFollowerPlayer.IsBackpackInspectionActive`, which makes follow/patrol logic hold the follower still while the backpack screen is open.
- Closes the inspection if the player dies, the target becomes invalid, the follower starts healing/pickup work, or combat pressure appears (`HasKnownEnemy`, `Memory.HaveEnemy`, or `Memory.IsUnderFire`).

Loot tracking:

- On close, new items placed into the follower backpack are registered through `InteractableObjects.StoreItem(...)` so they behave like handed-over follower loot.
- Previously tracked items removed from the backpack are unregistered through `InteractableObjects.RemoveStoredItem(...)` so post-raid return handling does not duplicate items the player already took back.

### Swap Gear Quick Interaction

- Custom `EPhraseTrigger` value `CustomPhrases.SwapGear` appears in the lower-left quick interaction dropdown when looking at a living active follower within View Backpack's 2.5m range and 18-degree look cone.
- Only spawned squadmates belonging to the player are eligible; a backpack is not required. Field recruits are excluded from both the prompt and direct/bound editor opening to prevent stripping their gear.
- View Backpack remains the prioritized quick action when both are available. Recruits remain excluded from View Backpack as well.
- Like View Backpack, Swap Gear hides while the follower has active or pending healing work. Direct opening still uses the editor's existing healing safety gate.
- Selecting Swap Gear silently opens a staged equipment exchange, with Apply Changes centered above the helmet slot between LOOT and the follower's name. Both inventories are cloned; only Apply can transfer original items and refresh the bot. Closing without Apply discards the draft.
- The follower exposes both shoulder weapon slots, holster, tactical vest and all contents, body armor and individual plates, helmet, face cover, eyewear, earpiece and the whole backpack slot without its contents. All other follower slots stay hidden/inaccessible. Player inventory visibility remains normal. Discard is disabled, including its shortcut.
- This is manual equipment exchange, independent of loot pickup settings and automatic upgrade comparison. Whole armored-rig to separate armor/vest arrangements are supported. See [Swap Gear](Swap-Gear.md) for transaction, ownership and pending runtime qualification.
- The quick tap, native dropdown selection, and menu/bound-action routes consume the custom interaction through the same router instead of sending an unknown phrase to EFT speech.

### Open Door Phrase

Input:

- `EPhraseTrigger.OpenDoor`

Command state:

- `SetOpenDoor(12f)`

Targeting:

- Requires `InteractableObjects.GetCurDoor()`.
- Locked doors produce a nearby `Negative` response and do not create a command.
- Chooses closest active follower to the door.
- Ignores followers with enemies.
- Reserves opener ownership through `InteractableObjects.SetOpener(...)`.

Execution:

- `GestureCommandAction.HandleOpenDoor()`
- Samples nav point near door, moves there, and calls `BotOwner.DoorOpener.Interact(...)`.
- Clears command when interaction ends, door is already open, path is invalid, timeout hits, or target disappears.

## Core Combat Commands

### Hold Position Phrase In Combat

Input:

- `EPhraseTrigger.HoldPosition`

State:

- Does not create `FollowerCommandType.HoldPosition`.
- Applies `BotFollowerPlayer.SetTemporaryCombatAggressionOverride(0f)`.

Behavior:

- Core combat reads `EffectiveCombatAggression` through `FollowerCombatCommon.GetAggression01()`.
- Determination remains unchanged. Combat percentage overrides survive individual follower handoffs until aggregate squad combat ends; see [Self-Determination](Self-Determination.md).
- Rifleman/default behavior becomes less proactive and more defensive/regroup-oriented.
- Marksman suppresses proactive close-search/auto-search behavior.
- Defensive survival behavior still wins: immediate fire, dogfight, healing, boss protection, and other urgent actions can still run.
- Only in combat may picked-up followers refuse this hold with `Negative`; higher-level and more independent recruits are more likely to ignore the order. Issuing the phrase peacefully does not roll acceptance.

Addon behavior: see [SAIN addon commands](../addon/docs/Commands.md).

Vanilla handling:

- Suppressed by `BotReceiverPhraseOverridePatch` for player-boss followers.

### Go Go Go Phrase In Combat

Input:

- `EPhraseTrigger.Gogogo`

State:

- Clears both temporary Aggression and Self-Determination overrides.

Behavior:

- Returns followers to both saved percentages; it does not substitute hardcoded default values.
- Does not create `FollowerCommandType` state.

Vanilla handling:

- Suppressed by `BotReceiverPhraseOverridePatch` for player-boss followers.

### Push Enemy

Input:

- `EPhraseTrigger.GoForward` while follower has an active combat enemy.

Command state:

- `SetPushEnemy(...)`, consumed by combat into a durable ordered-push objective

Picked-up follower behavior:

- Picked-up followers can now accept or refuse the ordered push instead of always refusing it.
- Acceptance is based on a personality-weighted roll using follower level versus player level and follower gear power versus the current enemy's gear power.
- Combat `There` uses this same acceptance roll for ordinary picked-up members, then retains the selected point as `CombatMoveToPointTactical`; it does not become an enemy push or set Aggression to 100%. Saved squadmates retain point-order acceptance. Going Rogue overrides willingness for all three Goons so valid combat point orders are always accepted, including Birdeye.
- Better gear relative to the enemy increases push acceptance.
- Lower-level picked-up followers are more likely to get scared and refuse; higher-level picked-up followers may refuse because they are cocky or independent.
- Outside direct orders, the same personality model makes picked-up followers less boss-centered than saved squadmates. Low-protection pickups delay autonomous regroup and may ignore boss-under-attack support opportunities.
- `On Your Own` remains accepted; it is the player cutting the recruit loose, not bossing them around.

Core behavior:

- `FollowerRequestLayer` refuses to consume it.
- Core combat consumes it into `FollowerCombatOrderedPushObjective`.
- Rifleman/default latches the current combat enemy as the ordered kill target.
- The objective keeps effective ordered-push pressure active until that target dies or becomes unrecoverable.
- Medical, reload, and immediate survival actions may interrupt the current action, but they do not clear the ordered target. Active or pending medical work blocks new push phases until heal logic starts or the medical work clears.
- Boss-under-attack/help retargets do not cancel the ordered target; only point-blank self-defense may temporarily take over the current action.
- Explicit new boss orders can cancel ordered push. Combat `CoverMe` and `NeedHelp` request ordered-push cancellation before their own support behavior runs.
- Ordered push tries committed firing-position movement first, then falls back to `FollowerCombatPush.EngageEnemy(Ordered)`.
- After reaching an ordered firing-position pressure point, core combat honors the shared arrival hold before selecting another pressure point, so unreachable/marksman-style contacts are fought from the best reached point instead of causing immediate point-reselect churn.
- Push movement is committed as `push.*` and keeps enemy retention refreshed.
- Regroup/suppression/need-sniper objectives can be interrupted by a push order, which activates the ordered-push objective.

Marksman behavior:

- Generic push is not a direct marksman assault.
- Combat Go Forward explicitly answers Negative for ordinary Marksman/SAINShooter followers instead of storing an unsupported push. Point movement remains a separate order. Marksman support retains its own suppression/reposition behavior.

Addon push: see [SAINGrunt Go Forward](../addon/docs/Commands.md#go-forward).

### Regroup In Combat

Input:

- `EPhraseTrigger.Regroup` while combat regroup context exists.
- `EPhraseTrigger.ExitLocated` uses the same objective in tight extraction mode.

Command state:

- `SetRegroup(20f)`

Core behavior:

- `FollowerCombatLogicBase` consumes it into `FollowerCombatRegroupObjective`.
- Objective owns movement until complete or replaced.
- Hot contact uses `attackMoving` toward bossward cover or fallback boss destination.
- Cooled contact uses `goToPoint` through `CombatRegroupRunAction`.
- Completion requires the conservative larger of direct and valid NavMesh distance to be inside the boss radius, plus same-level tolerance.
- Push or suppress orders can end regroup and return to primary/suppression behavior.

Addon behavior: see [SAIN addon commands](../addon/docs/Commands.md).

### Suppress Enemy

Input:

- `EPhraseTrigger.Suppress`

Command state:

- `SetSuppressEnemy(6f)`

Targeting:

- If a visible hostile is within the boss's tight crosshair cone, the closest available follower already holding that exact profile as `GoalEnemy` receives the order.
- If nobody owns the directed target, one follower within `30m` may be retasked only when his own enemy is missing/dead or has been out of personal sight for more than two seconds. Target registration and `GoalEnemy` promotion then use the existing explicit-contact path.
- If no visible hostile is under the crosshair, eligible followers may suppress together, but each uses only his own living `GoalEnemy`; the command does not substitute an arbitrary boss-visible enemy or raw look-ray point.
- Follower-local squad suppression skips followers already healing, under immediate fire pressure, actively shooting, dogfighting, or moving/fighting in an emergency.
- Squad suppression allows no more than one grenadier. The selected grenadier is scored by its own usable hostile target distance, direct launch lane, friendly impact safety, and friendly lane safety.
- Rifleman/default followers use suppress-capable current weapons. A directed same-target Marksman may accept with a loaded automatic second primary; without a crosshair target, Marksmen join only when there is no active Rifleman/default in the squad.
- A directed order that cannot find a matching/safely retaskable follower, and a follower-local order with no viable suppressor, produces one `Negative` response.
- Suppression acceptance requests native `Covering` plus an OK gesture; refusal requests `Negative` plus a No gesture. These explicit replies bypass the ambient group-talk cooldown, while native actor speech scheduling and silence remain authoritative. A busy looter may refuse without replacing the loot task. Debug recording captures receipt, debounce, follower-local busy/weapon exclusions and `responseRequested`; requesting a reply does not establish that an audio clip played.

Core behavior:

- `FollowerPmcCombatLogic` marks `SuppressEnemy` consumable.
- Directed suppression retains the requested enemy profile through command consumption and restores that tracked living enemy before objective activation if another target setter changed `GoalEnemy` in the meantime.
- `FollowerCombatLogicBase` validates weapon/enemy and activates `FollowerCombatSuppressionObjective`.
- The objective tries dogfight/heal first, then launcher support from the current position or a suppress-from point, then weapon suppression from the current position or a suppress-from point. Marksman fallback suppression can switch to a loaded automatic second primary before planning the weapon burst.
- Ordered weapon suppression accepts only a direct lane or the explicit foliage-only obstruction classifier. Hard world geometry rejects planning, and the action revalidates that same boundary immediately before every shot, including after reaching a suppress-from point.
- If no launcher or primary support action can be created, the follower answers `Negative`.
- Command is cleared on consume, rejection, completion, missing enemy/target, blocked lane, or weapon rejection.

### Need Sniper

Input:

- `EPhraseTrigger.NeedSniper`

Command state:

- `SetNeedSniper(10f)`

Targeting:

- Boss first seeds contact through `ProcessContactCommand(...)`.
- Only marksman followers receive the command.
- Rejects with `Negative` when marksman is busy with own immediate fight or needs/heals medical work.
- Clears temporary combat aggression override when accepted.

Core behavior:

- `FollowerSniperCombatLogic` marks `NeedSniper` consumable.
- `FollowerCombatLogicBase` rejects if healing, under fire, recently hit, or point-blank visible shootable threat.
- Accepted orders activate `FollowerCombatNeedSniperObjective`.
- Objective tries immediate shoot, current cover fire, support firing cover, or firing-position movement.
- The sniper checks both flanks and can pass the player for a shot. Retries explore fresh angles under the shared [marksman range rules](Combat-Tactics.md#marksman-firing-positions).
- Arrival arms a short `sniper.NeedSniper.positionHold`.
- An arrival's original two-second deadline survives a temporary shot action. If the firing lane is lost before that deadline, shared firing safety stops the shot and the objective resumes its committed arrival hold; renewed shots do not extend the deadline. Distance regroup cannot take ownership merely because a short firing opportunity appeared. Immediate fire before arrival still completes the order normally.
- Completes/rejects when enemy disappears, no lane exists after retry, the arrival window finishes, a direct shot is available outside that window, or stronger survival interrupts.

### Need Help

Input:

- `EPhraseTrigger.NeedHelp`

State:

- Does not create `FollowerCommandType`.

Behavior:

- Finds closest valid enemy from boss-tracked enemies, boss group enemies, boss visible contact enemies, and SAIN contact fallback.
- Marks boss logic as manually under attack by that enemy.
- Requests ordered-push cancellation before applying the new support signal.
- Calls `PrioritizeEnemy(...)` for each active follower.
- Core combat reacts through existing boss-under-attack protection/support routing.

### Combat Come With Me

Input:

- `EInteraction.ComeWithMeGesture` while selected follower has active combat enemy.

Command state:

- `SetCombatComeToBossCover(8f)`

Core behavior:

- This command interrupts hold/settle states and ordinary combat movement.
- Hold end paths break for the command:
  - committed arrival holds
  - default cover holds
  - default committed holders
  - marksman holds
  - base combat hold
- Heal-related relocation is protected and can defer the command until the command expires or movement finishes.
- On consume, `FollowerCombatCommon.TryCreateBossCoverAttackMovingDecision(...)` finds boss-local cover using `CombatDistanceConfiguration.GetBossCoverSearchRadius()`. A selected cover must bring the follower at least one meter closer to the boss than its current position; if no qualifying cover exists, the command uses the direct boss-approach fallback instead of moving sideways or away.
- The decision is forced to `BotLogicDecision.attackMoving` because the action expects a cover point.
- If neither a qualifying boss-local cover nor a valid direct boss-approach path exists, the follower says `Negative` and plays `NoGesture`.

### Combat There

Input:

- `EInteraction.ThereGesture` while selected follower has active combat enemy.

Command state:

- `SetCombatMoveToPointTactical(commandTarget, 8f)`

Targeting:

- Closest active visible follower within gesture command distance.
- Command point is sampled from boss ray/look direction.
- Hard-limited to 30m from boss; it does not use `goToDistance`.

Core behavior:

- Same hold/settle and movement-interrupt rules as combat `ComeWithMe`.
- On consume, `FollowerCombatCommon.TryCreateBossCommandTacticalPointDecision(...)` sets `GoToSomePointData` and returns `BotLogicDecision.goToPointTactical`.
- Invalid target produces `Negative` and `NoGesture`.
- Confidence controls willingness only. Gesture reception/range, loot reservations, the 30m point limit, navigation validity, protected medical relocation and shot safety retain their own gates. The optional [Going Rogue policy](../going-rogue/docs/Knight-Combat.md#combat-command-willingness) supplies Goon exceptions without changing their recruited-member classification.


## Receiver Patches And Vanilla Forwarding

Mod-owned phrases suppressed from vanilla follower receiver handling:

- `Stop`
- `HoldPosition`
- `Gogogo`
- `Suppress`
- `NeedSniper`
- `NeedHelp`
- `OnYourOwn`
- `CoverMe`

Mod-owned gestures suppressed from vanilla follower receiver handling:

- `ComeWithMeGesture`
- `HoldGesture`
- `ThereGesture`
- `CustomGestures.OverThere`

Unhandled phrases and gestures are still forwarded to follower receivers from `AIBossPlayer`, so vanilla behavior can continue for commands pitFireTeam does not own.

## Menu Notes

`GestureMenuPatch` injects/modifies menu entries and labels for:

- custom `TeamStatus` phrase
- custom `OverThere` gesture
- `OnRepeatedContact` display text
- optional `hideUnsupportedCommands` filtering for PMC players; player Scavs retain their full native phrase groups. Reused menus rebuild their phrase groups when switching between PMC and Scav so prior filtering cannot carry into the next raid.

The in-raid hand gesture panel uses fixed positions. When the unlocked gestures leave at most one position free, Over There sits beside the upper row outside the native layout so all native gestures can keep their positions. The settings menu uses a separate grid that grows as gestures are added.

The menu is not authoritative for command behavior. It only controls what the player can see/select and how labels are localized.

## Cleanup Rules

Common command cleanup cases:

- `TryGetActiveCommand(...)` hides queued `PushEnemy` while healing and clears other commands while healing or after timeout.
- `ContactEnemy:RegisterContactEnemyForFollower` clears most request commands when combat enemy state appears.
- `FollowerRequestLayer` clears most known-enemy request commands before combat takes over.
- `GestureCommandAction` clears movement commands on arrival, invalid path, invalid target, danger, healing, grenade/BTR avoidance, and interaction failure.
- Core combat objectives clear command state when consuming or rejecting objective commands.
- Combat gesture orders are cleared when consumed, invalid or expired; accepted orders replace ordinary combat movement while medical relocation is protected.

## Debug recruit spawning

`fs_spawnfollower` and `fs_spawnscavfollower` are compiled and registered only with the `DEBUG` symbol. In a raid they share the existing game-session bot-generation/activation flow near the player, then convert the bot with `squadMate: false`. These are field recruits for Give Gear testing, not spawned/saved squadmates; normal recruit initialization and inventory ownership apply.

- `fs_spawnfollower`: in Allegiance, independently chooses USEC or BEAR with equal probability per invocation; in Guns for Hire, matches the player's faction. Generation retries preserve that requested faction/role rather than substituting a Scav. For the current backpack-swap test, a generated PMC keeps its normal worn kit but receives a Beta 2 filled completely with loose bolts (30 in its standard 5×6 grid; respects runtime grid resizing). This replaces only the unactivated test profile's generated backpack and its contents, with fresh item IDs; it does not copy 52sierra's lost kit or change live followers/shared templates. The replacement assets are loaded before activation. Offer an empty Attack 2 or Blackjack through Give Gear to exercise content migration and old-backpack cargo/drop handling. This test setup does not fix the handover bug.
- SPT intentionally returns generated PMC profiles with raw side `Savage`. The direct Debug spawn applies SPT's normal `ChooseProfile` role-based correction (`pmcBEAR` → BEAR, `pmcUSEC` → USEC) before activation. Only a genuinely wrong/missing role or incompatible final side is rejected; raw `Savage` on a matching PMC role is not an error.
- `fs_spawnscavfollower`: always requests a regular Savage/assault recruit with its normal generated equipment; no special rig, backpack or headwear override. In Allegiance it has a selected-friendly encounter identity and a locked, independent native Scav group before conversion, enabling the normal companion diplomacy and Fence cargo-capture path. Outside Allegiance it remains a field follower; this command does not enable Allegiance-only cargo/diplomacy rules in other modes.

A command-created PMC has a raid-local Debug invitation marker. On living post-raid capture it can submit a candidate even if the ordinary pickup-invitation setting is disabled. The Debug server still validates the candidate, filters Restricted protected equipment, captures the actual current kit and calculates/logs the ordinary donation-adjusted chance, but bypasses that recruit's chance roll. It prioritizes marked recruits within the existing one-invitation-per-raid selection; multiple command-created PMCs do not produce multiple invitations from one capture. Normal recruits keep their ordinary settings/chance and Scavs never gain a PMC invitation.

The command handlers, faction policy, test encounter registration, spawn entry point, marker and server bypass are absent from Release builds. Both client and server must be Debug for the deterministic test invitation. No roster entry is created until the normal invitation is accepted. Existing `fs_spawnscav` remains the separate enemy-spawn command and is unchanged.

## Follower teleport placement

The Debug teleport command samples spread positions only on the player's nearby NavMesh level, checks a direct NavMesh connection, ground support and standing capsule clearance, and preserves spacing. If no safe spot is found, that follower stays in place. No fallback may select another floor or an unsupported exact player position. Placement diagnostics include player and target positions.
