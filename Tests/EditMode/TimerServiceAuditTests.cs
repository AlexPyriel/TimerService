using System;
using System.Collections.Generic;
using GDF.TimerService.Data;
using GDF.TimerService.Messages;
using GDF.TimerService.Tests.EditMode.Fakes;
using MessagePipe;
using NUnit.Framework;
using UnityEngine.TestTools;

namespace GDF.TimerService.Tests.EditMode
{
    /// <summary>
    /// Regression tests for the timer audit (TS-01..09). Time comes from a test clock and the tick loop body is
    /// driven through <c>Tick</c>, so every case is deterministic.
    /// </summary>
    public sealed class TimerServiceAuditTests
    {
        private static readonly DateTime Start = new(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc);

        private IServiceProvider _pipe;
        private List<TimerTickedMessage> _ticked;
        private List<TimerCompletedMessage> _completed;
        private List<IDisposable> _subscriptions;
        private List<Internal.TimerService> _services;
        private InMemoryStorage _storage;
        private DateTime _now;

        [SetUp]
        public void SetUp()
        {
            BuiltinContainerBuilder builder = new();
            builder.AddMessagePipe();
            builder.AddMessageBroker<TimerStartedMessage>();
            builder.AddMessageBroker<TimerTickedMessage>();
            builder.AddMessageBroker<TimerCompletedMessage>();
            builder.AddMessageBroker<TimerRemovedMessage>();
            _pipe = builder.BuildServiceProvider();

            _ticked = new List<TimerTickedMessage>();
            _completed = new List<TimerCompletedMessage>();
            _subscriptions = new List<IDisposable>
            {
                _pipe.GetRequiredService<ISubscriber<TimerTickedMessage>>().Subscribe(_ticked.Add),
                _pipe.GetRequiredService<ISubscriber<TimerCompletedMessage>>().Subscribe(_completed.Add),
            };
            _services = new List<Internal.TimerService>();
            _storage = new InMemoryStorage();
            _now = Start;
        }

        [TearDown]
        public void TearDown()
        {
            _storage.FailSaves = false;
            foreach (Internal.TimerService service in _services)
                service.Dispose();

            foreach (IDisposable subscription in _subscriptions)
                subscription.Dispose();
        }

        // TS-01
        [Test]
        public void CreateBeforeInitialize_KeepsStoredTimers()
        {
            Seed(Start, Entry("stored", 100, 10));
            Internal.TimerService service = Create();

            service.CreateOrReset("fresh", 50);

            Assert.That(StoredNames(), Is.EquivalentTo(new[] { "stored", "fresh" }));
        }

        // TS-01
        [Test]
        public void DisposeBeforeInitialize_KeepsStoredTimers()
        {
            Seed(Start, Entry("stored", 100, 10));
            Internal.TimerService service = Create();

            service.Dispose();

            Assert.That(StoredNames(), Is.EquivalentTo(new[] { "stored" }));
        }

        // TS-01
        [Test]
        public void QueryBeforeInitialize_SeesStoredTimers()
        {
            Seed(Start, Entry("stored", 100, 10));
            Internal.TimerService service = Create();

            Assert.That(service.TryGet("stored", out TimerEntry entry), Is.True);
            Assert.That(entry.ElapsedSeconds, Is.EqualTo(10));
        }

        // TS-02
        [Test]
        public void ClockJump_AdvancesTimersByRealTime()
        {
            Internal.TimerService service = Create();
            service.Initialize();
            service.CreateOrReset("long", 36000);

            _now += TimeSpan.FromHours(8);
            service.Tick();

            service.TryGet("long", out TimerEntry entry);
            Assert.That(entry.ElapsedSeconds, Is.EqualTo(8 * 3600));
        }

        // TS-03
        [Test]
        public void TimerCreatedAfterIdleTime_GetsNoOfflineTimeAfterRestart()
        {
            Internal.TimerService first = Create();
            first.Initialize();
            _now += TimeSpan.FromSeconds(100);
            first.CreateOrReset("x", 1000);

            Internal.TimerService second = Create();
            second.Initialize();

            second.TryGet("x", out TimerEntry entry);
            Assert.That(entry.ElapsedSeconds, Is.EqualTo(0));
        }

