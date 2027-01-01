# My Squad Current State Review

Date: 2026-07-30

## Goal

Document the current verified implementation of the `My Squad` experience as it exists today in `pitFireTeam`, split into:

1. `Roster`
2. `Mode`
3. `Settings`
4. `Profile Screen`

This is a current-state review, not a target design doc. It should be read alongside:

- [Core architecture](Architecture.md) for current ownership and entry points
- `docs/Loadout-Management.md` for the dedicated loadout-management mode behavior and implementation status
- `docs/Team-Escape.md` for player-death squad escape and roster refresh behavior after escape outcomes

## High-Level Shape

`My Squad` is not one single screen implementation.

Today it is split across two UI hosts:

- `MatchMakerSideSelectionScreen` in a custom "squad mode" for the `Roster`, `Settings` and `Mode` tabs
- `OtherPlayerProfileScreen` for the selected teammate `Profile Screen`

That means the current flow is:

1. main menu `My Squad` button
2. open stock side-selection screen in squad mode
3. hide native PMC/Scav selection widgets
4. inject pitFireTeam roster/mode/settings panels
5. open teammate profile from roster tile
6. patch stock other-player profile into teammate management UI
7. return back into `My Squad`

Authoritative files:

- `client/Patches/MenuScreenSquadControlPatch.cs`
- `client/Modules/SquadSideSelectionFlow.cs`
- `client/Patches/MatchMakerSideSelectionScreenPatch.cs`
- `client/Components/SquadControlMenuUi.cs`
- `client/Components/SquadControlMenuUi.Roster.cs`
- `client/Components/SquadControlMenuUi.Mode.cs`
- `client/Components/SquadControlMenuUi.Onboarding.cs`
- `client/Components/SquadControlMenuUi.Settings.cs`
- `client/Components/SquadControlMenuUi.ContextMenu.cs`
- `client/Components/SquadControlMenuUi.Backend.cs`
- `client/Patches/OtherPlayerProfileScreenPatch.cs`
- `client/Patches/OtherPlayerProfileScreenPatch.LoadoutUi.cs`
- `client/Patches/OtherPlayerProfileScreenPatch.VoiceUi.cs`
- `server/Resources/lang/*.json`
- `server/Services/FriendlyLanguageService.cs`

## Entry Flow

The optional [Going Rogue addon](../going-rogue/README.md) extends Allegiance without adding a mode. Its future combined artwork replaces Allegiance's first-visit card while retaining its name. Its initial profile-testing companions use server-provided Proficiency-only permissions, show role-focused boss skills and use addon-supplied roster colors. Boss level/XP use the native cap independently of skill values. Managed profiles/previews hide View Hideout; ordinary player profiles retain the native action. The addon guide owns this phase's scope and pending qualification.

### Initial gameplay-mode choice

The first My Squad visit for each player profile, including an existing account, shows exactly two cards: Guns for Hire and Allegiance, until a choice succeeds. Installing Going Rogue later does not repeat onboarding or offer another choice. The ordinary panels, Roster/Settings/Mode tabs, Add Teammate and roster feedback remain hidden until a choice succeeds. The native My Squad caption and Back action remain available. A loading/error-and-retry state keeps the normal controls hidden if onboarding cannot be read.

Each card is nominally 380 × 535 UI units, twice the roster-card width and 2.5 times its height. Its inset artwork is 284 × 355, loaded from `resources/guns-for-hire-card.png` or `resources/allegiance-card.png` (568 × 710 source images). Going Rogue registers its own 568 × 710 `going-rogue-card.png` alongside the addon DLL; Core has no addon assembly dependency. The panel centres two cards in 820 UI units or three in 1240 and scales uniformly into smaller screens. Cards reuse roster background/corner decoration, portrait border, hover color/name-color feedback and hover sound. The bottom name label displays the localized mode name. Hover uses the same localized description as the normal Mode panel when supplied. Cards have a left-click choice action and no context menu, profile action, level, delete, auto-join or group controls.

Choice controls are disabled while the coordinated mode transition and server-owned onboarding completion run. Successful completion refreshes My Squad into the selected mode's normal Roster view. Choosing the already-active default also completes the flow. Back before choosing leaves the choice pending. Late callbacks from a closed or replaced screen cannot paint its successor.

