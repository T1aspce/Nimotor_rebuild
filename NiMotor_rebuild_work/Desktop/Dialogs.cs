using System;
using System.Drawing;
using System.Globalization;
using System.Linq;
using System.Windows.Forms;
using NiMotor.Core;

namespace NiMotor.Desktop
{
    public sealed class SettingsDialog : Form
    {
        readonly DesktopSettings original;
        readonly NumericUpDown rateWindow;
        readonly NumericUpDown speedDelta;
        readonly NumericUpDown torqueDelta;
        readonly NumericUpDown displaySeconds;
        readonly NumericUpDown cycles;
        readonly NumericUpDown duration;
        readonly NumericUpDown maxRpm;
        readonly NumericUpDown maxTorque;
        readonly NumericUpDown maxForce;
        readonly ComboBox rate, mode;
        readonly CheckBox grid, autoRecord, calibrated, limits;
        readonly TextBox student, name;
        readonly TextBox title;
        readonly Button background, gridColor, axisColor;
        readonly Button[] channelColor = new Button[4];
        readonly NumericUpDown fontSize, lineWidth;
        readonly CheckBox dashed, markers;
        readonly NumericUpDown[] gain = new NumericUpDown[3];
        readonly NumericUpDown[] offset = new NumericUpDown[3];
        readonly NumericUpDown[] low = new NumericUpDown[4];
        readonly NumericUpDown[] high = new NumericUpDown[4];
        readonly CheckBox[] visible = new CheckBox[4];
        public DesktopSettings Result { get; private set; }

        public static NumericUpDown Number(double value, double min, double max, int decimals)
        {
            return new NumericUpDown
            {
                Minimum = (decimal)min,
                Maximum = (decimal)max,
                DecimalPlaces = decimals,
                Value = (decimal)value,
                Width = 145,
                Increment = decimals > 0 ? .1M : 1
            };
        }

        public static ComboBox Choice(object[] choices, int selected)
        {
            var c = new ComboBox
            {
                DropDownStyle = ComboBoxStyle.DropDownList,
                Width = 220
            };
            c.Items.AddRange(choices);
            c.SelectedIndex = selected;
            return c;
        }

        public static TableLayoutPanel Table()
        {
            return new TableLayoutPanel
            {
                Dock = DockStyle.Top,
                AutoSize = true,
                ColumnCount = 2,
                Padding = new Padding(16)
            };
        }

        public static void Row(TableLayoutPanel table, string label, Control input)
        {
            int row = table.RowCount++;
            table.Controls.Add(new Label
            {
                Text = label,
                AutoSize = true,
                MaximumSize = new Size(315, 0),
                Margin = new Padding(4, 8, 16, 8)
            }, 0, row);
            input.Margin = new Padding(4, 5, 4, 5);
            table.Controls.Add(input, 1, row);
        }

