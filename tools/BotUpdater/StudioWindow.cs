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
[assembly: System.Reflection.AssemblyVersion("2.30.0.0")]
[assembly: System.Reflection.AssemblyFileVersion("2.30.0.0")]

namespace BotUpdater
{
    internal sealed class StudioWindow : Form
    {
        private const string Home = "对局控制";
        private const string Appearances = "外观与职业档案";
        private const string Player = "玩家饰品";
        private const string Habits = "操作学习与键位回放";
        private const string Rules = "人机行为规则";
        private const string Commands = "指令";
        private const string Presets = "预设";
        private const string Settings = "设置";
        private const string MatchRules = "对局规则";
        private const string Setup = "安装与教程";
        private const int UseImmersiveDarkMode = 20;
        private static readonly string[] Difficulties = { "", "Low", "Medium", "High" };
        private readonly string root = AppDomain.CurrentDomain.BaseDirectory;
        private readonly Panel pages = new Panel { Dock = DockStyle.Fill, BackColor = StudioTheme.Canvas };
        private readonly Panel dashboard = new Panel { Dock = DockStyle.Fill, AutoScroll = true, BackColor = StudioTheme.Canvas };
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
        private readonly ComboBox difficulty = new StudioComboBox { DropDownStyle = ComboBoxStyle.DropDownList };
        private readonly Button update = StudioTheme.Button("检查版本");
        private readonly Button launch = StudioTheme.Button("启动机器人模式", true);
        private readonly Button restore = StudioTheme.Button("还原独立副本");
        private readonly Timer timer = new Timer { Interval = 2000 };
        private readonly string game;
        private readonly string language = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "studio-language.json");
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
                try
                {
                    StudioLocale.Configure(StudioLanguage.Load(Path.Combine(AppDomain.CurrentDomain.BaseDirectory,
                        "studio-language.json")).Interface);
                }
                catch (Exception ex) { StudioLocale.Message(ex.Message, "读取语言设置失败"); }
                StudioTheme.InstallWheelGuard();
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

