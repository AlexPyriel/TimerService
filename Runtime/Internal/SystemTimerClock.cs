using System;
using UnityEngine.Scripting;

namespace GDF.TimerService.Internal
{
    /// <summary>Device clock for <see cref="ITimerService"/>; the default when the game gives no clock of its own.</summary>
    public sealed class SystemTimerClock : ITimerClock
    {
        /// <summary>Creates the device clock.</summary>
        [Preserve]
        public SystemTimerClock()
        {
        }

        /// <inheritdoc />
        public DateTime UtcNow => DateTime.UtcNow;
    }
}
