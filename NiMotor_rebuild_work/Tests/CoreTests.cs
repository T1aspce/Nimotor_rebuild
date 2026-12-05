using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows.Forms;
using NiMotor.Core;
using NiMotor.Daq;
using NiMotor.WinForms;

internal static class CoreTests
{
    static int passed;
    static void Check(bool ok, string name)
    {
        if (!ok)
        {
            throw new Exception(name);
        }

        passed++;
        Console.WriteLine("PASS " + name);
    }

    static bool Near(double a, double b)
    {
        return Math.Abs(a - b) < 1e-9;
    }

    static bool Throws<T>(Action a)
        where T : Exception
    {
        try
        {
            a();
            return false;
        }
        catch (T)
        {
            return true;
        }
    }

    // 检查原版换算、滤波、校验规则及图表行为。
    [STAThread]
    static int Main()
    {
        try
        {
            var f = OriginalSignal.Filter(new double[] { 0, 100, 0, 100 }, 10, 10, 2);
            Check(f.SequenceEqual(new double[] { 0, 1, 1, 1 }), "original limiter-before-average order");
            Check(
                OriginalSignal.Filter(new double[] { 0, 100 }, 0, 10, 16).SequenceEqual(new double[] { 0, 100 }),
                "nonpositive delta disables both filter stages");
            Check(
                Throws<ArgumentException>(() => OriginalSignal.Filter(new double[] { double.NaN }, 10, 1000, 16)),
                "reject nonfinite volts");
            var processor = new OriginalSignal(1000, 0, 0, 16);
            var block = processor.Process(new double[] { 2, 2.004, 6, 6, 2, 2, 5, 5 }, 2, "test-not-measured");
            Check(Near(block[0].Rpm, 0) && Near(block[1].Rpm, 1), "voltage to original speed conversion");
            Check(
                Near(block[0].Torque, 0) && Near(block[0].Force, 0) && Near(block[0].Position, 5),
                "torque force and switch conversion");
            Check(
                !block[0].CalibrationVerified && block[0].Source == "test-not-measured",
                "conversion preserves unverified provenance");
            var next = processor.Process(new double[] { 2, 6, 2, 5 }, 1, "test-not-measured");
            Check(Near(next[0].Time, 0.002), "sample time continues across blocks");
            Check(
                Throws<ArgumentException>(() =>
                    processor.Process(new double[] { 2, 6, 1e308, 5 }, 1, "test-not-measured")),
                "reject finite input causing conversion overflow");
            Check(
                Throws<ArgumentException>(() => OriginalSignal.Filter(new double[] { 0, 1 }, 1e308, 1, 2)),
                "reject overflowing filter step");
            Check(
                RecordingPlan.FlywheelSeconds(3) == 6 && RecordingPlan.FlywheelSeconds(5) == 9,
                "legacy cycle recording is fixed ceil(cycles*12/7)");
            Check(
                Throws<ArgumentOutOfRangeException>(() => RecordingPlan.FlywheelSeconds(0)),
                "reject invalid recording cycles");
            Check(
                Near(SpeedAnalysis.Coefficient(1439.7, 1377.1, 1413.5, true), 62.6 / 1413.5),
                "paper fluctuation coefficient example");
            Check(
                Throws<InvalidOperationException>(() => SpeedAnalysis.Coefficient(10, 0, 0, true)),
                "no coefficient for zero mean");
            Check(
                Throws<InvalidOperationException>(() => SpeedAnalysis.Coefficient(10, 5, 7, false)),
                "require selected steady segment");
            var config = BenchConfiguration.DocumentedBench();
            Check(
                config.TerminalMode == TerminalMode.Rse && config.SampleRate == 1000,
                "manual single-ended input preferred over saved Default");
            Check(
                !config.PhysicalWiringVerified && !config.CalibrationVerified && !config.ReadPermissionGranted,
                "document defaults do not grant wiring or operating confirmation");
            Check(
                config.DisplayMax[0] == 1600 && config.SensorMax[0] == 5000 && !config.MachineLimitsConfirmed,
                "display sensor and machine bounds stay separate");
            Check(
                config.DisplayMax[2] == 60 && config.SensorMax[2] == 200,
                "force display range is not sensor capacity");
            using (var input = new NiAnalogInput(config))
            {
                Check(!input.TaskCreated, "constructing NI adapter creates no task");
                Check(
                    Throws<InvalidOperationException>(() => input.Start()),
                    "no NI call before explicit read permission");
            }

            Check(
                Throws<InvalidOperationException>(() => new RelayConfiguration().Validate()),
                "unknown relay configuration cannot enable output");
            var relay = new RelayConfiguration
            {
                Confirmed = true,
                OnLevels = new bool?[]
                {
                    true,
                    false,
                    true
                }
            };
            relay.Validate();
            Check(
                relay.PhysicalLines.SequenceEqual(
                    new string[] { "Dev1/port0/line0", "Dev1/port0/line1", "Dev1/port0/line2" }),
                "keep recovered three-output mapping");
            using (var chart = new WaveformChartPanel())
            {
                chart.SetSamples(block);
                Check(
                    chart.SeriesCount == 4 && chart.VisiblePointCount == 8,
                    "native WinForms Chart holds all four real series");
                chart.SetVisibleChannel(1, false);
                Check(!chart.IsChannelVisible(1), "channel visibility changes only display");
                chart.SetRange(0, 0, 2000);
                Check(
                    Near(chart.UpperBound(0), 2000) && Near(block[1].Rpm, 1),
                    "axis range never modifies source samples");
            }

            Console.WriteLine("TOTAL_PASS=" + passed);
            return 0;
        }
        catch (Exception e)
        {
            Console.Error.WriteLine(e.ToString());
            return 1;
        }
    }
}
