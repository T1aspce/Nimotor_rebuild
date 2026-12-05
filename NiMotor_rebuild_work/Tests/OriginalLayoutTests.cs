using System;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Windows.Forms;
using System.Windows.Forms.DataVisualization.Charting;
using NiMotor.Application;
using NiMotor.Core;
using NiMotor.Daq;
using NiMotor.Desktop;
using NiMotor.Persistence;
using NiMotor.WinForms;

internal static class OriginalLayoutTests
{
    static int count;
    static void Check(bool ok, string message)
    {
        if (!ok)
        {
            throw new Exception(message);
        }

        Console.WriteLine("PASS " + message);
        count++;
    }

    static Control Find(Control root, string name)
    {
        return root.Controls.Find(name, true).Single();
    }

    // 用真实窗体检查位置、尺寸和未提交输入在刷新时是否保留。
    [STAThread]
    static int Main()
    {
        string root = Path.Combine(
            AppDomain.CurrentDomain.BaseDirectory,
            "test_tmp",
            "layout_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        try
        {
            using (var c = new ExperimentController(
                root,
                new DesktopFiles(root),
                cfg => new NiAnalogInput(cfg),
                cfg => new NiDigitalOutputs(cfg),
                (p, cfg, s) => new CsvSessionStore(p, cfg, s)))
            using (var form = new MainForm(c, root)
            {
                SuppressDialogs = true
            }
            )
            {
                Check(
                    form.Controls.Find("ExperimentStage", true).Length == 1,
                    "original experiment stage panel is present in main view");
                form.Show();
                System.Windows.Forms.Application.DoEvents();
                var wave = Find(form, "WaveformView");
                var motor = Find(form, "MotorOn");
                var impact = Find(form, "ImpactOn");
                var periodic = Find(form, "PeriodicOn");
                Check(
                    wave.PointToScreen(System.Drawing.Point.Empty)
                        .X < motor.PointToScreen(System.Drawing.Point.Empty).X,
                    "waveform remains left of original relay panels");
                Check(
                    motor.PointToScreen(System.Drawing.Point.Empty)
                        .Y < impact.PointToScreen(System.Drawing.Point.Empty).Y
                        && impact.PointToScreen(System.Drawing.Point.Empty).Y
                            < periodic.PointToScreen(System.Drawing.Point.Empty).Y,
                    "relay panels retain motor crank then engine order");
                Check(
                    new string[] { "FlywheelRecordPanel", "SignalFilterPanel", "SamplingRate", "ChannelRanges" }
                        .All(n => form.Controls.Find(n, true).Length == 1),
                    "record filter rate and display bounds remain directly accessible");
                var chart = (Chart)typeof(WaveformChartPanel)
                    .GetField("chart", BindingFlags.Instance | BindingFlags.NonPublic)
                    .GetValue(form.Waveform);
                Check(
                    chart.Series.First(s => s.Name.Contains("转矩")).ChartArea == "area0"
                        && chart.Series.First(s => s.Name.Contains("转速")).ChartArea == "area1",
                    "original chart order has torque/load above speed/position");
                var title = Find(form, "ExperimentTitle");
                Console.WriteLine("TITLE_BOUNDS=" + title.Bounds + "; parent=" + title.Parent.ClientRectangle
                    + "; visible=" + title.Visible);
                Check(
                    title.Text == "飞轮调速特性参数实验系统"
                        && title.Visible
                        && title.Parent.ClientRectangle.IntersectsWith(title.Bounds),
                    "original experiment heading is retained and visible");
                var filter = Find(form, "SignalFilterPanel");
                var editors = filter.Controls.Cast<Control>().SelectMany(x => x.Controls.Cast<Control>())
                    .SelectMany(x => x.Controls.Cast<Control>()).OfType<TextBox>().ToArray();
                Check(
                    editors.Length == 3
                        && editors.All(x => x.PointToScreen(new System.Drawing.Point(x.Width, 0)).X
                            <= filter.PointToScreen(new System.Drawing.Point(filter.ClientSize.Width, 0)).X),
                    "filter numeric editors fit their visible panel");
                Check(
                    new string[] { "cycles", "transitionSeconds", "sampleRate" }.All(n =>
                        ((ComboBox)typeof(MainForm).GetField(n, BindingFlags.Instance | BindingFlags.NonPublic)
                            .GetValue(form)).SelectedItem != null),
                    "cycle duration and sample rate selections retain actual settings");
                var pending = (TextBox)typeof(MainForm)
                    .GetField("torqueDelta", BindingFlags.Instance | BindingFlags.NonPublic)
                    .GetValue(form);
                pending.Text = "12";
                pending.Modified = true;
                form.RefreshView();
                Check(pending.Text == "12", "periodic refresh preserves uncommitted parameter edits");
                form.Size = form.MinimumSize;
                System.Windows.Forms.Application.DoEvents();
                Check(
                    editors.All(x => x.PointToScreen(new System.Drawing.Point(x.Width, 0))
                        .X <= filter.PointToScreen(new System.Drawing.Point(filter.ClientSize.Width, 0)).X),
                    "filter editors remain visible at minimum supported window size");
                form.Hide();
            }

            Console.WriteLine("ORIGINAL_LAYOUT_TOTAL_PASS=" + count);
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
