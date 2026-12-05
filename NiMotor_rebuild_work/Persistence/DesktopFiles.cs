using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Web.Script.Serialization;
using NiMotor.Core;

namespace NiMotor.Persistence
{
    public sealed class DesktopFiles : IExperimentFiles
    {
        readonly string root;
        static readonly CultureInfo Invariant = CultureInfo.InvariantCulture;
        public DesktopFiles(string workspace)
        {
            root = Path.GetFullPath(workspace);
            Directory.CreateDirectory(root);
        }

        public static JavaScriptSerializer Json()
        {
            return new JavaScriptSerializer
            {
                MaxJsonLength = 50000000
            };
        }

        public string Inside(string path)
        {
            string result = Path.GetFullPath(Path.IsPathRooted(path) ? path : Path.Combine(root, path));
            if (!result.StartsWith(
                root.TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar,
                StringComparison.OrdinalIgnoreCase))
            {
                throw new ArgumentException("保存位置必须在本程序目录内");
            }

            string parent = Path.GetDirectoryName(result);
            while (parent != null && parent.Length > root.Length)
            {
                if (Directory.Exists(parent) && (File.GetAttributes(parent) & FileAttributes.ReparsePoint) != 0)
                {
                    throw new ArgumentException("不允许经目录链接写到工作目录之外");
                }

                parent = Path.GetDirectoryName(parent);
            }

            return result;
        }

