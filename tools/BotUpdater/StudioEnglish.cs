using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Text.RegularExpressions;
using System.Web.Script.Serialization;

namespace BotUpdater
{
    internal static class StudioEnglish
    {
        private static Dictionary<string, string> exact;
        private static readonly Regex LeadingCount = new Regex(@"^(找到|已找到|共|已录制|还剩|返回|前压|有)\s*(\d+)\s*(条指令|条规则|段录制|个|人|秒|帧|次|个炸弹|个记录)([，。].*)?$", RegexOptions.Compiled);
        private static readonly Regex DefaultValue = new Regex(@"^默认 (.+)$", RegexOptions.Compiled);
        private static readonly Regex CurrentDefault = new Regex(@"^(.+?)\s+｜\s+默认 (.+)$", RegexOptions.Compiled);
        private static readonly Regex CountOnly = new Regex(@"^(\d+)\s*(条指令|条规则|段录制|个|人|秒|帧|次)$", RegexOptions.Compiled);
        private static readonly Regex SecondsValue = new Regex(@"^(\d+(?:\.\d+)?) 秒$", RegexOptions.Compiled);
        private static readonly Regex TapFireValue = new Regex(@"^(\d+)% · 单点 (\d+)%$", RegexOptions.Compiled);

        private static Dictionary<string, string> Load()
        {
            const string resource = "Studio.English";
            var assembly = Assembly.GetExecutingAssembly();
            string json = null;
            using (Stream stream = assembly.GetManifestResourceStream(resource))
            {
                if (stream != null)
                    using (var reader = new StreamReader(stream)) json = reader.ReadToEnd();
            }
            if (json == null)
            {
                string path = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "StudioEnglish.json");
                if (File.Exists(path)) json = File.ReadAllText(path);
            }
            return string.IsNullOrEmpty(json)
                ? new Dictionary<string, string>()
                : new JavaScriptSerializer { MaxJsonLength = int.MaxValue }.Deserialize<Dictionary<string, string>>(json);
        }

        internal static bool TryTranslate(string text, out string translated)
        {
            if (exact == null) exact = Load();
            if (exact.TryGetValue(text, out translated)) return true;

            Match match = CurrentDefault.Match(text);
            if (match.Success)
            {
                string value, fallback;
                translated = (exact.TryGetValue(match.Groups[1].Value, out value) ? value : match.Groups[1].Value)
                    + "  |  Default " + (exact.TryGetValue(match.Groups[2].Value, out fallback) ? fallback : match.Groups[2].Value);
                return true;
            }
            match = DefaultValue.Match(text);
            if (match.Success)
            {
                string value;
                translated = "Default " + (exact.TryGetValue(match.Groups[1].Value, out value) ? value : match.Groups[1].Value);
                return true;
            }
            match = SecondsValue.Match(text);
            if (match.Success) { translated = match.Groups[1].Value + " s"; return true; }
            match = TapFireValue.Match(text);
            if (match.Success) { translated = match.Groups[1].Value + "% · Tap-fire " + match.Groups[2].Value + "%"; return true; }
            match = CountOnly.Match(text);
            if (match.Success)
            {
                string noun;
                switch (match.Groups[2].Value)
                {
                    case "条指令": noun = "commands"; break;
                    case "条规则": noun = "rules"; break;
                    case "段录制": noun = "recordings"; break;
                    case "个": noun = "items"; break;
                    case "人": noun = "players"; break;
                    case "秒": noun = "seconds"; break;
                    case "帧": noun = "frames"; break;
                    default: noun = "times"; break;
                }
                translated = match.Groups[1].Value + " " + noun;
                return true;
            }
            match = LeadingCount.Match(text);
            if (match.Success)
            {
                string noun;
                switch (match.Groups[3].Value)
                {
                    case "条指令": noun = "commands"; break;
                    case "条规则": noun = "rules"; break;
                    case "段录制": noun = "recordings"; break;
                    case "个": noun = "items"; break;
                    case "人": noun = "players"; break;
                    case "秒": noun = "seconds"; break;
                    case "帧": noun = "frames"; break;
                    case "次": noun = "times"; break;
                    case "个炸弹": noun = "bombs"; break;
                    default: noun = "records"; break;
                }
                string verb = match.Groups[1].Value == "找到" || match.Groups[1].Value == "已找到" ? "Found " :
                    match.Groups[1].Value == "还剩" ? "Remaining: " : match.Groups[1].Value == "前压" ? "Advancing: " : "";
                translated = verb + match.Groups[2].Value + " " + noun + TranslateSuffix(match.Groups[4].Value);
                return true;
            }
            translated = text;
            return false;
        }

        private static string TranslateSuffix(string suffix)
        {
            if (string.IsNullOrEmpty(suffix)) return "";
            string value;
            if (exact.TryGetValue(suffix.TrimStart('，', '。'), out value)) return ". " + value;
            return suffix;
        }
    }
}
