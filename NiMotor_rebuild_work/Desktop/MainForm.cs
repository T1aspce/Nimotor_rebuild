// 主窗口事件与刷新逻辑；布局位于 OriginalLayout.cs。
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows.Forms;
using NiMotor.Application;
using NiMotor.Core;
using NiMotor.Persistence;
using NiMotor.WinForms;

namespace NiMotor.Desktop
{
    public sealed partial class MainForm : Form
    {
        readonly ExperimentController controller;readonly string root;readonly Timer timer=new Timer{Interval=150};
        readonly Func<bool> readDigital;
        readonly WaveformChartPanel plot=new WaveformChartPanel{Dock=DockStyle.Fill};
        readonly Label status=new Label(),values=new Label(),outputState=new Label(),recordState=new Label(),device=new Label(),identity=new Label();
        readonly TextBox log=new TextBox{Multiline=true,ReadOnly=true,ScrollBars=ScrollBars.Both,Dock=DockStyle.Fill,WordWrap=false};
        readonly DataGridView table=new DataGridView{Dock=DockStyle.Fill,ReadOnly=true,AllowUserToAddRows=false,AllowUserToDeleteRows=false,AutoSizeColumnsMode=DataGridViewAutoSizeColumnsMode.Fill,RowHeadersVisible=false};
        readonly List<Control> liveButtons=new List<Control>(),onButtons=new List<Control>();
        Button connect,enable,recordFlywheel,recordManual;RadioButton motorOn,periodicOn,impactOn;CheckBox updateCurve;ComboBox cycles;
        bool closing,allowClose,syncing;int jobs;bool busy{get{return jobs>0;}}int drawn=-1,tableVersion=-1;string lastUiError,lastLogs;Task currentJob=Task.FromResult(0);
        readonly TabControl views=new TabControl{Dock=DockStyle.Fill};
        public Task PendingOperation {get{return currentJob;}}
        public bool IsBusy {get{return busy;}}
        public WaveformChartPanel Waveform {get{return plot;}}
        public bool SuppressDialogs {get;set;}
        public string LastUiError {get{return lastUiError;}}
        public MainForm(ExperimentController controller,string root,Func<bool> readDigital=null)
        {
            this.controller=controller;this.root=root;this.readDigital=readDigital;
            BuildOriginalLayout();
            FormClosing+=OnClosing;timer.Tick+=(o,e)=>RefreshView();Shown+=(o,e)=>{RefreshView();timer.Start();};RefreshView();
        }
        new static ToolStripMenuItem Menu(MenuStrip menu,string text){var item=new ToolStripMenuItem(text);menu.Items.Add(item);return item;}
        void Item(ToolStripMenuItem menu,string text,Action action){var item=new ToolStripMenuItem(text);item.Click+=(o,e)=>Try(action);menu.DropDownItems.Add(item);}
        static FlowLayoutPanel Group(Control parent,string title){var group=new GroupBox{Text=title,Width=263,AutoSize=true,AutoSizeMode=AutoSizeMode.GrowAndShrink,Padding=new Padding(8,22,8,8),Margin=new Padding(0,0,0,9)};var flow=new FlowLayoutPanel{Width=245,FlowDirection=FlowDirection.TopDown,WrapContents=false,AutoSize=true,AutoSizeMode=AutoSizeMode.GrowAndShrink,Dock=DockStyle.Fill};group.Controls.Add(flow);parent.Controls.Add(group);return flow;}
        Button Button(Control parent,string text,string name,Action action,int width=240){var button=new Button{Text=text,Name=name,Width=width,Height=31,Margin=new Padding(0,3,0,3),FlatStyle=FlatStyle.System};button.Click+=(o,e)=>Try(action);parent.Controls.Add(button);return button;}
        void Message(string message,string title){if(!SuppressDialogs)MessageBox.Show(this,message,title,MessageBoxButtons.OK,MessageBoxIcon.Information);}
        void Error(Exception error){lastUiError=error.Message;if(!SuppressDialogs && !closing)MessageBox.Show(this,error.Message+(error.Message.Contains("50103")?"\r\n原软件或 NI MAX 可能占用采集资源。请正常停止并关闭它们后重试，不需要改接线模式。":""),"操作未完成",MessageBoxButtons.OK,MessageBoxIcon.Error);}
        void Try(Action action){try{action();RefreshView();}catch(Exception error){Error(error);RefreshView();}}
        // 耗时操作放到后台，停止命令可优先发起。
        public void Run(Action action,bool priority=false)
        {
            if(closing)return;if(busy && !priority){Error(new InvalidOperationException("上一项操作仍在进行；全部断开按钮始终可用。"));return;}
            jobs++;RefreshView();currentJob=Task.Run(()=>action());currentJob.ContinueWith(task=>{if(IsDisposed || Disposing)return;try{BeginInvoke((Action)(()=>{jobs--;if(task.IsFaulted)Error(task.Exception.GetBaseException());drawn=-1;RefreshView();}));}catch(InvalidOperationException){}});
        }
        void StopAll(){Run(controller.Stop,true);}
        void Settings(){using(var dialog=new SettingsDialog(controller.Settings(),controller.Snapshot().Running))if(dialog.ShowDialog(this)==DialogResult.OK)Try(()=>controller.ApplySettings(dialog.Result));}
        void EnableOutputs(){if(busy)return;using(var dialog=new OutputDialog())if(dialog.ShowDialog(this)==DialogResult.OK)Run(()=>controller.EnableOutputs(dialog.Result));}
        void Replay(){using(var dialog=new OpenFileDialog{Title="回放原软件 CSV / 新记录 / 扫描器 raw_voltage.csv",Filter="实验 CSV|*.csv|全部文件|*.*",InitialDirectory=Path.Combine(root,"Dat")})if(dialog.ShowDialog(this)==DialogResult.OK)Run(()=>controller.OpenReplay(dialog.FileName));}
        void ImportIni(){using(var dialog=new OpenFileDialog{Title="导入原软件 INI（校验 CRC）",Filter="NiMotor INI|*.ini|全部文件|*.*"})if(dialog.ShowDialog(this)==DialogResult.OK)Try(()=>controller.ImportOriginalIni(dialog.FileName));}
        void OpenData(){string path=Path.Combine(root,"Dat");Directory.CreateDirectory(path);Process.Start(new ProcessStartInfo(path){UseShellExecute=true});}
        void ExportImage(){string folder=Path.Combine(root,"图表");Directory.CreateDirectory(folder);string path=Path.Combine(folder,"波形_"+DateTime.Now.ToString("yyyyMMdd_HHmmss_fff")+".png");plot.ExportPng(path);Message("已保存："+path,"波形 PNG");}
        // 独立窗口共享已有数据，不重复建立采集任务。
        void PopupPlot(){var form=new Form{Text="NiMotor 四通道波形 · 共享实时数据",Size=new Size(1200,760),StartPosition=FormStartPosition.CenterParent};var chart=new WaveformChartPanel{Dock=DockStyle.Fill};var childFreeze=new CheckBox{Text="冻结此窗口（采集继续）",Dock=DockStyle.Top,Height=32};form.Controls.Add(chart);form.Controls.Add(childFreeze);var update=new Timer{Interval=300};int last=-1;
            Action refresh=()=>{if(childFreeze.Checked)return;var snap=controller.Snapshot();if(last==snap.Version)return;last=snap.Version;var cfg=controller.Settings();for(int i=0;i<4;i++){chart.SetRange(i,cfg.DisplayMin[i],cfg.DisplayMax[i]);chart.SetVisibleChannel(i,cfg.VisibleChannels[i] && (i!=3 || snap.PositionAvailable));}chart.ApplyStyle(cfg);chart.SetGrid(cfg.ShowGrid);chart.SetSamples(snap.ViewSamples);};
            update.Tick+=(o,e)=>refresh();form.FormClosed+=(o,e)=>update.Dispose();form.Shown+=(o,e)=>{refresh();update.Start();};form.Show(this);}
        static string Password(IWin32Window owner,string title){using(var dialog=new Form{Text=title,ClientSize=new Size(420,135),StartPosition=FormStartPosition.CenterParent,FormBorderStyle=FormBorderStyle.FixedDialog,MaximizeBox=false,MinimizeBox=false}){var box=new TextBox{UseSystemPasswordChar=true,Left=20,Top=20,Width=380};dialog.Controls.Add(box);var ok=new Button{Text="确认",Left=210,Top=70,DialogResult=DialogResult.OK};var cancel=new Button{Text="取消",Left=310,Top=70,DialogResult=DialogResult.Cancel};dialog.Controls.Add(ok);dialog.Controls.Add(cancel);dialog.AcceptButton=ok;dialog.CancelButton=cancel;return dialog.ShowDialog(owner)==DialogResult.OK?box.Text:null;}}
        void SetPassword(){var password=Password(this,"设置本机教师密码（至少8位）");if(password!=null)Try(()=>controller.ConfigureTeacherLock(password));}
        void Unlock(){var password=Password(this,"解锁教师参数");if(password!=null)Try(()=>{if(!controller.UnlockParameters(password))throw new UnauthorizedAccessException("密码不正确");});}
        void ShowHelp(){string path=Path.Combine(root,"上机使用说明.txt");if(File.Exists(path))Process.Start(new ProcessStartInfo(path){UseShellExecute=true});else Message("1. 正常停止并关闭原 NiMotor、NI MAX，接好 USB。\r\n2. 参数默认 RSE、1000Hz；点“NI启动”先核对四路采集。\r\n3. 核对三路接线与电平后，点“启用控制…”。\r\n4. 电机启动后，一次只投入一种负载。\r\n5. “全部断开 / 关闭采集”先尝试断开输出再关闭采集。\r\n所有原始数据自动保存在程序 Dat 目录，软件不自动改变变频器频率。","上机步骤");}
        void ShowDiagnostics(){var s=controller.Snapshot();var d=s.Diagnostics;Message(d==null?"尚未读取设备信息。真实连接预期：USB-6001 / Dev1 / 序列号29313653。":DesktopFiles.Json().Serialize(d)+"\r\n实际模式由 DAQmx 查询，不代表物理接线核验。","设备与驱动");}
        // 按快照刷新读数、按钮权限和波形，不在界面线程读取硬件。
        public void RefreshView()
        {
            if(IsDisposed)return;var s=controller.Snapshot();var cfg=controller.Settings();syncing=true;
            try{identity.Text=cfg.StudentId+" / "+cfg.UserName+"  "+(s.ParametersUnlocked?"参数已解锁":"教师参数已锁定");cycles.SelectedItem=cfg.FlywheelCycles;RefreshOriginalSettings(s,cfg);}finally{syncing=false;}
            status.Text=(busy?"正在处理…   ":"")+(s.IsReplay?"历史回放 · 控制禁用":s.Running?"采集中":s.LastError!=null?"故障停止 · 请核对现场状态":"未采集 / 已停止")+"   |   "+s.SampleCount+" 点   |   "+cfg.SampleRate+" Hz";
            status.ForeColor=s.LastError!=null?Color.Firebrick:s.Running?Color.FromArgb(24,100,75):Color.FromArgb(35,51,75);
            device.Text="USB-6001 · Dev1 · 29313653\r\n输入 "+((TerminalMode)cfg.TerminalModeValue)+" · 输出仅 P0.0—P0.2\r\n"+(s.Diagnostics==null?"等待连接后查询驱动": "DAQmx "+s.Diagnostics.DriverVersion+" / 实际 "+String.Join(",",s.Diagnostics.ResolvedModes));
            var last=s.ViewSamples.LastOrDefault();values.Text=last==null?"尚未采集数据。连接设备开始采集，或打开历史记录。":String.Format("转速 {0:F2} rpm     转矩 {1:F3} Nm     阻力 {2:F3} N     位置 {3}   |   ",last.Rpm,last.Torque,last.Force,s.PositionAvailable?last.Position.ToString("F3")+" V":"缺失")+(s.RawVoltages==null?"来源："+s.Source:"原始 V："+String.Join(" / ",s.RawVoltages.Select(v=>v.ToString("F5"))))+(cfg.CalibrationConfirmed?"  [标定已确认]":"  [标定待确认]");
            outputState.Text="最后发送的命令（非反馈）\r\n电机 "+State(s.Outputs[0])+" · 周期 "+State(s.Outputs[1])+" · 冲击 "+State(s.Outputs[2]);
            recordState.Text="记录："+s.RecordingState+(s.RecordingState=="recording"?" "+s.RecordingCount+" / "+s.RecordingTarget:"")+"\r\n原始会话："+(s.Running?"连续自动保存":"已停止");
            connect.Enabled=!busy && !s.Running;enable.Enabled=!busy && s.Running && s.HardwareMode && !s.ControlAvailable;
            foreach(var b in liveButtons)b.Enabled=s.ControlAvailable;foreach(var b in onButtons)b.Enabled=!busy && s.ControlAvailable;
            periodicOn.Enabled &= s.Outputs[0]==true && s.Outputs[2]!=true;impactOn.Enabled &= s.Outputs[0]==true && s.Outputs[1]!=true;
            cycles.Enabled=s.ParametersUnlocked && !busy && s.RecordingState!="recording";recordFlywheel.Enabled=recordManual.Enabled=!busy && s.Running && s.RecordingState!="recording";
            if(updateCurve.Checked && drawn!=s.Version){for(int i=0;i<4;i++){plot.SetRange(i,cfg.DisplayMin[i],cfg.DisplayMax[i]);plot.SetVisibleChannel(i,cfg.VisibleChannels[i] && (i!=3 || s.PositionAvailable));}plot.ApplyStyle(cfg);plot.SetGrid(cfg.ShowGrid);plot.SetSamples(s.ViewSamples);drawn=s.Version;}
            if(views.SelectedIndex==1 && tableVersion!=s.Version){table.Rows.Clear();foreach(var item in s.ViewSamples.Skip(Math.Max(0,s.ViewSamples.Count-500)))table.Rows.Add(item.Time.ToString("F3"),item.Rpm.ToString("F3"),item.Torque.ToString("F3"),item.Force.ToString("F3"),s.PositionAvailable?item.Position.ToString("F3"):"缺失");tableVersion=s.Version;}
            string logs=String.Join(Environment.NewLine,s.Logs);if(lastLogs!=logs){log.Text=logs;log.SelectionStart=log.TextLength;log.ScrollToCaret();lastLogs=logs;}
        }
        static string State(bool? state){return state.HasValue?(state.Value?"投入":"断开"):"未知";}
        // 等待采集和输出清理完成后再退出窗口。
        void OnClosing(object sender,FormClosingEventArgs e)
        {
            if(allowClose)return;e.Cancel=true;if(closing)return;closing=true;timer.Stop();Enabled=false;
            Task.Run(()=>controller.Dispose()).ContinueWith(task=>{if(IsDisposed)return;BeginInvoke((Action)(()=>{if(task.IsFaulted && !SuppressDialogs)MessageBox.Show(this,"退出时存在错误，请确认现场急停和机构状态：\r\n"+task.Exception.GetBaseException().Message,"关闭检查");allowClose=true;Close();}));});
        }
        // 导出当前窗口状态与图像，供界面核验使用。
        public void SaveUiCheck(string path)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path));var s=controller.Snapshot();DesktopFiles.AtomicJson(path,new {frontend="C# WinForms",chart="System.Windows.Forms.DataVisualization.Charting.Chart",series=plot.SeriesCount,running=s.Running,control_available=s.ControlAvailable,source=s.Source,button_count=CountButtons(this),bounds=new[]{Width,Height},dpi_dimensions=new[]{CurrentAutoScaleDimensions.Width,CurrentAutoScaleDimensions.Height},font_points=Font.SizeInPoints,startup_creates_io=s.Running||s.ControlAvailable});
            using(var bitmap=new Bitmap(ClientSize.Width,ClientSize.Height)){DrawToBitmap(bitmap,new Rectangle(Point.Empty,ClientSize));bitmap.Save(Path.ChangeExtension(path,"png"));}
        }
        static int CountButtons(Control control){return control.Controls.Cast<Control>().Sum(c=>(c is Button?1:0)+CountButtons(c));}
        protected override void Dispose(bool disposing){if(disposing)timer.Dispose();base.Dispose(disposing);}
    }
}
