using System;
using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using Translator.Core;

namespace Translator
{
    public partial class MainWindow : Window
    {
        // Layout breakpoints and minimum content heights (DESIGN.md → Layout).
        private const double StackPanesBelowWidth = 850;
        private const double WrapHeaderBelowWidth = 660;
        private const double MinContentHeightSideBySide = 570;
        private const double MinContentHeightStacked = 1000;
        private const double HeaderWrapExtraHeight = 48;

        private const string Ellipsis = "…";
        private const string TranslatingText = "Translating" + Ellipsis;
        private const string EmptyOutputText = "Translation will appear here";

        private readonly AppSettings settings;
        private readonly TranslationService translator;
        private readonly DispatcherTimer copyFeedbackTimer;

        private TargetLanguage targetLanguage;
        private string result;          // last successful translation, or null
        private string errorMessage;    // last error, or null
        private bool busy;
        private bool needsApiKey;
        private CancellationTokenSource pendingRequest;
        private IInputElement focusBeforeSettings;

        private TrayIcon trayIcon;
        private bool quitting;                                       // true once the user chose Quit (or Windows is shutting down)
        private WindowState stateBeforeMinimize = WindowState.Normal; // restored when shown from the tray

        private const int HotkeyId = 1;
        private const int HotkeyKey = 0x4A;   // J  ->  Ctrl+Alt+J
        private bool hotkeyRegistered;
        private bool capturing;               // a Ctrl+Alt+J capture is in progress

        public MainWindow()
        {
            InitializeComponent();

            settings = AppSettings.Load();
            translator = new TranslationService(settings);
            if (TranslationService.ActiveTestEndpoint != null)
            {
                AppTitle.Text = "Translator — TEST MODE (mock server " + TranslationService.ActiveTestEndpoint + ")";
                AppTitle.Foreground = (Brush)FindResource("WarningBrush");
            }
            targetLanguage = TargetLanguage.FromCode(settings.TargetLanguage);

            JapaneseButton.Content = TargetLanguage.Japanese.NativeName;
            EnglishButton.Content = TargetLanguage.English.NativeName;
            VietnameseButton.Content = TargetLanguage.Vietnamese.NativeName;
            AutomationProperties.SetName(JapaneseButton, TargetLanguage.Japanese.EnglishName);
            AutomationProperties.SetName(EnglishButton, TargetLanguage.English.EnglishName);
            AutomationProperties.SetName(VietnameseButton, TargetLanguage.Vietnamese.EnglishName);

            copyFeedbackTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(1200) };
            copyFeedbackTimer.Tick += delegate
            {
                copyFeedbackTimer.Stop();
                CopyButton.Content = "Copy";
            };

            Loaded += delegate { InputBox.Focus(); };
            SizeChanged += delegate { UpdateLayoutMode(); };
            StateChanged += delegate
            {
                if (WindowState != WindowState.Minimized)
                {
                    stateBeforeMinimize = WindowState;
                }
                UpdateMaximizedState();
            };

            // Triple-click selects all the text (WPF text boxes only select a word on double-click).
            InputBox.PreviewMouseLeftButtonDown += SelectAllOnTripleClick;
            OutputBox.PreviewMouseLeftButtonDown += SelectAllOnTripleClick;

            trayIcon = new TrayIcon();
            trayIcon.OpenRequested += delegate { ShowFromTray(); };
            trayIcon.SettingsRequested += delegate
            {
                ShowFromTray();
                OpenSettings();
            };
            trayIcon.QuitRequested += delegate { Quit(); };

            Render();
        }

        // ------------------------------------------------------------------ translation

        private async void Translate()
        {
            string text = InputBox.Text;
            CancelPendingRequest();
            errorMessage = null;

            if (text.Trim().Length == 0)
            {
                result = null;
                needsApiKey = false;
                busy = false;
                Render();
                return;
            }

            if (!translator.HasApiKey)
            {
                result = null;
                needsApiKey = true;
                busy = false;
                Render();
                return;
            }

            CancellationTokenSource request = new CancellationTokenSource();
            pendingRequest = request;
            needsApiKey = false;
            busy = true;
            Render();

            TranslationResult outcome;
            try
            {
                outcome = await translator.TranslateAsync(text, targetLanguage, request.Token);
            }
            catch (OperationCanceledException)
            {
                return; // a newer request (or Clear) took over; it owns the UI state now
            }

            if (request != pendingRequest)
            {
                return; // superseded while the response was in flight
            }
            pendingRequest = null;
            request.Dispose();
            busy = false;

            switch (outcome.Status)
            {
                case TranslationStatus.Success:
                    result = outcome.Text;
                    break;
                case TranslationStatus.NeedsApiKey:
                    result = null;
                    needsApiKey = true;
                    break;
                default:
                    result = null;
                    errorMessage = outcome.Text;
                    break;
            }
            Render();
        }

