# Core documentation

These documents describe pitFireTeam core and shared behavior. The optional SAINGrunt brain has a separate [addon documentation index](../addon/docs/README.md). An addon topic references its core base rather than duplicating it here. Compatibility with the external SAIN plugin remains a core responsibility even when the addon is absent.

## Architecture and development

| Document | Purpose |
|---|---|
| [Architecture](Architecture.md) | Client/server ownership, lifecycle invariants and source map |
| [Release-test checklist](validation/Release-Test-2026-11-05.md) | Matching Release artifacts, package audit and live-test matrix |
| [SPT compatibility](SPT-Compatibility.md) | Build/reference baseline and packaging boundaries |
| [Core 1.1.5 release notes](releases/Release-1.1.5.md) | Equipped weapon loot returns in Restricted |
| [Core 1.1.4 release notes](releases/Release-1.1.4.md) | PMC recruitment and karma, My Squad compatibility and neutral AI chip damage |
| [Core 1.1.4 validation](validation/Release-1.1.4.md) | Chip damage, native damage boundaries and version/build checks |
| [Core 1.1.1 release notes](releases/Release-1.1.1.md) | Teammate reliability, roster UI and companion compatibility changes |
| [Core 1.1.1 validation](validation/Release-1.1.1.md) | Version metadata, snapshot checks and build evidence |
| [SAIN compatibility](SAIN-Compatibility.md) | Core integration with the external plugin, including deferred shot-safety investigation |
| [Questing Bots compatibility](Questing-Bots-Compatibility.md) | Optional objective suspension and restoration across follower ownership |
| [Localization](Localization.md) | Centralized text and locale maintenance |
| [Proficiency](Friendly-AI-Performance-Settings.md) | Vision, Precision and Reaction calculations and qualification |

## Runtime behavior

| Document | Purpose |
|---|---|
| [Gameplay modes](Gameplay-Modes.md) | Guns for Hire/Allegiance comparison, switching, roster separation and settings restoration |
| [Guns for Hire](Guns-for-Hire.md) | Configurable squad hiring, equipment, recruitment and mode-specific boundaries |
| [Allegiance](Allegiance.md) | Field recruitment, friendship rolls, locked settings, greetings and encounter penalties |
| [Combat tactics](Combat-Tactics.md) | Core Rifleman/Marksman decisions, cover, push, healing, regroup and recording |
| [Commands](Commands.md) | Shared inputs, peaceful execution, core combat orders and status rendering |
| [Team Split validation](validation/Team-Split.md) | Going Rogue combat-only unit splitting, controlled checks and deployment evidence |
| [Enemy Tracking](Enemy-Tracking.md) | Shared Simple/Realistic modes, remembered search and bounded contact lifetime |
| [Looting](looting/Looting.md) | Commanded loot, filters, ownership and return bookkeeping |
| [Friendly Scav cargo](looting/Friendly-Scav-Cargo.md) | PMC/player-Scav commanded cargo, living companion extraction and Fence returns |
| [Primary weapon pickup](looting/Weapon-Pickup-Primary-Slot-Available.md) | Primary readiness, empty-slot acquisition and qualification matrix |
| [Secondary weapon support](looting/Weapon-Pickup-Secondary-Slot.md) | Secondary acquisition, ammunition maintenance and qualification |
| [Holster support](looting/Weapon-Pickup-Holster-Slot.md) | Shared support planner and pistol qualification |
| [Suppression](Suppression.md) | Core player-facing suppression guide |
| [Team Escape](Team-Escape.md) | Escape rolls, recovery, results and notifications |
| [Raid kill results](Raid-Results.md) | Native victim rows grouped by saved teammate or allied boss, independent of boss squadmate classification |
| [Quest assist](Quest-Assist.md) | Quest kill credit for deployed roster members, native requirements and separate Goon quest handling |
| [PMC karma](PMC-Karma.md) | Independent friendly-kill, recruited extraction and peaceful Allegiance recovery rules |
| [Fence karma](Fence-Karma.md) | Intentional friendly Scav kills, extraction standing and inspected native reputation values |

## Squad UI and persistence

| Document | Purpose |
|---|---|
| [My Squad](My-Squad-Screen.md) | Roster/settings/profile UI, teammate hiring preview and current editor state |
| [Buy Screen](Buy%20Screen.md) | Purchase UI ownership and restore flow |
| [Loadout Management](Loadout-Management.md) | Equipment modes, teammate hiring prices/payment, transactions, spawn and extraction |
| [Swap Gear](Swap-Gear.md) | Staged in-raid manual equipment exchange, Apply, ownership and qualification |
| [Give Gear](Give-Gear-Spec.md) | Staged field-recruit donations, primary-first kit selection, PMC gifts/invitations, Scav returns and remaining qualification cases |
| [Follower Insurance](Follower-Insurance.md) | Purchase, policy transfers, raid evidence, settlement and stock trader returns |
| [Teammate Storage](Teammate-Storage.md) | Database representation, migration and recovery |
| [Teammate Health](Teammate-Health.md) | HP-only raid retention, spawn normalization, recovery and treatment |
| [Teammate web editor](Teammate-Web-Editor.md) | Server-hosted editor for names, appearance, level/XP, skills, health and pockets |
| [Database Tool](../tools/DatabaseTool/README.md) | Offline encrypted database export, JSON editing, validated import and backups |

## Shared tactical settings

- [Self-Determination](Self-Determination.md): saved combat dependence, command overrides, initial calibration and churn safeguards, with a separate addon adaptation.

## Addons and future work

- [Going Rogue](../going-rogue/README.md): optional Allegiance extension, companion permissions and Goon/Rogue combat integration.

- [Core roadmap](Roadmap.md): retained product proposals and future work.
- [Addon roadmap](../addon/docs/Roadmap.md): addon-specific gaps and raid qualification.

## Maintenance

Keep current contracts, source evidence and planned behavior distinct. Existing empty-slot pickup, ammunition support and qualification ledgers remain current. Abandoned occupied-equipment replacement proposals are removed; Git retains their history.

[AGENTS.md](../AGENTS.md) contains engineering rules; [LOCAL.md](../LOCAL.md) contains machine-local paths. Public feature copy stays in [ModDescription.md](../ModDescription.md).
