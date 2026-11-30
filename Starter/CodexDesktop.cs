using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;
using Microsoft.Win32;

namespace ServiceNowFluent;

internal static partial class CodexDesktop
{
    private const string DesktopPackage = "OpenAI.Codex_2p2nqsd0c76g0";
    private const int InsufficientBuffer = 122;

    internal static bool IsInstalled()
    {
        using var protocol = Registry.ClassesRoot.OpenSubKey("codex");
        return protocol?.GetValue("URL Protocol") is not null || HasDesktopPackage();
    }

    internal static Uri CreateDraftUri(string project, string prompt) =>
        new($"codex://new?path={Uri.EscapeDataString(Path.GetFullPath(project))}&prompt={Uri.EscapeDataString(prompt)}");

    internal static bool TryOpenDraft(string project, string prompt)
    {
        try
        {
            using var process = Process.Start(new ProcessStartInfo(CreateDraftUri(project, prompt).AbsoluteUri) { UseShellExecute = true });
            return true;
        }
        catch (Win32Exception)
        {
            return false;
        }
    }

    private static bool HasDesktopPackage()
    {
        uint count = 0, length = 0;
        return GetPackagesByPackageFamily(DesktopPackage, ref count, 0, ref length, 0) == InsufficientBuffer && count > 0;
    }

    [LibraryImport("kernel32.dll", StringMarshalling = StringMarshalling.Utf16)]
    private static partial int GetPackagesByPackageFamily(string packageFamilyName, ref uint count,
        nint packageFullNames, ref uint bufferLength, nint buffer);
}
