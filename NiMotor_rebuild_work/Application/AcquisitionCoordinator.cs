// 在后台线程完成读取、保存、处理和结果通知。
using System;
using System.Collections.Generic;
using System.Threading;
using NiMotor.Core;

namespace NiMotor.Application
{
    public sealed class AcquisitionCoordinator : IDisposable
    {
        readonly IRawVoltageSource source;
        readonly IRawBlockStore store;
        readonly int rate;
        readonly object filterGate=new object();
        int window,revision;
        double speedDelta,torqueDelta;
        double[] gains,offsets;
        readonly ManualResetEvent stop=new ManualResetEvent(false);
        Thread worker;
        bool started,disposed;
        public Exception LastError {get;private set;}
        public event Action<IList<Sample>> BlockReady;
        public event Action<Exception> Faulted;
        public event Action<double[],int> RawBlockReady;
        public event Action<AcquisitionMetrics> MetricsReady;
        public AcquisitionCoordinator(IRawVoltageSource source,BenchConfiguration config,IRawBlockStore store)
        {
            if(source==null || store==null)throw new ArgumentNullException();config.Validate();
            this.source=source;this.store=store;rate=config.SampleRate;window=config.Window;
            speedDelta=config.SpeedDelta;torqueDelta=config.TorqueDelta;
            gains=(double[])config.Gains.Clone();offsets=(double[])config.Offsets.Clone();
        }
        // 启动输入任务后再创建后台线程。
        public void Start()
        {
            if(started)throw new InvalidOperationException("Create a new session before restarting acquisition");
            started=true;
            try {
                source.Start();var diagnostics=source as ISourceDiagnostics;var diagnosticStore=store as ISessionDiagnostics;
                if(diagnostics!=null && diagnosticStore!=null)diagnosticStore.SetDiagnostics(diagnostics.Diagnostics);
                worker=new Thread(Run);worker.IsBackground=true;worker.Start();
            }
            catch(Exception error) {
                LastError=error;
                try {source.Dispose();}catch(Exception cleanup){LastError=new AggregateException(error,cleanup);}
                store.Complete(LastError);throw;
            }
        }
        // 每块读取约一秒数据，先保存原始电压，再处理并通知界面。
        void Run()
        {
            try {
                OriginalSignal processor=null;int seen=-1;long blocks=0;
                while(!stop.WaitOne(0)) {
                    // 参数在块边界切换，保留上一块的累计时间。
                    lock(filterGate)if(seen!=revision){processor=new OriginalSignal(rate,speedDelta,torqueDelta,window,processor==null?0:processor.NextTime,gains,offsets);seen=revision;
                        var journal=store as IProcessingJournal;if(journal!=null)journal.ProcessingChanged(gains,offsets,speedDelta,torqueDelta,window);}
                    var clock=System.Diagnostics.Stopwatch.StartNew();var raw=source.ReadGrouped(rate);double readMs=clock.Elapsed.TotalMilliseconds;
                    store.AppendRaw(raw,rate);
                    double rawStoreMs=clock.Elapsed.TotalMilliseconds-readMs;
                    var rawNotify=RawBlockReady;if(rawNotify!=null)rawNotify(raw,rate);
                    var block=processor.Process(raw,rate,source.Source);
                    double processEnd=clock.Elapsed.TotalMilliseconds;
                    store.AppendProcessed(block);
                    double stored=clock.Elapsed.TotalMilliseconds;
                    var metrics=MetricsReady;if(metrics!=null)metrics(new AcquisitionMetrics{Blocks=++blocks,ReadMilliseconds=readMs,ProcessMilliseconds=processEnd-readMs-rawStoreMs,StoreMilliseconds=rawStoreMs+stored-processEnd,TotalMilliseconds=stored});
                    var notify=BlockReady;if(notify!=null)notify(block);
                }
            }catch(Exception error){LastError=error;ReportFault(error);}
            finally {
                try {source.Dispose();}catch(Exception cleanup){LastError=LastError==null?cleanup:new AggregateException(LastError,cleanup);}
                try {store.Complete(LastError);}catch(Exception cleanup){LastError=LastError==null?cleanup:new AggregateException(LastError,cleanup);}
                if(LastError!=null)ReportFault(LastError);
            }
        }
        public void RequestStop(){stop.Set();}
        void ReportFault(Exception error){var notify=Faulted;if(notify!=null)try{notify(error);}catch{}}
        // 运行中仅更新处理参数，采样率需要停机后修改。
        public void UpdateProcessing(BenchConfiguration config)
        {
            config.Validate();if(config.SampleRate!=rate)throw new InvalidOperationException("先停止采集再改采样率");
            lock(filterGate){window=config.Window;speedDelta=config.SpeedDelta;torqueDelta=config.TorqueDelta;gains=(double[])config.Gains.Clone();offsets=(double[])config.Offsets.Clone();revision++;}
        }
        // 请求退出并等待采集线程完成资源清理。
        public void Stop()
        {
            if(disposed)return;RequestStop();
            if(worker!=null && worker!=Thread.CurrentThread && !worker.Join(6500))
                throw new InvalidOperationException("Input worker did not finish; state is unverified");
        }
        public void Dispose(){if(disposed)return;Stop();disposed=true;stop.Dispose();}
    }
}
