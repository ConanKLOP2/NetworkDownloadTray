# AGENTS.md — NetworkDownloadTray

Instructions for any coding agent working in this repo. `README.md` (Vietnamese) is the user-facing
description; this file covers what an agent needs to change the code safely.

## Project

Windows-only WPF tray app (.NET 10, `net10.0-windows`) that shows **download Mbps** as pixel digits in
the system tray, sampled once per second. Single project + one xUnit test project.

- Dependencies: `H.NotifyIcon.Wpf` 2.4.1 (tray), `CommunityToolkit.Mvvm` (`ObservableObject`).
- Language: chat answers, PR bodies, UI text and project docs (`README.md`, `PLAN.md`, `IMPLEMENTATION_HISTORY.md`,
  `RELEASE_CHECKLIST.md`, `OPTIMIZATION_PLAN.md`) are Vietnamese (the first eight sections of
  `OPTIMIZATION_PLAN.md` are the original English record; new sections are Vietnamese). Code, comments, commit messages and agent files
  (`AGENTS.md`, `CLAUDE.md`) are English. `CLAUDE.md` only points here; keep each rule in one place.
- Keep this file short. Do not commit agent-generated report or status files; history goes to `IMPLEMENTATION_HISTORY.md`.

## Commands

```powershell
dotnet build NetworkDownloadTray.sln -c Release          # must be 0 warnings, 0 errors
dotnet test  NetworkDownloadTray.sln -c Release          # expect 0 failed, exactly 1 skipped (NativeTrayTests)
dotnet test  NetworkDownloadTray.sln -c Release --filter "FullyQualifiedName~RendererTests"
```

- Native tray test needs an interactive desktop with Explorer: set `NDT_DESKTOP_TESTS=1`, run, then unset.
- Publish (never trim, never `InvariantGlobalization`):
  - `-p:PublishProfile=portable` → framework-dependent + ReadyToRun, **x64 only**, `outputs\portable` (copy the whole folder).
  - `-p:PublishProfile=win-x64` → self-contained single file + ReadyToRun, `outputs\win-x64`.
  - To publish elsewhere add `"-p:PublishDir=<dir>\"`. If `NetworkDownloadTray.exe` is running from that
    folder, its files are locked (single-instance app): stop the process first, relaunch it afterwards, and say so.

## Architecture (data flow)

```
NetworkStatisticsProvider  (cached NetworkInterface list + one GetIfTable2 per tick; managed fallback)
  → NetworkSpeedReader     (AdapterFilter + user overrides → included counters; lock-free override swap)
  → AdapterCounterTracker  (delta → Mbps; allocation-free double buffer)
  → DownloadMonitorService (1 s DispatcherTimer, Task.Run sampling, results raised on the UI dispatcher)
  → App.xaml.cs            (wires TrayIconService + lazily created MainWindow)
```

- `Services/Native/IpHelperApi.cs` — `GetIfTable2`/`FreeMibTable` interop, `MIB_IF_ROW2` offsets.
- `Services/TrayIconRenderer.cs` — pixel glyphs → 32bpp ICO bytes in memory; `TrayIconService` owns the `TaskbarIcon`.
- `SettingsService` (`%AppData%\NetworkDownloadTray\settings.json`, atomic temp-file replace),
  `WindowsStartupService` + `IStartupStore` (HKCU Run), `AppLog` (`%LocalAppData%\NetworkDownloadTray\app.log`).

## Invariants — do not break

- **Adapter ID = `NetworkInterface.Id`** (`{GUID}` string). It is the persisted key of user overrides.
  Join native rows by parsed `Guid`, never by string compare.
- **Native interop:** `MIB_IF_TABLE2` rows start at offset 8, stride 1352; `MIB_IF_ROW2` InterfaceGuid @12,
  Type @1128, OperStatus @1156, InOctets @1208. Always `FreeMibTable` in `finally`. No `unsafe`
  (`AllowUnsafeBlocks` is off) — use `Marshal.Read*`, following the existing `DllImport` style.
