using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Gloam.Core;
using Xunit;

namespace Gloam.Tests
{
    /// <summary>
    /// From settings to the ramp on each display: <see cref="GammaApplyService"/> resolving what
    /// a monitor should show and <see cref="GammaRampWriter"/> writing and guarding it.
    /// </summary>
    public sealed class GammaPipelineTests
    {
        private static readonly MonitorInfo Hdr = FakeMonitorSource.Monitor(1, hdr: true, white: 240);
        private static readonly MonitorInfo Sdr = FakeMonitorSource.Monitor(2, hdr: false, white: 80);

        [Fact]
        public void Writer_SkipsARampTheDisplayAlreadyHas()
        {
            var ramp = new FakeGammaRamp();
            var writer = new GammaRampWriter(ramp);

            writer.ApplyGamma(Hdr, GammaMode.Gamma22, 240);
            writer.ApplyGamma(Hdr, GammaMode.Gamma22, 240);
            Assert.Equal(1, ramp.Writes);

            writer.ApplyGamma(Hdr, GammaMode.Gamma24, 240);
            Assert.Equal(2, ramp.Writes);

            // After a display change Windows may have reset it: the next apply writes again.
            writer.InvalidateAppliedState();
            writer.ApplyGamma(Hdr, GammaMode.Gamma24, 240);
            Assert.Equal(3, ramp.Writes);
        }

        [Fact]
        public void Writer_RestoresARampSomethingElseOverwrote()
        {
            var ramp = new FakeGammaRamp();
            var writer = new GammaRampWriter(ramp);
            writer.ApplyGamma(Hdr, GammaMode.Gamma24, 240);
            ushort[] applied = ramp.Ramp(Hdr.DeviceName)!;

            Assert.Equal(0, writer.VerifyAndRestoreRamps());
            ramp.Overwrite(Hdr.DeviceName);
            Assert.Equal(1, writer.VerifyAndRestoreRamps());

            Assert.Equal(applied, ramp.Ramp(Hdr.DeviceName));
        }

        [Fact]
        public void Guard_KeepsTryingThroughAShortTransition()
        {
            var ramp = new FakeGammaRamp();
            var writer = new GammaRampWriter(ramp);
            writer.ApplyGamma(Hdr, GammaMode.Gamma24, 240);
            ushort[] applied = ramp.Ramp(Hdr.DeviceName)!;

            // A screen turning on: the driver drops the first restores.
            ramp.Overwrite(Hdr.DeviceName);
            ramp.DropsWrites = true;
            for (int i = 1; i < GammaRampWriter.MaxFailedRestores; i++) writer.VerifyAndRestoreRamps();
            ramp.DropsWrites = false;
            writer.VerifyAndRestoreRamps();

            Assert.Equal(applied, ramp.Ramp(Hdr.DeviceName));
        }

        [Fact]
        public void Guard_GivesUpOnADisplayThatNeverReadsBackWhatWasWritten()
        {
            var ramp = new FakeGammaRamp();
            var writer = new GammaRampWriter(ramp);
            writer.ApplyGamma(Hdr, GammaMode.Gamma24, 240);
            ramp.Overwrite(Hdr.DeviceName);
            ramp.DropsWrites = true;
            int writes = ramp.Writes;

            for (int i = 0; i < 10; i++) writer.VerifyAndRestoreRamps();

            Assert.Equal(GammaRampWriter.MaxFailedRestores, ramp.Writes - writes);
        }

        [Fact]
        public async Task ScreenOn_RestoresARampResetBetweenTheChecks()
        {
            using var data = new TempDataScope();
            var ramp = new FakeGammaRamp();
            var writer = new GammaRampWriter(ramp);
            using var apply = new GammaApplyService(writer, new SettingsManager());
            writer.ApplyGamma(Hdr, GammaMode.Gamma24, 240);
            ushort[] applied = ramp.Ramp(Hdr.DeviceName)!;

            await apply.RestoreAfterScreenOnAsync(Waits());

            Assert.Equal(applied, ramp.Ramp(Hdr.DeviceName));

            IEnumerable<TimeSpan> Waits()
            {
                yield return TimeSpan.Zero;
                // The driver resets the ramp only after the first check.
                ramp.Overwrite(Hdr.DeviceName);
                yield return TimeSpan.Zero;
            }
        }

        [Fact]
        public void Writer_ARejectedRampIsWrittenAgainNextTime()
        {
            var ramp = new FakeGammaRamp { Accepts = false };
            var writer = new GammaRampWriter(ramp);

            writer.ApplyGamma(Hdr, GammaMode.Gamma24, 240);
            Assert.Null(ramp.Ramp(Hdr.DeviceName));

            ramp.Accepts = true;
            writer.ApplyGamma(Hdr, GammaMode.Gamma24, 240);
            Assert.NotNull(ramp.Ramp(Hdr.DeviceName));
        }

