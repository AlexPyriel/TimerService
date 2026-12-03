using System;
using GDF.TimerService.Installers.VContainer;
using NUnit.Framework;
using VContainer;

namespace GDF.TimerService.Tests.VContainer
{
    /// <summary>The installer registers the device clock, or the game's clock when it asks for one.</summary>
    public sealed class TimerClockInstallerTests
    {
        [Test]
        public void Install_RegistersTheDeviceClock_ByDefault()
        {
            using IObjectResolver container = Build(new TimerServiceVContainerInstaller());

            Assert.That(container.Resolve<ITimerClock>(), Is.TypeOf<Internal.SystemTimerClock>());
        }

        [Test]
        public void WithClock_RegistersTheGameClock()
        {
            using IObjectResolver container = Build(new TimerServiceVContainerInstaller().WithClock<GameClock>());

            Assert.That(container.Resolve<ITimerClock>(), Is.TypeOf<GameClock>());
            Assert.That(container.Resolve<ITimerClock>().UtcNow, Is.EqualTo(GameClock.Moment));
        }

        private static IObjectResolver Build(TimerServiceVContainerInstaller installer)
        {
            ContainerBuilder builder = new();
            installer.Install(builder);
            return builder.Build();
        }

        private sealed class GameClock : ITimerClock
        {
            public static readonly DateTime Moment = new(2030, 1, 1, 0, 0, 0, DateTimeKind.Utc);

            public DateTime UtcNow => Moment;
        }
    }
}
