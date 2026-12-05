using System;
using System.IO;
using System.Windows.Forms;
using NiMotor.Application;
using NiMotor.Daq;
using NiMotor.Persistence;

[assembly: System.Runtime.Versioning.TargetFramework(
    ".NETFramework,Version=v4.8",
    FrameworkDisplayName = ".NET Framework 4.8")]
[assembly: System.Reflection.AssemblyTitle("NiMotor 双工况飞轮调速实验控制系统")]
[assembly: System.Reflection.AssemblyVersion("1.1.0.0")]
[assembly: System.Reflection.AssemblyFileVersion("1.1.0.0")]
namespace NiMotor.Desktop
{
    static class Program
    {
        [STAThread]
        static int Main(string[] args)
        {
            System.Windows.Forms.Application.EnableVisualStyles();
            System.Windows.Forms.Application.SetCompatibleTextRenderingDefault(false);
            string root = AppDomain.CurrentDomain.BaseDirectory;
            try
            {
                // 集中连接文件服务、NI 输入输出和主窗口。
                using (var controller = new ExperimentController(
                    root,
                    new DesktopFiles(root),
                    config => new NiAnalogInput(config),
                    config => new NiDigitalOutputs(config),
                    (path, config, source) => new CsvSessionStore(path, config, source)))
                using (var window = new MainForm(controller, root, NiDigitalInput.ReadP1Line0))
                {
                    if (args.Length == 2 && args[0] == "--ui-check")
                    {
                        window.Show();
                        System.Windows.Forms.Application.DoEvents();
                        window.RefreshView();
                        window.Refresh();
                        System.Windows.Forms.Application.DoEvents();
                        window.SaveUiCheck(Path.GetFullPath(args[1]));
                        return 0;
                    }

                    System.Windows.Forms.Application.Run(window);
                }

                return 0;
            }
            catch (Exception e)
            {
                try
                {
                    File.AppendAllText(
                        Path.Combine(root, "startup_error.log"),
                        DateTime.Now + " " + e + Environment.NewLine);
                }
                catch
                {
                }

                if (args.Length == 0)
                {
                    MessageBox.Show(
                        e.Message + "\r\n请查看程序目录 startup_error.log。",
                        "NiMotor 启动失败",
                        MessageBoxButtons.OK,
                        MessageBoxIcon.Error);
                }
                else
                {
                    Console.Error.WriteLine(e);
                }

                return 1;
            }
        }
    }
}
