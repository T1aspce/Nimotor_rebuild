using System;
using System.Drawing;
using System.Windows.Forms;
using System.Windows.Forms.DataVisualization.Charting;

namespace NiMotor
{
    public partial class Scope : UserControl
    {
        private const int ReplayLimit = 120000;
        private const int LiveCapacity = 6000;
        private bool replaying;
        // 显示顺序为转矩、负载、转速、位置。只在绘图时重排，CSV 保留硬件通道顺序。
        private static readonly int[] PhysicalOrder = { 1, 2, 0, 3 };
        private double first, last, viewStart, viewEnd;
        private int? dragStart;
        private int dragEnd;

        public Scope()
        {
            InitializeComponent();
            chart.MouseEnter += delegate
            {
                if (chart.CanFocus)
                    chart.Focus();
            };
            chart.MouseWheel += ChartMouseWheel;
            chart.MouseDown += BeginSelection;
            chart.MouseMove += MoveSelection;
            chart.MouseUp += EndSelection;
            chart.MouseCaptureChanged += delegate
            {
                if (!chart.Capture)
                    CancelSelection();
            };
            chart.MouseDoubleClick += delegate
            {
                ResetView();
            };
            chart.Paint += DrawSelection;
            chart.Paint += DrawAxisTitles;
        }

        private event Action<double[], double[][], bool> SamplesChanged;
        private event Action Cleared;
        private event Action<int, bool, double, double> RangeChanged;

        // 子窗口共享采样数据，独立维护缩放和光标。关闭时需解除事件订阅。
        internal Scope CreateViewer()
        {
            var viewer = new Scope { Dock = DockStyle.Fill };
            int count = chart.Series[0].Points.Count;
            var time = new double[count];
            var data = new double[4][];
            for (int line = 0; line < 4; line++)
            {
                var series = chart.Series[line];
                Axis axis = ValueAxis(line);
                viewer.Configure(line, series.Enabled, axis.Minimum, axis.Maximum);
                double[] values = data[PhysicalOrder[line]] = new double[count];
                for (int i = 0; i < count; i++)
                {
                    if (line == 0)
                        time[i] = series.Points[i].XValue;
                    values[i] = series.Points[i].YValues[0];
                }
            }
            if (count > 0)
                viewer.LoadSamples(time, data, replaying);
            SamplesChanged += viewer.LoadSamples;
            Cleared += viewer.ClearData;
            RangeChanged += viewer.Configure;
            viewer.Disposed += delegate
            {
                SamplesChanged -= viewer.LoadSamples;
                Cleared -= viewer.ClearData;
                RangeChanged -= viewer.Configure;
            };
            return viewer;
        }

        public void Plot(double[] time, double[][] physicalChannels)
        {
            LoadSamples(time, physicalChannels, false);
        }

        public void Replay(double[] time, double[][] physicalChannels)
        {
            LoadSamples(time, physicalChannels, true);
        }

        private static bool Finite(double value)
        {
            return !double.IsNaN(value) && !double.IsInfinity(value);
        }

        private void LoadSamples(double[] time, double[][] channels, bool replay)
        {
            if (time == null || channels == null || channels.Length < 4)
                return;
            int count = time.Length;
            for (int i = 0; i < 4; i++)
            {
                if (channels[i] == null)
                    return;
                count = Math.Min(count, channels[i].Length);
            }

            // 有任一路缺失时跳过整行，保持四条曲线时间对齐。
            int[] rows = new int[replay ? Math.Min(count, ReplayLimit) : count];
            int valid = 0;
            for (int i = 0; i < count && valid < rows.Length; i++)
            {
                if (Finite(time[i]) && Finite(channels[0][i]) && Finite(channels[1][i]) &&
                    Finite(channels[2][i]) && Finite(channels[3][i]))
                    rows[valid++] = i;
            }
            if (replay || (replaying && valid > 0))
                ClearData();
            if (valid == 0)
                return;
            replaying = replay;

            var history = chart.Series[0].Points;
            // 实时缓存溢出时按三批腾出空间。回放保留整个文件的有效行。
            int remove = 0;
            if (!replay && history.Count + valid > LiveCapacity)
                remove = Math.Min(history.Count, Math.Min(LiveCapacity, valid * 3));
            for (int line = 0; line < 4; line++)
            {
                var points = chart.Series[line].Points;
                double[] values = channels[PhysicalOrder[line]];
                points.SuspendUpdates();
                try
                {
                    if (remove == points.Count)
                        points.Clear();
                    else
                    for (int i = 0; i < remove; i++)
                        points.RemoveAt(0);
                    for (int i = 0; i < valid; i++)
                    {
                        int row = rows[i];
                        points.AddXY(time[row], values[row]);
                    }
                }
                finally { points.ResumeUpdates(); }
            }

            bool zoomed = viewEnd - viewStart < last - first;
            first = history[0].XValue;
            last = history[history.Count - 1].XValue;
            if (last <= first)
                last = first + 1;
            if (zoomed)
                SetWindow(viewStart, viewEnd - viewStart);
            else
                SetWindow(first, last - first);
            SamplesChanged?.Invoke(time, channels, replay);
        }
        private static void ValidateLine(int line)
        {
            if (line < 0 || line >= PhysicalOrder.Length)
                throw new ArgumentOutOfRangeException("line");
        }