        public SettingsDialog(DesktopSettings s, bool active)
        {
            original = s.Clone();
            Text = "实验参数 / 图表 / 标定";
            Size = new Size(760, 710);
            MinimumSize = new Size(690, 600);
            StartPosition = FormStartPosition.CenterParent;
            Font = new Font("Microsoft YaHei UI", 9);
            var tabs = new TabControl
            {
                Dock = DockStyle.Fill
            };
            Controls.Add(tabs);
            var bottom = new FlowLayoutPanel
            {
                Dock = DockStyle.Bottom,
                Height = 53,
                FlowDirection = FlowDirection.RightToLeft,
                Padding = new Padding(10)
            };
            Controls.Add(bottom);
            var save = new Button
            {
                Text = "保存参数",
                AutoSize = true
            };
            var cancel = new Button
            {
                Text = "取消",
                DialogResult = DialogResult.Cancel
            };
            bottom.Controls.Add(save);
            bottom.Controls.Add(cancel);
            CancelButton = cancel;
            var input = Tab(tabs, "采集与记录");
            student = new TextBox
            {
                Text = s.StudentId,
                Width = 220,
                Enabled = !active
            };
            name = new TextBox
            {
                Text = s.UserName,
                Width = 220,
                Enabled = !active
            };
            Row(input, "学号 / 操作员编号", student);
            Row(input, "姓名", name);
            int[] rates =
            {
                10,
                20,
                50,
                100,
                200,
                250,
                500,
                1000
            };
            rate = Choice(rates.Cast<object>().ToArray(), Array.IndexOf(rates, s.SampleRate));
            rate.Enabled = !active;
            Row(input, "采样率 Hz（四通道）", rate);
            int selectedMode = s.TerminalModeValue == (int)TerminalMode.Rse
                ? 0
                : s.TerminalModeValue == (int)TerminalMode.Default ? 1 : 2;
            mode = Choice(new object[] { "RSE 单端（说明书）", "Default 驱动默认", "DIFF 差分" }, selectedMode);
            mode.Enabled = !active;
            Row(input, "输入接线模式", mode);
            speedDelta = Number(s.SpeedDelta, -100000, 100000, 3);
            torqueDelta = Number(s.TorqueDelta, -10000, 10000, 3);
            rateWindow = Number(s.Window, 1, 60, 0);
            Row(input, "转速限幅参数（≤0关闭该通道滤波）", speedDelta);
            Row(input, "转矩限幅参数（≤0关闭该通道滤波）", torqueDelta);
            Row(input, "移动平均窗口（1—60）", rateWindow);
            cycles = Number(s.FlywheelCycles, 1, 5, 0);
            duration = Number(s.RecordSeconds, 10, 120, 0);
            Row(input, "飞轮记录周期数（按原软件固定时长）", cycles);
            Row(input, "启停记录秒数（10/15/20/25/30/45/60/90/120）", duration);
            autoRecord = new CheckBox
            {
                Text = "电机启停时自动记录",
                Checked = s.SaveStartStop,
                AutoSize = true
            };
            Row(input, "启停数据", autoRecord);
            Row(input, "说明", new Label
            {
                Text = "真实通道固定为 Dev1/ai0:3，±10V。\r\n"
                    + "RSE 是说明书记载，并非自动识别接线。\r\n"
                    + "改采样率、模式、身份前需停止采集。",
                AutoSize = true,
                MaximumSize = new Size(330, 0)
            });
            var plot = Tab(tabs, "波形显示");
            string[] titles =
            {
                "转速 rpm",
                "转矩 Nm",
                "负载 N",
                "位置 V"
            };
            for (int i = 0; i < 4; i++)
            {
                visible[i] = new CheckBox
                {
                    Text = titles[i] + " 显示",
                    Checked = s.VisibleChannels[i],
                    AutoSize = true
                };
                Row(plot, "曲线 " + (i + 1), visible[i]);
                var line = new FlowLayoutPanel
                {
                    AutoSize = true
                };
                low[i] = Number(s.DisplayMin[i], -100000, 100000, 3);
                high[i] = Number(s.DisplayMax[i], -100000, 100000, 3);
                line.Controls.Add(low[i]);
                line.Controls.Add(new Label { Text = "至", AutoSize = true, Padding = new Padding(0, 6, 0, 0) });
                line.Controls.Add(high[i]);
                Row(plot, "坐标范围", line);
            }

            displaySeconds = Number(s.DisplayWindowSeconds, .01, 120, 2);
            Row(plot, "实时显示时窗 秒", displaySeconds);
            grid = new CheckBox
            {
                Text = "显示网格",
                Checked = s.ShowGrid,
                AutoSize = true
            };
            Row(plot, "网格", grid);
            Row(plot, "显示与采集独立", new Label { Text = "隐藏曲线、缩放、冻结不会停止采集。\r\n图表范围不会作为机械保护值。", AutoSize = true });
            var appearance = Tab(tabs, "图表样式");
            title = new TextBox
            {
                Text = s.ChartTitle,
                Width = 300
            };
            Row(appearance, "图表标题", title);
            background = ColorButton(s.BackgroundColor);
            gridColor = ColorButton(s.GridColor);
            axisColor = ColorButton(s.AxisColor);
            Row(appearance, "背景颜色", background);
            Row(appearance, "网格颜色", gridColor);
            Row(appearance, "坐标文字颜色", axisColor);
            for (int i = 0; i < 4; i++)
            {
                channelColor[i] = ColorButton(s.ChannelColors[i]);
                Row(appearance, titles[i] + " 颜色", channelColor[i]);
            }

            fontSize = Number(s.ChartFontSize, 6, 24, 0);
            lineWidth = Number(s.LineWidth, 1, 5, 0);
            Row(appearance, "图表字号", fontSize);
            Row(appearance, "线宽", lineWidth);
            dashed = new CheckBox
            {
                Text = "虚线",
                Checked = s.DashedLines,
                AutoSize = true
            };
            markers = new CheckBox
            {
                Text = "显示数据点",
                Checked = s.ShowMarkers,
                AutoSize = true
            };
            Row(appearance, "线型", dashed);
            Row(appearance, "标记", markers);
            var presets = new FlowLayoutPanel
            {
                AutoSize = true
            };
            var mono = new Button
            {
                Text = "黑白 / 白底",
                AutoSize = true
            };
            var color = new Button
            {
                Text = "彩色 / 黑底",
                AutoSize = true
            };
            presets.Controls.Add(color);
            presets.Controls.Add(mono);
            Row(appearance, "配色预设", presets);
            mono.Click += (o, e) =>
            {
                SetColor(background, "#FFFFFF");
                SetColor(gridColor, "#DDDDDD");
                SetColor(axisColor, "#202020");
                for (int i = 0; i < 4; i++)
                {
                    SetColor(channelColor[i], new string[] { "#000000", "#555555", "#888888", "#AAAAAA" }[i]);
                }
            };
            color.Click += (o, e) =>
            {
                SetColor(background, "#000000");
                SetColor(gridColor, "#373737");
                SetColor(axisColor, "#C0C0C0");
                for (int i = 0; i < 4; i++)
                {
                    SetColor(channelColor[i], new string[] { "#FF00FF", "#FF0000", "#FFFF00", "#90EE90" }[i]);
                }
            };
            var calibration = Tab(tabs, "传感器标定");
            for (int i = 0; i < 3; i++)
            {
                gain[i] = Number(s.Gains[i], -100000, 100000, 6);
                offset[i] = Number(s.Offsets[i], -100000, 100000, 6);
                Row(calibration, titles[i] + " 增益", gain[i]);
                Row(calibration, titles[i] + " 偏置", offset[i]);
            }

            calibrated = new CheckBox
            {
                Text = "我已在现场核对上述标定系数",
                Checked = s.CalibrationConfirmed,
                AutoSize = true
            };
            Row(calibration, "人工确认", calibrated);
            Row(calibration, "换算公式", new Label
            {
                Text = "物理量 = 原始电压 × 增益 + 偏置\r\n"
                    + "位置通道保持原始 V，不作机械距离换算。\r\n"
                    + "默认系数来自原软件，尚未完成现场标定。",
                AutoSize = true
            });
            var protection = Tab(tabs, "软件阈值");
            limits = new CheckBox
            {
                Text = "启用人工配置的软件阈值",
                Checked = s.SoftwareLimitsEnabled,
                AutoSize = true
            };
            Row(protection, "可选阈值", limits);
            maxRpm = Number(s.MaximumRpm ?? 0, 0, 5000, 2);
            maxTorque = Number(s.MaximumAbsTorque ?? 0, 0, 3, 3);
            maxForce = Number(s.MaximumForce ?? 0, 0, 200, 2);
            Row(protection, "转速绝对值上限 rpm", maxRpm);
            Row(protection, "转矩绝对值上限 Nm", maxTorque);
            Row(protection, "负载绝对值上限 N", maxForce);
            Row(protection, "边界说明", new Label
            {
                Text = "默认关闭，未填机械安全边界。\r\n"
                    + "需要先完成传感器标定，并由现场确定三项阈值。\r\n"
                    + "检查发生在整块采样完成后（约1秒），超限尝试断开三路输出。\r\n"
                    + "软件失联、断电或驱动失效时不能保证输出断开；急停、变频器保护及机械限位必须依靠现场硬件。",
                AutoSize = true,
                MaximumSize = new Size(340, 0)
            });
            save.Click += (o, e) =>
            {
                try
                {
                    var next = original.Clone();
                    next.StudentId = student.Text.Trim();
                    next.UserName = name.Text.Trim();
                    next.SampleRate = (int)rate.SelectedItem;
                    next.TerminalModeValue = (int)new TerminalMode[]
                    {
                        TerminalMode.Rse,
                        TerminalMode.Default,
                        TerminalMode.Differential
                    }[mode.SelectedIndex];
                    next.SpeedDelta = (double)speedDelta.Value;
                    next.TorqueDelta = (double)torqueDelta.Value;
                    next.Window = (int)rateWindow.Value;
                    next.FlywheelCycles = (int)cycles.Value;
                    next.RecordSeconds = (int)duration.Value;
                    next.SaveStartStop = autoRecord.Checked;
                    next.DisplayWindowSeconds = (double)displaySeconds.Value;
                    next.ShowGrid = grid.Checked;
                    for (int i = 0; i < 4; i++)
                    {
                        next.DisplayMin[i] = (double)low[i].Value;
                        next.DisplayMax[i] = (double)high[i].Value;
                        next.VisibleChannels[i] = visible[i].Checked;
                    }

                    next.ChartTitle = title.Text;
                    next.BackgroundColor = (string)background.Tag;
                    next.GridColor = (string)gridColor.Tag;
                    next.AxisColor = (string)axisColor.Tag;
                    next.ChartFontSize = (double)fontSize.Value;
                    next.LineWidth = (int)lineWidth.Value;
                    next.DashedLines = dashed.Checked;
                    next.ShowMarkers = markers.Checked;
                    for (int i = 0; i < 4; i++)
                    {
                        next.ChannelColors[i] = (string)channelColor[i].Tag;
                    }

                    for (int i = 0; i < 3; i++)
                    {
                        next.Gains[i] = (double)gain[i].Value;
                        next.Offsets[i] = (double)offset[i].Value;
                    }

                    next.CalibrationConfirmed = calibrated.Checked;
                    next.SoftwareLimitsEnabled = limits.Checked;
                    next.MaximumRpm = (double)maxRpm.Value;
                    next.MaximumAbsTorque = (double)maxTorque.Value;
                    next.MaximumForce = (double)maxForce.Value;
                    // 提交前统一校验用户填写的设置。
                    next.Validate();
                    Result = next;
                    DialogResult = DialogResult.OK;
                }
                catch (Exception error)
                {
                    MessageBox.Show(this, error.Message, "参数未保存");
                }
            };
        }

