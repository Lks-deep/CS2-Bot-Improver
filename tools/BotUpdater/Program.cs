using System;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Threading;
using System.Windows.Forms;
using Microsoft.Win32;
using Timer = System.Windows.Forms.Timer;

namespace BotUpdater
{
    internal sealed class Window : Form
    {
        private readonly string root = AppDomain.CurrentDomain.BaseDirectory;
        private readonly Label status = new Label();
        private readonly Label notes = new Label();
        private readonly Label location = new Label();
        private readonly Button update = new Button();
        private readonly Button restore = new Button();
        private readonly Timer timer = new Timer { Interval = 3000 };
        private string game;
        private string announced;
        private bool busy;

        [STAThread]
        private static void Main()
        {
            bool first;
            using (var mutex = new Mutex(true, "LksDeepCS2BotUpdater", out first))
            {
                if (!first) return;
                Application.EnableVisualStyles();
                Application.SetCompatibleTextRenderingDefault(false);
                Application.Run(new Window());
            }
        }

        private static bool Running()
        {
            var processes = Process.GetProcessesByName("cs2");
            foreach (Process process in processes) process.Dispose();
            return processes.Length > 0;
        }

        private Window()
        {
            Text = "CS2 人机更新器";
            StartPosition = FormStartPosition.CenterScreen;
            FormBorderStyle = FormBorderStyle.FixedSingle;
            MaximizeBox = false;
            AutoScaleMode = AutoScaleMode.Dpi;
            ClientSize = new Size(592, 396);
            BackColor = Color.FromArgb(24, 28, 34);
            ForeColor = Color.White;
            Font = new Font("Microsoft YaHei UI", 10f);
            var title = new Label { Text = "CS2 人机更新器", Font = new Font(Font.FontFamily, 17f, FontStyle.Bold) };
            Place(title, 24, 20, 380, 40);
            Place(status, 26, 70, 544, 56);
            status.ForeColor = Color.FromArgb(255, 186, 76);
            Place(notes, 26, 134, 540, 124);
            Place(location, 26, 267, 540, 49);
            location.Font = new Font(Font.FontFamily, 9f);
            location.ForeColor = Color.LightGray;
            var select = new Button { Text = "选择游戏目录" };
            Place(select, 26, 331, 138, 42);
            Place(restore, 176, 331, 160, 42);
            Place(update, 348, 331, 216, 42);
            restore.Text = "恢复原版";
            update.BackColor = Color.FromArgb(255, 186, 76);
            update.ForeColor = Color.FromArgb(32, 32, 32);
            select.Click += delegate {
                using (var dialog = new FolderBrowserDialog { Description = "请选择 CS2 的 game\\csgo 文件夹", ShowNewFolderButton = false })
                {
                    if (dialog.ShowDialog(this) != DialogResult.OK) return;
                    game = dialog.SelectedPath;
                    File.WriteAllText(Path.Combine(root, "game-path.txt"), game);
                    RefreshStatus();
                }
            };
            update.Click += delegate { Change(false); };
            restore.Click += delegate { Change(true); };
            string saved = Path.Combine(root, "game-path.txt");
            string steam = (string)Registry.GetValue(@"HKEY_LOCAL_MACHINE\SOFTWARE\WOW6432Node\Valve\Steam", "InstallPath", "");
            game = File.Exists(saved) ? File.ReadAllText(saved).Trim() :
                Path.Combine(steam ?? "", @"steamapps\common\Counter-Strike Global Offensive\game\csgo");
            timer.Tick += delegate { RefreshStatus(); };
            Shown += delegate { RefreshStatus(); timer.Start(); };
            FormClosed += delegate { timer.Dispose(); };
        }

        private void Place(Control control, int x, int y, int width, int height)
        {
            control.SetBounds(x, y, width, height);
            if (control is Button)
            {
                var button = (Button)control;
                button.FlatStyle = FlatStyle.Flat;
                button.BackColor = Color.FromArgb(48, 55, 65);
                button.FlatAppearance.BorderSize = 0;
            }
            Controls.Add(control);
        }

        private Installer CreateInstaller() { return new Installer(root, game, Running); }

        private void RefreshStatus()
        {
            if (busy) return;
            location.Text = game;
            update.Enabled = restore.Enabled = false;
            try
            {
                var installer = CreateInstaller();
                var latest = installer.Latest();
                var current = installer.Installed();
                bool available = current == null || new Version(current.Version) < new Version(latest.Version);
                bool running = Running();
                string installed = current == null ? "原版" : "v" + current.Version;
                status.Text = "当前  " + installed + "      " + (available ? "发现更新  v" + latest.Version : "已是最新版本") +
                    (running ? "\nCS2 正在运行，退出后即可更新或恢复。" : "");
                notes.Text = latest.Notes;
                update.Text = available ? "一键更新到 v" + latest.Version : "已更新";
                update.Enabled = available && !running;
                restore.Enabled = current != null && !running;
                if (available && announced != latest.Version)
                {
                    announced = latest.Version;
                    System.Media.SystemSounds.Asterisk.Play();
                    if (WindowState == FormWindowState.Minimized) WindowState = FormWindowState.Normal;
                }
            }
            catch (Exception ex)
            {
                status.Text = ex.Message;
                notes.Text = "";
            }
        }

        private void Change(bool rollback)
        {
            busy = true;
            try
            {
                var installer = CreateInstaller();
                if (rollback) installer.Restore();
                else installer.Install();
                MessageBox.Show(this, (rollback ? "已恢复原版。" : "更新完成。") + "\n请用 Panel 的机器人模式启动 CS2。");
            }
            catch (Exception ex) { MessageBox.Show(this, ex.Message, "操作未完成"); }
            finally { busy = false; RefreshStatus(); }
        }
    }
}
