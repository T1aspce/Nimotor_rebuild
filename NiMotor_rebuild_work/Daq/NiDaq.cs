using System;
using System.Runtime.InteropServices;
using System.Text;
using System.Diagnostics;
using System.IO;
using NiMotor.Core;

namespace NiMotor.Daq
{
    // NI-DAQmx 原生函数声明，供下方采集和输出类调用。
    internal static class Native
    {
        const string Dll = "nicaiu.dll";
        [DllImport(Dll, CallingConvention = CallingConvention.StdCall, CharSet = CharSet.Ansi)]
        internal static extern int DAQmxGetDevSerialNum(string device, out uint serial);
        [DllImport(Dll, CallingConvention = CallingConvention.StdCall, CharSet = CharSet.Ansi)]
        internal static extern int DAQmxGetDevIsSimulated(string device, out uint simulated);
        [DllImport(Dll, CallingConvention = CallingConvention.StdCall, CharSet = CharSet.Ansi)]
        internal static extern int DAQmxGetDevProductType(string device, StringBuilder name, uint size);
        [DllImport(Dll, CallingConvention = CallingConvention.StdCall, CharSet = CharSet.Ansi)]
        internal static extern int DAQmxCreateTask(string name, out IntPtr task);
        [DllImport(Dll, CallingConvention = CallingConvention.StdCall, CharSet = CharSet.Ansi)]
        internal static extern int DAQmxCreateAIVoltageChan(
            IntPtr task, string channel, string name, int terminal,
            double minimum, double maximum, int units, string scale);
        [DllImport(Dll, CallingConvention = CallingConvention.StdCall, CharSet = CharSet.Ansi)]
        internal static extern int DAQmxCfgSampClkTiming(
            IntPtr task,
            string source,
            double rate,
            int edge,
            int mode,
            ulong buffer);
        [DllImport(Dll, CallingConvention = CallingConvention.StdCall)]
        internal static extern int DAQmxStartTask(IntPtr task);
        [DllImport(Dll, CallingConvention = CallingConvention.StdCall)]
        internal static extern int DAQmxStopTask(IntPtr task);
        [DllImport(Dll, CallingConvention = CallingConvention.StdCall)]
        internal static extern int DAQmxClearTask(IntPtr task);
        [DllImport(Dll, CallingConvention = CallingConvention.StdCall)]
        internal static extern int DAQmxReadAnalogF64(
            IntPtr task,
            int count,
            double timeout,
            int layout,
            [Out] double[] values,
            uint size,
            out int read,
            IntPtr reserved);
        [DllImport(Dll, CallingConvention = CallingConvention.StdCall, CharSet = CharSet.Ansi)]
        internal static extern int DAQmxGetAITermCfg(IntPtr task, string channel, out int mode);
        [DllImport(Dll, CallingConvention = CallingConvention.StdCall, CharSet = CharSet.Ansi)]
        internal static extern int DAQmxCreateDOChan(IntPtr task, string physical, string name, int grouping);
        [DllImport(Dll, CallingConvention = CallingConvention.StdCall, CharSet = CharSet.Ansi)]
        internal static extern int DAQmxCreateDIChan(IntPtr task, string physical, string name, int grouping);
        [DllImport(Dll, CallingConvention = CallingConvention.StdCall)]
        internal static extern int DAQmxReadDigitalLines(
            IntPtr task,
            int count,
            double timeout,
            int layout,
            [Out] byte[] values,
            uint size,
            out int read,
            out int bytesPerSample,
            IntPtr reserved);
        [DllImport(Dll, CallingConvention = CallingConvention.StdCall)]
        internal static extern int DAQmxWriteDigitalLines(
            IntPtr task,
            int count,
            uint autoStart,
            double timeout,
            int layout,
            byte[] values,
            out int written,
            IntPtr reserved);
        [DllImport(Dll, CallingConvention = CallingConvention.StdCall, CharSet = CharSet.Ansi)]
        internal static extern int DAQmxGetExtendedErrorInfo(StringBuilder message, uint size);
        [DllImport(Dll, CallingConvention = CallingConvention.StdCall)]
        internal static extern int DAQmxGetSysNIDAQMajorVersion(out uint value);
        [DllImport(Dll, CallingConvention = CallingConvention.StdCall)]
        internal static extern int DAQmxGetSysNIDAQMinorVersion(out uint value);
        [DllImport(Dll, CallingConvention = CallingConvention.StdCall)]
        internal static extern int DAQmxGetSysNIDAQUpdateVersion(out uint value);
        internal static string DriverVersion()
        {
            try
            {
                uint a;
                uint b;
                uint c;
                Check(DAQmxGetSysNIDAQMajorVersion(out a));
                Check(DAQmxGetSysNIDAQMinorVersion(out b));
                Check(DAQmxGetSysNIDAQUpdateVersion(out c));
                return a + "." + b + "." + c;
            }
            catch (Exception e)
            {
                return "unknown: " + e.Message;
            }
        }

