using System;
using System.IO;
using System.Windows.Forms;

namespace NiMotor
{
    public partial class ExperimentLogin : Form
    {
        public ExperimentLogin()
        {
            InitializeComponent();
            confirm.Click += Confirm;
        }
        public string StudentId
        {
            get
            {
                return number.Text.Trim();
            }
        }
        public string StudentName
        {
            get
            {
                return student.Text.Trim();
            }
        }
        public int Wiring
        {
            get
            {
                return single.Checked ? 0 : differential.Checked ? 1 : 2;
            }
        }
        public bool OnDesktop
        {
            get
            {
                return desktop.Checked;
            }
        }

        public void Populate(string id, string name, int mode, bool useDesktop, bool allowWiring)
        {
            number.Text = id;
            student.Text = name;
            single.Checked = mode == 0;
            differential.Checked = mode == 1;
            automatic.Checked = mode == 2;
            desktop.Checked = useDesktop;
            program.Checked = !useDesktop;
            wiring.Enabled = allowWiring;
        }

        public static string DirectoryFor(string id, string name, bool useDesktop)
        {
            string folder = id.Trim() + "-" + name.Trim();
            if (folder.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0 || folder.EndsWith("."))
                throw new ArgumentException("学号和姓名不能包含路径符号或以句点结尾。");
            string root = useDesktop ? Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory) : Application.StartupPath;
            return Path.Combine(root, "Dat", folder);
        }

        private void Confirm(object sender, EventArgs e)
        {
            try
            {
                Directory.CreateDirectory(DirectoryFor(StudentId, StudentName, OnDesktop));
                DialogResult = DialogResult.OK;
            }
            catch (Exception ex) { MessageBox.Show(this, ex.Message, "无法创建实验目录"); }
        }
    }
}
