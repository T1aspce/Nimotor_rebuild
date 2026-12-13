using System;
using System.Globalization;
namespace NiMotor
{
    static class Probe
    {
        static int Main(string[] args)
        {
            CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;
            var raw = new double[] { 2, 4, 6, 6, 8, 10, 2, 4, 6, 0, 1, 5 };
            var a = Acquisition.ConvertBlock(raw, 100, 1000, 10, 2);
            var b = Acquisition.ConvertBlock(raw, 100, 0, 0, 16);
            if (a[0][2] != 30 || Math.Abs(a[1][2] - .3) > 1e-10 || a[2][2] != 10 || a[3][2] != 5 || b[0][2] != 1000 || b[1][2] != 3)
                return 2;
            if (args.Length == 1 && args[0] == "wiring")
            {
                uint? serial = null;
                Console.WriteLine("device,serial,terminal,actualHz,batch,samplesPerChannel,total");
                foreach (int terminal in new[] { AnalogCard.DefaultTerminal, AnalogCard.SingleEnded, AnalogCard.Differential })
                    using (var device = new AnalogCard(1000, terminal))
                    {
                        device.Start();
                        if (device.Simulated || (serial.HasValue && serial.Value != device.Serial))
                            return 4;
                        serial = device.Serial;
                        for (int i = 1; i <= 3; i++)
                        {
                            var data = device.Read();
                            if (data.Length != 4000 || device.ActualRate != 1000 || Array.Exists(data, v => double.IsNaN(v) || double.IsInfinity(v)))
                                return 5;
                            Console.WriteLine("{0},{1},{2},{3},{4},{5},{6}", device.Name, device.Serial, terminal, device.ActualRate, i, data.Length / 4, data.Length);
                        }
                    }
                return 0;
            }
            if (args.Length == 1 && args[0] == "stats")
            {
                using (var card = new AnalogCard(1000, AnalogCard.SingleEnded))
                {
                    card.Start();
                    if (card.Simulated)
                        throw new Exception("Physical device required");
                    Console.WriteLine("device,serial,rate,channel,minV,maxV,meanV,stddevV");
                    for (int batch = 1; batch <= 2; batch++)
                    {
                        double[] values = card.Read();
                        for (int channel = 0; channel < 4; channel++)
                        {
                            double min = double.PositiveInfinity, max = double.NegativeInfinity, sum = 0;
                            for (int i = 0; i < card.ActualRate; i++)
                            {
                                double value = values[channel * (int)card.ActualRate + i];
                                min = Math.Min(min, value);
                                max = Math.Max(max, value);
                                sum += value;
                            }
                            double mean = sum / card.ActualRate, squares = 0;
                            for (int i = 0; i < card.ActualRate; i++)
                            {
                                double delta = values[channel * (int)card.ActualRate + i] - mean;
                                squares += delta * delta;
                            }
                            Console.WriteLine("{0},{1},{2},{3},{4:R},{5:R},{6:R},{7:R}",
                                card.Name, card.Serial, card.ActualRate, channel, min, max, mean,
                                Math.Sqrt(squares / card.ActualRate));
                        }
                    }
                }
                return 0;
            }
            using (var card = new AnalogCard(10, AnalogCard.SingleEnded))
            {
                card.Start();
                if (card.Simulated)
                    throw new Exception("Physical device required");
                Console.WriteLine("device,serial,requestedHz,actualHz,batch,samplesPerChannel,total");
                foreach (int hz in new[] { 10, 20, 50, 100, 200, 250, 500, 1000 })
                {
                    card.ChangeRate(hz);
                    for (int batch = 1; batch <= 3; batch++)
                    {
                        var x = card.Read();
                        if (x.Length != 4 * hz || Math.Abs(card.ActualRate - hz) > 1e-6 || Array.Exists(x, v => double.IsNaN(v) || double.IsInfinity(v)))
                            return 3;
                        Console.WriteLine("{0},{1},{2},{3},{4},{5},{6}", card.Name, card.Serial, hz, card.ActualRate, batch, x.Length / 4, x.Length);
                    }
                }
            }
            return 0;
        }
    }
}