        private void CancelPendingRequest()
        {
            if (pendingRequest != null)
            {
                pendingRequest.Cancel();
                pendingRequest.Dispose();
                pendingRequest = null;
            }
        }

        // ------------------------------------------------------------------ rendering

        /// <summary>Pushes the current state into the controls (DESIGN.md → States and behaviour).</summary>
        private void Render()
        {
            JapaneseButton.IsChecked = targetLanguage == TargetLanguage.Japanese;
            EnglishButton.IsChecked = targetLanguage == TargetLanguage.English;
            VietnameseButton.IsChecked = targetLanguage == TargetLanguage.Vietnamese;

            TargetNameText.Text = targetLanguage.EnglishName;
            CharCount.Text = InputBox.Text.Length.ToString();

            // Status in the output pane header
            if (busy)
            {
                SetStatus(TranslatingText, "TextSubtleBrush");
            }
            else if (errorMessage != null)
            {
                SetStatus(errorMessage, "DangerBrush");
            }
            else if (result != null)
            {
                SetStatus("Done", "TextSubtleBrush");
            }
            else
            {
                SetStatus(string.Empty, "TextSubtleBrush");
            }

            // Output body
            bool showNeedKey = needsApiKey && !busy;
            NeedKeyPanel.Visibility = showNeedKey ? Visibility.Visible : Visibility.Collapsed;
            OutputBox.Visibility = showNeedKey ? Visibility.Collapsed : Visibility.Visible;

            string outputText;
            bool hasResult = result != null && !busy;
            if (busy)
            {
                outputText = TranslatingText;
            }
            else if (hasResult)
            {
                outputText = result;
            }
            else
            {
                outputText = EmptyOutputText;
            }
            if (OutputBox.Text != outputText)
            {
                OutputBox.Text = outputText;
                OutputBox.ScrollToHome();
                AnnounceOutput();
            }
            OutputBox.Foreground = (Brush)FindResource(hasResult ? "TextBrush" : "TextPlaceholderBrush");
            CopyButton.IsEnabled = hasResult;

            // Settings button badge
            bool hasKey = translator.HasApiKey;
            SettingsBadge.Visibility = hasKey ? Visibility.Collapsed : Visibility.Visible;
            AutomationProperties.SetName(SettingsButton, hasKey ? "Settings" : "Settings (API key not set)");
        }

        private void SetStatus(string text, string brushKey)
        {
            StatusText.Text = text;
            StatusText.ToolTip = string.IsNullOrEmpty(text) ? null : text;
            StatusText.Foreground = (Brush)FindResource(brushKey);
        }

        /// <summary>Tells screen readers the output changed (live region).</summary>
        private void AnnounceOutput()
        {
            AutomationPeer peer = UIElementAutomationPeer.FromElement(OutputBox);
            if (peer != null)
            {
                peer.RaiseAutomationEvent(AutomationEvents.LiveRegionChanged);
            }
        }

        // ------------------------------------------------------------------ input pane

        private void InputBox_PreviewKeyDown(object sender, KeyEventArgs e)
        {
            // Enter translates, Shift+Enter inserts a new line. While an IME (Japanese, Vietnamese Telex...)
            // is composing, Enter arrives as Key.ImeProcessed, so committing a candidate never translates.
            if (e.Key == Key.Enter && (Keyboard.Modifiers & ModifierKeys.Shift) == 0)
            {
                e.Handled = true;
                Translate();
            }
        }

        private static void SelectAllOnTripleClick(object sender, MouseButtonEventArgs e)
        {
            if (e.ClickCount >= 3)
            {
                TextBox box = (TextBox)sender;
                box.Focus();
                box.SelectAll();
                e.Handled = true; // stop the text box from turning the third click into a caret move
            }
        }

        private void InputBox_TextChanged(object sender, TextChangedEventArgs e)
        {
            CharCount.Text = InputBox.Text.Length.ToString();
        }

        private void ClearButton_Click(object sender, RoutedEventArgs e)
        {
            CancelPendingRequest();
            InputBox.Clear();
            result = null;
            errorMessage = null;
            needsApiKey = false;
            busy = false;
            Render();
            InputBox.Focus();
        }

        // ------------------------------------------------------------------ output pane

        private void CopyButton_Click(object sender, RoutedEventArgs e)
        {
            if (result == null)
            {
                return;
            }
            try
            {
                Clipboard.SetText(result);
            }
            catch (ExternalException)
            {
                // Another app is holding the clipboard open; try once more.
                try { Clipboard.SetText(result); }
                catch (ExternalException) { return; }
            }
            CopyButton.Content = "Copied";
            copyFeedbackTimer.Stop();
            copyFeedbackTimer.Start();
        }

