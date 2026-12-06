using System;
using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Text;

namespace Translator.Core
{
    /// <summary>
    /// Keeps one API key per provider in Windows Credential Manager (Control Panel → Credential Manager →
    /// Windows Credentials → "Translator/api-key/&lt;provider&gt;"). Windows encrypts it for the signed-in user.
    /// Keys are stored with local-machine persistence, so they never roam to other PCs.
    /// </summary>
    public static class ApiKeyStore
    {
        private const string TargetPrefix = "Translator/api-key/";
        private const string UserName = "api-key";

        private const int CRED_TYPE_GENERIC = 1;
        private const int CRED_PERSIST_LOCAL_MACHINE = 2;
        private const int CRED_MAX_CREDENTIAL_BLOB_SIZE = 5 * 512;
        private const int ERROR_NOT_FOUND = 1168;

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        private struct CREDENTIAL
        {
            public int Flags;
            public int Type;
            public string TargetName;
            public string Comment;
            public System.Runtime.InteropServices.ComTypes.FILETIME LastWritten;
            public int CredentialBlobSize;
            public IntPtr CredentialBlob;
            public int Persist;
            public int AttributeCount;
            public IntPtr Attributes;
            public string TargetAlias;
            public string UserName;
        }

        [DllImport("advapi32.dll", EntryPoint = "CredWriteW", CharSet = CharSet.Unicode, SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool CredWrite(ref CREDENTIAL credential, int flags);

        [DllImport("advapi32.dll", EntryPoint = "CredReadW", CharSet = CharSet.Unicode, SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool CredRead(string target, int type, int flags, out IntPtr credential);

        [DllImport("advapi32.dll", EntryPoint = "CredDeleteW", CharSet = CharSet.Unicode, SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool CredDelete(string target, int type, int flags);

        [DllImport("advapi32.dll")]
        private static extern void CredFree(IntPtr buffer);

        /// <summary>Returns the saved key for the provider, or null if none is saved or it cannot be read.</summary>
        public static string Read(string providerId)
        {
            IntPtr handle;
            if (!CredRead(TargetPrefix + providerId, CRED_TYPE_GENERIC, 0, out handle))
            {
                return null;
            }
            try
            {
                CREDENTIAL credential = (CREDENTIAL)Marshal.PtrToStructure(handle, typeof(CREDENTIAL));
                if (credential.CredentialBlob == IntPtr.Zero || credential.CredentialBlobSize <= 0)
                {
                    return null;
                }
                byte[] bytes = new byte[credential.CredentialBlobSize];
                Marshal.Copy(credential.CredentialBlob, bytes, 0, bytes.Length);
                string key = Encoding.UTF8.GetString(bytes);
                Array.Clear(bytes, 0, bytes.Length);
                return key.Length == 0 ? null : key;
            }
            finally
            {
                CredFree(handle);
            }
        }

        /// <summary>True when a key is saved for the provider.</summary>
        public static bool Exists(string providerId)
        {
            return Read(providerId) != null;
        }

        /// <summary>Saves (or replaces) the provider's key.</summary>
        /// <exception cref="ArgumentException">The key is empty or too long for Credential Manager.</exception>
        /// <exception cref="Win32Exception">Windows refused to store it (for example, blocked by policy).</exception>
        public static void Save(string providerId, string key)
        {
            if (string.IsNullOrEmpty(key))
            {
                throw new ArgumentException("The API key is empty.");
            }
            byte[] bytes = Encoding.UTF8.GetBytes(key);
            if (bytes.Length > CRED_MAX_CREDENTIAL_BLOB_SIZE)
            {
                Array.Clear(bytes, 0, bytes.Length);
                throw new ArgumentException("This key is too long to be a valid API key.");
            }

            IntPtr blob = Marshal.AllocHGlobal(bytes.Length);
            try
            {
                Marshal.Copy(bytes, 0, blob, bytes.Length);
                CREDENTIAL credential = new CREDENTIAL();
                credential.Type = CRED_TYPE_GENERIC;
                credential.TargetName = TargetPrefix + providerId;
                credential.UserName = UserName;
                credential.Comment = "API key used by the Translator app";
                credential.CredentialBlob = blob;
                credential.CredentialBlobSize = bytes.Length;
                credential.Persist = CRED_PERSIST_LOCAL_MACHINE;
                if (!CredWrite(ref credential, 0))
                {
                    throw new Win32Exception(Marshal.GetLastWin32Error());
                }
            }
            finally
            {
                // Wipe the unmanaged and managed copies of the key.
                Marshal.Copy(new byte[bytes.Length], 0, blob, bytes.Length);
                Marshal.FreeHGlobal(blob);
                Array.Clear(bytes, 0, bytes.Length);
            }
        }

        /// <summary>Removes the provider's key. Does nothing if none is saved.</summary>
        /// <exception cref="Win32Exception">Windows refused to delete it.</exception>
        public static void Delete(string providerId)
        {
            if (!CredDelete(TargetPrefix + providerId, CRED_TYPE_GENERIC, 0))
            {
                int error = Marshal.GetLastWin32Error();
                if (error != ERROR_NOT_FOUND)
                {
                    throw new Win32Exception(error);
                }
            }
        }
    }
}