            var rail = new Panel { Dock = DockStyle.Left, Width = 216, BackColor = StudioTheme.Sidebar, AutoScroll = true };
            rail.Paint += delegate(object sender, PaintEventArgs e)
            {
                using (var edge = new Pen(StudioTheme.BorderSoft)) e.Graphics.DrawLine(edge, rail.Width - 1, 0, rail.Width - 1, rail.Height);
            };
            var content = new Panel { Dock = DockStyle.Fill, Padding = new Padding(30, 20, 30, 22), BackColor = StudioTheme.Canvas };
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
            var logo = new PictureBox { Image = Icon.ToBitmap(), SizeMode = PictureBoxSizeMode.Zoom, BackColor = StudioTheme.Control };
            StudioTheme.RoundControl(logo, 11);
            StudioTheme.Put(rail, logo, 20, 22, 42, 42);
            StudioTheme.Put(rail, StudioTheme.Label("CS2 Bot Studio", 12, true), 70, 20, 140, 29);
            StudioTheme.Put(rail, StudioTheme.Help("v" + typeof(StudioWindow).Assembly.GetName().Version.ToString(3), 9), 71, 48, 116, 20);
            StudioTheme.Put(rail, new Panel { BackColor = StudioTheme.BorderSoft }, 20, 78, 176, 1);
            int row = 86;
            AddRail(rail, "对局", ref row, new[] { Home, Presets, Commands }, new[] { "\uE7FC", "\uE9D5", "\uE756" });
            AddRail(rail, "人机参数", ref row, new[] { TuningCatalog.Combat, TuningCatalog.Tactics, TuningCatalog.Native },
                new[] { "\uE7C1", "\uE9D9", "\uE713" });
            AddRail(rail, "外观与学习", ref row, new[] { Appearances, Player, Habits }, new[] { "\uE790", "\uE77B", "\uE7C8" });
            AddRail(rail, "软件", ref row, new[] { Settings, Setup }, new[] { "\uE713", "\uE897" });
            var credits = new LinkLabel { Text = "上游项目  /  ed0ard", LinkColor = StudioTheme.Muted,
                VisitedLinkColor = StudioTheme.Muted, ActiveLinkColor = StudioTheme.Text, BackColor = Color.Transparent };
            credits.LinkClicked += delegate { Process.Start(new ProcessStartInfo("https://github.com/ed0ard/CS2-Bot-Improver") { UseShellExecute = true }); };
            StudioTheme.Put(rail, credits, 24, row + 6, 170, 24);
            StudioTheme.Put(rail, StudioTheme.Help(StudioLocale.Display("视觉") + "  /  Solid Glass · DeepLethe", 9), 24, row + 30, 176, 42);
        }

        private void AddRail(Panel rail, string heading, ref int row, string[] groups, string[] icons)
        {
            StudioTheme.Put(rail, StudioTheme.Help(heading, 9), 24, row, 170, 20);
            row += 20;
            for (int i = 0; i < groups.Length; i++)
            {
                string group = groups[i];
                var choice = RailButton(group, icons[i]);
                choice.Click += delegate { SelectPage(group); };
                nav.Add(group, choice);
                StudioTheme.Put(rail, choice, 10, row, 180, 30);
                row += 32;
            }
            row += 6;
        }

        private static Button RailButton(string text, string icon)
        {
            var button = new StudioNavButton(icon) { Text = text, AccessibleName = text, Font = StudioTheme.Type(text.Length > 8 ? 9 : 10),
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
            StudioTheme.Put(dashboard, match, 0, 0, 506, 306);
            StudioTheme.Put(dashboard, details, 0, 322, 506, 212);
            StudioTheme.Put(dashboard, summary, 524, 0, 324, 482);
            StudioTheme.Put(match, StudioTheme.Label("已安装版本", 10), 21, 18, 160, 27);
            StudioTheme.Put(match, installed, 18, 45, 300, 65);
            available.ForeColor = StudioTheme.Info;
            StudioTheme.Put(match, available, 21, 115, 433, 26);
            status.ForeColor = StudioTheme.Muted;
            StudioTheme.Put(match, status, 21, 145, 455, 35);
            difficulty.Items.AddRange(new object[] { "沿用当前", "低级", "中级", "高级" });
            difficulty.SelectedIndex = 0;
            StudioTheme.Put(match, StudioTheme.Label("原版人机难度", 10, true), 21, 187, 130, 26);
            StudioTheme.Put(match, difficulty, 150, 187, 157, 28);
            var difficultyHelp = StudioTheme.Help("低级更容易应付，高级反应更快、打得更准。从 Studio 启动时应用。");
            StudioTheme.Put(match, difficultyHelp, 21, 219, 400, 31);
            StudioTheme.Put(match, launch, 21, 253, 170, 40);
            StudioTheme.Put(match, update, 201, 253, 132, 40);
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
            var setup = StudioTheme.Button("安装与教程");
            StudioTheme.Put(details, setup, 291, 154, 115, 38);
            setup.Click += delegate { SelectPage(Setup); };
            difficulty.AccessibleDescription = StudioLocale.Display(difficultyHelp.Text);
            try
            {
                string saved = Path.Combine(game, "addons/counterstrikesharp/data/BotCrosshair/studio-difficulty.txt");
                if (File.Exists(saved)) difficulty.SelectedIndex = Math.Max(0, Array.IndexOf(Difficulties, File.ReadAllText(saved).Trim()));
            }
            catch (IOException) { }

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
            bool layingOut = false;
            dashboard.Resize += delegate
            {
                if (layingOut) return;
                layingOut = true;
                try
                {
                int clientWidth = dashboard.ClientSize.Width;
                bool narrow = clientWidth < 760;
                int cardWidth = Math.Max(400, clientWidth - SystemInformation.VerticalScrollBarWidth - 8);
                if (narrow)
                {
                    match.SetBounds(1, 1, cardWidth, 306);
                    details.SetBounds(1, 323, cardWidth, 212);
                    summary.SetBounds(1, 551, cardWidth, 482);
                    notes.Width = location.Width = status.Width = available.Width = Math.Max(240, cardWidth - 42);
                    difficultyHelp.Width = Math.Max(240, cardWidth - 42);
                    tune.Width = style.Width = Math.Max(253, cardWidth - 42);
                    foreach (var metric in overview.Values)
                        metric.Width = Math.Max(72, cardWidth - 136);
                }
                else
                {
                    int left = Math.Max(407, clientWidth - 325);
                    match.Width = details.Width = left;
                    summary.Left = left + 16;
                    summary.Width = Math.Max(277, clientWidth - left - 16);
                    notes.Width = location.Width = status.Width = available.Width = Math.Max(240, left - 42);
                    difficultyHelp.Width = Math.Max(240, left - 42);
                    tune.Width = style.Width = Math.Max(120, summary.Width - 42);
                    foreach (var metric in overview.Values)
                        metric.Width = Math.Max(72, summary.Width - 136);
                }
                dashboard.AutoScrollMinSize = Size.Empty;
                dashboard.PerformLayout();
                }
                finally { layingOut = false; }
            };
        }

        private static TuningParameter Parameter(string key)
        {
            return TuningCatalog.Parameters.First(value => value.Key == key);
        }

        private void SelectPage(string page)
        {
            if (selectedPage == Habits && page != Habits && editors.ContainsKey(Habits))
                ((HabitWindow)editors[Habits]).Pause();
            if (page != Home && !tuning.ContainsKey(page))
            {
                if (!editors.ContainsKey(page))
                {
                    try
                    {
                        Control editor = CreatePage(page);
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
                    var preset = editors[page] as StudioPresetsView;
                    if (preset != null) preset.RefreshFromDisk();
                }
                catch (Exception ex) { StudioLocale.Message(this, ex.Message, "读取设置"); }
            }
            selectedPage = page;
            title.Text = page;
            subtitle.Text = page == TuningCatalog.Combat ? "调节人机见人后的反应、射击节奏和准心速度。" :
                page == TuningCatalog.Tactics ? "决定人机怎么进攻、守点、配合与跑动。" :
                page == TuningCatalog.Native ? "细调原版人机的镜头、跟枪与无线电声音。" :
                page == Appearances ? "给所有人机或指定职业档案设置饰品、准星和动作习惯。" :
                page == Player ? "设置自己在本机人机房使用的刀、枪、手套和探员。" :
                page == Habits ? "管理自己的录制，查看按键、走位和准心轨迹。" :
                page == Rules ? "查看每条行为的触发条件，按需删除或恢复。" :
                page == MatchRules ? "设置这间房的回合、经济和伤害。没有修改的项目沿用游戏模式。" :
                page == Commands ? "找到需要的指令，复制后粘贴到游戏控制台。" :
                page == Presets ? "调整人机瞄准和投掷物，设置发刀按键，或复制职业队伍。" :
                page == Settings ? "选择软件和游戏的语言，管理对局规则与人机行为。" :
                page == Setup ? "安装独立游戏副本，打开给朋友的下载和使用说明。" : "启动、更新与管理离线人机对局。";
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

        private Control CreatePage(string page)
        {
            if (page == Commands) return new StudioCommandsView();
            if (page == Settings) return new StudioLanguagePage(language, () => SelectPage(MatchRules), () => SelectPage(Rules));
            if (page == Setup)
            {
                var setup = new StudioSetupPage(root, Running);
                setup.SetupCompleted += delegate { LoadTuning(); SelectPage(Home); };
                return setup;
            }
            InstallerForGame().Installed();
            if (page == Appearances || page == Player) return new ProfilesWindow(game, Running, page == Player);
            if (page == Habits) return new HabitWindow(game);
            if (page == MatchRules) return new StudioMatchRules(game, Running);
            if (page == Presets) return new StudioPresetsView(game, Running);
            return new RulesWindow(game);
        }

        private void SelectRail(string page)
        {
            foreach (var entry in nav)
            {
                bool active = entry.Key == page || entry.Key == Settings && (page == Rules || page == MatchRules);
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
            bool migratedLearning = value.MigrateLearningRoutes();
            foreach (var view in tuning.Values) view.Load(value);
            SetOverview(value);
            if (migratedLearning && !Running())
            {
                try { StudioSettings.SaveFile(Path.Combine(game, StudioSettings.PathInGame), StudioSettings.Serialize(value)); }
                catch (Exception ex) { status.Text = "学习路线将在启动独立副本时保存：" + ex.Message; }
            }
        }

        private void SetOverview(StudioSettings value)
        {
            foreach (var metric in overview)
                metric.Value.Text = metric.Key == "SprayChance" ? value.Value(metric.Key) + "%" :
                    StudioLocale.Display(TuningCatalog.Display(Parameter(metric.Key), value.Value(metric.Key)));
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
            catch (Exception ex) { StudioLocale.Message(this, ex.Message, "参数保存失败"); }
        }

        private void RefreshStatus()
        {
            if (busy) return;
            location.Text = game;
            update.Enabled = restore.Enabled = launch.Enabled = difficulty.Enabled = false;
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
                difficulty.Enabled = launch.Enabled;
                foreach (var view in tuning.Values) view.SetAvailability(canStart);
                foreach (var view in editors.Values.OfType<ProfilesWindow>()) view.SetAvailability(canStart);
                foreach (var view in editors.Values.OfType<StudioPresetsView>()) view.SetAvailability(canStart);
                foreach (var view in editors.Values.OfType<StudioMatchRules>()) view.SetAvailability(canStart);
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
                foreach (var view in editors.Values.OfType<StudioPresetsView>()) view.SetAvailability(false);
                foreach (var view in editors.Values.OfType<StudioMatchRules>()) view.SetAvailability(false);
            }
        }

        private void ApplyDifficulty()
        {
            string level = Difficulties[difficulty.SelectedIndex];
            if (level.Length != 0)
            {
                string source = Path.Combine(game, "overrides", level, "botprofile.vpk");
                string destination = Path.Combine(game, "overrides", "botprofile.vpk");
                if (!File.Exists(source)) throw new IOException("独立副本缺少原版难度文件，请检查基础包。");
                string stage = destination + "." + Guid.NewGuid().ToString("N");
                File.Copy(source, stage);
                try
                {
                    if (File.Exists(destination)) File.Replace(stage, destination, null);
                    else File.Move(stage, destination);
                }
                finally { if (File.Exists(stage)) File.Delete(stage); }
            }
            StudioSettings.SaveFile(Path.Combine(game, "addons/counterstrikesharp/data/BotCrosshair/studio-difficulty.txt"), level);
        }

        private void Change(bool rollback)
        {
            busy = true;
            try
            {
                var installer = InstallerForGame();
                if (rollback) installer.Restore(); else installer.Install();
                StudioLocale.Message(this, rollback ? "已还原独立副本的基础插件。" : "独立副本更新完成。");
            }
            catch (Exception ex) { StudioLocale.Message(this, ex.Message, "操作未完成"); }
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
                ApplyDifficulty();
                StudioSettings.SaveFile(Path.Combine(game, "gameinfo.gi"), Regex.Replace(template, prefix, "${1}cs2_studio_${2}"));
                StudioMatchRules.WriteConfig(game);
                var start = new ProcessStartInfo(exe, "-insecure -console" + StudioLanguage.LaunchOption(language) + " +sv_lan 1 +exec botstudio.cfg")
                {
                    UseShellExecute = false,
                    WorkingDirectory = Path.GetDirectoryName(exe)
                };
                start.EnvironmentVariables["SteamAppId"] = "730";
                start.EnvironmentVariables["SteamGameId"] = "730";
                Process.Start(start);
            }
            catch (Exception ex) { StudioLocale.Message(this, ex.Message, "启动失败"); }
        }
    }
}
