// 定义台架配置、采样点、硬件接口和实验计算规则。
using System;
using System.Collections.Generic;

namespace NiMotor.Core
{
    public enum TerminalMode { Default=-1, Rse=10083, Differential=10106 }

    // 采样与换算参数；显示范围不等于机械保护范围。
    public sealed class BenchConfiguration
    {
        public int SampleRate=1000;
        public TerminalMode TerminalMode=TerminalMode.Rse;
        public bool ReadPermissionGranted;
        public bool PhysicalWiringVerified;
        public bool CalibrationVerified;
        public bool MachineLimitsConfirmed;
        public readonly string Device="Dev1";
        public readonly uint Serial=29313653;
        public double SpeedDelta=1000, TorqueDelta=10;
        public int Window=16;
        public double[] Gains={250,.75,2.5,1};
        public double[] Offsets={-500,-4.5,-5,0};
        public bool CalibrationConfirmedByOperator;
        public readonly double[] DisplayMin={0,-3,0,0};
        public readonly double[] DisplayMax={1600,3,60,8};
        public readonly double?[] SensorMin={0,-3,0,null};
        public readonly double?[] SensorMax={5000,3,200,null};
        public string ModeEvidence="NiMotor manual PDF page 2, section 1.2.2: single-ended; actual later rewiring not excluded";
        public static BenchConfiguration DocumentedBench() { return new BenchConfiguration(); }
        public void Validate()
        {
            if(Array.IndexOf(new int[]{10,20,50,100,200,250,500,1000},SampleRate)<0)
                throw new ArgumentException("Unsupported sample rate");
            if(TerminalMode!=TerminalMode.Rse && TerminalMode!=TerminalMode.Default && TerminalMode!=TerminalMode.Differential)
                throw new ArgumentException("Unsupported terminal mode");
            if(Window<1 || Window>60 || !OriginalSignal.Finite(SpeedDelta) || !OriginalSignal.Finite(TorqueDelta))
                throw new ArgumentException("Invalid filter settings");
            if(Gains==null || Offsets==null || Gains.Length!=4 || Offsets.Length!=4 ||
                Array.Exists(Gains,v=>!OriginalSignal.Finite(v) || v==0) || Array.Exists(Offsets,v=>!OriginalSignal.Finite(v)) || Gains[3]!=1 || Offsets[3]!=0)
                throw new ArgumentException("Invalid calibration; switch channel remains volts");
        }
    }

    // 单个采样时刻的四路换算结果及来源。
    public sealed class Sample
    {
        public double Time {get;private set;}
        public double Rpm {get;private set;}
        public double Torque {get;private set;}
        public double Force {get;private set;}
        public double Position {get;private set;}
        public string Source {get;private set;}
        public bool CalibrationVerified { get {return false;} }
        public Sample(double time,double rpm,double torque,double force,double position,string source)
        { Time=time;Rpm=rpm;Torque=torque;Force=force;Position=position;Source=source; }
        public double Channel(int index)
        { switch(index) {case 0:return Rpm;case 1:return Torque;case 2:return Force;case 3:return Position;default:throw new ArgumentOutOfRangeException("index");} }
    }

    // 按原程序公式把飞轮周期换算为固定记录秒数。
    public static class RecordingPlan
    {
        public static int FlywheelSeconds(int cycles)
        { if(cycles<1 || cycles>5)throw new ArgumentOutOfRangeException("cycles");return (int)Math.Ceiling(cycles*12.0/7.0); }
    }

    // 计算人工选定稳态区间的转速不均匀系数。
    public static class SpeedAnalysis
    {
        public static double Coefficient(double maximum,double minimum,double mean,bool steadySelectionConfirmed)
        {
            if(!steadySelectionConfirmed || !OriginalSignal.Finite(maximum) || !OriginalSignal.Finite(minimum)
                || !OriginalSignal.Finite(mean) || mean<=0 || minimum<0 || minimum>mean || maximum<mean)
                throw new InvalidOperationException("A valid, confirmed steady rotating segment is required");
            return (maximum-minimum)/mean;
        }
    }

    // 四路电压按通道分组返回：ai0 整段、ai1 整段，依次排列。
    public interface IRawVoltageSource : IDisposable
    {
        string Source {get;}
        void Start();
        double[] ReadGrouped(int samplesPerChannel);
    }

    public interface IRawBlockStore : IDisposable
    {
        void AppendRaw(double[] grouped,int samplesPerChannel);
        void AppendProcessed(IList<Sample> samples);
        void Complete(Exception error);
    }

    // 只报告最后成功发送的命令，不表示机构实际反馈。
    public interface IRelayOutput : IDisposable
    {
        bool?[] LastCommanded {get;}
        void Start();
        void Write(bool[] logical);
    }
    public sealed class ConnectionDiagnostics
    {
        public string Device,Product,RequestedMode,DriverVersion,DllVersion,WindowsVersion;
        public uint Serial;
        public string[] ResolvedModes;
    }
    public interface ISourceDiagnostics { ConnectionDiagnostics Diagnostics {get;} }
    public interface ISessionDiagnostics { void SetDiagnostics(ConnectionDiagnostics diagnostics); }
    public interface ICommandJournal { void WriteEvent(string action,string detail); }
    public interface IProcessingJournal { void ProcessingChanged(double[] gains,double[] offsets,double speedDelta,double torqueDelta,int window); }

    // 三路电平须经现场确认，P0.3 不参与控制。
    public sealed class RelayConfiguration
    {
        public bool Confirmed;
        public bool?[] OnLevels=new bool?[3];
        public string[] PhysicalLines {get {return new string[]{"Dev1/port0/line0","Dev1/port0/line1","Dev1/port0/line2"};}}
        public void Validate()
        {
            if(!Confirmed || OnLevels==null || OnLevels.Length!=3 || Array.Exists(OnLevels,v=>!v.HasValue))
                throw new InvalidOperationException("Unknown relay polarity or unconfirmed mechanism mapping");
        }
    }
}
