using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using NiMotor.Core;
using NiMotor.Application;
using NiMotor.Persistence;

internal static class DesktopTests
{
    static int count;
    static void Check(bool ok, string name)
    {
        if (!ok)
        {
            throw new Exception(name);
        }

        count++;
        Console.WriteLine("PASS " + name);
    }

    static bool Throws<T>(Action action)
        where T : Exception
    {
        try
        {
            action();
            return false;
        }
        catch (T)
        {
            return true;
        }
    }

    static void Wait(Func<bool> done)
    {
        DateTime end = DateTime.UtcNow.AddSeconds(7);
        while (DateTime.UtcNow < end)
        {
            if (done())
            {
                return;
            }

            Thread.Sleep(10);
        }

        throw new Exception("test wait expired");
    }

    sealed class Input : IRawVoltageSource, ISourceDiagnostics
    {
        public volatile bool Broken;
        public bool Closed;
        public bool Started;
        readonly BenchConfiguration config;
        readonly List<string> order;
        public string Source
        {
            get
            {
                return "hardware-raw-voltage";
            }
        }

        public ConnectionDiagnostics Diagnostics
        {
            get
            {
                return new ConnectionDiagnostics
                {
                    Device = "test-not-physical",
                    Product = "test",
                    Serial = 29313653,
                    RequestedMode = "Rse",
                    ResolvedModes = new string[]
                    {
                        "Rse",
                        "Rse",
                        "Rse",
                        "Rse"
                    },
                    DriverVersion = "test",
                    DllVersion = "test",
                    WindowsVersion = "test"
                };
            }
        }

        public Input(BenchConfiguration c, List<string> order)
        {
            config = c;
            this.order = order;
        }

        public void Start()
        {
            if (!config.ReadPermissionGranted)
            {
                throw new InvalidOperationException("permission missing");
            }

            Started = true;
        }

        public double[] ReadGrouped(int n)
        {
            Thread.Sleep(25);
            if (Broken)
            {
                throw new IOException("USB disconnected test");
            }

            var data = new double[4 * n];
            for (int c = 0; c < 4; c++)
            {
                for (int i = 0; i < n; i++)
                {
                    data[c * n + i] = new double[]
                    {
                        2,
                        6,
                        2,
                        5
                    }[c];
                }
            }

            return data;
        }

        public void Dispose()
        {
            Closed = true;
            lock (order)
            {
                order.Add("input-closed");
            }
        }
    }

    sealed class Outputs : IRelayOutput
    {
        public ManualResetEvent WriteEntered;
        public ManualResetEvent WriteRelease;
        public bool Closed;
        public bool Fail;
        public bool?[] LastCommanded { get; private set; }

        readonly List<string> order;
        public Outputs(List<string> order)
        {
            this.order = order;
            LastCommanded = new bool?[3];
        }

        public void Start()
        {
            Write(new bool[3]);
        }

        public void Write(bool[] states)
        {
            if (WriteEntered != null)
            {
                WriteEntered.Set();
                WriteRelease.WaitOne(1500);
            }

            if (Fail)
            {
                LastCommanded = new bool?[3];
                throw new IOException("output unavailable test");
            }

            LastCommanded = new bool?[]
            {
                states[0],
                states[1],
                states[2]
            };
            lock (order)
            {
                order.Add(states.Any(v => v) ? "outputs-on" : "outputs-off");
            }
        }

        public void Dispose()
        {
            try
            {
                Write(new bool[3]);
            }
            finally
            {
                Closed = true;
            }
        }
    }

    // 每个用例使用独立工作目录和设备替身，便于核对故障清理。
    sealed class Fixture : IDisposable
    {
        public string Root;
        public ExperimentController C;
        public Input Input;
        public Outputs Output;
        public readonly List<string> Order = new List<string>();
        public int InputCreated;
        public int OutputCreated;
        public Fixture()
        {
            Root = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "test_tmp", Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(Root);
            C = new ExperimentController(Root, new DesktopFiles(Root), cfg =>
            {
                InputCreated++;
                return Input = new Input(cfg, Order);
            }, cfg =>
            {
                cfg.Validate();
                OutputCreated++;
                return Output = new Outputs(Order);
            }, (path, cfg, source) => new CsvSessionStore(path, cfg, source));
        }

