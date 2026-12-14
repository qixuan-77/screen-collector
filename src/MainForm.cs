using System;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace ScreenCollector
{
    internal sealed partial class MainForm : Form
    {
        private const string Title = "屏幕图片采集器";
        private const int StopId = 712;
        [DllImport("user32.dll")] private static extern bool RegisterHotKey(IntPtr hwnd, int id, uint modifiers, uint key);
        [DllImport("user32.dll")] private static extern bool UnregisterHotKey(IntPtr hwnd, int id);
        [DllImport("wtsapi32.dll")] private static extern bool WTSRegisterSessionNotification(IntPtr hwnd, uint flags);
        [DllImport("wtsapi32.dll")] private static extern bool WTSUnRegisterSessionNotification(IntPtr hwnd);
        private Rectangle capture, monitor;
        private CancellationTokenSource cancellation;
        private bool choosing, hotkey, closing, sessionEvents;
        private string stopMessage;
        private readonly Stopwatch sinceSave = new Stopwatch();

        internal MainForm()
        {
            InitView();
            folder.Text = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "截图");
            folder.TextChanged += delegate { tips.SetToolTip(folder, folder.Text); };
            Shown += delegate { ShowPathEnd(); };
            chooseCapture.Click += delegate { SelectRegion(false); };
            chooseMonitor.Click += delegate { SelectRegion(true); };
            browse.Click += delegate { SelectFolder(); };
            open.Click += delegate { OpenFolder(); };
            toggle.Click += delegate { if (cancellation == null) StartCapture(); else StopCapture(null); };
            sessionEvents = WTSRegisterSessionNotification(Handle, 0);
            SetAvailability();
        }

        private void SetAvailability()
        {
            bool running = cancellation != null;
            bool idle = !choosing && !running;
            tips.Active = idle;
            chooseCapture.Enabled = seconds.Enabled = sensitivity.Enabled = browse.Enabled = open.Enabled = idle;
            folder.ReadOnly = !idle;
            folder.BackColor = Color.White;
            chooseMonitor.Enabled = idle && !capture.IsEmpty;
            chooseCapture.Text = capture.IsEmpty ? "选择外框" : "调整外框";
            chooseMonitor.Text = monitor.IsEmpty ? "选择内框" : "调整内框";
            toggle.Text = running ? "停止采集" : "开始采集";
            toggle.Accent = running ? Palette.Red : Palette.Blue;
            toggle.Enabled = running ? !cancellation.IsCancellationRequested : idle && !monitor.IsEmpty;
            toggle.Invalidate();
            Invalidate();
        }

        private void Status(string line, string detail, Color color, int progress = 0)
        {
            heading = line;
            hint = detail;
            statusColor = color;
            percent = progress;
            Invalidate();
        }
        private void BringBack()
        {
            if (WindowState == FormWindowState.Minimized) WindowState = FormWindowState.Normal;
            Activate();
        }
        private void Alert(string message)
        {
            BringBack();
            MessageBox.Show(this, message, Title, MessageBoxButtons.OK, MessageBoxIcon.Warning);
        }

        private async void SelectRegion(bool inner)
        {
            if (choosing || cancellation != null || (inner && capture.IsEmpty)) return;
            choosing = true;
            SetAvailability();
            Hide();
            string error = null;
            try
            {
                await Task.Delay(230);
                if (IsDisposed) return;
                using (var picker = new SelectionForm(capture, monitor, inner))
                {
                    if (picker.ShowDialog() == DialogResult.OK)
                    {
                        Rectangle rect = picker.Selected;
                        if (!Desktop.OnScreens(rect) || (inner && !capture.Contains(rect)))
                            throw new ArgumentException("选区必须完整位于可见屏幕内，内框不得超出外框。请避开显示器之间的空隙。");
                        if (inner) monitor = rect;
                        else
                        {
                            capture = rect;
                            if (!capture.Contains(monitor)) monitor = Rectangle.Empty;
                        }
                        Status(monitor.IsEmpty ? "外框已就绪" : "可以开始采集",
                            monitor.IsEmpty ? "在蓝色外框内选择要监测的细节。" : "若主窗口遮挡选区，开始时将自动最小化。", Palette.Blue);
                    }
                }
            }
            catch (Exception ex) { error = ex.Message; }
            finally
            {
                choosing = false;
                if (!IsDisposed)
                {
                    SetAvailability();
                    Show();
                    BringBack();
                    if (monitor.IsEmpty) chooseMonitor.Focus();
                    else toggle.Focus();
                    ShowPathEnd();
                    if (error != null) Alert("选区失败。\r\n" + error);
                }
            }
        }

        private void ShowPathEnd()
        {
            folder.Select(folder.TextLength, 0);
            folder.ScrollToCaret();
            tips.SetToolTip(folder, folder.Text);
        }
        private string LocalFolder()
        {
            string text = folder.Text.Trim().Trim('"').Replace('/', '\\');
            if (text.Length < 3 || !Char.IsLetter(text[0]) || text[1] != ':' || text[2] != '\\')
                throw new ArgumentException("请输入本地文件夹的完整路径，例如 D:\\图片。");
            string path = Path.GetFullPath(text);
            if (new DriveInfo(Path.GetPathRoot(path)).DriveType == DriveType.Network)
                throw new ArgumentException("请选择本地磁盘，不能使用映射的网络驱动器。");
            return path;
        }
        private void SelectFolder()
        {
            using (var dialog = new FolderBrowserDialog { Description = "选择保存 PNG 图片的本地文件夹" })
            {
                try { dialog.SelectedPath = LocalFolder(); } catch (Exception) { dialog.SelectedPath = ""; }
                if (dialog.ShowDialog(this) == DialogResult.OK)
                {
                    folder.Text = dialog.SelectedPath;
                    ShowPathEnd();
                }
            }
        }
        private void OpenFolder()
        {
            try
            {
                string path = LocalFolder();
                Directory.CreateDirectory(path);
                Process.Start(new ProcessStartInfo(path) { UseShellExecute = true });
            }
            catch (Exception ex) { Alert("打开保存目录失败。\r\n" + ex.Message); }
        }

        private async void StartCapture()
        {
            string path;
            try
            {
                if (!Desktop.OnScreens(capture) || !Desktop.OnScreens(monitor) || !capture.Contains(monitor))
                    throw new ArgumentException("选区无效或显示器已变更，请重新选择两个区域。");
                path = LocalFolder();
            }
            catch (Exception ex) { Alert(ex.Message); return; }

            var source = new CancellationTokenSource();
            cancellation = source;
            int delay = Decimal.ToInt32(seconds.Value * 1000);
            count = 0;
            stopMessage = null;
            sinceSave.Reset();
            hotkey = RegisterHotKey(Handle, StopId, 0x4003, (uint)Keys.F8);
            string stopHint = hotkey ? "Ctrl + Alt + F8 停止" : "还原窗口后点击停止";
            var updates = new Progress<CaptureUpdate>(u =>
            {
                if (source != cancellation || source.IsCancellationRequested) return;
                count = u.Count;
                if (u.Phase == Phase.Saved) sinceSave.Restart();
                if (u.Phase == Phase.Covered)
                    Status("窗口遮挡，监测已暂停", "移开本窗口或最小化后，自动重新等待稳定。", Color.DarkOrange);
                else if (u.Phase == Phase.Settling)
                    Status("等待画面稳定", String.Format("{0:0.0} / {1:0.0} 秒    ·    {2}",
                        u.StableMs / 1000.0, delay / 1000.0, stopHint), Palette.Blue, u.StableMs * 100 / delay);
                else if (sinceSave.IsRunning && sinceSave.ElapsedMilliseconds < 1200)
                    Status("截图已保存", u.LastFile + "    ·    " + stopHint, Palette.Teal);
                else
                    Status("等待画面变化", u.LastFile + "    ·    " + stopHint, Palette.Teal);
                string caption = heading + "  ·  " + count + " 张  |  " + Title;
                if (Text != caption) Text = caption;
            });
            var session = new CaptureSession(Handle, capture, monitor, sensitivity.Value, delay, path, updates);
            SetAvailability();
            Status("准备采集", stopHint, Palette.Blue);
            bool obscured = Desktop.Covers(Handle, capture);
            if (obscured) WindowState = FormWindowState.Minimized;
            string error = null;
            try
            {
                if (obscured)
                {
                    // Wait for the Windows minimize animation before starting the observation clock.
                    await Task.Delay(250, source.Token);
                }
                if (!source.IsCancellationRequested) await Task.Run(() => session.Run(source.Token));
            }
            catch (OperationCanceledException) { }
            catch (Exception ex) { error = ex.Message; }
            finally
            {
                count = session.Count;
                cancellation = null;
                source.Dispose();
                if (hotkey) UnregisterHotKey(Handle, StopId);
                hotkey = false;
            }
            if (closing) { Close(); return; }
            Text = Title;
            SetAvailability();
            string summary = session.LastFile == null ? "本次未保存图片。" : "最后保存  " + session.LastFile;
            Status(error == null ? "已停止" : "采集失败，已停止", stopMessage ?? summary, error == null ? Palette.Muted : Palette.Red);
            if (error != null) Alert(error);
            else if (WindowState == FormWindowState.Minimized) BringBack();
        }

        private void StopCapture(string reason)
        {
            if (cancellation == null || cancellation.IsCancellationRequested) return;
            stopMessage = reason;
            cancellation.Cancel();
            SetAvailability();
            Status("正在停止", "正在结束监测并关闭文件。", Palette.Muted);
        }
        protected override void WndProc(ref Message m)
        {
            if (m.Msg == 0x0312 && m.WParam.ToInt32() == StopId) StopCapture(null);
            if (m.Msg == 0x007E && normal != null) // WM_DISPLAYCHANGE
            {
                StopCapture("屏幕布局已改变，请重新框选。");
                capture = monitor = Rectangle.Empty;
                SetAvailability();
                Status("屏幕布局已改变", "请重新选择两个区域。", Palette.Muted);
            }
            if (m.Msg == 0x02B1 && (m.WParam.ToInt32() == 7 || m.WParam.ToInt32() == 2 || m.WParam.ToInt32() == 4))
                StopCapture("桌面已锁定或断开。");
            if (m.Msg == 0x0218 && m.WParam.ToInt32() == 4) StopCapture("系统进入睡眠。");
            base.WndProc(ref m);
            if (m.Msg == 0x02E0 && normal != null) ScaleView((uint)(m.WParam.ToInt64() & 65535));
        }
        protected override void OnFormClosing(FormClosingEventArgs e)
        {
            if (cancellation != null)
            {
                closing = true;
                e.Cancel = true;
                StopCapture(null);
            }
            else if (sessionEvents) { WTSUnRegisterSessionNotification(Handle); sessionEvents = false; }
            base.OnFormClosing(e);
        }
    }
}
