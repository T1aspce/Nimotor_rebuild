using System;
using System.IO;
using System.Drawing;
using System.Diagnostics;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace NiMotor
{
    public partial class MainForm : Form
    {
        private const int TestRateHz = 600;
        private const int TestPeriodMs = 2000;
        private const int TestBlockSize = TestRateHz * TestPeriodMs / 1000;

        private readonly Timer clockTimer = new Timer { Interval = 1000 };
        private readonly Timer startup = new Timer { Interval = 3000 };
        private bool active, simulated, stopping, closing;
        private volatile Tuple<int, int, int> filterSettings = Tuple.Create(1000, 10, 16);
        private InputQueue inputs;
        internal int ReceivedBlocks
        {
            get
            {
                return inputs == null ? 0 : inputs.Received;
            }
        }
        private int recordingTarget;
        private string recordingNotice;
        private Recording recording;
        private System.Threading.CancellationTokenSource testStop;
        internal AnalogCard.Identity ActiveCard
        {
            get; private set;
        }
        private readonly SampleClock inputClock = new SampleClock();
        private Task session = Task.CompletedTask;
        private string source;
        private string replaySource;
        // simulated 只表示软件正弦测试。文件名还需要标识驱动提供的模拟设备。
        private bool simulatedSource;
        private string[] beforeTest;

        private bool useDesktop = true;

        internal void ApplySettings(ExperimentSettings options)
        {
            // 配置顺序是默认、单端、差分，界面顺序是单端、差分、默认。
            wire.SelectedIndex = (options.Wiring + 2) % 3;
            cycles.SelectedItem = options.Cycles.ToString();
            seconds.SelectedItem = options.Seconds.ToString();
            saveTransition.Checked = options.SaveTransition;
            UpdateControls();
        }

        internal ExperimentSettings ReadSettings()
        {
            return new ExperimentSettings
            {
                Wiring = (wire.SelectedIndex + 1) % 3,
                Cycles = int.Parse((string)cycles.SelectedItem),
                Seconds = int.Parse((string)seconds.SelectedItem),
                SaveTransition = saveTransition.Checked
            };
        }

        public bool Login()
        {
            using (var dialog = new ExperimentLogin())
            {
                dialog.Populate(studentId.Text, studentName.Text, wire.SelectedIndex, useDesktop, !active);
                if (dialog.ShowDialog(this) != DialogResult.OK)
                    return false;
                studentId.Text = dialog.StudentId;
                studentName.Text = dialog.StudentName;
                useDesktop = dialog.OnDesktop;
                wire.SelectedIndex = dialog.Wiring;
                return true;
            }
        }

        internal string PerformanceText { get; private set; } = "尚未收到采集数据。";

        private int windowNumber = 1;
        private void AdjustToolbar(object sender, EventArgs e)
        {
            bool below = dockBelow.Checked;
            bool visible = showTools.Checked;
            int height = curveTools.Height;
            int top = toggleLog.Checked ? status.Bottom : status.Top;
            int bottom = ClientSize.Height - bottomBar.Height;
            curveTools.Anchor = AnchorStyles.Left | AnchorStyles.Right | (below ? AnchorStyles.Bottom : AnchorStyles.Top);
            curveTools.Top = below ? bottom - height : top;
            curveTools.Visible = visible;
            int y = top + (visible && !below ? height : 0);
            int end = bottom - (visible && below ? height : 0);
            int gap = Math.Max(1, DeviceDpi / 48);
            settings.SetBounds(settings.Left, y + gap, settings.Width, end - y - 2 * gap);
            scope.SetBounds(scope.Left, y + 2 * gap, scope.Width, end - y - 3 * gap);
        }

        private void ShowCurveWindow()
        {
            string title = "飞轮调速实验  " + (++windowNumber);
            var viewer = new Form { Text = title, Width = 900, Height = 620 };
            viewer.Controls.Add(scope.CreateViewer());
            var tab = new ToolStripButton(title) { DisplayStyle = ToolStripItemDisplayStyle.Text };
            curveTools.Items.Insert(curveTools.Items.IndexOf(addCurve), tab);
            var entry = new ToolStripMenuItem(title);
            windowsMenu.DropDownItems.Add(entry);
            entry.Click += delegate
            {
                tab.PerformClick();
            };
            tab.Click += delegate
            {
                if (viewer.WindowState == FormWindowState.Minimized)
                    viewer.WindowState = FormWindowState.Normal;
                viewer.Show();
                viewer.Activate();
            };
            viewer.Activated += delegate
            {
                SelectCurve(tab);
            };
            viewer.FormClosed += delegate
            {
                windowsMenu.DropDownItems.Remove(entry);
                entry.Dispose();
                curveTools.Items.Remove(tab);
                tab.Dispose();
                if (!closing && !IsDisposed)
                    SelectCurve(mainCurve);
            };
            viewer.Show(this);
        }

        private void SelectCurve(ToolStripButton activeTab)
        {
            foreach (ToolStripItem item in curveTools.Items)
                if (item is ToolStripButton)
                    ((ToolStripButton)item).Checked = item == activeTab;
        }

        private void BindAppearance()
        {
            var styles = new[] { classic, officeXp, windowsXp, office03, vs05, vs08, blue07, black07, silver07, aqua07 };
            var colors = new[] { SystemColors.Control, Color.Lavender, Color.LightSteelBlue, Color.LightSkyBlue,
                Color.Gainsboro, Color.PaleGoldenrod, Color.LightBlue, Color.FromArgb(55,55,60), Color.Silver, Color.PaleTurquoise };
            for (int i = 0; i < styles.Length; i++)
            {
                int index = i;
                styles[i].Click += delegate
                {
                    foreach (var item in styles)
                        item.Checked = item == styles[index];
                    office07.Checked = index >= 6;
                    Color accent = colors[index];
                    menu.RenderMode = curveTools.RenderMode = bottomBar.RenderMode = ToolStripRenderMode.System;
                    menu.BackColor = curveTools.BackColor = bottomBar.BackColor = accent;
                    menu.ForeColor = curveTools.ForeColor = bottomBar.ForeColor = index == 7 ? Color.White : SystemColors.ControlText;
                    BackColor = settings.BackColor = ControlPaint.LightLight(accent);
                };
            }
        }

        public MainForm()
        {
            // 先继承窗体字体，避免嵌套标签在 DPI 缩放后再次调整大小。
            Font = new System.Drawing.Font("宋体", 11F);
            InitializeComponent();
            BindAppearance();
            BindTeachingOptions();
            BindAcquisitionControls();
            BindWindowCommands();
            UpdateControls();
        }

        private void BindTeachingOptions()
        {
            // 三组开关仅记录教学选择，不向设备发送输出信号。
            foreach (RadioButton option in new[] { relay0On, relay0Off, relay1On, relay1Off, relay2On, relay2Off })
            {
                RadioButton relayOption = option;
                relayOption.CheckedChanged += delegate
                {
                    if (relayOption.Checked)
                        Log("模拟选择（无硬件输出）  " + relayOption.Text);
                };
            }
        }

        private void BindAcquisitionControls()
        {
            performance.Click += delegate
            {
                MessageBox.Show(this, PerformanceText, "性能测试", MessageBoxButtons.OK, MessageBoxIcon.Information);
            };
            rate.SelectedIndex = 7;
            wire.SelectedIndex = 0;
            cycles.SelectedIndex = 2;
            seconds.SelectedIndex = 1;
            BindRange(0, visible0, min0, max0, apply0);
            BindRange(1, visible1, min1, max1, apply1);
            BindRange(2, visible2, min2, max2, apply2);
            BindRange(3, visible3, min3, max3, apply3);
            reset.Click += delegate
            {
                scope.ResetView();
            };
            restore.Click += delegate
            {
                scope.ResetView();
            };
            teacher.CheckOnClick = true;
            teacher.CheckedChanged += delegate
            {
                filter.Enabled = !teacher.Checked;
            };
            modify.Click += ApplyFilter;
            start.Click += delegate
            {
                Begin(false);
            };
            stop.Click += async delegate { await EndSession(); };
            startInput.Click += delegate
            {
                start.PerformClick();
            };
            stopInput.Click += delegate
            {
                stop.PerformClick();
            };
            test.Click += async delegate
            {
                bool wasTesting = simulated;
                await EndSession();
                if (!closing && !wasTesting)
                    Begin(true);
            };
            rate.SelectionChangeCommitted += async delegate
            {
                if (!active || simulated || ActiveCard == null || stopping || recording != null)
                    return;
                var selected = ActiveCard;
                await EndSession();
                if (!closing)
                    Begin(false, selected);
            };
            save.Click += delegate
            {
                Save(false);
            };
            transition.Click += delegate
            {
                Save(true);
            };
            saveTransition.CheckedChanged += delegate
            {
                UpdateControls();
            };
        }

        private void BindWindowCommands()
        {
            login.Click += delegate
            {
                bool resume = startup.Enabled;
                startup.Stop();
                Login();
                if (resume)
                    startup.Start();
            };
            open.Click += OpenFile;
            loadData.Click += OpenFile;
            previousLog.Click += delegate
            {
                ShowEntry(historyIndex - 1);
            };
            nextLog.Click += delegate
            {
                ShowEntry(historyIndex + 1);
            };
            toggleLog.CheckedChanged += delegate
            {
                bool visible = toggleLog.Checked;
                previousLog.Visible = nextLog.Visible = status.Visible = visible;
                AdjustToolbar(this, EventArgs.Empty);
            };
            toggleStatus.CheckedChanged += delegate
            {
                bottomBar.Visible = toggleStatus.Checked;
            };
            wire.SelectedIndexChanged += delegate
            {
                wiringState.Text = wire.Text;
            };
            showTools.CheckedChanged += AdjustToolbar;
            dockBelow.CheckedChanged += AdjustToolbar;
            Load += AdjustToolbar;
            newWindow.Click += delegate
            {
                ShowCurveWindow();
            };
            addCurve.Click += delegate
            {
                ShowCurveWindow();
            };
            mainWindow.Click += delegate
            {
                mainCurve.PerformClick();
            };
            mainCurve.Click += delegate
            {
                foreach (Form window in OwnedForms)
                    if (window.Controls.Count == 1 && window.Controls[0] is Scope)
                        window.Hide();
                SelectCurve(mainCurve);
                scope.Focus();
            };
            about.Click += delegate
            {
                MessageBox.Show(this, "飞轮调速特性参数实验系统\nNiMotor 教学重建版\n\nUSB-6001 四通道模拟量输入。\n滚轮或拖选缩放，双击复原。\n正弦测试不代表实卡信号。", "关于 NiMotor", MessageBoxButtons.OK, MessageBoxIcon.Information);
            };
            quit.Click += delegate
            {
                Close();
            };
            startup.Tick += delegate
            {
                Begin(false);
            };
            clockTimer.Tick += delegate
            {
                clock.Text = DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss");
            };
            Shown += delegate
            {
                clock.Text = DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss");
                clockTimer.Start();
                Log("3 秒后自动启动模拟量输入采集");
                startup.Start();
                UpdateControls();
            };
            FormClosing += ClosingForm;
            Disposed += delegate
            {
                startup.Dispose();
                clockTimer.Dispose();
            };
        }

        private void BindRange(int line, CheckBox show, TextBox lower, TextBox upper, Button apply)
        {
            show.CheckedChanged += delegate
            {
                scope.SetVisible(line, show.Checked);
            };
            apply.Click += delegate
            {
                double lo, hi;
                if (!double.TryParse(lower.Text, out lo) || !double.TryParse(upper.Text, out hi) ||
                    !(lo < hi) || double.IsInfinity(hi - lo))
                {
                    Log("范围无效：左侧为上限，右侧为下限，上限须大于下限。");
                    return;
                }
                scope.Configure(line, show.Checked, lo, hi);
            };
        }

        private void ApplyFilter(object sender, EventArgs e)
        {
            int s, t, w;
            if (!int.TryParse(speed.Text, out s) || !int.TryParse(torque.Text, out t) || !int.TryParse(window.Text, out w))
            {
                Log("请输入整数滤波参数。");
                return;
            }
            int width = Math.Max(1, Math.Min(60, w));
            filterSettings = Tuple.Create(s, t, width);
            window.Text = width.ToString();
            Log("滤波参数已更新");
        }

        private readonly System.Collections.Generic.List<string> history = new System.Collections.Generic.List<string>();
        private int historyIndex = -1;
        private bool replaceProgress;

        private void Log(string message, bool progress = false)
        {
            bool follow = historyIndex == history.Count - 1;
            string entry = DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss.fff") + "   " + message;
            if (progress && replaceProgress)
                history[history.Count - 1] = entry;
            else
                history.Add(entry);
            replaceProgress = progress;
            if (history.Count > 200)
            {
                history.RemoveAt(0);
                historyIndex--;
            }
            ShowEntry(follow || !progress ? history.Count - 1 : Math.Max(0, historyIndex));
        }

        private void ShowEntry(int index)
        {
            if (index < 0 || index >= history.Count)
                return;
            historyIndex = index;
            status.Text = history[index];
            previousLog.Enabled = index > 0;
            nextLog.Enabled = index + 1 < history.Count;
        }

        private void UpdateControls()
        {
            deviceState.Text = stopping ? "正在停止采集" : active ? source ?? "正在连接…" : startup.Enabled ? "准备采集" : replaySource ?? "已停止采集";
            wiringState.Text = wire.Text;
            bool idle = !active && !stopping;
            bool free = recording == null && !stopping;
            wire.Enabled = start.Enabled = idle;
            stop.Enabled = !stopping && (active || startup.Enabled);
            startInput.Enabled = start.Enabled;
            stopInput.Enabled = stop.Enabled;
            test.Checked = simulated;
            rate.Enabled = free && (!active || ActiveCard != null);
            save.Enabled = active && free && source != null;
            seconds.Enabled = free && saveTransition.Checked;
            transition.Enabled = save.Enabled && seconds.Enabled;
            login.Enabled = student.Enabled = open.Enabled = loadData.Enabled = test.Enabled = free;
            saveTransition.Enabled = cycles.Enabled = steps.Enabled = free;
        }

        private void Begin(bool simulation, AnalogCard.Identity selected = null)
        {
            startup.Stop();
            if (active || closing || stopping)
                return;
            if (selected == null)
                inputClock.Reset();
            if (simulation)
            {
                if (beforeTest == null)
                    beforeTest = new[] { min0.Text, max0.Text, min1.Text, max1.Text, min2.Text, max2.Text, min3.Text, max3.Text };
                // 保持原版缓存顺序，仅在软件测试期间扩展坐标范围。
                min0.Text = min1.Text = min3.Text = "0";
                max0.Text = "200";
                max1.Text = "1600";
                min2.Text = "-4";
                max2.Text = "4";
                max3.Text = "320";
                scope.Configure(0, visible0.Checked, 0, 200);
                scope.Configure(1, visible1.Checked, 0, 1600);
                scope.Configure(2, visible2.Checked, -4, 4);
                scope.Configure(3, visible3.Checked, 0, 320);
            }
            else
                RestoreRanges();
            simulated = simulation;
            active = true;
            source = null;
            recordingNotice = null;
            captureProgress.Value = 0;
            replaySource = null;
            PerformanceText = simulation ? "正弦测试使用软件信号。" : "等待采集数据。";
            scope.ClearData();
            refresh.Checked = true;
            Log(simulation ? "正弦测试（软件模拟）" : "正在连接 USB-6001…");
            UpdateControls();
            int terminal = wire.SelectedIndex == 0 ? AnalogCard.SingleEnded
                : wire.SelectedIndex == 1 ? AnalogCard.Differential : AnalogCard.DefaultTerminal;
            session = Run(simulation, int.Parse(rate.Text), terminal, selected);
        }

        private void RestoreRanges()
        {
            if (beforeTest == null)
                return;
            min0.Text = beforeTest[0];
            max0.Text = beforeTest[1];
            min1.Text = beforeTest[2];
            max1.Text = beforeTest[3];
            min2.Text = beforeTest[4];
            max2.Text = beforeTest[5];
            min3.Text = beforeTest[6];
            max3.Text = beforeTest[7];
            beforeTest = null;
            apply0.PerformClick();
            apply1.PerformClick();
            apply2.PerformClick();
            apply3.PerformClick();
        }

        private async Task Run(bool simulation, int requested, int terminal, AnalogCard.Identity selected)
        {
            Acquisition device = null;
            long samples = 0;
            if (simulation)
                testStop = new System.Threading.CancellationTokenSource();
            var cadence = simulation ? System.Diagnostics.Stopwatch.StartNew() : null;
            long tick = TestPeriodMs;
            var sampleClock = simulation ? new SampleClock() : inputClock;
            string message = "已停止";
            try
            {
                if (!simulation)
                {
                    device = await Task.Run(() => new Acquisition(requested, terminal));
                    if (stopping)
                        return;
                    await Task.Run(() => device.Card.Start(selected));
                    ActiveCard = device.Card.CurrentIdentity;
                    if (stopping)
                        return;
                    inputs = new InputQueue(() =>
                    {
                        var settings = filterSettings;
                        return device.ReadTimed(settings.Item1, settings.Item2, settings.Item3);
                    });
                }
                double hz = simulation ? TestRateHz : device.Card.ActualRate;
                simulatedSource = simulation || device.Card.Simulated;
                source = simulation ? "正弦测试（软件模拟）" : device.Card.Name + (device.Card.Simulated ? "（NI 模拟设备）" : "（实体卡）");
                source += "   " + hz.ToString("0.###") + " Hz";
                Log(source);
                UpdateControls();
                while (!stopping)
                {

                    InputBatch batch = null;
                    double[][] block;
                    if (simulation)
                    {
                        // 界面忙时跳过已错过的定时点，避免连续补发多批模拟信号。
                        await Task.Delay((int)Math.Max(1, tick - cadence.ElapsedMilliseconds), testStop.Token);
                        if (stopping)
                            break;
                        tick = Math.Max(tick + TestPeriodMs, (cadence.ElapsedMilliseconds / TestPeriodMs + 1) * TestPeriodMs);
                        block = TestBlock(samples);
                    }
                    else
                    {
                        batch = await inputs.NextAsync();
                        block = batch?.Values;
                    }
                    long delivered = Stopwatch.GetTimestamp();
                    if (stopping || block == null)
                        break;
                    double[] time = sampleClock.Take(block[0].Length, hz);
                    samples += time.Length;
                    // 在整批到达时决定是否写入。暂停绘图只影响显示，录制继续。
                    if (recording != null)
                        RecordBlock(time, block);
                    else if (recordingNotice == null)
                        Log(source + "   每通道已采集 " + samples + " 点", true);
                    long plotStart = Stopwatch.GetTimestamp();
                    if (refresh.Checked)
                        scope.Plot(time, block);
                    if (batch != null)
                    {
                        long end = Stopwatch.GetTimestamp();
                        double f = Stopwatch.Frequency;
                        PerformanceText = string.Format("{0}\n每通道 {1} 点（秒）\n\n总耗时    {2:F6}\n读卡含等待    {3:F6}\n换算与滤波    {4:F6}\n等待界面    {5:F6}\n时间与保存    {6:F6}\n图表更新    {7}",
                            source, time.Length, (end - batch.Start) / f, (batch.ReadEnd - batch.Start) / f,
                            (batch.Converted - batch.ReadEnd) / f, (delivered - batch.Converted) / f, (plotStart - delivered) / f,
                            refresh.Checked ? ((end - plotStart) / f).ToString("F6") : "已暂停");
                    }
                }
            }
            catch (OperationCanceledException) when (simulation && stopping) { }
            catch (Exception ex) { message = "采集已停止：" + ex.Message; }
            finally
            {
                if (recording != null)
                {
                    message += "；" + FinishPartial();
                }
                if (testStop != null)
                {
                    testStop.Dispose();
                    testStop = null;
                }
                if (inputs != null)
                {
                    await inputs.StopAsync();
                    inputs = null;
                }
                try
                {
                    if (device != null)
                        device.Dispose();
                }
                catch (Exception ex) { message += ex.Message; }
                ActiveCard = null;
                active = stopping = simulated = false;
                source = null;
                Log(message);
                UpdateControls();
            }
        }

        private static double[][] TestBlock(long offset)
        {
            // 每批包含两个完整周期。这里直接生成显示值，不经过实卡电压换算。
            var v = new[] { new double[TestBlockSize], new double[TestBlockSize], new double[TestBlockSize], new double[TestBlockSize] };
            for (int i = 0; i < TestBlockSize; i++)
            {
                double phase = (offset + i) * (2 * Math.PI / TestRateHz);
                v[0][i] = (float)(3 * Math.Sin(phase));
                v[1][i] = v[0][i] > 0 ? 180 : 20;
                v[2][i] = (float)(800 + 800 * Math.Sin(phase + Math.PI / 2));
                v[3][i] = v[2][i] > 800 ? 300 : 60;
            }
            return v;
        }

        private async Task EndSession()
        {
            startup.Stop();
            if (active)
            {
                stopping = true;
                inputs?.RequestStop();
                Log("正在停止采集…");
                UpdateControls();
                testStop?.Cancel();
                await session;
            }
            else
            {
                Log("已停止");
                UpdateControls();
            }
        }

        private async void ClosingForm(object sender, FormClosingEventArgs e)
        {
            startup.Stop();
            if (!active)
                return;
            e.Cancel = true;
            if (closing)
                return;
            closing = true;
            await EndSession();
            Close();
        }

        private string FinishPartial()
        {
            captureProgress.Value = 0;
            var pending = recording;
            recording = null;
            string notice = "录制未完成，目标文件未更新。";
            try
            {
                pending.Dispose();
            }
            catch (Exception ex) { notice += ex.Message; }
            if (File.Exists(pending.PartialPath))
                notice += "临时数据：" + pending.PartialPath;
            return notice;
        }

        private void RecordBlock(double[] time, double[][] block)
        {
            try
            {
                bool done = recording.Write(time, block);
                captureProgress.Value = recording.Count;
                if (!done)
                {
                    Log(source + "   保存中：" + recording.Count + " / " + recordingTarget, true);
                    return;
                }
                recordingNotice = "文件保存完毕，共 " + recording.Count + " 点/通道";
                recording = null;
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException)
            {
                recordingNotice = FinishPartial() + " " + ex.Message;
            }
            Log(source + "   " + recordingNotice);
            UpdateControls();
        }

        internal void StartRecording(string path, int duration)
        {
            if (!active || stopping || source == null || recording != null)
                throw new InvalidOperationException("当前无法开始录制。");
            recordingTarget = checked(duration * (simulated ? TestRateHz : int.Parse(rate.Text)));
            recording = new Recording(path, recordingTarget);
            captureProgress.Value = 0;
            captureProgress.Maximum = recordingTarget;
            recordingNotice = null;
            Log(source + "   等待下一批数据");
            UpdateControls();
        }

        internal static string DefaultFileName(string id, string name, string tag, bool simulation, DateTime stamp)
        {
            string prefix = id.Trim() + "_" + name.Trim() + "_";
            foreach (char c in Path.GetInvalidFileNameChars())
                prefix = prefix.Replace(c, '_');
            return (simulation ? "模拟_" : "") + prefix + tag + stamp.ToString("__MMdd-HHmm", System.Globalization.CultureInfo.InvariantCulture) + ".csv";
        }

        private void Save(bool timed)
        {
            if (!active || recording != null || stopping)
                return;
            // 将实验周数折算为整秒，1 至 5 周分别记录 2、4、6、7、9 秒。
            int duration = timed ? int.Parse(seconds.Text) : (int)Math.Ceiling(int.Parse(cycles.Text) * 12.0 / 7);
            string tag = step0.Checked ? "FW0" : "FW1";
            if (timed)
            {
                var choice = MessageBox.Show(this, "仅记录输入，不控制电机。是：启动段；否：停机段。", "记录启停段", MessageBoxButtons.YesNoCancel);
                if (choice == DialogResult.Cancel)
                    return;
                tag = choice == DialogResult.Yes ? "MEOn" : "MEOff";
            }
            using (var dialog = new SaveFileDialog { Filter = "实验数据 (*.csv)|*.csv", DefaultExt = "csv" })
            {
                if (!active || source == null)
                    return;
                try
                {
                    dialog.InitialDirectory = ExperimentLogin.DirectoryFor(studentId.Text, studentName.Text, useDesktop);
                    Directory.CreateDirectory(dialog.InitialDirectory);
                }
                catch (Exception ex) { Log(ex.Message); return; }
                dialog.FileName = DefaultFileName(studentId.Text, studentName.Text, tag, simulatedSource, DateTime.Now);
                if (dialog.ShowDialog(this) != DialogResult.OK || !active || stopping)
                    return;
                try
                {
                    StartRecording(dialog.FileName, duration);
                }
                catch (Exception ex) { Log(ex.Message); }
            }
        }

        private async void OpenFile(object sender, EventArgs e)
        {
            bool resumeStartup = startup.Enabled;
            startup.Stop();
            using (var dialog = new OpenFileDialog { Filter = "实验数据 (*.csv)|*.csv|未完成的录制 (*.partial)|*.partial" })
            {
                try
                {
                    string folder = ExperimentLogin.DirectoryFor(studentId.Text, studentName.Text, useDesktop);
                    if (Directory.Exists(folder))
                        dialog.InitialDirectory = folder;
                }
                catch (ArgumentException) { /* Still allow opening another student's file. */ }
                try
                {
                    if (dialog.ShowDialog(this) == DialogResult.OK)
                    {
                        await ReplayFile(dialog.FileName);
                        return;
                    }
                }
                catch (Exception ex) { Log(ex.Message); }
                if (resumeStartup && !active && !closing)
                    startup.Start();
                UpdateControls();
            }
        }

        internal async Task ReplayFile(string path)
        {
            if (recording != null)
                throw new InvalidOperationException("请等待录制结束。");
            double[] time;
            double[][] values;
            Recording.Load(path, out time, out values);
            await EndSession();
            if (closing)
                return;
            RestoreRanges();
            scope.Replay(time, values);
            captureProgress.Value = 0;
            string name = Path.GetFileName(path);
            string label = name.EndsWith(".partial", StringComparison.OrdinalIgnoreCase) ? "未完成录制回放：" : "文件回放：";
            replaySource = label + name;
            UpdateControls();
            Log(deviceState.Text + "   " + time.Length + " 点/通道");
        }
    }
}
