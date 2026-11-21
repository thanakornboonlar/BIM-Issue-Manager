using System;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;

namespace BIMIssueManager.AddIn.Revit.Infrastructure
{
    /// <summary>
    /// Ensures System.Data.SQLite and native x64 SQLite.Interop.dll resolve cleanly inside Revit's .NET 8 AssemblyLoadContext.
    /// </summary>
    internal static class RevitSqliteLoader
    {
        private static readonly object SyncLock = new object();
        private static bool _initialized;

        public static void EnsureInitialized()
        {
            lock (SyncLock)
            {
                if (_initialized)
                {
                    return;
                }

                _initialized = true;
                var baseDir = Path.GetDirectoryName(typeof(RevitSqliteLoader).Assembly.Location)
                    ?? AppDomain.CurrentDomain.BaseDirectory;

                TryFlattenInterop(baseDir);

                AppDomain.CurrentDomain.AssemblyResolve += (sender, args) =>
                {
                    var shortName = new AssemblyName(args.Name).Name;
                    if (string.Equals(shortName, "System.Data.SQLite", StringComparison.OrdinalIgnoreCase))
                    {
                        var candidate = Path.Combine(baseDir, "System.Data.SQLite.dll");
                        if (File.Exists(candidate))
                        {
                            return Assembly.LoadFrom(candidate);
                        }
                    }

                    return null;
                };

                try
                {
                    var sqliteAssembly = typeof(System.Data.SQLite.SQLiteConnection).Assembly;
                    NativeLibrary.SetDllImportResolver(sqliteAssembly, (libraryName, assembly, searchPath) =>
                    {
                        if (string.Equals(libraryName, "SQLite.Interop.dll", StringComparison.OrdinalIgnoreCase)
                            || string.Equals(libraryName, "SQLite.Interop", StringComparison.OrdinalIgnoreCase))
                        {
                            var rootInterop = Path.Combine(baseDir, "SQLite.Interop.dll");
                            if (File.Exists(rootInterop) && NativeLibrary.TryLoad(rootInterop, out var rootHandle))
                            {
                                return rootHandle;
                            }

                            var archInterop = Path.Combine(baseDir, "x64", "SQLite.Interop.dll");
                            if (File.Exists(archInterop) && NativeLibrary.TryLoad(archInterop, out var archHandle))
                            {
                                return archHandle;
                            }
                        }

                        return IntPtr.Zero;
                    });
                }
                catch
                {
                    // Resolver may already be registered on reloads within the same ALC.
                }
            }
        }

        private static void TryFlattenInterop(string baseDir)
        {
            if (string.IsNullOrWhiteSpace(baseDir))
            {
                return;
            }

            var rootInterop = Path.Combine(baseDir, "SQLite.Interop.dll");
            var archInterop = Path.Combine(baseDir, "x64", "SQLite.Interop.dll");
            if (!File.Exists(rootInterop) && File.Exists(archInterop))
            {
                try
                {
                    File.Copy(archInterop, rootInterop, false);
                }
                catch
                {
                }
            }
        }
    }
}