        // ------------------------------------------------------------------ header

        private void LanguageButton_Checked(object sender, RoutedEventArgs e)
        {
            RadioButton button = (RadioButton)sender;
            TargetLanguage chosen = TargetLanguage.FromCode((string)button.Tag);
            if (chosen == targetLanguage)
            {
                return; // Render() re-checking the current button
            }

            targetLanguage = chosen;
            settings.TargetLanguage = chosen.Code;
            settings.Save();

            if (result != null || busy)
            {
                Translate(); // a result is showing (or on its way): translate again into the new language
            }
            else
            {
                Render();
            }
        }

        private void SettingsButton_Click(object sender, RoutedEventArgs e)
        {
            OpenSettings();
        }

        // ------------------------------------------------------------------ settings dialog

        /// <summary>Shows the Settings dialog over the window content.</summary>
        public void OpenSettings()
        {
            if (SettingsOverlay.Visibility == Visibility.Visible)
            {
                return;
            }
            focusBeforeSettings = Keyboard.FocusedElement;
            SettingsPanel.Open(settings, translator);
            SettingsOverlay.Visibility = Visibility.Visible;
            SettingsPanel.FocusKeyBox();
        }

        private void SettingsPanel_Saved(object sender, EventArgs e)
        {
            translator.RefreshKeyState();
            if (translator.HasApiKey)
            {
                needsApiKey = false;
            }
            CloseSettings();
            Render();
        }

        private void SettingsPanel_Cancelled(object sender, EventArgs e)
        {
            CloseSettings();
        }

        private void CloseSettings()
        {
            SettingsOverlay.Visibility = Visibility.Collapsed;

            // Focus goes back where it was (normally the gear). If that control is gone - e.g. the
            // "Open settings" button disappears once a key is saved - fall back to the gear.
            UIElement previous = focusBeforeSettings as UIElement;
            focusBeforeSettings = null;
            if (previous == null || !previous.IsVisible || !previous.Focus())
            {
                SettingsButton.Focus();
            }
        }

        private void TranslateButton_Click(object sender, RoutedEventArgs e)
        {
            Translate();
        }

        // ------------------------------------------------------------------ window chrome

        private void MinimizeButton_Click(object sender, RoutedEventArgs e)
        {
            SystemCommands.MinimizeWindow(this);
        }

        private void MaximizeButton_Click(object sender, RoutedEventArgs e)
        {
            if (WindowState == WindowState.Maximized)
            {
                SystemCommands.RestoreWindow(this);
            }
            else
            {
                SystemCommands.MaximizeWindow(this);
            }
        }

        private void CloseButton_Click(object sender, RoutedEventArgs e)
        {
            Close(); // goes through OnClosing, which hides to the tray
        }

        // ------------------------------------------------------------------ tray

        /// <summary>× , Alt+F4 and the window menu's Close hide the window; the app keeps running in the tray.</summary>
        protected override void OnClosing(CancelEventArgs e)
        {
            if (!quitting)
            {
                e.Cancel = true;
                HideToTray();
            }
            base.OnClosing(e);
        }

        private void HideToTray()
        {
            Hide();
            if (!settings.TrayHintShown)
            {
                trayIcon.ShowNotification("Translator is still running",
                    "Select text in any app and press Ctrl+Alt+J, or click the tray icon. Right-click it and choose Quit to exit.");
                settings.TrayHintShown = true;
                settings.Save();
            }
        }

        /// <summary>Brings the window back from the tray (or from minimized) and puts the cursor in Input.</summary>
        public void ShowFromTray()
        {
            if (quitting)
            {
                return;
            }
            Show();
            if (WindowState == WindowState.Minimized)
            {
                WindowState = stateBeforeMinimize;
            }
            Activate();
            if (SettingsOverlay.Visibility != Visibility.Visible)
            {
                InputBox.Focus();
            }
        }

        // ------------------------------------------------------------------ Ctrl+Alt+J

        /// <summary>
        /// Ctrl+Alt+J: copies the text selected in the app in front, shows the window with that text in Input
        /// and translates it. Pressed while Translator itself is in front, it translates what Input holds.
        /// </summary>
        private async void TranslateSelection()
        {
            if (capturing || quitting)
            {
                return;
            }
            if (NativeMethods.GetForegroundWindow() == new WindowInteropHelper(this).Handle)
            {
                ShowFromTray();
                if (SettingsOverlay.Visibility != Visibility.Visible)
                {
                    Translate();
                }
                return;
            }

            capturing = true;
            string text;
            try
            {
                text = await SelectionCapture.CaptureAsync();
            }
            finally
            {
                capturing = false;
            }
            if (quitting)
            {
                return;
            }

            ShowFromTray();
            if (text == null)
            {
                return; // nothing selected: just open the window, keeping what Input already holds
            }
            if (text.Length > InputBox.MaxLength)
            {
                text = text.Substring(0, InputBox.MaxLength); // MaxLength only limits typing, not code
            }
            InputBox.Text = text;
            InputBox.CaretIndex = text.Length;
            InputBox.ScrollToHome();

            // With Settings open the text waits in Input; it is translated after the dialog closes.
            if (SettingsOverlay.Visibility != Visibility.Visible)
            {
                Translate();
            }
        }

