# Core 1.1.4 validation

## 2026-11-28 — Neutral AI chip damage

- `Verify-FollowerHostility.ps1`: **6,055 checks passed** using the installed EFT 4.1.6 metadata, production relationship policies and real Harmony interception of the group and memory hooks. Cases cover cumulative damage at/across the boundary, multiple victims/attackers, raid reset, ordinary and independent Scav groups, selected/borrowed neutrality, native ambient retaliation, existing hostility, explicit Contact, death and unchanged outgoing/human damage paths.
- `Verify-FriendlyFireDamage.ps1`: **26 checks passed** against compile-reference and installed damage boundaries; the existing player/follower damage reduction is unchanged.
- Core Debug client and server builds passed with zero warnings or errors under the provisional 1.2.0 version.
- `Verify-SptCompatibility.ps1`: passed against installed SPT 4.1.6, retaining the 4.1.0 SPT reference baseline. Resolved 944 client types / 2,394 client members and 227 server types / 869 server members. Native server metadata activation loaded 570 mod types.

These are source, binary and controlled-callback checks. Live raid behavior, including SAIN enemy-cache and event timing, remains unqualified.

## 2026-11-30 — Core 1.1.4 version and deployment

- Core Debug client and server built with zero warnings or errors. Both assembly versions are `1.1.4.0`. The client BepInEx version, server mod metadata and server dependency manifest use `1.1.4`.
- The SPT 4.1.6 compatibility check resolved 944 client types and 2,395 members, resolved 227 server types and 869 members, and loaded 570 server mod types.
- The local SPT installation received the matching Debug client and server binaries. Their deployed hashes matched the build outputs. Live verification is pending.

## 2026-11-30 — Release test candidate

- Core 1.1.4 Release client and server built with zero warnings or errors. Both assemblies are optimized and report `1.1.4.0`. The Interface11Backport dependency is optional, and the Debug recruitment entry point is absent from the Release client.
- The SPT 4.1.6 compatibility check resolved 940 client types and 2,384 members, resolved 227 server types and 869 members, and loaded 565 server mod types.
- Controlled checks passed for hostility (6,097), recruitment and interaction (1,030), PMC karma (87 client and 31 native backend), and friendly-fire damage (26).
- The `pitFireTeam-1.1.4.zip` test candidate contains 26 runtime entries under `BepInEx/` and `SPT_Runtime/`. Every archive entry was read back and hash-verified. ZIP SHA-256 is `03D8648CC0E11D527FDCF9DBC9D08510CFDB7B1682B597721E0F68CD53CEFACA`.
- The Debug binaries and symbols were backed up before installing the matching Release DLLs, server dependency manifest and diagnostic symbols. All 26 runtime files in the local install now match the candidate. Live verification remains pending.

### Live checks

- Open My Squad with Interface11Backport's clothing cells enabled. Confirm teammate clothing, tactics, equipment and voice controls remain usable and the player's Character tab still shows clothing cells.
- Ask eligible friendly PMCs to cooperate with Tiered Pickup on and off. Check saved refusals, untiered acceptance, and player-initiated versus proactive invitations. Controlled checks cover the probability values.
- In a raid, observe a neutral bot deal minor accidental damage and then cross the 10 HP allowance. Confirm the squad stays neutral through the allowance and responds when it is exceeded. Check an already hostile attacker separately.

## 2026-12-02 — Earlier locked-off build

- The Debug client built with zero warnings or errors. The installed DLL hash matched the build, and the Tiered Pickup descriptions were updated in all three bundled locales.
- The gameplay-mode fixture passed 218 checks, including the disabled Allegiance control, forcing the effective value off after a config reload, restoring the Guns for Hire preference, and reading a snapshot that omits Tiered Pickup.
- The hostility and recruitment fixtures passed. They cover automatic acceptance in Allegiance for eligible PMCs from either faction, Guns for Hire karma-based rolls, and Fence-based Scav capacity in Allegiance.
- The 2026-11-30 Release test ZIP contains the earlier editable setting. The deployed Debug client contains the lock. Live verification is pending.

## 2026-12-02 — Restored the Allegiance Tiered Pickup lock to On

- The gameplay-mode fixture passed 218 checks. Allegiance disables the control and forces Tiered Pickup on while preserving the player's Guns for Hire preference.
- The hostility fixture passed 6,108 checks. The production acceptance path was exercised just below and above the 50% and 70% thresholds at 0.20 and 1.00 karma for both BEAR and USEC in Allegiance.
- Recruitment and interaction checks passed (1,029), including combat and capacity gates, saved refusals, and Fence-based Scav capacity in Allegiance. The PMC karma client fixture passed 87 checks.
- In game, switch between Allegiance and Guns for Hire to verify the locked On state and restored preference. Check Cooperate and proactive offers from eligible friendlies of both factions.
