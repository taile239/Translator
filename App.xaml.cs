using System;
using System.Threading;
using System.Windows;
using Translator.Core;

namespace Translator
{
    /// <summary>
    /// Starts the app. Only one copy runs per Windows session: starting the exe again brings the running
    /// copy to the front (also from the tray) and the new copy exits.
    /// </summary>
    public partial class App : Application
    {
        private const string InstanceName = @"Local\Translator-5f0c9d2e-single-instance";
        private const string ShowSignalName = @"Local\Translator-5f0c9d2e-show-window";

        private Mutex instanceMutex;
        private EventWaitHandle showSignal;

        protected override void OnStartup(StartupEventArgs e)
        {
            base.OnStartup(e);

            // Opens the event if the other copy already created it, otherwise creates it.
            // A test-mode copy (TRANSLATOR_TEST_ENDPOINT set) counts as a separate app, so it can run next to the normal one.
            string suffix = TranslationService.ActiveTestEndpoint != null ? "-test" : "";
            showSignal = new EventWaitHandle(false, EventResetMode.AutoReset, ShowSignalName + suffix);

            bool firstInstance;
            instanceMutex = new Mutex(true, InstanceName + suffix, out firstInstance);
            if (!firstInstance)
            {
                // We were just started by the user, so we may hand over the right to take the foreground.
                NativeMethods.AllowSetForegroundWindow(NativeMethods.ASFW_ANY);
                showSignal.Set();
                instanceMutex.Dispose();
                instanceMutex = null;
                Shutdown();
                return;
            }

            // The window hides to the tray instead of closing, so the app ends only via Quit (or sign-out).
            ShutdownMode = ShutdownMode.OnExplicitShutdown;

            MainWindow window = new MainWindow();
            MainWindow = window;
            window.Show();

            Thread listener = new Thread(delegate()
            {
                while (showSignal.WaitOne())
                {
                    Dispatcher.BeginInvoke(new Action(window.ShowFromTray));
                }
            });
            listener.IsBackground = true;
            listener.Name = "Second-instance listener";
            listener.Start();
        }

        protected override void OnSessionEnding(SessionEndingCancelEventArgs e)
        {
            // Signing out or shutting down: really close instead of hiding to the tray.
            MainWindow window = MainWindow as MainWindow;
            if (window != null)
            {
                window.Quit();
            }
            base.OnSessionEnding(e);
        }

        protected override void OnExit(ExitEventArgs e)
        {
            if (instanceMutex != null)
            {
                instanceMutex.ReleaseMutex();
                instanceMutex.Dispose();
            }
            base.OnExit(e);
        }
    }
}
