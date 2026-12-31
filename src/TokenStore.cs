using System;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using Microsoft.Win32;

namespace AnimeRenamer
{
    // Only the app-specific override is writable. Existing user settings stay read-only.
    internal sealed class TokenStore
    {
        readonly string path;
        readonly Func<string> fallback;
        internal static readonly TokenStore Current = new TokenStore(
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                         "AnimeRenamer", "tmdb.dat"), ReadEnvironment);

        internal TokenStore(string file, Func<string> environment)
        {
            path = file;
            fallback = environment;
        }

        static string ReadEnvironment()
        {
            const string key = "TMDB_READ_ACCESS_TOKEN";
            string value = Environment.GetEnvironmentVariable(key);
            if (string.IsNullOrWhiteSpace(value))
                using (var env = Registry.CurrentUser.OpenSubKey("Environment", false))
                    if (env != null) value = env.GetValue(key) as string;
            return (value ?? "").Trim();
        }

        internal bool HasOverride { get { return File.Exists(path); } }

        internal string Read()
        {
            if (!HasOverride) return fallback();
            try {
                byte[] plain = ProtectedData.Unprotect(File.ReadAllBytes(path), null, DataProtectionScope.CurrentUser);
                try { return Encoding.UTF8.GetString(plain); }
                finally { Array.Clear(plain, 0, plain.Length); }
            } catch (Exception) {
                throw new IOException("无法读取已保存的 TMDB 令牌。请在令牌设置中重新保存或移除。");
            }
        }

        internal static string Normalize(string input)
        {
            string token = (input ?? "").Trim();
            if (token.StartsWith("Bearer ", StringComparison.OrdinalIgnoreCase))
                token = token.Substring(7).Trim();
            if (token.Length == 0 || token.Length > 4096 ||
                !System.Text.RegularExpressions.Regex.IsMatch(token, @"\A[A-Za-z0-9._~+/-]+=*\z"))
                throw new IOException("请输入完整的 API 读访问令牌，请勿包含引号、空格或换行。");
            return token;
        }

        internal void ValidateAndSave(string input, Action<string> validate)
        {
            string value = Normalize(input);
            validate(value);
            byte[] plain = Encoding.UTF8.GetBytes(value);
            string temp = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
            try {
                byte[] encrypted = ProtectedData.Protect(plain, null, DataProtectionScope.CurrentUser);
                Directory.CreateDirectory(Path.GetDirectoryName(path));
                using (var stream = new FileStream(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                    stream.Write(encrypted, 0, encrypted.Length);
                if (HasOverride) File.Replace(temp, path, null);
                else File.Move(temp, path);
            } finally {
                Array.Clear(plain, 0, plain.Length);
                if (File.Exists(temp)) File.Delete(temp);
            }
        }

        internal void Remove() { File.Delete(path); }
    }
}
