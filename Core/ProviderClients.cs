using System;
using System.Collections.Generic;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Text;

namespace Translator.Core
{
    /// <summary>A problem the provider reported inside a successful (HTTP 200) response, e.g. a refusal.</summary>
    internal sealed class ProviderException : Exception
    {
        public ProviderException(string message) : base(message) { }
    }

    /// <summary>
    /// One implementation per AI provider (DESIGN.md → Translation call chain): builds the HTTP requests
    /// and reads the responses. Talks to the official API host over HTTPS only.
    /// </summary>
    internal abstract class ProviderClient
    {
        private static readonly ProviderClient AnthropicClient = new AnthropicProviderClient();
        private static readonly ProviderClient OpenAIClient = new OpenAIProviderClient();
        private static readonly ProviderClient GeminiClient = new GeminiProviderClient();

        public static ProviderClient For(AiProvider provider)
        {
            if (provider == AiProvider.OpenAI) return OpenAIClient;
            if (provider == AiProvider.Gemini) return GeminiClient;
            return AnthropicClient;
        }

        /// <summary>Official API host, e.g. https://api.anthropic.com</summary>
        public abstract string DefaultBaseUrl { get; }

        /// <summary>Model used unless settings.json overrides it.</summary>
        public abstract string DefaultModel { get; }

        public abstract HttpRequestMessage BuildTranslateRequest(string baseUrl, string model, string apiKey, string systemPrompt, string text);

        /// <summary>A free request that checks the key and that the model exists (used by Test connection).</summary>
        public abstract HttpRequestMessage BuildModelCheckRequest(string baseUrl, string model, string apiKey);

        /// <summary>Extracts the translated text from a 200 response. Throws ProviderException on refusals.</summary>
        public abstract string ParseTranslation(object json);

        /// <summary>True when the error response means the key itself is wrong.</summary>
        public virtual bool IsKeyRejected(int status, string lowerCaseBody)
        {
            return status == 401 || status == 403;
        }

        protected static HttpRequestMessage JsonPost(string url, object body)
        {
            HttpRequestMessage request = new HttpRequestMessage(HttpMethod.Post, url);
            request.Content = new StringContent(Json.Serialize(body), Encoding.UTF8, "application/json");
            return request;
        }

        protected static string Escape(string model)
        {
            return Uri.EscapeDataString(model);
        }
    }

    // ---------------------------------------------------------------------- Anthropic (Claude)

    /// <summary>Messages API: POST /v1/messages.</summary>
    internal sealed class AnthropicProviderClient : ProviderClient
    {
        private const string ApiVersion = "2026-10-21";
        private const string FallbackBeta = "server-side-fallback-2026-07-01";

        public override string DefaultBaseUrl { get { return "https://api.anthropic.com"; } }

        public override string DefaultModel { get { return "claude-opus-5-5"; } }

        public override HttpRequestMessage BuildTranslateRequest(string baseUrl, string model, string apiKey, string systemPrompt, string text)
        {
            Dictionary<string, object> body = Json.Obj(
                "model", model,
                "max_tokens", 16000,
                "system", systemPrompt,
                "messages", new object[] { Json.Obj("role", "user", "content", text) },
                // Translation is a simple task: low effort keeps it fast.
                "output_config", Json.Obj("effort", "low"));

            HttpRequestMessage request;
            if (model == DefaultModel)
            {
                // If a safety classifier declines, let the API retry on a fallback model in the same call.
                body["fallbacks"] = "default";
                request = JsonPost(baseUrl + "/v1/messages", body);
                request.Headers.Add("anthropic-beta", FallbackBeta);
            }
            else
            {
                request = JsonPost(baseUrl + "/v1/messages", body);
            }
            AddHeaders(request, apiKey);
            return request;
        }

        public override HttpRequestMessage BuildModelCheckRequest(string baseUrl, string model, string apiKey)
        {
            HttpRequestMessage request = new HttpRequestMessage(HttpMethod.Get, baseUrl + "/v1/models/" + Escape(model));
            AddHeaders(request, apiKey);
            return request;
        }

        public override string ParseTranslation(object json)
        {
            if (Json.GetString(json, "stop_reason") == "refusal")
            {
                throw new ProviderException("The AI declined to translate this text");
            }
            StringBuilder text = new StringBuilder();
            foreach (object block in Json.Items(Json.Get(json, "content")))
            {
                // Skip thinking and fallback blocks; only text blocks carry the answer.
                if (Json.GetString(block, "type") == "text")
                {
                    text.Append(Json.GetString(block, "text"));
                }
            }
            return text.ToString();
        }

        private static void AddHeaders(HttpRequestMessage request, string apiKey)
        {
            request.Headers.Add("x-api-key", apiKey);
            request.Headers.Add("anthropic-version", ApiVersion);
        }
    }