        /// <summary>Really exits: tray menu Quit, or Windows signing out / shutting down.</summary>
        public void Quit()
        {
            if (quitting)
            {
                return;
            }
            quitting = true;
            CancelPendingRequest();
            if (hotkeyRegistered)
            {
                NativeMethods.UnregisterHotKey(new WindowInteropHelper(this).Handle, HotkeyId);
                hotkeyRegistered = false;
            }
            if (trayIcon != null)
            {
                trayIcon.Dispose();
                trayIcon = null;
            }
            Close();
            Application.Current.Shutdown();
        }

        protected override void OnSourceInitialized(EventArgs e)
        {
            base.OnSourceInitialized(e);
            HwndSource source = (HwndSource)PresentationSource.FromVisual(this);
            source.AddHook(WindowMessageHook);

            // The window handle lives until Quit (hiding to the tray keeps it), so the shortcut works while hidden.
            hotkeyRegistered = NativeMethods.RegisterHotKey(source.Handle, HotkeyId,
                NativeMethods.MOD_CONTROL | NativeMethods.MOD_ALT | NativeMethods.MOD_NOREPEAT, HotkeyKey);
            HotkeyHint.Visibility = hotkeyRegistered ? Visibility.Visible : Visibility.Collapsed;
            if (!hotkeyRegistered)
            {
                trayIcon.ShowNotification("Ctrl+Alt+J is not available",
                    "Another app is already using Ctrl+Alt+J, so translating selected text with it is off. " +
                    "Close that app and restart Translator to use it.");
            }
        }

        private IntPtr WindowMessageHook(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
        {
            if (msg == NativeMethods.WM_HOTKEY && wParam.ToInt32() == HotkeyId)
            {
                handled = true;
                TranslateSelection();
                return IntPtr.Zero;
            }
            if (msg == NativeMethods.WM_GETMINMAXINFO)
            {
                // Not marked handled: WPF still applies MinWidth/MinHeight to the same structure afterwards.
                NativeMethods.FitMaximizedToWorkArea(hwnd, lParam);
            }
            return IntPtr.Zero;
        }

        private void UpdateMaximizedState()
        {
            bool maximized = WindowState == WindowState.Maximized;
            RootBorder.BorderThickness = maximized ? new Thickness(0) : new Thickness(1);

            MaximizeButton.Content = maximized ? "" : "";
            string name = maximized ? "Restore" : "Maximize";
            MaximizeButton.ToolTip = name;
            AutomationProperties.SetName(MaximizeButton, name);
        }

        /// <summary>Stacks the panes and wraps the header on narrow windows.</summary>
        private void UpdateLayoutMode()
        {
            double width = ActualWidth;
            bool stacked = width < StackPanesBelowWidth;
            bool wrapHeader = width < WrapHeaderBelowWidth;

            PaneColumn0.Width = new GridLength(1, GridUnitType.Star);
            PaneColumn1.Width = new GridLength(stacked ? 0 : 16);
            PaneColumn2.Width = stacked ? new GridLength(0) : new GridLength(1, GridUnitType.Star);
            PaneRow0.Height = new GridLength(1, GridUnitType.Star);
            PaneRow1.Height = new GridLength(stacked ? 16 : 0);
            PaneRow2.Height = stacked ? new GridLength(1, GridUnitType.Star) : new GridLength(0);
            Grid.SetRow(OutputPane, stacked ? 2 : 0);
            Grid.SetColumn(OutputPane, stacked ? 0 : 2);

            Grid.SetRow(LanguagePicker, wrapHeader ? 1 : 0);
            Grid.SetColumn(LanguagePicker, wrapHeader ? 0 : 1);
            Grid.SetColumnSpan(LanguagePicker, wrapHeader ? 2 : 1);
            LanguagePicker.HorizontalAlignment = wrapHeader ? HorizontalAlignment.Left : HorizontalAlignment.Right;
            LanguagePicker.Margin = new Thickness(0, wrapHeader ? 12 : 0, 0, 0);

            double minHeight = stacked ? MinContentHeightStacked : MinContentHeightSideBySide;
            if (wrapHeader)
            {
                minHeight += HeaderWrapExtraHeight;
            }
            ContentHost.MinHeight = minHeight;
        }
    }
}
