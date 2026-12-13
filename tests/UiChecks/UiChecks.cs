using System;
using System.Drawing;
using System.Windows.Forms;
using System.Windows.Forms.DataVisualization.Charting;
using System.Threading.Tasks;
using System.IO;
using System.Runtime.InteropServices;
using NiMotor;
class UiChecks
{
    [StructLayout(LayoutKind.Sequential)]
    struct NativeRect
    {
        public int Left, Top, Right, Bottom;
    }
    [DllImport("user32.dll", SetLastError = true)]
    static extern bool GetWindowRect(IntPtr handle, out NativeRect rect);
    static void Check(bool pass, string label)
    {
        if (!pass)
            throw new Exception(label);
        Console.WriteLine(label + " OK");
    }
    static void CheckBounds(Control parent)
    {
        if (parent is ExperimentLogin)
        {
            foreach (string key in new[] { "idLabel", "number", "nameLabel", "student" })
            {
                Control c = parent.Controls[key];
                Console.WriteLine(key + " " + c.Bounds + " auto=" + c.AutoSize + " color=" + c.BackColor + " dpi=" + c.DeviceDpi);
            }
            foreach (string key in new[] { "number", "student" })
            {
                Control input = parent.Controls[key];
                foreach (Control sibling in parent.Controls)
                    if (sibling != input && sibling.Visible && input.Bounds.IntersectsWith(sibling.Bounds))
                        throw new Exception(key + " overlaps " + sibling.Name + " " + Rectangle.Intersect(input.Bounds, sibling.Bounds));
            }
        }
        foreach (Control child in parent.Controls)
        {
            if (!parent.ClientRectangle.Contains(child.Bounds))
            {
                Console.Error.WriteLine("layout parent=" + parent.Name + " type=" + parent.GetType().FullName +
                    " bounds=" + parent.Bounds + " client=" + parent.ClientSize + " dpi=" + parent.DeviceDpi +
                    " child=" + child.Name + " type=" + child.GetType().FullName + " bounds=" + child.Bounds +
                    " dpi=" + child.DeviceDpi +
                    " font=" + child.Font.Name + "/" + child.Font.Size);
                throw new Exception(child.Name + " exceeds " + parent.Name + " " + child.Bounds + " / " + parent.ClientSize);
            }
            if (child is GroupBox || child is Panel)
                CheckBounds(child);
        }
    }
    static bool HasColorInk(Bitmap image, Rectangle region, Color color)
    {
        int matches = 0;
        region = Rectangle.Intersect(region, new Rectangle(Point.Empty, image.Size));
        for (int y = region.Top; y < region.Bottom; y++)
            for (int x = region.Left; x < region.Right; x++)
            {
                Color pixel = image.GetPixel(x, y);
                if (Math.Abs(pixel.R - color.R) < 55 && Math.Abs(pixel.G - color.G) < 55 &&
                    Math.Abs(pixel.B - color.B) < 55 && ++matches >= 3)
                    return true;
            }
        return false;
    }
    static void CheckDeviceSelection()
    {
        Func<string, AnalogCard.DeviceKind> identify = name =>
        {
            if (name == "Missing")
                throw new InvalidOperationException("offline");
            if (name == "Simulator")
                return AnalogCard.DeviceKind.Simulated;
            if (name == "Unrelated")
                return AnalogCard.DeviceKind.Other;
            return AnalogCard.DeviceKind.Physical;
        };
        string opened = "";
        Action<string, bool> start = (name, simulated) =>
        {
            if (name == "Busy")
                throw new InvalidOperationException("reserved");
            opened += name + (simulated ? ":sim" : ":real");
        };
        AnalogCard.OpenFirstAvailable("Simulator, Missing, Unrelated, Busy, Lab7, Lab8", identify, start);
        Check(opened == "Lab7:real", "skip stale and busy aliases, physical first");
        opened = "";
        AnalogCard.OpenFirstAvailable("Unrelated, Simulator", identify, start);
        Check(opened == "Simulator:sim", "simulated only");
        foreach (string names in new[] { "Busy, Simulator", "Missing, Busy", " , Unrelated" })
        {
            opened = "";
            bool failed = false;
            try
            {
                AnalogCard.OpenFirstAvailable(names, identify, start);
            }
            catch (InvalidOperationException ex) { failed = !names.Contains("Busy") || ex.Message.Contains("Busy"); }
            Check(failed && opened == "", "no false successful device: " + names);
        }
    }
    static async Task CheckQueue()
    {
        int calls = 0;
        var queue = new InputQueue(() => new InputBatch(new[] { new[] { (double)++calls } }, 0, 0));
        try
        {
            if (await Task.WhenAny(queue.Completion, Task.Delay(3000)).ConfigureAwait(false) != queue.Completion)
                throw new Exception("reader stalled");
            for (int i = 1; i <= 8; i++)
            if ((await queue.NextAsync().ConfigureAwait(false)).Values[0][0] != i)
                throw new Exception("queue order");
            try
            {
                await queue.NextAsync().ConfigureAwait(false);
                throw new Exception("silent overflow");
            }
            catch (InvalidOperationException ex) { Check(ex.Message.Contains("缓存已满"), "ordered 8 blocks then explicit overflow"); }
        }
        finally { await queue.StopAsync().ConfigureAwait(false); }
        var failed = new InputQueue(() => { throw new IOException("device disconnected"); });
        try
        {
            await failed.NextAsync().ConfigureAwait(false);
            throw new Exception("missing read failure");
        }
        catch (IOException ex) { Check(ex.Message == "device disconnected", "input failure reaches consumer"); }
        finally { await failed.StopAsync().ConfigureAwait(false); }
    }

