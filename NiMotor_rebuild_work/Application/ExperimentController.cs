// 统一管理实时采集、三路控制、记录、回放和参数锁。
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using NiMotor.Core;

namespace NiMotor.Application
{
    public sealed class ExperimentController : IDisposable
    {
        // 生命周期、状态和输出分别加锁，避免慢速硬件操作阻塞界面。
        readonly object lifecycle=new object(),gate=new object(),outputGate=new object();readonly string root;
        readonly Func<BenchConfiguration,IRawVoltageSource> hardwareFactory;
        readonly Func<RelayConfiguration,IRelayOutput> outputFactory;
        readonly Func<string,BenchConfiguration,string,IRawBlockStore> storeFactory;
        readonly List<Sample> samples=new List<Sample>();readonly List<string> logs=new List<string>();
        DesktopSettings settings;AcquisitionCoordinator coordinator;IRawVoltageSource input;IRawBlockStore store;volatile IRelayOutput output;
        volatile bool running;bool hardware,replay,disposed,unlocked,positionAvailable=true;int version,totalCount;
        string source="未连接",lastError,sessionDirectory,recordState="idle",lastRecordingPath,recordPath,recordTag;
        double[] rawVolts;ConnectionDiagnostics diagnostics;
        AcquisitionMetrics metrics;
        volatile bool?[] commanded=new bool?[3];List<Sample> record;DesktopSettings recordSettings;string recordSource;int recordTarget;
        public IExperimentFiles Files {get;private set;}
        public ExperimentController(string root,IExperimentFiles files,Func<BenchConfiguration,IRawVoltageSource> hardwareFactory,
            Func<RelayConfiguration,IRelayOutput> outputFactory,Func<string,BenchConfiguration,string,IRawBlockStore> storeFactory)
        {
            this.root=Path.GetFullPath(root);Files=files;this.hardwareFactory=hardwareFactory;this.outputFactory=outputFactory;
            this.storeFactory=storeFactory;settings=Files.LoadSettings();settings.Validate();unlocked=String.IsNullOrEmpty(settings.TeacherHash);
            Log("就绪。尚未创建 NI 输入或输出任务。");
        }
        void Log(string text){lock(gate){logs.Add(DateTime.Now.ToString("HH:mm:ss.fff")+" "+text);if(logs.Count>300)logs.RemoveAt(0);version++;}}
        void RequireUnlocked(){if(!unlocked)throw new UnauthorizedAccessException("教师参数已锁定，请先解锁；停止按钮始终可用。");}
        void RequireLive(){lock(gate)if(!running || replay)throw new InvalidOperationException("请先连接实时采集；历史回放不能控制机构。");}
        public DesktopSettings Settings(){lock(gate)return settings.Clone();}
        // 复制状态与显示时窗，供界面定时刷新。
        public DesktopSnapshot Snapshot()
        {
            DesktopSnapshot s;lock(gate){int start=0;if(running && samples.Count>0){double from=samples[samples.Count-1].Time-settings.DisplayWindowSeconds;start=samples.FindIndex(x=>x.Time>=from);if(start<0)start=0;}
                s=new DesktopSnapshot{Running=running,HardwareMode=hardware,IsReplay=replay,Source=source,LastError=lastError,
                    ParametersUnlocked=unlocked,PositionAvailable=positionAvailable,SessionDirectory=sessionDirectory,SampleCount=totalCount,Version=version,
                    RecordingState=recordState,RecordingCount=record==null?0:record.Count,RecordingTarget=recordTarget,LastRecordingPath=lastRecordingPath,
                    RawVoltages=rawVolts==null?null:(double[])rawVolts.Clone(),Diagnostics=diagnostics,Metrics=metrics,ViewSamples=samples.GetRange(start,samples.Count-start),Logs=logs.ToArray()};}
            // 命令数组发布后不再修改，界面快照无需等待原生输出调用。
            s.Outputs=(bool?[])commanded.Clone();s.ControlAvailable=s.Running && !s.IsReplay && output!=null;
            return s;
        }
        public IList<Sample> AllSamples(){lock(gate)return samples.ToArray();}
        public void Login(string id,string name){DesktopSettings.ValidateName(id);DesktopSettings.ValidateName(name);lock(lifecycle){lock(gate){RequireUnlocked();if(running)throw new InvalidOperationException("停止采集后再切换实验人员");var next=settings.Clone();next.StudentId=id;next.UserName=name;Files.SaveSettings(next);settings=next;version++;}}}
        // 先校验并保存，再在后续采集块应用参数。
        public void ApplySettings(DesktopSettings next)
        {
            next=next.Clone();next.Validate();lock(lifecycle){lock(gate){RequireUnlocked();if(running && (next.SampleRate!=settings.SampleRate || next.TerminalModeValue!=settings.TerminalModeValue || next.StudentId!=settings.StudentId || next.UserName!=settings.UserName))
                throw new InvalidOperationException("采样率、输入模式及实验人员需停止采集后修改");
                if(record!=null && (next.SampleRate!=settings.SampleRate || next.SpeedDelta!=settings.SpeedDelta || next.TorqueDelta!=settings.TorqueDelta || next.Window!=settings.Window || !next.Gains.SequenceEqual(settings.Gains) || !next.Offsets.SequenceEqual(settings.Offsets)))throw new InvalidOperationException("记录过程中不能修改处理参数");
                next.TeacherSalt=settings.TeacherSalt;next.TeacherHash=settings.TeacherHash;Files.SaveSettings(next);settings=next;if(running && coordinator!=null)coordinator.UpdateProcessing(settings.ToBench(true));version++;}}
            Log("参数已保存；处理参数在下一个采集块生效，显示范围不作为机械保护。");
        }
        // 清理旧会话并连接真实 NI 输入；此时不创建输出任务。
        public void StartHardware()
        {
            lock(lifecycle){if(disposed)throw new ObjectDisposedException("ExperimentController");StopInternal();var cfg=Settings().ToBench(true);
                lock(gate){samples.Clear();totalCount=0;rawVolts=null;diagnostics=null;metrics=null;source="未连接";replay=false;hardware=false;lastError=null;version++;}commanded=new bool?[3];
                try{
                    input=hardwareFactory(cfg);source=input.Source;
                    string path=Path.Combine(root,"Dat",settings.StudentId+"-"+settings.UserName,"会话");store=storeFactory(path,cfg,source);
                    // 获取存储层分配的会话目录，保持业务层不直接依赖持久化实现。
                    var property=store.GetType().GetProperty("DirectoryPath");sessionDirectory=property==null?path:(string)property.GetValue(store,null);
                    coordinator=new AcquisitionCoordinator(input,cfg,store);coordinator.RawBlockReady+=OnRaw;coordinator.BlockReady+=OnBlock;coordinator.Faulted+=Fault;
                    coordinator.MetricsReady+=m=>{lock(gate)metrics=m;};
                    lock(gate){hardware=true;replay=false;positionAvailable=true;running=true;recordState="idle";record=null;version++;}
                    coordinator.Start();var diagnostic=input as ISourceDiagnostics;lock(gate)diagnostics=diagnostic==null?null:diagnostic.Diagnostics;
                    Journal("connect","NI AI connected; outputs not enabled");Log("四通道采集已连接，输出尚未启用。");
                }catch(Exception e){Fault(e);try{StopInternal();}catch{}throw;}
            }
        }
        // 确认映射和电平后建立输出任务，先发送全部断开。
        public void EnableOutputs(RelayConfiguration config)
        {
            config.Validate();lock(lifecycle){RequireLive();
                lock(outputGate){if(output!=null)throw new InvalidOperationException("输出已经启用");var created=outputFactory(config);
                    try{created.Start();lock(gate)if(!running)throw new InvalidOperationException("采集已故障，取消输出启用");output=created;commanded=(bool?[])created.LastCommanded.Clone();}
                    catch{try{created.Dispose();}catch{}commanded=new bool?[3];throw;}}
                Journal("outputs-enabled","P0.0 motor; P0.1 periodic; P0.2 impact; on levels="+String.Join("/",config.OnLevels.Select(x=>x.Value?"1":"0")));Log("输出任务已建立，三路均已发送断开命令；这不是机构反馈。");}
        }
        // 电机停机同时断开负载，两种负载禁止同时投入。
        public void CommandOutput(int channel,bool value)
        {
            if(channel<0 || channel>2)throw new ArgumentOutOfRangeException("channel");lock(lifecycle){RequireLive();
                try{lock(outputGate){RequireLive();if(output==null)throw new InvalidOperationException("当前仅采集。请先完成三路输出接线与电平确认。");
                        bool[] next=commanded.Select(v=>v==true).ToArray();if(value && commanded.Any(x=>!x.HasValue))throw new InvalidOperationException("输出状态未知，先停止并重新连接。");
                        if(channel>0 && value && (!next[0] || next[channel==1?2:1]))throw new InvalidOperationException("负载投入要求电机已发送运行命令，且另一工况已断开。");
                        if(channel==0 && !value)next=new bool[3];else next[channel]=value;
                        try{output.Write(next);commanded=(bool?[])output.LastCommanded.Clone();}catch(Exception e){Fault(e);throw;}}
                    Journal("output-command",channel+"="+value+"; command only, not feedback");Log("控制命令："+new string[]{"电机","周期负载离合器","冲击负载离合器"}[channel]+(value?"投入":"断开"));
                    if(channel==0 && Settings().SaveStartStop)BeginRecord(value?"MEOn":"MEOff",Settings().RecordSeconds*Settings().SampleRate,true);
                }catch(Exception e){if(!(e is InvalidOperationException)){Fault(e);}throw;}}
        }
        // 写入失败时标记未知，不能把失败命令视为已断开。
        void AllOff(bool close)
        {
            lock(outputGate){if(output!=null){Exception error=null;try{output.Write(new bool[3]);commanded=(bool?[])output.LastCommanded.Clone();}catch(Exception e){commanded=new bool?[3];error=e;}
                    if(close){try{output.Dispose();}catch(Exception e){commanded=new bool?[3];error=error==null?e:new AggregateException(error,e);}finally{output=null;}}
                    if(error!=null)throw error;
                }}
        }
        // 故障后先尝试断开输出，再请求采集线程退出。
        void Fault(Exception error)
        {
            running=false;Exception offError=null;try{AllOff(false);}catch(Exception off){offError=off;}
            bool first;lock(gate){first=lastError==null;lastError=error.ToString()+(offError==null?"":"\r\n断开输出失败，状态未知："+offError.Message);if(record!=null)recordState="interrupted";version++;}
            var active=coordinator;if(active!=null)active.RequestStop();if(first)Log("故障停止："+error.Message+"；请确认现场急停与机构状态。");
            if(first)try{Journal("fault-after-off-attempt",lastError);}catch{}
        }
        // 用未滤波换算值检查人工阈值，检查周期为一个采集块。
        void OnRaw(double[] raw,int n)
        {
            DesktopSettings cfg;lock(gate){rawVolts=new double[]{raw[n-1],raw[2*n-1],raw[3*n-1],raw[4*n-1]};cfg=settings.Clone();}
            if(cfg.SoftwareLimitsEnabled)for(int i=0;i<n;i++)if(Math.Abs(raw[i]*cfg.Gains[0]+cfg.Offsets[0])>cfg.MaximumRpm.Value || Math.Abs(raw[n+i]*cfg.Gains[1]+cfg.Offsets[1])>cfg.MaximumAbsTorque.Value || Math.Abs(raw[2*n+i]*cfg.Gains[2]+cfg.Offsets[2])>cfg.MaximumForce.Value)
                throw new InvalidOperationException("超过人工配置的软件阈值，已请求断开输出。此检查以整块采集完成为周期，不能代替硬件保护。");
        }
        // 维护显示缓存，并按目标点数完成定时记录。
        void OnBlock(IList<Sample> block)
        {
            List<Sample> ready=null;string path=null,tag=null,src=null;DesktopSettings cfg=null;
            lock(gate){if(!running)return;samples.AddRange(block);totalCount+=block.Count;if(samples.Count>120000)samples.RemoveRange(0,samples.Count-120000);
                if(record!=null && recordState=="recording"){record.AddRange(block.Take(recordTarget-record.Count));if(record.Count>=recordTarget){ready=record;record=null;path=recordPath;tag=recordTag;src=recordSource;cfg=recordSettings;recordState="saving";}}
                version++;}
            if(ready!=null){Files.SaveRecording(path,ready,src,cfg,tag);lock(gate){lastRecordingPath=path;recordState="complete";version++;}Journal("record-complete",path);Log("记录完成："+path);}
        }
        void Journal(string action,string detail){var journal=store as ICommandJournal;if(journal!=null)journal.WriteEvent(action,detail);}
        // 从下一个完成的采集块取数，不是硬件同步触发。
        void BeginRecord(string tag,int target,bool replace)
        {
            RequireLive();if(replace)FinishPartialRecord();var cfg=Settings();string path=Files.MakeRecordingPath(cfg,tag);lock(gate){if(record!=null && recordState=="recording" && !replace)throw new InvalidOperationException("已有记录进行中，请等待或取消。");
                record=new List<Sample>();recordTarget=target;recordPath=path;recordTag=tag;recordSource=source;recordSettings=cfg;recordState="recording";version++;}
            Journal("record-start",tag+"; next completed blocks; target="+target);Log("开始记录 "+tag+"，"+target+" 点；软件事件与硬件采样并非同步触发。");
        }
        // 提前终止时保留已取得的部分数据，并标注未完成。
        void FinishPartialRecord()
        {
            IList<Sample> part;string path,tag,src;DesktopSettings cfg;
            lock(gate){if(record==null)return;part=record;record=null;path=recordPath;tag=recordTag;src=recordSource;cfg=recordSettings;recordState="interrupted";version++;}
            if(part.Count==0)return;Files.SaveRecording(path,part,src,cfg,tag+"_partial");lock(gate){lastRecordingPath=path;recordState="partial";version++;}Journal("record-partial",path+"; acquired="+part.Count+"; planned="+recordTarget);Log("已保留未达预定时长的部分记录："+path);
        }
        public void RecordFlywheel(){lock(lifecycle){var cfg=Settings();BeginRecord(cfg.FlywheelAttached?"FW1":"FW0",RecordingPlan.FlywheelSeconds(cfg.FlywheelCycles)*cfg.SampleRate,false);}}
        public void RecordMotor(){lock(lifecycle){var cfg=Settings();BeginRecord("Manual",cfg.RecordSeconds*cfg.SampleRate,false);}}
        public void CancelRecording(){lock(gate){record=null;recordState="cancelled";version++;}Log("本段定时记录取消，原始连续会话仍保存。");}
        public void SetFlywheel(bool attached){var cfg=Settings();cfg.FlywheelAttached=attached;ApplySettings(cfg);Journal("flywheel-marker",attached?"attached (operator marker only)":"detached (operator marker only)");}
        // 先停止实时任务，再加载历史数据；回放禁用输出。
        public void OpenReplay(string path){lock(lifecycle){StopInternal();var loaded=Files.LoadCsv(path,Settings());lock(gate){samples.Clear();samples.AddRange(loaded.Samples);totalCount=samples.Count;replay=true;hardware=false;source=loaded.Source;positionAvailable=loaded.PositionAvailable;rawVolts=null;version++;}Log("历史回放："+path+"；输出控制已禁用。");}}
        public string ExportCache(){lock(lifecycle){IList<Sample> data=AllSamples();if(data.Count==0)throw new InvalidOperationException("没有可导出的数据");var cfg=Settings();string path=Files.MakeRecordingPath(cfg,"Export");Files.SaveRecording(path,data,source,cfg,"Export");Log("缓存已导出："+path);return path;}}
        public void ImportOriginalIni(string path){ApplySettings(Files.ImportOriginalIni(path,Settings()));}
        public double Analyze(double from,double to,bool steady){var part=AllSamples().Where(x=>x.Time>=from && x.Time<=to).ToArray();if(part.Length<2)throw new ArgumentException("选段至少需要两个点");return SpeedAnalysis.Coefficient(part.Max(x=>x.Rpm),part.Min(x=>x.Rpm),part.Average(x=>x.Rpm),steady);}
        public void Stop(){lock(lifecycle)StopInternal();}
        // 先断开输出，再清理输入与文件，并保留部分记录。
        void StopInternal()
        {
            running=false;var errors=new List<Exception>();try{AllOff(true);}catch(Exception e){errors.Add(e);}
            try{Journal("stop-after-off-attempt",errors.Count==0?"off command attempted before input cleanup; not mechanical feedback":"off failed; output state unknown");}catch(Exception e){errors.Add(e);}
            lock(gate){version++;if(record!=null)recordState="interrupted";}
            if(coordinator!=null){try{coordinator.Stop();coordinator.Dispose();coordinator=null;}catch(Exception e){errors.Add(e);}}
            if(coordinator==null)try{FinishPartialRecord();}catch(Exception e){errors.Add(e);}
            if(coordinator==null && store!=null){try{store.Dispose();}catch(Exception e){errors.Add(e);}finally{store=null;}}
            if(coordinator==null)input=null;if(errors.Count>0){var e=new AggregateException("停止时存在错误，输出状态请在现场确认",errors);lock(gate)lastError=e.ToString();Log(e.Message);throw e;}
        }
        // 密码加盐派生保存，不保存明文。
        public void ConfigureTeacherLock(string password)
        {
            if(String.IsNullOrEmpty(password) || password.Length<8)throw new ArgumentException("教师密码至少8位");lock(lifecycle){lock(gate){RequireUnlocked();var next=settings.Clone();var salt=new byte[16];using(var rng=RandomNumberGenerator.Create())rng.GetBytes(salt);
                next.TeacherSalt=Convert.ToBase64String(salt);next.TeacherHash=Convert.ToBase64String(Derive(password,salt));Files.SaveSettings(next);settings=next;version++;}}
        }
        static byte[] Derive(string password,byte[] salt){using(var hash=new Rfc2898DeriveBytes(password,salt,100000,HashAlgorithmName.SHA256))return hash.GetBytes(32);}
        public void LockParameters(){lock(gate){if(String.IsNullOrEmpty(settings.TeacherHash))throw new InvalidOperationException("请先设置教师密码");unlocked=false;version++;}}
        public bool UnlockParameters(string password){lock(gate){if(String.IsNullOrEmpty(settings.TeacherHash)){unlocked=true;return true;}byte[] actual=Derive(password,Convert.FromBase64String(settings.TeacherSalt)),expected=Convert.FromBase64String(settings.TeacherHash);int diff=0;for(int i=0;i<actual.Length;i++)diff|=actual[i]^expected[i];if(diff==0)unlocked=true;version++;return diff==0;}}
        public void Dispose(){lock(lifecycle){if(disposed)return;Exception stopError=null;try{StopInternal();}catch(Exception e){stopError=e;}disposed=true;
            try{Files.SaveSettings(Settings());}catch(Exception save){if(stopError!=null)throw new AggregateException("断开输出/清理与保存设置均出现错误，请确认现场机构",stopError,save);throw;}
            if(stopError!=null)throw stopError;}}
    }
}