Accounts with no roster in either mode receive one same-faction welcome friend invitation matching the player's PMC level, minimum 1, with a random kit generated at that level and zero starting skill progress. The normal screen's completed refresh acknowledges readiness, then delivery waits two seconds. Existing squads receive no welcome invitation. [Gameplay modes](Gameplay-Modes.md#first-my-squad-visit) owns eligibility and switching; [storage](Teammate-Storage.md#first-visit-and-welcome-invitation) owns persistence/recovery. The screen has not yet been qualified in EFT for layout, pointer interaction or native invitation display.

### Main menu entry

`MenuScreen.Show(...)` is patched so `SquadControlMenuUi` is attached to the live `MenuScreen`.

The mod clones the stock player button to create a new `My Squad` button and positions it in the same left-side menu stack. The button calls `SquadSideSelectionFlow.Open()`.

Verified behavior:

- the button is a cloned `DefaultUIButton`, not a custom prefab
- it uses a custom icon and localized title
- pitFireTeam declares Menu Overhaul as a soft BepInEx dependency, so when both mods are installed the `My Squad` button is injected after Menu Overhaul finishes rebuilding the main-menu layout
- when Menu Overhaul (`com.moxopixel.menuoverhaul`) is loaded, the icon uses `squad-inverse.png`; if that asset is missing, it falls back to `squad.png`
- reconnect/minimized menu states re-sync its visibility

### Squad mode host

`SquadSideSelectionFlow.Open()` uses reflection into `MainMenuControllerClass.method_44()` to open the stock `MatchMakerSideSelectionScreen`.

Before the screen opens it:

- marks `SquadModeActive = true`
- captures the current matchmaker group snapshot
- hides the side-selection alpha label
- enables temporary `PlayerModelView.Show(...)` suppression so the stock side-selection player model views do not render

When squad mode closes or is aborted it:

- clears squad-mode flags
- restores the alpha label
- clears the opening group snapshot

### Side-selection patching

`MatchMakerSideSelectionScreen.Show(...)` is patched to detect `SquadModeActive`.

In squad mode it:

- hides native side-selection widgets such as PMC/Scav panels, health/random controls, descriptions, and stock model views
- rewrites the main caption to `My Squad`
- spawns three stock-style animated tabs by cloning Ragfair toggles, ordered left to right:
    - `Roster`
    - `Mode`
    - `Settings`
- injects the pitFireTeam panels into the live side-selection screen transform
- rewires the stock back button so squad-mode back always exits to root and disables squad mode

On close it restores the hidden stock elements and retracts the injected panels.

## Localization

`My Squad` UI text is now loaded through the shared pitFireTeam language model.

Current behavior:

- client reads the active game language through `SharedGameSettingsClass`
- client posts the normalized locale plus embedded English fallback JSON to `/singleplayer/pitfireteam/lang`
- server creates or repairs `server/Resources/lang/en.json` from the embedded English when it is missing, corrupted, or missing keys
- server returns `server/Resources/lang/<locale>.json` merged with the editable English fallback
- built-in client fallback comes from `EmbeddedEnglishLanguageProvider`
- language is checked periodically at runtime and reloaded when the game language changes

Verified bundled language resources today:

- `en`
- `ru`

## Part 1: Roster

### What the roster tab is

The roster tab is the main `My Squad` landing tab. It is built by `SquadControlMenuUi` and hosted inside the squad-mode side-selection screen.

When stock trader chrome is available, the roster uses a cloned trader-card shell as its main panel background. If that template is not available, the code falls back to a plain custom panel.

### Data source

Roster entries are loaded from:

- `GET /singleplayer/pitfireteam/teammates`

Each tile is built from backend teammate data:

- `Aid` / account id
- social member id
- nickname
- level
- auto-join enabled flag

The native invite list takes both account-category fields from that same server summary, including when updating an existing shared chat member. Going Rogue's Sherpa category is retained for Goons; ordinary teammates retain the server's Unheard category. Missing category fields fall back to Unheard, and a missing selected category falls back to the supplied member category.

Before a saved teammate enters the native group collection, Core copies the group payload's `MemberCategory` into both category fields and the visual representation. Legacy group payloads can omit the selected field, whose native Default value must not override the supplied category. This runs before collection insertion because the native group panel can render immediately.

Profile, group and group-visual server responses explicitly include `SelectedMemberCategory`. The SPT response models expose it through their JSON extension-data contract. AcceptScreen equipment refresh rebuilds a native `OtherPlayerProfile` and replaces the existing member's profile/visual info without adding the member again, so the serialized selected field must survive that path as well. Managed profile views and refreshed Confirmation names retain the companion's selected category; ordinary teammates use Unheard.

The roster is rebuilt on first injection and on explicit refresh requests. It also supports lighter tile-only refreshes for specific account ids after profile-side edits.

Roster entries use ascending profile registration time, then account id. Newly accepted raid recruits receive the acceptance timestamp so their captured bot registration date cannot place them ahead of existing squadmates. Opening a pending recruit preview does not change this timestamp. Previously accepted profiles retain their saved ordering.

### Fixed companion row

The optional addon can mark a roster member `PinnedRoster`. Going Rogue applies this only to unlocked Knight, Big Pipe and Birdeye. Those cards form a centered row above the scrolling roster, as a sibling of the scroll area outside its viewport/mask. The row is hidden before the first Goon joins. One, two and three cards use the same dimensions and spacing as normal cards; the lower scrolling viewport reserves exactly one card height plus the usual gap. Ordinary teammates and Rogues remain in the scrolling section. Each section keeps its existing registration ordering.

Pinned cards retain profiles, portraits, health tinting, auto-join, invitations and live group badges. Partial profile refresh and portrait lookup cover both roots, and a Goon-only roster is populated rather than empty. Pinned cards have no remove button or removal-confirmation action. The server independently rejects account-id and profile-id deletion before payment or removal journaling, using the localized `CompanionRemovalLocked` response. The generic capability defaults off without an addon; ordinary removal remains available. Dated checks and live limits are recorded in [fixed-row validation](validation/Goon-Roster-2026-11-04.md).

### Tile composition

Each roster entry is a runtime-created tile containing:

- background image + hover styling
- diagonal corner overlay
- portrait area
- level display
- nickname label
- delete button, except for pinned companions
- auto-join badge
- in-group badge

For raid-recruited members with recorded `RecruitmentGearPrice` metadata (including a zero value), the root `UI.Image` on `pitFireTeam_RosterTile_<accountId>` uses faction RGBA colors: USEC `(0.025, 0.547, 1, 0.408)` and BEAR `(1, 0.287, 0, 0.408)`. Manually added members, legacy unmarked members and other sides keep the original neutral background. Hover/press styling restores the appropriate background and nickname color when the pointer leaves or the card is disabled. Cached cards therefore return without a stale highlight after closing the roster, switching tabs or viewing a member profile.

Wounded teammates tint the native `PortraitRoot/Portrait/Background` image RGBA `(0.65, 0.1, 0.1, 1)` and the `PortraitRoot/pitFireTeam_PortraitBorder` Outline RGBA `(0.75, 0.1, 0.1, 1)` until every body part reaches full HP. The outer tile keeps its faction/companion colour and usual hover/press styling. A lightweight mode-gated `/singleplayer/pitfireteam/teammates/health` request runs when the roster opens, then every three seconds while visible, recolouring existing portrait backgrounds without regenerating portraits. Polling is owned by a component on the roster panel, which stays active after reparenting into side selection even while the main-menu owner is inactive. Cached portraits therefore refresh their wounded status after returning from a raid without needing a loadout edit. Hidden rosters do not poll; failed requests back off for 30 seconds, and stale screen/mode responses are ignored. Completed recovery or treatment restores the original background and outline colours. Fully healed profiles are not rewritten just to advance their timestamp.

For a saved teammate, the invite response supplies a unique `requestId` and a pending `groupPlayer`. The subsequent group notification confirms acceptance or decline. Other invite targets retain the upstream response.

EFT checks each group member for quest-locked routes during map selection and raid confirmation. Invited teammates, automatic previews and transit entries copy the leader's unlocked locations into their matchmaking data. This leaves saved profiles, quest progress, level checks and item requirements unchanged.

Invites use the server's current recovered health rather than trusting cached card colour. Wounded teammates receive the native decline and the localized message `{0} is still wounded and cannot join a raid yet`. Auto-join skips them without clearing their preference, and the spawn endpoint independently rejects wounded profiles. Companion availability and proper-kit checks remain separate requirements; see [health readiness](Teammate-Health.md#raid-readiness).

Portraits are loaded asynchronously and sequentially. The queue fetches `GetOtherPlayerProfile(accountId)`, requests the native `PlayerIconCreator` cached portrait and waits for its sprite before applying `PlayerIconImage.SetPresetIcon(...)`. The native renderer and cache retain ownership. No pending native icon-change callback is attached to a roster tile that may be destroyed on refresh.

Important implementation details:

- portrait loading is deferred through a queue to avoid blasting the UI all at once
- loading indicators are tracked per account id
- tile rebuilds are versioned so stale portrait callbacks do not paint onto a replaced tile
- profile waits stop after 20 seconds and native sprite waits after 30 seconds; a canceled, failed or timed-out entry logs its account/stage and releases the queue for later portraits
- the drain catches per-entry synchronous/iterator failures and releases queue ownership on completion/cancellation; a failed tile cannot strand later teammates behind a dead coroutine handle
- the onboarding loading gate marks canceled portrait work for a full roster refresh when normal panels return; reusing existing tiles must not discard their incomplete queue
- refreshing one teammate keeps the current roster generation; the destroyed tile root invalidates only that tile's pending work, while unrelated portraits continue

Dated source/fixture evidence and the remaining live portrait qualification are recorded in [portrait validation](validation/Roster-Portraits-2026-11-04.md).

### Empty state and add flow

If there are no teammates, the roster shows:

- an empty-state label
- a centered `+ Add teammate` button

The add button calls:

- `AddTeammateCreationFlow.Start(SquadSideSelectionFlow.Open)`

Teammate creation uses the player's PMC faction. The faction screen stays covered while EFT prepares the preview models. Back from head selection returns to the main menu root and waits for the menu to become active before reopening `My Squad`. When opened from Messenger, the flow returns to the menu without opening the squad screen.

#### Hiring preview

After choosing a head, voice and nickname, `NEXT` prepares a server-owned candidate and opens `OtherPlayerProfileScreen` in hiring-preview mode. This is the final step before the teammate is added. The layout is:

```text
                                               BACK
                    REGENERATE
              [rotatable character preview]
                [nickname and experience]
                 GEAR PRICE: … ₽
              CANCEL     ADD TEAMMATE
                  ADD WITH NO GEAR
```

The native faction emblem, nickname and experience remain with the model. Prestige, level and account-category icons are hidden. The former standalone nickname above the model is replaced by `REGENERATE`. Price and action rows use compact spacing, with the no-gear button centered beneath the first two buttons.

| Action | Behavior |
|---|---|
| `REGENERATE` | Generates another profile and gear quote while retaining the chosen nickname, head and voice. Successful preparation replaces the previous pending candidate without charging or adding anyone. |
| `BACK` | Returns to head/voice/name selection with the choices retained. |
| `CANCEL` | Cancels the pending addition and returns to My Squad without payment. |
| `ADD TEAMMATE` | Pays the quoted gear price from unlocked stash roubles and saves the exact previewed candidate. Refreshes the live stash and roster. |
| `ADD WITH NO GEAR` | Adds the same candidate for free, preserving the knife and permanent equipment/identity slots while removing the kit and ordinary pocket/secure-container supplies. |

Each manually generated candidate receives a fresh 6Kh5 Bayonet; knives are never charged. The no-gear action is shown only when the server advertises support. Both addition actions wait until the displayed model has loaded, and a failed regeneration keeps them disabled until another preview succeeds. Controls are disabled while requests are in progress.

If the server finds insufficient spendable stash roubles, the vanilla message-window popup shows the localized insufficient-funds message. No payment or teammate is created, and the preview stays open. Pending candidates are not friends or squad members. Quotes expire after 30 minutes; confirmation also rejects a changed loadout mode or outdated pricing version.

The server owns the price, candidate, funds check and receipt. See [Loadout Management](Loadout-Management.md#teammate-addition-cost) for the complete charged-slot list, price formula, no-gear retention and payment-recovery contract.

The preview retains the stock drag-rotation input and model-loading spinner. Fetching the quote/profile uses the normal preloader. The closed appearance controller is removed from the preview's return history so Back can open a fresh appearance session without first reopening and closing the stale faction-selection state.

Source: [AddTeammateCreationFlow](../client/Modules/AddTeammateCreationFlow.cs), [AddTeammateHeadSelectionPatch](../client/Patches/AddTeammateHeadSelectionPatch.cs) and [TeammateHiringPreview](../client/Modules/TeammateHiringPreview.cs). Hiring state and temporary profile-screen changes are restored when the preview closes.

### Tile interactions

Left click:

- opens teammate profile via `ItemUiContext.Instance.ShowPlayerProfileScreen(accountId, EItemViewType.OtherPlayerProfile)`

Right click:

- opens a context menu with:
    - `Invite to group` or `Remove from group`
    - `View profile`
    - `Auto join: On/Off`

The context menu prefers cloning the stock matchmaker/simple-context-menu template when available, and falls back to a custom runtime menu otherwise.

### Group integration

The roster follows EFT’s live raid group. Confirmation reconciles accepted teammates by account ID and watches the group until the screen closes. The player, ordinary group members and temporary quest previews stay out of the selected teammate list. A confirmed removal releases the teammate’s prepared equipment and suppresses auto-join for the current cycle. An accepted re-invitation clears suppression.

Ready keeps both settings copies local for eligible companions. Removing the last companion restores the prior modes on that screen. Back preserves prepared equipment for an unchanged group and map. Canceling matchmaking clears the pending spawn selection and reservation.

Supported group actions:

- invite teammate to group
- remove teammate from group through the stock confirmation UI
- detect in-group state for badges
- show toast feedback for accepted/failed invite and removal flows

Canceling the stock `Remove from group` confirmation is treated as a normal no-op: the teammate stays in the group and no removal-failed toast is shown.

The roster also uses the opening group snapshot from `SquadSideSelectionFlow` so group badges can stay coherent while the side-selection screen is being opened.

### Auto-join integration

Auto-join toggles post to:

- `POST /singleplayer/pitfireteam/teammate/autojoin`

On success the roster updates the badge immediately and also updates `TeammateAutoJoinRuntime` suppression state locally.

### Delete flow

Delete opens a modal confirmation on the roster tab. The overlay intercepts input only after its controls are ready. If construction fails, the menu discards the overlay and keeps the roster usable.

Confirmed deletion from My Squad or Messenger also removes the account from the live raid group, selected teammates and pending PMC and Scav spawns. It releases prepared gear and suppresses auto-join for the current cycle. Canceling or rejecting deletion leaves the group intact.

The server returns `deleted`, `deliveryPending` and the saved player stash together. If the courier is still pending, the client applies the payment and removes the teammate immediately. Roster reads retry the delivery and can still show the remaining teammates if that retry fails. Another deletion must wait until the pending delivery is resolved.

The confirmation includes the stored deletion fee for raid recruits. Manual hires and legacy unmarked members keep the ordinary free-deletion prompt. Both include **The equipped items will be mailed via service.** immediately above **This cannot be undone**; the panel height accommodates the added line. Removing either member type returns the current saved gear through the courier, including attachments and contents. See [Raid-Recruit Deletion Fee](Loadout-Management.md#raid-recruit-deletion-fee) for how this amount is recorded and preserved.

The roster posts to `/singleplayer/pitfireteam/teammate/delete` and closes the confirmation and rebuilds the roster after the server confirms removal. Item-bearing responses use EFT JSON converters to retain stack counts and locations; shared stash refresh identifies the active stash root instead of relying on server array order. A subsequent live stash or friends-list refresh error cannot undo confirmed removal or keep its confirmation open; a stash refresh failure displays the existing restart-before-inventory-changes message. The native social `RemoveFromFriendsList` path is intercepted for teammates to use the same payment flow and fee confirmation; ordinary friends retain native removal. Insufficient funds use the vanilla message window and leave the member present. A shared client busy guard prevents duplicate in-flight submissions, and durable server/player receipts prevent repeat charges or duplicate courier kits after a lost response. If removal commits but delivery saving fails, a localized message explains that the member was removed and delivery remains pending; reopening My Squad retries it. A failed SPT save hash may require a server restart before the profile can be verified. See [equipment returns](Loadout-Management.md#equipment-return-on-member-removal) for item selection and recovery.

Source: [TeammateDeletion](../client/Modules/TeammateDeletion.cs) and [server deletion service](../server/Services/FriendlyTeammateService.Deletion.cs).

### Current roster limitations

- the roster itself does not contain a right-side detail pane; teammate detail still jumps into `OtherPlayerProfileScreen`
- portrait loading is sequential and intentionally delayed, so large rosters are stable but not instant
- paid deletion needs the active player inventory controller to refresh the live stash

## Part 2: Settings

### What the settings tab is

The settings tab is another `SquadControlMenuUi` panel injected into the same squad-mode side-selection host.

It is not a stock `SettingsScreen` controller. It is a custom panel that tries to clone stock controls where possible.

### Panel construction

The settings shell is sized to match the roster shell height so tab switching feels like one coherent screen.

The panel builds:

- a scrollable viewport
- section headers
- one row per config entry

Where possible it clones stock EFT controls from `GameSettingsTab`:

- `UpdatableToggle` for booleans
- `NumberSlider` for integer ranges

If a stock template cannot be found, it falls back to basic runtime-created controls.

### Current editing model

Important difference from the March design investigation:

- the current `Settings` tab writes directly to live BepInEx config entries
- it saves immediately through `pitFireTeam.Instance?.Config.Save()`
- it does not use a temporary view-model
- it does not have save/cancel/default buttons
- it does not prompt for unsaved changes

So the current tab is a runtime config editor, not a stock-style staged settings screen.

### Current section split

Verified sections built today:

- `Base Settings`
- `Follow Settings`
- `Combat Settings`
- `Raid Settings`
- `Looting Settings`
- `Loadout Management`
- `Input Settings`
- `Miscellaneous`

Verified entry groups:

- `Base Settings`
    - `spawnPoint`
    - `englishBear`
    - `pingRadioVolume`
    - `pingTime`
    - `statusReportHighlightColor`
    - `statusReportHighlight`
    - `statusReportHealthColoring`
    - `statusReportFullHealthColor`
    - `statusReportMediumHealthColor`
    - `statusReportLowHealthColor`
    - `statusReportAlwaysHighlight`
    - `statusReportShowName`
    - `statusReportShowDistance`
    - `statusReportShowHealth`
    - `statusReportShowTactic`
    - `statusReportShowCombatStatus`
- `Follow Settings`
    - `goToDistance`
    - `peaceMumblingChance` is the Peace Mumbling slider. It defaults to 30%. At 0% followers skip random chatter outside combat. At 100% EFT still controls the timing. Greetings, warnings and command replies keep their own rules.
- `Combat Settings`
    - `botGrenades`
    - `enemyMarker`
    - `enemyKilledDisplayTime`
    - `enemyKilledRetainTime`
    - `statusSound`
    - `enemyRemember`
    - `scanDistance`
    - `botTalk` sets the chance for each combat taunt to play. Allied bosses retain their native combat chatter.
- `Raid Settings`
    - `teamEscape`
    - `teamEscapeUseAnyExtract`
    - `pickupEnabled`
    - `tieredPickup`
    - `maximumPickup`
    - `recruitPickup`
    - `npcSendMessage`
    - `pitFireTeamFLAG`
    - `badGuy`
    - `friendlyEncounterChance` (5–80%, default 30%, shown with a percent suffix; editable in both gameplay modes; no effect in Guns for Hire while Friendly PMC Side or Bad Guy is on)
    - `pmcArmbands` (when enabled, generated PMC inventories use blue USEC/red BEAR armbands, including Acid's Progressive Bot System; disabled leaves generator choices intact)
    - `factionHostilities`
- `Looting Settings`
    - `Minimum Price`
    - `Maximum Price`
    - `Pickup Food`
    - `Pickup Meds`
    - `Pickup Valuables`
    - `Pickup Weapons`
    - `Pickup Gear`
- `Loadout Management`
    - `Restricted`
    - `Immersive`
    - `Realistic`
- `Input Settings`
    - `hideUnsupportedCommands` (filters PMC phrase menus only; player Scav phrase menus retain all native groups)
    - `pingKey`
    - `contactKey`
    - `overThereKey`
- `Miscellaneous`
    - `teleportKey`
    - `healKey`
    - `heatlhMultiplier`
    - `botPrefetch`
    - debug builds also show `battleRecorderEnabled` and `battleRecorderSnapshotIntervalMs`

### Current control behavior

Settings rows retain their minimum height and expand to fit the fully wrapped description at the available text width. Sliders stay vertically centered in each row, with the numeric value centered in the same column as the checkboxes.

Supported control types:

- `bool` -> right-aligned EFT settings checkbox cloned with its full control row. Mode-locked and raid-restricted settings display the effective value and stay dimmed.
- ranged `int` -> native numeric slider; percentage units use a separate non-interactive label, never a suffix in `NumberSlider.Show`'s numeric format. The native formatter compares text with the slider's numeric value; a suffix can reenter value callbacks while Show updates min before max. See `tests/Verify-NumberSlider.ps1` for initialization and manual-edit regression coverage.
- loot price ranged `int` settings -> integer input field
- hex color settings -> validated `#RRGGBB` input with a color preview
    - Status Report color applies to report text and the teammate outline
    - optional Health Status coloring replaces the outline color per teammate while leaving report text on the normal Status Report color
    - health colors blend continuously through Low at 30%, Medium at 65%, and Full at 100%
    - the health score starts from total body HP, is capped by head/thorax health, and is partially reduced by stomach damage so critical torso damage cannot be hidden by healthy limbs
    - optional Always Highlight keeps only the teammate outline active between Status Reports; the Status Report highlight master toggle must also be enabled, and report text remains timed
    - triggering Status Report while Always Highlight is active clears the outline renderer state for one frame before rebuilding it, matching an Off/On cycle so stale EFT LOD or equipment renderers do not leave stray lines
    - Enemy Marker colors apply when the enemy is visible or out of sight
- `LoadoutManagementMode` -> mutually exclusive radio-style toggle rows
- `KeyboardShortcut` -> press-to-capture button
- everything else -> read-only text fallback

Fresh configurations and Reset to Defaults use:

- Minimum Price: `20000`
- Maximum Price: `5000000`
- Pickup Food, Pickup Meds, and Pickup Gear: disabled
- Pickup Weapons and Pickup Valuables: enabled
- Loadout Management: `Immersive`

### Raid faction hostility setting

`Faction Hostilities` is a default-on Raid setting that registers BEAR and USEC as opposing factions and registers PMCs against Scavs, Scav bosses, and their followers when bots activate. Follower groups do not accept a Scav from that faction matrix alone: the Scav must first have the player or any follower in its enemy relationship, actively target one of them, or enter through a direct aggression cause. This keeps a follower from initiating against a Scav that remains neutral to the whole squad while still reacting when the Scav is hostile to the player but has not separately targeted the follower. Scavs start neutral toward Cultists, Raiders, and Rogues; those three factions warn Scavs and can turn hostile if the warning is ignored. Partisan is excluded so his stock karma, zone, and proximity hostility logic remains authoritative. A player Scav already marked hostile by Fence karma or as free-to-kill keeps the game's existing hostility instead of being reset to neutral. Existing non-combat/quest-protected roles remain excluded. It does not make same-side PMCs hostile or bypass normal sight and hearing. The setting is disabled while a raid is active because existing bot relationships cannot be safely undone or rebuilt mid-raid.

EFT controls the Shoreline gate sentries' access checks and the relationship between RUAF and the player inside Terminal. Faction Hostilities skips `sentry`, `vsRF`, `vsRFSniper`, `vsRFFight` and `civilian` on activation and reassessment. Followers still require hostile intent toward the squad before engaging these characters on their own and can retaliate when attacked. Black Division remains hostile to PMCs.

When EFT reassesses two ordinary bot groups, the same hostile faction pairs remain enemies even on maps with missing hostility settings. Squad relationships, recruited Scavs, explicit allies and noncombat roles retain their own rules. A hostile relationship alone does not grant detection or permission to fire.

### Loadout Management setting

`Loadout Management` is its own settings group placed after `Raid Settings`.

The group is hidden in raid-restricted settings contexts, including the in-raid `Squad Settings` overlay, so the loadout economy mode cannot be changed while a raid is active.

It is rendered as three mutually exclusive rows using cloned Ragfair `UIAnimatedToggleSpawner` controls under one `ToggleGroup`:
- `Restricted`
- `Immersive`
- `Realistic` (stored internally as `Extreme`)

The rows are intentionally vertical: each row shows the mode description on the left and the selectable mode toggle on the right.

When Restricted is selected, a nested Field Upkeep checkbox appears between Restricted and Immersive, outside the radio ToggleGroup. It defaults off. Enabled, it preserves raid wear, consumed supplies and follower injuries while gear remains protected from death loss and extraction; disabled, raid outcomes retain the saved kit and HP unchanged. Existing wounds still need paid treatment or passive recovery and continue to block raid admission. Immersive/Realistic retain injuries automatically. The preference is shared across both gameplay modes. The Loadout Management section remains unavailable in raid-restricted settings contexts.

Changing modes applies immediately and syncs to the server. `Immersive` is the default in both Guns for Hire and Allegiance, and Loadout Management is editable outside raids in either mode. Both use one shared saved selection that persists across gameplay-mode switches. Existing saved choices are retained; all three modes edit real `Default` equipment. Legacy preset selections restore the saved `Default` automatically.

When a mode change is applied, the client saves the BepInEx setting, syncs the new mode to the server, and rebuilds the settings entries. The settings scroll position is captured before this rebuild and restored after Unity finishes recalculating the layout, so the view does not jump back to the top.

### Looting setting

`Looting Settings` is placed after `Raid Settings` and controls follower-commanded looting from non-teammate bodies and containers.

Detailed looting behavior is documented in `docs/Looting.md`.

`Minimum Price` is the lowest rouble value an item tree must have before a follower will take it. `Maximum Price` is the highest rouble value an item tree may have before a follower will take it. A value of `0` disables that bound. Money ignores both bounds when `Pickup Valuables` is enabled.

These thresholds apply to each candidate item tree once: weapons include attached mods, helmets include attached devices, and armor or rigs include their installed plates and carried contents. The command still requires the complete item to fit in the follower's backpack or pockets. If armor or a rig stays behind, eligible contents can be considered separately; installed plates require at least 50 percent durability, while loose plates remain excluded.

The category checkboxes default on and are applied before price:

- `Pickup Food` covers food and drinks.
- `Pickup Meds` covers usable medical items, drugs, stimulators, and med kits.
- `Pickup Valuables` covers barter items, keys, special items, info items, money, and other non-gear loot.
- `Pickup Weapons` covers weapons, ammunition, magazines, weapon mods, and grenades.
- `Pickup Gear` covers helmets, body armor, armored rigs, and tactical rigs.
- Empty-slot acquisition needs no separate toggle. `Pickup Weapons` or a weapon request enables weapon acquisition, and `Pickup Gear` or a gear request enables existing empty-vest acquisition. Occupied equipment is never replaced. With raid gear persistence enabled, equipped acquisitions stay in the escaped teammate's kit. Restricted with Field Upkeep off returns tracked equipped weapons through squad-member mail. Field recruits do not send returns.

Crossing into or out of `Realistic` also strips the secure-container tree from saved teammate `Default` loadouts before the next profile/edit view can expose it.

Detailed gameplay behavior, current server-side mode-switch behavior, and pending implementation gaps are documented in `docs/Loadout-Management.md`.

Shortcut capture behavior:

- opens capture mode when its action button is clicked
- `Escape` cancels capture
- `Backspace` or `Delete` clears the shortcut
- otherwise the next non-modifier key becomes the main key and current Ctrl/Shift/Alt state becomes modifiers

### Raid overlay path

There is also a separate in-raid-style access point for the settings panel:

- `Squad Settings` button cloned from the menu `hide/resume` button

This opens the same settings content inside `screenRoot` as a standalone overlay with a cloned back button. It shows only the settings tab and is separate from the side-selection-hosted `My Squad` entry flow.

The completed settings hierarchy is retained while its menu/raid restriction context is unchanged. When the in-raid pause menu exposes the `Squad Settings` button, the raid-restricted version is prepared while the overlay is still hidden, so opening the overlay does not normally destroy and recreate every settings row. A context change between menu and raid still triggers one rebuild so hidden and disabled settings remain correct.

### Current settings limitations

- no staged save/cancel flow
- no settings search/filter
- no per-setting dependency/disable logic beyond what each control directly supports
- still tightly coupled to BepInEx config entries rather than a dedicated persisted UI model

## Part 3: Mode

The `Mode` tab follows `Settings` (Roster, Settings, Mode) and uses its own panel in the same side-selection host. Its shell matches the settings panel dimensions. After the initial mode choice, opening My Squad starts on `Roster`; switching tabs shows only the selected panel. All three panels are retracted when the host closes, and all three cloned tab controls are cleaned up.

The panel contains two mutually exclusive, vertically arranged options:

- `Guns for Hire` (initial selection)
- `Allegiance`

Gameplay behavior is documented separately in [Guns for Hire](Guns-for-Hire.md) and [Allegiance](Allegiance.md). [Gameplay modes](Gameplay-Modes.md) owns coordinated switching, separate rosters and settings restoration. Guns for Hire exposes Add Teammate; Allegiance hides it. Switching clears the outgoing squad selection and refreshes roster/social data, without deleting either roster. Switching is unavailable during raids; the in-raid Squad Settings overlay continues to show only Settings.

The two options are stacked vertically in dark full-width rows with gold dividers. Each row has a location-screen radio indicator to the left of its name and description. Clicking the indicator or row selects that option and clears the other.

The Guns for Hire description is: "Hire and equip your squad before deploying. Make Tarkov yours, and play by your own rules."

The Allegiance description is: "Play by Tarkov's rules. Alliances are formed, not bought. Find your allies in the field, and escape together."

Gameplay Mode and Enemy Tracking reuse the native location-time `Toggle` through [the shared radio helper](../client/Components/SquadControlMenuUi.RadioControls.cs). Each selector has its own `ToggleGroup`, with the cloned raid-time events replaced before activation. A circular radio fallback is used if the native prefab has not loaded. Names and descriptions use the central `socialUi` language entries and embedded English fallback. Existing raid restrictions and Allegiance setting locks remain enforced.

### Friendly Encounters label

The penalty amounts, triggers and real-time expiry are owned by [Allegiance](Allegiance.md#friendly-encounters-penalties).

While a penalty is active, Roster displays a small red label beneath the Roster tab, aligned with its left edge: `-15% Friendly Encounters (24h)` for one active kill, or `-30% Friendly Encounters (24h)` for two. The label belongs to the roster panel rather than the moving card shell. Each kill adds a 15% relative reduction, stacking to a maximum of 100%, with independent expiry. The countdown shows the next expiry; the total is recalculated when that entry expires. Changing the chance slider changes the probability being reduced rather than the displayed reduction percentage. The displayed time rounds up in half-hour steps above two hours, 0.1-hour steps from two hours to one hour, and one-minute steps below one hour. Actual expiry is exact and the label disappears when no penalties remain. The countdown updates while Roster is open without per-frame string formatting or HTTP polling.

## Part 4: Profile Screen

### What the profile screen is

The profile screen is not part of the side-selection host. It is the stock `OtherPlayerProfileScreen`, patched when the viewed profile is a teammate rather than the local player.

This is the current detail/customization surface for a selected squad member.

### Entry and return path

Roster profile open calls:

- `ShowPlayerProfileScreen(accountId, EItemViewType.OtherPlayerProfile)`

Before opening, the code sets a pending back override. When the profile screen closes, that override re-opens `My Squad`, so the user returns to the roster rather than being dropped somewhere else in menu history.

If EFT cannot fetch the teammate profile and returns no profile-screen controller, the pending back override is cleared and a localized corruption/fetch warning is shown instead of failing silently.

### Teammate gating

The profile patch only activates when:

- the viewed profile is not the local player
- teammate profile options load successfully from:
    - `POST /singleplayer/pitfireteam/teammate/profile/options`
- at least one loadout option exists

If those conditions fail, the stock profile mostly stays in charge.

### What gets changed on teammate profile

For teammate profiles the patch:

- hides stock report actions
- hides View Hideout as shared teammate presentation before selecting the ordinary or Proficiency-only layout; suppression does not depend on rename controls
- clears the stock right-side profile content blocks
- keeps the stock clothing selectors near the bottom of the model preview above `PROFICIENCY`, whether the teammate is healthy or wounded. Total HP and `HEAL` appear above the selector arrows while wounded. Treating the teammate leaves the selectors in place. Closing or switching profiles restores the native panel position.
- lists the player's unlocked BEAR, USEC, and Savage clothing once per suite. When the profile opens, each selector also includes the teammate's currently equipped piece. After a change, reopening the profile drops the previous piece unless the player has unlocked it.
- arranges four two-column rows: top/bottom clothing selectors, `PROFICIENCY`/tactic, `EDIT LOADOUT`/`KIT LOADOUTS`, then `EDIT NAME`/voice
- preserves the native selector geometry, row spacing and live action callbacks when placing the buttons
- clones and hosts a filtered `SkillsScreen`
- moves the faction badge down to fit the custom rows
- clones the stock hideout button for `EDIT NAME`, beside a native-style voice dropdown

When Interface11Backport is installed, its clothing-cell patch is skipped for panels inside the active managed teammate profile. Both the actual outfit row and the templates for tactics, equipment and voice keep their native dropdowns. The player's Character tab can still use the backport's clothing cells.

### Persisted profile actions

Verified persisted actions today:

- suit/body/feet change
    - `POST /singleplayer/pitfireteam/teammate/profile/suit`
- rename
    - `POST /singleplayer/pitfireteam/teammate/profile/rename`
- voice
    - `POST /singleplayer/pitfireteam/teammate/profile/voice`
- real `Default` equipment transfer
    - `POST /singleplayer/pitfireteam/teammate/profile/default-equipment`
- tactic
    - `POST /singleplayer/pitfireteam/teammate/profile/tactic`
- aggression
    - `POST /singleplayer/pitfireteam/teammate/profile/aggression`
- proficiency percentages
    - `POST /singleplayer/pitfireteam/teammate/profile/proficiency`

After successful profile-side persistence the code marks the squad roster dirty so the next `My Squad` reopen can refresh changed tiles.

Pending recruit friend requests also open through `OtherPlayerProfileScreen`, but remain read-only. Their stock empty favorite-item and achievement sections are replaced with the same filtered follower-skills panel used for accepted teammates; teammate management controls stay unavailable until the recruit is accepted.

### Loadout and tactic selectors

The loadout/tactic row is still based on `InventoryClothingSelectionPanel`.

Upper control in `Restricted`, `Immersive`, and `Realistic`:

- saved-loadout selection is hidden
- the row becomes `EDIT LOADOUT`
- `Default` is the real editable gear surface
- full kit acquisition is handled by the separate `KIT LOADOUTS` button, which sends the teammate's previous active kit back through the pitFireTeam courier before equipping the newly purchased kit

Lower dropdown:

- current tactic
- populated from backend tactic options, with a client fallback list of:
    - `Rifleman`
    - `Marksman`
- `Protector` is intentionally hidden for the beta release and old persisted values normalize back to `Rifleman`

Equipment saves and kit purchases persist through the backend and refresh the live profile visualization.

### Proficiency dialog

`PROFICIENCY` opens the teammate-profile modal that owns follower proficiency controls. Its panel uses the same draggable header behavior and title styling as `Edit Loadout`.

An addon may return `LockCombatSettings` independently of the Proficiency-only layout. This hides the tactic, Aggression and Self-Determination controls, preserves their saved numeric values during Reset and excludes determination from delayed proficiency writes. The server also protects the corresponding mutation routes. Identity, equipment and proficiency controls retain their normal permissions. Going Rogue applies this capability to [exUsec teammates](../going-rogue/docs/ExUsec-Combat.md).

Proficiency-only companions such as the Goons also hide Aggression and Self-Determination, with the same server mutation protection. This does not apply the Rogue-only Rifleman tactic override to boss profiles. The dialog creates only its visible rows: five for ordinary teammates or three when combat settings are locked. Both use a 12-unit gap below the 36-unit header, 56-unit rows separated by 6 units, and a compact Reset footer. Panel height is 416 or 292 UI units respectively; the three-row panel does not reserve space for hidden controls.

Behavior:

- `Aggression` is functional: its current value comes from teammate profile options, values are clamped to `0..100`, and persistence is delayed/debounced before posting to the backend
- marksman tactic uses aggression as a tactic-relative offensive auto-search control
- `Vision`, `Precision`, and `Reaction` are functional `0..200` percentage sliders with neutral default `100`
- `Vision` changes only the follower's detection-distance multiplier
- `Precision` changes shot accuracy, contributes half of the final aim-speed multiplier, and sets a conservative native non-head-to-head enhancement chance from `10%` at Precision `0` through `40%` at `100` to `70%` at `200`
- `Reaction` changes visual-recognition speed, contributes the other half of final aim speed, and scales the short direct-fire gate used by core close dogfights
- the bottom `RESET` button restores Vision, Precision, and Reaction to `100`, restores Aggression to the active tactic's default (`50` for Rifleman or `30` for Marksman), updates all four visible sliders immediately, and persists one aggression update plus one proficiency-object update
- the current values load from teammate profile options; changing any slider updates one follower-local proficiency object and persists the whole object after a short debounce
- saved values flow through follower details and are snapshotted when that teammate spawns

#### Proficiency percentage contract

The three proficiency values are direct percentage modifiers:

```text
effective multiplier = slider value / 100
```

- `0` represents `0%`
- `100` represents the unchanged class/tactic default (`1.0x`)
- `120` represents `120%` (`1.2x`)
- `150` represents `150%` (`1.5x`)
- `200` represents `200%` (`2.0x`)

The modifiers are stored per saved teammate and applied **after** that follower's role and combat tactic have finalized their own proficiency values. They never replace those values with one global baseline. Changing a teammate between Rifleman and Marksman therefore changes the baseline that `100%` represents, while the saved percentages remain relative to the selected class.

Final aim speed deliberately combines two player-facing qualities:

```text
vision range factor = Vision / 100
accuracy factor = Precision / 100
recognition-speed factor = Reaction / 100
aim-speed factor = (Precision + Reaction) / 200
head preference = 10 + 0.30 * Precision                         (Precision 0..100)
head preference = 40 + 0.30 * (Precision - 100)                (Precision 100..200)
```

This means Precision `100` plus Reaction `100` keeps normal aim speed, either value at `200` while the other stays at `100` produces `1.5x` aim speed, and both at `200` are required for `2.0x` aim speed.

For profile compatibility and recorder detail, storage retains the four granular fields `VisionDistance`, `VisionSpeed`, `AimSpeed`, and `Accuracy`. Their authoritative mapping is `VisionDistance = Vision`, `VisionSpeed = Reaction`, and `Accuracy = Precision`; `AimSpeed` is a derived compatibility field recalculated as the average of Precision and Reaction. Existing saved profiles naturally carry their former recognition-speed value into the new Reaction slider.

The applied runtime modifier is an immutable spawn-time snapshot. Profile changes affect the teammate the next time that follower is spawned, normally in the next raid; they do not rewrite the settings object of an already-active follower.

Concrete `Vision` distance examples:

| Runtime path | Rifleman at `100` | Marksman at `100` | Marksman at `150` |
|---|---:|---:|---:|
| Vanilla/core `VisibleDistance` | `185m` | `210m` | `315m` (`210 x 1.5`) |
| SAIN-normalized `VisibleDistance` | `250m` | `275m` | `412.5m` (`275 x 1.5`) |

Meaning of each percentage:

- `Vision`: multiplies only the finalized detection distance. `150` sees up to `1.5x` farther than that class's default; it does not make recognition faster.
- `Precision`: multiplies shot-execution accuracy, tightening scatter, accelerating precision convergence, and reducing external-SAIN recoil at the core compatibility boundary. It supplies half of the combined aim-speed value and maps piecewise to a `10%` / `40%` / `70%` chance to promote a native non-head target to a verified head target at slider values `0` / `100` / `200`.
- `Reaction`: multiplies the visual visibility-gain rate and supplies the other half of combined aim speed. On the core combat path it also scales the `0.2s` close-dogfight direct-fire gate; this gate is `0.2s` at `100`, `0.1s` at `200`, and never delays the normal aim/shoot worker once that worker is independently ready.

Vision, Precision, Reaction, and general compatibility with the external SAIN plugin are core-owned and must work in all three runtime modes: no SAIN, SAIN installed without the addon, and SAIN with the addon. The optional addon consumes this base proficiency contract; its [combat ownership](../addon/docs/Integration.md) does not change these percentages or shared presets. The combined Precision/Reaction aim-speed factor is applied after the final EFT-or-SAIN aim-time calculation, and Precision's Accuracy factor is applied to SAIN's final calculated recoil by the main plugin rather than the addon.

EFT chooses the body part first. External-SAIN compatibility first prefers an eligible body point after native selection, retaining exposed-part fallback if the body is blocked. Precision then operates on that baseline; an already selected head is preserved without another probability roll. If it is not the head, Precision gets one opportunity per normal retarget interval to promote the choice to the head, and only when the shared correction verifies a visible, shootable head lane. A hidden head leaves the native target untouched; a sole exposed head can still replace an invalid covered-body fallback. The core direct-fire overlay calls EFT's native `GetVisiblePartToShoot()` selector rather than the body-only `CurrentEnemyTargetPosition(false)` helper, then receives the same enhancement. A promoted head stays selected for the retarget interval while it remains shootable, so this does not reroll on every shot. The older SAIN 4.5.0 global center-mass height clamp is corrected only when it lowers a head that SAIN already selected for a pitFireTeam follower.

Reaction does **not** change EFT's `WAIT_NEW_SENSOR` or `WAIT_NEW__LOOK_SENSOR`. Those remain the game's independent ambient look/hearing refresh and stationary-cover look-switch timers.

The raw `0` value remains saved and displayed as `0%`. EFT modifier restoration and inverse calculations cannot safely consume a literal zero, so runtime application uses a project-owned minimum effective factor of `0.05x` (`5%`) for values from `0` through `5`; values above `5` map directly to their displayed percentage.

### Rename flow

Rename uses a custom overlay on top of the profile screen.

Confirmed implementation:

- clones a live stock `NicknameField`
- reuses stock nickname validation
- uses a cloned stock button template for save
- persists through the teammate rename route
- refreshes social list and squad roster state after success

### Voice selector

The name row contains `[EDIT NAME] [voice dropdown]`. The dropdown reuses the stock clothing `DropDownBox`, with localized names from all voice templates loaded by `CustomizationSolver`. USEC, BEAR, Scav, boss and factionless voices can be selected for any teammate, including voices outside the default account choices. Opening the screen never changes the current voice automatically.

The voice selector uses `resources/voice.png` in the native icon frame, preserving aspect ratio and matching the tactic selector's tint. Its icon does not intercept pointer events.

Selecting another voice saves its customization ID to the selected teammate through the mode-gated voice route. The server verifies that it is an existing voice template and saves it in the teammate database without a faction restriction. A failed save restores the previous selection and displays a localized error. A successful save updates the viewed profile and plays EFT's native voice preview. Preview failure does not undo a saved change. The change applies when the teammate next spawns; it does not modify an active follower or the player's voice.

The row disposes its dropdown subscription and popup when destroyed, including profile close and rebuild. Pending recruit previews and ordinary player profiles retain their existing behavior. Layout, popup interaction, preview audio and next-raid speech still require in-game qualification.

### Skills panel

The profile patch also clones a stock `SkillsScreen`, builds a filtered skills profile snapshot, and shows follower-relevant skills inside the profile right side.

This is teammate-only UI and is destroyed/reset on profile close.

The teammate health UI is available in all builds, including Proficiency-only companion profiles. It adds a localized `HEAL` button to the right of the name/EXP block, with total health on the left. Both align vertically with the combined visible name and EXP bounds. They live in an owned overlay host with `LayoutElement.ignoreLayout`, so the profile's native layout cannot append HEAL below its controls. Placement measures the health icon/numbers and button label rather than assuming their root pivots match their visible content. It loads the selected teammate's saved health through `/singleplayer/pitfireteam/teammate/health`; there are no generated sample injuries in the UI. Healthy teammates have no health overlay. In Restricted, new raid injuries require Field Upkeep; Immersive/Realistic retain them automatically. Existing wounds remain visible and treatable after disabling Field Upkeep.

HEAL offers **APPLY {cost} ₽** and **USE MEDKIT**. The first confirms a two-minute server quote; the second closes this choice and opens the native searchable item grid for accessible player medkits. [Medkit treatment](Teammate-Health.md#medkit-treatment) describes resource consumption, lock filtering and partial healing. The money price follows native `HealthObserver`/`HealthTreatmentServiceView`: rounded missing HP per body part, the configured health-point price, Therapist's current loyalty healing coefficient, the player's Charisma discounts, and the player's new-character free-treatment eligibility. Payment uses unlocked stash roubles and counts toward Therapist turnover. The server saves the player's payment before atomically committing restored teammate HP and its receipt. Retries of the completed token cannot charge twice; a lost response reads authoritative payment/health before another service or equipment save is allowed. The player's own health is never treated. Existing effects are rejected in this HP-only pass rather than removed without a quoted effect price.

After saved treatment succeeds, the UI animates to the returned HP and hides the button, total health and body-part bars only after all seven displayed fills finish and every part has full HP. Profile close cancels only the visual wait; the saved transaction remains valid. Reopening/restarting reads saved health, so it cannot recreate the test injuries. The first real payment and reopen flow were observed live: one 7,635-rouble treatment completed. Its whole-stash refresh needed the existing snapshot fallback; treatment now uses the shared, verified money-only update path, preserving other stash item instances.

Saved HP regenerates using the native `OfflineHealthController.Regeneration` body-part values and loop interval with the paying player's active HealthRegeneration bonuses and Hideout Management boost. The server stores a recovery checkpoint in `Health.UpdateTime`, applies completed elapsed loops when health is read/quoted/treated, caps each part at its own maximum and retains the unfinished-loop remainder. Invalid/legacy timestamps start a clock without granting past recovery. The UI polls lightweight health/rate responses on that interval; Debug builds additionally compare the server total with the player's native regeneration rate for qualification. Profile close stops polling; recovery catches up when reopened, including after restarting. A completed natural recovery uses the same full-health/animation hiding gate as paid healing. Recovery polls carry no inventory snapshot.

The total-health widget enables its existing `Buff` child and exposes the server regeneration rate through the display controller's `HealthRate`, converted from HP/second to native HP/minute. `BuffableHealthParameterPanel.SetBuffValue` supplies the blue positive value, two-decimal formatting and up-arrow animation; polling updates the rate when hideout bonuses change. The indicator uses the same total regeneration-capacity convention as the player's widget, and its arrow animates while HP is below maximum. Other profile/skills snapshots retain their default zero rate. The existing footer placement and full-health hiding behavior are unchanged.

Natural recovery can reduce treatment cost while confirmation is open. The server validates that any intervening saved health change is the expected elapsed regeneration, recalculates the current cost, and charges no more than the confirmed quote. Actual new injuries, changed maxima or effects invalidate the quote. [Raid HP retention](Teammate-Health.md) supplies HP-only outcomes and clears effects at raid end; ordinary saved-teammate activation preserves its recovered health rather than restoring full HP.

Custom clothing without an armband mesh mapping keeps EFT's native first-mesh fallback in menu previews. The compatibility prefix resolves that supported key before native dressing and reports each missing body mapping once; live player/bot dressing and saved clothing remain unchanged. The updated money path, regeneration rate equality, live polling and preview fallback still need in-game qualification.

### Current profile limitations

All builds overlay native body-part health bars on the existing left character preview for injured saved teammates. The source is `Menu UI/UI/MatchMaker Side Selection Screen/PMCs/Button/Health Panel`, bound by `MatchMakerSideSelectionScreen._healthPanel`. Its CanvasGroup alpha controls visibility; its silhouette is hidden. Placement uses the rendered ancestor RawImage (`PMCPlayerMV` in side selection), not the inner `PlayerMVObject` 3D transform. Placement waits one frame for layout and preserves native widget scale through the source/target world scales rather than sizing widgets from changing viewport heights. The skills panel stays visible. Closing the profile cancels pending placement and disposes the overlay. Raid-retained HP feeds the existing passive recovery and paid HP treatment. Effects are intentionally discarded after raids; [medkit treatment](Teammate-Health.md#medkit-treatment) restores HP using accessible player medicine resources.

- teammate profile still lives inside `OtherPlayerProfileScreen`, not a dedicated squad detail screen
- head editing is not implemented in this screen
- right-side content is heavily patched and reset-sensitive, so this remains a fragile area

## Current Custom Loadout Editor Status

This is the status of the `Edit Loadout` overlay specifically.

### Current behavior

The `Edit Loadout` button opens a full-screen modal overlay on top of the teammate profile screen.

The overlay currently builds:

- draggable header bar
- subtitle explaining staged real item movement
- left section: cloned fake player stash
- right section: cloned follower inventory/equipment view
- cancel button
- done button

Confirmed implementation details:

- the left stash is a staged stash view built from the player stash
- the right follower inventory is built from staged teammate equipment and a local editor inventory controller
- `Restricted`, `Immersive`, and `Realistic` preserve item ids while editing `Default` so `Done` can commit real item movement
- repair is available for repairable teammate gear in all modes. The editor passes a native repair controller bound to the staged inventory and active session. EFT checks trader and kit availability and reserves kit charges in the staged stash. The server applies the repair and player payment, leaving saved player equipment presets unchanged.
- secure container is removed from the edited equipment before display/save except in `Realistic`
- teammates created while `Realistic` is active start with an editable secure container based on level: Beta below 15, Epsilon below 30, Gamma at 30+
- the follower containers panel currently renders only:
    - `TacticalVest`
    - `Pockets`
    - `Backpack`
    - `SecuredContainer` in `Realistic`
- the follower equipment tab currently renders:
    - scabbard
    - holster
    - both primary weapons
    - eyewear/face cover/headwear/earpiece
    - armor vest
    - armband
- dogtag is removed/hidden from the follower-side editor view
- the `ChracterGear` image is hidden by disabling its `Image`
- the header text is manually rewritten to the teammate name

Verified save behavior:

- the editor uses a staged local stash + follower equipment session
- item edits stay local until `Done`
- the editor opens the teammate's current `Default` equipment
- `Done` saves teammate equipment and the real player stash, then refreshes the live stash view
- no preset naming or overwrite dialog is shown

### Current limitations

- real-item movement is currently limited to `Default`
- spawn preparation and death-stripping behavior are tracked separately in `docs/Loadout-Management.md`

### Going Rogue AcceptScreen equipment

On MatchMaker AcceptScreen, after auto-join selection and before group portraits/models refresh, selected fresh-equipment companions receive one prepared kit. View Profile shows the same item identities, plates, weapon state, ammunition and reserves that spawning consumes. Reopening this screen or viewing a profile does not reroll gear, and entering raid loading keeps the reservation. Late accepted invitations prepare their kits and refresh the active screen as well.

Kicking a Goon releases only his prepared inventory; re-inviting him gets a fresh per-member join revision and a newly generated kit. Remaining Goons keep their current kits. Full membership synchronization prunes removed kits, and retired join revisions reject delayed requests for removed joins. A lost release response does not let the old kit survive re-invitation. Failed regeneration removes the obsolete kit before attempting a replacement, so spawning cannot silently reuse it.

Ordinary teammates keep their existing loadout flow. Goons retain current saved skills, recovered health and Proficiency at spawn; transit keeps carried inventories. Changed raid configuration or gameplay mode invalidates preparation, and raid completion clears it. Stale/missing reservations are rejected at spawn rather than silently replacing displayed gear. Preparation errors use the ordinary client log and existing follower spawn failure path.
