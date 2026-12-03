# Changelog

## [5.0.0] - 2026-12-03

Breaking release: the clock is the game's to choose.

### Added

- `ITimerClock` with the device clock `SystemTimerClock`; `WithClock<TClock>()` on the VContainer installer.

### Changed (breaking)

- `TimerService` takes the clock as a constructor argument after the storage.
- Requires `com.gdf.local-data-storage` 6.0.0.

## [4.0.1] - 2026-11-30

Patch release: the 4.0.0 changelog section opens with its summary. No code changes.

### Changed

- The 4.0.0 section of this changelog starts with a one-line summary of that release.
- README install examples point to the patch tags.

## [4.0.0] - 2026-11-30

Breaking release: requires `com.gdf.local-data-storage` 5.0.0 with its `GDF.LocalDataStorage` namespace; the
TimerService API does not change.

### Changed (breaking)

- Requires `com.gdf.local-data-storage` 5.0.0, whose namespace is `GDF.LocalDataStorage`. The package's own API does
  not change.

## [3.0.0] - 2026-11-29

New save format: timers saved by 2.x are not read and start empty after the upgrade.

### Changed

- `TimersData` holds the timers and `SavedAtTicksUtc` in one record; `LastEnterData` is removed.
- Timers advance by the UTC clock instead of counting loop iterations.
- The first call loads the stored timers; `Initialize` starts the tick loop.
- Depends on `com.gdf.local-data-storage >= 4.0.0`.

### Fixed

- A call or `Dispose` before `Initialize` no longer overwrites the stored timers.
- Time spent in the background or lost between frames is counted.
- A restart no longer counts time twice or credits a new timer with time from before it existed.
- A completion is saved before it is published, so a reward is not handed out twice after a crash.
- A throwing subscriber or a failed save no longer stops every timer.
- A timer reset from another timer's message keeps its fresh state.
- A zero-second timer publishes `TimerCompletedMessage`.
- Null names, damaged entries, out-of-range saved times and very long offline periods no longer throw or overflow.
- The README time format keeps days instead of wrapping at 24 hours.
- The services start under Medium and High managed code stripping: their constructors are marked `[Preserve]`,
  so VContainer can still create them after the Unity linker runs.

## [2.0.0] - 2026-11-06

Breaking release. Timer lifecycle facts are published as MessagePipe messages instead of C# events.

### Changed

- `TimerService` is `public sealed`; its constructor takes the four message publishers after the storage.
- Depends on `com.gdf.local-data-storage >= 3.0.0` and `com.cysharp.messagepipe >= 1.8.2`.

### Added

- `TimerStartedMessage` (`Name`, `TotalSeconds`), published by `CreateOrReset`.
- `TimerTickedMessage` (`Name`, `RemainingSeconds`), published once per second per running timer and once per timer
  for the offline delta.
- `TimerCompletedMessage` (`Name`, `CompletedOffline`), published once when a timer finishes.
- `TimerRemovedMessage` (`Name`), published when `Remove` drops an existing timer.

### Removed

- `ITimerService.TimersChanged`, `TimerChanged` and `TimerCompleted` events.
- Zenject installer (`TimerServiceZenjectInstaller`) and Reflex installer (`TimerServiceReflexInstaller`). The README
  section "Using with Zenject / Reflex" shows the replacement bindings.

### Migration

1. Register MessagePipe once in the root scope: `builder.RegisterMessagePipe();`.
2. Replace `TimerCompleted += name => ...` with a subscription to `TimerCompletedMessage`.
3. Replace `TimerChanged` with `TimerTickedMessage` (progress) or `TimerStartedMessage` (restart); replace
   `TimersChanged` with the specific message the consumer needs.

## [1.0.1] - 2026-11-02

### Changed

- **Breaking:** root namespace renamed from `TimerService` to `GDF.TimerService`. Consumers must
  update `using TimerService;` → `using GDF.TimerService;` (and installer sub-namespaces similarly).
  Alignment with the GDF.* namespace discipline across the library family.

### Fixed

- VContainer installer compilation: added missing `using VContainer.Unity;` so `IInstaller`
  (which lives in `VContainer.Unity`, not `VContainer`) resolves. Without this fix the
  installer assembly failed with `CS0246`.

## [1.0.0] - 2026-11-02

Initial public release.

- `ITimerService` facade: `Initialize`, `CreateOrReset`, `Remove`, `TryGet`, `IsCompleted`, `SaveNow`.
- Events: `TimersChanged`, `TimerChanged(string)`, `TimerCompleted(string)`.
- Offline progression: on `Initialize` the service applies the `DateTime.UtcNow - LastExit` delta to every active timer and clamps at `TotalSeconds`.
- Per-second tick loop via UniTask (ignores time scale), autosave on a configurable cadence.
- Persisted through `com.gdf.local-data-storage`: `TimersData` (list of entries) + `LastEnterData` (UTC ticks of previous exit).
- DI installers for VContainer, Zenject and Reflex.
- EditMode tests cover create/reset/remove, offline-delta clamp, and save round-trip.
