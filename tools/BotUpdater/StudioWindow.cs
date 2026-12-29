using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;
using System.Threading;
using System.Windows.Forms;
using BotStudio;
using Timer = System.Windows.Forms.Timer;

[assembly: System.Reflection.AssemblyTitle("CS2 Bot Studio 2.0")]
[assembly: System.Reflection.AssemblyProduct("CS2 Bot Studio")]
[assembly: System.Reflection.AssemblyCompany("Lks-deep")]
[assembly: System.Reflection.AssemblyVersion("2.22.0.0")]
[assembly: System.Reflection.AssemblyFileVersion("2.22.0.0")]

namespace BotUpdater
{
    internal sealed class StudioWindow : Form
    {
        private const string Home = "对局控制";
        private const string Appearances = "外观与职业档案";
        private const string Player = "玩家饰品";
        private const string Habits = "操作学习与键位回放";
        private const string Rules = "人机行为规则";
        private const int UseImmersiveDarkMode = 20;
        private readonly string root = AppDomain.CurrentDomain.BaseDirectory;
        private readonly Panel pages = new Panel { Dock = DockStyle.Fill };
        private readonly Panel dashboard = new Panel { Dock = DockStyle.Fill, AutoScroll = true };
        private readonly Dictionary<string, TuningView> tuning = new Dictionary<string, TuningView>();
        private readonly Dictionary<string, Control> editors = new Dictionary<string, Control>();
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
        private readonly Button restore = StudioTheme.Button("还原独立副本");
        private readonly Timer timer = new Timer { Interval = 2000 };
        private readonly string game;
        private string announced, selectedPage;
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

        private StudioWindow()
        {
            Text = "CS2 Bot Studio 2.0";
            Icon = Icon.ExtractAssociatedIcon(typeof(StudioWindow).Assembly.Location);
            StartPosition = FormStartPosition.CenterScreen;
            ClientSize = new Size(1200, 780);
            MinimumSize = new Size(980, 620);
            AutoScaleMode = AutoScaleMode.Dpi;
            Font = StudioTheme.Type(10);
            BackColor = StudioTheme.Canvas;
            ForeColor = StudioTheme.Text;
            game = Path.Combine(root, "StudioGame", "game", "csgo");

            var rail = new Panel { Dock = DockStyle.Left, Width = 224, BackColor = StudioTheme.Sidebar };
            var content = new Panel { Dock = DockStyle.Fill, Padding = new Padding(28, 20, 28, 22) };
            var header = new Panel { Dock = DockStyle.Top, Height = 88 };
            StudioTheme.Put(header, title, 0, 0, 500, 45);
            subtitle.ForeColor = StudioTheme.Muted;
            StudioTheme.Put(header, subtitle, 1, 47, 660, 27);
            StudioTheme.Stretch(header, w => { title.Width = subtitle.Width = w; });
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
            StudioTheme.Put(rail, StudioTheme.Label("CS2 Bot Studio", 13, true), 65, 21, 155, 29);
            StudioTheme.Put(rail, StudioTheme.Help("v" + typeof(StudioWindow).Assembly.GetName().Version.ToString(3), 9), 66, 51, 142, 20);
            StudioTheme.Put(rail, new Panel { BackColor = StudioTheme.Border }, 18, 86, 188, 1);
            StudioTheme.Put(rail, StudioTheme.Help("对局与参数", 9), 24, 103, 180, 22);
            var groups = new[] { Home, TuningCatalog.Combat, TuningCatalog.Tactics, TuningCatalog.Native,
                Appearances, Player, Habits, Rules };
            string[] icons = { "\uE7FC", "\uE7C1", "\uE9D9", "\uE713", "\uE790", "\uE77B", "\uE7C8", "\uE9D5" };
            for (int i = 0; i < groups.Length; i++)
            {
                string group = groups[i];
                var choice = RailButton(group, icons[i]);
                choice.Click += delegate { SelectPage(group); };
                nav.Add(group, choice);
                StudioTheme.Put(rail, choice, 12, 126 + i * 43 + (i >= 4 ? 30 : 0), 200, 40);
            }
            StudioTheme.Put(rail, StudioTheme.Help("个性化与学习", 9), 24, 303, 180, 22);
            var credits = new LinkLabel { Text = "上游项目  /  ed0ard", LinkColor = StudioTheme.Muted,
                VisitedLinkColor = StudioTheme.Muted, ActiveLinkColor = StudioTheme.Accent };
            credits.LinkClicked += delegate { Process.Start("https://github.com/ed0ard/CS2-Bot-Improver"); };
            StudioTheme.Put(rail, credits, 23, 0, 170, 29);
            rail.Resize += delegate { credits.Top = rail.Height - 47; };
            credits.Top = rail.Height - 47;
        }