        public void Dispose()
        {
            try
            {
                C.Dispose();
            }
            catch
            {
            }

            if (Directory.Exists(Root))
            {
                Directory.Delete(Root, true);
            }
        }
    }

    static RelayConfiguration Confirmed()
    {
        return new RelayConfiguration
        {
            Confirmed = true,
            OnLevels = new bool?[]
            {
                true,
                true,
                true
            }
        };
    }

    static void Test(Action<Fixture> action)
    {
        using (var f = new Fixture())
        {
            action(f);
        }
    }

    [STAThread]
    static int Main()
    {
        try
        {
            Test(f =>
            {
                Check(
                    !f.C.Snapshot().Running && f.InputCreated == 0 && f.OutputCreated == 0,
                    "desktop construction performs no physical IO");
                f.C.Login("2026001", "测试");
                f.C.StartHardware();
                Wait(() => f.C.Snapshot().SampleCount >= 1000);
                var s = f.C.Snapshot();
                Check(
                    s.Running && !s.ControlAvailable && s.Source == "hardware-raw-voltage",
                    "read-only hardware path does not pretend relay connection");
                Check(f.InputCreated == 1 && f.OutputCreated == 0, "read-only connection never creates outputs");
                Check(
                    File.ReadAllText(Path.Combine(s.SessionDirectory, "metadata.json")).Contains("resolved")
                        || File.ReadAllText(Path.Combine(s.SessionDirectory, "metadata.json"))
                            .Contains("ResolvedModes"),
                    "driver-resolved input modes are persisted with real session metadata");
                Check(
                    Throws<InvalidOperationException>(() => f.C.CommandOutput(0, true)),
                    "cannot energize from read-only mode");
                Check(
                    Throws<InvalidOperationException>(() => f.C.EnableOutputs(new RelayConfiguration()))
                        && f.OutputCreated == 0,
                    "unconfirmed output configuration rejected before IO");
                f.C.EnableOutputs(Confirmed());
                f.C.CommandOutput(0, true);
                f.C.CommandOutput(2, true);
                Check(
                    f.C.Snapshot().Outputs[0] == true && f.C.Snapshot().Outputs[2] == true,
                    "motor and impact clutch commands reach output backend");
                Check(
                    Throws<InvalidOperationException>(() => f.C.CommandOutput(1, true)),
                    "two load cases cannot be accidentally engaged together");
                f.C.CommandOutput(0, false);
                Check(f.Output.LastCommanded.All(x => x == false), "motor stop releases both loads");
                f.C.Stop();
                Check(
                    f.Input.Closed && f.Output.Closed && !f.C.Snapshot().Running,
                    "stop releases physical input and outputs");
            });
            Test(f =>
            {
                f.C.StartHardware();
                Wait(() => f.C.Snapshot().SampleCount >= 1000);
                f.C.EnableOutputs(Confirmed());
                f.C.CommandOutput(0, true);
                lock (f.Order)
                {
                    f.Order.Clear();
                }

                f.Input.Broken = true;
                Wait(() => f.C.Snapshot().LastError != null);
                Wait(() => f.Input.Closed);
                lock (f.Order)
                {
                    Check(
                        f.Order.IndexOf("outputs-off") >= 0
                            && f.Order.IndexOf("outputs-off") < f.Order.IndexOf("input-closed"),
                        "AI failure commands off before waiting for input cleanup");
                }

                Check(
                    !f.C.Snapshot().Running && f.Output.LastCommanded.All(x => x == false),
                    "AI error stops sampling and releases commanded outputs");
            });
            Test(f =>
            {
                f.C.StartHardware();
                Wait(() => f.C.Snapshot().SampleCount >= 1000);
                f.C.EnableOutputs(Confirmed());
                f.Output.Fail = true;
                Check(Throws<Exception>(() => f.C.CommandOutput(0, true)), "output error is surfaced");
                Check(
                    f.C.Snapshot().Outputs.All(v => !v.HasValue),
                    "failed output and failed off attempt leave unknown states");
            });
            Test(f =>
            {
                f.C.StartHardware();
                Wait(() => f.C.Snapshot().SampleCount >= 1000);
                f.C.RecordFlywheel();
                Wait(() => f.C.Snapshot().RecordingState == "complete");
                string file = f.C.Snapshot().LastRecordingPath;
                Check(
                    File.Exists(file) && File.Exists(file + ".provenance.json"),
                    "flywheel record writes compatible CSV and source metadata");
                var data = f.C.Files.LoadCsv(file, f.C.Settings());
                Check(data.Samples.Count == 6000, "three fixed cycles record six seconds at 1000Hz");
                Check(
                    Directory.GetFiles(f.Root, "raw_voltage.csv", SearchOption.AllDirectories).Length == 1,
                    "raw recording is integrated into normal acquisition");
                f.C.OpenReplay(file);
                Check(
                    f.C.Snapshot().IsReplay && !f.C.Snapshot().Running && f.Input.Closed,
                    "CSV replay stops live acquisition and preserves source distinction");
                Check(
                    Throws<InvalidOperationException>(() => f.C.CommandOutput(0, true)),
                    "history replay cannot command live actuators");
            });
            Test(f =>
            {
                Check(Throws<ArgumentException>(() => f.C.Login("..", "bad")), "login cannot escape data directory");
                var s = f.C.Settings();
                s.Window = 0;
                Check(Throws<ArgumentException>(() => f.C.ApplySettings(s)), "invalid parameters rejected atomically");
                Check(f.C.Settings().Window == 16, "failed edit retains valid filter settings");
                var path = Path.Combine(f.Root, "test.csv");
                var samples = new List<Sample>
                {
                    new Sample(0, 1400, .2, 5, 5, "hardware-raw-voltage"),
                    new Sample(.001, 1401, .3, 6, 0, "hardware-raw-voltage")
                };
                f.C.Files.SaveRecording(path, samples, "hardware-raw-voltage", f.C.Settings(), "FW0");
                Check(
                    f.C.Files.LoadCsv(path, f.C.Settings()).Samples.Count == 2,
                    "original GBK six-column CSV round trip");
                Check(
                    f.C.Files.LoadCsv(path, f.C.Settings()).Source == "imported-original-csv",
                    "historical hardware record remains explicitly imported");
                Check(
                    Throws<ArgumentException>(() => f.C.Files.SaveRecording(
                        Path.Combine(f.Root, "..", "escape.csv"), samples,
                        "hardware-raw-voltage", f.C.Settings(), "FW0")),
                    "export stays inside selected application workspace");
                Check(
                    Throws<ArgumentException>(() => f.C.Files.SaveRecording(
                        Path.Combine(f.Root, "unsupported.csv"), samples, "simulation", f.C.Settings(), "FW0")),
                    "unsupported record source cannot be exported");
                string meta = File.ReadAllText(path + ".provenance.json");
                File.WriteAllText(path + ".provenance.json", meta.Replace("hardware-raw-voltage", "simulation"));
                Check(
                    Throws<ArgumentException>(() => f.C.Files.LoadCsv(path, f.C.Settings())),
                    "legacy generated record source cannot enter history");
                File.WriteAllText(path + ".provenance.json", meta);
                string raw = Path.Combine(f.Root, "raw.csv");
                File.WriteAllText(raw, "sample_index,time_s,ai0_v,ai1_v,ai2_v,ai3_v\n0,0,2,6,2,5\n1,0.001,2,6,2,5\n");
                Check(
                    f.C.Files.LoadCsv(raw, f.C.Settings()).Samples.Count == 2,
                    "collector raw CSV is directly readable without Excel conversion");
                var good = f.C.Settings();
                good.CalibrationConfirmed = true;
                good.Gains[0] = 500;
                good.Offsets[0] = -1000;
                f.C.ApplySettings(good);
                Check(f.C.Settings().Gains[0] == 500, "calibration coefficients can be set explicitly");
            });
            Test(f =>
            {
                f.C.StartHardware();
                Wait(() => f.C.Snapshot().SampleCount >= 1000);
                f.C.EnableOutputs(Confirmed());
                f.C.CommandOutput(0, true);
                Directory.CreateDirectory(Path.Combine(f.Root, "desktop_settings.json"));
                try
                {
                    f.C.Dispose();
                }
                catch
                {
                }

                Check(
                    f.Output.LastCommanded.All(x => x == false) && f.Input.Closed,
                    "settings disk error cannot prevent off and input cleanup");
            });
            Test(f =>
            {
                f.C.ConfigureTeacherLock("unit-test-password");
                f.C.LockParameters();
                Check(
                    Throws<UnauthorizedAccessException>(() => f.C.ApplySettings(f.C.Settings())),
                    "optional teacher parameter lock is enforced in application layer");
                Check(
                    !f.C.UnlockParameters("incorrect") && f.C.UnlockParameters("unit-test-password"),
                    "teacher unlock validates secret without plaintext persistence");
                f.C.ApplySettings(f.C.Settings());
                Check(
                    !File.ReadAllText(Path.Combine(f.Root, "desktop_settings.json")).Contains("unit-test-password"),
                    "teacher secret is never stored as plaintext");
            });
            Test(f =>
            {
                Check(
                    Crc32.Compute(System.Text.Encoding.ASCII.GetBytes("123456789"), 0, 9) == 0xcbf43926U,
                    "CRC32 matches independent known vector");
                byte[] bytes = new byte[8192];
                Array.Copy(System.Text.Encoding.ASCII.GetBytes("iLRJ"), 0, bytes, 0xe0, 4);
                Array.Copy(System.Text.Encoding.ASCII.GetBytes("iLRJ"), 0, bytes, 0x1fc, 4);
                Array.Copy(BitConverter.GetBytes((uint)8192), 0, bytes, 0xe8, 4);
                Array.Copy(BitConverter.GetBytes((uint)512), 0, bytes, 0xec, 4);
                Array.Copy(BitConverter.GetBytes((uint)5), 0, bytes, 0xc90, 4);
                Array.Copy(BitConverter.GetBytes((uint)15), 0, bytes, 0xc94, 4);
                Array.Copy(BitConverter.GetBytes(Crc32.Compute(bytes, 0, 0xf0)), 0, bytes, 0xf0, 4);
                Array.Copy(
                    BitConverter.GetBytes(Crc32.Compute(bytes, 0x200, bytes.Length - 0x200)),
                    0, bytes, 0xf4, 4);
                string path = Path.Combine(f.Root, "NiMotor.ini");
                File.WriteAllBytes(path, bytes);
                var before = f.C.Settings();
                before.SpeedDelta = 777;
                var imported = f.C.Files.ImportOriginalIni(path, before);
                Check(
                    imported.TerminalModeValue == (int)TerminalMode.Default
                        && imported.FlywheelCycles == 5
                        && imported.SpeedDelta == 777,
                    "INI imports only recovered fields and keeps nonloaded filters unchanged");
                bytes[0xc8c] = 1;
                File.WriteAllBytes(path, bytes);
                Check(
                    Throws<ArgumentException>(() => f.C.Files.ImportOriginalIni(path, before)),
                    "corrupt original INI is rejected without silent defaults");
            });
            Test(f =>
            {
                var cfg = f.C.Settings();
                cfg.SaveStartStop = false;
                f.C.ApplySettings(cfg);
                f.C.StartHardware();
                Wait(() => f.C.Snapshot().SampleCount >= 1000);
                cfg = f.C.Settings();
                cfg.SampleRate = 500;
                Check(
                    Throws<InvalidOperationException>(() => f.C.ApplySettings(cfg)),
                    "sample timing cannot be changed during an active session");
                cfg = f.C.Settings();
                cfg.Window = 8;
                cfg.SpeedDelta = 0;
                f.C.ApplySettings(cfg);
                Wait(() => f.C.Snapshot().SampleCount >= 3000);
                var data = f.C.AllSamples();
                Check(
                    data.Zip(data.Skip(1), (a, b) => b.Time > a.Time).All(x => x),
                    "live filter update preserves monotonically increasing sample clock");
                f.C.RecordFlywheel();
                f.C.CancelRecording();
                Check(
                    f.C.Snapshot().Running && f.C.Snapshot().RecordingState == "cancelled",
                    "cancel record leaves continuous acquisition running");
            });
            Test(f =>
            {
                var cfg = f.C.Settings();
                cfg.SaveStartStop = false;
                cfg.CalibrationConfirmed = true;
                cfg.Gains[0] = 1000;
                f.C.ApplySettings(cfg);
                f.C.StartHardware();
                Wait(() => f.C.Snapshot().SampleCount >= 1000);
                f.C.EnableOutputs(Confirmed());
                f.C.CommandOutput(0, true);
                cfg = f.C.Settings();
                cfg.SoftwareLimitsEnabled = true;
                cfg.MaximumRpm = 500;
                cfg.MaximumAbsTorque = 3;
                cfg.MaximumForce = 200;
                f.C.ApplySettings(cfg);
                Wait(() => f.C.Snapshot().LastError != null);
                Check(
                    !f.C.Snapshot().Running && f.Output.LastCommanded.All(x => x == false),
                    "explicit calibrated software threshold requests off on unfiltered converted values");
            });
            Test(f =>
            {
                f.C.StartHardware();
                Wait(() => f.C.Snapshot().SampleCount >= 1000);
                f.C.EnableOutputs(Confirmed());
                f.C.CommandOutput(0, true);
                Wait(() => f.C.Snapshot().RecordingCount >= 1000);
                f.C.CommandOutput(0, false);
                var paths = Directory.GetFiles(f.Root, "*MEOn*.csv", SearchOption.AllDirectories);
                Check(
                    paths.Length == 1 && File.ReadAllText(paths[0] + ".provenance.json").Contains("partial"),
                    "early motor stop keeps the unfinished start trace as explicitly partial");
            });
            Test(f =>
            {
                string path = Path.Combine(f.Root, "gap.csv");
                File.WriteAllText(path, "sample_index,time_s,ai0_v,ai1_v,ai2_v,ai3_v\n0,0,2,6,2,5\n2,0.002,2,6,2,5\n");
                Check(
                    Throws<ArgumentException>(() => f.C.Files.LoadCsv(path, f.C.Settings())),
                    "raw import rejects missing sample indices instead of filling curves");
                File.WriteAllText(path, "sample_index,time_s,ai0_v,ai1_v,ai2_v,ai3_v\n0,0,2,6,2,5\ncorrupt-row\n");
                Check(
                    Throws<ArgumentException>(() => f.C.Files.LoadCsv(path, f.C.Settings())),
                    "raw import rejects malformed interior rows instead of skipping them");
            });
            Test(f =>
            {
                f.C.StartHardware();
                Wait(() => f.C.Snapshot().SampleCount >= 1000);
                f.C.EnableOutputs(Confirmed());
                f.Output.WriteEntered = new ManualResetEvent(false);
                f.Output.WriteRelease = new ManualResetEvent(false);
                var task = System.Threading.Tasks.Task.Run(() => f.C.CommandOutput(0, true));
                f.Output.WriteEntered.WaitOne(3000);
                bool quick;
                try
                {
                    var clock = System.Diagnostics.Stopwatch.StartNew();
                    f.C.Snapshot();
                    quick = clock.ElapsedMilliseconds < 250;
                }
                finally
                {
                    f.Output.WriteRelease.Set();
                    task.Wait();
                }

                Check(quick, "UI snapshot stays responsive while a slow output write is in progress");
            });
            Console.WriteLine("DESKTOP_TOTAL_PASS=" + count);
            return 0;
        }
        catch (Exception error)
        {
            Console.Error.WriteLine(error);
            return 1;
        }
    }
}