        private static double NiceInterval(double raw)
        {
            double magnitude = Math.Pow(10, Math.Floor(Math.Log10(raw)));
            double scaled = raw / magnitude;
            double step = scaled <= 1 ? 1 : scaled <= 2 ? 2 : scaled <= 2.5 ? 2.5 : scaled <= 5 ? 5 : 10;
            return step * magnitude;
        }

        public void Configure(int line, bool visible, double minimum, double maximum)
        {
            ValidateLine(line);
            if (!(minimum < maximum) || double.IsInfinity(maximum - minimum))
                throw new ArgumentOutOfRangeException("maximum");
            Axis axis = ValueAxis(line);
            axis.Minimum = minimum;
            axis.Maximum = maximum;
            axis.Interval = NiceInterval((maximum - minimum) / (line < 2 ? 12 : 8));
            SetVisible(line, visible);
        }

        public void SetVisible(int line, bool visible)
        {
            ValidateLine(line);
            chart.Series[line].Enabled = visible;
            var axis = ValueAxis(line);
            RangeChanged?.Invoke(line, visible, axis.Minimum, axis.Maximum);
        }

        private Axis ValueAxis(int line)
        {
            ChartArea area = chart.ChartAreas[line < 2 ? 0 : 1];
            return line % 2 == 0 ? area.AxisY : area.AxisY2;
        }

        public void ClearData()
        {
            foreach (Series series in chart.Series)
                series.Points.Clear();
            replaying = false;
            first = last = 0;
            ResetView();
            Cleared?.Invoke();
        }

        public void ResetView()
        {
            CancelSelection();
            SetWindow(first, last - first);
        }

        private void SetWindow(double start, double width)
        {
            double span = last - first;
            width = Math.Max(span / 64, Math.Min(width, span));
            viewStart = Math.Max(first, Math.Min(start, last - width));
            viewEnd = width >= span ? last : viewStart + width;
            foreach (ChartArea area in chart.ChartAreas)
            {
                Axis x = area.AxisX;
                // 两个图区共享同一时间窗口，缩放和复原时都分成五等份。
                x.Interval = width > 0 ? width / 5 : 0;
                x.IntervalOffset = 0;
                x.IntervalOffsetType = DateTimeIntervalType.Number;
                x.ScaleView.ZoomReset(0);
                x.Minimum = span > 0 ? first : double.NaN;
                x.Maximum = span > 0 ? last : double.NaN;
                if (width < span)
                    x.ScaleView.Zoom(viewStart, width, DateTimeIntervalType.Number, false);
            }
            chart.Invalidate();
        }

        // 隐藏曲线后仍保持上下图区的水平边界对齐。
        private Rectangle PlotBounds(ChartArea area)
        {
            var outer = area.Position;
            var inner = area.InnerPlotPosition;
            return Rectangle.Round(new RectangleF(
                chart.ClientSize.Width * (outer.X + outer.Width * inner.X / 100) / 100,
                chart.ClientSize.Height * (outer.Y + outer.Height * inner.Y / 100) / 100,
                chart.ClientSize.Width * outer.Width * inner.Width / 10000,
                chart.ClientSize.Height * outer.Height * inner.Height / 10000));
        }

        private bool InPlot(Point point)
        {
            if (chart.Series[0].Points.Count <= 1)
                return false;
            foreach (ChartArea area in chart.ChartAreas)
                if (PlotBounds(area).Contains(point))
                    return true;
            return false;
        }

