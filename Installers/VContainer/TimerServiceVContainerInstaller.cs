using VContainer;
using VContainer.Unity;

namespace GDF.TimerService.Installers.VContainer
{
    /// <summary>
    /// Registers <see cref="ITimerService"/> in a VContainer scope. Call <c>service.Initialize()</c>
    /// from a bootstrap entry point once the host container is built.
    /// </summary>
    public sealed class TimerServiceVContainerInstaller : IInstaller
    {
        private TimerServiceConfig _config = TimerServiceConfig.Default();
        private System.Action<IContainerBuilder> _registerClock = RegisterDeviceClock;

        /// <summary>Sets the autosave cadence in seconds.</summary>
        public TimerServiceVContainerInstaller WithAutosaveSeconds(int autosaveSeconds)
        {
            _config = new TimerServiceConfig(autosaveSeconds);
            return this;
        }

        /// <summary>
        /// Uses the game's clock instead of the device clock. The container creates <typeparamref name="TClock"/>, so it
        /// can take services of the game, such as a clock that never goes back.
        /// </summary>
        /// <typeparam name="TClock">The game's clock.</typeparam>
        public TimerServiceVContainerInstaller WithClock<TClock>()
            where TClock : class, ITimerClock
        {
            _registerClock = builder => builder.Register<TClock>(Lifetime.Singleton).As<ITimerClock>();
            return this;
        }

        /// <inheritdoc />
        /// <remarks>Registers <see cref="ITimerClock"/> too: the device clock unless <see cref="WithClock{TClock}"/> chose another.</remarks>
        public void Install(IContainerBuilder builder)
        {
            builder.RegisterInstance(_config);
            _registerClock(builder);
            builder
                .Register<Internal.TimerService>(Lifetime.Singleton)
                .As<ITimerService>();
        }

        private static void RegisterDeviceClock(IContainerBuilder builder) =>
            builder.Register<Internal.SystemTimerClock>(Lifetime.Singleton).As<ITimerClock>();
    }
}
