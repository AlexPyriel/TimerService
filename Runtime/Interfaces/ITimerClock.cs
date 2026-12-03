using System;

namespace GDF.TimerService
{
    /// <summary>
    /// Time source of <see cref="ITimerService"/>: timers advance by its difference and count the time the game was
    /// closed. The package uses the device clock by default; a game passes its own clock, for example one that never
    /// goes back or that tests and debug tools can move.
    /// </summary>
    public interface ITimerClock
    {
        /// <summary>The current moment in UTC.</summary>
        public DateTime UtcNow { get; }
    }
}
