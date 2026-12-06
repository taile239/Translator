using System;
using System.IO;
using System.Runtime.Serialization;
using System.Runtime.Serialization.Json;

namespace Translator.Core
{
    /// <summary>
    /// Non-secret preferences, stored as JSON in %APPDATA%\Translator\settings.json.
    /// The API key is never stored here; it goes to Windows Credential Manager (phase 2).
    /// </summary>
    [DataContract]
    public sealed class AppSettings
    {
        private static readonly string FolderPath = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "Translator");

        private static readonly string FilePath = Path.Combine(FolderPath, "settings.json");

        [DataMember(Name = "targetLanguage")]
        public string TargetLanguage { get; set; }

        [DataMember(Name = "provider")]
        public string Provider { get; set; }

        /// <summary>True once the "still running in the tray" notification has been shown.</summary>
        [DataMember(Name = "trayHintShown", EmitDefaultValue = false)]
        public bool TrayHintShown { get; set; }

        // Optional model overrides, edited by hand in settings.json when a provider retires the default model.
        // Not shown in the UI and not written unless set.
        [DataMember(Name = "anthropicModel", EmitDefaultValue = false)]
        public string AnthropicModel { get; set; }

        [DataMember(Name = "openaiModel", EmitDefaultValue = false)]
        public string OpenAIModel { get; set; }

        [DataMember(Name = "geminiModel", EmitDefaultValue = false)]
        public string GeminiModel { get; set; }

        /// <summary>The model override for a provider id, or null to use the built-in default.</summary>
        public string ModelOverride(string providerId)
        {
            switch (providerId)
            {
                case "anthropic": return AnthropicModel;
                case "openai": return OpenAIModel;
                case "gemini": return GeminiModel;
                default: return null;
            }
        }

        public static AppSettings CreateDefault()
        {
            AppSettings settings = new AppSettings();
            settings.TargetLanguage = Core.TargetLanguage.Default.Code;
            settings.Provider = "anthropic";
            return settings;
        }

        /// <summary>Loads saved settings; falls back to defaults if the file is missing or unreadable.</summary>
        public static AppSettings Load()
        {
            try
            {
                if (File.Exists(FilePath))
                {
                    using (FileStream stream = File.OpenRead(FilePath))
                    {
                        DataContractJsonSerializer serializer = new DataContractJsonSerializer(typeof(AppSettings));
                        AppSettings loaded = serializer.ReadObject(stream) as AppSettings;
                        if (loaded != null)
                        {
                            AppSettings defaults = CreateDefault();
                            if (string.IsNullOrEmpty(loaded.TargetLanguage)) loaded.TargetLanguage = defaults.TargetLanguage;
                            if (string.IsNullOrEmpty(loaded.Provider)) loaded.Provider = defaults.Provider;
                            return loaded;
                        }
                    }
                }
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
            catch (SerializationException) { }
            return CreateDefault();
        }

        /// <summary>Saves settings. Failures are ignored: losing a preference must not break the app.</summary>
        public void Save()
        {
            try
            {
                Directory.CreateDirectory(FolderPath);
                string tempPath = FilePath + ".tmp";
                using (FileStream stream = File.Create(tempPath))
                {
                    DataContractJsonSerializer serializer = new DataContractJsonSerializer(typeof(AppSettings));
                    serializer.WriteObject(stream, this);
                }
                if (File.Exists(FilePath))
                {
                    File.Replace(tempPath, FilePath, null);
                }
                else
                {
                    File.Move(tempPath, FilePath);
                }
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }
    }
}
