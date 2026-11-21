using System;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Runtime.Loader;

namespace BIMIssueManager.AddIn.Revit.Infrastructure
{
    /// <summary>
    /// Ensures System.Data.SQLite and native x64 SQLite.Interop.dll resolve cleanly inside Revit's isolated AssemblyLoadContext.
    /// Avoids referencing System.Data.SQLite types directly in EnsureInitialized() so JIT never resolves them prematurely.
    /// </summary>
    internal static class RevitSqliteLoader
    {
        private static readonly object SyncLock = new object();
        private static bool _initialized;
        private static Assembly _loadedSqliteAssembly;

        public static void EnsureInitialized()
        {
            lock (SyncLock)
            {
                if (_initialized)
                {
                    return;
                }

                _initialized = true;
                var currentAssembly = typeof(RevitSqliteLoader).Assembly;
                var baseDir = Path.GetDirectoryName(currentAssembly.Location)
                    ?? AppDomain.CurrentDomain.BaseDirectory;

                TryFlattenInterop(baseDir);

                var currentAlc = AssemblyLoadContext.GetLoadContext(currentAssembly);
                if (currentAlc != null && currentAlc != AssemblyLoadContext.Default)
                {
                    currentAlc.Resolving += (alc, name) => ResolveManagedFromBaseDir(alc, baseDir, name);
                }

                AssemblyLoadContext.Default.Resolving += (alc, name) => ResolveManagedFromBaseDir(alc, baseDir, name);

                AppDomain.CurrentDomain.AssemblyResolve += (sender, args) =>
                {
                    var shortName = new AssemblyName(args.Name);
                    return ResolveManagedFromBaseDir(currentAlc, baseDir, shortName);
                };

                var sqlitePath = Path.Combine(baseDir, "System.Data.SQLite.dll");
                if (File.Exists(sqlitePath))
                {
                    try
                    {
                        var loaded = currentAlc != null
                            ? currentAlc.LoadFromAssemblyPath(sqlitePath)
                            : Assembly.LoadFrom(sqlitePath);
                        RegisterNativeInteropResolver(loaded, baseDir);
                    }
                    catch
                    {
                    }
                }
            }
        }

        private static Assembly ResolveManagedFromBaseDir(
            AssemblyLoadContext targetAlc,
            string baseDir,
            AssemblyName requestedName)
        {
            if (requestedName == null || string.IsNullOrWhiteSpace(requestedName.Name))
            {
                return null;
            }

            if (string.Equals(requestedName.Name, "System.Data.SQLite", StringComparison.OrdinalIgnoreCase))
            {
                if (_loadedSqliteAssembly != null)
                {
                    return _loadedSqliteAssembly;
                }

                var candidate = Path.Combine(baseDir, "System.Data.SQLite.dll");
                if (File.Exists(candidate))
                {
                    var loaded = targetAlc != null
                        ? targetAlc.LoadFromAssemblyPath(candidate)
                        : Assembly.LoadFrom(candidate);
                    RegisterNativeInteropResolver(loaded, baseDir);
                    return loaded;
                }
            }

            return null;
        }

        private static void RegisterNativeInteropResolver(Assembly sqliteAssembly, string baseDir)
        {
            if (sqliteAssembly == null)
            {
                return;
            }

            _loadedSqliteAssembly = sqliteAssembly;
            try
            {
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
                // Resolver may already be registered on the same assembly instance.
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
