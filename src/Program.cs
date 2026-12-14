using System;
using System.Reflection;
using System.Windows.Forms;

[assembly: AssemblyTitle("屏幕图片采集器")]
[assembly: AssemblyProduct("屏幕图片采集器")]
[assembly: AssemblyDescription("监测局部画面变化，稳定后保存原始像素 PNG")]
[assembly: AssemblyVersion("1.0.0.0")]
[assembly: AssemblyFileVersion("1.0.0.0")]

namespace ScreenCollector
{
    internal static class Program
    {
        [STAThread]
        private static void Main()
        {
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            try { Application.Run(new MainForm()); }
            catch (Exception ex)
            {
                MessageBox.Show(ex.Message, "屏幕图片采集器", MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
        }
    }
}
