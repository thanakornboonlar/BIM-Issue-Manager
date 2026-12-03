using System;
using System.IO;
using System.Runtime.Serialization.Json;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using BIMIssueManager.AddIn.Domain;

namespace BIMIssueManager.AddIn.Infrastructure.Auth
{
    /// <summary>
    /// Stores and loads the unified DesktopAuthSession encrypted per-Windows-user via Windows DPAPI.
    /// Shared across Navisworks and Revit on the same Windows account under %LocalAppData%\BIMIssueManager\auth-session.dat.
    /// </summary>
    internal static class DesktopAuthStore
    {
        private static readonly byte[] DpapiEntropy = Encoding.UTF8.GetBytes("BIMIssueManager.UnifiedAuth.v1");
        private static readonly object FileGate = new object();

        internal static string GetDefaultSessionFilePath()
        {
            var localAppData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            if (string.IsNullOrWhiteSpace(localAppData))
            {
                return Path.Combine(Path.GetTempPath(), "BIMIssueManager", "auth-session.dat");
            }

            return Path.Combine(localAppData, "BIMIssueManager", "auth-session.dat");
        }

        public static DesktopAuthSession Load(string customFilePath = null)
        {
            var path = string.IsNullOrWhiteSpace(customFilePath) ? GetDefaultSessionFilePath() : customFilePath;
            lock (FileGate)
            {
                for (var attempt = 0; attempt < 3; attempt++)
                {
                    try
                    {
                        if (!File.Exists(path))
                        {
                            return null;
                        }

                        var protectedBytes = File.ReadAllBytes(path);
                        if (protectedBytes == null || protectedBytes.Length == 0)
                        {
                            return null;
                        }

                        var plainBytes = ProtectedData.Unprotect(protectedBytes, DpapiEntropy, DataProtectionScope.CurrentUser);
                        using (var ms = new MemoryStream(plainBytes))
                        {
                            var serializer = new DataContractJsonSerializer(typeof(DesktopAuthSession));
                            return serializer.ReadObject(ms) as DesktopAuthSession;
                        }
                    }
                    catch (IOException) when (attempt < 2)
                    {
                        Thread.Sleep(25 * (attempt + 1));
                    }
                    catch (Exception)
                    {
                        // Corrupt file, different Windows user DPAPI scope, or unreadable -> fail closed as signed out
                        return null;
                    }
                }

                return null;
            }
        }

        public static void Save(DesktopAuthSession session, string customFilePath = null)
        {
            if (session == null)
            {
                throw new ArgumentNullException(nameof(session));
            }

            var path = string.IsNullOrWhiteSpace(customFilePath) ? GetDefaultSessionFilePath() : customFilePath;
            var dir = Path.GetDirectoryName(path);
            byte[] plainBytes;
            using (var ms = new MemoryStream())
            {
                var serializer = new DataContractJsonSerializer(typeof(DesktopAuthSession));
                serializer.WriteObject(ms, session);
                plainBytes = ms.ToArray();
            }

            var protectedBytes = ProtectedData.Protect(plainBytes, DpapiEntropy, DataProtectionScope.CurrentUser);

            lock (FileGate)
            {
                if (!string.IsNullOrWhiteSpace(dir) && !Directory.Exists(dir))
                {
                    Directory.CreateDirectory(dir);
                }

                var tempPath = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
                try
                {
                    using (var fs = new FileStream(tempPath, FileMode.Create, FileAccess.Write, FileShare.None))
                    {
                        fs.Write(protectedBytes, 0, protectedBytes.Length);
                        fs.Flush();
                    }

                    for (var attempt = 0; attempt < 3; attempt++)
                    {
                        try
                        {
                            if (File.Exists(path))
                            {
                                File.Replace(tempPath, path, null, true);
                            }
                            else
                            {
                                File.Move(tempPath, path);
                            }
                            break;
                        }
                        catch (IOException) when (attempt < 2)
                        {
                            Thread.Sleep(30 * (attempt + 1));
                        }
                    }
                }
                finally
                {
                    try
                    {
                        if (File.Exists(tempPath))
                        {
                            File.Delete(tempPath);
                        }
                    }
                    catch
                    {
                        // Ignore cleanup failure
                    }
                }
            }
        }

        public static void Delete(string customFilePath = null)
        {
            var path = string.IsNullOrWhiteSpace(customFilePath) ? GetDefaultSessionFilePath() : customFilePath;
            lock (FileGate)
            {
                try
                {
                    if (File.Exists(path))
                    {
                        File.Delete(path);
                    }
                }
                catch
                {
                    // Best effort
                }
            }
        }
    }
}
