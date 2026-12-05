using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Windows.Forms;
using NiMotor.Core;
using NiMotor.Application;
using NiMotor.Desktop;
using NiMotor.Persistence;

internal static class UiTests
{
    static int count;
    static void Check(bool value, string message)
    {
        if (!value)
        {
            throw new Exception(message);
        }

        Console.WriteLine("PASS " + message);
        count++;
    }

    // 等待后台操作的同时处理 WinForms 窗口消息。
    static void Wait(Func<bool> condition, int seconds = 8)
    {
        var end = DateTime.UtcNow.AddSeconds(seconds);
        while (DateTime.UtcNow < end)
        {
            System.Windows.Forms.Application.DoEvents();
            if (condition())
            {
                return;
            }

            Thread.Sleep(20);
        }

        throw new Exception("UI wait timeout");
    }

    static Control Find(Control parent, string name)
    {
        return parent.Controls.Find(name, true).Single();
    }

    static void Click(Control parent, string name)
    {
        var control = Find(parent, name);
        typeof(Control).GetMethod(
            "OnClick",
            System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)
                .Invoke(control, new object[] { EventArgs.Empty });
    }

    sealed class FastInput : IRawVoltageSource
    {
        public bool Closed;
        public string Source
        {
            get
            {
                return "hardware-raw-voltage";
            }
        }

        public void Start()
        {
        }

        public double[] ReadGrouped(int n)
        {
            Thread.Sleep(70);
            double[] data = new double[n * 4];
            for (int j = 0; j < n; j++)
            {
                data[j] = 1.9673975646;
                data[n + j] = 6.2165447015;
                data[2 * n + j] = 2.0188277385;
                data[3 * n + j] = 5.0536894395;
            }

            return data;
        }

        public void Dispose()
        {
            Closed = true;
        }
    }

    sealed class TestOutputs : IRelayOutput
    {
        public bool?[] LastCommanded { get; private set; }

        public void Start()
        {
            Write(new bool[3]);
        }

        public void Write(bool[] values)
        {
            LastCommanded = values.Select(x => (bool? )x).ToArray();
        }

        public void Dispose()
        {
            Write(new bool[3]);
        }
    }

    [STAThread]
    static int Main(string[] args)
    {
        string root = Path.Combine(
            AppDomain.CurrentDomain.BaseDirectory,
            "test_tmp",
            "ui_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        try
        {
            System.Windows.Forms.Application.EnableVisualStyles();
            int niInput = 0;
            int niOutput = 0;
            FastInput input = null;
            using (var controller = new ExperimentController(root, new DesktopFiles(root), cfg =>
            {
                niInput++;
                if (niInput > 1)
                {
                    throw new InvalidOperationException("device unavailable test");
                }

                return input = new FastInput();
            }, cfg =>
            {
                niOutput++;
                return new TestOutputs();
            }, (p, c, s) => new CsvSessionStore(p, c, s)))
            using (var form = new MainForm(controller, root)
            {
                SuppressDialogs = true
            }
            )
            {
                form.Show();
                System.Windows.Forms.Application.DoEvents();
                Check(niInput == 0 && niOutput == 0, "opening full WinForms main window never accesses NI");
                Check(
                    !Find(form, "MotorOn").Enabled && !Find(form, "RecordFlywheel").Enabled,
                    "disconnected UI disables output and record actions");
                Check(
                    form.Controls.Find("StartSimulation", true).Length == 0,
                    "production UI has no alternative acquisition mode");
                Click(form, "ConnectHardware");
                Wait(() => !form.IsBusy && controller.Snapshot().SampleCount >= 1000);
                form.RefreshView();
                Check(
                    !Find(form, "MotorOn").Enabled && niOutput == 0,
                    "read-only UI cannot command outputs before enabling the output task");
                controller.EnableOutputs(new RelayConfiguration
                {
                    Confirmed = true,
                    OnLevels = new bool?[] { true, true, true }
                });
                form.RefreshView();
                Click(form, "MotorOn");
                Wait(() => !form.IsBusy && controller.Snapshot().Outputs[0] == true);
                form.RefreshView();
                Check(
                    form.Waveform.VisiblePointCount > 0 && controller.Snapshot().Source == "hardware-raw-voltage",
                    "real Chart receives samples via integrated desktop pipeline");
                Click(form, "PeriodicOn");
                Wait(() => !form.IsBusy && controller.Snapshot().Outputs[1] == true);
                form.RefreshView();
                Check(!Find(form, "ImpactOn").Enabled, "opposite load UI is disabled during periodic load");
                Click(form, "MotorOff");
                Wait(() => !form.IsBusy && controller.Snapshot().Outputs.All(x => x == false));
                form.RefreshView();
                Click(form, "CancelRecording");
                Click(form, "RecordFlywheel");
                Wait(() => controller.Snapshot().RecordingState == "complete");
                Check(
                    File.Exists(controller.Snapshot().LastRecordingPath),
                    "flywheel button produces complete CSV through application services");
                string capture = Path.GetFullPath(Path.Combine(root, "ui.json"));
                form.RefreshView();
                form.SaveUiCheck(capture);
                Check(
                    File.Exists(Path.ChangeExtension(capture, "png")),
                    "full own-control render succeeds without Computer Use");
                if (args.Length > 0)
                {
                    Directory.CreateDirectory(args[0]);
                    File.Copy(Path.ChangeExtension(capture, "png"), Path.Combine(args[0], "运行界面.png"), true);
                }

                Click(form, "StopAll");
                Wait(() => !form.IsBusy && input.Closed && !controller.Snapshot().Running);
                form.RefreshView();
                Check(
                    !Find(form, "MotorOn").Enabled && niInput == 1 && niOutput == 1,
                    "UI stop closes acquisition and output task");
                Click(form, "ConnectHardware");
                Wait(() => niInput == 2 && !form.IsBusy);
                System.Windows.Forms.Application.DoEvents();
                form.RefreshView();
                Check(
                    !controller.Snapshot().Running
                        && controller.Snapshot().LastError != null
                        && niOutput == 1
                        && controller.Snapshot().SampleCount == 0,
                    "failed reconnect leaves empty data and does not create more outputs");
                using (var settings = new SettingsDialog(controller.Settings(), false))
                {
                    settings.Show();
                    System.Windows.Forms.Application.DoEvents();
                    Check(settings.Controls.Count > 0, "complete settings dialog opens");
                    settings.Hide();
                }

                using (var output = new OutputDialog())
                {
                    output.Show();
                    System.Windows.Forms.Application.DoEvents();
                    Check(niOutput == 1, "output setup dialog makes no hardware writes");
                    output.Hide();
                }

                form.Hide();
            }

            Console.WriteLine("UI_TOTAL_PASS=" + count);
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
