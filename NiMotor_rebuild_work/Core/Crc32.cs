namespace NiMotor.Core
{
    public static class Crc32
    {
        // 按偏移和长度计算 CRC32，用于核对原版配置文件。
        public static uint Compute(byte[] bytes, int offset, int length)
        {
            uint value = 0xffffffffU;
            for (int i = offset; i < offset + length; i++)
            {
                value ^= bytes[i];
                for (int bit = 0; bit < 8; bit++)
                {
                    value = (value & 1) != 0 ? (value >> 1) ^ 0xedb88320U : value >> 1;
                }
            }

            return value ^ 0xffffffffU;
        }
    }
}
