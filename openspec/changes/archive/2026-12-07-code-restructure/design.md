# Design

## Context

See proposal.md (Why / What Changes). This section covers only the current code that shapes the approach.

- `Core/FateEngine.cs` (733 lines) is one `sealed unsafe class`. Its parts share a lot of mutable state: `Status`,
  `Phase`, `mover`, `blacklist`, `lastInteract`, `lastAutoAttack`, `handInStage`, `escortNpc`, `fighting`,
  `currentId` and others. For example, the fight, escort and hand-in methods all write `Status`, call `mover.Step`
  and read or write `lastInteract`.
- `Candidates()` (used only by `TickChoosing`) and `Overview()` (used by `MainWindow`) each have their own copy of
  the eligibility filter and the 4-key ordering. `Eligible()` exists, but `Candidates()` repeats its logic inline.
- `FateEngine.FateRow` (a nested record) and `FateEngine.KindName` are used by `MainWindow.DrawFatesHere` and
  `UiFate.FateListRow`, which is display code reaching into the engine.
- `Ui` is already `static partial` across `Windows/Ui.cs` and `Windows/UiFate.cs`. Colours are split between both
  files, and there are two identical colour converters: `Ui.U32` (41 uses) and `Ui.C` (61 uses).
- `MainWindow.Draw()` draws the header (logo and plugin chips) inline, along with the tab strip and the tab body.
- The repo has no tests and no `.editorconfig`. The only automated checks are `dotnet build` and `dotnet format`.
- `Configuration` is saved through Dalamud's `SavePluginConfig`, so its property names and types are a persistence
  contract.

## Goals / Non-Goals

**Goals:**
- Changes only move or rename code inside the assembly, so the plugin behaves exactly as it does now. Every step
  must build.
- Each file has one purpose that you can tell from its name.
- Duplicated logic (FATE filter/order, colour converter) exists in one place.

**Non-Goals:**
- Fixing bugs or retuning anything: timings, distances, thresholds, FATE ordering, UI text and layout all stay as
  they are, including odd-looking values.
- Splitting `FateEngine` into separate classes behind interfaces, or adding dependency injection or an interface
  for testability.
- Adding a test project. That is out of scope for a pure refactor; see Risks.
- Changing `Configuration`, `Plugin.cs` commands, `Data/FateZones.cs`, `Core/Mover.cs`, `Core/Chocobo.cs`,
  `Core/Game.cs`, the IPC channel names, or the manifest and release files.

## Decisions

### 1. Split `FateEngine` into `partial class` files by concern, not into separate classes

The files are all `Core/FateEngine*.cs`, and each one is a `public sealed unsafe partial class FateEngine`:

| File | Contents |
|---|---|
| `FateEngine.cs` | fields, public state properties, ctor/`Dispose`, `Start`/`Stop`/`Finish`/`Enter`, `OnUpdate`, `Tick`, `GoalReached`, `TickDead`, `Blacklist`, `Interact` |
| `FateEngine.Zones.cs` | `UsableZones`, `GemZones`, `TickToZone`, `HopZone` |
| `FateEngine.Selection.cs` | `KindAllowed`, `Eligible`, `SkipReason`, `Candidates`, `Overview`, `TickChoosing` |
| `FateEngine.Travel.cs` | `TickTravel`, `TickStartNpc`, `HandleDialogs` |
| `FateEngine.InFate.cs` | `TickInFate`, `TickFight`, `TickEscort`, `TickHandIn`, `TickTurnIn`, `KeyItemSlot` |
| `FateEngine.Combat.cs` | `Engage`, `StopFighting`, `FightAttackers`, `PickEnemy`, `FatePickup` |

All fields stay together in `FateEngine.cs`, so anyone reading the code finds the state in one place.

*Alternative considered:* separate classes such as `FateSelector`, `FateActions` and `CombatController`. This was
rejected for this change. The methods share about 10 mutable fields and all write `Status`, so separate classes
would need a shared context object or many parameters. That would be a real redesign of the engine, and with no
tests it carries a high risk of changing behaviour (for example `lastInteract` throttling or `handInStage`
transitions). Partial files give the readability benefit with move-only edits. The proposal says "own class or
file", and this design picks *file* for everything that has state.

### 2. Move stateless helpers into real classes

- New `Core/GameObjects.cs` with `internal static unsafe class GameObjects` holding `Find`, `FindById`, `FateIdOf`,
  `IsEnemy`, `IsMelee` and `FateFriendly`. These methods are already `static` and use no engine state. Their call
  sites change from `Find(x)` to `GameObjects.Find(x)`.
- New `Core/FateRow.cs`: `FateRow` becomes a top-level `public sealed record` in `FateRunner.Core`, with the same
  positional members in the same order. `MainWindow` and `UiFate` refer to `FateRow` instead of
  `FateEngine.FateRow`.
- `KindName` moves out of `FateEngine` and becomes `Fates.KindName(FateKind)` in `Core/Fates.cs`, next to
  `FateKind`. The switch arms and strings are unchanged.

### 3. One eligibility predicate and one ordering for FATE selection

`Candidates()` uses the existing `Eligible(f, level)` instead of its inline copy, which is the same expression term
for term. A new private `Order(IEnumerable<FateInfo>, Vector3 me)` applies the 4-key sort once: in-ring first,
then bonus (if `PreferBonus`), then running, then distance minus progress×3. `Candidates()` and `Overview()` both
call it.

What stays as it is:

- Each method keeps its own source set: `Fates.All()` in `Candidates()`, and `Running || Preparing` in
  `Overview()`.
