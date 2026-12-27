using System;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Threading;
using System.Windows.Forms;
using Microsoft.Win32;
using BotStudio;
using Timer = System.Windows.Forms.Timer;

[assembly: System.Reflection.AssemblyTitle("CS2 Bot Studio 2.0")]
[assembly: System.Reflection.AssemblyProduct("CS2 Bot Studio")]
[assembly: System.Reflection.AssemblyCompany("Lks-deep")]
[assembly: System.Reflection.AssemblyVersion("2.0.0.0")]
[assembly: System.Reflection.AssemblyFileVersion("2.0.0.0")]

namespace BotUpdater
{
    internal sealed class StudioWindow : Form
    {
        private readonly string root = AppDomain.CurrentDomain.BaseDirectory;
        private string game;
        private readonly Label status = new Label();
        private readonly Label notes = new Label();
        private readonly Label location = new Label();
        private readonly Button update = new Button();
        private readonly Button restore = new Button();
        private readonly Button settings = new Button();
        private readonly Button launch = new Button();
        private readonly Timer timer = new Timer { Interval = 2000 };
        private string announced;
        private bool busy;
        internal static readonly Color Surface = Color.FromArgb(25, 32, 42);
        internal static readonly Color Accent = Color.FromArgb(83, 220, 194);

        [STAThread]
        private static void Main()
        {
            bool first;
            using (var mutex = new Mutex(true, "LksDeepCS2BotStudio", out first))
            {
                if (!first) return;
                Application.EnableVisualStyles();
                Application.SetCompatibleTextRenderingDefault(false);
                Application.Run(new StudioWindow());
            }
        }

        private static bool Running()
        {
            var processes = Process.GetProcessesByName("cs2");
            foreach (var process in processes) process.Dispose();
            return processes.Length > 0;
        }

        private StudioWindow()
        {
            Text = "CS2 Bot Studio 2.0";
            Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath);
            StartPosition = FormStartPosition.CenterScreen;
            ClientSize = new Size(684, 460);
            FormBorderStyle = FormBorderStyle.FixedSingle;
            MaximizeBox = false;
            AutoScaleMode = AutoScaleMode.Dpi;
            Font = new Font("Microsoft YaHei UI", 10);
            BackColor = Surface;
            ForeColor = Color.White;
            var logo = new PictureBox { Image = Icon.ToBitmap(), SizeMode = PictureBoxSizeMode.Zoom };
            Place(logo, 24, 23, 58, 58);
            Place(new Label { Text = "CS2 Bot Studio 2.0", Font = new Font(Font.FontFamily, 20, FontStyle.Bold) }, 96, 20, 550, 40);
            Place(new Label { Text = "Lks-deep  ·  离线人机工作室", ForeColor = Color.LightGray }, 99, 65, 550, 28);
            Place(status, 26, 112, 630, 50);
            status.ForeColor = Accent;
            Place(notes, 26, 170, 630, 108);
            Place(location, 26, 280, 630, 50);
            location.ForeColor = Color.LightGray;
            var browse = new Button { Text = "游戏目录" };
            Place(browse, 26, 337, 125, 42);
            Place(settings, 165, 337, 154, 42);
            Place(restore, 332, 337, 152, 42);
            Place(update, 497, 337, 160, 42);
            Place(launch, 26, 394, 292, 42);
            launch.Text = "启动机器人模式";
            settings.Text = "机器人物品 / 设置";
            restore.Text = "恢复原版";
            launch.BackColor = Accent;
            launch.ForeColor = Surface;
            update.BackColor = Accent;
            update.ForeColor = Surface;
            var credit = new LinkLabel { Text = "来源：ed0ard / CS2-Bot-Improver", LinkColor = Accent, AutoSize = false, TextAlign = ContentAlignment.MiddleRight };
            Place(credit, 333, 394, 324, 42);
            credit.LinkClicked += delegate { Process.Start("https://github.com/ed0ard/CS2-Bot-Improver"); };
            browse.Click += delegate {
                using (var dialog = new FolderBrowserDialog { Description = "选择 CS2 的 game\\csgo 目录" })
                {
                    if (dialog.ShowDialog(this) != DialogResult.OK) return;
                    game = dialog.SelectedPath;
                    File.WriteAllText(Path.Combine(root, "game-path.txt"), game);
                    RefreshStatus();
                }
            };
            settings.Click += delegate {
                try { using (var dialog = new ProfilesWindow(game, Running)) dialog.ShowDialog(this); }
                catch (Exception ex) { MessageBox.Show(this, ex.Message, "设置"); }
            };
            update.Click += delegate { Change(false); };
            restore.Click += delegate { Change(true); };
            launch.Click += delegate { Launch(); };
            string saved = Path.Combine(root, "game-path.txt");
            string steam = (string)Registry.GetValue(@"HKEY_LOCAL_MACHINE\SOFTWARE\WOW6432Node\Valve\Steam", "InstallPath", "");
            game = File.Exists(saved) ? File.ReadAllText(saved).Trim() :
                Path.Combine(steam ?? "", @"steamapps\common\Counter-Strike Global Offensive\game\csgo");
            timer.Tick += delegate { RefreshStatus(); };
            Shown += delegate { RefreshStatus(); timer.Start(); };
            FormClosed += delegate { timer.Dispose(); };
        }