        private static Button RailButton(string text, string icon)
        {
            var button = new StudioNavButton(icon) { Text = text, AccessibleName = text, Font = StudioTheme.Type(10),
                FlatStyle = FlatStyle.Flat, Cursor = Cursors.Hand, UseVisualStyleBackColor = false };
            button.TextAlign = ContentAlignment.MiddleLeft;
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
            var browse = StudioTheme.Button("打开独立目录");
            StudioTheme.Put(details, browse, 21, 154, 136, 38);
            StudioTheme.Put(details, restore, 166, 154, 115, 38);
            browse.Click += delegate
            {
                if (Directory.Exists(game)) Process.Start("explorer.exe", "\"" + game + "\"");
            };
            restore.Click += delegate { Change(true); };

            StudioTheme.Put(summary, StudioTheme.Label("当前设置", 13, true), 21, 16, 245, 36);
            var entries = new[] { "ReactionTime", "SprayChance", "Aggression", "ShoulderChance" };
            var names = new[] { "反应时间", "扫射概率", "进攻倾向", "左右晃动" };
            for (int i = 0; i < entries.Length; i++)
            {
                var entry = Parameter(entries[i]);
                var row = StudioTheme.Label(names[i], 10);
                row.ForeColor = StudioTheme.Muted;
                StudioTheme.Put(summary, row, 21, 69 + i * 65, 154, 26);
                var number = StudioTheme.Label("", 12, true);
                number.ForeColor = StudioTheme.Accent;
                number.TextAlign = ContentAlignment.MiddleRight;
                StudioTheme.Put(summary, number, 115, 66 + i * 65, 174, 30);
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
            if (page == Appearances || page == Player || page == Habits || page == Rules)
            {
                if (!editors.ContainsKey(page))
                {
                    try
                    {
                        InstallerForGame().Installed();
                        Control editor;
                        if (page == Appearances || page == Player) editor = new ProfilesWindow(game, Running, page == Player);
                        else if (page == Habits) editor = new HabitWindow(game);
                        else editor = new RulesWindow(game);
                        editor.Dock = DockStyle.Fill;
                        editor.Visible = false;
                        editors.Add(page, editor);
                        pages.Controls.Add(editor);
                    }
                    catch (Exception ex)
                    {
                        title.Text = page;
                        subtitle.Text = ex.Message;
                        dashboard.Visible = false;
                        foreach (var view in tuning.Values) view.Visible = false;
                        foreach (var view in editors.Values) view.Visible = false;
                        SelectRail(page);
                        selectedPage = page;
                        return;
                    }
                }
                try
                {
                    var rules = editors[page] as RulesWindow;
                    if (rules != null) rules.RefreshFromDisk();
                    var profile = editors[page] as ProfilesWindow;
                    if (profile != null) profile.RefreshFromDisk();
                }
                catch (Exception ex) { MessageBox.Show(this, ex.Message, "读取设置"); }
            }
            if (selectedPage == Habits && page != Habits && editors.ContainsKey(Habits))
                ((HabitWindow)editors[Habits]).Pause();
            selectedPage = page;
            title.Text = page;
            subtitle.Text = page == TuningCatalog.Combat ? "调节人机见人后的反应、射击节奏和准心速度。" :
                page == TuningCatalog.Tactics ? "决定人机怎么进攻、守点、配合与跑动。" :
                page == TuningCatalog.Native ? "细调原版人机的镜头、跟枪与无线电声音。" :
                page == Appearances ? "给所有人机或指定职业档案设置饰品、准星和动作习惯。" :
                page == Player ? "设置自己在本机人机房使用的刀、枪、手套和探员。" :
                page == Habits ? "管理自己的录制，查看按键、走位和准心轨迹。" :
                page == Rules ? "查看每条行为的触发条件，按需删除或恢复。" : "启动、更新与管理离线人机对局。";
            dashboard.Visible = page == Home;
            foreach (var group in tuning)
            {
                group.Value.Visible = group.Key == page;
                if (group.Value.Visible) group.Value.BringToFront();
            }
            if (dashboard.Visible) dashboard.BringToFront();
            foreach (var editor in editors)
            {
                editor.Value.Visible = editor.Key == page;
                if (editor.Value.Visible) editor.Value.BringToFront();
            }
            SelectRail(page);
            RefreshStatus();
        }

        private void SelectRail(string page)
        {
            foreach (var entry in nav)
            {
                bool active = entry.Key == page;
                entry.Value.BackColor = active ? StudioTheme.Control : StudioTheme.Sidebar;
                entry.Value.ForeColor = active ? StudioTheme.Accent : StudioTheme.Muted;
                entry.Value.Invalidate();
            }
        }

        private Installer InstallerForGame()
        {
            string copy = Path.Combine(root, "StudioGame");
            if (!File.Exists(Path.Combine(copy, "studio-game.ready")))
                throw new IOException("请先按使用说明创建 Studio 独立游戏副本。");
            for (var folder = new DirectoryInfo(game); folder.Exists; folder = folder.Parent)
            {
                if ((folder.Attributes & FileAttributes.ReparsePoint) != 0)
                    throw new IOException("Studio 游戏目录不能通过链接指向其它安装。");
                if (folder.Parent == null) break;
            }
            return new Installer(root, game, Running, Path.Combine(copy, "installer"));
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
                metric.Value.Text = metric.Key == "SprayChance" ? value.Value(metric.Key) + "%" :
                    TuningCatalog.Display(Parameter(metric.Key), value.Value(metric.Key));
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
                installed.Text = current == null ? "独立副本待安装" : "v" + current.Version;
                available.Text = hasUpdate ? "可更新至 v" + latest.Version : "已是最新版本";
                status.Text = canStart ? "Studio 独立离线人机模式" : "CS2 正在运行，退出后可更新和保存设置。";
                notes.Text = latest.Notes;
                update.Text = hasUpdate ? "更新 v" + latest.Version : "已更新";
                update.Enabled = hasUpdate && canStart;
                restore.Enabled = current != null && canStart;
                launch.Enabled = current != null && canStart;
                foreach (var view in tuning.Values) view.SetAvailability(canStart);
                foreach (var view in editors.Values.OfType<ProfilesWindow>()) view.SetAvailability(canStart);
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
                foreach (var view in editors.Values.OfType<ProfilesWindow>()) view.SetAvailability(false);
            }
        }

