// 实现原软件的电压换算、限幅和滑动平均。
using System;
using System.Collections.Generic;

namespace NiMotor.Core
{
    // 换算与滤波来自原程序 0x4029f0/0x407ac0，默认系数不能代替现场标定。
    public sealed class OriginalSignal
    {
        readonly int rate,width;
        readonly double speedDelta,torqueDelta;
        readonly double[] gains,offsets;
        double nextTime;
        public double NextTime {get{return nextTime;}}
        public OriginalSignal(int sampleRate,double speedDelta,double torqueDelta,int window,double startTime=0,double[] gains=null,double[] offsets=null)
        {
            if(sampleRate<=0 || !Finite(speedDelta) || !Finite(torqueDelta) || window<1)throw new ArgumentException("Invalid processor settings");
            rate=sampleRate;this.speedDelta=speedDelta;this.torqueDelta=torqueDelta;width=Math.Min(60,window);
            this.gains=gains==null?new double[]{250,.75,2.5,1}:(double[])gains.Clone();
            this.offsets=offsets==null?new double[]{-500,-4.5,-5,0}:(double[])offsets.Clone();nextTime=startTime;
            if(this.gains.Length!=4 || this.offsets.Length!=4 || Array.Exists(this.gains,v=>!Finite(v) || v==0) || Array.Exists(this.offsets,v=>!Finite(v)) || !Finite(startTime))throw new ArgumentException("Invalid conversion parameters");
        }
        public static bool Finite(double x) {return !double.IsNaN(x) && !double.IsInfinity(x);}
        // 先限制相邻点变化，再计算滑动平均；Δ≤0 时两级均关闭。
        public static double[] Filter(double[] input,double delta,double sampleRate,int window)
        {
            if(input==null || !Finite(delta) || !Finite(sampleRate) || sampleRate<=0 || window<1)throw new ArgumentException("Invalid filter input");
            double[] result=(double[])input.Clone();
            if(Array.Exists(result,x=>!Finite(x)))throw new ArgumentException("Nonfinite sample");
            if(delta<=0 || result.Length==0)return result;
            double step=(delta+delta)/sampleRate;
            if(!Finite(step))throw new ArgumentException("Filter step overflow");
            int width=Math.Min(window,60),count=0,cursor=0;
            double[] ring=new double[width];double total=0;
            for(int i=0;i<result.Length;i++) {
                double current=result[i];
                if(i+1<result.Length)result[i+1]=Math.Max(current-step,Math.Min(current+step,result[i+1]));
                if(width>1) {
                    count=Math.Min(count+1,width);total=(current-ring[cursor])+total;
                    result[i]=total/count;ring[cursor]=current;cursor=(cursor+1)%width;
                }
                if(!Finite(result[i]))throw new ArgumentException("Filter overflow");
            }
            return result;
        }
        // 前三路按增益与偏置换算，位置保留电压；仅转速和转矩滤波。
        public IList<Sample> Process(double[] grouped,int n,string source)
        {
            if(grouped==null || n<0 || grouped.Length!=4*n || String.IsNullOrWhiteSpace(source) || Array.Exists(grouped,x=>!Finite(x)))
                throw new ArgumentException("Four finite channel-grouped voltage vectors and provenance required");
            double[][] channels=new double[4][];
            for(int c=0;c<4;c++) {
                channels[c]=new double[n];for(int j=0;j<n;j++) {
                    channels[c][j]=grouped[c*n+j]*gains[c]+offsets[c];
                    if(!Finite(channels[c][j]))throw new ArgumentException("Converted voltage overflow");
                }
                if(c<2)channels[c]=Filter(channels[c],c==0?speedDelta:torqueDelta,rate,width);
            }
            var result=new List<Sample>(n);
            for(int j=0;j<n;j++) {
                result.Add(new Sample(nextTime,channels[0][j],channels[1][j],channels[2][j],channels[3][j],source));
                // 跨采集块连续计时，不因滤波参数修改而从零开始。
                nextTime+=1.0/rate;
            }
            return result;
        }
    }
}
