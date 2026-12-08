using System.Text;
using MediaBrowser.Common.Configuration;
using Microsoft.Extensions.Logging;

namespace Jellyfin.Plugin.MediaBarPlus.Services
{
    public enum SeerrApiKeyStatus
    {
        Absent,
        Present,
        Unreadable,
    }

    public readonly record struct SeerrApiKeySnapshot(SeerrApiKeyStatus Status, string? Key)
    {
        public bool HasKey => Status == SeerrApiKeyStatus.Present;

        public override string ToString()
        {
            return $"SeerrApiKeySnapshot {{ Status = {Status}, HasKey = {HasKey} }}";
        }
    }

    public interface ISeerrApiKeyStore
    {
        SeerrApiKeySnapshot Read();

        void SetKey(string key);

        void Clear();
    }

    public sealed class SeerrApiKeyStore : ISeerrApiKeyStore
    {
        public const int MaxKeyLength = 512;

        public const int MaxKeyBytes = 2048;

        private const string FileName = "seerr-api-key";

        private static readonly object StoreLock = new object();

        private static readonly UTF8Encoding StrictUtf8 = new UTF8Encoding(
            encoderShouldEmitUTF8Identifier: false,
            throwOnInvalidBytes: true);

        private readonly string _directory;

        private readonly string _path;

        private readonly ILogger<SeerrApiKeyStore> _logger;

        private int _unreadableLogged;

        private int _modeWarningLogged;

        public SeerrApiKeyStore(IApplicationPaths applicationPaths, ILogger<SeerrApiKeyStore> logger)
        {
            ArgumentNullException.ThrowIfNull(applicationPaths);
            ArgumentNullException.ThrowIfNull(logger);

            _directory = Path.Combine(applicationPaths.DataPath, "MediaBarPlus");
            _path = Path.Combine(_directory, FileName);
            _logger = logger;
        }

        public SeerrApiKeySnapshot Read()
        {
            lock (StoreLock)
            {
                return ReadLocked();
            }
        }

        public void SetKey(string key)
        {
            ArgumentNullException.ThrowIfNull(key);

            if (key.Any(char.IsControl))
            {
                throw new ArgumentException(
                    "The Seerr API key contains invalid characters.",
                    nameof(key));
            }

            string trimmed = key.Trim();
            if (trimmed.Length == 0)
            {
                Clear();
                return;
            }

            if (trimmed.Length > MaxKeyLength)
            {
                throw new ArgumentException(
                    "The Seerr API key is too long.",
                    nameof(key));
            }

            lock (StoreLock)
            {
                Directory.CreateDirectory(_directory);
                DeleteTemporaryFilesLocked();

                string temporary = Path.Combine(
                    _directory,
                    $"{FileName}.{Guid.NewGuid():N}.tmp");

                try
                {
                    using (FileStream stream = CreateTemporaryFile(temporary))
                    {
                        EnsureRestrictedMode(temporary);

                        byte[] bytes = Encoding.UTF8.GetBytes(trimmed);
                        stream.Write(bytes, 0, bytes.Length);
                        stream.Flush(flushToDisk: true);
                    }

                    File.Move(temporary, _path, overwrite: true);
                    EnsureRestrictedMode(_path);
                }
                finally
                {
                    TryDelete(temporary);
                }
            }
        }

        public void Clear()
        {
            lock (StoreLock)
            {
                if (Directory.Exists(_directory))
                {
                    File.Delete(_path);
                    DeleteTemporaryFilesLocked();
                }
            }
        }