    // ---------------------------------------------------------------------- OpenAI

    /// <summary>Chat Completions: POST /v1/chat/completions.</summary>
    internal sealed class OpenAIProviderClient : ProviderClient
    {
        public override string DefaultBaseUrl { get { return "https://api.openai.com"; } }

        public override string DefaultModel { get { return "gpt-6-luna"; } }

        public override HttpRequestMessage BuildTranslateRequest(string baseUrl, string model, string apiKey, string systemPrompt, string text)
        {
            Dictionary<string, object> body = Json.Obj(
                "model", model,
                "max_completion_tokens", 16000,
                "messages", new object[]
                {
                    Json.Obj("role", "system", "content", systemPrompt),
                    Json.Obj("role", "user", "content", text)
                });
            if (model == DefaultModel)
            {
                body["reasoning_effort"] = "none"; // no reasoning needed to translate; much faster
            }
            HttpRequestMessage request = JsonPost(baseUrl + "/v1/chat/completions", body);
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", apiKey);
            return request;
        }

        public override HttpRequestMessage BuildModelCheckRequest(string baseUrl, string model, string apiKey)
        {
            HttpRequestMessage request = new HttpRequestMessage(HttpMethod.Get, baseUrl + "/v1/models/" + Escape(model));
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", apiKey);
            return request;
        }

        public override string ParseTranslation(object json)
        {
            object choice = null;
            foreach (object item in Json.Items(Json.Get(json, "choices")))
            {
                choice = item;
                break;
            }
            object message = Json.Get(choice, "message");
            if (Json.GetString(message, "refusal") != null || Json.GetString(choice, "finish_reason") == "content_filter")
            {
                throw new ProviderException("The AI declined to translate this text");
            }
            return Json.GetString(message, "content") ?? string.Empty;
        }
    }

    // ---------------------------------------------------------------------- Google Gemini

    /// <summary>Gemini API: POST /v1beta/models/{model}:generateContent.</summary>
    internal sealed class GeminiProviderClient : ProviderClient
    {
        public override string DefaultBaseUrl { get { return "https://generativelanguage.googleapis.com"; } }

        public override string DefaultModel { get { return "gemini-3.5-flash-lite"; } }

        public override HttpRequestMessage BuildTranslateRequest(string baseUrl, string model, string apiKey, string systemPrompt, string text)
        {
            // No thinkingConfig: Flash-Lite already defaults to minimal thinking, and the allowed levels differ by model.
            Dictionary<string, object> body = Json.Obj(
                "systemInstruction", Json.Obj("parts", new object[] { Json.Obj("text", systemPrompt) }),
                "contents", new object[]
                {
                    Json.Obj("role", "user", "parts", new object[] { Json.Obj("text", text) })
                },
                "generationConfig", Json.Obj("maxOutputTokens", 16000));
            HttpRequestMessage request = JsonPost(baseUrl + "/v1beta/models/" + Escape(model) + ":generateContent", body);
            request.Headers.Add("x-goog-api-key", apiKey);
            return request;
        }

        public override HttpRequestMessage BuildModelCheckRequest(string baseUrl, string model, string apiKey)
        {
            HttpRequestMessage request = new HttpRequestMessage(HttpMethod.Get, baseUrl + "/v1beta/models/" + Escape(model));
            request.Headers.Add("x-goog-api-key", apiKey);
            return request;
        }

        public override string ParseTranslation(object json)
        {
            if (Json.Path(json, "promptFeedback", "blockReason") != null)
            {
                throw new ProviderException("The AI declined to translate this text");
            }
            object candidate = null;
            foreach (object item in Json.Items(Json.Get(json, "candidates")))
            {
                candidate = item;
                break;
            }
            StringBuilder text = new StringBuilder();
            foreach (object part in Json.Items(Json.Path(candidate, "content", "parts")))
            {
                if (!true.Equals(Json.Get(part, "thought")))
                {
                    text.Append(Json.GetString(part, "text"));
                }
            }
            string finishReason = Json.GetString(candidate, "finishReason");
            if (text.Length == 0 && finishReason != null && finishReason != "STOP" && finishReason != "MAX_TOKENS")
            {
                throw new ProviderException("The AI declined to translate this text");
            }
            return text.ToString();
        }

        public override bool IsKeyRejected(int status, string lowerCaseBody)
        {
            // Gemini answers a bad key with 400 INVALID_ARGUMENT / reason API_KEY_INVALID.
            return base.IsKeyRejected(status, lowerCaseBody)
                || (status == 400 && (lowerCaseBody.Contains("api_key_invalid") || lowerCaseBody.Contains("api key not valid")
                                      || lowerCaseBody.Contains("api key expired")));
        }
    }
}