    static void CheckOriginalCsv()
    {
        // 使用固定 GBK 样例独立检查导入格式，避免读写逻辑同时出错却互相抵消。
        const string sample = "序号,时间/秒,转速/rpm,转矩/Nm,负载/N,位置开关/5v\r\n" +
            "0,19.000,1350.250,-1.125,25.750,0.000\r\n" +
            "1,19.001,1351.500,0.375,22.250,4.875\r\n" +
            "min:,=min(B2:B3),=min(C2:C3),=min(D2:D3),=min(E2:E3)\r\n" +
            "max:,=max(B2:B3),=max(C2:C3),=max(D2:D3),=max(E2:E3)\r\n";
        byte[] expected = System.Text.Encoding.GetEncoding(936).GetBytes(sample);
        string path = Path.GetTempFileName();
        try
        {
            File.WriteAllBytes(path, expected);
            double[] time;
            double[][] values;
            Recording.Load(path, out time, out values);
            Check(time.Length == 2 && time[0] == 19 && time[1] == 19.001 && values[0][0] == 1350.25 &&
                values[1][0] == -1.125 && values[2][1] == 22.25 && values[3][1] == 4.875, "original format fixture import");
            using (var recording = new Recording(path, 2))
                recording.Write(time, values);
            Check(System.Linq.Enumerable.SequenceEqual(expected, File.ReadAllBytes(path)), "GBK header, CRLF, fixed decimals and summary formulas byte match");
        }
        finally { File.Delete(path); }
    }

    static void CheckConversion()
    {
        int cases = 0;
        foreach (int n in new[] { 1, 10, 16, 61, 1000 })
            foreach (int width in new[] { 0, 1, 16, 60, 80 })
                foreach (int limit in new[] { -1, 0, 10, 1000 })
                {
                    var raw = new double[n * 4];
                    for (int i = 0; i < raw.Length; i++)
                        raw[i] = ((i * 73 + 17) % 101) / 10.0;
                    var actual = Acquisition.ConvertBlock(raw, n, limit, limit, width);
                    for (int c = 0; c < 4; c++)
                    {
                        var expected = new double[n];
                        for (int i = 0; i < n; i++)
                        {
                            double x = raw[c * n + i];
                            expected[i] = c == 0 ? (x - 2) * 250 : c == 1 ? (x - 6) * .75 : c == 2 ? (x - 2) * 2.5 : x;
                            if (c < 2 && limit > 0 && i > 0)
                            {
                                double change = expected[i] - expected[i - 1], step = 2.0 * limit / n;
                                if (Math.Abs(change) > step)
                                    expected[i] = expected[i - 1] + Math.Sign(change) * step;
                            }
                            int span = c < 2 && limit > 0 ? Math.Min(i + 1, Math.Max(1, Math.Min(60, width))) : 1;
                            double sum = 0;
                            for (int j = i - span + 1; j <= i; j++)
                                sum += expected[j];
                            if (!(Math.Abs(actual[c][i] - sum / span) < 1e-8))
                                throw new Exception("conversion: " + c + ":" + i);
                        }
                    }
                    cases++;
                }
        Check(cases == 100, "conversion and filter boundaries x100");
    }
    static int VisualCheck()
    {
        using (var login = new ExperimentLogin())
        {
            login.StartPosition = FormStartPosition.CenterScreen;
            login.Show();
            Application.DoEvents();
            CheckBounds(login);
            Check(login.Font.Name == "Microsoft YaHei UI" && login.Font.Size == 9F, "DPI-safe login typography");
            Check(((Panel)login.Controls.Find("wiring", true)[0]).BorderStyle == BorderStyle.FixedSingle &&
                  ((Panel)login.Controls.Find("folder", true)[0]).BorderStyle == BorderStyle.FixedSingle &&
                  login.Controls.Find("wiringTitle", true).Length == 1 &&
                  login.Controls.Find("folderTitle", true).Length == 1,
                  "login captions rendered by independent labels");
            Check(login.Controls.Find("wiringTitle", true)[0].Parent == login.Controls.Find("wiring", true)[0] &&
                  login.Controls.Find("folderTitle", true)[0].Parent == login.Controls.Find("folder", true)[0] &&
                  login.Controls.Find("wiringTitle", true)[0].Bottom < login.Controls.Find("automatic", true)[0].Top &&
                  login.Controls.Find("folderTitle", true)[0].Bottom < login.Controls.Find("desktop", true)[0].Top,
                  "login titles are in group content above the options");
            login.BringToFront();
            login.Activate();
            login.Refresh();
            Application.DoEvents();
            System.Threading.Thread.Sleep(150);
            NativeRect bounds;
            Check(GetWindowRect(login.Handle, out bounds), "read actual login window bounds");
            using (var image = new Bitmap(login.Width, login.Height))
            {
                using (var graphics = Graphics.FromImage(image))
                    graphics.CopyFromScreen(bounds.Left, bounds.Top, 0, 0, image.Size, CopyPixelOperation.SourceCopy);
                image.Save("validation-login-after.png");
            }
            login.Close();
        }
        using (var form = new Form())
        using (var scope = new NiMotor.Scope())
        {
            form.ClientSize = new Size(1000, 560);
            scope.Dock = DockStyle.Fill;
            form.Controls.Add(scope);
            int count = 5999;
            var time = new double[count];
            var data = new double[4][] { new double[count], new double[count], new double[count], new double[count] };
            for (int i = 0; i < count; i++)
                time[i] = 4 + i / 1000.0;
            scope.Plot(time, data);
            form.Show();
            Application.DoEvents();
            var chart = (Chart)scope.Controls[0];
            double expected = (time[count - 1] - time[0]) / 5;
            Check(Math.Abs(chart.ChartAreas[0].AxisX.Interval - expected) < 1e-9 &&
                  Math.Abs(chart.ChartAreas[1].AxisX.Interval - expected) < 1e-9,
                  "original five equal time intervals in both panes");
            var wheel = typeof(Control).GetMethod("OnMouseWheel", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance);
            wheel.Invoke(chart, new object[] { new MouseEventArgs(MouseButtons.None, 0, chart.Width / 2, chart.Height * 3 / 4, 120) });
            double zoomWidth = chart.ChartAreas[0].AxisX.ScaleView.ViewMaximum - chart.ChartAreas[0].AxisX.ScaleView.ViewMinimum;
            Check(chart.ChartAreas[0].AxisX.ScaleView.IsZoomed &&
                  Math.Abs(chart.ChartAreas[0].AxisX.Interval - zoomWidth / 5) < 1e-9 &&
                  Math.Abs(chart.ChartAreas[1].AxisX.Interval - chart.ChartAreas[0].AxisX.Interval) < 1e-12,
                  "five time divisions follow linked zoom");
            scope.ResetView();
            Check(!chart.ChartAreas[0].AxisX.ScaleView.IsZoomed &&
                  Math.Abs(chart.ChartAreas[0].AxisX.Interval - expected) < 1e-9,
                  "time divisions restore after reset");
            using (var image = new Bitmap(form.Width, form.Height))
            {
                form.DrawToBitmap(image, new Rectangle(Point.Empty, form.Size));
                image.Save("validation-time-axis-after.png");
            }
        }
        return Environment.ExitCode;
    }

