# Proposal

## Why

The plugin works but the code is hard to read and change: `Core/FateEngine.cs` (~730 lines) mixes the run state machine,
FATE selection, fighting, hand-ins, escorts and game-object helpers in one class; the `Ui` partial class
(`Windows/Ui.cs` + `Windows/UiFate.cs`, ~970 lines) holds colours, generic widgets and FATE-specific widgets with no
clear split; and several helpers are never called. Tidying this now keeps later features and fixes small and safe.

## What Changes

Structural goal: each file owns one concern, dead code is gone, and in-game behaviour stays exactly the same.

- Split `FateEngine` into smaller, focused parts: the phase loop/run state stays in `FateEngine`; FATE choosing and
  skip reasons, in-FATE actions (fight, escort, hand-in/turn-in) and game-object lookups (find, enemy/friendly checks,
  interact) each move to their own class or file under `Core/`.
- Move FATE-overview types out of the engine (e.g. the nested `FateEngine.FateRow` record and `KindName`) so the UI no
  longer depends on engine internals for display data.
- Reorganise the `Ui` helpers: one place for theme colours/styles, one for generic widgets, one for FATE-specific
  widgets; merge duplicate helpers (`Ui.U32` vs `Ui.C`).
- Break `MainWindow` into smaller section-drawing pieces where a method draws more than one section.
- Remove unused code: UI helpers `CheckCircle`, `ColorButton`, `GradientBar`, `ItemRow`, `LabelValue`, `PanelInner`,
  `PluginStatus`, `Ring`, `StepHeader`, `StepTrack` (and types used only by them), and unused IPC wrappers
  (`VNavmeshIpc.Diag`, `WrathComboIpc.DiagSummary`/`Reacquire`/`SetPullSuppression`, unused Lifestream teleports).
- Revised after review: no public member is removed or renamed. The unused public UI helpers are kept in
  `Windows/UiCompat.cs`, the IPC wrappers stay as they are, `FateEngine.FateRow` stays nested, and
  `FateEngine.KindName` forwards to the new `Fates.KindName`.
- Make the code pass `dotnet format --verify-no-changes` and build without new warnings.

Not changing: slash commands (`/fr`, `/faterunner`), the saved `Configuration` fields and their names, IPC channel
names, FATE selection order, timings, window layout and text. No **BREAKING** changes.

## Capabilities

### New Capabilities
None.

### Modified Capabilities
None. This is a pure refactor; the change is marked `skip_specs: true` in `.openspec.yaml`.

## Impact

- Code: `Core/FateEngine.cs` (split), new files under `Core/`, `Windows/Ui.cs`, `Windows/UiFate.cs`,
  `Windows/MainWindow.cs`, `Windows/OverlayWindow.cs` (call-site updates), `Ipc/*.cs` (dead wrappers removed).
- Unchanged: `Configuration.cs` serialised shape, `Plugin.cs` commands, `FateRunner.json`, `repo.json`, release
  workflow, dependencies.
- Risk: the repo has no automated tests, so equivalence is checked by build, `dotnet format`, and careful
  move-only edits; an in-game smoke run is recommended before release.
