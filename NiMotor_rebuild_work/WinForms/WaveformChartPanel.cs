// 使用微软 Chart 绘制原版配色的四路波形。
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
        readonly Chart chart=new Chart();
        readonly Series[] channels=new Series[4];
        readonly double[] lows={0,-3,0,0},highs={1600,3,60,8};
        Font styleFont;double styleSize;
        public int SeriesCount {get {return chart.Series.Count;}}
        public int VisiblePointCount {get {int n=0;foreach(var s in channels)if(s.Enabled)n+=s.Points.Count;return n;}}
        // 上图为转矩和阻力，下图为转速和位置。
        public WaveformChartPanel()
        {
            chart.Dock=DockStyle.Fill;chart.BackColor=Color.Black;Controls.Add(chart);
            for(int a=0;a<2;a++) {
                var area=new ChartArea("area"+a);area.BackColor=Color.Black;
                area.AxisX.Enabled=area.AxisY.Enabled=area.AxisY2.Enabled=AxisEnabled.True;
                foreach(var axis in new Axis[]{area.AxisX,area.AxisY,area.AxisY2}) {
                    axis.LineColor=Color.Silver;axis.LabelStyle.ForeColor=Color.Silver;
                    axis.MajorGrid.LineColor=Color.FromArgb(55,55,55);axis.TitleForeColor=Color.Silver;
                }
                area.Position=new ElementPosition(2,a==0?8:54,96,41);
                area.CursorX.IsUserEnabled=true;area.CursorX.IsUserSelectionEnabled=true;area.AxisX.ScaleView.Zoomable=true;
                area.AxisX.LabelStyle.Format="0.###";area.AxisY.LabelStyle.Format="0.###";area.AxisY2.LabelStyle.Format="0.###";
                area.AxisX.Title="时间 / s";chart.ChartAreas.Add(area);
            }
            string[] names={"转速 / rpm","转矩 / Nm","阻力 / N","光电位置 / V"};
            Color[] colors={Color.Magenta,Color.Red,Color.Yellow,Color.LightGreen};
            foreach(int c in new int[]{1,2,0,3}) {
                var s=new Series(names[c]);s.ChartType=SeriesChartType.FastLine;s.Color=colors[c];s.BorderWidth=1;
                s.ChartArea=(c==0 || c==3)?"area1":"area0";s.YAxisType=(c==2 || c==3)?AxisType.Secondary:AxisType.Primary;
                channels[c]=s;chart.Series.Add(s);SetRange(c,lows[c],highs[c]);
            }
            var legend=new Legend();legend.BackColor=Color.Black;legend.ForeColor=Color.Silver;legend.LegendStyle=LegendStyle.Row;legend.Position=new ElementPosition(12,0,85,6);chart.Legends.Add(legend);
        }
        // 仅在界面线程更新；每段保留极值以减少绘图点数。
        public void SetSamples(IList<Sample> samples)
        {
            if(InvokeRequired)throw new InvalidOperationException("Marshal chart updates onto the WinForms UI thread");
            foreach(var s in channels)s.Points.Clear();
            int step=Math.Max(1,(int)Math.Ceiling(samples.Count/(double)Math.Max(1000,Width*2)));
            for(int c=0;c<4;c++)for(int begin=0;begin<samples.Count;begin+=step){int end=Math.Min(samples.Count,begin+step),lo=begin,hi=begin;
                for(int i=begin+1;i<end;i++){if(samples[i].Channel(c)<samples[lo].Channel(c))lo=i;if(samples[i].Channel(c)>samples[hi].Channel(c))hi=i;}
                int first=Math.Min(lo,hi),last=Math.Max(lo,hi);channels[c].Points.AddXY(samples[first].Time,samples[first].Channel(c));if(last!=first)channels[c].Points.AddXY(samples[last].Time,samples[last].Channel(c));}
            foreach(ChartArea area in chart.ChartAreas){area.AxisX.Minimum=samples.Count>0?samples[0].Time:Double.NaN;area.AxisX.Maximum=samples.Count>1?samples[samples.Count-1].Time:Double.NaN;}
            Invalidate();
        }
        public void SetVisibleChannel(int c,bool visible) {channels[c].Enabled=visible;}
        public bool IsChannelVisible(int c) {return channels[c].Enabled;}
        public double UpperBound(int c) {return highs[c];}
        // 显示范围只影响坐标轴，不改变采样或保护阈值。
        public void SetRange(int c,double low,double high)
        {
            if(c<0 || c>3 || !OriginalSignal.Finite(low) || !OriginalSignal.Finite(high) || low>=high)throw new ArgumentException("Invalid display range");
            lows[c]=low;highs[c]=high;var area=chart.ChartAreas[(c==0 || c==3)?1:0];
            Axis axis=(c==2 || c==3)?area.AxisY2:area.AxisY;axis.Minimum=low;axis.Maximum=high;axis.Title=channels[c].Name;
        }
        public void ExportPng(string path) {chart.SaveImage(path,ChartImageFormat.Png);}
        public void SetGrid(bool enabled){foreach(ChartArea area in chart.ChartAreas){area.AxisX.MajorGrid.Enabled=enabled;area.AxisY.MajorGrid.Enabled=enabled;area.AxisY2.MajorGrid.Enabled=false;}}
        public void ResetZoom(){foreach(ChartArea area in chart.ChartAreas)area.AxisX.ScaleView.ZoomReset(0);}
        public void PrintPreview(){chart.Printing.PrintPreview();}
        // 统一应用颜色、字号、线型和图例设置。
        public void ApplyStyle(DesktopSettings settings)
        {
            Color background=ColorTranslator.FromHtml(settings.BackgroundColor),axisColor=ColorTranslator.FromHtml(settings.AxisColor),gridColor=ColorTranslator.FromHtml(settings.GridColor);
            Font old=null;if(styleFont==null || styleSize!=settings.ChartFontSize){old=styleFont;styleSize=settings.ChartFontSize;styleFont=new Font("Microsoft YaHei UI",(float)styleSize);}
            chart.BackColor=background;chart.Titles.Clear();if(settings.ChartTitle.Length>0)chart.Titles.Add(new Title(settings.ChartTitle){ForeColor=axisColor,Font=styleFont});
            for(int i=0;i<2;i++)chart.ChartAreas[i].Position=new ElementPosition(2,i==0?(settings.ChartTitle.Length>0?13:8):55,96,i==0?(settings.ChartTitle.Length>0?36:41):40);
            foreach(ChartArea area in chart.ChartAreas){area.BackColor=background;foreach(Axis axis in new Axis[]{area.AxisX,area.AxisY,area.AxisY2}){axis.LineColor=axisColor;axis.LabelStyle.ForeColor=axis.TitleForeColor=axisColor;axis.MajorGrid.LineColor=gridColor;axis.LabelStyle.Font=styleFont;axis.TitleFont=styleFont;}}
            for(int i=0;i<2;i++){chart.ChartAreas[i].AxisX.LabelStyle.ForeColor=chart.ChartAreas[i].AxisX.TitleForeColor=Color.Cyan;chart.ChartAreas[i].AxisX.MajorGrid.LineDashStyle=ChartDashStyle.Dash;chart.ChartAreas[i].AxisY.MajorGrid.LineDashStyle=ChartDashStyle.Dash;}
            for(int c=0;c<4;c++){var area=chart.ChartAreas[(c==0||c==3)?1:0];var axis=(c==2||c==3)?area.AxisY2:area.AxisY;axis.LabelStyle.ForeColor=axis.TitleForeColor=ColorTranslator.FromHtml(settings.ChannelColors[c]);}
            for(int i=0;i<4;i++){channels[i].Color=ColorTranslator.FromHtml(settings.ChannelColors[i]);channels[i].BorderWidth=settings.LineWidth;channels[i].BorderDashStyle=settings.DashedLines?ChartDashStyle.Dash:ChartDashStyle.Solid;channels[i].ChartType=settings.ShowMarkers||settings.DashedLines?SeriesChartType.Line:SeriesChartType.FastLine;channels[i].MarkerStyle=settings.ShowMarkers?MarkerStyle.Circle:MarkerStyle.None;channels[i].MarkerSize=3;}
            foreach(Legend legend in chart.Legends){legend.BackColor=background;legend.ForeColor=axisColor;legend.Font=styleFont;legend.Position=new ElementPosition(12,settings.ChartTitle.Length>0?5:0,85,6);}if(old!=null)old.Dispose();
        }
        protected override void Dispose(bool disposing) {if(disposing){chart.Dispose();if(styleFont!=null)styleFont.Dispose();}base.Dispose(disposing);}
    }
}