        static TableLayoutPanel Tab(TabControl tabs, string name)
        {
            var page = new TabPage(name)
            {
                AutoScroll = true
            };
            tabs.TabPages.Add(page);
            var table = Table();
            page.Controls.Add(table);
            return table;
        }

        static void SetColor(Button button, string color)
        {
            button.Tag = color;
            button.Text = color;
            button.BackColor = ColorTranslator.FromHtml(color);
            button.ForeColor = button.BackColor.GetBrightness() < .5 ? Color.White : Color.Black;
        }

        static Button ColorButton(string value)
        {
            var button = new Button
            {
                Width = 160,
                Height = 27,
                FlatStyle = FlatStyle.Flat
            };
            SetColor(button, value);
            button.Click += (o, e) =>
            {
                using (var dialog = new ColorDialog
                {
                    Color = button.BackColor,
                    FullOpen = true
                }
                )
                {
                    if (dialog.ShowDialog() == DialogResult.OK)
                    {
                        Color selected = dialog.Color;
                        SetColor(button,
                            "#" + selected.R.ToString("X2") + selected.G.ToString("X2") + selected.B.ToString("X2"));
                    }
                }
            };
            return button;
        }
    }

    public sealed class OutputDialog : Form
    {
        readonly ComboBox[] levels = new ComboBox[3];
        readonly CheckBox confirmed;
        public RelayConfiguration Result { get; private set; }

