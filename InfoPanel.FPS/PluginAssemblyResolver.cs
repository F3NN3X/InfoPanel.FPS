using System.Reflection;
using System.Runtime.CompilerServices;
using System.Runtime.Loader;

namespace InfoPanel.FPS
{
    /// <summary>
    /// Keeps the plugin root limited to InfoPanel.FPS.dll and its ini files while the
    /// managed dependencies live in a lib subfolder. The resolver is registered by a
    /// module initializer, so it is active before the plugin's dependency types load.
    /// </summary>
    internal static class PluginAssemblyResolver
    {
        private static readonly string PluginDirectory = GetPluginDirectory();
        private static readonly string LibDirectory = Path.Combine(PluginDirectory, "lib");
        private static int _initialized;

        [ModuleInitializer]
        internal static void Initialize()
        {
            if (Interlocked.Exchange(ref _initialized, 1) != 0)
                return;

            AppDomain.CurrentDomain.AssemblyResolve += OnAssemblyResolve;
            AssemblyLoadContext.Default.Resolving += OnDefaultResolving;
            Console.WriteLine($"PluginAssemblyResolver: probing {LibDirectory}");
        }

        private static Assembly? OnAssemblyResolve(object? sender, ResolveEventArgs args)
            => Load(args.Name, AssemblyLoadContext.GetLoadContext(typeof(PluginAssemblyResolver).Assembly));

        private static Assembly? OnDefaultResolving(AssemblyLoadContext context, AssemblyName name)
            => Load(name.FullName, context);

        private static Assembly? Load(string? assemblyName, AssemblyLoadContext? context)
        {
            try
            {
                if (string.IsNullOrWhiteSpace(assemblyName))
                    return null;

                string? simpleName = new AssemblyName(assemblyName).Name;
                if (string.IsNullOrEmpty(simpleName))
                    return null;

                context ??= AssemblyLoadContext.GetLoadContext(typeof(PluginAssemblyResolver).Assembly)
                             ?? AssemblyLoadContext.Default;

                // Never load a second copy into the same load context.
                foreach (var loaded in context.Assemblies)
                {
                    if (string.Equals(loaded.GetName().Name, simpleName, StringComparison.OrdinalIgnoreCase))
                        return loaded;
                }

                string path = Path.Combine(LibDirectory, simpleName + ".dll");
                if (!File.Exists(path))
                    return null;

                Console.WriteLine($"PluginAssemblyResolver: loading {simpleName} from {path}");
                return context.LoadFromAssemblyPath(path);
            }
            catch (Exception ex)
            {
                Console.WriteLine($"PluginAssemblyResolver: failed to load {assemblyName}: {ex.Message}");
                return null;
            }
        }

        private static string GetPluginDirectory()
        {
            try
            {
                string? location = typeof(PluginAssemblyResolver).Assembly.Location;
                if (!string.IsNullOrEmpty(location))
                    return Path.GetDirectoryName(location)!;
            }
            catch
            {
                // Fall through.
            }

            return AppContext.BaseDirectory;
        }
    }
}