- **Tray icon ownership:** assigning `TaskbarIcon.Icon` hands the `Icon` to H.NotifyIcon, which disposes the
  previous one. Never dispose the icon currently assigned. Never use `Bitmap.GetHicon` or write temp ICO files.
- **Icon content:** max 4 characters, clamp at 9999; at 16 px 1–2 digits use 5×7 glyphs, 3 digits 4×7 and
  4 digits 3×7, always with an empty column between glyphs. `...` = measuring, `-` = unavailable. No Gbps, no upload.
  Tooltip/window show the full value. The renderer draws on a 16, 20 or 24 px canvas (per-canvas layout table in
  `TrayIconRenderer`) and enlarges it by a whole factor, centred; never go back to fractional nearest-neighbour scaling.
- **Icon colour:** yellow `#FFD237`, or dark amber `#7A5200` only when HKCU `...\Themes\Personalize\SystemUsesLightTheme`
  is a DWORD 1 (not `AppsUseLightTheme`; read only). The flag is cached: read at startup and on
  `UserPreferenceChanged` / `DisplaySettingsChanged` / `TaskbarCreated`, never on the 1 s tick. Under High Contrast the
  system `WindowText` colour replaces both (flag asked with `SystemParametersInfo`, same events, not WPF's cache).
  The icon cache key is (text, size, theme, contrast colour); a failed push stays dirty and is retried.
- **Single instance:** mutex `Local\NetworkDownloadTray` plus auto-reset event `...\NetworkDownloadTray.Show`; a second
  launch signals the event (opened before the mutex, so no signal is lost) and exits. Double-click / keyboard select on
  the tray icon and the bold `Open` item do the same as that signal.
- **ICO output is golden-hashed** (`RendererTests.EncodedIcoMatchesGoldenHash`). Encoder refactors must keep
  bytes identical. Intentional glyph changes: re-capture only the affected hashes and say why in the comment.
- **Window:** colours come only from `Themes\Dark.xaml` / `Themes\HighContrast.xaml` (same brush keys, merged by
  `MainWindow.ApplyTheme`; control styles exist only in the dark one) via `DynamicResource`. Keep fixed grid columns'
  `MinWidth` equal to `Width` (star columns would squeeze them) and column virtualization off (it mis-renders with star
  columns). The size is clamped to the monitor work area; short windows compact, then scroll. Esc, the X button and
  the "Minimize to Tray" button go through `HideToTray` (the title-bar Minimize only minimizes to the taskbar); filter and sort live as long as the window. Access keys require Alt
  (`OnTextInput` swallows bare letters). Tab leaves the read-only grid in one step and enters it explicitly (`EnterGrid`;
  `TabNavigation=Once` forgets recreated cells). View refreshes keep cell focus (nearest row if it left the view, the
  filter if none is left). Without keyboard focus the restore waits until it returns: setting even logical focus then
  makes WPF grab the Win32 focus. Fitting an existing window tolerates the 16 DIP overhang of snapped windows.
- **Startup entry:** the HKCU Run value is shared with other copies; `IsEnabled()` is true only when it points at this EXE,
  and `SetEnabled(false)` deletes it only then.
- **Sampling:** interval stays 1 s. Session lock/disconnect pauses the timer; unlock resumes with a reset.
  **Suspend must only reset, never stop the timer** — `SystemEvents` does not report `PBT_APMRESUMEAUTOMATIC`,
  so a stopped timer might never restart. After any reset/override change the in-flight read is discarded
  (no speed spike, one "Measuring" tick is expected).
- **Hot-adapter fast path:** the reader tells `IHotAdapterProvider` which adapters are included; the provider polls only those
  with `GetIfEntry2` (by Luid, Guid re-checked) and does a full `GetIfTable2` read every 5 s, on `NetworkChange`/`Invalidate`,
  when the hot set changes, or on any anomaly (error, status not Up, counter going backwards, Guid mismatch, > 8 hot adapters).
  Non-included adapters and a newly-Up adapter may therefore lag up to 5 s (the Refresh button requests a full read
  without resetting baselines). When an adapter is *added* to the hot set on a partial
  read, the reader re-reads (now full) in the same tick so no stale counter becomes a baseline. Keep it that way.
- **Memory trim:** while the window is off screen (minimized start, hidden, or minimized to the taskbar)
  `MemoryTrimScheduler` (debounced 5 s, UI thread) runs a compacting GC and trims the working set (~100 MB → ~8 MB shown in Task Manager; private
  bytes are unchanged). Show/restore cancels it, Exit cancels it. Never trim from the 1 s tick.
  WPF keeps `IsVisible` true while minimized: gate per-tick UI work on `MainWindow.IsOnScreen`, not `IsVisible`.
- **Threading:** UI objects are touched only on the dispatcher. `ConfigureAdapters`/`Reset` run on the UI thread
  and must never wait on OS I/O. `SystemEvents` fire on their own thread — marshal via the dispatcher.
- **Lifecycle:** `ShutdownMode=OnExplicitShutdown`; the X button hides to tray, Exit shuts down.
  `MainWindow` may be `null` until first Open (start-minimized path) — always go through `GetOrCreateWindow()`.
- Frozen public surfaces unless the task says otherwise: `INetworkStatisticsProvider`, `ITrayIconService`,
  `MainWindow` ctor + `ShowFromTray()`, `DownloadMonitorService` events.

## Safety rules for agents

- Tests must use a temp-path `SettingsService` and a fake `IStartupStore` (see `DesktopIntegrationTests`).
- Put benchmark harnesses and scratch projects outside the repo, and delete them in the same turn. Measure CPU time and
  allocations (`GC.GetAllocatedBytesForCurrentThread`) against a baseline build; wall time is noisy under parallel builds.
- Tests and checks never touch real machine state (registry, `%AppData%`/`%LocalAppData%`, real settings or logs, the
  user's session, live services). No real mouse/keyboard, foreground window or screen capture outside the private desktop
  of the UI smoke test; no fixed-sleep asserts (use the dispatcher `Settle` helper). Test temp data is made through a
  self-cleaning helper (`using`/`Dispose`).
- Never commit or print secrets, tokens or personal data (including real logs and `settings.json` from a machine). Ask
  first before deleting or overwriting user data, changing repository settings, publishing or deploying.
- Do not report done on an unverified claim: rebuild and rerun the commands on the final head, say what was **not**
  run or seen, and treat a test that fails once and passes on rerun as a bug until reproduced.
- Windows shell: PowerShell 5.1 has no `&&`. Never read-modify-write non-ASCII (Vietnamese) or CRLF files with
  `Get-Content`/`Set-Content`; use the Edit/Write tools. Git Bash rewrites `/switches` and mangles backslashes: use raw
  strings for Windows paths. Bound long commands with timeouts, run at most two heavy builds at once, stop only
  processes you started, and after the same failure twice change the approach.

## Git workflow

- **Never commit directly to `master` or `main`**, and never push to them, even when asked to "commit this".
  First create a branch from the up-to-date default branch, then commit there:
  `feat/<topic>`, `fix/<topic>`, `perf/<topic>`, `docs/<topic>`, `test/<topic>` (short kebab-case).
- Changes reach `master` only through a pull request to `origin` (GitHub `ConanKLOP2/NetworkDownloadTray`).
  Never merge, rebase onto, or fast-forward `master` locally, and never push to it.
- Commit only when the user asks; push the branch / open the PR only when the user asks.
- **Standing instruction from the user (2026-11-29):** for every PR you open, turn on **Auto-fix**
  (CI failures, conflicts, review comments) and **auto-merge** (GitHub merges it once required checks pass).
  Use the app's PR tools (`bind_pr`, `set_monitor`, `set_auto_merge`), not polling or a local merge.
  If the user says otherwise for a given PR, follow that instead.
- If you find yourself on `master` with uncommitted changes, create the branch before committing
  (`git switch -c <branch>` keeps the working-tree changes).
- Never force-push, rewrite published history, `git reset --hard` shared work, use a bare `git stash`, skip hooks
  or change git identity / repository settings unless the user explicitly asks. Bring a branch up to date by merging
  `origin/master` into it, never by rebasing it.
- One branch and one PR per task, no stacked PRs. Parallel agents each use their own git worktree.
- Commit messages: English, short imperative subject (`type(scope): subject`), multi-line ones through
  `git commit -F <file>`, ending with the attribution line the session gives. Stage only the task's files (no `git add -A`).
- PR body: Vietnamese, with **Đã kiểm chứng** (commands run, results) and **Chưa kiểm chứng** (what was not run or
  seen), then the attribution line. Update README and docs in the same PR that changes behaviour.
- Decisions the user must take: state the situation, 2–4 options with pros and cons, one recommendation and what
  happens next. Log non-obvious decisions (what, why, how to reverse) in `docs/DECISIONS.md`: newest last, ids
  `D<number>`, one heading format; on an id collision between branches renumber to the next free id. Steps
  go to `IMPLEMENTATION_HISTORY.md`.
- After the PR shows MERGED (squash: `git diff <head> origin/master` is empty), delete its local branch and remove its
  worktree and build/scratch directories. GitHub deletes the remote branch on merge (`delete_branch_on_merge` is on).

### Merging and CI

- Required check on `master`: **`build-test`** (branch need not be up to date). The repo allows merge, squash and
  rebase; history is squash (one commit per PR, `(#N)` in the subject).
- Merging does not depend on any app tool. Whoever merges (the lead session, or GitHub via auto-merge) needs
  `build-test` green on the **exact head sha**: `gh pr merge <N> --squash --match-head-commit <sha>` (or
  `gh pr merge <N> --squash --auto`). Subagents prepare PRs and never merge. Never merge red or pending, never
  disable or skip a check, and fix a red CI at its cause — never weaken a test or a warning-as-error. If a permission
  prompt blocks the merge, stop and give the user the exact command.
- `.github/workflows/ci.yml` (keep this list in step with it): triggers are `pull_request` and push to `master`.
  A `changes` job (ubuntu) sets `code=false` only when every changed file is `*.md`, `LICENSE` or
  `.github/dependabot.yml`; `build-test` (windows-latest, 15 min) is then skipped by `if`, which still satisfies the
  required check. Never add a workflow-level `paths` filter (the required check would wait forever). A newer push to a
  PR cancels its running build; `master` runs are never cancelled. Actions are pinned by commit SHA (Dependabot
  updates them). All runners are GitHub-hosted.
- Local commands equal CI: `dotnet build NetworkDownloadTray.sln -c Release -warnaserror
  "-p:WarningsNotAsErrors=NU1901%3BNU1902%3BNU1903%3BNU1904"` then `dotnet test NetworkDownloadTray.sln -c Release
  --no-build`. Warnings are errors; NuGet audit advisories (NU1901–NU1904) are the only exemption. A new warning
  suppression needs a one-line reason.

## Tests — gotchas

- xUnit parallelization is disabled assembly-wide (`TestConfiguration.cs`).
- WPF allows **one `Application` per process**: add new window/UI assertions to the existing
  `WindowResumeHideReopenAndExitSmoke` flow instead of a second test that creates an `Application`.
- Dispatcher-based tests run on a dedicated STA thread (see the `RunOnDispatcher` helper in `TestDispatcher.cs`).
- The main csproj excludes `tests\**`; test files belong only to `tests/NetworkDownloadTray.Tests`.
- `ProviderTests` cross-check against real adapters and must pass on machines with zero adapters.

## UI review rules

Apply to any change of `MainWindow`, `Themes\*.xaml` or the tray icon.

1. **Every display mode has a test scene** (theme, diagnostics shown/hidden, compact height, badge states,
   empty / no included adapter, tray unavailable). A new mode adds its scene.
2. **Several widths**, including intermediate and narrow ones (`AssertEveryScene` in
   `DesktopIntegrationTests.Layout.cs`: 640x420 to 1000x745, within the 1024x768 CI screen).
3. **Check geometry, not presence:** controls are unclipped, do not overlap, can be scrolled to and are not under
   a scroll bar; scroll thumbs stay grabbable (`AssertLayout`, `AssertGridReachable`, `AssertScrollThumbs`).
4. **Worst-case data:** many adapters, long names and paths, huge numbers, non-ASCII text (Vietnamese, CJK).
5. **Render and look:** run the tests with `NDT_TEST_ARTIFACTS=<dir outside the repo>` and open the affected PNGs
   before reporting done.
6. **Reports state what was not checked:** scenes, sizes, modes.

Not covered by the tests today: windows wider than 1000 or taller than 745; DPI other than the machine's (no
125-200% runs); real Windows High Contrast (only the theme dictionary is swapped); open menus, drop-downs and
tooltips; geometry of the offline, measuring, no-adapter and empty-grid states (behaviour only); right-to-left
text (the UI itself is English only); tray icon on a real taskbar; real keyboard, mouse and Narrator. PNGs are not
compared automatically and CI does not produce them. Manual checks stay in `RELEASE_CHECKLIST.md`.

## Performance budget (Release, ~36 adapters)

| Path | Budget | Measured (date in each row) |
|---|---|---|
| Per-second tick (`ReadWithDiagnostics`) | ≤ 1 ms CPU, ≤ 2 KB alloc | ~0.08–0.15 ms, 0.86 KB (2026-11-29, hot-adapter fast path; a full `GetIfTable2` read every 5 s costs ~0.65 ms) |
| Adapter re-enumeration (`GetAllNetworkInterfaces`) | only on GUID-set change / NetworkChange / 10 min | 13–20 ms, ~53 KB when it fires (2026-09-23) |
| `AdapterCounterTracker.Sample` | 0 B alloc | 0 B (2026-09-23) |
| Icon rebuild 32 px (on text change) | ≤ 0.8 ms | 0.15–0.19 ms (2026-11-29) |

Rejected on purpose (don't re-propose without new data): closing/recreating `MainWindow` after hide (measured: private bytes stay ~47 MB after a real Close + GC, WPF types remain loaded), caching `TrayIconSize.Read()` (2 µs),
`InvariantGlobalization`, H.NotifyIcon EfficiencyMode, changing the 1 s interval. Details: `OPTIMIZATION_PLAN.md`.

## Code style

Terse C#: file-scoped namespaces, `sealed` classes, records for immutable data, few comments (only for
non-obvious *why*), nullable enabled, 0 warnings. Match surrounding code; files use CRLF line endings.

## Docs to update

- `IMPLEMENTATION_HISTORY.md`: after a substantive step, append a dated entry using its template (Vietnamese).
- `OPTIMIZATION_PLAN.md` / `PLAN.md`: plans and open release gates. `RELEASE_CHECKLIST.md`: manual desktop checks.

## Multi-agent work

Split tasks by **file ownership** (each agent edits only the files it owns), freeze shared interfaces up
front, give each agent its own git worktree, then apply the branches' diffs in dependency order, run the full
build + tests, and have an independent reviewer check the combined diff. `OPTIMIZATION_PLAN.md` §4 is the template.

## Clean up every process a test or script starts

- Whatever a test or script starts (headless browser, dev server, helper) is stopped on every path: pass, fail, timeout, Ctrl+C, and a hard kill of the runner (a detached watcher or a job object).
- Do not trust the spawned PID. Edge and Chrome relaunch themselves and the first process exits at once, so a tree kill of that PID finds nothing. Give each launch a unique `--user-data-dir`, stop every process whose command line holds that name, then delete the profile.
- After a test run, check that nothing it started is left (search command lines for the run's temp prefix) and report leftovers. Stop only processes you started.
