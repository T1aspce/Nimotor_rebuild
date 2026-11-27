// 定义界面设置、回放数据和线程间传递的状态快照。
using System;
using System.Collections.Generic;
using System.IO;

namespace NiMotor.Core
{
    public sealed class DesktopSettings
    {
        public int Version=1,SampleRate=1000,Window=16,FlywheelCycles=3,RecordSeconds=15;
        public string StudentId="LAB",UserName="现场联调";
        public int TerminalModeValue=(int)TerminalMode.Rse;
        public double SpeedDelta=1000,TorqueDelta=10,DisplayWindowSeconds=6;
        public bool SaveStartStop=true,FlywheelAttached,ShowGrid=true,CalibrationConfirmed,SoftwareLimitsEnabled;
        public double? MaximumRpm,MaximumAbsTorque,MaximumForce;
        public double[] Gains={250,.75,2.5,1},Offsets={-500,-4.5,-5,0};
        public double[] DisplayMin={0,-3,0,0},DisplayMax={1600,3,60,8};
        public bool[] VisibleChannels={true,true,true,true};
        public string ChartTitle="",BackgroundColor="#000000",GridColor="#373737",AxisColor="#C0C0C0";
        public string[] ChannelColors={"#FF00FF","#FF0000","#FFFF00","#90EE90"};
        public double ChartFontSize=9;public int LineWidth=1;public bool DashedLines,ShowMarkers;
        public string TeacherSalt,TeacherHash;
        // 复制数组，避免界面编辑直接改动正在使用的参数。
        public DesktopSettings Clone()
        {
            var copy=(DesktopSettings)MemberwiseClone();
            copy.Gains=Gains==null?null:(double[])Gains.Clone();copy.Offsets=Offsets==null?null:(double[])Offsets.Clone();
            copy.DisplayMin=DisplayMin==null?null:(double[])DisplayMin.Clone();copy.DisplayMax=DisplayMax==null?null:(double[])DisplayMax.Clone();
            copy.VisibleChannels=VisibleChannels==null?null:(bool[])VisibleChannels.Clone();copy.ChannelColors=ChannelColors==null?null:(string[])ChannelColors.Clone();return copy;
        }
        public static void ValidateName(string value)
        {
            if(String.IsNullOrWhiteSpace(value) || value.Length>60 || value=="." || value==".." || value.IndexOfAny(Path.GetInvalidFileNameChars())>=0)
                throw new ArgumentException("学号或姓名不能为空，也不能包含路径或非法文件名字符");
        }
        // 统一校验输入范围、颜色、标定和参数锁配置。
        public void Validate()
        {
            ValidateName(StudentId);ValidateName(UserName);
            ToBench(false).Validate();RecordingPlan.FlywheelSeconds(FlywheelCycles);
            if(Array.IndexOf(new int[]{10,15,20,25,30,45,60,90,120},RecordSeconds)<0)throw new ArgumentException("启停记录时长不在原选项中");
            if(!OriginalSignal.Finite(DisplayWindowSeconds) || DisplayWindowSeconds<=0 || DisplayWindowSeconds>120)throw new ArgumentException("显示时窗应在0—120秒内");
            if(DisplayMin==null || DisplayMax==null || DisplayMin.Length!=4 || DisplayMax.Length!=4 || VisibleChannels==null || VisibleChannels.Length!=4)throw new ArgumentException("显示配置不完整");
            for(int i=0;i<4;i++)if(!OriginalSignal.Finite(DisplayMin[i]) || !OriginalSignal.Finite(DisplayMax[i]) || DisplayMin[i]>=DisplayMax[i])throw new ArgumentException("曲线下限必须小于上限");
            if(ChartTitle==null || ChartTitle.Length>100 || !OriginalSignal.Finite(ChartFontSize) || ChartFontSize<6 || ChartFontSize>24 || LineWidth<1 || LineWidth>5 || ChannelColors==null || ChannelColors.Length!=4)throw new ArgumentException("图表样式参数无效");
            var colors=new List<string>{BackgroundColor,GridColor,AxisColor};colors.AddRange(ChannelColors);foreach(string color in colors)if(color==null || !System.Text.RegularExpressions.Regex.IsMatch(color,"^#[0-9A-Fa-f]{6}$"))throw new ArgumentException("颜色需为 #RRGGBB");
            if(SoftwareLimitsEnabled && (!CalibrationConfirmed || !Positive(MaximumRpm,5000) || !Positive(MaximumAbsTorque,3) || !Positive(MaximumForce,200)))
                throw new ArgumentException("软件阈值需人工确认标定，且三项均须为传感器可测范围内的正数；额定值/图表范围不会自动作为保护值");
            if(!String.IsNullOrEmpty(TeacherHash)) {
                try {if(Convert.FromBase64String(TeacherHash).Length!=32 || Convert.FromBase64String(TeacherSalt).Length<16)throw new Exception();}
                catch {throw new ArgumentException("教师参数锁配置损坏，不能自动忽略");}
            }
        }
        static bool Positive(double? v,double max){return v.HasValue && OriginalSignal.Finite(v.Value) && v.Value>0 && v.Value<=max;}
        // 将界面设置转换为采集层参数。
        public BenchConfiguration ToBench(bool readPermission)
        {
            var b=BenchConfiguration.DocumentedBench();b.SampleRate=SampleRate;b.TerminalMode=(TerminalMode)TerminalModeValue;
            b.SpeedDelta=SpeedDelta;b.TorqueDelta=TorqueDelta;b.Window=Window;b.ReadPermissionGranted=readPermission;
            b.Gains=Gains==null?null:(double[])Gains.Clone();b.Offsets=Offsets==null?null:(double[])Offsets.Clone();
            b.CalibrationConfirmedByOperator=CalibrationConfirmed;
            b.ModeEvidence=b.TerminalMode==TerminalMode.Rse?"说明书第2页单端输入；由操作员选择RSE，物理接线非软件自动核验":"操作员选择"+b.TerminalMode+"，保存值或驱动默认不等于实际接线证据";
            return b;
        }
    }
    public sealed class ReplayData
    {
        public IList<Sample> Samples;
        public string Source,Path;
        public bool PositionAvailable=true;
    }
    // 界面读取的状态副本，不持有硬件任务。
    public sealed class DesktopSnapshot
    {
        public bool Running,HardwareMode,IsReplay,ControlAvailable,ParametersUnlocked,PositionAvailable=true;
        public string Source="未连接",LastError,SessionDirectory,RecordingState="idle",LastRecordingPath;
        public int SampleCount,RecordingCount,RecordingTarget,Version;
        public double[] RawVoltages;
        public bool?[] Outputs=new bool?[3];
        public IList<Sample> ViewSamples=new List<Sample>();
        public string[] Logs=new string[0];
        public ConnectionDiagnostics Diagnostics;
        public AcquisitionMetrics Metrics;
    }
    public sealed class AcquisitionMetrics
    {
        public long Blocks;public double ReadMilliseconds,ProcessMilliseconds,StoreMilliseconds,TotalMilliseconds;
    }
    public interface IExperimentFiles
    {
        DesktopSettings LoadSettings();
        void SaveSettings(DesktopSettings settings);
        string MakeRecordingPath(DesktopSettings settings,string tag);
        void SaveRecording(string path,IList<Sample> samples,string source,DesktopSettings settings,string tag);
        ReplayData LoadCsv(string path,DesktopSettings settings);
        DesktopSettings ImportOriginalIni(string path,DesktopSettings settings);
    }
}
