using System;
using System.IO;
using System.Linq;
using System.Collections.Generic;
using System.Windows.Forms;
using NiMotor.Application;
using NiMotor.Core;
using NiMotor.Daq;
using NiMotor.Desktop;
using NiMotor.Persistence;

internal static class HardwareOnlyTests
{
    static int count;
    static void Check(bool value, string name)
    {
        if (!value)
        {
            throw new Exception(name);
        }

        count++;
        Console.WriteLine("PASS " + name);
    }

    static IEnumerable<string> Texts(Control parent)
    {
        yield return parent.Text;
        foreach (Control c in parent.Controls)
        {
            foreach (string s in Texts(c))
            {
                yield return s;
            }
        }

        if (parent is MenuStrip)
        {
            foreach (ToolStripItem i in ((MenuStrip)parent).Items)
            {
                foreach (string s in MenuTexts(i))
                {
                    yield return s;
                }
            }
        }
    }

    static IEnumerable<string> MenuTexts(ToolStripItem item)
    {
        yield return item.Text;
        var menu = item as ToolStripDropDownItem;
        if (menu != null)
        {
            foreach (ToolStripItem c in menu.DropDownItems)
            {
                foreach (string s in MenuTexts(c))
                {
                    yield return s;
                }
            }
        }
    }

    // 用故障输入替身检查启动和连接失败时的行为。
    [STAThread]
    static int Main()
    {
        string root = Path.Combine(
            AppDomain.CurrentDomain.BaseDirectory,
            "test_tmp",
            "hardware_only_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        try
        {
            Check(
                typeof(ExperimentController).GetMethod("StartSimulation") == null,
                "deployed controller has no generated acquisition entry point");
            Check(
                typeof(ExperimentController).Assembly.GetTypes()
                    .All(t => t.Name.IndexOf("Simulat", StringComparison.OrdinalIgnoreCase) < 0),
                "application assembly contains no generated voltage source");
            Check(
                typeof(IRawVoltageSource).Assembly.GetType("NiMotor.Core.ISimulationCommands") == null,
                "core exposes no generated mechanism command interface");
            var ctor = typeof(ExperimentController).GetConstructors().Single();
            Check(ctor.GetParameters().Length == 5, "controller accepts exactly one acquisition backend factory");
            int reads = 0;
            int writes = 0;
            using (var c = (ExperimentController)ctor.Invoke(new object[]
            {
                root,
                new DesktopFiles(root),
                new Func<BenchConfiguration, IRawVoltageSource>(cfg =>
                {
                    reads++;
                    throw new IOException("NI device unavailable");
                }), new Func<RelayConfiguration, IRelayOutput>(cfg =>
                {
                    writes++;
                    throw new Exception("unexpected output");
                }),
                new Func<string, BenchConfiguration, string, IRawBlockStore>((p, cfg, s) =>
                    new CsvSessionStore(p, cfg, s))
            }))
            {
                using (var window = new MainForm(c, root)
                {
                    SuppressDialogs = true
                }
                )
                {
                    Check(
                        !Texts(window).Any(s => s.Contains("仿真") || s.Contains("模拟") || s.Contains("合成数据")),
                        "all production window and menu text excludes development modes");
                    Check(
                        c.Snapshot().SampleCount == 0
                            && c.Snapshot().ViewSamples.Count == 0
                            && reads == 0
                            && writes == 0,
                        "opening application provides empty plots and creates no data or outputs");
                    try
                    {
                        c.StartHardware();
                    }
                    catch (IOException)
                    {
                    }

                    var snapshot = c.Snapshot();
                    Check(
                        !snapshot.Running
                            && snapshot.LastError != null
                            && snapshot.SampleCount == 0
                            && snapshot.ViewSamples.Count == 0
                            && reads == 1
                            && writes == 0,
                        "unavailable NI hardware yields error and zero replacement data");
                    Check(
                        Directory.GetFiles(root, "*.csv", SearchOption.AllDirectories).Length == 0,
                        "failed device connection creates no fabricated session CSV");
                }
            }

            Console.WriteLine("HARDWARE_ONLY_TOTAL_PASS=" + count);
            return 0;
        }
        catch (Exception e)
        {
            Console.Error.WriteLine(e);
            return 1;
        }
        finally
        {
            if (Directory.Exists(root))
            {
                Directory.Delete(root, true);
            }
        }
    }
}
