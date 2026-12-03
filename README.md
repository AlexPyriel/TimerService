# GDF Timer Service

Named countdown timers with offline progression and auto-save for Unity. Dailies, cooldowns,
stamina systems and reward timers survive game restarts and advance by the real-time offline
delta on initialization.

Package name: `com.gdf.timer-service`
Assembly name: `GDF.TimerService`

## Features

- `ITimerService` facade: `CreateOrReset(name, seconds)`, `Remove(name)`, `TryGet(name, out TimerEntry)`, `IsCompleted(name)`, `SaveNow()`.
- MessagePipe messages: `TimerStartedMessage`, `TimerTickedMessage`, `TimerCompletedMessage` (with `CompletedOffline`), `TimerRemovedMessage`.
- Timers advance by the UTC clock: time spent in the background, between frames or under `Time.timeScale = 0` counts.
  The clock is the device's by default; a game passes its own `ITimerClock` (one that never goes back, or one tests
  and debug tools can move).
  A clock moved backwards adds no time (moving it forwards does; the package does not guard against it).
- Offline progression: the time since the last save is applied to every active timer when the service loads.
- One saved record holds the timers and the moment they were counted up to, so a restart never counts time twice.
- A completion is saved before `TimerCompletedMessage` is published; every timer is updated before any message goes out.
- A throwing subscriber or a failed save is logged and never stops the timers.
- Autosave cadence configurable (default 60 seconds). The service also saves on `CreateOrReset`, `Remove`, every
  completion and `Dispose`.
- The first call loads the stored timers, so a call made before `Initialize` never overwrites them.
- Persisted through `com.gdf.local-data-storage` — crash-safe through its atomic file writes when the file backend is enabled.
- VContainer installer; public `sealed` `TimerService` for any other DI container.

## Requirements

- Unity `6000.0+`
- `com.gdf.local-data-storage` `6.0.0+`
- `com.cysharp.unitask`
- `com.cysharp.messagepipe` `1.8.2+` (required). The host registers MessagePipe once at its composition root;
  the package installer does not.
- `jp.hadashikick.vcontainer` and `com.cysharp.messagepipe.vcontainer` when using the bundled installer.

## Installation (UPM via Git)

Add the package and its git-hosted dependencies to `Packages/manifest.json`. Package Manager reads only version
numbers from a package's own `dependencies`, so it cannot fetch git-hosted ones by itself; skip lines the project
already has:

```json
"com.gdf.timer-service": "https://github.com/AlexPyriel/TimerService.git#v5.0.0",
"com.gdf.local-data-storage": "https://github.com/AlexPyriel/LocalDataStorage.git#v6.0.0",
"com.cysharp.unitask": "https://github.com/Cysharp/UniTask.git?path=src/UniTask/Assets/Plugins/UniTask#2.5.11",
"com.cysharp.messagepipe": "https://github.com/Cysharp/MessagePipe.git?path=src/MessagePipe.Unity/Assets/Plugins/MessagePipe#1.8.2"
```

For development tracking (not recommended for production), use `#main` instead of a tag.

You can also install it from Unity Package Manager:

- `Window -> Package Manager -> + -> Add package from git URL...`
- `https://github.com/AlexPyriel/TimerService.git#v5.0.0`

## Usage

### 1. Register the service

```csharp
using GDF.TimerService.Installers.VContainer;
using GDF.LocalDataStorage.Installers.VContainer;
using MessagePipe;
using VContainer;

protected override void Configure(IContainerBuilder builder)
{
    builder.RegisterMessagePipe();      // once per application, in the root scope

    new LocalDataStorageVContainerInstaller()
        .WithFileBackend()
        .Install(builder);

    new TimerServiceVContainerInstaller()
        .WithAutosaveSeconds(30)
        .Install(builder);
}
```

To run the timers on the game's clock, implement `ITimerClock` and pass its type; the container creates it, so it can
take the game's services:

```csharp
public sealed class GameClock : ITimerClock
{
    private DateTime _lastSeen;

    // Time never goes back: a device clock moved backwards does not rewind the timers.
    public DateTime UtcNow => _lastSeen = DateTime.UtcNow > _lastSeen ? DateTime.UtcNow : _lastSeen;
}

new TimerServiceVContainerInstaller().WithClock<GameClock>().Install(builder);
```

### 2. Initialize at startup

```csharp
using GDF.TimerService;
using VContainer.Unity;

public sealed class BootstrapEntryPoint : IStartable
{
    [Inject] private readonly ITimerService _timers;

    public void Start() => _timers.Initialize();
}
```

### 3. Drive timers from gameplay

```csharp
using GDF.TimerService;

_timers.CreateOrReset("daily_reward", 24 * 60 * 60);

if (_timers.IsCompleted("daily_reward"))
    GrantDailyReward();
```

