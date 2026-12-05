using System;
using System.IO;
using System.Linq;
using NiMotor.Core;
using NiMotor.Persistence;

internal static class FieldDataTests
{
    // 通过真实记录文件检查离线导入、回放和来源标记。
    static int Main(string[] args)
    {
        try
        {
            if (args.Length < 2)
            {
                throw new ArgumentException("provide output JSON and raw CSV paths");
            }

            var files = new DesktopFiles(Path.GetDirectoryName(Path.GetFullPath(args[0])));
            var settings = new DesktopSettings();
            var results = args.Skip(1).Select(path =>
            {
                var data = files.LoadCsv(path, settings);
                if (data.Samples.Count != 60000)
                {
                    throw new Exception("Expected exactly 60000 real captured samples: " + path);
                }

                if (!data.Samples.All(s => s.Source == "imported-raw-voltage-unverified" && !s.CalibrationVerified))
                {
                    throw new Exception("Captured replay provenance changed");
                }

                if (Math.Abs(data.Samples.Last().Time - 59.999) > 1e-6)
                {
                    throw new Exception("Captured replay sample clock changed");
                }

                return new
                {
                    path = Path.GetFullPath(path),
                    rows = data.Samples.Count,
                    source = data.Source,
                    last_time_s = data.Samples.Last().Time,
                    rpm_mean = data.Samples.Average(x => x.Rpm),
                    torque_mean = data.Samples.Average(x => x.Torque),
                    force_mean = data.Samples.Average(x => x.Force),
                    position_mean = data.Samples.Average(x => x.Position),
                    calibration_verified = false
                };
            }).ToArray();
            DesktopFiles.AtomicJson(Path.GetFullPath(args[0]), results);
            Console.WriteLine("FIELD_REPLAY_PASS=" + results.Length + "; samples=" + results.Sum(x => x.rows));
            return 0;
        }
        catch (Exception e)
        {
            Console.Error.WriteLine(e);
            return 1;
        }
    }
}
