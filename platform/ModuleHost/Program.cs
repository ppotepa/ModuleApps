using System.Reflection;
using System.Runtime.InteropServices;
using System.Runtime.Loader;
using Modules.Hosting;

// Libraries are resolved from the trusted release directory only. No product assembly is referenced.
var baseDir = AppContext.BaseDirectory;
AssemblyLoadContext.Default.Resolving += (context, name) =>
{
    if (name.Name == null || Path.GetFileName(name.Name) != name.Name) return null;
    var file = Path.Combine(baseDir, name.Name + ".dll");
    return File.Exists(file) ? context.LoadFromAssemblyPath(file) : null;
};
AssemblyLoadContext.Default.ResolvingUnmanagedDll += (_, name) =>
{
    if (Path.GetFileName(name) != name) return IntPtr.Zero;
    var library = OperatingSystem.IsWindows() ? name + ".dll" :
        "lib" + name + (OperatingSystem.IsMacOS() ? ".dylib" : ".so");
    var file = Path.Combine(baseDir, "runtimes", RuntimeInformation.RuntimeIdentifier, "native", library);
    return File.Exists(file) ? NativeLibrary.Load(file) : IntPtr.Zero;
};
await ModuleApp.RunWorkerAsync(Console.OpenStandardInput());