        private void Place(Control control, int x, int y, int w, int h)
        {
            control.SetBounds(x, y, w, h);
            if (control is Button)
            {
                var b = (Button)control;
                b.FlatStyle = FlatStyle.Flat; b.FlatAppearance.BorderSize = 0;
                b.BackColor = Color.FromArgb(49, 63, 77);
            }
            Controls.Add(control);
        }

        private Installer InstallerForGame() { return new Installer(root, game, Running); }

        private void RefreshStatus()
        {
            if (busy) return;
            location.Text = game;
            update.Enabled = restore.Enabled = settings.Enabled = launch.Enabled = false;
            try
            {
                var installer = InstallerForGame();
                var latest = installer.Latest();
                var current = installer.Installed();
                bool available = current == null || new Version(current.Version) < new Version(latest.Version);
                bool canStart = !Running();
                status.Text = "当前  " + (current == null ? "原版" : "v" + current.Version) +
                    "      " + (available ? "发现更新  v" + latest.Version : "已是最新版本") +
                    (canStart ? "" : "\nCS2 正在运行，退出后可更新和保存设置。");
                notes.Text = latest.Notes;
                update.Text = available ? "更新 v" + latest.Version : "已更新";
                update.Enabled = available && canStart;
                restore.Enabled = current != null && canStart;
                settings.Enabled = canStart;
                launch.Enabled = canStart;
                if (available && announced != latest.Version)
                {
                    announced = latest.Version;
                    System.Media.SystemSounds.Asterisk.Play();
                }
            }
            catch (Exception ex) { status.Text = ex.Message; notes.Text = ""; }
        }

        private void Change(bool rollback)
        {
            busy = true;
            try
            {
                var installer = InstallerForGame();
                if (rollback) installer.Restore(); else installer.Install();
                MessageBox.Show(this, rollback ? "已恢复原版组件。" : "更新完成。");
            }
            catch (Exception ex) { MessageBox.Show(this, ex.Message, "操作未完成"); }
            finally { busy = false; RefreshStatus(); }
        }

        private void Launch()
        {
            try
            {
                if (Running()) return;
                var current = InstallerForGame().Installed();
                if (current == null || new Version(current.Version) < new Version(2, 0))
                    throw new InvalidOperationException("请先安装 Studio 2.0。");
                var value = StudioSettings.Load(Path.Combine(game, StudioSettings.PathInGame));
                ProfilesWindow.WriteBind(game, value);
                string config = Path.Combine(game, "backup", "WithBots", "gameinfo.gi");
                if (!File.Exists(config)) throw new IOException("原版机器人模式文件缺失。请先完成原版安装。");
                File.Copy(config, Path.Combine(game, "gameinfo.gi"), true);
                string steam = (string)Registry.GetValue(@"HKEY_LOCAL_MACHINE\SOFTWARE\WOW6432Node\Valve\Steam", "InstallPath", "");
                string exe = Path.Combine(steam ?? "", "steam.exe");
                if (!File.Exists(exe)) throw new IOException("未找到 Steam.exe。");
                Process.Start(new ProcessStartInfo(exe, "-applaunch 730 -insecure +exec botstudio.cfg") { UseShellExecute = true });
            }
            catch (Exception ex) { MessageBox.Show(this, ex.Message, "启动失败"); }
        }
    }
}
