using System;
using System.Globalization;
using System.IO;
using System.Text;

namespace NiMotor
{
    public sealed class Recording : IDisposable
    {
        private const int Capacity = 120000;
        private const int Channels = 4;
        private static readonly Encoding Gbk = Encoding.GetEncoding(936);
        private static readonly CultureInfo Invariant = CultureInfo.InvariantCulture;
        private readonly int targetSamples;
        private readonly StreamWriter writer;
        private readonly string destination;
        private readonly bool replacing;
        public string PartialPath
        {
            get; private set;
        }

        private bool disposed;
        private bool completed;

        public int Count
        {
            get; private set;
        }

        public Recording(string filePath, int targetSamples)
        {
            if (targetSamples <= 0 || targetSamples > Capacity)
                throw new ArgumentOutOfRangeException("targetSamples");

            this.targetSamples = targetSamples;
            destination = Path.GetFullPath(filePath);
            replacing = File.Exists(destination);
            PartialPath = destination + "." + Guid.NewGuid().ToString("N").Substring(0, 8) + ".partial";
            writer = new StreamWriter(new FileStream(PartialPath, FileMode.CreateNew, FileAccess.Write, FileShare.Read), Gbk);
            try
            {
                writer.NewLine = "\r\n";
                writer.WriteLine("序号,时间/秒,转速/rpm,转矩/Nm,负载/N,位置开关/5v");
                writer.Flush();
            }
            catch
            {
                writer.Dispose();
                throw;
            }
        }

        public bool Write(double[] time, double[][] physicalChannels)
        {
            if (completed)
                return true;
            if (disposed)
                throw new ObjectDisposedException("Recording");
            if (time == null)
                throw new ArgumentNullException("time");
            if (physicalChannels == null)
                throw new ArgumentNullException("physicalChannels");
            if (physicalChannels.Length != Channels)
                throw new ArgumentException("需要四路物理通道。", "physicalChannels");
            foreach (double[] channel in physicalChannels)
                if (channel == null || channel.Length < time.Length)
                    throw new ArgumentException("通道数据长度不足。", "physicalChannels");

            // 末批只写剩余点数，恰好达到 120000 点时也必须结束录制。
            int take = Math.Min(time.Length, targetSamples - Count);
            for (int i = 0; i < take; i++)
            {
                writer.Write(string.Format(Invariant, "{0},{1:F3},{2:F3},{3:F3},{4:F3},{5:F3}\r\n",
                    Count, time[i], physicalChannels[0][i], physicalChannels[1][i],
                    physicalChannels[2][i], physicalChannels[3][i]));
                Count++;
            }
            writer.Flush();
            if (Count < targetSamples)
                return false;

            try
            {
                WriteSummary("min");
                WriteSummary("max");
            }
            finally
            {
                Dispose();
            }
            // 数据和统计行全部写完后再替换目标文件，中断时保留已有文件。
            if (replacing && File.Exists(destination))
                File.Replace(PartialPath, destination, null);
            else
                File.Move(PartialPath, destination);
            completed = true;
            return true;
        }

        private void WriteSummary(string operation)
        {
            writer.WriteLine(string.Format(Invariant,
                "{0}:,={0}(B2:B{1}),={0}(C2:C{1}),={0}(D2:D{1}),={0}(E2:E{1})",
                operation, Count + 1));
        }

        public void Dispose()
        {
            if (disposed)
                return;
            disposed = true;
            writer.Dispose();
            if (Count == 0)
                File.Delete(PartialPath);
        }

        public static void Load(string filePath, out double[] time, out double[][] physicalChannels)
        {
            using (var reader = new StreamReader(filePath, Gbk))
            {
                // 按成功解析的行数确定回放长度，文件序号不参与数组下标计算。
                time = new double[Capacity];
                physicalChannels = new double[Channels][];
                for (int c = 0; c < Channels; c++)
                    physicalChannels[c] = new double[Capacity];

                reader.ReadLine();
                int count = 0;
                string line;
                while ((line = reader.ReadLine()) != null)
                {
                    if (line.StartsWith("min:") || line.StartsWith("max:"))
                        break;
                    string[] fields = line.Split(',');
                    int serial;
                    if (count == Capacity || fields.Length < 6 || !int.TryParse(fields[0], out serial))
                        throw new InvalidDataException("数据行无效或超过 120000 点。");
                    for (int col = 1; col <= Channels + 1; col++)
                    {
                        double value;
                        if (!double.TryParse(fields[col], NumberStyles.Float, Invariant, out value) ||
                            double.IsNaN(value) || double.IsInfinity(value))
                            throw new InvalidDataException("第 " + (count + 2) + " 行数据不完整。");
                        if (col == 1)
                            time[count] = value;
                        else
                            physicalChannels[col - 2][count] = value;
                    }
                    if (count > 0 && time[count] <= time[count - 1])
                        throw new InvalidDataException("时间列必须递增。");
                    count++;
                }
                if (count < 2)
                    throw new InvalidDataException("有效数据不足两点。");
                Array.Resize(ref time, count);
                for (int c = 0; c < Channels; c++)
                    Array.Resize(ref physicalChannels[c], count);
            }
        }
    }
}
