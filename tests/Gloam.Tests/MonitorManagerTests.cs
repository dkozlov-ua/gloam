using System;
using System.Threading;
using Gloam.Core;
using Gloam.Interop;
using Xunit;

namespace Gloam.Tests
{
    public class MonitorManagerTests
    {
        // As Windows listed them on a laptop with its panel off and two external monitors on:
        // the panel comes first under each output, attached but not active.
        private static readonly MonitorManager.AttachedMonitor Panel = new(
            @"MONITOR\SDC420B\{4d36e96e-e325-11ce-bfc1-08002be10318}\0005",
            @"\\?\DISPLAY#SDC420B#5&c61db43&0&UID4353#{e6f07b5f-ee97-4a90-b076-33f57bf4eaa7}",
            "Lenovo DisplayHDR", IsActive: false);

        private static readonly MonitorManager.AttachedMonitor External = new(
            @"MONITOR\AUS27F6\{4d36e96e-e325-11ce-bfc1-08002be10318}\0006",
            @"\\?\DISPLAY#AUS27F6#5&c61db43&0&UID4354#{e6f07b5f-ee97-4a90-b076-33f57bf4eaa7}",
            "Generic PnP Monitor", IsActive: true);

        [Fact]
        public void SelectAttachedMonitor_SkipsTheSwitchedOffLaptopPanel()
        {
            Assert.Same(External, MonitorManager.SelectAttachedMonitor([Panel, External], External.InterfacePath));
        }

        [Fact]
        public void SelectAttachedMonitor_FollowsTheActivePathOverTheFlags()
        {
            var alsoActive = Panel with { IsActive = true };
            Assert.Same(External, MonitorManager.SelectAttachedMonitor([alsoActive, External], External.InterfacePath.ToUpperInvariant()));
        }

        [Theory]
        [InlineData(null)]
        [InlineData("")]
        [InlineData(@"\\?\DISPLAY#GONE")]
        public void SelectAttachedMonitor_WithoutAMatchingPath_TakesTheActiveOne(string? path)
        {
            Assert.Same(External, MonitorManager.SelectAttachedMonitor([Panel, External], path));
        }

        [Fact]
        public void SelectAttachedMonitor_FallsBackToTheFirstOrNone()
        {
            Assert.Same(Panel, MonitorManager.SelectAttachedMonitor([Panel], null));
            Assert.Null(MonitorManager.SelectAttachedMonitor([], External.InterfacePath));
        }

        [Fact]
        public void ScreenPowerNotification_ReportsTheCurrentStateOnRegistration()
        {
            using var reported = new ManualResetEventSlim();
            ScreenPower? state = null;
            using var notification = ScreenPowerNotification.TryRegister(s => { state = s; reported.Set(); });

            Assert.NotNull(notification);
            Assert.True(reported.Wait(TimeSpan.FromSeconds(10)));
            Assert.True(Enum.IsDefined(state!.Value));
        }
    }
}
