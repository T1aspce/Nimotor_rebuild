// 显示原始电压、采集耗时和只读数字输入诊断。
using System;
using System.Drawing;
using System.Linq;
using System.Threading.Tasks;
using System.Windows.Forms;
using NiMotor.Application;
namespace NiMotor.Desktop
{
    public sealed class BoardDialog : Form
    {
        readonly Timer timer=new Timer{Interval=250};readonly ExperimentController controller;readonly Func<bool> readDigital;
        readonly Label data=new Label(),timing=new Label(),di=new Label();readonly Button read=new Button();
        bool reading;
        public BoardDialog(ExperimentController controller,Func<bool> readDigital)
        {
            this.controller=controller;this.readDigital=readDigital;Text="板卡诊断与采集性能";ClientSize=new Size(690,560);StartPosition=FormStartPosition.CenterParent;Font=new Font("Microsoft YaHei UI",9);
            var table=SettingsDialog.Table();Controls.Add(table);data.AutoSize=timing.AutoSize=di.AutoSize=true;data.MaximumSize=timing.MaximumSize=di.MaximumSize=new Size(400,0);SettingsDialog.Row(table,"当前四通道电压",data);SettingsDialog.Row(table,"最近采集块耗时",timing);
            read.Text="读取 P1.0 数字输入（只读）";read.AutoSize=true;SettingsDialog.Row(table,"DI 诊断",read);SettingsDialog.Row(table,"P1.0 电平",di);
            read.Click+=async(o,e)=>{reading=true;read.Enabled=false;try{bool value=await Task.Run(()=>this.readDigital());if(!IsDisposed)di.Text=(value?"高电平 1":"低电平 0")+" / "+DateTime.Now.ToString("HH:mm:ss")+"\r\n仅表示读取电平，未认定机构含义。";}catch(Exception error){if(!IsDisposed)di.Text="读取失败："+error.Message;}finally{reading=false;if(!IsDisposed)UpdateValues();}};
            SettingsDialog.Row(table,"输出测试",new Label{Text="使用主界面同一组电机/离合器按钮，\r\n不另建第二个 DO 控制任务。\r\nDO 状态是最后命令，不是实际触点反馈。",AutoSize=true});
            SettingsDialog.Row(table,"计时说明",new Label{Text="各项使用本机 Stopwatch 实测。\r\n读取耗时包含等待一秒采样；不是硬件时钟抖动测量。\r\nDI 仅按按钮读取，不自动轮询，也不改变三路 DO。",AutoSize=true});
            timer.Tick+=(o,e)=>UpdateValues();Shown+=(o,e)=>{UpdateValues();timer.Start();};
        }
        // 显示采集快照，不额外读取模拟输入或写入控制线。
        void UpdateValues(){var s=controller.Snapshot();data.Text=s.RawVoltages==null?"尚无原始电压":String.Join("\r\n",s.RawVoltages.Select((x,i)=>"ai"+i+" = "+x.ToString("F8")+" V"));var m=s.Metrics;
            timing.Text=m==null?"尚无完整采集块":String.Format("块数 {0}\r\nNI / 源读取 {1:F3} ms\r\n处理 {2:F3} ms\r\n存盘 {3:F3} ms\r\n合计 {4:F3} ms",m.Blocks,m.ReadMilliseconds,m.ProcessMilliseconds,m.StoreMilliseconds,m.TotalMilliseconds);
            read.Enabled=!reading && readDigital!=null && s.Running && s.HardwareMode && !s.IsReplay;}
        protected override void Dispose(bool disposing){if(disposing)timer.Dispose();base.Dispose(disposing);}
    }
}
