# Pit Fire Team

Pit Fire Team is a Single Player Tushonka mod for managing and commanding AI teammates.

**SPT target: 4.1.x (minimum 4.1.0).**

> **This fork targets SPT 5.0.x / EFT 1.3.5.1 (IL2CPP, BepInXDX 6).**
> The upstream line above still targets SPT 4.1.x. See
> [安装指南-SPT5.md](docs/安装指南-SPT5.md) for the Chinese install guide
> (including how to back up your existing localization before installing),
> and `PORTING-REPORT-spt5.md` for the full porting report.

## Download

Download the latest release from the official SPT Forge page:

https://sp-mod.com/mod/2676/pit-fireteam

For the SPT 5.0.x build, use the `pitFireTeam-1.2.0-spt5.0.x.zip` release
attached to this fork.

The project is split into four parts:

- `client/` - the BepInEx game plugin, follower control logic, UI, patches, and runtime systems.
- `server/` - the SPT server mod for teammate storage, profile/social integration, and raid support routes.
- `addon/` - the optional SAIN combat addon.
- `going-rogue/` - the optional Allegiance extension with Knight's trader, quests, Goons and Rogue teammates.

This repository is the active development home for the mod formerly developed under the friendlyPMC working name.

The mod is still under active development, so implementation details and packaging can change between builds.
## Documentation

- [安装指南 (SPT 5.0.x)](docs/安装指南-SPT5.md) — 安装前备份汉化、安装步骤、装备配置、常见问题
- [Core documentation](docs/README.md)
- [SAIN addon documentation](addon/docs/README.md)
- [Going Rogue description](GoingRogueDescription.md) and [technical documentation](going-rogue/docs/README.md)
- [Engineering guidance](AGENTS.md)