- `Candidates()` still removes expired entries from the blacklist first, and `Overview()` still doesn't touch it.
- The "fresh" logic stays as it is in each method: `Candidates()` falls back to all eligible FATEs, and `Overview()`
  uses `anyFresh`.

*Alternative considered:* merging the two methods into one. This was rejected because their source sets and side
effects really are different.

### 4. Arrange `Ui` into three files of one partial class, and keep the `Ui.` names

`Ui` stays a single `static partial class` in `FateRunner.Windows`, so the many `Ui.X` call sites don't change.

| File | Contents |
|---|---|
| `Windows/UiTheme.cs` (new) | every colour constant from both files (`Accent`, `Good`, `Bad`, `Warn`, `Muted`, `Fate`, `Fate2`, `Card2`, `TextBright`, `Dim`, `HeroBg`, `HeroEdge`), `ExpansionColor`, `KindColor`, `KindIcon`, `PhaseLabel`, `StateColor`, the colour helpers (`U32`, `Alpha`, `Lerp`, `Clamp01`), and `PushWindowStyle`/`PopWindowStyle` |
| `Windows/Ui.cs` | generic widgets: `Dot`, `Section`, `Pill`, `Help`, `Card`/`CardScope`, `Chip`/`ChipWidth`, `Toggle`, `Bar`, `ItemIcon`, `Logo`, `CardTitle`, panels, `Note`, `Fit`, `Clock`, `Segmented`, `TabStrip`, `StatBox`, `MiniButton*`, `BigButton` |
| `Windows/UiFate.cs` | FATE-specific widgets: `TagAt`, `PhasePill`, `KindBadgeAt`, `GradientBarAt`, `IconOfItem`, `IconAt`, `ProgressRing`, `FateCard`, `FateListRow`, `ZoneTile`, `ExpansionHeader` |

`Ui.C` merges into `Ui.U32`, which is the more descriptive name. Both are `ImGui.GetColorU32(c)`, so this is a
rename at the call sites. The few direct `ImGui.GetColorU32(Ui.X)` calls in `OverlayWindow` stay as they are,
because they are already equivalent.

*Alternative considered:* separate classes such as `Theme` and `FateWidgets`. This was rejected because it would
rewrite every `Ui.` call site for little gain.

### 5. Remove dead code

The following are removed because nothing in the code calls them (checked with a usage search at proposal time,
and checked again by the build after removal):

- **UI helpers:** `CheckCircle`, `ColorButton`, `GradientBar`, `ItemRow`, `LabelValue`, `PanelInner`,
  `PluginStatus`, `Ring`, `StepHeader`, `StepTrack`, and the `StepMark` enum, which only these use. `PanelPad`
  stays because the panels still use it.
- **IPC:** `VNavmeshIpc.Diag`, `WrathComboIpc.DiagSummary`, `Reacquire` and `SetPullSuppression`, plus any private
  helper or `ICallGateSubscriber` field that only these used.
- **Lifestream:** `TeleportToHome`, `TeleportToApartment`, `AethernetTeleportById` and `TeleportToFc`, together
  with their subscriber fields and `GetIpcSubscriber` lines.

`LifestreamIpc.Teleport` and the availability probe stay. Removing a subscriber only stops the plugin from asking
for an unused gate, and Lifestream doesn't notice.

### 6. Extract `MainWindow` sections

`Draw()` gets two new methods: `DrawHeader(Configuration, FateEngine)` for the logo, name, version and chips, and
`DrawTabs(...)` for the overview, tab strip and child body, which returns `changed`. `Draw()` then reads as
header → hero → stats → controls → tabs → save. The existing `Draw*` methods are left alone. The `tab` field moves
up to the other fields.

### 7. Formatting and build

The last step is `dotnet format FateRunner.csproj`, which is allowed to change whitespace only. If it reports
style fixes beyond whitespace, apply them only when they cannot change behaviour, such as `using` order. Success
means:

- `dotnet build --no-restore` shows no new warnings compared with the baseline taken before the first edit.
- `dotnet format --verify-no-changes` passes.

## Risks / Trade-offs

- **No tests, so a mistake made while moving code would only show up in game.** Mitigations:
  - Make edits move-only (cut and paste whole methods) and keep the few logic merges (decision 3, `C`→`U32`)
    mechanical.
  - Commit in small steps, one decision per commit, so `git diff -M` and review can confirm that moved blocks are
    identical.
  - Do a short in-game run before release: start, travel, fight one FATE, hand-in if one is available, then stop.
- **[Risk] The order of operations in `Candidates()` changes when it is rewritten to use `Eligible` and `Order`.**
  Mitigation: keep the blacklist purge first, then the filter, then the fresh fallback, then the sort. Keep the
  `level` value it reads from `Game.JobLevel` once.
- **[Risk] Removed IPC wrappers were meant for future features.** Mitigation: they are recoverable from git history,
  and the IPC channel names are documented by Lifestream and Wrath upstream.
- **[Risk] `dotnet format` with no `.editorconfig` makes large changes.** Mitigation: whitespace changes are fine.
  Leave out anything else that touches semantics. Adding an `.editorconfig` is out of scope.
- **[Trade-off] Partial classes keep a single large type.** The engine is still one 700-line type with shared state.
  It is easier to navigate but no more decoupled. A real decomposition can follow later, once tests exist.

## Migration Plan

There is no data or config migration, because the saved `Configuration` shape is unchanged. Release as usual through
the tag workflow. To roll back, revert the commits, since nothing is persisted differently.
