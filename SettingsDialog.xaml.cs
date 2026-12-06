using System;
using System.ComponentModel;
using System.Threading;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using Translator.Core;

namespace Translator
{
    /// <summary>
    /// Settings dialog (DESIGN.md → SettingsDialog), shown over the main window content.
    /// Opening loads the saved provider and its key (hidden); Cancel or Esc discards edits;
    /// Save writes the key to Credential Manager and the provider to settings.json.
    /// </summary>
    public partial class SettingsDialog : UserControl
    {
        private AppSettings settings;
        private TranslationService translator;
        private bool keyVisible;
        private CancellationTokenSource pendingTest;

        public SettingsDialog()
        {
            InitializeComponent();
            ProviderBox.ItemsSource = AiProvider.All;
        }

        /// <summary>Raised after the settings were saved.</summary>
        public event EventHandler Saved;

        /// <summary>Raised when the user cancels (Cancel button or Esc).</summary>
        public event EventHandler Cancelled;

        private AiProvider SelectedProvider
        {
            get { return (AiProvider)ProviderBox.SelectedItem ?? AiProvider.Default; }
        }

        private string CurrentKey
        {
            get { return keyVisible ? KeyTextBox.Text : KeyPasswordBox.Password; }
        }

        private Control ActiveKeyBox
        {
            get { return keyVisible ? (Control)KeyTextBox : KeyPasswordBox; }
        }

        /// <summary>Copies the saved values into the form. Call before showing the dialog.</summary>
        public void Open(AppSettings appSettings, TranslationService translationService)
        {
            settings = appSettings;
            translator = translationService;
            AiProvider provider = AiProvider.FromId(settings.Provider);
            if (ProviderBox.SelectedItem == provider)
            {
                LoadSavedKey(provider);
            }
            else
            {
                ProviderBox.SelectedItem = provider; // SelectionChanged loads the key
            }
        }

        /// <summary>Moves keyboard focus to the key box once the dialog is on screen.</summary>
        public void FocusKeyBox()
        {
            Dispatcher.BeginInvoke(DispatcherPriority.Input, new Action(delegate
            {
                Control box = ActiveKeyBox;
                box.Focus();
                Keyboard.Focus(box);
            }));
        }

        // ------------------------------------------------------------------ form

        private void LoadSavedKey(AiProvider provider)
        {
            SetKeyVisible(false); // hidden every time the dialog opens or the provider changes
            KeyPasswordBox.Password = ApiKeyStore.Read(provider.Id) ?? string.Empty;
            KeyPlaceholder.Text = provider.KeyPlaceholder;
            UpdatePlaceholder();
            SetStatus(null, StatusKind.Neutral);
        }

        private void ProviderBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (settings != null)
            {
                // Each provider has its own saved key; show the one for the newly picked provider.
                LoadSavedKey(SelectedProvider);
            }
        }

        private void Key_Changed(object sender, RoutedEventArgs e)
        {
            UpdatePlaceholder();
            CancelTest();
            SetStatus(null, StatusKind.Neutral);
        }

        // ------------------------------------------------------------------ test connection

        private async void TestButton_Click(object sender, RoutedEventArgs e)
        {
            string key = CurrentKey.Trim();
            if (key.Length == 0)
            {
                SetStatus("Enter an API key first", StatusKind.Error);
                return;
            }

            CancelTest();
            CancellationTokenSource test = new CancellationTokenSource();
            pendingTest = test;
            TestButton.IsEnabled = false;
            SetStatus("Checking…", StatusKind.Neutral);

            string error;
            try
            {
                error = await translator.TestConnectionAsync(SelectedProvider, key, test.Token);
            }
            catch (OperationCanceledException)
            {
                return; // key edited, provider changed or dialog closed meanwhile
            }
            finally
            {
                if (test == pendingTest)
                {
                    TestButton.IsEnabled = true;
                }
            }

            if (test != pendingTest)
            {
                return;
            }
            pendingTest = null;
            test.Dispose();
            if (error == null)
            {
                SetStatus("Connected", StatusKind.Success);
            }
            else
            {
                SetStatus(error, StatusKind.Error);
            }
        }

