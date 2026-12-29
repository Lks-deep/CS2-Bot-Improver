using System;
using System.Diagnostics;
using System.IO;
using System.Windows.Forms;

namespace BotUpdater
{
    internal sealed class StudioSetupPage : StudioStack
    {
        private readonly string root;
        private readonly Func<bool> running;
        private readonly Button create = StudioTheme.Button("创建 Studio 独立副本", true);
        private readonly Label status = StudioTheme.Help("");

        internal event EventHandler SetupCompleted;

        internal StudioSetupPage(string appDirectory, Func<bool> isRunning)
        {
            root = appDirectory;
            running = isRunning;
            var install = AddSection("第一次安装", "需要 Windows 版 Steam、已装好的 CS2 和原作者 v1.4.10 基础 ZIP。另备足和 Steam 里的 CS2 相近的可用空间。", 254);
            StudioTheme.Put(install, StudioTheme.Help("1. 在 Steam 里对 CS2 点「管理 → 浏览本地文件」，记住里面的 game 文件夹。"), 18, 85, 525, 28);
            StudioTheme.Put(install, StudioTheme.Help("2. 从原作者的发布页下载 CS2BotImprover.zip。一直保留 ZIP，创建副本时选它。"), 18, 115, 525, 29);
            StudioTheme.Put(install, StudioTheme.Help("3. 点创建并选择 Steam 的 game 文件夹与 ZIP。复制完成后到「对局控制」更新并启动。"), 18, 146, 525, 32);
            var baseline = StudioTheme.Button("下载原版基础包");
            StudioTheme.Put(install, baseline, 18, 193, 148, 37);
            StudioTheme.Put(install, create, 177, 193, 192, 37);
            baseline.Click += delegate { Open("https://github.com/ed0ard/CS2-Bot-Improver/releases/tag/v1.4.10"); };
            create.Click += delegate { CreateCopy(); };

            var share = AddSection("发给朋友或给自己升级", "分享 Windows ZIP 和安装教程。新用户从上面开始，已有 Studio 的人将 ZIP 解压到现有 Studio 目录，再打开新程序。", 177);
            var instructions = StudioTheme.Button("打开完整使用说明");
            var release = StudioTheme.Button("打开 Studio 下载页");
            StudioTheme.Put(share, instructions, 18, 101, 167, 38);
            StudioTheme.Put(share, release, 197, 101, 171, 38);
            instructions.Click += delegate
            {
                string local = Path.Combine(root, "开始使用.md");
                if (File.Exists(local))
                {
                    try { Process.Start("notepad.exe", "\"" + local + "\""); }
                    catch (Exception ex) { StudioLocale.Message(ex.Message, "无法打开教程"); }
                }
                else Open("https://github.com/Lks-deep/CS2-Bot-Improver/blob/main/docs/Studio-Quickstart.zh-CN.md");
            };
            release.Click += delegate { Open("https://github.com/Lks-deep/CS2-Bot-Improver/releases"); };
            var progress = AddSection("副本状态", "", 147);
            StudioTheme.Put(progress, status, 18, 48, 500, 91);
            StudioTheme.Stretch(progress, w => status.Width = Math.Max(1, w - 36));
            ShowState();
        }

        private static void Open(string path)
        {
            try { Process.Start(new ProcessStartInfo(path) { UseShellExecute = true }); }
            catch (Exception ex) { StudioLocale.Message(ex.Message, "无法打开"); }
        }

        private void ShowState()
        {
            bool ready = File.Exists(Path.Combine(root, "StudioGame", "studio-game.ready"));
            create.Enabled = !ready;
            status.Text = ready ? "独立副本已建立。可以到「对局控制」更新或启动。" : "等待创建独立副本。";
        }

        private async void CreateCopy()
        {
            try
            {
                if (running()) throw new IOException("请完全退出 CS2 后再创建副本。");
                string script = Path.Combine(root, "Initialize-StudioGame.ps1");
                if (!File.Exists(script)) throw new FileNotFoundException("请完整解压 Studio 的 Windows ZIP，保留安装脚本。");
                string source;
                using (var pick = new FolderBrowserDialog { Description = "选择 Steam 的 CS2 安装目录里的 game 文件夹", ShowNewFolderButton = false })
                {
                    if (pick.ShowDialog(this) != DialogResult.OK) return;
                    source = pick.SelectedPath;
                }
                string package = "";
                bool prepared = File.Exists(Path.Combine(source, "csgo/backup/WithBots/gameinfo.gi"));
                if (!prepared || StudioLocale.Message(this, "这个 game 文件夹已有原版插件。要改用下载好的官方 ZIP 吗？",
                    "基础包来源", MessageBoxButtons.YesNo, MessageBoxIcon.Question) == DialogResult.Yes)
                {
                    using (var pick = new OpenFileDialog { Title = "选中原作者发布的 CS2BotImprover.zip", Filter = "ZIP|*.zip" })
                    {
                        if (pick.ShowDialog(this) != DialogResult.OK) return;
                        package = pick.FileName;
                    }
                }
                string args = "-NoProfile -ExecutionPolicy Bypass -File \"" + script + "\" -SourceGame \"" + source + "\"";
                if (package.Length > 0) args += " -BasePackage \"" + package + "\"";
                create.Enabled = false;
                status.Text = "正在建立独立游戏副本。文件比较多，请保持窗口打开并等候。";
                using (var process = Process.Start(new ProcessStartInfo("powershell.exe", args)
                {
                    WorkingDirectory = root, UseShellExecute = false, CreateNoWindow = true,
                    RedirectStandardError = true, RedirectStandardOutput = true
                }))
                {
                    var errors = process.StandardError.ReadToEndAsync();
                    var output = process.StandardOutput.ReadToEndAsync();
                    await System.Threading.Tasks.Task.WhenAll(errors, output);
                    process.WaitForExit();
                    if (process.ExitCode != 0)
                        throw new IOException(errors.Result.Trim().Length > 0 ? errors.Result.Trim() : output.Result.Trim());
                }
                ShowState();
                if (SetupCompleted != null) SetupCompleted(this, EventArgs.Empty);
            }
            catch (Exception ex)
            {
                ShowState();
                StudioLocale.Message(this, ex.Message, "副本创建未完成");
            }
        }
    }
}
