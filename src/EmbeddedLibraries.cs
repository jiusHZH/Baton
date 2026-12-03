using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;

namespace CollaborationChatPreview
{
    internal static class EmbeddedLibraries
    {
        private static readonly Dictionary<string, Assembly> loaded = new Dictionary<string, Assembly>(StringComparer.OrdinalIgnoreCase);
        private static bool initialized;

        public static void Initialize()
        {
            lock (loaded)
            {
                if (initialized) return;
                AppDomain.CurrentDomain.AssemblyResolve += Resolve;
                initialized = true;
            }
        }

        private static Assembly Resolve(object sender, ResolveEventArgs args)
        {
            if (args == null || string.IsNullOrEmpty(args.Name)) return null;
            string name;
            try
            {
                name = new AssemblyName(args.Name).Name;
            }
            catch (Exception)
            {
                return null;
            }
            switch (name)
            {
                case "Markdig":
                case "System.Memory":
                case "System.Buffers":
                case "System.Numerics.Vectors":
                case "System.Runtime.CompilerServices.Unsafe":
                    break;
                default:
                    return null;
            }

            Assembly existing;
            lock (loaded)
            {
                if (loaded.TryGetValue(name, out existing)) return existing;
            }

            byte[] raw;
            using (Stream resource = typeof(EmbeddedLibraries).Assembly.GetManifestResourceStream("Markdown." + name + ".dll"))
            {
                if (resource == null) return null;
                using (var bytes = new MemoryStream())
                {
                    resource.CopyTo(bytes);
                    raw = bytes.ToArray();
                }
            }

            Assembly newlyLoaded = Assembly.Load(raw);
            lock (loaded)
            {
                if (loaded.TryGetValue(name, out existing)) return existing;
                loaded[name] = newlyLoaded;
                return newlyLoaded;
            }
        }
    }
}