        internal static void Check(int code)
        {
            if (code >= 0)
            {
                return;
            }

            var message = new StringBuilder(4096);
            try
            {
                DAQmxGetExtendedErrorInfo(message, 4096);
            }
            catch
            {
            }

            throw new InvalidOperationException("NI-DAQmx " + code + ": " + message.ToString());
        }

        internal static void MatchBench()
        {
            uint serial;
            uint simulated;
            var model = new StringBuilder(256);
            Check(DAQmxGetDevSerialNum("Dev1", out serial));
            Check(DAQmxGetDevIsSimulated("Dev1", out simulated));
            Check(DAQmxGetDevProductType("Dev1", model, 256));
            if (serial != 29313653 || simulated != 0 || model.ToString() != "USB-6001")
            {
                throw new InvalidOperationException("Device identity differs from the scanned physical bench");
            }
        }
    }

    public sealed class NiAnalogInput : IRawVoltageSource, ISourceDiagnostics
    {
        readonly int rate;
        readonly TerminalMode mode;
        readonly bool allowed;
        IntPtr task;
        public string Source
        {
            get
            {
                return "hardware-raw-voltage";
            }
        }

        public bool TaskCreated
        {
            get
            {
                return task != IntPtr.Zero;
            }
        }

        public TerminalMode[] ResolvedModes { get; private set; }
        public ConnectionDiagnostics Diagnostics { get; private set; }

        public NiAnalogInput(BenchConfiguration config)
        {
            config.Validate();
            rate = config.SampleRate;
            mode = config.TerminalMode;
            allowed = config.ReadPermissionGranted;
        }

        public void Start()
        {
            if (!allowed)
            {
                throw new InvalidOperationException(
                    "Explicit read permission required; physical wiring is not auto-verified");
            }

            if (TaskCreated)
            {
                throw new InvalidOperationException("Acquisition already started");
            }

            Native.MatchBench();
            Native.Check(Native.DAQmxCreateTask("", out task));
            try
            {
                for (int i = 0; i < 4; i++)
                {
                    Native.Check(Native.DAQmxCreateAIVoltageChan(task, "Dev1/ai" + i, "ai"
                        + i, (int)mode, -10, 10, 10348, null));
                }

                Native.Check(Native.DAQmxCfgSampClkTiming(
                    task,
                    "",
                    rate,
                    10280,
                    10123,
                    (ulong)Math.Max(2000, rate * 10)));
                Native.Check(Native.DAQmxStartTask(task));
                ResolvedModes = new TerminalMode[4];
                for (int i = 0; i < 4; i++)
                {
                    int actual;
                    Native.Check(Native.DAQmxGetAITermCfg(task, "ai" + i, out actual));
                    ResolvedModes[i] = (TerminalMode)actual;
                }

                string version = "unknown";
                try
                {
                    version = FileVersionInfo.GetVersionInfo(
                        Path.Combine(Environment.SystemDirectory, "nicaiu.dll")).FileVersion;
                }
                catch
                {
                }

                Diagnostics = new ConnectionDiagnostics
                {
                    Device = "Dev1",
                    Product = "USB-6001",
                    Serial = 29313653,
                    RequestedMode = mode.ToString(),
                    ResolvedModes = Array.ConvertAll(ResolvedModes, x => x.ToString()),
                    DriverVersion = Native.DriverVersion(),
                    DllVersion = version,
                    WindowsVersion = Environment.OSVersion.ToString()
                };
            }
            catch
            {
                try
                {
                    Dispose();
                }
                catch
                {
                }

                throw;
            }
        }