### 4. Query current progress for UI

```csharp
using System;
using GDF.TimerService;

if (_timers.TryGet("daily_reward", out TimerEntry entry))
    _label.text = FormatRemaining(entry.RemainingSeconds);

// "hh" is the hour of the day: 25 hours would show as 01:00:00. Total hours keep the days.
static string FormatRemaining(int seconds)
{
    TimeSpan left = TimeSpan.FromSeconds(seconds);
    return $"{(int)left.TotalHours:00}:{left.Minutes:00}:{left.Seconds:00}";
}
```

### 5. React to timer facts

State is read with queries (`TryGet`, `IsCompleted`); facts arrive as messages. Subscribe through
`ISubscriber<T>` and dispose the subscription with its owner:

```csharp
using GDF.TimerService.Messages;
using MessagePipe;

_completed.Subscribe(message =>
{
    if (message.Name == "stamina_regen")
        AwardStamina(showToast: !message.CompletedOffline);
});

_ticked.Subscribe(message =>
{
    if (message.Name == "daily_reward")
        _label.text = FormatRemaining(message.RemainingSeconds);
});
```

| Message | Published |
|---------|-----------|
| `TimerStartedMessage` | on every `CreateOrReset` |
| `TimerTickedMessage` | once per second per running timer, and once per timer for the offline time applied on load |
| `TimerCompletedMessage` | once, after the completion is saved; also right after `CreateOrReset` with `0` seconds; `CompletedOffline` is `true` for the offline time applied on load |
| `TimerRemovedMessage` | when `Remove` drops an existing timer |

Subscribe before calling `Initialize` (or any other method, since the first call loads the timers) to receive
offline completions.

## Upgrading from 4.x

- Requires `com.gdf.local-data-storage` 6.0.0.
- `TimerService` takes an `ITimerClock` after the storage. The VContainer installer registers the device clock by
  itself; Zenject and Reflex bindings add `ITimerClock` as shown below.

## Assembly Definition Notes

`GDF.TimerService` is a dedicated runtime assembly that depends on `GDF.LocalDataStorage`, `UniTask`
and `MessagePipe`. The VContainer installer lives in `GDF.TimerService.Installers.VContainer` and compiles
only when `jp.hadashikick.vcontainer` is installed. `GDF.TimerService.Internal.TimerService` is
`public sealed` so any container can construct it.

## Using with Zenject / Reflex

The package ships only a VContainer installer. Other containers bind the public service type and provide
the four message brokers.

Zenject (`MessagePipe.Zenject`, in the `ProjectContext` installer):

```csharp
using GDF.TimerService;
using GDF.TimerService.Messages;
using MessagePipe;

MessagePipeOptions options = Container.BindMessagePipe();
Container.BindMessageBroker<TimerStartedMessage>(options);
Container.BindMessageBroker<TimerTickedMessage>(options);
Container.BindMessageBroker<TimerCompletedMessage>(options);
Container.BindMessageBroker<TimerRemovedMessage>(options);

Container.BindInstance(TimerServiceConfig.Default());
Container.Bind<ITimerClock>().To<GDF.TimerService.Internal.SystemTimerClock>().AsSingle();   // or the game's clock
Container.BindInterfacesTo<GDF.TimerService.Internal.TimerService>().AsSingle();
```

Reflex (MessagePipe's built-in container provides the brokers):

```csharp
using System;
using GDF.TimerService;
using GDF.TimerService.Messages;
using MessagePipe;

BuiltinContainerBuilder pipe = new BuiltinContainerBuilder();
pipe.AddMessagePipe();
pipe.AddMessageBroker<TimerStartedMessage>();
pipe.AddMessageBroker<TimerTickedMessage>();
pipe.AddMessageBroker<TimerCompletedMessage>();
pipe.AddMessageBroker<TimerRemovedMessage>();
IServiceProvider provider = pipe.BuildServiceProvider();

// Repeat for each message type: the publisher for the service, the subscriber for the project.
builder.AddSingleton(provider.GetRequiredService<IPublisher<TimerCompletedMessage>>(), typeof(IPublisher<TimerCompletedMessage>));
builder.AddSingleton(provider.GetRequiredService<ISubscriber<TimerCompletedMessage>>(), typeof(ISubscriber<TimerCompletedMessage>));

builder.AddSingleton(TimerServiceConfig.Default(), typeof(TimerServiceConfig));
builder.AddSingleton(typeof(GDF.TimerService.Internal.SystemTimerClock), typeof(ITimerClock));   // or the game's clock
builder.AddSingleton(typeof(GDF.TimerService.Internal.TimerService), typeof(ITimerService), typeof(IDisposable));
```

Both snippets assume `ILocalDataStorage` is bound as shown in the `com.gdf.local-data-storage` README.

## License

MIT. See `LICENSE.md`.