        private void CancelTest()
        {
            if (pendingTest != null)
            {
                pendingTest.Cancel();
                pendingTest.Dispose();
                pendingTest = null;
                TestButton.IsEnabled = true;
            }
        }

        private void UpdatePlaceholder()
        {
            KeyPlaceholder.Visibility = CurrentKey.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
        }

        private void ShowKeyButton_Click(object sender, RoutedEventArgs e)
        {
            SetKeyVisible(!keyVisible);
            Control box = ActiveKeyBox;
            box.Focus();
            if (keyVisible)
            {
                KeyTextBox.CaretIndex = KeyTextBox.Text.Length;
            }
        }

        /// <summary>Switches between the masked box and the plain-text box. Only one of them holds the key.</summary>
        private void SetKeyVisible(bool visible)
        {
            if (visible == keyVisible)
            {
                return;
            }
            if (visible)
            {
                KeyTextBox.Text = KeyPasswordBox.Password;
                KeyPasswordBox.Clear();
            }
            else
            {
                KeyPasswordBox.Password = KeyTextBox.Text;
                KeyTextBox.Clear();
            }
            keyVisible = visible;
            KeyTextBox.Visibility = visible ? Visibility.Visible : Visibility.Collapsed;
            KeyPasswordBox.Visibility = visible ? Visibility.Collapsed : Visibility.Visible;
            ShowKeyButton.Content = visible ? "Hide" : "Show";
            AutomationProperties.SetName(ShowKeyButton, visible ? "Hide API key" : "Show API key");
            UpdatePlaceholder(); // the swap above briefly empties a box and would leave the hint showing
        }

        private void ClearKeyFields()
        {
            CancelTest();
            SetKeyVisible(false);
            KeyPasswordBox.Clear();
        }

        private enum StatusKind
        {
            Neutral,
            Success,
            Error
        }

        private void SetStatus(string text, StatusKind kind)
        {
            TestStatusText.Text = text ?? string.Empty;
            string brushKey = kind == StatusKind.Error ? "DangerBrush"
                : kind == StatusKind.Success ? "SuccessBrush"
                : "TextSubtleBrush";
            TestStatusText.Foreground = (Brush)FindResource(brushKey);
            if (!string.IsNullOrEmpty(text))
            {
                AutomationPeer peer = UIElementAutomationPeer.FromElement(TestStatusText);
                if (peer != null)
                {
                    peer.RaiseAutomationEvent(AutomationEvents.LiveRegionChanged);
                }
            }
        }

        // ------------------------------------------------------------------ save / cancel

        private void SaveButton_Click(object sender, RoutedEventArgs e)
        {
            Save();
        }

        private void CancelButton_Click(object sender, RoutedEventArgs e)
        {
            Cancel();
        }

        private void Save()
        {
            AiProvider provider = SelectedProvider;
            string key = CurrentKey.Trim(); // pasted keys often carry a trailing space or new line
            try
            {
                if (key.Length == 0)
                {
                    ApiKeyStore.Delete(provider.Id); // an emptied box removes the saved key
                }
                else
                {
                    ApiKeyStore.Save(provider.Id, key);
                }
            }
            catch (ArgumentException ex)
            {
                SetStatus(ex.Message, StatusKind.Error);
                return;
            }
            catch (Win32Exception ex)
            {
                SetStatus("Couldn't save the key: " + ex.Message, StatusKind.Error);
                return;
            }

            settings.Provider = provider.Id;
            settings.Save();
            ClearKeyFields();

            EventHandler handler = Saved;
            if (handler != null)
            {
                handler(this, EventArgs.Empty);
            }
        }

        private void Cancel()
        {
            ClearKeyFields();
            EventHandler handler = Cancelled;
            if (handler != null)
            {
                handler(this, EventArgs.Empty);
            }
        }

        private void Dialog_PreviewKeyDown(object sender, KeyEventArgs e)
        {
            if (e.Key == Key.Escape)
            {
                if (ProviderBox.IsDropDownOpen)
                {
                    return; // first Esc just closes the provider list
                }
                e.Handled = true;
                Cancel();
            }
            else if (e.Key == Key.Enter && (KeyPasswordBox.IsKeyboardFocused || KeyTextBox.IsKeyboardFocused))
            {
                e.Handled = true;
                Save();
            }
        }
    }
}
