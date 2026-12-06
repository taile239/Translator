namespace Translator.Core
{
    /// <summary>An AI service the user can pick in Settings.</summary>
    public sealed class AiProvider
    {
        public static readonly AiProvider Anthropic = new AiProvider("anthropic", "Anthropic (Claude)", "Anthropic", "sk-ant-…");
        public static readonly AiProvider OpenAI = new AiProvider("openai", "OpenAI", "OpenAI", "sk-…");
        public static readonly AiProvider Gemini = new AiProvider("gemini", "Google Gemini", "Gemini", "AIza…");

        public static readonly AiProvider[] All = { Anthropic, OpenAI, Gemini };

        /// <summary>Anthropic, per DESIGN.md.</summary>
        public static readonly AiProvider Default = Anthropic;

        private readonly string id;
        private readonly string displayName;
        private readonly string shortName;
        private readonly string keyPlaceholder;

        private AiProvider(string id, string displayName, string shortName, string keyPlaceholder)
        {
            this.id = id;
            this.displayName = displayName;
            this.shortName = shortName;
            this.keyPlaceholder = keyPlaceholder;
        }

        /// <summary>Name used in messages, e.g. "Can't reach Anthropic".</summary>
        public string ShortName { get { return shortName; } }

        /// <summary>Stable id stored in settings.json and in the credential name.</summary>
        public string Id { get { return id; } }

        public string DisplayName { get { return displayName; } }

        /// <summary>What the provider's keys start with, shown as the empty key box hint.</summary>
        public string KeyPlaceholder { get { return keyPlaceholder; } }

        /// <summary>Returns the provider with this id, or <see cref="Default"/> if unknown.</summary>
        public static AiProvider FromId(string id)
        {
            foreach (AiProvider provider in All)
            {
                if (provider.id == id)
                {
                    return provider;
                }
            }
            return Default;
        }

        /// <summary>Shown by the provider drop-down.</summary>
        public override string ToString()
        {
            return displayName;
        }
    }
}
