using System.Runtime;
using System.Runtime.InteropServices;
using SoundNation.Core;

namespace SoundNation.Lab;

/// <summary>
/// Prints what a bug report needs about the build and the machine.
/// </summary>
internal static class InfoCommand
{
    public static int Run(TextWriter output)
    {
        var app = AppInfo.FromAssembly(typeof(InfoCommand).Assembly);

        output.WriteLine($"{app.ProductName} Lab {app.DisplayVersion}");
        output.WriteLine($"Windows:         {RuntimeInformation.OSDescription} ({Environment.OSVersion.Version})");
        output.WriteLine($"OS architecture: {RuntimeInformation.OSArchitecture}");
        output.WriteLine($"Process:         {RuntimeInformation.ProcessArchitecture}, {(Environment.Is64BitProcess ? "64" : "32")}-bit");
        output.WriteLine($".NET runtime:    {RuntimeInformation.FrameworkDescription}");
        output.WriteLine($"Native code:     {(IsNativeAot() ? "yes (Native AOT)" : "no (JIT)")}");
        return LabCommandLine.Success;
    }

    // RuntimeFeature.IsDynamicCodeSupported cannot tell: PublishAot=true sets it to false in the
    // JIT build's runtimeconfig too. A Native AOT process has no JIT, so it compiles no methods,
    // while a JIT process has compiled at least this one.
    private static bool IsNativeAot() => JitInfo.GetCompiledMethodCount() == 0;
}