        public OutputDialog()
        {
            Text = "输出配置与启用";
            ClientSize = new Size(700, 490);
            StartPosition = FormStartPosition.CenterParent;
            Font = new Font("Microsoft YaHei UI", 9);
            FormBorderStyle = FormBorderStyle.FixedDialog;
            MaximizeBox = false;
            var table = SettingsDialog.Table();
            Controls.Add(table);
            string[] names =
            {
                "P0.0 电机 / 变频器使能",
                "P0.1 周期负载离合器",
                "P0.2 冲击负载离合器"
            };
            for (int i = 0; i < 3; i++)
            {
                levels[i] = SettingsDialog.Choice(new object[] { "未知（禁止启用）", "高电平投入 / 低电平断开", "低电平投入 / 高电平断开" }, 0);
                SettingsDialog.Row(table, names[i], levels[i]);
            }

            var preset = new Button
            {
                Text = "填入原程序电平：高投入、低断开",
                AutoSize = true
            };
            preset.Click += (o, e) =>
            {
                foreach (var box in levels)
                {
                    box.SelectedIndex = 1;
                }
            };
            SettingsDialog.Row(table, "原程序证据", preset);
            SettingsDialog.Row(table, "接入条件", new Label
            {
                Text = "原软件须正常停止并释放任务。\r\n"
                    + "此操作会建立真实 DO 任务并发送断开电平。\r\n"
                    + "P0.3 保留，不进行操作。\r\n"
                    + "填入原程序电平不能证明现场没有改线。",
                AutoSize = true,
                MaximumSize = new Size(330, 0)
            });
            confirmed = new CheckBox
            {
                Text = "已核对三路对应机构、投入/断开电平，\r\n并确认现场可安全发送断开命令。",
                AutoSize = true
            };
            SettingsDialog.Row(table, "现场确认", confirmed);
            var go = new Button
            {
                Text = "建立输出任务，全部断开",
                AutoSize = true
            };
            SettingsDialog.Row(table, "启用控制", go);
            go.Click += (o, e) =>
            {
                try
                {
                    var result = new RelayConfiguration
                    {
                        Confirmed = confirmed.Checked,
                        OnLevels = levels
                            .Select(level => level.SelectedIndex == 0 ? (bool?)null : level.SelectedIndex == 1)
                            .ToArray()
                    };
                    result.Validate();
                    Result = result;
                    DialogResult = DialogResult.OK;
                }
                catch (Exception error)
                {
                    MessageBox.Show(this, error.Message, "尚不能启用");
                }
            };
        }
    }

