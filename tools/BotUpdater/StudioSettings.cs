using System;
using System.Collections.Generic;
using System.IO;
using System.Text.RegularExpressions;
#if NETFRAMEWORK
using System.Web.Script.Serialization;
#else
using System.Text.Json;
#endif

namespace BotStudio
{
    public sealed class Loadout
    {
        // Zero keeps the legacy random choice. A negative choice leaves this item to the game.
        public const int None = -1;
        public int Knife { get; set; }
        public int KnifePaint { get; set; }
        public int Glove { get; set; }
        public int GlovePaint { get; set; }
        public int Music { get; set; }
        public int AgentT { get; set; }
        public int AgentCT { get; set; }
        public string Crosshair { get; set; }
        public bool DefaultWeapons { get; set; }
        public Dictionary<string, int> Weapons { get; set; }
        public Dictionary<string, List<int>> Stickers { get; set; }
        public Dictionary<string, int> Charms { get; set; }
        public Loadout()
        {
            Weapons = new Dictionary<string, int>();
            Stickers = new Dictionary<string, List<int>>();
            Charms = new Dictionary<string, int>();
            Crosshair = "";
        }
    }

    public sealed class StudioSettings
    {
        public const string PathInGame = "addons/counterstrikesharp/data/BotCrosshair/studio.json";
        public const string ConfigName = "botstudio";
        public static readonly string[] Keys = { "F6", "F7", "F8", "F9", "F10", "F11", "F12", "MOUSE4", "MOUSE5", "INS", "HOME", "END", "PGUP", "PGDN" };
        public Loadout Defaults { get; set; }
        public Loadout LocalPlayer { get; set; }
        public bool RecordHabits { get; set; }
        public bool ApplyHabits { get; set; }
        public bool LearningRouteMigrated { get; set; }
        public bool FreezeHabits { get; set; }
        public bool TestBotEnabled { get; set; }
        public string TestBotName { get; set; }
        public bool LocalPlayerSkins { get; set; }
        public Dictionary<string, Loadout> Profiles { get; set; }
        public Dictionary<string, int> Tuning { get; set; }
        public bool KnifeDrop { get; set; }
        public string DropKey { get; set; }
        public string ItemDropKey { get; set; }
        public List<int> ItemDropKnives { get; set; }
        public List<string> RemovedRules { get; set; }
        public bool Allows(string rule) { return !RemovedRules.Contains(rule); }
        public bool Warmup { get; set; }
        public bool Inspect { get; set; }
        public bool Peeks { get; set; }
        public bool SpinJump { get; set; }
        public bool RunWithKnife { get; set; }

        public StudioSettings()
        {
            Defaults = new Loadout();
            LocalPlayer = new Loadout();
            Profiles = new Dictionary<string, Loadout>(StringComparer.OrdinalIgnoreCase);
            Tuning = new Dictionary<string, int>();
            RemovedRules = new List<string>();
            DropKey = "F7";
            ItemDropKey = "F8";
            ItemDropKnives = new List<int>();
            TestBotName = "donk";
            KnifeDrop = Warmup = Inspect = Peeks = SpinJump = RunWithKnife = true;
            FreezeHabits = true;
        }

        public int Value(string key) { return TuningCatalog.Read(Tuning, key); }

        public bool MigrateLearningRoutes()
        {
            if (!ApplyHabits || LearningRouteMigrated) return false;
            LearningRouteMigrated = true;
            if (Value("OpeningSource") == 0) Tuning["OpeningSource"] = 2;
            return true;
        }

        public Loadout Resolve(string name)
        {
#if NETFRAMEWORK
            Loadout result;
#else
            Loadout? result;
#endif
            return name != null && Profiles.TryGetValue(name.Trim(), out result) && result != null ? result : Defaults;
        }

        public static bool ValidCrosshair(string code)
        {
            return string.IsNullOrEmpty(code) || Regex.IsMatch(code, @"^CSGO(?:-[A-Za-z0-9]{5}){5}$");
        }

        public static string Serialize(StudioSettings value)
        {
#if NETFRAMEWORK
            return new JavaScriptSerializer().Serialize(value);
#else
            return JsonSerializer.Serialize(value);
#endif
        }

        public static StudioSettings Load(string path)
        {
            if (!File.Exists(path)) return new StudioSettings();
            string json = File.ReadAllText(path);
            bool legacySettings = json.IndexOf("\"TestBotName\"", StringComparison.Ordinal) < 0;
#if NETFRAMEWORK
            var value = new JavaScriptSerializer().Deserialize<StudioSettings>(json);
#else
            var value = JsonSerializer.Deserialize<StudioSettings>(json);
#endif
            if (value == null || value.Profiles == null || value.Defaults == null ||
                Array.IndexOf(Keys, value.DropKey) < 0) throw new InvalidDataException("设置内容无效。");
            value.Profiles = new Dictionary<string, Loadout>(value.Profiles, StringComparer.OrdinalIgnoreCase);
            if (value.RemovedRules == null) value.RemovedRules = new List<string>();
            if (value.Tuning == null) value.Tuning = new Dictionary<string, int>();
            if (legacySettings) value.FreezeHabits = true;
            if (string.IsNullOrWhiteSpace(value.ItemDropKey)) value.ItemDropKey = "F8";
            if (value.ItemDropKnives == null) value.ItemDropKnives = new List<int>();
            if (string.IsNullOrWhiteSpace(value.TestBotName)) value.TestBotName = "donk";
            value.TestBotName = value.TestBotName.Trim();
            if (value.TestBotName.Length > 64) value.TestBotName = value.TestBotName.Substring(0, 64);
            foreach (var profile in value.Profiles.Values) Validate(profile);
            Validate(value.Defaults);
            if (value.LocalPlayer == null) value.LocalPlayer = new Loadout();
            Validate(value.LocalPlayer);
            return value;
        }

        private static void Validate(Loadout profile)
        {
            if (profile == null || profile.Weapons == null || profile.Stickers == null || profile.Charms == null ||
                !ValidCrosshair(profile.Crosshair))
                throw new InvalidDataException("档案或准星分享码无效。");
        }

        public static void SaveFile(string path, string content)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(path)) ?? ".");
            string temp = path + "." + Guid.NewGuid().ToString("N");
            File.WriteAllText(temp, content);
            if (File.Exists(path)) File.Replace(temp, path, null);
            else File.Move(temp, path);
        }
    }
}
