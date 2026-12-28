using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows.Forms;
using Microsoft.Win32;
using BotStudio;
using Timer = System.Windows.Forms.Timer;

[assembly: System.Reflection.AssemblyTitle("CS2 Bot Studio 2.0")]
[assembly: System.Reflection.AssemblyProduct("CS2 Bot Studio")]
[assembly: System.Reflection.AssemblyCompany("Lks-deep")]
[assembly: System.Reflection.AssemblyVersion("2.14.0.0")]
[assembly: System.Reflection.AssemblyFileVersion("2.14.0.0")]

namespace BotUpdater
{
    internal sealed class StudioWindow : Form
    {
        private const string Home = "对局控制";
        private const int UseImmersiveDarkMode = 20;
        private readonly string root = AppDomain.CurrentDomain.BaseDirectory;
        private readonly Panel pages = new Panel { Dock = DockStyle.Fill };
        private readonly Panel dashboard = new Panel { Dock = DockStyle.Fill, AutoScroll = true };
        private readonly Dictionary<string, TuningView> tuning = new Dictionary<string, TuningView>();
        private readonly Dictionary<string, Button> nav = new Dictionary<string, Button>();
        private readonly Dictionary<string, Label> overview = new Dictionary<string, Label>();
        private readonly Label title = StudioTheme.Label(Home, 23, true);
        private readonly Label subtitle = StudioTheme.Label("", 10);
        private readonly Label installed = StudioTheme.Label("原版", 34, true);
        private readonly Label available = StudioTheme.Label("", 11, true);
        private readonly Label status = StudioTheme.Label("", 10);
        private readonly Label notes = StudioTheme.Label("", 10);
        private readonly Label location = StudioTheme.Label("", 9);
        private readonly Button update = StudioTheme.Button("检查版本");
        private readonly Button launch = StudioTheme.Button("启动机器人模式", true);
        private readonly Button restore = StudioTheme.Button("恢复原版");
        private readonly Timer timer = new Timer { Interval = 2000 };
        private string game, announced;
        private bool busy;

