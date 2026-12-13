using System;
using System.Threading.Tasks;

namespace NiMotor
{
    // 采样时间由每个点的间隔累加。中途切换采样率时保留下一点的时间，避免曲线跳回零。
    internal sealed class SampleClock
    {
        private double next;
        public void Reset()
        {
            next = 0;
        }
        public double[] Take(int count, double rate)
        {
            if (!(rate > 0) || double.IsInfinity(rate))
                throw new ArgumentOutOfRangeException("rate");
            double step = 1.0 / rate;
            var time = new double[count];
            for (int i = 0; i < count; i++)
            {
                time[i] = next;
                next += step;
            }
            return time;
        }
    }

    public sealed class Acquisition : IDisposable
    {
        public AnalogCard Card
        {
            get; private set;
        }
        public Acquisition(int rate, int terminal)
        {
            Card = new AnalogCard(rate, terminal);
        }
        public void Dispose()
        {
            Card.Dispose();
        }
        public double[][] ReadBlock(int speed, int torque, int window)
        {
            return ReadTimed(speed, torque, window).Values;
        }

        internal InputBatch ReadTimed(int speed, int torque, int window)
        {
            long start = System.Diagnostics.Stopwatch.GetTimestamp();
            var raw = Card.Read();
            long readEnd = System.Diagnostics.Stopwatch.GetTimestamp();
            return new InputBatch(ConvertBlock(raw, Card.ActualRate, speed, torque, window), start, readEnd);
        }

        // 驱动按通道连续存放数据。四段依次对应转速、转矩、负载和位置开关电压。
        public static double[][] ConvertBlock(double[] raw, double hz, int speed, int torque, int window)
        {
            if (raw == null || raw.Length == 0 || raw.Length % 4 != 0 || !(hz > 0) || double.IsInfinity(hz))
                throw new ArgumentException("四通道数据或频率无效。");
            int n = raw.Length / 4;
            var data = new[] { new double[n], new double[n], new double[n], new double[n] };
            for (int i = 0; i < n; i++)
            {
                data[0][i] = raw[i] * 250 - 500;
                data[1][i] = raw[n + i] * .75 - 4.5;
                data[2][i] = raw[2 * n + i] * 2.5 - 5;
                data[3][i] = raw[3 * n + i];
            }
            Filter(data[0], hz, speed, window);
            Filter(data[1], hz, torque, window);
            return data;
        }

        private static void Filter(double[] values, double hz, int threshold, int window)
        {
            // 阈值非正时同时跳过限幅和滑动平均。每批从首个采样点重新建立窗口。
            if (threshold <= 0)
                return;
            int width = Math.Max(1, Math.Min(60, window));
            var ring = new double[width];
            double sum = 0, previous = values[0], step = 2.0 * threshold / hz;
            for (int i = 0; i < values.Length; i++)
            {
                previous = Math.Max(previous - step, Math.Min(previous + step, values[i]));
                if (width == 1)
                {
                    values[i] = previous;
                    continue;
                }
                int slot = i % width;
                sum += previous - ring[slot];
                ring[slot] = previous;
                values[i] = sum / Math.Min(width, i + 1);
            }
        }
    }

    internal sealed class InputBatch
    {
        internal readonly double[][] Values;
        internal readonly long Start, ReadEnd, Converted;
        internal InputBatch(double[][] values, long start, long readEnd)
        {
            Values = values;
            Start = start;
            ReadEnd = readEnd;
            Converted = System.Diagnostics.Stopwatch.GetTimestamp();
        }
    }

    // 后台线程独占读卡操作。界面线程按批取出结果，再更新曲线和录制文件。
    internal sealed class InputQueue
    {
        private const int MaxPendingBatches = 8;
        private readonly System.Collections.Concurrent.ConcurrentQueue<InputBatch> pending = new System.Collections.Concurrent.ConcurrentQueue<InputBatch>();
        private readonly System.Threading.SemaphoreSlim signal = new System.Threading.SemaphoreSlim(0);
        private readonly Task worker;
        private volatile bool stopping;
        private Exception failure;
        private int received;
        internal Task Completion
        {
            get
            {
                return worker;
            }
        }
        internal int Received
        {
            get
            {
                return System.Threading.Volatile.Read(ref received);
            }
        }

        internal InputQueue(Func<InputBatch> read)
        {
            worker = Task.Run(() =>
            {
                try
                {
                    while (!stopping)
                    {
                        var values = read();
                        if (stopping)
                            break;
                        if (pending.Count >= MaxPendingBatches)
                            throw new InvalidOperationException("界面处理滞后，采集缓存已满。请检查录制数据。");
                        pending.Enqueue(values);
                        System.Threading.Interlocked.Increment(ref received);
                        signal.Release();
                    }
                }
                catch (Exception ex) { failure = ex; }
                finally { signal.Release(); }
            });
        }

        internal async Task<InputBatch> NextAsync()
        {
            await signal.WaitAsync().ConfigureAwait(false);
            InputBatch block;
            if (pending.TryDequeue(out block))
                return block;
            if (failure != null)
                System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(failure).Throw();
            return null;
        }

        internal void RequestStop()
        {
            stopping = true;
        }

        internal async Task StopAsync()
        {
            stopping = true;
            await worker.ConfigureAwait(false);
            signal.Dispose();
        }
    }
}