        private void Change(bool rollback)
        {
            busy = true;
            try
            {
                var installer = InstallerForGame();
                if (rollback) installer.Restore(); else installer.Install();
                MessageBox.Show(this, rollback ? "已还原独立副本的基础插件。" : "独立副本更新完成。");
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
                string exe = Path.GetFullPath(Path.Combine(game, "..", "bin", "win64", "cs2.exe"));
                if (!File.Exists(exe)) throw new IOException("独立副本缺少 cs2.exe。");
                string template = File.ReadAllText(config);
                const string prefix = "(\\\"UserSettingsFileEx\\\"\\s+\\\")cs2_(\\\")";
                if (!Regex.IsMatch(template, prefix)) throw new IOException("独立副本缺少 CS2 用户设置路径配置。");
                StudioSettings.SaveFile(Path.Combine(game, "gameinfo.gi"), Regex.Replace(template, prefix, "${1}cs2_studio_${2}"));
                var start = new ProcessStartInfo(exe, "-insecure -console +sv_lan 1 +exec botstudio.cfg")
                {
                    UseShellExecute = false,
                    WorkingDirectory = Path.GetDirectoryName(exe)
                };
                start.EnvironmentVariables["SteamAppId"] = "730";
                start.EnvironmentVariables["SteamGameId"] = "730";
                Process.Start(start);
            }
            catch (Exception ex) { MessageBox.Show(this, ex.Message, "启动失败"); }
        }
    }
}
