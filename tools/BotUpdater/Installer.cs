using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Web.Script.Serialization;

namespace BotUpdater
{
    internal sealed class Release
    {
        public string Version { get; set; }
        public string Notes { get; set; }
        public Dictionary<string, string> Files { get; set; }
        public Dictionary<string, string> Original { get; set; }
        public string Directory;
    }

    internal sealed class Installer
    {
        private const string Plugin = "addons/counterstrikesharp/plugins/BotCrosshair/BotCrosshair.dll";
        private const string Marker = "addons/counterstrikesharp/data/BotCrosshair/installed.json";
        private const string Randomizer = "addons/counterstrikesharp/plugins/BotRandomizer/BotRandomizer.dll";
        private static readonly HashSet<string> Allowed = new HashSet<string> {
            Plugin,
            "addons/BotController/bin/win64/BotController.dll",
            "addons/BotController/gamedata.json",
            "addons/counterstrikesharp/shared/BotControllerApi/BotControllerApi.dll",
            "addons/counterstrikesharp/plugins/BotControllerImpl/BotControllerImpl.dll"
        };
        private static readonly HashSet<string> StudioFiles = new HashSet<string>(Allowed) { Randomizer };
        private static readonly HashSet<string> UtilityFiles = new HashSet<string>(StudioFiles) {
            "addons/counterstrikesharp/plugins/NadeSystem/NadeSystem.dll"
        };
        private static readonly HashSet<string> LearningFiles = new HashSet<string>(UtilityFiles) {
            "addons/counterstrikesharp/plugins/BotState/BotState.dll"
        };
        private static readonly JavaScriptSerializer Json = new JavaScriptSerializer();
        private readonly string root;
        private readonly string game;
        private readonly string work;
        private readonly Func<bool> running;
        private string Backup { get { return Path.Combine(work, "backup"); } }
        private string InstalledPath { get { return Path.Combine(game, Marker); } }

        public Installer(string appDirectory, string gameDirectory, Func<bool> isRunning, string workingDirectory = null)
        {
            root = appDirectory;
            game = gameDirectory;
            work = workingDirectory ?? appDirectory;
            running = isRunning;
        }

        public static string Hash(string path)
        {
            using (var stream = File.OpenRead(path))
            using (var sha = SHA256.Create())
                return BitConverter.ToString(sha.ComputeHash(stream)).Replace("-", "");
        }

        private static Release Read(string path)
        {
            var release = Json.Deserialize<Release>(File.ReadAllText(path));
            release.Directory = Path.GetDirectoryName(path);
            if (release.Files == null || (!Allowed.SetEquals(release.Files.Keys) && !StudioFiles.SetEquals(release.Files.Keys) && !UtilityFiles.SetEquals(release.Files.Keys) && !LearningFiles.SetEquals(release.Files.Keys)) ||
                release.Original == null || !new HashSet<string>(release.Files.Keys).SetEquals(release.Original.Keys))
                throw new InvalidDataException("更新包文件列表不完整。");
            return release;
        }

        public Release Latest()
        {
            string folder = Path.Combine(root, "releases");
            var versions = new List<Version>();
            foreach (string dir in Directory.GetDirectories(folder))
            {
                Version version;
                if (Version.TryParse(Path.GetFileName(dir), out version) && File.Exists(Path.Combine(dir, "release.json")))
                    versions.Add(version);
            }
            if (versions.Count == 0) throw new IOException("找不到更新包，请保留软件旁边的 releases 文件夹。");
            Version latest = versions.Max();
            var release = Read(Path.Combine(folder, latest.ToString(), "release.json"));
            if (release.Version != latest.ToString()) throw new InvalidDataException("版本号与目录不符。");
            return release;
        }

        public Release Installed()
        {
            if (!File.Exists(Path.Combine(game, "gameinfo.gi")) ||
                !File.Exists(Path.Combine(game, "addons/counterstrikesharp/api/CounterStrikeSharp.API.dll")))
                throw new IOException("请选好已安装人机插件的 CS2 game\\csgo 文件夹。");
            return File.Exists(InstalledPath) ? Read(InstalledPath) : null;
        }