    public sealed class AnalysisDialog : Form
    {
        public AnalysisDialog(NiMotor.Application.ExperimentController controller, string root)
        {
            Text = "稳态转速不均匀系数";
            ClientSize = new Size(650, 360);
            StartPosition = FormStartPosition.CenterParent;
            Font = new Font("Microsoft YaHei UI", 9);
            var table = SettingsDialog.Table();
            Controls.Add(table);
            var data = controller.AllSamples();
            double first = data.Count == 0 ? 0 : data[0].Time, last = data.Count == 0 ? 0 : data[data.Count - 1].Time;
            var from = SettingsDialog.Number(first, 0, 10000000, 4);
            var to = SettingsDialog.Number(last, 0, 10000000, 4);
            SettingsDialog.Row(table, "起始时间 s", from);
            SettingsDialog.Row(table, "结束时间 s", to);
            var steady = new CheckBox
            {
                Text = "已检查并选择稳态旋转区间",
                AutoSize = true
            };
            SettingsDialog.Row(table, "选段确认", steady);
            var result = new Label
            {
                Text = "δ = (n最大 − n最小) / n平均",
                AutoSize = true
            };
            SettingsDialog.Row(table, "计算公式", result);
            var calc = new Button
            {
                Text = "计算并保存分析 JSON",
                AutoSize = true
            };
            SettingsDialog.Row(table, "分析", calc);
            calc.Click += (o, e) =>
            {
                try
                {
                    double a = (double)from.Value;
                    double b = (double)to.Value;
                    double delta = controller.Analyze(a, b, steady.Checked);
                    var part = data.Where(x => x.Time >= a && x.Time <= b).ToArray();
                    string directory = System.IO.Path.Combine(root, "分析");
                    System.IO.Directory.CreateDirectory(directory);
                    string fileName = "稳态分析_" + DateTime.Now.ToString("yyyyMMdd_HHmmss_fff") + ".json";
                    string path = System.IO.Path.Combine(directory, fileName);
                    NiMotor.Persistence.DesktopFiles.AtomicJson(path, new
                    {
                        source = controller.Snapshot().Source,
                        start_s = a,
                        end_s = b,
                        sample_count = part.Length,
                        rpm_min = part.Min(x => x.Rpm),
                        rpm_max = part.Max(x => x.Rpm),
                        rpm_mean = part.Average(x => x.Rpm),
                        coefficient = delta,
                        steady_confirmed_by_operator = true,
                        calibration_verified = false
                    });
                    result.Text = "δ = " + delta.ToString("F6", CultureInfo.InvariantCulture)
                        + "（" + (100 * delta).ToString("F3") + "%）\r\n已保存至“分析”文件夹。";
                }
                catch (Exception error)
                {
                    MessageBox.Show(this, error.Message, "无法分析");
                }
            };
        }
    }
}
