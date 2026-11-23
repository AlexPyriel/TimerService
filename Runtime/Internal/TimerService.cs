using System;
using System.Collections.Generic;
using System.Threading;
using Cysharp.Threading.Tasks;
using LocalDataStorage;
using GDF.TimerService.Data;
using GDF.TimerService.Messages;
using MessagePipe;
using UnityEngine;

namespace GDF.TimerService.Internal
{
    /// <summary>
    /// Default <see cref="ITimerService"/> implementation. Timers advance by the difference of the UTC clock, so time
    /// spent in the background or between frames is never lost. The timers and the moment they were counted up to
    /// are saved as one record; completions are saved before they are published.
    /// </summary>
    public sealed class TimerService : ITimerService, IDisposable
    {
        private const string LOG_PREFIX = "[TimerService]";

        private readonly ILocalDataStorage _storage;
        private readonly TimerServiceConfig _config;
        private readonly IPublisher<TimerStartedMessage> _startedPublisher;
        private readonly IPublisher<TimerTickedMessage> _tickedPublisher;
        private readonly IPublisher<TimerCompletedMessage> _completedPublisher;
        private readonly IPublisher<TimerRemovedMessage> _removedPublisher;
        private readonly Func<DateTime> _utcNow;
        private readonly Dictionary<string, TimerEntry> _timers = new();

        private CancellationTokenSource _loopCts;
        private long _countedUpToTicks;
        private long _secondsSinceSave;
        private bool _loaded;
        private bool _disposed;

        /// <summary>Creates the timer service.</summary>
        /// <param name="storage">Storage that persists <see cref="TimersData"/>.</param>
        /// <param name="startedPublisher">Channel for <see cref="TimerStartedMessage"/>.</param>
        /// <param name="tickedPublisher">Channel for <see cref="TimerTickedMessage"/>.</param>
        /// <param name="completedPublisher">Channel for <see cref="TimerCompletedMessage"/>.</param>
        /// <param name="removedPublisher">Channel for <see cref="TimerRemovedMessage"/>.</param>
        /// <param name="config">Autosave cadence; <see langword="null"/> uses <see cref="TimerServiceConfig.Default"/>.</param>
        public TimerService(
            ILocalDataStorage storage,
            IPublisher<TimerStartedMessage> startedPublisher,
            IPublisher<TimerTickedMessage> tickedPublisher,
            IPublisher<TimerCompletedMessage> completedPublisher,
            IPublisher<TimerRemovedMessage> removedPublisher,
            TimerServiceConfig config = null)
            : this(storage, startedPublisher, tickedPublisher, completedPublisher, removedPublisher, config, () => DateTime.UtcNow)
        {
        }

        internal TimerService(
            ILocalDataStorage storage,
            IPublisher<TimerStartedMessage> startedPublisher,
            IPublisher<TimerTickedMessage> tickedPublisher,
            IPublisher<TimerCompletedMessage> completedPublisher,
            IPublisher<TimerRemovedMessage> removedPublisher,
            TimerServiceConfig config,
            Func<DateTime> utcNow)
        {
            _storage = storage ?? throw new ArgumentNullException(nameof(storage));
            _startedPublisher = startedPublisher ?? throw new ArgumentNullException(nameof(startedPublisher));
            _tickedPublisher = tickedPublisher ?? throw new ArgumentNullException(nameof(tickedPublisher));
            _completedPublisher = completedPublisher ?? throw new ArgumentNullException(nameof(completedPublisher));
            _removedPublisher = removedPublisher ?? throw new ArgumentNullException(nameof(removedPublisher));
            _utcNow = utcNow ?? throw new ArgumentNullException(nameof(utcNow));
            _config = config ?? TimerServiceConfig.Default();
        }

        /// <inheritdoc />
        public void Initialize()
        {
            EnsureLoaded();
            if (_disposed || _loopCts != null)
                return;

            _loopCts = new CancellationTokenSource();
            TickLoopAsync(_loopCts.Token).Forget();
        }

        /// <inheritdoc />
        public void CreateOrReset(string name, int totalSeconds)
        {
            if (string.IsNullOrEmpty(name))
            {
                Debug.LogWarning($"{LOG_PREFIX} CreateOrReset called with an empty name; dropped.");
                return;
            }

            EnsureLoaded();
            CatchUp();

            TimerEntry entry = new TimerEntry
            {
                Name = name,
                TotalSeconds = Math.Max(0, totalSeconds),
                ElapsedSeconds = 0,
            };

            _timers[name] = entry;
            Persist();
            Publish(_startedPublisher, new TimerStartedMessage(name, entry.TotalSeconds));
            if (entry.IsCompleted)
                Publish(_completedPublisher, new TimerCompletedMessage(name, false));
        }

        /// <inheritdoc />
        public bool Remove(string name)
        {
            if (string.IsNullOrEmpty(name))
                return false;

            EnsureLoaded();
            CatchUp();
            if (!_timers.Remove(name))
                return false;

            Persist();
            Publish(_removedPublisher, new TimerRemovedMessage(name));
            return true;
        }