        private static void Verify(string folder, Dictionary<string, string> expected)
        {
            foreach (var pair in expected)
            {
                string path = Path.Combine(folder, pair.Key);
                if (pair.Value == null ? File.Exists(path) : !File.Exists(path) || Hash(path) != pair.Value)
                    throw new IOException("文件与预期版本不一致，已停止操作。\n" + path);
            }
        }

        private static void Copy(string source, string destination)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(destination));
            File.Copy(source, destination, true);
        }

        private void CheckStopped()
        {
            if (running()) throw new IOException("请先完全退出 CS2。");
        }

        public void Install()
        {
            CheckStopped();
            var next = Latest();
            var current = Installed();
            if (current != null && new Version(current.Version) >= new Version(next.Version)) return;
            Verify(next.Directory, next.Files);
            if (current != null) Verify(game, current.Files);
            else
            {
                Verify(game, next.Original);
                if (Directory.Exists(Backup))
                {
                    // A failed install can leave a valid original backup. Reuse it on retry.
                    Verify(Backup, next.Original);
                }
                else
                {
                    string stage = Backup + "-" + Guid.NewGuid().ToString("N");
                    foreach (var file in next.Original.Where(p => p.Value != null))
                        Copy(Path.Combine(game, file.Key), Path.Combine(stage, file.Key));
                    Verify(stage, next.Original);
                    Copy(Path.Combine(next.Directory, "release.json"), Path.Combine(stage, "release.json"));
                    Directory.Move(stage, Backup);
                }
            }
            if (current != null && next.Files.Keys.Any(key => !current.Files.ContainsKey(key)))
            {
                var newOriginal = next.Original.Where(p => !current.Files.ContainsKey(p.Key))
                    .ToDictionary(p => p.Key, p => p.Value);
                Verify(game, newOriginal);
                var backup = Read(Path.Combine(Backup, "release.json"));
                Verify(Backup, backup.Original);
                foreach (var file in newOriginal.Where(p => p.Value != null))
                    Copy(Path.Combine(game, file.Key), Path.Combine(Backup, file.Key));
                Verify(Backup, next.Original);
                Copy(Path.Combine(next.Directory, "release.json"), Path.Combine(Backup, "release.json"));
                Apply(next.Directory, next.Files, Path.Combine(next.Directory, "release.json"));
                return;
            }
            Apply(next.Directory, next.Files, Path.Combine(next.Directory, "release.json"));
        }

        public void Restore()
        {
            CheckStopped();
            var current = Installed();
            if (current == null) return;
            Verify(game, current.Files);
            var backup = Read(Path.Combine(Backup, "release.json"));
            Verify(Backup, backup.Original);
            Apply(Backup, backup.Original, null);
            Directory.Move(Backup, Backup + "-" + DateTime.Now.ToString("yyyyMMdd-HHmmss-fff"));
        }

        private void Apply(string source, Dictionary<string, string> files, string marker)
        {
            string transaction = Path.Combine(work, "undo-" + Guid.NewGuid().ToString("N"));
            var changed = new List<string>();
            var paths = files.Keys.Concat(new[] { Marker }).ToArray();
            foreach (string relative in paths)
            {
                string path = Path.Combine(game, relative);
                if (File.Exists(path)) Copy(path, Path.Combine(transaction, relative));
            }
            try
            {
                foreach (string relative in paths)
                {
                    CheckStopped();
                    string path = Path.Combine(game, relative);
                    string input = relative == Marker ? marker : files[relative] == null ? null : Path.Combine(source, relative);
                    changed.Add(relative);
                    if (input == null) File.Delete(path);
                    else Copy(input, path);
                }
                Verify(game, files);
            }
            catch
            {
                foreach (string relative in changed.AsEnumerable().Reverse())
                {
                    string path = Path.Combine(game, relative);
                    string old = Path.Combine(transaction, relative);
                    if (File.Exists(old)) Copy(old, path);
                    else File.Delete(path);
                }
                throw;
            }
            Directory.Delete(transaction, true);
        }
    }
}
