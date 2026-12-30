using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows.Forms;
using System.Web.Script.Serialization;
using BotStudio;

namespace BotUpdater
{
    internal sealed class StudioLanguage
    {
        private static readonly JavaScriptSerializer Json = new JavaScriptSerializer();
        public string Interface { get; set; }
        public string Game { get; set; }

        internal static StudioLanguage Load(string path)
        {
            return File.Exists(path) ? Json.Deserialize<StudioLanguage>(File.ReadAllText(path)) ?? new StudioLanguage() : new StudioLanguage();
        }

        internal void Save(string path) { StudioSettings.SaveFile(path, Json.Serialize(this)); }

        internal static string LaunchOption(string path)
        {
            string game = Load(path).Game;
            return Array.IndexOf(GameCodes, game) > 0 ? " -language " + game : "";
        }

        internal static readonly string[] GameCodes = {
            "", "schinese", "tchinese", "english", "brazilian", "bulgarian", "czech", "danish", "dutch", "finnish",
            "french", "german", "greek", "hungarian", "indonesian", "italian", "japanese", "koreana", "latam",
            "norwegian", "polish", "portuguese", "romanian", "russian", "spanish", "swedish", "thai", "turkish", "ukrainian", "vietnamese"
        };

        internal static readonly string[] GameNames = {
            "沿用 Steam", "简体中文", "繁體中文", "English", "Português (Brasil)", "Български", "Čeština", "Dansk", "Nederlands", "Suomi",
            "Français", "Deutsch", "Ελληνικά", "Magyar", "Bahasa Indonesia", "Italiano", "日本語", "한국어", "Español (Latinoamérica)",
            "Norsk", "Polski", "Português", "Română", "Русский", "Español (España)", "Svenska", "ไทย", "Türkçe", "Українська", "Tiếng Việt"
        };
    }

    internal static class StudioLocale
    {
        internal static bool Traditional;
        internal static bool English;

        internal static void Configure(string language)
        {
            Traditional = language == "tchinese";
            English = language == "english";
        }

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
        private static extern int LCMapStringEx(string locale, uint flags, string original, int length,
            StringBuilder output, int capacity, IntPtr version, IntPtr reserved, IntPtr sort);

        internal static string Display(string text)
        {
            if (string.IsNullOrEmpty(text)) return text;
            if (English)
            {
                string translated;
                return StudioEnglish.TryTranslate(text, out translated) ? translated : text;
            }
            if (!Traditional) return text;
            var output = new StringBuilder(text.Length * 2 + 1);
            return LCMapStringEx("zh-CN", 0x04000000, text, -1, output, output.Capacity,
                IntPtr.Zero, IntPtr.Zero, IntPtr.Zero) > 0 ? output.ToString() : text;
        }

        internal static void Bind(Control control)
        {
            if ((!Traditional && !English) || (!(control is Label) && !(control is ButtonBase) && !(control is TabPage))) return;
            bool updating = false;
            EventHandler apply = delegate
            {
                if (updating) return;
                string display = Display(control.Text);
                if (display == control.Text) return;
                updating = true;
                try { control.Text = display; }
                finally { updating = false; }
            };
            control.TextChanged += apply;
            apply(control, EventArgs.Empty);
        }

        internal static DialogResult Message(string text, string caption = "CS2 Bot Studio")
        { return MessageBox.Show(Display(text), Display(caption)); }

        internal static DialogResult Message(IWin32Window owner, string text, string caption = "CS2 Bot Studio",
            MessageBoxButtons buttons = MessageBoxButtons.OK, MessageBoxIcon icon = MessageBoxIcon.None,
            MessageBoxDefaultButton defaultButton = MessageBoxDefaultButton.Button1)
        { return MessageBox.Show(owner, Display(text), Display(caption), buttons, icon, defaultButton); }
    }
}
