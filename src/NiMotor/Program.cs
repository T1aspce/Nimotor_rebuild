using System;
using System.IO;
using System.Windows.Forms;

namespace NiMotor
{
    static class Program
    {
        [STAThread]
        static void Main()
        {
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            string settings = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "NiMotor_Reconstruction", "NiMotor.ini");
            using (var main = new MainForm())
            {
                main.ApplySettings(ExperimentSettings.Load(settings, Path.Combine(Application.StartupPath, "NiMotor.ini")));
                if (!main.Login())
                    return;
                main.FormClosed += delegate
                {
                    try
                    {
                        main.ReadSettings().Save(settings);
                    }
                    catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException)
                    {
                        MessageBox.Show("实验设置未保存：" + ex.Message, "NiMotor");
                    }
                };
                Application.Run(main);
            }
        }
    }
}
