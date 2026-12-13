using System;
using System.Runtime.InteropServices;
using System.Text;
using System.Collections.Generic;

namespace NiMotor
{
    public sealed class AnalogCard : IDisposable
    {
        internal const int DefaultTerminal = -1, SingleEnded = 10083, Differential = 10106;
        private const int Rising = 10280, Continuous = 10123, Volts = 10348;
        private const int GroupByChannel = 0;
        private readonly object gate = new object();
        private readonly int terminal;
        private IntPtr task;
        private int rate;
        private bool running, disposed;

        public string Name
        {
            get; private set;
        }
        public uint Serial
        {
            get; private set;
        }
        public bool Simulated
        {
            get; private set;
        }
        public bool Running
        {
            get
            {
                return running;
            }
        }
        public double ActualRate
        {
            get; private set;
        }

        public AnalogCard(int rate, int terminal)
        {
            ValidateRate(rate);
            this.terminal = terminal;
            this.rate = rate;
        }

        private static void ValidateRate(int rate)
        {
            if (rate <= 0 || rate > int.MaxValue / 4)
                throw new ArgumentOutOfRangeException("rate");
        }

        private static bool Is6001(string name)
        {
            StringBuilder product = new StringBuilder(256);
            Check(DAQmxGetDevProductType(name, product, (uint)product.Capacity));
            string model = product.ToString().Trim();
            return model.Equals("USB-6001", StringComparison.OrdinalIgnoreCase) ||
                   model.Equals("NI USB-6001", StringComparison.OrdinalIgnoreCase);
        }

        private void SelectDevice()
        {
            int size = DAQmxGetSysDevNames(null, 0);
            Check(size);
            StringBuilder devices = new StringBuilder(Math.Max(1, size + 1));
            Check(DAQmxGetSysDevNames(devices, (uint)devices.Capacity));
            OpenFirstAvailable(devices.ToString(), Identify, (name, simulated) =>
            {
                uint serial;
                Check(DAQmxGetDevSerialNum(name, out serial));
                Name = name;
                Serial = serial;
                Simulated = simulated;
                Configure(rate, true);
            });
        }

        internal enum DeviceKind
        {
            Other, Physical, Simulated
        }

        private static DeviceKind Identify(string name)
        {
            if (!Is6001(name))
                return DeviceKind.Other;
            uint simulated;
            Check(DAQmxGetDevIsSimulated(name, out simulated));
            return simulated == 0 ? DeviceKind.Physical : DeviceKind.Simulated;
        }

        // 拔卡后驱动可能仍保留别名，因此必须实际启动任务才能确认设备可用。
        internal static void OpenFirstAvailable(string names, Func<string, DeviceKind> identify,
            Action<string, bool> open)
        {
            var simulations = new List<string>();
            var failures = new List<string>();
            foreach (string entry in names.Split(','))
            {
                string name = entry.Trim();
                if (name.Length == 0)
                    continue;
                try
                {
                    DeviceKind kind = identify(name);
                    if (kind == DeviceKind.Other)
                        continue;
                    if (kind == DeviceKind.Simulated)
                    {
                        simulations.Add(name);
                        continue;
                    }
                    open(name, false);
                    return;
                }
                catch (InvalidOperationException ex) { failures.Add(name + ": " + ex.Message); }
            }
            // 已发现设备故障时保留错误，防止模拟设备的成功结果掩盖实卡故障。
            if (failures.Count == 0)
            {
                foreach (string name in simulations)
                {
                    try
                    {
                        open(name, true);
                        return;
                    }
                    catch (InvalidOperationException ex) { failures.Add(name + ": " + ex.Message); }
                }
            }
            if (failures.Count == 0)
                throw new InvalidOperationException("未找到 USB-6001 采集卡。");
            throw new InvalidOperationException("无法启动 USB-6001：" + string.Join("；", failures));
        }

        internal sealed class Identity
        {
            internal readonly string Name;
            internal readonly uint Serial;
            internal readonly bool Simulated;
            internal Identity(string name, uint serial, bool simulated)
            {
                Name = name;
                Serial = serial;
                Simulated = simulated;
            }

            internal bool Matches(uint serial, bool simulated, bool supported)
            {
                return supported && serial == Serial && simulated == Simulated;
            }
        }

        internal Identity CurrentIdentity
        {
            get
            {
                return new Identity(Name, Serial, Simulated);
            }
        }

        private void VerifyDevice()
        {
            uint serial, simulated;
            Check(DAQmxGetDevSerialNum(Name, out serial));
            Check(DAQmxGetDevIsSimulated(Name, out simulated));
            if (!CurrentIdentity.Matches(serial, simulated != 0, Is6001(Name)))
                throw new InvalidOperationException(Name + " 的设备身份已改变，已停止采集。");
        }

