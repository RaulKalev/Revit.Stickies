using System;
using System.Runtime.InteropServices;
using System.Text;

namespace Stickies.Infrastructure
{
    /// <summary>
    /// The signed-in person's real name, as Windows shows it on the sign-in screen. Asking a domain controller can take
    /// seconds away from the office, so never call this on the UI thread.
    /// </summary>
    public static class WindowsUser
    {
        /// <summary>"Joonas Tamm", or null when Windows has only the user name.</summary>
        public static string RealName()
        {
            try
            {
                return FromSignIn() ?? FromLocalAccount();
            }
            catch (Exception ex)
            {
                AppLog.Warn("Windows did not say the user's name: " + ex.Message);
                return null;
            }
        }

        /// <summary>Domain and Microsoft Entra accounts.</summary>
        private static string FromSignIn()
        {
            const int nameDisplay = 3;
            var size = 256u;
            var name = new StringBuilder((int)size);
            return GetUserNameEx(nameDisplay, name, ref size) != 0 ? NullIfEmpty(name.ToString()) : null;
        }

        /// <summary>Accounts of this computer, also those signed in with a Microsoft account.</summary>
        private static string FromLocalAccount()
        {
            var buffer = IntPtr.Zero;
            try
            {
                if (NetUserGetInfo(null, Environment.UserName, 10, out buffer) != 0 || buffer == IntPtr.Zero) return null;
                return NullIfEmpty(Marshal.PtrToStructure<UserInfo10>(buffer).FullName);
            }
            finally
            {
                if (buffer != IntPtr.Zero) NetApiBufferFree(buffer);
            }
        }

        private static string NullIfEmpty(string s) => string.IsNullOrWhiteSpace(s) ? null : s.Trim();

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        private struct UserInfo10
        {
            [MarshalAs(UnmanagedType.LPWStr)] public string Name;
            [MarshalAs(UnmanagedType.LPWStr)] public string Comment;
            [MarshalAs(UnmanagedType.LPWStr)] public string UserComment;
            [MarshalAs(UnmanagedType.LPWStr)] public string FullName;
        }

        [DllImport("secur32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern byte GetUserNameEx(int nameFormat, StringBuilder userName, ref uint userNameSize);

        [DllImport("netapi32.dll", CharSet = CharSet.Unicode)]
        private static extern int NetUserGetInfo([MarshalAs(UnmanagedType.LPWStr)] string server, [MarshalAs(UnmanagedType.LPWStr)] string user, int level, out IntPtr buffer);

        [DllImport("netapi32.dll")]
        private static extern int NetApiBufferFree(IntPtr buffer);
    }
}
