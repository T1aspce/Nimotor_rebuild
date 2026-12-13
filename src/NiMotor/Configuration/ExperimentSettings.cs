using System;
using System.IO;

namespace NiMotor
{
    // 二进制配置中的接线编码为 0 默认、1 单端、2 差分。
    internal sealed class ExperimentSettings
    {
        internal int Wiring = 1, Cycles = 3, Seconds = 15;
        internal bool SaveTransition = true;
        private static readonly int[] Durations = { 10, 15, 20, 25, 30, 45, 60, 90, 120 };

        private static uint Crc(byte[] bytes, int start, int length)
        {
            uint value = uint.MaxValue;
            for (int i = start; i < start + length; i++)
            {
                value ^= bytes[i];
                for (int bit = 0; bit < 8; bit++)
                    value = (value >> 1) ^ ((value & 1) == 0 ? 0u : 0xedb88320u);
            }
            return ~value;
        }

        internal static ExperimentSettings Load(string userPath, string originalPath)
        {
            foreach (string path in new[] { userPath, originalPath })
            {
                if (!File.Exists(path))
                    continue;
                try
                {
                    using (var input = File.OpenRead(path))
                    using (var reader = new BinaryReader(input))
                    {
                        if (input.Length != 8192)
                            continue;
                        byte[] data = reader.ReadBytes(8192);
                        // 先验证数据区的长度与 CRC，再按固定偏移读取各字段。
                        if (data.Length != 8192 || Crc(data, 512, 7680) != BitConverter.ToUInt32(data, 244))
                            continue;
                        int wire = BitConverter.ToInt32(data, 0xc8c);
                        int cycles = BitConverter.ToInt32(data, 0xc90);
                        int seconds = BitConverter.ToInt32(data, 0xc94);
                        if (wire < 0 || wire > 2 || cycles < 1 || cycles > 5 ||
                            Array.IndexOf(Durations, seconds) < 0 || data[0xc46] > 1)
                            continue;
                        return new ExperimentSettings
                        {
                            Wiring = wire,
                            Cycles = cycles,
                            Seconds = seconds,
                            SaveTransition = data[0xc46] != 0
                        };
                    }
                }
                catch (IOException) { }
                catch (UnauthorizedAccessException) { }
            }
            return new ExperimentSettings();
        }

        private static void Put(byte[] data, int offset, int value)
        {
            BitConverter.GetBytes(value).CopyTo(data, offset);
        }

        internal void Save(string userPath)
        {
            // 保存到当前用户目录，保留程序目录中的初始配置。
            var data = new byte[8192];
            Put(data, 0xc40, 3);
            data[0xc45] = 1;
            data[0xc46] = SaveTransition ? (byte)1 : (byte)0;
            Put(data, 0xc88, 1);
            Put(data, 0xc8c, Wiring);
            Put(data, 0xc90, Cycles);
            Put(data, 0xc94, Seconds);
            Put(data, 240, unchecked((int)Crc(data, 0, 240)));
            Put(data, 244, unchecked((int)Crc(data, 512, 7680)));
            Directory.CreateDirectory(Path.GetDirectoryName(userPath));
            string temp = userPath + "." + Guid.NewGuid().ToString("N") + ".tmp";
            try
            {
                File.WriteAllBytes(temp, data);
                if (File.Exists(userPath))
                    File.Replace(temp, userPath, null);
                else
                    File.Move(temp, userPath);
            }
            finally { if (File.Exists(temp)) File.Delete(temp); }
        }
    }
}
