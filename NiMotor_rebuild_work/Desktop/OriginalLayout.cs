using System;
using System.Drawing;
using System.Globalization;
using System.Windows.Forms;
using NiMotor.Core;

namespace NiMotor.Desktop
{
    public sealed partial class MainForm
    {
        readonly RadioButton[,] relayChoices = new RadioButton[3, 2];
        RadioButton stageWithout, stageWith;
        CheckBox saveTransitions;
        ComboBox transitionSeconds, sampleRate;
        TextBox torqueDelta, speedDelta, filterWindow;
        readonly TextBox[] upper = new TextBox[4], lower = new TextBox[4];
        readonly CheckBox[] channelVisible = new CheckBox[4];
        Label clock;
        FlowLayoutPanel toolbar;
        Button applyFilter;
        void BuildOriginalLayout()
        {
            SuspendLayout();
            Text = "NiMotor - 飞轮调速特性参数实验系统";
            Name = "NiMotorMainForm";
            Font = new Font("宋体", 9);
            BackColor = SystemColors.Control;
            Size = new Size(1460, 950);
            MinimumSize = new Size(1170, 760);
            var screen = Screen.FromControl(this).WorkingArea;
            Size = new Size(Math.Min(Width, screen.Width), Math.Min(Height, screen.Height));
            StartPosition = FormStartPosition.CenterScreen;
            var frame = new TableLayoutPanel
            {
                Dock = DockStyle.Fill,
                ColumnCount = 1,
                RowCount = 6,
                Margin = Padding.Empty,
                Padding = Padding.Empty
            };
            frame.RowStyles.Add(new RowStyle(SizeType.Absolute, 26));
            frame.RowStyles.Add(new RowStyle(SizeType.Absolute, 32));
            frame.RowStyles.Add(new RowStyle(SizeType.Absolute, 42));
            frame.RowStyles.Add(new RowStyle(SizeType.Absolute, 25));
            frame.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            frame.RowStyles.Add(new RowStyle(SizeType.Absolute, 25));
            Controls.Add(frame);

            BuildMenu(frame);
            BuildToolbar(frame);
            BuildHeadingAndStatus(frame);
            BuildWorkspace(frame);
            BuildLatestValuesBar(frame);

            AutoScaleDimensions = new SizeF(96, 96);
            AutoScaleMode = AutoScaleMode.Dpi;
            ResumeLayout(true);
        }

        void BuildMenu(TableLayoutPanel frame)
        {
            var menu = new MenuStrip
            {
                Dock = DockStyle.Fill,
                BackColor = SystemColors.Control,
                Padding = new Padding(3, 0, 0, 0)
            };
            MainMenuStrip = menu;
            frame.Controls.Add(menu, 0, 0);
            var file = Menu(menu, "文件(F)");
            Item(file, "实验登录…", Login);
            Item(file, "读取数据文件…", Replay);
            Item(file, "导出缓存数据", () => Run(() =>
            {
                controller.ExportCache();
            }));
            Item(file, "打印预览…", () => plot.PrintPreview());
            Item(file, "退出", () => Close());
            var experiment = Menu(menu, "飞轮实验");
            Item(experiment, "启动 NI 数采", () => Run(controller.StartHardware));
            Item(experiment, "输出配置与启用…", EnableOutputs);
            Item(experiment, "全部断开并关闭采集", StopAll);
            Item(experiment, "保存实验数据", () => Run(controller.RecordFlywheel));
            Item(experiment, "手动定时记录", () => Run(controller.RecordMotor));
            Item(experiment, "取消本段记录", () => controller.CancelRecording());
            Item(experiment, "稳态转速分析…", () =>
            {
                using (var dialog = new AnalysisDialog(controller, root))
                {
                    dialog.ShowDialog(this);
                }
            });
            var view = Menu(menu, "视图(V)");
            var toolToggle = new ToolStripMenuItem("工具栏")
            {
                Checked = true,
                CheckOnClick = true
            };
            toolToggle.CheckedChanged += (o, e) =>
            {
                toolbar.Visible = toolToggle.Checked;
                frame.RowStyles[1].Height = toolToggle.Checked ? 32 : 0;
            };
            view.DropDownItems.Add(toolToggle);
            Item(view, "图表设置…", Settings);
            Item(view, "重置缩放", () => plot.ResetZoom());
            Item(view, "保存图像…", ExportImage);
            var windows = Menu(menu, "窗口(W)");
            Item(windows, "新建波形窗口", PopupPlot);
            Item(windows, "实验曲线", () => views.SelectedIndex = 0);
            Item(windows, "数据表", () => views.SelectedIndex = 1);
            Item(windows, "系统日志", () => views.SelectedIndex = 2);
            var config = Menu(menu, "设置");
            Item(config, "实验参数与标定…", Settings);
            Item(config, "导入原 NiMotor.ini…", ImportIni);
            Item(config, "设置教师密码…", SetPassword);
            Item(config, "锁定参数", () => controller.LockParameters());
            Item(config, "解锁参数…", Unlock);
            var help = Menu(menu, "帮助(H)");
            Item(help, "使用说明", ShowHelp);
            Item(help, "设备与驱动详情", ShowDiagnostics);
            Item(help, "板卡测试 / 性能计时", () =>
            {
                new BoardDialog(controller, readDigital).Show(this);
            });
            Item(help, "关于 NiMotor…", () => Message("飞轮调速特性参数实验系统\r\nNiMotor 1.1.0 · Windows x64", "关于 NiMotor"));
        }

