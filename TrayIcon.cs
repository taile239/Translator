using System;
using System.Drawing;
using Forms = System.Windows.Forms;

namespace Translator
{
    /// <summary>
    /// Notification-area (tray) icon with its menu: Open Translator · Settings… · Quit.
    /// Uses the WinForms NotifyIcon, which ships with .NET Framework.
    /// </summary>
    internal sealed class TrayIcon : IDisposable
    {
        private const string ToolTipText = "Translator (Ctrl+Alt+J)";

        private readonly Forms.NotifyIcon notifyIcon;
        private readonly Icon icon;

        public TrayIcon()
        {
            // Pick the icon size Windows uses for the notification area at the current DPI (16, 20, 24...).
            using (System.IO.Stream stream = System.Windows.Application.GetResourceStream(
                new Uri("pack://application:,,,/Translator.ico")).Stream)
            {
                icon = new Icon(stream, Forms.SystemInformation.SmallIconSize);
            }

            Forms.ContextMenuStrip menu = new Forms.ContextMenuStrip();
            Forms.ToolStripMenuItem open = new Forms.ToolStripMenuItem("Open Translator", null, delegate { Raise(OpenRequested); });
            open.Font = new Font(open.Font, FontStyle.Bold); // default action, as on a double-click
            menu.Items.Add(open);
            menu.Items.Add(new Forms.ToolStripMenuItem("Settings…", null, delegate { Raise(SettingsRequested); }));
            menu.Items.Add(new Forms.ToolStripSeparator());
            menu.Items.Add(new Forms.ToolStripMenuItem("Quit", null, delegate { Raise(QuitRequested); }));

            notifyIcon = new Forms.NotifyIcon();
            notifyIcon.Icon = icon;
            notifyIcon.Text = ToolTipText;
            notifyIcon.ContextMenuStrip = menu;
            notifyIcon.MouseClick += delegate(object sender, Forms.MouseEventArgs e)
            {
                if (e.Button == Forms.MouseButtons.Left)
                {
                    Raise(OpenRequested);
                }
            };
            notifyIcon.Visible = true;
        }

        /// <summary>Left-click on the icon, or "Open Translator".</summary>
        public event EventHandler OpenRequested;

        public event EventHandler SettingsRequested;

        public event EventHandler QuitRequested;

        /// <summary>Shows a Windows notification next to the tray icon.</summary>
        public void ShowNotification(string title, string text)
        {
            notifyIcon.ShowBalloonTip(5000, title, text, Forms.ToolTipIcon.Info);
        }

        /// <summary>Removes the icon right away (otherwise it lingers until the mouse passes over it).</summary>
        public void Dispose()
        {
            notifyIcon.Visible = false;
            if (notifyIcon.ContextMenuStrip != null)
            {
                notifyIcon.ContextMenuStrip.Dispose();
            }
            notifyIcon.Dispose();
            icon.Dispose();
        }

        private void Raise(EventHandler handler)
        {
            if (handler != null)
            {
                handler(this, EventArgs.Empty);
            }
        }
    }
}