        // TS-03
        [Test]
        public void TimeIsNotCountedTwiceAfterRestart()
        {
            Seed(Start, Entry("a", 1000, 0));
            Internal.TimerService first = Create();
            first.Initialize();
            for (int i = 0; i < 10; i++)
            {
                _now += TimeSpan.FromSeconds(1);
                first.Tick();
            }

            first.CreateOrReset("b", 5);

            Internal.TimerService second = Create();
            second.Initialize();

            second.TryGet("a", out TimerEntry entry);
            Assert.That(entry.ElapsedSeconds, Is.EqualTo(10));
        }

        // TS-04
        [Test]
        public void Completed_IsPublishedAfterTheCompletionIsSaved()
        {
            Seed(Start, Entry("a", 5, 4));
            Internal.TimerService service = Create();
            service.Initialize();
            bool savedWhenPublished = false;
            Subscribe<TimerCompletedMessage>(_ => savedWhenPublished = StoredEntry("a").IsCompleted);

            _now += TimeSpan.FromSeconds(1);
            service.Tick();

            Assert.That(_completed, Has.Count.EqualTo(1));
            Assert.That(savedWhenPublished, Is.True);
        }

        // TS-05
        [Test]
        public void ThrowingSubscriber_DoesNotStopOtherTimers()
        {
            LogAssert.ignoreFailingMessages = true;
            Internal.TimerService service = Create();
            service.Initialize();
            service.CreateOrReset("a", 100);
            service.CreateOrReset("b", 100);
            Subscribe<TimerTickedMessage>(message =>
            {
                if (message.Name == "a")
                    throw new InvalidOperationException("Subscriber bug (test).");
            });

            _now += TimeSpan.FromSeconds(1);
            Assert.DoesNotThrow(service.Tick);
            _now += TimeSpan.FromSeconds(1);
            Assert.DoesNotThrow(service.Tick);

            service.TryGet("b", out TimerEntry entry);
            Assert.That(entry.ElapsedSeconds, Is.EqualTo(2));
        }

        // TS-05
        [Test]
        public void FailingAutosave_DoesNotStopTimers()
        {
            LogAssert.ignoreFailingMessages = true;
            Internal.TimerService service = Create(new TimerServiceConfig(1));
            service.Initialize();
            service.CreateOrReset("a", 100);
            _storage.FailSaves = true;

            _now += TimeSpan.FromSeconds(1);
            Assert.DoesNotThrow(service.Tick);
            _now += TimeSpan.FromSeconds(1);
            Assert.DoesNotThrow(service.Tick);

            service.TryGet("a", out TimerEntry entry);
            Assert.That(entry.ElapsedSeconds, Is.EqualTo(2));
        }

        // TS-07
        [Test]
        public void TimerResetFromAnotherTimersCompletion_KeepsItsFreshState()
        {
            Internal.TimerService service = Create();
            service.Initialize();
            service.CreateOrReset("a", 1);
            service.CreateOrReset("b", 100);
            Subscribe<TimerCompletedMessage>(message =>
            {
                if (message.Name == "a")
                    service.CreateOrReset("b", 100);
            });

            _now += TimeSpan.FromSeconds(1);
            service.Tick();

            service.TryGet("b", out TimerEntry entry);
            Assert.That(entry.ElapsedSeconds, Is.EqualTo(0));
        }

        // TS-08
        [Test]
        public void ZeroSecondTimer_PublishesCompleted()
        {
            Internal.TimerService service = Create();
            service.Initialize();

            service.CreateOrReset("instant", 0);

            Assert.That(_completed, Has.Count.EqualTo(1));
            Assert.That(_completed[0].Name, Is.EqualTo("instant"));
            Assert.That(_completed[0].CompletedOffline, Is.False);
        }