        // 驱动返回按通道排列的电压块，采样点数不足时上报故障。
        public double[] ReadGrouped(int n)
        {
            if (!TaskCreated || n < 1 || n > rate * 10)
            {
                throw new InvalidOperationException("Invalid NI read");
            }

            var values = new double[4 * n];
            int read;
            Native.Check(Native.DAQmxReadAnalogF64(task, n, 5, 0, values, (uint)values.Length, out read, IntPtr.Zero));
            if (read != n || Array.Exists(values, v => !OriginalSignal.Finite(v)))
            {
                throw new InvalidOperationException("NI sample count or values invalid");
            }

            return values;
        }

        public void Dispose()
        {
            if (!TaskCreated)
            {
                return;
            }

            IntPtr old = task;
            task = IntPtr.Zero;
            try
            {
                Native.Check(Native.DAQmxStopTask(old));
            }
            finally
            {
                Native.Check(Native.DAQmxClearTask(old));
            }
        }
    }

    public static class NiDigitalInput
    {
        public static bool ReadP1Line0()
        {
            Native.MatchBench();
            IntPtr task = IntPtr.Zero;
            bool started = false;
            try
            {
                Native.Check(Native.DAQmxCreateTask("", out task));
                Native.Check(Native.DAQmxCreateDIChan(task, "Dev1/port1/line0", "diagnostic_di", 0));
                Native.Check(Native.DAQmxStartTask(task));
                started = true;
                byte[] value = new byte[1];
                int read;
                int bytes;
                Native.Check(Native.DAQmxReadDigitalLines(task, 1, 2, 0, value, 1, out read, out bytes, IntPtr.Zero));
                if (read != 1 || bytes != 1)
                {
                    throw new InvalidOperationException("数字输入读取不完整");
                }

                return value[0] != 0;
            }
            finally
            {
                if (task != IntPtr.Zero)
                {
                    try
                    {
                        if (started)
                        {
                            Native.Check(Native.DAQmxStopTask(task));
                        }
                    }
                    finally
                    {
                        Native.Check(Native.DAQmxClearTask(task));
                    }
                }
            }
        }
    }

    public sealed class NiDigitalOutputs : IRelayOutput
    {
        readonly bool[] on = new bool[3];
        IntPtr task;
        public bool?[] LastCommanded { get; private set; }

        public NiDigitalOutputs(RelayConfiguration config)
        {
            config.Validate();
            for (int i = 0; i < 3; i++)
            {
                on[i] = config.OnLevels[i].Value;
            }

            LastCommanded = new bool?[3];
        }

        public void Start()
        {
            if (task != IntPtr.Zero)
            {
                throw new InvalidOperationException("Outputs already connected");
            }

            Native.MatchBench();
            Native.Check(Native.DAQmxCreateTask("", out task));
            try
            {
                for (int i = 0; i < 3; i++)
                {
                    Native.Check(Native.DAQmxCreateDOChan(task, "Dev1/port0/line" + i, "relay" + i, 0));
                }

                Native.Check(Native.DAQmxStartTask(task));
                Write(new bool[] { false, false, false });
            }
            catch
            {
                try
                {
                    Dispose();
                }
                catch
                {
                }

                throw;
            }
        }

        // 按每路确认的有效电平，把投入或断开转换为驱动字节。
        public void Write(bool[] logical)
        {
            if (task == IntPtr.Zero || logical == null || logical.Length != 3)
            {
                throw new InvalidOperationException("Three connected output channels required");
            }

            byte[] raw = new byte[3];
            for (int i = 0; i < 3; i++)
            {
                raw[i] = (byte)((logical[i] ? on[i] : !on[i]) ? 1 : 0);
            }

            try
            {
                int written;
                Native.Check(Native.DAQmxWriteDigitalLines(task, 1, 0, 5, 0, raw, out written, IntPtr.Zero));
                if (written != 1)
                {
                    throw new InvalidOperationException("Incomplete NI output write");
                }

                LastCommanded = new bool?[]
                {
                    logical[0],
                    logical[1],
                    logical[2]
                };
            }
            catch
            {
                LastCommanded = new bool?[3];
                throw;
            }
        }

        public void Dispose()
        {
            if (task == IntPtr.Zero)
            {
                return;
            }

            try
            {
                Write(new bool[] { false, false, false });
            }
            finally
            {
                IntPtr old = task;
                task = IntPtr.Zero;
                Native.Check(Native.DAQmxClearTask(old));
            }
        }
    }
}
