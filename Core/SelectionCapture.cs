using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using System.Windows;

namespace Translator.Core
{
    /// <summary>
    /// Reads the text selected in another app: sends it Ctrl+C, reads the clipboard, then puts back
    /// what the clipboard held before. Runs on the UI thread (the clipboard needs an STA thread);
    /// the waits are awaited, so the window stays responsive.
    /// </summary>
    internal static class SelectionCapture
    {
        private const int KeyReleaseTimeoutMs = 1500;
        private const int CopyTimeoutMs = 1000;
        private const int PollMs = 15;

        /// <summary>
        /// Returns the selected text of the app in front, or null when nothing was copied
        /// (no selection, or an app that ignores Ctrl+C, e.g. one running as administrator).
        /// </summary>
        public static async Task<string> CaptureAsync()
        {
            // The user is still holding Ctrl+Alt+J. Sending Ctrl+C now would arrive as Ctrl+Alt+C.
            await WaitForKeysReleasedAsync();

            ClipboardSnapshot saved = ClipboardSnapshot.Take();
            uint before = GetClipboardSequenceNumber();

            SendCtrlC();

            bool copied = false;
            for (int waited = 0; waited < CopyTimeoutMs; waited += PollMs)
            {
                await Task.Delay(PollMs);
                if (GetClipboardSequenceNumber() != before)
                {
                    copied = true;
                    break;
                }
            }
            if (!copied)
            {
                return null; // clipboard untouched, nothing to restore
            }

            await Task.Delay(30); // let the other app finish writing all its formats
            string text = null;
            try
            {
                text = Retry(delegate { return Clipboard.ContainsText() ? Clipboard.GetText() : null; });
            }
            catch (Exception)
            {
                // Clipboard stayed locked by another app; treat as nothing copied.
            }

            saved.Restore();

            if (text == null)
            {
                return null;
            }
            text = text.TrimEnd('\r', '\n'); // Excel adds a line break after the copied cells
            return text.Trim().Length == 0 ? null : text;
        }

        private static async Task WaitForKeysReleasedAsync()
        {
            int[] keys = { VK_CONTROL, VK_MENU, VK_SHIFT, VK_LWIN, VK_RWIN, VK_J };
            for (int waited = 0; waited < KeyReleaseTimeoutMs; waited += PollMs)
            {
                bool anyDown = false;
                foreach (int key in keys)
                {
                    if ((GetAsyncKeyState(key) & 0x8000) != 0)
                    {
                        anyDown = true;
                        break;
                    }
                }
                if (!anyDown)
                {
                    return;
                }
                await Task.Delay(PollMs);
            }
        }

        private static void SendCtrlC()
        {
            INPUT[] inputs =
            {
                Key(VK_CONTROL, false), Key(VK_C, false), Key(VK_C, true), Key(VK_CONTROL, true)
            };
            SendInput((uint)inputs.Length, inputs, Marshal.SizeOf(typeof(INPUT)));
        }

        private static INPUT Key(int vk, bool up)
        {
            INPUT input = new INPUT();
            input.type = INPUT_KEYBOARD;
            input.u.ki.wVk = (ushort)vk;
            input.u.ki.dwFlags = up ? KEYEVENTF_KEYUP : 0;
            return input;
        }

        /// <summary>The clipboard can be briefly locked by the app that just wrote to it.</summary>
        private static T Retry<T>(Func<T> action)
        {
            for (int attempt = 1; ; attempt++)
            {
                try
                {
                    return action();
                }
                catch (COMException)
                {
                    if (attempt >= 10)
                    {
                        throw;
                    }
                    System.Threading.Thread.Sleep(20);
                }
            }
        }

        /// <summary>A copy of every clipboard format that can be read, so it can be put back afterwards.</summary>
        private sealed class ClipboardSnapshot
        {
            private DataObject data;   // null: clipboard was empty (or unreadable)
            private bool readable;

            public static ClipboardSnapshot Take()
            {
                ClipboardSnapshot snapshot = new ClipboardSnapshot();
                try
                {
                    IDataObject current = Retry(delegate { return Clipboard.GetDataObject(); });
                    snapshot.readable = true;
                    if (current == null)
                    {
                        return snapshot;
                    }
                    List<KeyValuePair<string, object>> formats = new List<KeyValuePair<string, object>>();
                    foreach (string format in current.GetFormats(false))
                    {
                        try
                        {
                            object value = current.GetData(format, false);
                            if (value != null)
                            {
                                formats.Add(new KeyValuePair<string, object>(format, value));
                            }
                        }
                        catch (Exception)
                        {
                            // Some formats (app-private or handle-based) cannot be copied; skip them.
                        }
                    }
                    if (formats.Count > 0)
                    {
                        snapshot.data = new DataObject();
                        foreach (KeyValuePair<string, object> format in formats)
                        {
                            snapshot.data.SetData(format.Key, format.Value, false);
                        }
                    }
                }
                catch (Exception)
                {
                    snapshot.readable = false; // couldn't read it: leave the copied text on the clipboard
                }
                return snapshot;
            }

            public void Restore()
            {
                if (!readable)
                {
                    return;
                }
                try
                {
                    if (data == null)
                    {
                        Retry(delegate { Clipboard.Clear(); return true; });
                    }
                    else
                    {
                        Retry(delegate { Clipboard.SetDataObject(data, true); return true; });
                    }
                }
                catch (Exception)
                {
                    // Best effort: the copied text simply stays on the clipboard.
                }
            }
        }

        // ------------------------------------------------------------------ Win32

        private const int VK_SHIFT = 0x10, VK_CONTROL = 0x11, VK_MENU = 0x12, VK_LWIN = 0x5B, VK_RWIN = 0x5C;
        private const int VK_C = 0x43, VK_J = 0x4A;
        private const uint INPUT_KEYBOARD = 1, KEYEVENTF_KEYUP = 0x0002;

        [StructLayout(LayoutKind.Sequential)]
        private struct INPUT
        {
            public uint type;
            public InputUnion u;
        }

        // Includes MOUSEINPUT so the struct has the size Windows expects (40 bytes on 64-bit).
        [StructLayout(LayoutKind.Explicit)]
        private struct InputUnion
        {
            [FieldOffset(0)] public MOUSEINPUT mi;
            [FieldOffset(0)] public KEYBDINPUT ki;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct MOUSEINPUT
        {
            public int dx, dy;
            public uint mouseData, dwFlags, time;
            public IntPtr dwExtraInfo;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct KEYBDINPUT
        {
            public ushort wVk, wScan;
            public uint dwFlags, time;
            public IntPtr dwExtraInfo;
        }

        [DllImport("user32.dll", SetLastError = true)]
        private static extern uint SendInput(uint count, INPUT[] inputs, int size);

        [DllImport("user32.dll")]
        private static extern short GetAsyncKeyState(int key);

        [DllImport("user32.dll")]
        private static extern uint GetClipboardSequenceNumber();
    }
}