        void BuildToolbar(TableLayoutPanel frame)
        {
            toolbar = new FlowLayoutPanel
            {
                Dock = DockStyle.Fill,
                WrapContents = false,
                Margin = Padding.Empty,
                Padding = new Padding(5, 0, 0, 0)
            };
            frame.Controls.Add(toolbar, 0, 1);
            Button(toolbar, "登录", "Login", Login, 65);
            connect = Button(toolbar, "NI启动", "ConnectHardware", () => Run(controller.StartHardware), 80);
            enable = Button(toolbar, "启用控制…", "EnableOutputs", EnableOutputs, 90);
            Button(toolbar, "全部断开 / 关闭采集", "StopAll", StopAll, 145);
            Button(toolbar, "打开数据", "Replay", Replay, 80);
            Button(toolbar, "数据表", "ShowTable", () => views.SelectedIndex = 1, 70);
            Button(toolbar, "保存图像", "ExportPng", ExportImage, 80);
            Button(toolbar, "参数设置", "Settings", Settings, 80);
            foreach (Control action in toolbar.Controls)
            {
                action.Height = 26;
                action.Margin = new Padding(0, 2, 1, 2);
            }
        }

        void BuildHeadingAndStatus(TableLayoutPanel frame)
        {
            var heading = new TableLayoutPanel
            {
                Dock = DockStyle.Fill,
                ColumnCount = 3,
                RowCount = 1,
                Margin = Padding.Empty
            };
            heading.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            heading.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 185));
            heading.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            heading.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 250));
            frame.Controls.Add(heading, 0, 2);
            clock = new Label
            {
                Dock = DockStyle.Fill,
                Padding = new Padding(8, 1, 0, 0)
            };
            heading.Controls.Add(clock, 0, 0);
            var title = new Label
            {
                Name = "ExperimentTitle",
                Text = "飞轮调速特性参数实验系统",
                ForeColor = Color.Blue,
                Font = new Font("宋体", 18, FontStyle.Bold),
                Dock = DockStyle.Fill,
                TextAlign = ContentAlignment.MiddleLeft
            };
            heading.Controls.Add(title, 1, 0);
            identity.Dock = DockStyle.Fill;
            identity.TextAlign = ContentAlignment.MiddleRight;
            heading.Controls.Add(identity, 2, 0);
            status.Dock = DockStyle.Fill;
            status.BorderStyle = BorderStyle.Fixed3D;
            status.Padding = new Padding(4, 3, 0, 0);
            status.Margin = new Padding(5, 0, 5, 2);
            frame.Controls.Add(status, 0, 3);
        }

        // 左边组织监测标签页，右边组织实验操作和设置。
        void BuildWorkspace(TableLayoutPanel frame)
        {
            var body = new TableLayoutPanel
            {
                Dock = DockStyle.Fill,
                ColumnCount = 2,
                Padding = new Padding(4, 0, 4, 2),
                Margin = Padding.Empty
            };
            body.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 59));
            body.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 41));
            frame.Controls.Add(body, 0, 4);

            BuildMonitorTabs(body);
            BuildControlPanel(body);
        }

        void BuildMonitorTabs(TableLayoutPanel body)
        {
            views.Margin = Padding.Empty;
            var chartPage = new TabPage("飞轮实验监测")
            {
                Padding = new Padding(1)
            };
            plot.Name = "WaveformView";
            chartPage.Controls.Add(plot);
            views.TabPages.Add(chartPage);
            var dataPage = new TabPage("实验数据表");
            dataPage.Controls.Add(table);
            views.TabPages.Add(dataPage);
            var logPage = new TabPage("系统日志");
            logPage.Controls.Add(log);
            views.TabPages.Add(logPage);
            body.Controls.Add(views, 0, 0);
            string[] columnTitles = { "时间 s", "转速 rpm", "转矩 Nm", "阻力 N", "位置 V" };
            foreach (string title in columnTitles)
            {
                table.Columns.Add("col" + table.Columns.Count, title);
            }
        }

        void BuildControlPanel(TableLayoutPanel body)
        {
            var controls = new TableLayoutPanel
            {
                Name = "ExperimentControlPanel",
                Dock = DockStyle.Fill,
                ColumnCount = 2,
                Margin = new Padding(5, 0, 0, 0)
            };
            controls.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 54));
            controls.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 46));
            body.Controls.Add(controls, 1, 0);
            var left = ControlColumn();
            var right = ControlColumn();
            controls.Controls.Add(left, 0, 0);
            controls.Controls.Add(right, 1, 0);
            BuildExperimentControls(left);
            BuildChannelControls(left);
            BuildRecordingControls(right);
            BuildFilterControls(right);
            BuildSamplingControls(right);
        }

        void BuildExperimentControls(FlowLayoutPanel left)
        {
            var stages = ClassicGroup(left, "实验阶段：", "ExperimentStage");
            stageWithout = Stage(stages, "第1步，未安装飞轮", false);
            stageWith = Stage(stages, "第2步，安装飞轮1", true);
            var relays = ClassicGroup(left, "继电器 - DO", "RelayPanels");
            motorOn = Relay(relays, 0, "电动机变频器，继电器1 - P0.0", "电动机");
            var motorGroup = relayChoices[0, 0].Parent;
            var transition = new FlowLayoutPanel
            {
                AutoSize = true,
                WrapContents = false,
                Margin = Padding.Empty
            };
            saveTransitions = new CheckBox
            {
                Text = "保存启停数据",
                AutoSize = true
            };
            transitionSeconds = SettingsDialog.Choice(new object[] { 10, 15, 20, 25, 30, 45, 60, 90, 120 }, 1);
            transitionSeconds.Width = 58;
            transition.Controls.Add(saveTransitions);
            transition.Controls.Add(transitionSeconds);
            transition.Controls.Add(new Label { Text = "秒钟", AutoSize = true, Padding = new Padding(0, 6, 0, 0) });
            motorGroup.Controls.Add(transition);
            saveTransitions.CheckedChanged += (o, e) => UpdateRecordingOptions();
            transitionSeconds.SelectedIndexChanged += (o, e) => UpdateRecordingOptions();
            impactOn = Relay(relays, 2, "曲柄滑块负载，继电器2 - P0.2", "曲轴");
            periodicOn = Relay(relays, 1, "单缸发动机负载，继电器3 - P0.1", "内燃机");
        }

        void BuildChannelControls(FlowLayoutPanel left)
        {
            var ranges = ClassicGroup(left, "曲线显示", "ChannelRanges");
            updateCurve = new CheckBox
            {
                Text = "更新曲线图形",
                Checked = true,
                AutoSize = true
            };
            ranges.Controls.Add(updateCurve);
            updateCurve.CheckedChanged += (o, e) =>
            {
                if (updateCurve.Checked)
                {
                    drawn = -1;
                }
            };
            foreach (int channel in new int[]
            {
                1,
                2,
                0,
                3
            }
            )
            {
                int c = channel;
                var line = new FlowLayoutPanel
                {
                    AutoSize = true,
                    WrapContents = false,
                    Margin = Padding.Empty
                };
                channelVisible[c] = new CheckBox
                {
                    Text = new string[]
                    {
                        "转速",
                        "转矩",
                        "阻力",
                        "位置"
                    }[c],
                    Width = 52,
                    Height = 26
                };
                upper[c] = new TextBox
                {
                    Width = 44
                };
                lower[c] = new TextBox
                {
                    Width = 44
                };
                line.Controls.Add(channelVisible[c]);
                line.Controls.Add(upper[c]);
                line.Controls.Add(lower[c]);
                Button(line, "修改范围", "Range" + c, () => Try(() =>
                {
                    var s = controller.Settings();
                    s.DisplayMax[c] = Double.Parse(upper[c].Text, CultureInfo.InvariantCulture);
                    s.DisplayMin[c] = Double.Parse(lower[c].Text, CultureInfo.InvariantCulture);
                    s.VisibleChannels[c] = channelVisible[c].Checked;
                    controller.ApplySettings(s);
                    upper[c].Modified = lower[c].Modified = false;
                }), 76);
                ranges.Controls.Add(line);
                channelVisible[c].CheckedChanged += (o, e) =>
                {
                    if (!syncing)
                    {
                        Try(() =>
                        {
                            var s = controller.Settings();
                            s.VisibleChannels[c] = channelVisible[c].Checked;
                            controller.ApplySettings(s);
                        });
                    }
                };
            }
        }

        void BuildRecordingControls(FlowLayoutPanel right)
        {
            var recording = ClassicGroup(right, "保存数据长度：曲柄转动", "FlywheelRecordPanel");
            var cycleRow = new FlowLayoutPanel
            {
                AutoSize = true
            };
            cycles = SettingsDialog.Choice(new object[] { 1, 2, 3, 4, 5 }, 2);
            cycles.Width = 76;
            cycleRow.Controls.Add(cycles);
            cycleRow.Controls.Add(new Label { Text = "周", AutoSize = true, Padding = new Padding(0, 6, 0, 0) });
            recording.Controls.Add(cycleRow);
            cycles.SelectedIndexChanged += (o, e) =>
            {
                if (!syncing)
                {
                    Try(() =>
                    {
                        var s = controller.Settings();
                        s.FlywheelCycles = (int)cycles.SelectedItem;
                        controller.ApplySettings(s);
                    });
                }
            };
            recordFlywheel = Button(recording, "保存数据", "RecordFlywheel", () => Run(controller.RecordFlywheel), 150);
            recordFlywheel.Height = 36;
            Button(recording, "取消本段记录", "CancelRecording", () => Try(controller.CancelRecording), 150);
            recordState.AutoSize = true;
            recordState.MaximumSize = new Size(225, 0);
            recording.Controls.Add(recordState);
        }

        void BuildFilterControls(FlowLayoutPanel right)
        {
            var filters = ClassicGroup(right, "采集时信号滤波（Δ参数>0有效）", "SignalFilterPanel");
            var ft = new TableLayoutPanel
            {
                AutoSize = true,
                AutoSizeMode = AutoSizeMode.GrowAndShrink,
                ColumnCount = 2,
                Margin = Padding.Empty
            };
            ft.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            ft.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 55));
            filters.Controls.Add(ft);
            filters.SizeChanged += (o, e) =>
            {
                int width = Math.Max(150, filters.ClientSize.Width - 3);
                ft.MinimumSize = new Size(width, 0);
                ft.MaximumSize = new Size(width, 0);
            };
            torqueDelta = InlineEditor(ft, "转矩 ΔT_Max /Sec：");
            speedDelta = InlineEditor(ft, "转速 ΔW_Max /Sec：");
            filterWindow = InlineEditor(ft, "滑动滤波：窗口宽(<60)");
            applyFilter = Button(filters, "修改", "ApplyFilter", () => Try(() =>
            {
                var s = controller.Settings();
                s.TorqueDelta = Double.Parse(torqueDelta.Text, CultureInfo.InvariantCulture);
                s.SpeedDelta = Double.Parse(speedDelta.Text, CultureInfo.InvariantCulture);
                s.Window = Int32.Parse(filterWindow.Text, CultureInfo.InvariantCulture);
                controller.ApplySettings(s);
                torqueDelta.Modified = speedDelta.Modified = filterWindow.Modified = false;
            }), 90);
        }

        void BuildSamplingControls(FlowLayoutPanel right)
        {
            var rate = ClassicGroup(right, "采样频率：Samps/Sec/Ch", "SamplingPanel");
            sampleRate = SettingsDialog.Choice(new object[] { 10, 20, 50, 100, 200, 250, 500, 1000 }, 7);
            sampleRate.Name = "SamplingRate";
            sampleRate.Width = 115;
            rate.Controls.Add(sampleRate);
            sampleRate.SelectedIndexChanged += (o, e) =>
            {
                if (!syncing)
                {
                    Try(() =>
                    {
                        var s = controller.Settings();
                        s.SampleRate = (int)sampleRate.SelectedItem;
                        controller.ApplySettings(s);
                    });
                }
            };
            recordManual = Button(right, "定时记录", "RecordManual", () => Run(controller.RecordMotor), 125);
            Button(right, "实验参数 / 标定…", "DetailedSettings", Settings, 165);
            Button(right, "稳态转速分析…", "Analysis", () =>
            {
                using (var dialog = new AnalysisDialog(controller, root))
                {
                    dialog.ShowDialog(this);
                }
            }, 165);
            outputState.AutoSize = true;
            outputState.MaximumSize = new Size(230, 0);
            right.Controls.Add(outputState);
            device.AutoSize = true;
            device.MaximumSize = new Size(230, 0);
            right.Controls.Add(device);
        }

        void BuildLatestValuesBar(TableLayoutPanel frame)
        {
            values.Dock = DockStyle.Fill;
            values.Padding = new Padding(5, 4, 0, 0);
            values.AutoEllipsis = true;
            values.BorderStyle = BorderStyle.Fixed3D;
            frame.Controls.Add(values, 0, 5);
        }

        FlowLayoutPanel ControlColumn()
        {
            return new FlowLayoutPanel
            {
                Dock = DockStyle.Fill,
                FlowDirection = FlowDirection.TopDown,
                WrapContents = false,
                AutoScroll = true,
                Margin = Padding.Empty
            };
        }

        FlowLayoutPanel ClassicGroup(FlowLayoutPanel parent, string text, string name)
        {
            var group = new GroupBox
            {
                Name = name,
                Text = text,
                AutoSize = true,
                AutoSizeMode = AutoSizeMode.GrowAndShrink,
                Padding = new Padding(5, 17, 4, 6),
                Margin = new Padding(0, 3, 5, 8)
            };
            var content = new FlowLayoutPanel
            {
                Dock = DockStyle.Fill,
                AutoSize = true,
                AutoSizeMode = AutoSizeMode.GrowAndShrink,
                FlowDirection = FlowDirection.TopDown,
                WrapContents = false,
                Margin = Padding.Empty
            };
            group.Controls.Add(content);
            parent.Controls.Add(group);
            Action fit = () =>
            {
                int width = Math.Max(225, parent.ClientSize.Width - 9);
                group.MinimumSize = new Size(width, 0);
                group.MaximumSize = new Size(width, 0);
                group.Width = width;
                content.MaximumSize = new Size(Math.Max(215, group.Width - 12), 0);
            };
            parent.SizeChanged += (o, e) => fit();
            fit();
            return content;
        }

        RadioButton Stage(Control parent, string text, bool installed)
        {
            var radio = new RadioButton
            {
                Text = text,
                AutoSize = true,
                AutoCheck = false,
                Margin = new Padding(3, 6, 3, 6)
            };
            parent.Controls.Add(radio);
            radio.Click += (o, e) =>
            {
                if (!syncing)
                {
                    Try(() => controller.SetFlywheel(installed));
                }
            };
            return radio;
        }

        RadioButton Relay(FlowLayoutPanel parent, int channel, string title, string noun)
        {
            var group = new GroupBox
            {
                Text = title,
                AutoSize = true,
                AutoSizeMode = AutoSizeMode.GrowOnly,
                Padding = new Padding(3, 17, 3, 5),
                Margin = new Padding(0, 3, 0, 8)
            };
            var panel = new FlowLayoutPanel
            {
                Dock = DockStyle.Fill,
                AutoSize = true,
                FlowDirection = FlowDirection.TopDown,
                WrapContents = false,
                Margin = Padding.Empty
            };
            group.Controls.Add(panel);
            parent.Controls.Add(group);
            parent.SizeChanged += (o, e) =>
            {
                int width = Math.Max(215, parent.ClientSize.Width - 6);
                group.MinimumSize = new Size(width, 0);
                group.Width = width;
            };
            for (int v = 0; v < 2; v++)
            {
                bool on = v == 1;
                var radio = new RadioButton
                {
                    AutoCheck = false,
                    AutoSize = true,
                    Name = channel == 0
                        ? (on ? "MotorOn" : "MotorOff")
                        : channel == 1
                            ? (on ? "PeriodicOn" : "PeriodicOff")
                            : (on ? "ImpactOn" : "ImpactOff"),
                    Text = (on ? "闭合，" : "断开，") + noun + (on ? "转动" : "停转"),
                    Margin = new Padding(3, 5, 3, 5)
                };
                panel.Controls.Add(radio);
                relayChoices[channel, v] = radio;
                radio.Click += (o, e) => Run(() => controller.CommandOutput(channel, on), !on);
                if (on)
                {
                    onButtons.Add(radio);
                }
                else
                {
                    liveButtons.Add(radio);
                }
            }

            // 按原窗口顺序，把断开选项放在投入选项上方。
            panel.Controls.SetChildIndex(relayChoices[channel, 1], 0);
            return relayChoices[channel, 1];
        }

        TextBox InlineEditor(TableLayoutPanel table, string text)
        {
            int row = table.RowCount++;
            var box = new TextBox
            {
                Width = 55,
                Margin = new Padding(0, 3, 0, 3)
            };
            table.Controls.Add(new Label { Text = text, AutoSize = true, Margin = new Padding(0, 6, 2, 3) }, 0, row);
            table.Controls.Add(box, 1, row);
            return box;
        }

        void UpdateRecordingOptions()
        {
            if (syncing)
            {
                return;
            }

            Try(() =>
            {
                var s = controller.Settings();
                s.SaveStartStop = saveTransitions.Checked;
                if (transitionSeconds.SelectedItem != null)
                {
                    s.RecordSeconds = (int)transitionSeconds.SelectedItem;
                }

                controller.ApplySettings(s);
            });
        }

        void RefreshOriginalSettings(DesktopSnapshot snapshot, DesktopSettings s)
        {
            clock.Text = DateTime.Now.ToString("yyyy-MM-dd\r\nHH:mm:ss");
            stageWith.Checked = s.FlywheelAttached;
            stageWithout.Checked = !s.FlywheelAttached;
            bool canChangeStage = snapshot.ParametersUnlocked && !busy && snapshot.RecordingState != "recording";
            stageWithout.Enabled = canChangeStage;
            stageWith.Enabled = canChangeStage;
            saveTransitions.Checked = s.SaveStartStop;
            transitionSeconds.SelectedItem = s.RecordSeconds;
            sampleRate.SelectedItem = s.SampleRate;
            sampleRate.Enabled = snapshot.ParametersUnlocked && !snapshot.Running && !busy;
            saveTransitions.Enabled = transitionSeconds.Enabled = snapshot.ParametersUnlocked && !busy;
            applyFilter.Enabled = snapshot.ParametersUnlocked && !busy && snapshot.RecordingState != "recording";
            SetEditor(torqueDelta, s.TorqueDelta);
            SetEditor(speedDelta, s.SpeedDelta);
            SetEditor(filterWindow, s.Window);
            for (int i = 0; i < 4; i++)
            {
                channelVisible[i].Checked = s.VisibleChannels[i];
                channelVisible[i].Enabled = snapshot.ParametersUnlocked;
                SetEditor(upper[i], s.DisplayMax[i]);
                SetEditor(lower[i], s.DisplayMin[i]);
            }

            for (int i = 0; i < 3; i++)
            {
                for (int v = 0; v < 2; v++)
                {
                    relayChoices[i, v].Checked = snapshot.Outputs[i].HasValue && snapshot.Outputs[i].Value == (v == 1);
                }
            }
        }

        static void SetEditor(TextBox editor, double value)
        {
            if (!editor.Focused && !editor.Modified)
            {
                editor.Text = value.ToString(CultureInfo.InvariantCulture);
            }
        }

        void Login()
        {
            using (var dialog = new LoginDialog(controller.Settings(), controller.Snapshot().Running))
            {
                if (dialog.ShowDialog(this) == DialogResult.OK)
                {
                    Try(() => controller.ApplySettings(dialog.Result));
                }
            }
        }
    }

    public sealed class LoginDialog : Form
    {
        public DesktopSettings Result { get; private set; }

        public LoginDialog(DesktopSettings settings, bool active)
        {
            Text = "实验登录";
            ClientSize = new Size(500, 310);
            Font = new Font("宋体", 10);
            StartPosition = FormStartPosition.CenterParent;
            FormBorderStyle = FormBorderStyle.FixedDialog;
            MaximizeBox = false;
            var id = new TextBox
            {
                Text = settings.StudentId,
                Left = 65,
                Top = 30,
                Width = 145,
                Enabled = !active
            };
            var name = new TextBox
            {
                Text = settings.UserName,
                Left = 65,
                Top = 75,
                Width = 145,
                Enabled = !active
            };
            Controls.Add(new Label { Text = "学号：", Left = 12, Top = 33, AutoSize = true });
            Controls.Add(id);
            Controls.Add(new Label { Text = "姓名：", Left = 12, Top = 78, AutoSize = true });
            Controls.Add(name);
            var box = new GroupBox
            {
                Text = "AI 通道接线方式",
                Left = 240,
                Top = 19,
                Width = 240,
                Height = 140
            };
            Controls.Add(box);
            var choices = new RadioButton[3];
            for (int i = 0; i < 3; i++)
            {
                choices[i] = new RadioButton
                {
                    Text = new string[]
                    {
                        "缺省设置 Default",
                        "单端输入 RSE",
                        "差分输入 Diff"
                    }[i],
                    Left = 15,
                    Top = 28 + i * 32,
                    Width = 210,
                    Checked = settings.TerminalModeValue == (int)new TerminalMode[]
                    {
                        TerminalMode.Default,
                        TerminalMode.Rse,
                        TerminalMode.Differential
                    }[i],
                    Enabled = !active
                };
                box.Controls.Add(choices[i]);
            }

            Controls.Add(new Label
            {
                Text = "实验数据保存文件夹：\r\n"
                    + "本程序目录\\Dat\\学号-姓名",
                Left = 15,
                Top = 180,
                Width = 465,
                Height = 50,
                BorderStyle = BorderStyle.Fixed3D
            });
            var enter = new Button
            {
                Text = "进入实验系统",
                Left = 90,
                Top = 250,
                Width = 150,
                Height = 30
            };
            Controls.Add(enter);
            var cancel = new Button
            {
                Text = "退出",
                DialogResult = DialogResult.Cancel,
                Left = 280,
                Top = 250,
                Width = 125,
                Height = 30
            };
            Controls.Add(cancel);
            CancelButton = cancel;
            enter.Click += (o, e) =>
            {
                try
                {
                    var next = settings.Clone();
                    next.StudentId = id.Text.Trim();
                    next.UserName = name.Text.Trim();
                    for (int i = 0; i < 3; i++)
                    {
                        if (choices[i].Checked)
                        {
                            next.TerminalModeValue = (int)new TerminalMode[]
                            {
                                TerminalMode.Default,
                                TerminalMode.Rse,
                                TerminalMode.Differential
                            }[i];
                        }
                    }

                    next.Validate();
                    Result = next;
                    DialogResult = DialogResult.OK;
                }
                catch (Exception error)
                {
                    MessageBox.Show(this, error.Message, "登录信息有误");
                }
            };
        }
    }
}
