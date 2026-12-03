using System;

namespace GDF.TimerService.Tests.EditMode.Fakes
{
    /// <summary>Clock the test moves by hand.</summary>
    internal sealed class FakeTimerClock : ITimerClock
    {
        private readonly Func<DateTime> _now;

        public FakeTimerClock(Func<DateTime> now)
        {
            _now = now;
        }

        public DateTime UtcNow => _now();
    }
}