        /// <inheritdoc />
        public bool TryGet(string name, out TimerEntry entry)
        {
            entry = default;
            if (string.IsNullOrEmpty(name))
                return false;

            EnsureLoaded();
            return _timers.TryGetValue(name, out entry);
        }

        /// <inheritdoc />
        public bool IsCompleted(string name)
        {
            return TryGet(name, out TimerEntry entry) && entry.IsCompleted;
        }

        /// <inheritdoc />
        public void SaveNow()
        {
            EnsureLoaded();
            CatchUp();
            Persist();
        }

        /// <summary>
        /// Stops the tick loop and saves the timers as counted so far; the time after that is applied as offline
        /// progress on the next start. Nothing is written when the stored timers were never loaded.
        /// </summary>
        public void Dispose()
        {
            if (_disposed)
                return;

            _disposed = true;
            CancellationTokenSource cts = _loopCts;
            if (cts != null)
            {
                _loopCts = null;
                cts.Cancel();
                cts.Dispose();
            }

            if (_loaded)
                Persist();
        }

        /// <summary>One pass of the tick loop: advances the timers to the current clock.</summary>
        internal void Tick()
        {
            EnsureLoaded();
            CatchUp();
        }

        private async UniTaskVoid TickLoopAsync(CancellationToken token)
        {
            while (!token.IsCancellationRequested)
            {
                bool cancelled = await UniTask.Delay(TimeSpan.FromSeconds(1), DelayType.Realtime, PlayerLoopTiming.Update, token)
                    .SuppressCancellationThrow();
                if (cancelled)
                    return;

                try
                {
                    Tick();
                }
                catch (Exception exception)
                {
                    // The loop must outlive any failure, or every timer stops for the rest of the session.
                    Debug.LogException(exception);
                }
            }
        }

        private void EnsureLoaded()
        {
            if (_loaded)
                return;

            _loaded = true;
            long now = _utcNow().Ticks;
            _countedUpToTicks = now;
            if (!_storage.TryLoad(out TimersData data))
                return;

            if (data.Timers != null)
            {
                foreach (TimerEntry stored in data.Timers)
                {
                    if (string.IsNullOrEmpty(stored.Name))
                        continue;

                    int total = Math.Max(0, stored.TotalSeconds);
                    _timers[stored.Name] = new TimerEntry
                    {
                        Name = stored.Name,
                        TotalSeconds = total,
                        ElapsedSeconds = Math.Clamp(stored.ElapsedSeconds, 0, total),
                    };
                }
            }

            // A moment in the future (the clock moved back, or a damaged value) adds no offline time.
            if (data.SavedAtTicksUtc >= DateTime.MinValue.Ticks && data.SavedAtTicksUtc <= now)
                _countedUpToTicks = data.SavedAtTicksUtc;

            CatchUp(offline: true);
        }

        private void CatchUp(bool offline = false)
        {
            long now = _utcNow().Ticks;
            if (now < _countedUpToTicks)
            {
                _countedUpToTicks = now;
                return;
            }

            long seconds = (now - _countedUpToTicks) / TimeSpan.TicksPerSecond;
            if (seconds <= 0)
                return;

            _countedUpToTicks += seconds * TimeSpan.TicksPerSecond;
            Advance(seconds, offline);
        }

        private void Advance(long seconds, bool offline)
        {
            _secondsSinceSave += seconds;
            if (_timers.Count == 0)
                return;

            // Update every timer first, save, then publish: a handler that resets a timer works on fresh state,
            // and a completion is on disk before anyone hands out its reward.
            List<TimerTickedMessage> ticks = new();
            List<TimerCompletedMessage> completions = new();
            foreach (string name in new List<string>(_timers.Keys))
            {
                TimerEntry entry = _timers[name];
                if (entry.IsCompleted)
                    continue;

                entry.ElapsedSeconds = (int)Math.Min(entry.TotalSeconds, entry.ElapsedSeconds + seconds);
                _timers[name] = entry;
                ticks.Add(new TimerTickedMessage(name, entry.RemainingSeconds));
                if (entry.IsCompleted)
                    completions.Add(new TimerCompletedMessage(name, offline));
            }

            if (completions.Count > 0 || offline || _secondsSinceSave >= _config.AutosaveSeconds)
                Persist();

            foreach (TimerTickedMessage tick in ticks)
                Publish(_tickedPublisher, tick);

            foreach (TimerCompletedMessage completion in completions)
                Publish(_completedPublisher, completion);
        }

        private void Persist()
        {
            TimersData data = new TimersData
            {
                Timers = new List<TimerEntry>(_timers.Values),
                SavedAtTicksUtc = _countedUpToTicks,
            };

            try
            {
                _storage.Save(data);
                _secondsSinceSave = 0;
            }
            catch (Exception exception)
            {
                // The timers keep running in memory; the next save retries.
                Debug.LogError($"{LOG_PREFIX} Could not save timers: {exception.Message}");
            }
        }

        private static void Publish<TMessage>(IPublisher<TMessage> publisher, TMessage message)
        {
            try
            {
                publisher.Publish(message);
            }
            catch (Exception exception)
            {
                Debug.LogException(exception);
            }
        }
    }
}
