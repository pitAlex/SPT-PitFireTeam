# SAIN addon commands and status

**Base contract:** [Core commands](../../docs/Commands.md). Core owns phrase/gesture input, targeting, range/visibility checks, command state and peaceful request execution. This document describes how a ready SAINGrunt consumes those commands during addon combat; it does not redefine core input rules.

[SAINShooter](SAINShooter.md#commands-regroup-and-lifecycle) shares gestures, regroup, status and lifecycle. Its Need Sniper, Go Forward, suppression and independent-mode differences are described there; the assault/aggression rules below describe SAINGrunt.

## Explicit Contact and friendly targets

Core owns Contact candidate eligibility, including protected roles, player/teammate exclusions, existing fights and perception. For an accepted prioritized, goal-promoting contact on a ready addon tactic, `SainContactEnemyBridge` changes only that registration's `Enemy.MakeEnemy` call from the ambient cause to Core's existing explicit `addPlayer` cause. This permits a commanded neutral Scav to become an enemy through the normal group API before Core seeds its report and synchronizes SAIN. Non-promoting contacts, automatic/non-prioritized reports, ordinary bots, Core tactics and unready-addon fallback retain the original call.

After confirmed group admission, the adapter removes stale ally/neutral membership for that exact target, including inconsistent pre-existing enemy entries. SAIN's native ally cleanup can therefore no longer discard the commanded contact for that reason. The registration hook does not add reverse hostility or mutate shared presets. `sainContactOverride` records target identity, prior ally/neutral membership and admission without evaluating decisions.

While Core's prioritized Contact retention is active, the existing native `SelectEnemy` result adapter prefers the exact accepted record over another hidden contact. This runs before native goal publication, keeping combat and the marker on the reported target. The record must still be eligible in Core and known, active and positioned in SAIN. Existing objective preferences and native visible/shootable threats, dogfight, recent damage, incoming fire and medicine retain priority. Expiry, death or loss of knowledge restores normal native selection. Selection never refreshes evidence or grants sight/fire permission. Controlled raid qualification remains required.

## Aggression commands

- **Hold Position:** temporary 0% aggression, mapped to Coward combat policy.
- **Go Forward:** temporary 100% aggression, mapped to GigaChad, plus the retained push objective below.
- **Go Go Go:** restores saved aggression and releases the push objective through the existing cancellation path.

Speech, begging, fake death, taunting, assignment and mechanical proficiency are excluded from the personality mapping. See [Personalities and aggression](Personalities-and-Aggression.md).

## Go Forward

Core resolves one target for ready SAINGrunts at the spoken order: prefer an eligible enemy in the player's facing direction, using actual player visibility or existing follower last-known reports; if exactly one known enemy remains, use it for every eligible Grunt. A focused-follower order stays focused. Different visible personal threats keep priority. A shared target must be a follower's accepted EFT goal or already admitted by its group. Core tactics retain their own per-follower command behavior. Accepted orders capture that target in `SAINFollowerPushObjective`; no core `PushEnemy` remains pending. If SAIN has forgotten this accepted target, the addon supplies one command-time report at the selected remembered point, never the hidden live transform; decision polls and same-target orders during the active objective do not refresh it. The addon replaces prior push/regroup/relocation intent and uses the [shared approach, risk and interruption contract](Combat.md#push-objectives). Core command eligibility and recruit restrictions remain authoritative. Native useful fire, urgent combat and medicine may interrupt execution without deleting the order. Confirmed death, cancellation/replacement, release or expired contact grace end it.

If an automatic push already failed, the first explicit same-target order starts a fresh ordered attempt. A productive automatic advance keeps its current leg and elapsed budget. Further orders against that same ordered target preserve its contact deadline and failure limits, so repeating Go Forward cannot create an automatic retry loop.

## Suppress

SAINGrunt consumes Core's accepted suppression command into a bounded Squad-layer objective. It retains the requested known target, can use Core's fresh-report fallback when SAIN has no usable suppression point, and uses native firing with shared foliage/hard-cover and friendly-lane safety. It ends after up to two seconds of actual fire or the attempt deadline. It can prepare one native firing position when the current lane is unavailable, and checks for a stable safe firing lane during approach. Survival and medical work pause the accepted order within its unchanged deadline; replacement orders and contact loss cancel it. Grenade launchers are excluded. SAINShooter supports Core's eligible automatic secondary/holster command fallback with bounded weapon preparation. See [squad suppression and ally support](Squad-Support.md) for the full adaptation and limits.

## Regroup and Exit Located

The addon consumes `RegroupNearBoss` once into its squad objective, including tight Exit Located. It uses the same core arrival distances with native path/floor checks. Survival work can interrupt it without cancelling intent; peaceful regroup stays core-owned. [Combat regroup](Combat.md#regroup) describes automatic admission, movement and publication handling.

## There and Come here

Ready SAINGrunt followers now consume the existing `CombatMoveToPointTactical` and `CombatComeToBossCover` commands through `SAINFollowerRelocationObjective`, before push/regroup and ordinary native squad work. The existing player gesture routing, selected follower, visibility/range checks and 30m There limit are unchanged. Peaceful commands stay Core-owned.

- **There:** complete-path tactical walking to the sampled command point, with destination reservations. The point stays fixed when the player moves.
- **Come here:** bounded native cover discovery around the player at consumption, restricted to the Core boss-cover radius and at least one metre of progress toward the player. No suitable cover uses Core's shared complete-path fallback, stopping 1.5m back along the final path segment and within 2m of the sampled player position. Once selected, the destination is committed.
- The addon uses a dedicated action with native SAIN walking/shooting/steering. Point movement yields to a visible shootable enemy or incoming fire, while cover approach can keep walking and firing. No new blind-suppression policy is added. Native medicine, retreat, grenade handling, melee and dogfight retain priority; pending commands keep their original eight-second expiry. Active relocation yields to survival work.
- Core geometry and thresholds are shared in `FollowerCombatCommandGeometry`: 1.25m arrival, 0.35m progress and a four-second stall bound. The extraction leaves Core's boss-approach algorithm unchanged. Arrival uses the existing three-second settle with fire/safety preemption. Cover planning is bounded to eight seconds and retains four native probes per finder per frame. Repeated polls cannot rearm arrival or switch a completed action into stale native MoveToEngage before publication.
- There/Come here replace previous push/regroup intent; new commands and Go Forward replace relocation. Explicit gestures also work during On Your Own. Invalid/no-path destinations give Core's Negative/NoGesture feedback. Enemy loss, opt-out and teardown release owned paths/claims without clearing another owner's destination.
- `sainObjective` events and the objective snapshot include relocation mode, destination, planning/movement/arrival/failure reasons and stall duration. No new Harmony hooks or typed SAIN reference in Core are introduced. Friendly-fire review remains deferred.

## On Your Own and Attention

Core selects the recipients of On Your Own: a looked-at follower only, or all eligible followers when no follower is focused. Ready SAIN tactics consume only their own resulting override; addon squad membership does not broadcast it again. See [Core targeting](../../docs/Commands.md#on-your-own).

The addon consumes Core's [combat percentage overrides](../../docs/Self-Determination.md#settings-and-commands): On Your Own sets determination to 100%, Cover Me to exactly 20% and one protective regroup, Hold Position sets aggression to 0%, and eligible Go Forward to 100%. Go Go Go and Attention immediately restore both saved values. Aggregate combat end clears both; individual action/layer handoffs cannot. Normal/tight Regroup retains its command-owned distances, while Cover Me captures its determination-specific completion envelope.

On Your Own retains native automatic investigation/approach, disables automatic regroup and removes boss-oriented ordinary cover constraints. Explicit combat orders can still act while independent. Core owns the saved patrol/request intent and Attention routing; addon force-release/reset callbacks clean up only addon-owned state. See [admission and recovery](Combat.md#admission-and-recovery).

For ready addon followers, accepted Attention captures each follower's current/known native contact identities **before** Core removes shared group contacts. Those dismissed identities cannot restart nearby voice/movement-driven Freeze/SeekCover/ShiftCover preparation in the same player sector, even if SAIN recreates the contact or hears it again. Gunshots and impacts do not initiate this preparation at all. Separately, [peaceful sound awareness](Combat.md#sound-awareness-during-peaceful-actions) can retain a facing-only bearing after personally audible directed gunfire; it does not admit a goal or start combat. The anchor is the player's position when Attention is accepted; moving more than Core's regroup refresh distance (10 m normally, 8 m on Factory/Labs) releases the ignore. Follower movement and elapsed time cannot release it. The normal half-second addon refresh observes sector changes even without another hearing decision, so returning later does not restore an expired ignore.

The hook runs after Core's debounce accepts the command. Repeated accepted Attention preserves previously dismissed identities and updates the anchor; rejected duplicate input does not. Core's immediate cleanup and two-second enforcement suppression still execute normally. Native perception/memory are not disabled or repeatedly erased. New identities remain eligible, and normally admitted combat (including sight/damage responses), explicit independent combat and urgent grenade avoidance retain their normal gates. Addon release/reset preserves this latch; tactic opt-out, dismissal and native-component replacement clear it. The hook and latch are addon-owned; Core command implementation is unchanged.

## Status Report and enemy markers

Core owns rendering, aggregation, display settings, death-marker timers and report sound/direction. Ready SAINGrunt supplies a passive `SainEnemyContact` instead of using EFT's goal as the displayed contact. The [magnified optic behavior](../../docs/Commands.md#magnified-optics) also applies to addon contacts.

- A living accepted EFT goal is required, including On Your Own. The selected native enemy must be valid, known, active, alive and have a last-known position. Exact identity equality between the EFT and native goals is not required.
- The yellow `!` uses the permitted [tracking position](Enemy-Tracking.md): genuine last-known location in Realistic, and the eligible accepted goal's live projection in Simple. Red requires native visible/shootable contact and a finite sight age from 0 to 0.35 seconds.
- Native forgetting, release or loss of the known place removes that follower's report. Another follower may keep the shared marker alive. A handled empty or failed native contact does not fall back to retained EFT memory.
- Enemy-status text uses the same provider. `In Combat` requires a finite native sight age from 0 to less than five seconds; otherwise a valid contact gives `Enemy Detected`. No valid native contact gives neither enemy text. Healing and Wants to heal retain priority. This source fix is separate from the historical deployed checkpoints.
- UI reads never select enemies, refresh evidence, clear memory or drive combat. Reaching a last-known point does not itself mean native forgetting.

Other tactics and absent/unready addon state use [core status behavior](../../docs/Commands.md#phrases-and-gestures).

## Command limits

Do not infer full core command parity from shared input. Dedicated addon protection remains separate work. SAINShooter automatic support-weapon transactions are described in [SAINShooter](SAINShooter.md#automatic-support-weapons). Ordered suppression and bounded ally support are documented in [Squad support](Squad-Support.md); they do not reproduce all Core support arbitration. Implemented translations are the ones listed above. See [remaining work](Roadmap.md).

## Pending-heal status

Core's `Wants to heal` label means EFT reports pending first aid or surgical work while the follower is not using medicine (or Core has selected movement to heal). It does not claim that SAIN selected FirstAid/Surgery or approved the position. Native treatment still checks item eligibility, recent damage and all known enemies; the addon can admit a stationary, physically protected cover position through its existing medical exception. See [medical cover](Combat.md) and [raid evidence](Validation.md) for the observed delay and limits.