        private void Configure(int requested, bool restart)
        {
            VerifyDevice();
            ReleaseTask();
            try
            {
                Check(DAQmxCreateTask("", out task));
                Check(DAQmxCreateAIVoltageChan(task, Name + "/ai0:3", "", terminal,
                                              0.0, 10.0, Volts, null));
                Check(DAQmxCfgSampClkTiming(task, "OnboardClock", requested, Rising, Continuous, 2UL * (ulong)requested));
                double actual;
                Check(DAQmxGetSampClkRate(task, out actual));
                ActualRate = actual;
                rate = requested;
                if (restart)
                    StartCore();
            }
            catch
            {
                if (task != IntPtr.Zero)
                    DAQmxClearTask(task);
                task = IntPtr.Zero;
                ActualRate = 0;
                throw;
            }
        }

        private void StartCore()
        {
            VerifyDevice();
            Check(DAQmxStartTask(task));
            running = true;
        }

        public void Start()
        {
            Start(null);
        }

        internal void Start(Identity selected)
        {
            lock (gate)
            {
                EnsureAlive();
                if (running)
                    return;
                if (selected == null)
                    SelectDevice();
                else
                {
                    // 切换采样率时沿用原设备，建任务及启动前均核对身份。
                    Name = selected.Name;
                    Serial = selected.Serial;
                    Simulated = selected.Simulated;
                    Configure(rate, true);
                }
            }
        }

        public double[] Read()
        {
            lock (gate)
            {
                EnsureAlive();
                if (!running)
                    throw new InvalidOperationException("请先启动采集。");
                // 每通道读取一批，按 AI0 至 AI3 顺序分段存储。
                double[] data = new double[4 * rate];
                int count;
                Check(DAQmxReadAnalogF64(task, rate, 10.0, GroupByChannel, data,
                                         (uint)data.Length, out count, IntPtr.Zero));
                if (count != rate)
                    throw new InvalidOperationException("每通道应读取 " + rate + " 点，实际读取 " + count + " 点。");
                return data;
            }
        }

        public void ChangeRate(int rate)
        {
            lock (gate)
            {
                EnsureAlive();
                ValidateRate(rate);
                if (!running)
                    this.rate = rate;
                else if (rate != this.rate)
                    Configure(rate, true);
            }
        }

        private void EnsureAlive()
        {
            if (disposed)
                throw new ObjectDisposedException("AnalogCard");
        }

        private void ReleaseTask()
        {
            if (task == IntPtr.Zero)
                return;
            IntPtr old = task;
            task = IntPtr.Zero;
            running = false;
            ActualRate = 0;
            // 清除任务也会停止正在运行的采集。
            Check(DAQmxClearTask(old));
        }

        public void Dispose()
        {
            lock (gate)
            {
                if (disposed)
                    return;
                disposed = true;
                ReleaseTask();
            }
        }

        private static void Check(int status)
        {
            if (status >= 0)
                return;
            StringBuilder text = new StringBuilder(4096);
            DAQmxGetExtendedErrorInfo(text, (uint)text.Capacity);
            throw new InvalidOperationException("NI-DAQmx (" + status + "): " + text);
        }

        private const string Driver = "nicaiu.dll";
        [DllImport(Driver, ExactSpelling = true, CharSet = CharSet.Ansi)]
        private static extern int DAQmxGetSysDevNames(StringBuilder names, uint size);
        [DllImport(Driver, ExactSpelling = true, CharSet = CharSet.Ansi)]
        private static extern int DAQmxGetDevProductType(string name, StringBuilder product, uint size);
        [DllImport(Driver, ExactSpelling = true, CharSet = CharSet.Ansi)]
        private static extern int DAQmxGetDevIsSimulated(string name, out uint simulated);
        [DllImport(Driver, ExactSpelling = true, CharSet = CharSet.Ansi)]
        private static extern int DAQmxGetDevSerialNum(string name, out uint serial);
        [DllImport(Driver, ExactSpelling = true, CharSet = CharSet.Ansi)]
        private static extern int DAQmxCreateTask(string name, out IntPtr task);
        [DllImport(Driver, ExactSpelling = true, CharSet = CharSet.Ansi)]
        private static extern int DAQmxCreateAIVoltageChan(IntPtr task, string channels, string name,
            int terminal, double min, double max, int units, string scale);
        [DllImport(Driver, ExactSpelling = true, CharSet = CharSet.Ansi)]
        private static extern int DAQmxCfgSampClkTiming(IntPtr task, string source, double rate,
            int edge, int mode, ulong samplesPerChannel);
        [DllImport(Driver, ExactSpelling = true, CharSet = CharSet.Ansi)]
        private static extern int DAQmxGetSampClkRate(IntPtr task, out double rate);
        [DllImport(Driver, ExactSpelling = true, CharSet = CharSet.Ansi)]
        private static extern int DAQmxStartTask(IntPtr task);
        [DllImport(Driver, ExactSpelling = true, CharSet = CharSet.Ansi)]
        private static extern int DAQmxReadAnalogF64(IntPtr task, int samplesPerChannel, double timeout,
            int layout, [Out] double[] data, uint size, out int count, IntPtr reserved);
        [DllImport(Driver, ExactSpelling = true, CharSet = CharSet.Ansi)]
        private static extern int DAQmxClearTask(IntPtr task);
        [DllImport(Driver, ExactSpelling = true, CharSet = CharSet.Ansi)]
        private static extern int DAQmxGetExtendedErrorInfo(StringBuilder text, uint size);
    }
}
