using System;
using System.IO;
using System.Security.Cryptography;
using System.Text;

namespace PrintAndScan4Ukraine.Data
{
    /// <summary>
    /// Stores the per-device secret and the current short-lived session token.
    /// Values are protected with Windows DPAPI; the plaintext never touches disk.
    /// </summary>
    public interface IDeviceIdentityService
    {
        string GetOrCreateDeviceSecret();
        void SaveSession(string token, DateTimeOffset expires);
        (string? Token, DateTimeOffset? Expires) LoadSession();
        void ClearSession();
    }

    public sealed class DeviceIdentityService : IDeviceIdentityService
    {
        private static readonly byte[] Entropy = Encoding.UTF8.GetBytes("PrintAndScan4Ukraine.device.v1");
        private readonly object _gate = new();
        private readonly string _directory;
        private readonly DataProtectionScope _scope;
        private readonly string _devicePath;
        private readonly string _sessionPath;

        public DeviceIdentityService(string? directory = null, DataProtectionScope? scope = null)
        {
            if (directory != null)
            {
                _directory = directory;
                _scope = scope ?? DataProtectionScope.CurrentUser;
            }
            else
            {
                try
                {
                    _directory = Path.Combine(
                        Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData),
                        "PrintAndScan4Ukraine");
                    Directory.CreateDirectory(_directory);
                    _scope = DataProtectionScope.LocalMachine;
                }
                catch
                {
                    // Fall back to a per-user location if ProgramData is not writable.
                    _directory = Path.Combine(
                        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
                        "PrintAndScan4Ukraine");
                    Directory.CreateDirectory(_directory);
                    _scope = DataProtectionScope.CurrentUser;
                }
            }

            _devicePath = Path.Combine(_directory, "device.key");
            _sessionPath = Path.Combine(_directory, "session.dat");
        }

        public string GetOrCreateDeviceSecret()
        {
            lock (_gate)
            {
                var existing = ReadProtected(_devicePath);
                if (!string.IsNullOrWhiteSpace(existing))
                    return existing;

                var secret = Convert.ToBase64String(RandomNumberGenerator.GetBytes(32));
                WriteProtected(_devicePath, secret);
                return secret;
            }
        }

        public void SaveSession(string token, DateTimeOffset expires)
        {
            if (string.IsNullOrWhiteSpace(token)) return;

            lock (_gate)
            {
                WriteProtected(_sessionPath, $"{token}\n{expires:o}");
            }
        }

        public (string? Token, DateTimeOffset? Expires) LoadSession()
        {
            lock (_gate)
            {
                var contents = ReadProtected(_sessionPath);
                if (string.IsNullOrWhiteSpace(contents)) return (null, null);

                var lines = contents.Split('\n', StringSplitOptions.RemoveEmptyEntries);
                if (lines.Length != 2) return (null, null);

                return DateTimeOffset.TryParse(lines[1], out var expires)
                    ? (lines[0], expires)
                    : (null, null);
            }
        }

        public void ClearSession()
        {
            lock (_gate)
            {
                TryDelete(_sessionPath);
            }
        }

        private string? ReadProtected(string path)
        {
            try
            {
                if (!File.Exists(path)) return null;
                var protectedBytes = Convert.FromBase64String(File.ReadAllText(path));
                var plain = ProtectedData.Unprotect(protectedBytes, Entropy, _scope);
                return Encoding.UTF8.GetString(plain);
            }
            catch
            {
                return null;
            }
        }

        private void WriteProtected(string path, string value)
        {
            var protectedBytes = ProtectedData.Protect(Encoding.UTF8.GetBytes(value), Entropy, _scope);
            var json = Convert.ToBase64String(protectedBytes);
            Directory.CreateDirectory(_directory);

            var temp = path + ".tmp";
            File.WriteAllText(temp, json);
            if (File.Exists(path))
                File.Replace(temp, path, path + ".bak");
            else
                File.Move(temp, path);
        }

        private static void TryDelete(string path)
        {
            try
            {
                if (File.Exists(path)) File.Delete(path);
            }
            catch
            {
                // Best effort: a stale session file is harmless, it will be replaced.
            }
        }
    }
}
