using System;
using System.Runtime.InteropServices;
using System.Text;

namespace FreefallWin
{
    /// <summary>
    /// Stores API keys securely in Windows Credential Manager (advapi32.dll),
    /// matching macOS Keychain storage. Target name: "Freefall/<ENV_NAME>".
    /// </summary>
    public static class CredentialStore
    {
        private const int CRED_TYPE_GENERIC = 1;
        private const int CRED_PERSIST_LOCAL_MACHINE = 2;

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        private struct CREDENTIAL
        {
            public uint Flags;
            public uint Type;
            public string TargetName;
            public string Comment;
            public System.Runtime.InteropServices.ComTypes.FILETIME LastWritten;
            public uint CredentialBlobSize;
            public IntPtr CredentialBlob;
            public uint Persist;
            public uint AttributeCount;
            public IntPtr Attributes;
            public string TargetAlias;
            public string UserName;
        }

        [DllImport("advapi32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern bool CredWriteW(ref CREDENTIAL userCredential, uint flags);

        [DllImport("advapi32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern bool CredReadW(string target, uint type, uint flags, out IntPtr credentialPtr);

        [DllImport("advapi32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern bool CredDeleteW(string target, uint type, uint flags);

        [DllImport("advapi32.dll")]
        private static extern void CredFree(IntPtr buffer);

        private static string Target(string envName)
        {
            return "Freefall/" + envName;
        }

        public static string Read(string envName)
        {
            IntPtr ptr = IntPtr.Zero;
            try
            {
                if (!CredReadW(Target(envName), CRED_TYPE_GENERIC, 0, out ptr) || ptr == IntPtr.Zero)
                {
                    return null;
                }
                CREDENTIAL cred = (CREDENTIAL)Marshal.PtrToStructure(ptr, typeof(CREDENTIAL));
                if (cred.CredentialBlob == IntPtr.Zero || cred.CredentialBlobSize == 0)
                {
                    return null;
                }
                byte[] bytes = new byte[cred.CredentialBlobSize];
                Marshal.Copy(cred.CredentialBlob, bytes, 0, (int)cred.CredentialBlobSize);
                return Encoding.Unicode.GetString(bytes);
            }
            catch
            {
                return null;
            }
            finally
            {
                if (ptr != IntPtr.Zero) CredFree(ptr);
            }
        }

        public static bool Write(string envName, string secret)
        {
            string clean = (secret ?? "").Trim();
            if (string.IsNullOrEmpty(clean))
            {
                return Delete(envName);
            }
            byte[] blob = Encoding.Unicode.GetBytes(clean);
            IntPtr blobPtr = Marshal.AllocCoTaskMem(blob.Length);
            try
            {
                Marshal.Copy(blob, 0, blobPtr, blob.Length);
                CREDENTIAL cred = new CREDENTIAL
                {
                    Type = CRED_TYPE_GENERIC,
                    TargetName = Target(envName),
                    Comment = "Freefall API key (stored by Freefall for Windows)",
                    CredentialBlobSize = (uint)blob.Length,
                    CredentialBlob = blobPtr,
                    Persist = CRED_PERSIST_LOCAL_MACHINE,
                    UserName = envName
                };
                return CredWriteW(ref cred, 0);
            }
            finally
            {
                for (int i = 0; i < blob.Length; i++) blob[i] = 0;
                Marshal.Copy(blob, 0, blobPtr, blob.Length);
                Marshal.FreeCoTaskMem(blobPtr);
            }
        }

        public static bool Delete(string envName)
        {
            try { return CredDeleteW(Target(envName), CRED_TYPE_GENERIC, 0); }
            catch { return false; }
        }
    }
}
