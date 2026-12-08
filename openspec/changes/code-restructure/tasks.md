# Tasks

Refactor only: observable behaviour must not change. The repo has no test project, so `dotnet build`, `dotnet format`, and
grep checks serve as the acceptance checks. After every task, `dotnet build FateRunner.csproj --no-restore` must succeed
without adding new warnings compared with the baseline from 1.1.

## 1. Baseline

- [x] 1.1 Run `dotnet restore FateRunner.csproj` and then `dotnet build FateRunner.csproj --no-restore`. Record the warning count as the baseline. Verify: the build succeeds and the count is noted in the commit message or PR description.

## 2. Dead code removal (design §5)

- [x] 2.1 Remove the unused UI helpers `CheckCircle`, `ColorButton`, `GradientBar`, `ItemRow`, `LabelValue`, `PanelInner`, `PluginStatus`, `Ring`, `StepHeader` and `StepTrack`, and the `StepMark` enum. Keep `PanelPad`. Verify: `grep -rwE 'CheckCircle|ColorButton|GradientBar|ItemRow|LabelValue|PanelInner|PluginStatus|Ring|StepHeader|StepTrack|StepMark' --include=*.cs .` returns nothing, and the build succeeds.
  - Revised after review: these are public members of the public `Ui` class, so they were kept (moved verbatim into `Windows/UiCompat.cs`) to preserve the public interface.
- [x] 2.2 Remove `VNavmeshIpc.Diag`, plus `WrathComboIpc.DiagSummary`, `Reacquire` and `SetPullSuppression`, and any private members only they used. Verify: grep for these names in `*.cs` returns nothing, the IPC channel strings for the remaining members are unchanged in `git diff`, and the build succeeds.
  - Revised after review: public IPC wrapper methods are kept unchanged (Ipc/ restored to `main`) so consumers are not broken.
- [x] 2.3 Remove `LifestreamIpc.TeleportToHome`, `TeleportToApartment`, `AethernetTeleportById` and `TeleportToFc`, together with their subscriber fields and `GetIpcSubscriber` lines. Keep `Teleport` and the availability probe. Verify: grep for these four names returns nothing, `Lifestream.Teleport` is still subscribed, and the build succeeds.
  - Revised after review: the four public Lifestream wrappers are kept unchanged.

## 3. Core types and helpers (design §2)

- [x] 3.1 Move `FateEngine.FateRow` to a top-level `public sealed record FateRow` in `Core/FateRow.cs` with the same positional members in the same order. Update `MainWindow` and `UiFate` to use it. Verify: `grep -rn 'FateEngine.FateRow' --include=*.cs .` returns nothing, and the build succeeds.
  - Revised after review: `FateRow` stays nested as the public `FateEngine.FateRow` (declared in `FateEngine.Selection.cs`) so the public type name is unchanged; no `Core/FateRow.cs`.
- [x] 3.2 Move `KindName` from `FateEngine` to `Fates.KindName(FateKind)` in `Core/Fates.cs` with the strings unchanged, and update its callers. Verify: `grep -rn 'FateEngine.KindName' --include=*.cs .` returns nothing, the switch arms match the originals in `git diff`, and the build succeeds.
  - Revised after review: `Fates.KindName` holds the switch; the public `FateEngine.KindName` is kept and forwards to it.
- [x] 3.3 Create `Core/GameObjects.cs` containing `internal static unsafe class GameObjects` with `Find`, `FindById`, `FateIdOf`, `IsEnemy`, `IsMelee` and `FateFriendly` moved verbatim, and update the engine's call sites. Verify: these methods are no longer declared in any `FateEngine*.cs` file (grep for `static .* (Find|FindById|FateIdOf|IsEnemy|IsMelee|FateFriendly)\(`), and the build succeeds.

## 4. FateEngine split (design §1, §3)

- [x] 4.1 Make `FateEngine` a `public sealed unsafe partial class`. Move the methods verbatim into `FateEngine.Zones.cs`, `FateEngine.Selection.cs`, `FateEngine.Travel.cs`, `FateEngine.InFate.cs` and `FateEngine.Combat.cs` as listed in the table in design §1. All fields stay in `FateEngine.cs`. Verify: all 6 files exist, no field declarations are outside `FateEngine.cs`, `git diff -M --stat` shows the moves, and the build succeeds.
- [x] 4.2 In `FateEngine.Selection.cs`, add a private `Order(IEnumerable<FateInfo>, Vector3)` that applies the 4-key sort. Have both `Candidates()` and `Overview()` use it, and have `Candidates()` use `Eligible()` instead of its inline filter. Keep `Candidates()` in this order: blacklist purge, then filter, then fresh fallback, then sort. Verify: `OrderByDescending(f => f.Id == inRing)` appears exactly once in `Core/` (grep), `Overview()` still never writes `blacklist`, and the build succeeds.

## 5. UI reorganisation (design §4, §6)

- [x] 5.1 Create `Windows/UiTheme.cs` as part of `partial class Ui`, and move into it the colour constants from `Ui.cs` and `UiFate.cs`, `ExpansionColor`, `KindColor`, `KindIcon`, `PhaseLabel`, `StateColor`, `U32`, `Alpha`, `Lerp`, `Clamp01`, `PushWindowStyle` and `PopWindowStyle`. Verify: neither `Ui.cs` nor `UiFate.cs` declares a `static readonly Vector4`, and the build succeeds.
- [x] 5.2 Merge `Ui.C` into `Ui.U32` by renaming every call site. Verify: `grep -nE '\bC\(' Windows/*.cs` finds no calls to the helper, only one `GetColorU32(c)` helper is declared in `Ui`, and the build succeeds.
- [x] 5.3 Move the generic widgets `Fit`, `Clock`, `Segmented`, `TabStrip`, `StatBox`, `MiniButton`, `MiniButtonWidth` and `BigButton` from `UiFate.cs` to `Ui.cs`, so that `UiFate.cs` keeps only the FATE-specific widgets. Verify: the method lists match design §4, and the build succeeds.
- [x] 5.4 Split `MainWindow.Draw()` into `DrawHeader(...)` and `DrawTabs(...)`, which returns `changed`, and move the `tab` field up to the other fields. Verify: `Draw()` only calls header → hero → stats → controls → tabs → save, the UI strings are unchanged (`git diff` shows no edited string literals), and the build succeeds.

## 6. Integration checks (design §7)

- [x] 6.1 Run `dotnet format FateRunner.csproj`. Keep whitespace and `using`-order fixes, and revert anything that changes semantics. Verify: `dotnet format FateRunner.csproj --verify-no-changes` exits 0.
- [x] 6.2 Run a final `dotnet build FateRunner.csproj --no-restore`. Verify: it succeeds with at most the baseline warning count from 1.1, and `git diff main --stat` shows no changes to `Configuration.cs`, `Plugin.cs`, `FateRunner.json`, `repo.json` or `.github/`.

## Workflow follow-up

- Do a short in-game test run before tagging a release: `/fr start`, travel to and finish one FATE (a hand-in if one is available), then `/fr stop`.
- Archive the change after review.
