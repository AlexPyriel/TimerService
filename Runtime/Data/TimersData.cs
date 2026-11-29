using System;
using System.Collections.Generic;
using GDF.LocalDataStorage;

namespace GDF.TimerService.Data
{
    /// <summary>
    /// The single persisted record of the timer service: the timers and the moment they were counted up to. Keeping
    /// both in one record means a restart never counts the same seconds twice or credits a new timer with old time.
    /// </summary>
    [Serializable]
    public sealed class TimersData : LocalData
    {
        /// <summary>Active timer entries.</summary>
        public List<TimerEntry> Timers = new List<TimerEntry>();

        /// <summary>
        /// UTC <see cref="DateTime.Ticks"/> the timers were advanced up to when the record was written. On the next
        /// start the time since this moment is applied as offline progress.
        /// </summary>
        public long SavedAtTicksUtc;
    }
}