    [STAThread]
    static int Main(string[] commandLine)
    {
        Console.OutputEncoding = System.Text.Encoding.UTF8;
        Application.EnableVisualStyles();
        Application.SetCompatibleTextRenderingDefault(false);
        if (commandLine.Length > 0 && commandLine[0] == "--visual")
        {
            try
            {
                return VisualCheck();
            }
            catch (Exception ex)
            {
                Console.Error.WriteLine("VISUAL CHECK FAILED");
                for (Exception current = ex; current != null; current = current.InnerException)
                {
                    Console.Error.WriteLine(current.GetType().FullName);
                    Console.Error.WriteLine(current.Message);
                    Console.Error.WriteLine(current.StackTrace);
                }
                return 1;
            }
        }
        CheckDeviceSelection();
        var identity = new AnalogCard.Identity("Bench", 42, false);
        Check(identity.Matches(42, false, true) && !identity.Matches(43, false, true) && !identity.Matches(42, true, true) && !identity.Matches(42, false, false), "reject changed serial, simulated flag and model");
        CheckConversion();
        CheckOriginalCsv();
        foreach (int hz in new[] { 10, 20, 50, 100, 200, 250, 500, 1000 })
        {
            var counter = new NiMotor.SampleClock();
            for (int second = 0; second < 120; second++)
            {
                var t = counter.Take(hz, hz);
                for (int k = 0; k < hz; k++)
                    if (Math.Round(t[k] * 1000) != second * 1000 + k * (1000 / hz))
                        throw new Exception("CSV time drift " + hz);
            }
            Check(true, "120 s millisecond clock " + hz);
        }
        var resetClock = new NiMotor.SampleClock();
        resetClock.Take(3, 1000);
        resetClock.Reset();
        var resetTimes = resetClock.Take(2, 1000);
        Check(resetTimes[0] == 0 && resetTimes[1] == 0.001, "new acquisition time resets");
        CheckQueue().GetAwaiter().GetResult();
        using (var scope = new NiMotor.Scope())
        {
            for (int batch = 0; batch < 7; batch++)
            {
                var t = new double[1000];
                var data = new double[4][] { new double[1000], new double[1000], new double[1000], new double[1000] };
                for (int i = 0; i < t.Length; i++)
                    t[i] = (batch * 1000 + i) / 1000.0;
                scope.Plot(t, data);
            }
            var liveChart = (Chart)scope.Controls[0];
            Check(liveChart.Series[0].Points.Count == 4000 && liveChart.Series[0].Points[0].XValue == 3, "original 6000-point three-block shift");
            Check(liveChart.ChartAreas[0].AxisX.Minimum == liveChart.ChartAreas[1].AxisX.Minimum && liveChart.ChartAreas[0].AxisX.Maximum == liveChart.ChartAreas[1].AxisX.Maximum, "shared live time range");
            Check(Math.Abs(liveChart.ChartAreas[0].AxisX.Interval -
                  (liveChart.ChartAreas[0].AxisX.Maximum - liveChart.ChartAreas[0].AxisX.Minimum) / 5) < 1e-9 &&
                  Math.Abs(liveChart.ChartAreas[1].AxisX.Interval - liveChart.ChartAreas[0].AxisX.Interval) < 1e-12,
                  "original five-division time axis and linked panes");
        }
        using (var dialog = new ExperimentLogin())
        {
            dialog.ShowInTaskbar = false;
            dialog.StartPosition = FormStartPosition.Manual;
            dialog.Location = new Point(-5000, -5000);
            dialog.Show();
            CheckBounds(dialog);
            Check(dialog.Font.Name == "Microsoft YaHei UI" && dialog.Font.Size == 9F, "DPI-safe login typography");
            Check(((Panel)dialog.Controls.Find("wiring", true)[0]).BorderStyle == BorderStyle.FixedSingle &&
                  ((Panel)dialog.Controls.Find("folder", true)[0]).BorderStyle == BorderStyle.FixedSingle &&
                  dialog.Controls.Find("wiringTitle", true).Length == 1 &&
                  dialog.Controls.Find("folderTitle", true).Length == 1,
                  "login captions rendered by independent labels");
            Check(dialog.Controls.Find("wiringTitle", true)[0].Parent == dialog.Controls.Find("wiring", true)[0] &&
                  dialog.Controls.Find("folderTitle", true)[0].Parent == dialog.Controls.Find("folder", true)[0] &&
                  dialog.Controls.Find("wiringTitle", true)[0].Bottom < dialog.Controls.Find("automatic", true)[0].Top &&
                  dialog.Controls.Find("folderTitle", true)[0].Bottom < dialog.Controls.Find("desktop", true)[0].Top,
                  "login titles are in group content above the options");
            Check(dialog.Controls.Find("automatic", true)[0].Top > 20 &&
                  dialog.Controls.Find("desktop", true)[0].Top > 20, "login options clear group titles");
            dialog.Hide();
            Console.WriteLine("login bounds OK");
            dialog.Populate("123", "Test", 2, false, false);
            Check(dialog.Wiring == 2 && !dialog.OnDesktop && !dialog.Controls.Find("wiring", true)[0].Enabled, "login");
            Check(ExperimentLogin.DirectoryFor("123", "Test", false).EndsWith(@"Dat\123-Test"), "folder");
        }
        var form = new MainForm();
        Check(((TextBox)form.Controls.Find("studentId", true)[0]).MaxLength == 31 && ((TextBox)form.Controls.Find("studentName", true)[0]).MaxLength == 31, "main identity length");
        foreach (bool desktop in new[] { false, true })
        {
            string root = desktop ? Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory) : Application.StartupPath;
            Check(ExperimentLogin.DirectoryFor(" 00123 ", " 张三 ", desktop) == Path.Combine(root, "Dat", "00123-张三"), "student folder desktop=" + desktop);
        }
        foreach (string tag in new[] { "MEOn", "MEOff", "FW0", "FW1" })
        foreach (bool sim in new[] { false, true })
        {
            string fileName = MainForm.DefaultFileName(" 00123 ", " 张三 ", tag, sim, new DateTime(2026, 2, 3, 9, 5, 0));
            Check(fileName == (sim ? "模拟_" : "") + "00123_张三_" + tag + "__0203-0905.csv", "student file " + tag + " simulation=" + sim);
        }
        string original = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N") + ".ini");
        string testPath = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N") + ".ini");
        try
        {
            // 单独生成备用配置，测试可在没有实验室文件的机器上运行。
            new ExperimentSettings { Wiring = 0, SaveTransition = false }.Save(original);
            var initial = ExperimentSettings.Load(testPath, original);
            form.ApplySettings(initial);
            Check(initial.Wiring == 0 && !initial.SaveTransition && initial.Cycles == 3 && initial.Seconds == 15 &&
                ((ComboBox)form.Controls.Find("wire", true)[0]).SelectedIndex == 2, "fallback INI");
            int cases = 0;
            for (int wire = 0; wire < 3; wire++)
                for (int cycles = 1; cycles <= 5; cycles++)
                    foreach (int duration in new[] { 10, 15, 20, 25, 30, 45, 60, 90, 120 })
                        foreach (bool enabled in new[] { true, false })
                        {
                            form.ApplySettings(new ExperimentSettings { Wiring = wire, Cycles = cycles, Seconds = duration, SaveTransition = enabled });
                            form.ReadSettings().Save(testPath);
                            var result = ExperimentSettings.Load(testPath, original);
                            if (result.Wiring != wire || result.Cycles != cycles || result.Seconds != duration || result.SaveTransition != enabled)
                                throw new Exception("INI round-trip");
                            cases++;
                        }
            Check(cases == 270, "270 settings round-trips");
            var damaged = File.ReadAllBytes(testPath);
            damaged[0xc90] ^= 1;
            File.WriteAllBytes(testPath, damaged);
            Check(ExperimentSettings.Load(testPath, original).Wiring == 0, "invalid CRC fallback");
            File.WriteAllBytes(testPath, new byte[17]);
            var defaults = ExperimentSettings.Load(testPath, null);
            Check(defaults.Wiring == 1 && defaults.SaveTransition, "truncated INI fallback");
            form.ApplySettings(defaults);
        }
        finally
        {
            File.Delete(testPath);
            File.Delete(original);
        }
        if (commandLine.Length == 1 && commandLine[0] == "--offline")
        {
            form.Dispose();
            Console.WriteLine("Offline checks passed");
            return 0;
        }
        form.StartPosition = FormStartPosition.Manual;
        form.Location = new Point(-5000, -5000);
        form.ShowInTaskbar = false;
        Func<string, Control> get = n => form.Controls.Find(n, true)[0];
        form.Shown += async delegate
        {
            try
            {
                var panel = (Panel)get("settings");
                var initial = form.Size;
                CheckBounds(panel);
                Check(!panel.HorizontalScroll.Visible && !panel.VerticalScroll.Visible, "default controls fit");
                Check(get("relay0On").Enabled && get("relay0Off").Enabled && get("relay1On").Enabled && get("relay1Off").Enabled && get("relay2On").Enabled && get("relay2Off").Enabled, "relay selections enabled");
                Check(((RadioButton)get("relay0Off")).Checked && ((RadioButton)get("relay1Off")).Checked && ((RadioButton)get("relay2Off")).Checked, "native relay defaults disconnected");
                ((RadioButton)get("relay1On")).Checked = true;
                Check(((RadioButton)get("relay1On")).Checked && get("status").Text.Contains("模拟选择（无硬件输出）"), "relay selection stays simulated");
                ((RadioButton)get("relay1Off")).Checked = true;
                form.Size = form.MinimumSize;
                Check(get("heading").Right < get("captureProgress").Left, "compact toolbar bounds");
                panel.ScrollControlIntoView(get("reset"));
                Check(!panel.HorizontalScroll.Visible && panel.ClientRectangle.Contains(get("reset").Bounds) && panel.ClientRectangle.Contains(get("transition").Bounds), "compact controls reachable");
                form.Size = initial;
                CheckBounds(panel);
                await Task.Delay(5600);
                var chart = (Chart)get("scope").Controls[0];
                Check(chart.ChartAreas.Count == 2 && chart.ChartAreas[0].AxisY.Minimum == -3 &&
                      chart.ChartAreas[0].AxisY.Maximum == 3 && chart.ChartAreas[0].AxisY2.Minimum == 0 &&
                      chart.ChartAreas[0].AxisY2.Maximum == 60 && chart.ChartAreas[0].AxisY.Interval == 0.5 &&
                      chart.ChartAreas[0].AxisY2.Interval == 5 && chart.ChartAreas[1].AxisY.Minimum == 0 &&
                      chart.ChartAreas[1].AxisY.Maximum == 1600 && chart.ChartAreas[1].AxisY2.Minimum == 0 &&
                      chart.ChartAreas[1].AxisY2.Maximum == 8 && chart.ChartAreas[1].AxisY.Interval == 200 &&
                      chart.ChartAreas[1].AxisY2.Interval == 1, "original paired-axis defaults");
                var logMenu = (ToolStripMenuItem)form.MainMenuStrip.Items.Find("toggleLog", true)[0];
                Rectangle originalScope = get("scope").Bounds, originalPanel = panel.Bounds;
                logMenu.PerformClick();
                Check(!get("status").Visible && get("scope").Height > originalScope.Height && panel.Bottom == originalPanel.Bottom, "hide log expands plots");
                logMenu.PerformClick();
                Check(get("scope").Bounds == originalScope && panel.Bounds == originalPanel, "restore log bounds");
                Console.WriteLine(get("status").Text);
                Check(chart.Series[0].Points.Count >= 1000 && !get("wire").Enabled, "live");
                ((CheckBox)get("refresh")).Checked = false;
                int n = chart.Series[0].Points.Count;
                string capture = Path.GetTempFileName();
                string partial = null;
                try
                {
                    File.WriteAllText(capture, "prior recording");
                    double nextTime = chart.Series[0].Points[n - 1].XValue + .001;
                    form.StartRecording(capture, 2);
                    int beforePause = form.ReceivedBlocks;
                    System.Threading.Thread.Sleep(2250);
                    Check(form.ReceivedBlocks >= beforePause + 2, "two real blocks received while UI busy");
                    Check(!get("rate").Enabled && !get("save").Enabled, "recording controls");
                    for (int i = 0; i < 50 && !get("rate").Enabled; i++)
                        await Task.Delay(100);
                    var progress = (ProgressBar)get("captureProgress");
                    Check(progress.Value == 2000 && progress.Maximum == 2000 && get("status").Text.Contains("文件保存完毕"), "completed recording progress");
                    ((Button)get("previousLog")).PerformClick();
                    Check(get("status").Text.Contains("保存中"), "previous log");
                    ((Button)get("nextLog")).PerformClick();
                    Check(get("status").Text.Contains("文件保存完毕"), "next log");
                    double[] times;
                    double[][] channels;
                    Recording.Load(capture, out times, out channels);
                    Check(times.Length == 2000 && Math.Abs(times[0] - nextTime) < 1e-8 &&
                        Math.Abs(times[1999] - nextTime - 1.999) < 1e-8, "live first block + continuous CSV");
                    Check(chart.Series[0].Points.Count == n, "freeze");
                    byte[] saved = File.ReadAllBytes(capture);
                    using (var locked = new FileStream(capture, FileMode.Open, FileAccess.Read, FileShare.Read))
                    {
                        form.StartRecording(capture, 1);
                        for (int i = 0; i < 35 && !get("rate").Enabled; i++)
                            await Task.Delay(100);
                        Check(get("status").Text.Contains("录制未完成") && get("save").Enabled && !get("wire").Enabled, "locked destination keeps AI active");
                    }
                    Check(progress.Value == 0, "failed recording progress reset");
                    string pattern = Path.GetFileName(capture) + ".*.partial";
                    partial = Directory.GetFiles(Path.GetDirectoryName(capture), pattern)[0];
                    Recording.Load(partial, out times, out channels);
                    Check(times.Length == 1000, "locked destination recovery");
                    File.Delete(partial);
                    partial = null;
                    form.StartRecording(capture, 10);
                    for (int i = 0; i < 35 && !get("status").Text.Contains("保存中"); i++)
                        await Task.Delay(100);
                    ((ToolStripMenuItem)form.MainMenuStrip.Items.Find("stopInput", true)[0]).PerformClick();
                    for (int i = 0; i < 30 && !get("wire").Enabled; i++)
                        await Task.Delay(100);
                    Check(get("wire").Enabled && form.ReceivedBlocks == 0, "stop releases reader");
                    string[] parts = Directory.GetFiles(Path.GetDirectoryName(capture), Path.GetFileName(capture) + ".*.partial");
                    Check(parts.Length == 1 && System.Linq.Enumerable.SequenceEqual(saved, File.ReadAllBytes(capture)), "interruption preserves previous file");
                    partial = parts[0];
                    Recording.Load(partial, out times, out channels);
                    Check(times.Length >= 1000 && times.Length < 10000 && get("status").Text.Contains("录制未完成"), "recoverable partial capture");
                }
                finally { File.Delete(capture); if (partial != null) File.Delete(partial); }
                ((ToolStripMenuItem)form.MainMenuStrip.Items.Find("teacher", true)[0]).PerformClick();
                Check(!get("filter").Enabled && get("wire").Enabled, "lock");
                get("max0").Text = "5";
                ((Button)get("apply0")).PerformClick();
                Check(chart.ChartAreas[0].AxisY.Maximum == 5, "range");
                ((ToolStripMenuItem)form.MainMenuStrip.Items.Find("test", true)[0]).PerformClick();
                await Task.Delay(2300);
                Check(chart.Series[0].Points.Count == 1200 && chart.ChartAreas.Count == 2 &&
                      chart.ChartAreas[0].AxisY.Maximum == 200 && chart.ChartAreas[0].AxisY2.Maximum == 1600 &&
                      chart.ChartAreas[1].AxisY.Minimum == -4 && chart.ChartAreas[1].AxisY.Maximum == 4 &&
                      chart.ChartAreas[1].AxisY2.Maximum == 320 && get("status").Text.Contains("软件模拟"), "sine");
                Check(chart.Series[0].Points[0].YValues[0] == 20 && chart.Series[0].Points[150].YValues[0] == 180 &&
                      chart.Series[1].Points[0].YValues[0] == 1600 && chart.Series[1].Points[300].YValues[0] == 0 &&
                      chart.Series[2].Points[150].YValues[0] == 3 && chart.Series[2].Points[450].YValues[0] == -3 &&
                      chart.Series[3].Points[0].YValues[0] == 300 && chart.Series[3].Points[300].YValues[0] == 60, "original sine buffer mapping");
                ((ToolStripMenuItem)form.MainMenuStrip.Items.Find("test", true)[0]).PerformClick();
                await Task.Delay(250);
                Check(get("start").Enabled, "sine toggle off within 250 ms check");
                ((ToolStripMenuItem)form.MainMenuStrip.Items.Find("startInput", true)[0]).PerformClick();
                await Task.Delay(1600);
                Check(chart.ChartAreas.Count == 2 && chart.ChartAreas[0].AxisY.Maximum == 5 &&
                      chart.ChartAreas[0].AxisY2.Maximum == 60 && chart.ChartAreas[1].AxisY.Maximum == 1600 &&
                      chart.ChartAreas[1].AxisY2.Maximum == 8 && get("status").Text.Contains("实体卡"), "back to live");
                var frequency = (ComboBox)get("rate");
                var commit = typeof(ComboBox).GetMethod("OnSelectionChangeCommitted", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic);
                var dock = (ToolStripMenuItem)form.MainMenuStrip.Items.Find("dockBelow", true)[0];
                var show = (ToolStripMenuItem)form.MainMenuStrip.Items.Find("showTools", true)[0];
                dock.PerformClick();
                Check(get("curveTools").Top >= get("scope").Bottom && get("curveTools").Bottom <= get("bottomBar").Top, "dock curve tools below");
                show.PerformClick();
                Check(!get("curveTools").Visible && get("scope").Height > originalScope.Height, "hide curve tools");
                show.PerformClick();
                dock.PerformClick();
                Check(get("scope").Bounds == originalScope && get("curveTools").Bottom <= get("scope").Top, "restore top curve tools");
                var initialCard = form.ActiveCard;
                int priorHz = 1000;
                foreach (int hertz in new[] { 10, 250, 1000 })
                {
                    var oldPoints = chart.Series[0].Points;
                    double expectedStart = oldPoints[oldPoints.Count - 1].XValue + 1.0 / priorHz;
                    frequency.SelectedItem = hertz.ToString();
                    commit.Invoke(frequency, new object[] { EventArgs.Empty });
                    for (int i = 0; i < 45; i++)
                    {
                        if (get("status").Text.Contains("   " + hertz + " Hz") && chart.Series[0].Points.Count == hertz)
                            break;
                        await Task.Delay(100);
                    }
                    Check(get("status").Text.Contains("实体卡") && chart.Series[0].Points.Count == hertz, "live rate switch " + hertz);
                    var pts = chart.Series[0].Points;
                    Check(Math.Abs(pts[0].XValue - expectedStart) < 1e-8 && Math.Abs(pts[1].XValue - expectedStart - 1.0 / hertz) < 1e-8, "continuous switch time " + hertz);
                    Check(form.ActiveCard.Name == initialCard.Name && form.ActiveCard.Serial == initialCard.Serial && !form.ActiveCard.Simulated, "same physical card " + hertz);
                    priorHz = hertz;
                }
                Check(form.PerformanceText.Contains("读卡含等待") && form.PerformanceText.Contains("实体卡"), "live performance timings");
                foreach (string theme in new[] { "officeXp", "windowsXp", "office03", "vs05", "vs08", "blue07", "black07", "silver07", "aqua07", "classic" })
                {
                    var choice = (ToolStripMenuItem)form.MainMenuStrip.Items.Find(theme, true)[0];
                    choice.PerformClick();
                    if (!choice.Checked)
                        throw new Exception(theme);
                }
                Check(true, "ten appearance choices");
                var bar = (StatusStrip)get("bottomBar");
                var toggle = (ToolStripMenuItem)form.MainMenuStrip.Items.Find("toggleStatus", true)[0];
                Check(bar.Visible && bar.Items[0].Text.Contains("实体卡"), "status live source");
                toggle.PerformClick();
                Check(!bar.Visible, "hide status");
                toggle.PerformClick();
                Check(bar.Visible && bar.Top >= get("scope").Bottom && bar.Top >= get("settings").Bottom, "status layout");
                ((ToolStripMenuItem)form.MainMenuStrip.Items.Find("newWindow", true)[0]).PerformClick();
                var tools = (ToolStrip)get("curveTools");
                var viewer = form.OwnedForms[0];
                Check(tools.Items.Count == 3, "window tab added");
                tools.Items[0].PerformClick();
                Check(!viewer.Visible, "main curve tab");
                tools.Items[1].PerformClick();
                Check(viewer.Visible, "return to viewer tab");
                viewer.Location = form.Location;
                var windows = (ToolStripMenuItem)form.MainMenuStrip.Items.Find("windowsMenu", true)[0];
                show.PerformClick();
                windows.DropDownItems[1].PerformClick();
                Check(!viewer.Visible && !tools.Visible, "main without toolbar");
                windows.DropDownItems[2].PerformClick();
                Check(viewer.Visible, "recover viewer without toolbar");
                show.PerformClick();
                var copy = (Chart)viewer.Controls[0].Controls[0];
                Check(copy.Series[0].Points.Count == chart.Series[0].Points.Count, "window initial data");
                string chartFile = Path.GetTempFileName();
                try
                {
                    form.StartRecording(chartFile, 2);
                    for (int k = 0; k < 50 && !get("rate").Enabled; k++)
                        await Task.Delay(100);
                    double[] timestamps;
                    double[][] physical;
                    Recording.Load(chartFile, out timestamps, out physical);
                    int[] order = { 1, 2, 0, 3 };
                    int offset = chart.Series[0].Points.Count - timestamps.Length;
                    Check(offset >= 0 && timestamps.Length == 2000, "live chart recording length");
                    for (int line = 0; line < 4; line++)
                    {
                        var series = chart.Series[line];
                        Check(series.ChartArea == chart.ChartAreas[line < 2 ? 0 : 1].Name &&
                              series.YAxisType == (line % 2 == 0 ? AxisType.Primary : AxisType.Secondary), "axis " + line);
                        for (int j = 0; j < timestamps.Length; j++)
                        {
                            var pt = series.Points[offset + j];
                            if (!(Math.Abs(pt.XValue - timestamps[j]) < 1e-8 && Math.Abs(pt.YValues[0] - physical[order[line]][j]) <= 0.000500001))
                                throw new Exception("chart CSV mismatch: " + line + " sample " + j);
                        }
                    }
                    Check(true, "8000 live chart vs CSV values and timestamps");
                    Check(copy.Series[0].Points.Count == chart.Series[0].Points.Count && copy.Series[0].Points.Count >= 3000, "window live follow");
                    ((CheckBox)get("visible0")).Checked = false;
                    Check(!copy.Series[0].Enabled, "window follows channel visibility");
                    ((CheckBox)get("visible0")).Checked = true;
                    viewer.Close();
                    Check(tools.Items.Count == 2 && windows.DropDownItems.Count == 2, "window tab removed");
                    Check(copy.IsDisposed && get("stop").Enabled, "window closes without stopping AI");
                }
                finally { File.Delete(chartFile); }
                ((Button)get("stop")).PerformClick();
                await Task.Delay(1200);
                var t = new double[1000];
                var data = new[] { new double[1000], new double[1000], new double[1000], new double[1000] };
                string file = Path.GetTempFileName();
                try
                {
                    using (var r = new Recording(file, 120000))
                    {
                        for (int j = 0; j < 120; j++)
                        {
                            for (int i = 0; i < 1000; i++)
                            {
                                double x = t[i] = j + i * .001;
                                data[0][i] = 1400 + 50 * Math.Cos(6 * x);
                                data[1][i] = Math.Sin(6 * x);
                                data[2][i] = 20 + 10 * Math.Sin(6 * x);
                                data[3][i] = Math.Cos(6 * x) > 0 ? 4 : 0;
                            }
                            if (r.Write(t, data) != (j == 119))
                                throw new Exception("recording");
                        }
                    }
                    Recording.Load(file, out t, out data);
                    Check(t.Length == 120000 && t[119999] == 119.999 && data[0][0] == 1450, "CSV 120000");
                    await form.ReplayFile(file);
                    Check(chart.Series[2].Points.Count == 120000, "replay");
                    Check(((ProgressBar)get("captureProgress")).Value == 0 && get("status").Text.Contains("120000 点/通道"), "replay clears recording progress");
                    using (var demo = new Recording(file, 6000))
                        demo.Write(t, data);
                    await form.ReplayFile(file);
                    Check(chart.Series[0].Points.Count == 6000, "short file replaces long replay");
                    var saveSwitch = (CheckBox)get("saveTransition");
                    saveSwitch.Checked = !saveSwitch.Checked;
                    Check(bar.Items[0].Text.Contains(Path.GetFileName(file)), "replay source persists while editing");
                    saveSwitch.Checked = !saveSwitch.Checked;
                    Check(chart.ChartAreas.Count == 2 && chart.Series.Count == 4 && chart.Legends.Count == 4, "two paired chart panes");
                    using (var axisImage = new Bitmap(chart.Width, chart.Height))
                    {
                        chart.DrawToBitmap(axisImage, chart.ClientRectangle);
                        float scale = chart.DeviceDpi / 96F;
                        int inset = (int)Math.Ceiling(18 * scale), margin = (int)Math.Ceiling(38 * scale);
                        int halfHeight = (int)Math.Ceiling(45 * scale), regionHeight = (int)Math.Ceiling(90 * scale);
                        int upper = (int)(chart.Height * .3), lower = (int)(chart.Height * .775);
                        Check(HasColorInk(axisImage, new Rectangle(inset, upper - halfHeight, margin - inset, regionHeight), Color.Red) &&
                              HasColorInk(axisImage, new Rectangle(chart.Width - margin, upper - halfHeight, margin - inset, regionHeight), Color.Yellow) &&
                              HasColorInk(axisImage, new Rectangle(inset, lower - halfHeight, margin - inset, regionHeight), Color.Magenta) &&
                              HasColorInk(axisImage, new Rectangle(chart.Width - margin, lower - halfHeight, margin - inset, regionHeight), Color.Lime),
                              "four axis titles remain inside safe chart margins");
                    }
                    Check(chart.ChartAreas[0].AxisY.Minimum == -3 && chart.ChartAreas[0].AxisY.Maximum == 5 &&
                          chart.ChartAreas[0].AxisY2.Minimum == 0 && chart.ChartAreas[0].AxisY2.Maximum == 60 &&
                          chart.ChartAreas[1].AxisY.Minimum == 0 && chart.ChartAreas[1].AxisY.Maximum == 1600 &&
                          chart.ChartAreas[1].AxisY2.Minimum == 0 && chart.ChartAreas[1].AxisY2.Maximum == 8,
                          "paired-axis custom range persists through replay");
                    for (int channel = 0; channel < 4; channel++)
                    {
                        ChartArea chartArea = chart.ChartAreas[channel < 2 ? 0 : 1];
                        Check(chart.Series[channel].ChartArea == chartArea.Name &&
                              chart.Series[channel].Legend == chart.Legends[channel].Name &&
                              chart.Series[channel].YAxisType == (channel % 2 == 0 ? AxisType.Primary : AxisType.Secondary) &&
                              chartArea.AxisY.Enabled == AxisEnabled.True && chartArea.AxisY2.Enabled == AxisEnabled.True,
                              "paired series area, legend and Y axis " + channel);
                        var box = (CheckBox)get("visible" + channel);
                        box.Checked = false;
                        double[,] pixels = new double[2, 3];
                        EventHandler<ChartPaintEventArgs> measure = delegate (object sender, ChartPaintEventArgs args)
                        {
                            var area = args.ChartElement as ChartArea;
                            if (area == null)
                                return;
                            int pane = chart.ChartAreas.IndexOf(area);
                            for (int j = 0; j < 3; j++)
                                pixels[pane, j] = area.AxisX.ValueToPixelPosition(.5 + 2.5 * j);
                        };
                        chart.PostPaint += measure;
                        try
                        {
                            using (var img = new Bitmap(chart.Width, chart.Height))
                                chart.DrawToBitmap(img, chart.ClientRectangle);
                        }
                        finally { chart.PostPaint -= measure; }
                        for (int j = 0; j < 3; j++)
                        {
                            double x = pixels[0, j];
                            if (!(x > 0 && x < chart.Width))
                                throw new Exception("missing pane x axis: " + channel + "/" + j);
                            for (int pane = 1; pane < 2; pane++)
                                if (Math.Abs(x - pixels[pane, j]) >= 1)
                                    throw new Exception("misaligned chart panes: " + x + " / " + pixels[pane, j]);
                        }
                        Check(!chart.Series[channel].Enabled && chart.Legends[channel].Name == chart.Series[channel].Legend, "hide channel and preserve paired pane " + channel);
                        box.Checked = true;
                    }
                    var wheel = typeof(Control).GetMethod("OnMouseWheel", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance);
                    foreach (int y in new[] { chart.Height / 4, 3 * chart.Height / 4 })
                    {
                        wheel.Invoke(chart, new object[] { new MouseEventArgs(MouseButtons.None, 0, chart.Width / 2, y, 120) });
                        var firstView = chart.ChartAreas[0].AxisX.ScaleView;
                        foreach (ChartArea area in chart.ChartAreas)
                        {
                            var view = area.AxisX.ScaleView;
                            Check(view.IsZoomed && Math.Abs(view.ViewMinimum - firstView.ViewMinimum) < 1e-9 &&
                                  Math.Abs(view.ViewMaximum - firstView.ViewMaximum) < 1e-9, "linked zoom pane " + area.Name);
                        }
                        ((Button)get("reset")).PerformClick();
                        foreach (ChartArea area in chart.ChartAreas)
                            Check(!area.AxisX.ScaleView.IsZoomed, "linked reset pane " + area.Name);
                    }
                    ((ToolStripMenuItem)form.MainMenuStrip.Items.Find("teacher", true)[0]).PerformClick();
                    ((CheckBox)get("refresh")).Checked = true;
                    get("max0").Text = "3";
                    ((Button)get("apply0")).PerformClick();

                    using (var image = new Bitmap(form.Width, form.Height))
                    {
                        form.DrawToBitmap(image, new Rectangle(Point.Empty, form.Size));
                        using (var thumb = new Bitmap(image, 1280, 1280 * image.Height / image.Width))
                            thumb.Save("ui-check.png");
                    }
                }
                finally { File.Delete(file); }
            }
            catch (Exception ex)
            {
                Console.WriteLine(ex.GetType().FullName + ": " + ex.Message);
                Console.WriteLine(ex.StackTrace);
                Environment.ExitCode = 1;
            }
            finally { form.Close(); }
        };
        Application.Run(form);
        return Environment.ExitCode;
    }
}