        [STAThread]
        private static void Main()
        {
            bool first;
            using (var mutex = new Mutex(true, "LksDeepCS2BotStudio", out first))
            {
                if (!first)
                {
                    MessageBox.Show("请先关闭已打开的 Studio 窗口，再打开此版本。", "CS2 Bot Studio");
                    return;
                }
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

        private static string SteamRoot()
        {
            return (string)Registry.GetValue(@"HKEY_LOCAL_MACHINE\SOFTWARE\WOW6432Node\Valve\Steam", "InstallPath", "");
        }

        private StudioWindow()
        {
            Text = "CS2 Bot Studio 2.0";
            Icon = Icon.ExtractAssociatedIcon(typeof(StudioWindow).Assembly.Location);
            StartPosition = FormStartPosition.CenterScreen;
            ClientSize = new Size(1150, 724);
            MinimumSize = new Size(960, 620);
            AutoScaleMode = AutoScaleMode.Dpi;
            Font = StudioTheme.Type(10);
            BackColor = StudioTheme.Canvas;
            ForeColor = StudioTheme.Text;
            string saved = Path.Combine(root, "game-path.txt");
            game = File.Exists(saved) ? File.ReadAllText(saved).Trim() :
                Path.Combine(SteamRoot() ?? "", @"steamapps\common\Counter-Strike Global Offensive\game\csgo");

            var rail = new Panel { Dock = DockStyle.Left, Width = 210, BackColor = StudioTheme.Sidebar };
            var content = new Panel { Dock = DockStyle.Fill, Padding = new Padding(26, 18, 26, 22) };
            var header = new Panel { Dock = DockStyle.Top, Height = 88 };
            StudioTheme.Put(header, title, 0, 0, 500, 49);
            subtitle.ForeColor = StudioTheme.Muted;
            StudioTheme.Put(header, subtitle, 1, 49, 660, 28);
            content.Controls.Add(pages);
            content.Controls.Add(header);
            Controls.Add(content);
            Controls.Add(rail);
            BuildRail(rail);
            BuildDashboard();
            foreach (var group in new[] { TuningCatalog.Combat, TuningCatalog.Tactics, TuningCatalog.Native })
            {
                var view = new TuningView(group) { Visible = false };
                view.SaveRequested += delegate { SaveTuning(); };
                tuning.Add(group, view);
                pages.Controls.Add(view);
            }
            SelectPage(Home);
            LoadTuning();
            timer.Tick += delegate { RefreshStatus(); };
            Shown += delegate { RefreshStatus(); timer.Start(); };
            FormClosed += delegate { timer.Dispose(); };
        }

        [DllImport("dwmapi.dll")]
        private static extern int DwmSetWindowAttribute(IntPtr window, int attribute, ref int value, int size);

        protected override void OnHandleCreated(EventArgs e)
        {
            base.OnHandleCreated(e);
            if (SystemInformation.HighContrast) return;
            int enabled = 1;
            try { DwmSetWindowAttribute(Handle, UseImmersiveDarkMode, ref enabled, sizeof(int)); }
            catch (DllNotFoundException) { }
            catch (EntryPointNotFoundException) { }
        }

        private void BuildRail(Panel rail)
        {
            var logo = new PictureBox { Image = Icon.ToBitmap(), SizeMode = PictureBoxSizeMode.Zoom };
            StudioTheme.Put(rail, logo, 18, 23, 41, 41);
            StudioTheme.Put(rail, StudioTheme.Label("CS2 Bot Studio", 13, true), 65, 24, 142, 38);
            StudioTheme.Put(rail, new Panel { BackColor = StudioTheme.Border }, 18, 83, 173, 1);
            var groups = new[] { Home, TuningCatalog.Combat, TuningCatalog.Tactics, TuningCatalog.Native };
            for (int i = 0; i < groups.Length; i++)
            {
                string group = groups[i];
                var choice = RailButton(group);
                choice.Click += delegate { SelectPage(group); };
                nav.Add(group, choice);
                StudioTheme.Put(rail, choice, 14, 109 + i * 52, 182, 43);
            }
            var profiles = RailButton("外观与职业档案");
            profiles.Click += delegate { OpenProfiles(false); };
            StudioTheme.Put(rail, profiles, 14, 317, 182, 43);
            var player = RailButton("玩家饰品");
            player.Click += delegate { OpenProfiles(true); };
            StudioTheme.Put(rail, player, 14, 369, 182, 43);
            var habits = RailButton("操作学习与键位回放");
            habits.Click += delegate { try { using (var window = new HabitWindow(game)) window.ShowDialog(this); }
                catch (Exception ex) { MessageBox.Show(this, ex.Message, "操作学习"); } };
            StudioTheme.Put(rail, habits, 14, 421, 182, 43);
            var rules = RailButton("人机行为规则");
            rules.Click += delegate {
                try {
                    InstallerForGame().Installed();
                    using (var window = new RulesWindow(game)) window.ShowDialog(this);
                } catch (Exception ex) { MessageBox.Show(this, ex.Message, "人机行为规则"); }
            };
            StudioTheme.Put(rail, rules, 14, 473, 182, 43);
            var credits = new LinkLabel { Text = "上游项目  /  ed0ard", LinkColor = StudioTheme.Muted,
                VisitedLinkColor = StudioTheme.Muted, ActiveLinkColor = StudioTheme.Accent };
            credits.LinkClicked += delegate { Process.Start("https://github.com/ed0ard/CS2-Bot-Improver"); };
            StudioTheme.Put(rail, credits, 23, 0, 170, 29);
            rail.Resize += delegate { credits.Top = rail.Height - 47; };
            credits.Top = rail.Height - 47;
        }

        private static Button RailButton(string text)
        {
            var button = StudioTheme.Button(text);
            button.TextAlign = ContentAlignment.MiddleLeft;
            button.Padding = new Padding(14, 0, 0, 0);
            button.FlatAppearance.BorderSize = 0;
            button.BackColor = StudioTheme.Sidebar;
            button.ForeColor = StudioTheme.Muted;
            return button;
        }

        private void BuildDashboard()
        {
            pages.Controls.Add(dashboard);
            var match = new StudioCard();
            var details = new StudioCard();
            var summary = new StudioCard();
            StudioTheme.Put(dashboard, match, 0, 0, 506, 253);
            StudioTheme.Put(dashboard, details, 0, 270, 506, 212);
            StudioTheme.Put(dashboard, summary, 524, 0, 324, 482);
            StudioTheme.Put(match, StudioTheme.Label("已安装版本", 10), 21, 18, 160, 27);
            StudioTheme.Put(match, installed, 18, 45, 300, 65);
            available.ForeColor = StudioTheme.Accent;
            StudioTheme.Put(match, available, 21, 115, 433, 26);
            status.ForeColor = StudioTheme.Muted;
            StudioTheme.Put(match, status, 21, 145, 455, 35);
            StudioTheme.Put(match, launch, 21, 195, 170, 40);
            StudioTheme.Put(match, update, 201, 195, 132, 40);
            launch.Click += delegate { Launch(); };
            update.Click += delegate { Change(false); };

            StudioTheme.Put(details, StudioTheme.Label("更新与游戏位置", 13, true), 20, 14, 250, 30);
            notes.ForeColor = location.ForeColor = StudioTheme.Muted;
            notes.TextAlign = ContentAlignment.TopLeft;
            StudioTheme.Put(details, notes, 21, 54, 466, 56);
            StudioTheme.Put(details, location, 21, 109, 466, 33);
            var browse = StudioTheme.Button("更改游戏目录");
            StudioTheme.Put(details, browse, 21, 154, 136, 38);
            StudioTheme.Put(details, restore, 166, 154, 115, 38);
            browse.Click += delegate { Browse(); };
            restore.Click += delegate { Change(true); };

            StudioTheme.Put(summary, StudioTheme.Label("当前设置", 13, true), 21, 16, 245, 36);
            var entries = new[] { "ReactionTime", "SprayChance", "Aggression", "ShoulderChance" };
            for (int i = 0; i < entries.Length; i++)
            {
                var entry = Parameter(entries[i]);
                var row = StudioTheme.Label(entry.Label, 10);
                row.ForeColor = StudioTheme.Muted;
                StudioTheme.Put(summary, row, 21, 69 + i * 65, 154, 26);
                var number = StudioTheme.Label("", 12, true);
                number.ForeColor = StudioTheme.Accent;
                number.TextAlign = ContentAlignment.MiddleRight;
                StudioTheme.Put(summary, number, 145, 66 + i * 65, 126, 30);
                overview.Add(entry.Key, number);
                StudioTheme.Put(summary, new Panel { BackColor = StudioTheme.Border }, 21, 112 + i * 65, 250, 1);
            }
            var tune = StudioTheme.Button("调节火力与瞄准");
            var style = StudioTheme.Button("调节战术与身法");
            StudioTheme.Put(summary, tune, 21, 349, 253, 39);
            StudioTheme.Put(summary, style, 21, 402, 253, 39);
            tune.Click += delegate { SelectPage(TuningCatalog.Combat); };
            style.Click += delegate { SelectPage(TuningCatalog.Tactics); };
            dashboard.Resize += delegate
            {
                int left = Math.Max(356, dashboard.ClientSize.Width - 325);
                match.Width = details.Width = left;
                summary.Left = left + 16;
                summary.Width = Math.Max(286, dashboard.ClientSize.Width - left - 16);
                notes.Width = location.Width = status.Width = available.Width = left - 42;
            };
        }

        private static TuningParameter Parameter(string key)
        {
            return TuningCatalog.Parameters.First(value => value.Key == key);
        }

        private void SelectPage(string page)
        {
            title.Text = page;
            subtitle.Text = page == TuningCatalog.Combat ? "反应、连射节奏与镜头转向" :
                page == TuningCatalog.Tactics ? "开局决策、身法、道具与发刀" :
                page == TuningCatalog.Native ? "人机平时怎么转头、开枪时怎么跟人、说话声音有多高" : "启动、更新与管理离线人机对局";
            dashboard.Visible = page == Home;
            foreach (var group in tuning)
            {
                group.Value.Visible = group.Key == page;
                if (group.Value.Visible) group.Value.BringToFront();
            }
            if (dashboard.Visible) dashboard.BringToFront();
            foreach (var entry in nav)
            {
                bool active = entry.Key == page;
                entry.Value.BackColor = active ? StudioTheme.Control : StudioTheme.Sidebar;
                entry.Value.ForeColor = active ? StudioTheme.Accent : StudioTheme.Muted;
            }
        }

        private Installer InstallerForGame() { return new Installer(root, game, Running); }

        private void Browse()
        {
            using (var dialog = new FolderBrowserDialog { Description = @"选择 CS2 的 game\csgo 目录" })
            {
                if (dialog.ShowDialog(this) != DialogResult.OK) return;
                game = dialog.SelectedPath;
                File.WriteAllText(Path.Combine(root, "game-path.txt"), game);
                LoadTuning();
                RefreshStatus();
            }
        }

        private void OpenProfiles(bool player)
        {
            try
            {
                InstallerForGame().Installed();
                using (var dialog = new ProfilesWindow(game, Running, player)) dialog.ShowDialog(this);
            }
            catch (Exception ex) { MessageBox.Show(this, ex.Message, "外观档案"); }
        }

        private void LoadTuning()
        {
            StudioSettings value;
            try { value = StudioSettings.Load(Path.Combine(game, StudioSettings.PathInGame)); }
            catch (Exception ex) { status.Text = ex.Message; value = new StudioSettings(); }
            foreach (var view in tuning.Values) view.Load(value);
            SetOverview(value);
        }

        private void SetOverview(StudioSettings value)
        {
            foreach (var metric in overview)
                metric.Value.Text = TuningCatalog.Display(Parameter(metric.Key), value.Value(metric.Key));
        }

        private void SaveTuning()
        {
            try
            {
                if (Running()) throw new IOException("请先退出 CS2。");
                InstallerForGame().Installed();
                string path = Path.Combine(game, StudioSettings.PathInGame);
                var value = StudioSettings.Load(path);
                foreach (var view in tuning.Values) view.ReadInto(value);
                StudioSettings.SaveFile(path, StudioSettings.Serialize(value));
                SetOverview(value);
                foreach (var view in tuning.Values) view.Saved();
            }
            catch (Exception ex) { MessageBox.Show(this, ex.Message, "参数保存失败"); }
        }

        private void RefreshStatus()
        {
            if (busy) return;
            location.Text = game;
            update.Enabled = restore.Enabled = launch.Enabled = false;
            try
            {
                var installer = InstallerForGame();
                var latest = installer.Latest();
                var current = installer.Installed();
                bool hasUpdate = current == null || new Version(current.Version) < new Version(latest.Version);
                bool canStart = !Running();
                installed.Text = current == null ? "原版" : "v" + current.Version;
                available.Text = hasUpdate ? "可更新至 v" + latest.Version : "已是最新版本";
                status.Text = canStart ? "离线人机模式" : "CS2 正在运行，退出后可更新和保存设置。";
                notes.Text = latest.Notes;
                update.Text = hasUpdate ? "更新 v" + latest.Version : "已更新";
                update.Enabled = hasUpdate && canStart;
                restore.Enabled = current != null && canStart;
                launch.Enabled = current != null && canStart;
                foreach (var view in tuning.Values) view.SetAvailability(canStart);
                if (hasUpdate && announced != latest.Version)
                {
                    announced = latest.Version;
                    System.Media.SystemSounds.Asterisk.Play();
                }
            }
            catch (Exception ex)
            {
                status.Text = ex.Message;
                notes.Text = "";
                available.Text = "请检查游戏目录";
                foreach (var view in tuning.Values) view.SetAvailability(false);
            }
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
                string exe = Path.Combine(SteamRoot() ?? "", "steam.exe");
                if (!File.Exists(exe)) throw new IOException("未找到 Steam.exe。");
                Process.Start(new ProcessStartInfo(exe, "-applaunch 730 -insecure +exec botstudio.cfg") { UseShellExecute = true });
            }
            catch (Exception ex) { MessageBox.Show(this, ex.Message, "启动失败"); }
        }
    }
}
