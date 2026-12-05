using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Runtime.Serialization;
using System.Runtime.Serialization.Json;
using System.Text;
using NiMotor.Core;

namespace NiMotor.Persistence
{
    public sealed class ProcessingSegment
    {
        public long StartSample;
        public double[] Gains;
        public double[] Offsets;
        public double SpeedDelta;
        public double TorqueDelta;
        public int Window;
    }

    [DataContract]
    internal sealed class SessionMetadata
    {
        [DataMember(Name = "source")]
        public string Source;
        [DataMember(Name = "status")]
        public string Status = "ready";
        [DataMember(Name = "sample_count")]
        public long Count;
        [DataMember(Name = "processed_count")]
        public long ProcessedCount;
        [DataMember(Name = "sample_rate")]
        public int Rate;
        [DataMember(Name = "requested_terminal_mode")]
        public string Mode;
        [DataMember(Name = "calibration_verified")]
        public bool Calibrated;
        [DataMember(Name = "physical_wiring_verified_by_software")]
        public bool Wiring;
        [DataMember(Name = "digital_outputs_written_by_store")]
        public bool OutputsWritten;
        [DataMember(Name = "error")]
        public string Error;
        [DataMember(Name = "time_basis")]
        public string TimeBasis = "sample_index / configured_rate; not an independent hardware timestamp";
        [DataMember(Name = "connection")]
        public ConnectionDiagnostics Diagnostics;
        [DataMember(Name = "gains")]
        public double[] Gains;
        [DataMember(Name = "offsets")]
        public double[] Offsets;
        [DataMember(Name = "calibration_confirmed_by_operator")]
        public bool OperatorCalibration;
        [DataMember(Name = "events_time_basis")]
        public string EventsTimeBasis = "host UTC and Stopwatch ticks; not hardware synchronized";
        [DataMember(Name = "command_event_count")]
        public int Events;
        [DataMember(Name = "processing_segments")]
        public List<ProcessingSegment> Segments = new List<ProcessingSegment>();
    }

    public sealed class CsvSessionStore : IRawBlockStore, ISessionDiagnostics, ICommandJournal, IProcessingJournal
    {
        readonly object gate = new object();
        readonly FileStream rawFile;
        readonly FileStream processedFile;
        readonly StreamWriter raw;
        readonly StreamWriter processed;
        readonly StreamWriter events;
        readonly SessionMetadata meta;
        bool finished;
        bool disposed;
        public string DirectoryPath { get; private set; }

        static readonly CultureInfo Culture = CultureInfo.InvariantCulture;
        public CsvSessionStore(string root, BenchConfiguration config, string source)
        {
            config.Validate();
            if (String.IsNullOrWhiteSpace(source))
            {
                throw new ArgumentException("Source required");
            }

            DirectoryPath = Path.Combine(
                Path.GetFullPath(root),
                DateTime.Now.ToString("yyyyMMdd_HHmmss_") + Guid.NewGuid().ToString("N").Substring(0, 8));
            Directory.CreateDirectory(DirectoryPath);
            meta = new SessionMetadata
            {
                Source = source,
                Rate = config.SampleRate,
                Mode = config.TerminalMode.ToString(),
                Calibrated = false,
                Wiring = false,
                OutputsWritten = false,
                Gains = (double[])config.Gains.Clone(),
                Offsets = (double[])config.Offsets.Clone(),
                OperatorCalibration = config.CalibrationConfirmedByOperator
            };
            try
            {
                rawFile = new FileStream(
                    Path.Combine(DirectoryPath, "raw_voltage.csv"),
                    FileMode.CreateNew,
                    FileAccess.Write,
                    FileShare.Read);
                processedFile = new FileStream(
                    Path.Combine(DirectoryPath, "processed.csv"),
                    FileMode.CreateNew,
                    FileAccess.Write,
                    FileShare.Read);
                raw = new StreamWriter(rawFile, new UTF8Encoding(true));
                processed = new StreamWriter(processedFile, Encoding.GetEncoding(936));
                events = new StreamWriter(
                    new FileStream(
                        Path.Combine(DirectoryPath, "events.csv"),
                        FileMode.CreateNew,
                        FileAccess.Write,
                        FileShare.Read),
                    new UTF8Encoding(true));
                events.WriteLine("utc,host_stopwatch_ticks,committed_raw_count,action,detail");
                events.Flush();
                raw.WriteLine("sample_index,time_s,ai0_v,ai1_v,ai2_v,ai3_v");
                processed.WriteLine("序号,时间(s),转速(rpm),转矩(Nm),阻力(N),光电位置(V)");
                Flush();
                Persist();
            }
            catch
            {
                if (raw != null)
                {
                    raw.Dispose();
                }
                else if (rawFile != null)
                {
                    rawFile.Dispose();
                }

                if (processed != null)
                {
                    processed.Dispose();
                }
                else if (processedFile != null)
                {
                    processedFile.Dispose();
                }

                if (events != null)
                {
                    events.Dispose();
                }

                throw;
            }
        }

