using System;
using System.Collections.Generic;
using System.Drawing;
using System.Windows.Forms;
using System.Windows.Forms.DataVisualization.Charting;
using NiMotor.Core;

namespace NiMotor.WinForms
{
    public sealed class WaveformChartPanel : UserControl
    {
        readonly Chart chart = new Chart();
        readonly Series[] channels = new Series[4];
        readonly double[] lows = { 0, -3, 0, 0 };
        readonly double[] highs = { 1600, 3, 60, 8 };

        Font styleFont;
        double styleSize;
        public int SeriesCount
        {
            get
            {
                return chart.Series.Count;
            }
        }

        public int VisiblePointCount
        {
            get
            {
                int n = 0;
                foreach (var s in channels)
                {
                    if (s.Enabled)
                    {
                        n += s.Points.Count;
                    }
                }

                return n;
            }
        }

        public WaveformChartPanel()
        {
            chart.Dock = DockStyle.Fill;
            chart.BackColor = Color.Black;
            Controls.Add(chart);
            for (int a = 0; a < 2; a++)
            {
                var area = new ChartArea("area" + a);
                area.BackColor = Color.Black;
                area.AxisX.Enabled = area.AxisY.Enabled = area.AxisY2.Enabled = AxisEnabled.True;
                foreach (var axis in new[] { area.AxisX, area.AxisY, area.AxisY2 })
                {
                    axis.LineColor = Color.Silver;
                    axis.LabelStyle.ForeColor = Color.Silver;
                    axis.MajorGrid.LineColor = Color.FromArgb(55, 55, 55);
                    axis.TitleForeColor = Color.Silver;
                }

                area.Position = new ElementPosition(2, a == 0 ? 8 : 54, 96, 41);
                area.CursorX.IsUserEnabled = true;
                area.CursorX.IsUserSelectionEnabled = true;
                area.AxisX.ScaleView.Zoomable = true;
                area.AxisX.LabelStyle.Format = "0.###";
                area.AxisY.LabelStyle.Format = "0.###";
                area.AxisY2.LabelStyle.Format = "0.###";
                area.AxisX.Title = "时间 / s";
                chart.ChartAreas.Add(area);
            }

            string[] names =
            {
                "转速 / rpm",
                "转矩 / Nm",
                "阻力 / N",
                "光电位置 / V"
            };
            Color[] colors =
            {
                Color.Magenta,
                Color.Red,
                Color.Yellow,
                Color.LightGreen
            };
            // 上图转矩和阻力在前，图例保持相同顺序。
            int[] legendOrder = { 1, 2, 0, 3 };
            foreach (int c in legendOrder)
            {
                var s = new Series(names[c]);
                s.ChartType = SeriesChartType.FastLine;
                s.Color = colors[c];
                s.BorderWidth = 1;
                s.ChartArea = (c == 0 || c == 3) ? "area1" : "area0";
                s.YAxisType = (c == 2 || c == 3) ? AxisType.Secondary : AxisType.Primary;
                channels[c] = s;
                chart.Series.Add(s);
                SetRange(c, lows[c], highs[c]);
            }

            var legend = new Legend();
            legend.BackColor = Color.Black;
            legend.ForeColor = Color.Silver;
            legend.LegendStyle = LegendStyle.Row;
            legend.Position = new ElementPosition(12, 0, 85, 6);
            chart.Legends.Add(legend);
        }

        public void SetSamples(IList<Sample> samples)
        {
            if (InvokeRequired)
            {
                throw new InvalidOperationException("Marshal chart updates onto the WinForms UI thread");
            }

            foreach (var series in channels)
            {
                series.Points.Clear();
            }

            // 按控件宽度确定分组数量，减少需要绘制的坐标点。
            int targetGroupCount = Math.Max(1000, Width * 2);
            int groupSize = Math.Max(1, (int)Math.Ceiling(samples.Count / (double)targetGroupCount));
            for (int channel = 0; channel < channels.Length; channel++)
            {
                for (int start = 0; start < samples.Count; start += groupSize)
                {
                    int end = Math.Min(samples.Count, start + groupSize);
                    AddSampleGroup(samples, channel, start, end);
                }
            }

            foreach (ChartArea area in chart.ChartAreas)
            {
                area.AxisX.Minimum = samples.Count > 0 ? samples[0].Time : Double.NaN;
                area.AxisX.Maximum = samples.Count > 1 ? samples[samples.Count - 1].Time : Double.NaN;
            }

            Invalidate();
        }

        // 每组保留高低点，按采样顺序绘制。
        void AddSampleGroup(IList<Sample> samples, int channel, int start, int end)
        {
            int minIndex = start;
            int maxIndex = start;
            for (int index = start + 1; index < end; index++)
            {
                double value = samples[index].Channel(channel);
                if (value < samples[minIndex].Channel(channel))
                {
                    minIndex = index;
                }

                if (value > samples[maxIndex].Channel(channel))
                {
                    maxIndex = index;
                }
            }

            int firstIndex = Math.Min(minIndex, maxIndex);
            int lastIndex = Math.Max(minIndex, maxIndex);
            var points = channels[channel].Points;
            points.AddXY(samples[firstIndex].Time, samples[firstIndex].Channel(channel));

            if (lastIndex != firstIndex)
            {
                points.AddXY(samples[lastIndex].Time, samples[lastIndex].Channel(channel));
            }
        }

        public void SetVisibleChannel(int c, bool visible)
        {
            channels[c].Enabled = visible;
        }

        public bool IsChannelVisible(int c)
        {
            return channels[c].Enabled;
        }