        private SeerrApiKeySnapshot ReadLocked()
        {
            try
            {
                using var stream = new FileStream(
                    _path,
                    FileMode.Open,
                    FileAccess.Read,
                    FileShare.ReadWrite | FileShare.Delete);

                byte[] buffer = new byte[MaxKeyBytes + 1];
                int read = 0;
                while (read < buffer.Length)
                {
                    int chunk = stream.Read(buffer, read, buffer.Length - read);
                    if (chunk == 0)
                    {
                        break;
                    }

                    read += chunk;
                }

                if (read > MaxKeyBytes)
                {
                    WarnUnreadable();
                    return new SeerrApiKeySnapshot(SeerrApiKeyStatus.Unreadable, null);
                }

                int offset = 0;
                if (read >= 3 &&
                    buffer[0] == 0xEF &&
                    buffer[1] == 0xBB &&
                    buffer[2] == 0xBF)
                {
                    offset = 3;
                }

                string content;
                try
                {
                    content = StrictUtf8.GetString(buffer, offset, read - offset);
                }
                catch (DecoderFallbackException)
                {
                    WarnUnreadable();
                    return new SeerrApiKeySnapshot(SeerrApiKeyStatus.Unreadable, null);
                }

                string trimmed = content.Trim();
                if (trimmed.Length == 0)
                {
                    return new SeerrApiKeySnapshot(SeerrApiKeyStatus.Absent, null);
                }

                if (trimmed.Length > MaxKeyLength || trimmed.Any(char.IsControl))
                {
                    WarnUnreadable();
                    return new SeerrApiKeySnapshot(SeerrApiKeyStatus.Unreadable, null);
                }

                return new SeerrApiKeySnapshot(SeerrApiKeyStatus.Present, trimmed);
            }
            catch (FileNotFoundException)
            {
                return new SeerrApiKeySnapshot(SeerrApiKeyStatus.Absent, null);
            }
            catch (DirectoryNotFoundException)
            {
                return new SeerrApiKeySnapshot(SeerrApiKeyStatus.Absent, null);
            }
            catch (IOException)
            {
                WarnUnreadable();
                return new SeerrApiKeySnapshot(SeerrApiKeyStatus.Unreadable, null);
            }
            catch (UnauthorizedAccessException)
            {
                WarnUnreadable();
                return new SeerrApiKeySnapshot(SeerrApiKeyStatus.Unreadable, null);
            }
        }

        private FileStream CreateTemporaryFile(string path)
        {
            if (OperatingSystem.IsWindows())
            {
                return new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.None);
            }

            try
            {
                return new FileStream(
                    path,
                    new FileStreamOptions
                    {
                        Mode = FileMode.CreateNew,
                        Access = FileAccess.Write,
                        Share = FileShare.None,
                        UnixCreateMode = UnixFileMode.UserRead | UnixFileMode.UserWrite,
                    });
            }
            catch (PlatformNotSupportedException)
            {
                return new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.None);
            }
            catch (ArgumentException)
            {
                return new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.None);
            }
        }

        private void EnsureRestrictedMode(string path)
        {
            if (OperatingSystem.IsWindows())
            {
                return;
            }

            try
            {
                UnixFileMode expected = UnixFileMode.UserRead | UnixFileMode.UserWrite;
                if (File.GetUnixFileMode(path) == expected)
                {
                    return;
                }

                File.SetUnixFileMode(path, expected);
                if (File.GetUnixFileMode(path) != expected)
                {
                    WarnMode();
                }
            }
            catch (IOException)
            {
                WarnMode();
            }
            catch (UnauthorizedAccessException)
            {
                WarnMode();
            }
            catch (PlatformNotSupportedException)
            {
                WarnMode();
            }
        }

        private void DeleteTemporaryFilesLocked()
        {
            if (!Directory.Exists(_directory))
            {
                return;
            }

            foreach (string temporary in Directory.EnumerateFiles(
                _directory,
                $"{FileName}.*.tmp"))
            {
                TryDelete(temporary);
            }
        }

        private static void TryDelete(string path)
        {
            try
            {
                if (File.Exists(path))
                {
                    File.Delete(path);
                }
            }
            catch (IOException)
            {
            }
            catch (UnauthorizedAccessException)
            {
            }
        }

        private void WarnUnreadable()
        {
            if (Interlocked.Exchange(ref _unreadableLogged, 1) == 0)
            {
                _logger.LogWarning(
                    "Media Bar Plus: could not read the Seerr API key file.");
            }
        }

        private void WarnMode()
        {
            if (Interlocked.Exchange(ref _modeWarningLogged, 1) == 0)
            {
                _logger.LogWarning(
                    "Media Bar Plus: could not restrict the Seerr API key file permissions.");
            }
        }
    }
}