        public void SetDiagnostics(ConnectionDiagnostics diagnostics)
        {
            lock (gate)
            {
                meta.Diagnostics = diagnostics;
                Persist();
            }
        }

        // 记录处理参数从哪一个原始样本序号开始生效。
        public void ProcessingChanged(
            double[] gains,
            double[] offsets,
            double speedDelta,
            double torqueDelta,
            int window)
        {
            lock (gate)
            {
                meta.Segments.Add(new ProcessingSegment
                {
                    StartSample = meta.Count,
                    Gains = (double[])gains.Clone(),
                    Offsets = (double[])offsets.Clone(),
                    SpeedDelta = speedDelta,
                    TorqueDelta = torqueDelta,
                    Window = window
                });
                Persist();
            }
        }

        static string Cell(string text)
        {
            return "\"" + (text ?? "").Replace("\"", "\"\"").Replace("\r", " ").Replace("\n", " ") + "\"";
        }

        public void WriteEvent(string action, string detail)
        {
            lock (gate)
            {
                if (finished || disposed)
                {
                    return;
                }

                events.WriteLine(DateTime.UtcNow.ToString("o", Culture) + ","
                    + System.Diagnostics.Stopwatch.GetTimestamp() + "," + meta.Count + "," + Cell(action) + ","
                        + Cell(detail));
                events.Flush();
                ((FileStream)events.BaseStream).Flush(true);
                meta.Events++;
            }
        }

        void Flush()
        {
            raw.Flush();
            processed.Flush();
            rawFile.Flush(true);
            processedFile.Flush(true);
        }

        void Persist()
        {
            string target = Path.Combine(DirectoryPath, "metadata.json");
            string temporary = target + ".tmp";
            using (var file = new FileStream(temporary, FileMode.Create, FileAccess.Write, FileShare.None))
            {
                new DataContractJsonSerializer(typeof(SessionMetadata)).WriteObject(file, meta);
                file.Flush(true);
            }

            if (File.Exists(target))
            {
                File.Replace(temporary, target, null);
            }
            else
            {
                File.Move(temporary, target);
            }
        }

        // 将按通道分组的缓冲写成逐采样时刻的四路电压记录。
        public void AppendRaw(double[] grouped, int n)
        {
            if (grouped == null
                || n < 0
                || grouped.Length != 4 * n
                || Array.Exists(grouped, v => !OriginalSignal.Finite(v)))
            {
                throw new ArgumentException("Invalid raw block");
            }

            lock (gate)
            {
                if (finished || disposed)
                {
                    throw new InvalidOperationException("Session closed");
                }

                for (int j = 0; j < n; j++)
                {
                    raw.WriteLine((meta.Count + j).ToString(Culture) + "," + ((meta.Count
                        + j) / (double)meta.Rate).ToString("R", Culture) + "," + grouped[j].ToString("R", Culture)
                            + "," + grouped[n + j].ToString("R", Culture) + "," + grouped[2 * n + j]
                                .ToString("R", Culture) + "," + grouped[3 * n + j].ToString("R", Culture));
                }

                Flush();
                meta.Count += n;
                meta.Status = "running";
                Persist();
            }
        }

        // 处理后 CSV 与原始电压 CSV 分开计数和写入。
        public void AppendProcessed(IList<Sample> samples)
        {
            lock (gate)
            {
                if (finished || disposed)
                {
                    throw new InvalidOperationException("Session closed");
                }

                foreach (var sample in samples)
                {
                    processed.WriteLine(meta.ProcessedCount.ToString(Culture) + ","
                        + sample.Time.ToString("F3", Culture) + "," + sample.Rpm.ToString("F3", Culture) + ","
                            + sample.Torque.ToString("F3", Culture) + "," + sample.Force.ToString("F3", Culture)
                                + "," + sample.Position.ToString("F3", Culture));
                    meta.ProcessedCount++;
                }

                Flush();
                Persist();
            }
        }

        public void Complete(Exception error)
        {
            lock (gate)
            {
                if (finished || disposed)
                {
                    return;
                }

                Flush();
                meta.Status = error == null ? "closed" : "error";
                meta.Error = error == null ? null : error.ToString();
                Persist();
                finished = true;
            }
        }

        public void Dispose()
        {
            lock (gate)
            {
                if (disposed)
                {
                    return;
                }

                try
                {
                    Complete(null);
                }
                finally
                {
                    disposed = true;
                    try
                    {
                        raw.Dispose();
                    }
                    finally
                    {
                        try
                        {
                            processed.Dispose();
                        }
                        finally
                        {
                            events.Dispose();
                        }
                    }
                }
            }
        }
    }
}
