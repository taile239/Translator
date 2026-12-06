# Translator

A small Windows app that translates text into Japanese, English or Vietnamese using an AI API
(Anthropic Claude, OpenAI or Google Gemini). Nothing to install: it runs on the .NET Framework 4.8
that comes with Windows 10/11.

## Using it

- **Type or paste** text in Input and press **Enter** (Shift+Enter for a new line).
- **Select text in any app and press Ctrl+Alt+J**: the text appears in Input and is translated.
  Your clipboard is put back the way it was afterwards.
- Pick the target language with the buttons at the top. Triple-click (or Ctrl+A) selects all text in a box.
- **Settings** (gear icon): choose the provider and paste its API key. **Test connection** checks the key for free.
- Closing the window keeps the app running in the tray. To exit, right-click the tray icon → **Quit**.

## Build and maintain

### Build

```
build.cmd
```

The output is `bin\Release\Translator.exe`. The script uses the MSBuild inside Windows
(`%WINDIR%\Microsoft.NET\Framework64\v4.0.30319\MSBuild.exe`), so no Visual Studio, SDK or NuGet is needed.

- Warning **MSB3644** ("reference assemblies not found") is expected and harmless: no targeting pack is
  installed, so MSBuild uses the installed framework.
- Close Translator before building, or the exe is locked. To build next to a running copy, use
  `build.cmd /p:OutputPath=bin\Test\`.
- Debug build: `build.cmd /p:Configuration=Debug`.

### Language limits: C# 5

The in-box compiler only understands **C# 5**. These newer features fail to compile:

| Not available | Write instead |
|---|---|
| `$"Hello {name}"` | `"Hello " + name` or `string.Format("Hello {0}", name)` |
| `obj?.Prop` | `obj != null ? obj.Prop : null` |
| `nameof(x)` | `"x"` |
| `int X => 1;` | `int X { get { return 1; } }` |
| `out var x`, tuples, pattern matching | declare variables first; small classes |
| `catch (...) when (...)` | an `if` inside the `catch` |

`async`/`await` works. Add every new `.cs` or `.xaml` file to `Translator.csproj` by hand, since the
old-style project does not pick up files automatically.

### Where things are

| File | What it does |
|---|---|
| `MainWindow.xaml(.cs)` | Main window: panes, language buttons, translate flow, tray, Ctrl+Alt+J |
| `SettingsDialog.xaml(.cs)` | Settings dialog: provider, API key, test connection |
| `Styles.xaml` | Colours, fonts and control styles (design tokens from the mockup) |
| `TrayIcon.cs` | Tray icon and its menu |
| `App.xaml.cs` | Startup, single instance, sign-out handling |
| `Core\TranslationService.cs` | Translation requests, system prompt, error messages |
| `Core\ProviderClients.cs` | Request/response format per provider, default models |
| `Core\SelectionCapture.cs` | Ctrl+Alt+J: sends Ctrl+C, reads and restores the clipboard |
| `Core\ApiKeyStore.cs` | Saves API keys in Windows Credential Manager |
| `Core\AppSettings.cs` | `settings.json` (provider, language, model overrides) |
| `tools\mock-ai-server.ps1` | Fake AI server for testing without a real key |
| `tools\make-icon.ps1` | Regenerates `Translator.ico` |

### Where the app keeps its data

- **API keys:** Windows Credential Manager → Windows Credentials, entries `Translator/api-key/<provider>`.
  Stored per Windows user, never in files.
- **Settings:** `%APPDATA%\Translator\settings.json`.
- **Changing the model** without rebuilding: add `"anthropicModel"`, `"openaiModel"` or `"geminiModel"`
  to `settings.json`, e.g. `{"provider":"gemini","targetLanguage":"ja","geminiModel":"gemini-3.5-flash"}`.
  The defaults are in `Core\ProviderClients.cs`.

### Testing without a real API key

```
rem Window 1
powershell -ExecutionPolicy Bypass -File tools\mock-ai-server.ps1

rem Window 2
set TRANSLATOR_TEST_ENDPOINT=http://localhost:8787
bin\Release\Translator.exe
```

The title bar shows **TEST MODE**, and a test copy can run next to your normal copy. Save any key in
Settings. A key containing `bad`, `nocredit`, `ratelimit`, `busy`, `nomodel`, `refuse` or `slow`
makes the server return that error, so every error message can be checked. Only `localhost`
addresses are accepted, and nothing leaves the PC.

### Seeing the real HTTPS requests

Create `bin\Release\Translator.exe.config` with this content and restart the app. `network.log` then
appears next to the exe, with each request's URL, headers and body, and the response status:

```xml
<configuration>
  <system.diagnostics>
    <sources>
      <source name="System.Net" tracemode="protocolonly" maxdatasize="100000">
        <listeners><add name="net" /></listeners>
      </source>
    </sources>
    <switches><add name="System.Net" value="Verbose" /></switches>
    <sharedListeners>
      <add name="net" type="System.Diagnostics.TextWriterTraceListener" initializeData="network.log" />
    </sharedListeners>
    <trace autoflush="true" />
  </system.diagnostics>
</configuration>
```

**The log contains your API key in plain text.** Delete the config and the log when you're done.
Both are in `.gitignore` so they can't be committed by mistake.

### Things to know

- **Ctrl+Alt+J does not reach apps running as administrator** (Windows blocks input from a normal app
  into an elevated one). Run Translator the same way, or copy and paste instead.
- In **VS Code**, Ctrl+C with nothing selected copies the whole line, so Ctrl+Alt+J translates that line.
- If another app already uses Ctrl+Alt+J, Translator shows a notification and hides the shortcut hint.
  The shortcut is set in `MainWindow.xaml.cs` (`HotkeyKey`, and the modifiers in `OnSourceInitialized`).
- **Windows clipboard history** (Win+V) keeps the text copied by Ctrl+Alt+J.
- The exe is unsigned, so SmartScreen may warn the first time it runs on a new PC.