        // 先写临时文件，再替换目标，减少写入中断留下半份配置的机会。
        public static void AtomicJson(string path, object value)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path));
            string temporary = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
            try
            {
                byte[] bytes = new UTF8Encoding(false).GetBytes(Json().Serialize(value));
                using (var file = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                {
                    file.Write(bytes, 0, bytes.Length);
                    file.Flush(true);
                }

                if (File.Exists(path))
                {
                    File.Replace(temporary, path, null);
                }
                else
                {
                    File.Move(temporary, path);
                }
            }
            finally
            {
                if (File.Exists(temporary))
                {
                    File.Delete(temporary);
                }
            }
        }

        public DesktopSettings LoadSettings()
        {
            string path = Path.Combine(root, "desktop_settings.json");
            if (!File.Exists(path))
            {
                return new DesktopSettings();
            }

            var value = Json().Deserialize<DesktopSettings>(File.ReadAllText(path, Encoding.UTF8));
            if (value == null)
            {
                throw new ArgumentException("设置文件为空");
            }

            value.Validate();
            return value;
        }

        public void SaveSettings(DesktopSettings settings)
        {
            settings.Validate();
            AtomicJson(Inside("desktop_settings.json"), settings);
        }

        public string MakeRecordingPath(DesktopSettings settings, string tag)
        {
            settings.Validate();
            DesktopSettings.ValidateName(tag);
            string directory = Inside(Path.Combine("Dat", settings.StudentId + "-" + settings.UserName, "记录"));
            Directory.CreateDirectory(directory);
            string name = settings.StudentId + "_" + settings.UserName + "_" + tag + "_"
                + DateTime.Now.ToString("MMdd-HHmm");
            string path = Path.Combine(directory, name + ".csv");
            if (File.Exists(path) || File.Exists(path + ".provenance.json"))
            {
                path = Path.Combine(
                    directory,
                    name + "_" + DateTime.Now.ToString("ssfff") + "_" + Guid.NewGuid().ToString("N")
                        .Substring(0, 5) + ".csv");
            }

            return path;
        }

        // 按原软件兼容的六列 CSV 输出，并附带记录来源。
        public void SaveRecording(
            string path,
            IList<Sample> samples,
            string source,
            DesktopSettings settings,
            string tag)
        {
            path = Inside(path);
            settings.Validate();
            if (samples == null || samples.Count == 0 || String.IsNullOrWhiteSpace(source))
            {
                throw new ArgumentException("没有可保存的数据或来源");
            }

            RequireSupportedSource(source);
            if (samples.Any(s => s.Source != source))
            {
                throw new ArgumentException("记录中的数据来源不一致");
            }

            if (File.Exists(path) || File.Exists(path + ".provenance.json"))
            {
                throw new IOException("不覆盖已有实验记录");
            }

            Directory.CreateDirectory(Path.GetDirectoryName(path));
            string temporary = path + ".tmp";
            try
            {
                using (var stream = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                using (var writer = new StreamWriter(stream, Encoding.GetEncoding(936)))
                {
                    writer.Write("序号,时间/秒,转速/rpm,转矩/Nm,负载/N,位置开关/5v\r\n");
                    for (int i = 0; i < samples.Count; i++)
                    {
                        Sample s = samples[i];
                        double[] row =
                        {
                            s.Time,
                            s.Rpm,
                            s.Torque,
                            s.Force,
                            s.Position
                        };
                        if (Array.Exists(row, v => !OriginalSignal.Finite(v)))
                        {
                            throw new ArgumentException("不能保存无效数据");
                        }

                        writer.Write(i.ToString(Invariant) + ","
                            + String.Join(",", row.Select(v => v.ToString("F3", Invariant))) + "\r\n");
                    }

                    int last = samples.Count + 1;
                    foreach (string op in new string[]
                    {
                        "min",
                        "max"
                    }
                    )
                    {
                        writer.Write(op + ":,"
                            + String.Join(",", new string[] { "B", "C", "D", "E" }
                                .Select(c => "=" + op + "(" + c + "2:" + c + last + ")"))
                            + "\r\n");
                    }

                    writer.Flush();
                    stream.Flush(true);
                }

                byte[] bytes = File.ReadAllBytes(temporary);
                string hash;
                using (var sha = SHA256.Create())
                {
                    hash = BitConverter.ToString(sha.ComputeHash(bytes)).Replace("-", "").ToLowerInvariant();
                }

                var publicSettings = settings.Clone();
                publicSettings.TeacherHash = null;
                publicSettings.TeacherSalt = null;
                AtomicJson(path + ".provenance.json", new
                {
                    format = "NiMotor-original-six-column",
                    source = source,
                    data_authenticity = source == "hardware-raw-voltage" ? "hardware-acquisition" : "imported-record",
                    calibration_verified = false,
                    calibration_confirmed_by_operator = settings.CalibrationConfirmed,
                    sample_count = samples.Count,
                    sample_rate = settings.SampleRate,
                    terminal_mode = ((TerminalMode)settings.TerminalModeValue).ToString(),
                    tag = tag,
                    encoding = "gbk",
                    csv_sha256 = hash,
                    settings = publicSettings,
                    event_window_note = "Window begins at next completed acquisition block; "
                        + "command host time is in events.csv, not hardware-synchronized"
                });
                File.Move(temporary, path);
            }
            finally
            {
                if (File.Exists(temporary))
                {
                    File.Delete(temporary);
                }
            }
        }

        static double Number(string text)
        {
            double value;
            if (!Double.TryParse(text, NumberStyles.Float, Invariant, out value) || !OriginalSignal.Finite(value))
            {
                throw new ArgumentException("CSV包含非数值、NaN或无穷值");
            }

            return value;
        }

        static void RequireSupportedSource(string source)
        {
            if (source != "hardware-raw-voltage"
                && source != "imported-raw-voltage-unverified"
                && source != "imported-original-csv")
            {
                throw new ArgumentException("不支持该实验记录的数据来源");
            }
        }

        // 支持原始电压和历史测量值两种输入，保留导入来源。
        public ReplayData LoadCsv(string path, DesktopSettings settings)
        {
            if (new FileInfo(path).Length > 512L * 1024 * 1024)
            {
                throw new ArgumentException("CSV超过512MiB，请分段读取");
            }

            var rows = new List<double[]>();
            bool raw = false;
            int columns = 0;
            int lineNumber = 0;
            long? previousIndex = null;
            using (var reader = new StreamReader(path, Encoding.GetEncoding(936), true))
            {
                string line;
                while ((line = reader.ReadLine()) != null)
                {
                    lineNumber++;
                    if (String.IsNullOrWhiteSpace(line))
                    {
                        continue;
                    }

                    if (line.Contains("ai0_v") && line.Contains("sample_index"))
                    {
                        raw = true;
                        continue;
                    }

                    string[] parts = line.Split(',');
                    long index;
                    if (parts.Length == 0 || !Int64.TryParse(parts[0], NumberStyles.Integer, Invariant, out index))
                    {
                        if (lineNumber == 1 || line.StartsWith("min:") || line.StartsWith("max:"))
                        {
                            continue;
                        }

                        throw new ArgumentException("CSV第" + lineNumber + "行不是有效数据，未静默跳过");
                    }

                    if (previousIndex.HasValue && index != previousIndex.Value + 1)
                    {
                        throw new ArgumentException("CSV行序号不连续，第" + lineNumber + "行");
                    }

                    previousIndex = index;
                    if (index < 0 || (parts.Length != 5 && parts.Length != 6) || (raw && parts.Length != 6))
                    {
                        throw new ArgumentException("CSV数据列数错误");
                    }

                    if (columns != 0 && columns != parts.Length)
                    {
                        throw new ArgumentException("CSV数据列数不一致");
                    }

                    columns = parts.Length;
                    double[] values = new double[parts.Length - 1];
                    for (int i = 1; i < parts.Length; i++)
                    {
                        values[i - 1] = Number(parts[i]);
                    }

                    if (rows.Count > 0 && values[0] < rows[rows.Count - 1][0])
                    {
                        throw new ArgumentException("CSV时间倒退");
                    }

                    rows.Add(values);
                    if (rows.Count > 2000000)
                    {
                        throw new ArgumentException("CSV记录过多，请分段读取");
                    }
                }
            }

            if (rows.Count == 0)
            {
                throw new ArgumentException("CSV没有有效记录");
            }

            var samples = new List<Sample>(rows.Count);
            string source = raw ? "imported-raw-voltage-unverified" : "imported-original-csv";
            string provenance = path + ".provenance.json";
            if (File.Exists(provenance))
            {
                var meta = Json().Deserialize<Dictionary<string, object>>(File.ReadAllText(provenance, Encoding.UTF8));
                object expected;
                object origin;
                if (meta == null || !meta.TryGetValue("csv_sha256", out expected))
                {
                    throw new ArgumentException("记录来源文件缺少CSV校验值");
                }

                string actual;
                using (var sha = SHA256.Create())
                using (var file = File.OpenRead(path))
                {
                    actual = BitConverter.ToString(sha.ComputeHash(file)).Replace("-", "").ToLowerInvariant();
                }

                if (!String.Equals(actual, Convert.ToString(expected), StringComparison.OrdinalIgnoreCase))
                {
                    throw new ArgumentException("CSV已改变，与来源文件的SHA256不符");
                }

                if (!meta.TryGetValue("source", out origin))
                {
                    throw new ArgumentException("实验记录缺少来源信息");
                }

                RequireSupportedSource(Convert.ToString(origin));
                object authenticity;
                if (meta.TryGetValue("data_authenticity", out authenticity)
                    && Array.IndexOf(
                        new string[] { "hardware-acquisition", "imported-record", "unverified" },
                        Convert.ToString(authenticity)) < 0)
                {
                    throw new ArgumentException("不支持该实验记录的数据来源");
                }
            }

            if (raw)
            {
                int rate = settings.SampleRate;
                if (rows.Count > 1 && rows[1][0] > rows[0][0])
                {
                    double estimate = 1 / (rows[1][0] - rows[0][0]);
                    if (estimate < 1 || estimate > 20000)
                    {
                        throw new ArgumentException("原始CSV时间间隔无效");
                    }

                    rate = (int)Math.Round(estimate);
                }

                for (int i = 1; i < rows.Count; i++)
                {
                    if (Math.Abs(rows[i][0] - rows[i - 1][0] - 1.0 / rate) > Math.Max(1e-7, .01 / rate))
                    {
                        throw new ArgumentException("原始CSV采样时间间隔不连续，未补造样本");
                    }
                }

                var processor = new OriginalSignal(
                    rate,
                    settings.SpeedDelta,
                    settings.TorqueDelta,
                    settings.Window,
                    rows[0][0],
                    settings.Gains,
                    settings.Offsets);
                for (int start = 0; start < rows.Count; start += rate)
                {
                    int n = Math.Min(rate, rows.Count - start);
                    double[] grouped = new double[4 * n];
                    for (int c = 0; c < 4; c++)
                    {
                        for (int j = 0; j < n; j++)
                        {
                            grouped[c * n + j] = rows[start + j][c + 1];
                        }
                    }

                    samples.AddRange(processor.Process(grouped, n, source));
                }
            }
            else
            {
                foreach (double[] row in rows)
                {
                    samples.Add(new Sample(row[0], row[1], row[2], row[3], row.Length == 5 ? row[4] : 0, source));
                }
            }

            return new ReplayData
            {
                Samples = samples,
                Source = source,
                Path = Path.GetFullPath(path),
                PositionAvailable = raw || columns == 6
            };
        }

        // 先校验原版文件长度、标记和 CRC，再读取已识别字段。
        public DesktopSettings ImportOriginalIni(string path, DesktopSettings settings)
        {
            byte[] bytes = File.ReadAllBytes(path);
            if (bytes.Length != 8192
                || Encoding.ASCII.GetString(bytes, 0xe0, 4) != "iLRJ"
                || Encoding.ASCII.GetString(bytes, 0x1fc, 4) != "iLRJ"
                || BitConverter.ToUInt32(bytes, 0xe8) != 8192
                || BitConverter.ToUInt32(bytes, 0xec) != 512
                || BitConverter.ToUInt32(bytes, 0xf0) != Crc32.Compute(bytes, 0, 0xf0)
                || BitConverter.ToUInt32(bytes, 0xf4) != Crc32.Compute(bytes, 0x200, bytes.Length - 0x200))
            {
                throw new ArgumentException("原INI格式或CRC错误，未套用默认值");
            }

            uint mode = BitConverter.ToUInt32(bytes, 0xc8c);
            if (mode > 2)
            {
                throw new ArgumentException("原INI接线枚举无效");
            }

            var result = settings.Clone();
            result.TerminalModeValue = (int)new TerminalMode[]
            {
                TerminalMode.Default,
                TerminalMode.Rse,
                TerminalMode.Differential
            }[mode];
            result.SaveStartStop = bytes[0xc46] != 0;
            result.FlywheelCycles = (int)BitConverter.ToUInt32(bytes, 0xc90);
            result.RecordSeconds = (int)BitConverter.ToUInt32(bytes, 0xc94);
            result.Validate();
            return result;
        }
    }
}