        private double Fraction(int x)
        {
            Rectangle plot = PlotBounds(chart.ChartAreas[0]);
            return Math.Max(0, Math.Min(1, (x - plot.Left) / (double)Math.Max(1, plot.Width)));
        }

        private void ChartMouseWheel(object sender, MouseEventArgs e)
        {
            if (!InPlot(e.Location) || dragStart.HasValue || e.Delta == 0)
                return;
            double width = viewEnd - viewStart;
            double next = width * Math.Pow(0.8, e.Delta / 120.0);
            next = Math.Max((last - first) / 64, Math.Min(next, last - first));
            SetWindow(viewStart + Fraction(e.X) * (width - next), next);
            var handled = e as HandledMouseEventArgs;
            if (handled != null)
                handled.Handled = true;
        }

        private void BeginSelection(object sender, MouseEventArgs e)
        {
            if (e.Button != MouseButtons.Left || e.Clicks != 1 || !InPlot(e.Location))
                return;
            dragStart = dragEnd = e.X;
            chart.Capture = true;
        }

        private void MoveSelection(object sender, MouseEventArgs e)
        {
            if (!dragStart.HasValue)
                return;
            dragEnd = e.X;
            chart.Invalidate();
        }

        private void DrawSelection(object sender, PaintEventArgs e)
        {
            if (!dragStart.HasValue)
                return;
            int left = Math.Min(dragStart.Value, dragEnd);
            int width = Math.Abs(dragStart.Value - dragEnd);
            using (var brush = new SolidBrush(Color.FromArgb(60, Color.Cyan)))
                foreach (ChartArea area in chart.ChartAreas)
                {
                    Rectangle plot = PlotBounds(area);
                    e.Graphics.FillRectangle(brush, Rectangle.Intersect(plot,
                        new Rectangle(left, plot.Top, width, plot.Height)));
                }
        }

        private void DrawAxisTitles(object sender, PaintEventArgs e)
        {
            float scale = chart.DeviceDpi / 96F;
            int leftMargin = (int)Math.Ceiling(38F * scale);
            int rightMargin = (int)Math.Ceiling(38F * scale);
            using (var background = new SolidBrush(chart.BackColor))
            {
                e.Graphics.FillRectangle(background, 0, 0, leftMargin, chart.Height);
                e.Graphics.FillRectangle(background, chart.Width - rightMargin, 0,
                    rightMargin, chart.Height);
            }

            foreach (ChartArea area in chart.ChartAreas)
            {
                float centerY = chart.Height * (area.Position.Y + area.Position.Height / 2) / 100F;
                DrawVerticalTitle(e.Graphics, area.AxisY.Title, area.AxisY.TitleFont,
                    area.AxisY.TitleForeColor, 26F * scale, centerY, -90F);
                DrawVerticalTitle(e.Graphics, area.AxisY2.Title, area.AxisY2.TitleFont,
                    area.AxisY2.TitleForeColor, chart.Width - 26F * scale, centerY, 90F);
            }
        }

        private static void DrawVerticalTitle(Graphics graphics, string text, Font font,
            Color color, float x, float y, float angle)
        {
            if (string.IsNullOrEmpty(text) || font == null)
                return;
            using (var brush = new SolidBrush(color))
            {
                SizeF size = graphics.MeasureString(text, font);
                var state = graphics.Save();
                graphics.TranslateTransform(x, y);
                graphics.RotateTransform(angle);
                graphics.DrawString(text, font, brush, -size.Width / 2F, -size.Height / 2F);
                graphics.Restore(state);
            }
        }

        private void EndSelection(object sender, MouseEventArgs e)
        {
            if (!dragStart.HasValue || e.Button != MouseButtons.Left)
                return;
            int start = dragStart.Value;
            CancelSelection();
            if (Math.Abs(e.X - start) < SystemInformation.DragSize.Width)
                return;
            double left = Fraction(Math.Min(start, e.X));
            double right = Fraction(Math.Max(start, e.X));
            double width = viewEnd - viewStart;
            SetWindow(viewStart + left * width, (right - left) * width);
        }

        private void CancelSelection()
        {
            if (!dragStart.HasValue)
                return;
            dragStart = null;
            chart.Capture = false;
            chart.Invalidate();
        }
    }
}
