using System;
using System.IO;
using System.Linq;
using System.Threading;
using NiMotor.Core;
using NiMotor.Application;
using NiMotor.Persistence;

internal static class FlowTests
{
    // 固定输入块用于核对采集、处理与 CSV 写入顺序。
    sealed class FakeInput : IRawVoltageSource
    {
        public bool Started;
        public bool Closed;
        public string Source
        {
            get
            {
                return "unit-test-not-measured";
            }
        }

        public void Start()
        {
            Started = true;
        }

        public double[] ReadGrouped(int n)
        {
            double[] raw = new double[4 * n];
            for (int c = 0; c < 4; c++)
            {
                for (int i = 0; i < n; i++)
                {
                    raw[c * n + i] = new double[]
                    {
                        2,
                        6,
                        2,
                        5
                    }[c];
                }
            }

            return raw;
        }

        public void Dispose()
        {
            Closed = true;
        }
    }

    static void Check(bool ok, string name)
    {
        if (!ok)
        {
            throw new Exception(name);
        }

        Console.WriteLine("PASS " + name);
    }

    static int Main()
    {
        string root = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "test_tmp", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        try
        {
            var config = BenchConfiguration.DocumentedBench();
            config.SampleRate = 10;
            var source = new FakeInput();
            var done = new ManualResetEvent(false);
            string session;
            using (var store = new CsvSessionStore(root, config, source.Source))
            {
                session = store.DirectoryPath;
                using (var coordinator = new AcquisitionCoordinator(source, config, store))
                {
                    Check(!source.Started, "coordinator construction does not start hardware");
                    coordinator.BlockReady += (block) =>
                    {
                        coordinator.RequestStop();
                        done.Set();
                    };
                    coordinator.Start();
                    if (!done.WaitOne(3000))
                    {
                        throw new Exception("block timeout");
                    }

                    coordinator.Stop();
                    Check(
                        source.Closed && coordinator.LastError == null,
                        "background acquisition stops and disposes input");
                }
            }

            var lines = File.ReadAllLines(Path.Combine(session, "raw_voltage.csv"));
            Check(
                lines.Length == 11 && lines[1].StartsWith("0,0,2,6,2,5"),
                "raw logging keeps all four unfiltered channels");
            Check(
                File.ReadAllLines(
                    Path.Combine(session, "processed.csv"),
                    System.Text.Encoding.GetEncoding(936)).Length == 11,
                "processed log preserves one row per sample");
            string meta = File.ReadAllText(Path.Combine(session, "metadata.json"));
            Check(
                meta.Contains("unit-test-not-measured") && meta.Contains("calibration_verified\":false"),
                "log source does not gain fake hardware calibration");
            Console.WriteLine("FLOW_TOTAL_PASS=5");
            return 0;
        }
        catch (Exception e)
        {
            Console.Error.WriteLine(e);
            return 1;
        }
        finally
        {
            Directory.Delete(root, true);
        }
    }
}