        // TS-09
        [Test]
        public void NullName_QueriesReturnFalse()
        {
            Internal.TimerService service = Create();
            service.Initialize();

            Assert.That(service.TryGet(null, out _), Is.False);
            Assert.That(service.IsCompleted(null), Is.False);
            Assert.That(service.Remove(null), Is.False);
        }

        // TS-09
        [Test]
        public void DamagedEntries_AreSkippedOrClamped()
        {
            Seed(Start,
                Entry(null, 10, 0),
                Entry("negative", -5, 0),
                Entry("over", 10, 50),
                Entry("below", 10, -3),
                Entry("ok", 10, 2));
            Internal.TimerService service = Create();

            Assert.DoesNotThrow(service.Initialize);

            Assert.That(service.TryGet("ok", out TimerEntry ok) && ok.ElapsedSeconds == 2, Is.True);
            Assert.That(service.TryGet("over", out TimerEntry over) && over.ElapsedSeconds == 10, Is.True);
            Assert.That(service.TryGet("below", out TimerEntry below) && below.ElapsedSeconds == 0, Is.True);
            Assert.That(service.TryGet("negative", out TimerEntry negative) && negative.TotalSeconds == 0, Is.True);
        }

        // TS-09
        [Test]
        public void OutOfRangeSavedTime_DoesNotThrowAndAddsNoTime()
        {
            SeedRawTime(long.MaxValue, Entry("a", 100, 10));
            Internal.TimerService service = Create();

            Assert.DoesNotThrow(service.Initialize);

            service.TryGet("a", out TimerEntry entry);
            Assert.That(entry.ElapsedSeconds, Is.EqualTo(10));
        }

        // TS-09
        [Test]
        public void HugeOfflineTime_CompletesTimerWithoutOverflow()
        {
            SeedRawTime(1, Entry("a", int.MaxValue, int.MaxValue - 10));
            Internal.TimerService service = Create();

            service.Initialize();

            service.TryGet("a", out TimerEntry entry);
            Assert.That(entry.IsCompleted, Is.True);
            Assert.That(entry.ElapsedSeconds, Is.EqualTo(int.MaxValue));
        }

        private Internal.TimerService Create(TimerServiceConfig config = null)
        {
            Internal.TimerService service = new(
                _storage,
                _pipe.GetRequiredService<IPublisher<TimerStartedMessage>>(),
                _pipe.GetRequiredService<IPublisher<TimerTickedMessage>>(),
                _pipe.GetRequiredService<IPublisher<TimerCompletedMessage>>(),
                _pipe.GetRequiredService<IPublisher<TimerRemovedMessage>>(),
                config ?? TimerServiceConfig.Default())
            {
                UtcNow = () => _now,
            };
            _services.Add(service);
            return service;
        }

        private void Subscribe<TMessage>(Action<TMessage> handler) =>
            _subscriptions.Add(_pipe.GetRequiredService<ISubscriber<TMessage>>().Subscribe(handler));

        private static TimerEntry Entry(string name, int total, int elapsed) =>
            new() { Name = name, TotalSeconds = total, ElapsedSeconds = elapsed };

        private void Seed(DateTime savedAtUtc, params TimerEntry[] timers) => SeedRawTime(savedAtUtc.Ticks, timers);

        private void SeedRawTime(long savedAtTicksUtc, params TimerEntry[] timers)
        {
            _storage.Save(new TimersData { Timers = new List<TimerEntry>(timers), SavedAtTicksUtc = savedAtTicksUtc });
        }

        private List<string> StoredNames()
        {
            List<string> names = new();
            if (_storage.TryLoad(out TimersData data))
                foreach (TimerEntry entry in data.Timers)
                    names.Add(entry.Name);

            return names;
        }

        private TimerEntry StoredEntry(string name)
        {
            if (_storage.TryLoad(out TimersData data))
                foreach (TimerEntry entry in data.Timers)
                    if (entry.Name == name)
                        return entry;

            return default;
        }
    }
}