        public double UpperBound(int c)
        {
            return highs[c];
        }

        public void SetRange(int c, double low, double high)
        {
            if (c < 0 || c > 3 || !OriginalSignal.Finite(low) || !OriginalSignal.Finite(high) || low >= high)
            {
                throw new ArgumentException("Invalid display range");
            }

            lows[c] = low;
            highs[c] = high;
            Axis axis = GetChannelAxis(c);
            axis.Minimum = low;
            axis.Maximum = high;
            axis.Title = channels[c].Name;
        }

        // 从曲线的区域和轴配置找到纵轴，避免重复维护通道映射。
        Axis GetChannelAxis(int channel)
        {
            Series series = channels[channel];
            ChartArea area = chart.ChartAreas[series.ChartArea];
            return series.YAxisType == AxisType.Secondary ? area.AxisY2 : area.AxisY;
        }

        public void ExportPng(string path)
        {
            chart.SaveImage(path, ChartImageFormat.Png);
        }

        public void SetGrid(bool enabled)
        {
            foreach (ChartArea area in chart.ChartAreas)
            {
                area.AxisX.MajorGrid.Enabled = enabled;
                area.AxisY.MajorGrid.Enabled = enabled;
                area.AxisY2.MajorGrid.Enabled = false;
            }
        }

        public void ResetZoom()
        {
            foreach (ChartArea area in chart.ChartAreas)
            {
                area.AxisX.ScaleView.ZoomReset(0);
            }
        }

        public void PrintPreview()
        {
            chart.Printing.PrintPreview();
        }

        public void ApplyStyle(DesktopSettings settings)
        {
            Color background = ColorTranslator.FromHtml(settings.BackgroundColor);
            Color axisColor = ColorTranslator.FromHtml(settings.AxisColor);
            Color gridColor = ColorTranslator.FromHtml(settings.GridColor);

            Font previousFont = null;
            if (styleFont == null || styleSize != settings.ChartFontSize)
            {
                previousFont = styleFont;
                styleSize = settings.ChartFontSize;
                styleFont = new Font("Microsoft YaHei UI", (float)styleSize);
            }

            bool hasTitle = settings.ChartTitle.Length > 0;
            chart.BackColor = background;
            chart.Titles.Clear();
            if (hasTitle)
            {
                chart.Titles.Add(new Title(settings.ChartTitle)
                {
                    ForeColor = axisColor,
                    Font = styleFont
                });
            }

            ApplyAxisStyle(background, axisColor, gridColor, hasTitle);
            ApplySeriesStyle(settings);
            ApplyLegendStyle(background, axisColor, hasTitle);

            if (previousFont != null)
            {
                previousFont.Dispose();
            }
        }

        void ApplyAxisStyle(Color background, Color axisColor, Color gridColor, bool hasTitle)
        {
            chart.ChartAreas[0].Position = new ElementPosition(2, hasTitle ? 13 : 8, 96, hasTitle ? 36 : 41);
            chart.ChartAreas[1].Position = new ElementPosition(2, 55, 96, 40);

            foreach (ChartArea area in chart.ChartAreas)
            {
                area.BackColor = background;
                foreach (Axis axis in new[] { area.AxisX, area.AxisY, area.AxisY2 })
                {
                    axis.LineColor = axisColor;
                    axis.TitleForeColor = axisColor;
                    axis.LabelStyle.ForeColor = axisColor;
                    axis.MajorGrid.LineColor = gridColor;
                    axis.LabelStyle.Font = styleFont;
                    axis.TitleFont = styleFont;
                }
            }

            foreach (ChartArea area in chart.ChartAreas)
            {
                area.AxisX.TitleForeColor = Color.Cyan;
                area.AxisX.LabelStyle.ForeColor = Color.Cyan;
                area.AxisX.MajorGrid.LineDashStyle = ChartDashStyle.Dash;
                area.AxisY.MajorGrid.LineDashStyle = ChartDashStyle.Dash;
            }
        }

        void ApplySeriesStyle(DesktopSettings settings)
        {
            for (int channel = 0; channel < channels.Length; channel++)
            {
                Axis axis = GetChannelAxis(channel);
                Color channelColor = ColorTranslator.FromHtml(settings.ChannelColors[channel]);
                axis.TitleForeColor = channelColor;
                axis.LabelStyle.ForeColor = channelColor;
            }

            var dashStyle = settings.DashedLines ? ChartDashStyle.Dash : ChartDashStyle.Solid;
            var chartType = settings.ShowMarkers || settings.DashedLines
                ? SeriesChartType.Line
                : SeriesChartType.FastLine;
            var markerStyle = settings.ShowMarkers ? MarkerStyle.Circle : MarkerStyle.None;

            for (int channel = 0; channel < channels.Length; channel++)
            {
                Series series = channels[channel];
                series.Color = ColorTranslator.FromHtml(settings.ChannelColors[channel]);
                series.BorderWidth = settings.LineWidth;
                series.BorderDashStyle = dashStyle;
                series.ChartType = chartType;
                series.MarkerStyle = markerStyle;
                series.MarkerSize = 3;
            }
        }

        void ApplyLegendStyle(Color background, Color axisColor, bool hasTitle)
        {
            foreach (Legend legend in chart.Legends)
            {
                legend.BackColor = background;
                legend.ForeColor = axisColor;
                legend.Font = styleFont;
                legend.Position = new ElementPosition(12, hasTitle ? 5 : 0, 85, 6);
            }
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                chart.Dispose();
                if (styleFont != null)
                {
                    styleFont.Dispose();
                }
            }

            base.Dispose(disposing);
        }
    }
}