        [Fact]
        public void Writer_ClearForgetsTheRampSoTheGuardLeavesItAlone()
        {
            var ramp = new FakeGammaRamp();
            var writer = new GammaRampWriter(ramp);
            writer.ApplyGamma(Hdr, GammaMode.Gamma24, 240);

            writer.ClearGamma(Hdr);
            ramp.Overwrite(Hdr.DeviceName);

            Assert.Equal(0, writer.VerifyAndRestoreRamps());
        }

        [Fact]
        public void ApplyAll_WritesEachMonitorsOwnSettings()
        {
            using var data = new TempDataScope();
            var settings = new SettingsManager();
            settings.SetMonitorProfile(Hdr.MonitorDevicePath, new MonitorProfileData { GammaMode = GammaMode.Gamma24, Brightness = 75 });
            settings.SetMonitorProfile(Sdr.MonitorDevicePath, new MonitorProfileData { GammaMode = GammaMode.Gamma22, Brightness = 50, UseLinearBrightness = true });
            var ramp = new FakeGammaRamp();
            using var apply = new GammaApplyService(new GammaRampWriter(ramp), settings);

            apply.ApplyAll(new[] { Hdr, Sdr });

            AssertRamp(ramp, Hdr, GammaMode.Gamma24, new DisplayAdjustments { Brightness = 75 });
            AssertRamp(ramp, Sdr, GammaMode.Gamma22, new DisplayAdjustments { Brightness = 50, UseLinearBrightness = true });
        }

        [Fact]
        public void ApplyAll_UnderMedia_WritesTheOverridesOnlyWhereMediaApplies()
        {
            using var data = new TempDataScope();
            var settings = new SettingsManager();
            settings.SetMonitorProfile(Hdr.MonitorDevicePath, new MonitorProfileData { GammaMode = GammaMode.Gamma24, Brightness = 75 });
            settings.SetMonitorProfile(Sdr.MonitorDevicePath, new MonitorProfileData { GammaMode = GammaMode.Gamma24, Brightness = 75 });
            Assert.True(settings.TrySetMediaProfile(new MediaProfile
            {
                OverrideBrightness = true, Brightness = 100, ShadowDetailStrength = 0.4,
                DisplayScope = MediaDisplayScope.SpecificDisplay, MonitorDevicePath = Hdr.MonitorDevicePath,
            }));
            Assert.True(settings.TrySetProfileSelection(DisplayProfileSelection.Media));
            var ramp = new FakeGammaRamp();
            using var apply = new GammaApplyService(new GammaRampWriter(ramp), settings);

            apply.ApplyAll(new[] { Hdr, Sdr });

            // The saved dark-area visibility is ignored (GammaApplyService.Resolve).
            AssertRamp(ramp, Hdr, GammaMode.Gamma24, new DisplayAdjustments { Brightness = 100 });
            AssertRamp(ramp, Sdr, GammaMode.Gamma24, new DisplayAdjustments { Brightness = 75 });

            // Back to Normal: the Media display returns to its own settings.
            Assert.True(settings.TrySetProfileSelection(DisplayProfileSelection.Normal));
            apply.ApplyAll(new[] { Hdr, Sdr });
            AssertRamp(ramp, Hdr, GammaMode.Gamma24, new DisplayAdjustments { Brightness = 75 });
        }

        [Fact]
        public void RequestApply_RapidChangesEndOnTheLatest()
        {
            using var data = new TempDataScope();
            var settings = new SettingsManager();
            var ramp = new FakeGammaRamp();
            using var apply = new GammaApplyService(new GammaRampWriter(ramp), settings);

            // A slider drag: many saved values in a row. The coalescer may skip some, never the last.
            foreach (int brightness in Enumerable.Range(40, 30))
            {
                settings.SetMonitorProfile(Hdr.MonitorDevicePath, new MonitorProfileData { GammaMode = GammaMode.Gamma22, Brightness = brightness });
                apply.RequestApply(Hdr);
            }

            AssertRamp(ramp, Hdr, GammaMode.Gamma22, new DisplayAdjustments { Brightness = 69 });
            Assert.True(ramp.Writes < 30, $"{ramp.Writes} writes for 30 changes: nothing was coalesced.");
        }

        private static void AssertRamp(FakeGammaRamp ramp, MonitorInfo monitor, GammaMode mode, DisplayAdjustments adjustments)
        {
            ushort[] expected = FakeGammaRamp.Expected(mode, monitor.SdrWhiteLevel, FakeGammaRamp.AsShown(adjustments), monitor.IsHdrActive);
            Eventually.True(() => ramp.Ramp(monitor.DeviceName) is { } actual && actual.SequenceEqual(expected),
                $"{monitor.DeviceName} to show {mode} at {adjustments.Brightness}% (shadow {adjustments.ShadowDetailStrength})");
        }
    }
}
