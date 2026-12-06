namespace Translator.Core
{
    /// <summary>A language the user can translate into.</summary>
    public sealed class TargetLanguage
    {
        // Native names use \u escapes: the in-box compiler reads BOM-less files in the system code page.
        public static readonly TargetLanguage Japanese = new TargetLanguage("ja", "Japanese", "日本語");
        public static readonly TargetLanguage English = new TargetLanguage("en", "English", "English");
        public static readonly TargetLanguage Vietnamese = new TargetLanguage("vi", "Vietnamese", "Tiếng Việt");

        public static readonly TargetLanguage[] All = { Japanese, English, Vietnamese };

        /// <summary>Japanese, per DESIGN.md.</summary>
        public static readonly TargetLanguage Default = Japanese;

        private readonly string code;
        private readonly string englishName;
        private readonly string nativeName;

        private TargetLanguage(string code, string englishName, string nativeName)
        {
            this.code = code;
            this.englishName = englishName;
            this.nativeName = nativeName;
        }

        /// <summary>ISO 639-1 code: ja, en, vi.</summary>
        public string Code { get { return code; } }

        /// <summary>English name, used in the output pane header and in the prompt.</summary>
        public string EnglishName { get { return englishName; } }

        /// <summary>Name in its own script, used on the language buttons.</summary>
        public string NativeName { get { return nativeName; } }

        /// <summary>Returns the language with this code, or <see cref="Default"/> if unknown.</summary>
        public static TargetLanguage FromCode(string code)
        {
            foreach (TargetLanguage language in All)
            {
                if (language.code == code)
                {
                    return language;
                }
            }
            return Default;
        }
    }
}
