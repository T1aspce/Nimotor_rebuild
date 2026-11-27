// 校验原软件配置文件中的 CRC32。
namespace NiMotor.Core
{
    public static class Crc32
    {
        // 按指定字节区间计算校验值。
        public static uint Compute(byte[] bytes,int offset,int length)
        {
            uint value=0xffffffffU;
            for(int i=offset;i<offset+length;i++){value^=bytes[i];for(int bit=0;bit<8;bit++)value=(value&1)!=0?(value>>1)^0xedb88320U:value>>1;}
            return value^0xffffffffU;
        }
    }
}
