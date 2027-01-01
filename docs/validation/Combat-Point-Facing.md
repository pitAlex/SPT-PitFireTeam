# Combat point-movement facing

## 2027-01-01 — Woods shared contact

In `20270101-020048-Woods.jsonl` at 742.86 seconds, Knight walked toward a sensed report while looking 141.8° away from his movement direction. The target was invisible, with personal sight times of 0 and -9999. The current approach action left native steering unchanged after the movement update.

`Verify-CombatThreatFacing.ps1` passed 144 checks against production methods, including the captured direction, a shared sighting, retained personal contact, door interactions and unmarked movement. Both Debug builds passed. Live verification of the conditional correction is pending.

## 2026-11-03 — Knight slowdown turn

Core contract: [combat tactics](../Combat-Tactics.md). Source: `client/BigBrain/Actions/CombatGoToPointAction.cs` and the existing `CombatAttackMoveLook.LookAlongMovementOrLevel` helper. This is a shared Core action used by Goons and ordinary Core point movement; neither the SAIN addon selector nor the Goon pursuit policy changes.

In `20261103-060002-Shoreline.jsonl`, Knight advances under `knight.onYourOwn.pursuit.runToPoint`. At 1587.594 seconds he is sprinting with about 5.58 metres left; native route steering masks a requested positive-Z look. At 1587.794 seconds sprint ends with about 4.57 metres left, exposing that look. By 1588.594 seconds he is facing approximately 148 degrees away from the admitted enemy report while still moving. Arrival at 1588.821 seconds starts `committedPositionHold.tacticalPoint`, which restores the correct enemy-facing by 1589.395 seconds. A second slowdown around 1593.199–1594.307 seconds exposes the positive-Z direction again. These examples occur before the arrival hold; they do not establish failure of the older hold-facing correction or identify the exact writer of the unwanted direction.

Native installed SPT 4.1.6 metadata confirms `BotGoToPointData.UpdateToGo` delegates ordinary look to `LookData.SetLookPointByHearing` and adjusts sprint near arrival; `BotSteering.Steering` uses route direction while sprinting, otherwise its selected look mode. Core's point action previously performed no post-update look correction.

The action now applies the existing movement-or-level helper after the native update. The same native destination/path/sprint/posture update executes once. An active door interaction/near-door state with a door to open preserves native door-facing. A visible enemy inside the native ten-metre close-look window preserves the native enemy-facing. Otherwise movement direction owns the look, with the helper's level-heading fallback if no path remains. No hidden enemy position, firing permission, enemy-memory mutation or movement publication is added.

Validation: 134 production threat-facing/action boundary checks pass, including three captured slowdown states, unchanged destination and native slowdown, both door modes, close visible contact, unseen contact, stale door state and no-path fallback. Core Debug rebuild passes with zero warnings/errors. Staged inspection verifies exactly one native update followed by the movement look correction, and 127 native movement/look/invite/group API uses resolve against installed EFT. The installed Going Rogue addon resolves 728 Core/EFT/BigBrain/Harmony references and 19 patch targets against this staged Core; shared Rifleman support-planner parity passes. The pending Sherpa invite/group fixes pass 30 checks against the same source tree. Controlled native movement doubles do not establish live EFT steering, door animation or navigation. In-game outcome remains unqualified.

With Tarkov and SPT.Server closed, deployed only the Core client Debug DLL/PDB with fresh per-write process guards, backups and matching installed hashes. Receipt: `tests/artifacts/combat-point-facing-deployed-e46cfee013ab4479a38227762e0b32a4/manifest.json`. This also deploys the pending invite/group Sherpa category correction. No game/server process was started and no server or addon assembly was copied. Core DLL SHA-256: `2C622590CFA3007A7E78953CAC078747344668BD34672597E2F972EFB2AA386E`.
