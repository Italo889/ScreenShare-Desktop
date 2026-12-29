using System.IO;
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.ComTypes;
using System.Text;

namespace ScreenShare;

internal static class StartMenuShortcut
{
    internal const string Name = "ScreenShare P2P.lnk";
    const string Description = "ScreenShare P2P — Transmitir e assistir";

    public static void Register()
    {
        if (Environment.ProcessPath is string exe)
            Ensure(Environment.GetFolderPath(Environment.SpecialFolder.Programs), exe);
    }

    // A shortcut is optional. Never elevate, launch a shell or register at logon.
    internal static bool Ensure(string programs, string exe)
    {
        object? link = null;
        string? temp = null;
        try
        {
            if (!Path.IsPathFullyQualified(programs) || !Directory.Exists(programs) ||
                !Path.IsPathFullyQualified(exe) || !File.Exists(exe)) return false;
            var home = Path.GetDirectoryName(exe)!;
            var local = Directory.CreateDirectory(Path.Combine(home, ".local"));
            if (local.Attributes.HasFlag(FileAttributes.ReparsePoint)) return false;
            var marker = Path.Combine(local.FullName, "start-menu.created");
            // Respect manual removal, including after an in-place app update.
            if (File.Exists(marker)) return false;

            var path = Path.Combine(programs, Name);
            link = new ShellLink();
            var file = (IPersistFile)link;
            var shortcut = (IShellLinkW)link;
            bool repair = File.Exists(path);
            if (repair)
            {
                if (File.GetAttributes(path).HasFlag(FileAttributes.ReparsePoint)) return false;
                file.Load(path, 0);
                var buffer = new StringBuilder(32768);
                shortcut.GetDescription(buffer, buffer.Capacity);
                if (buffer.ToString() != Description) return false;
                shortcut.GetPath(buffer, buffer.Capacity, IntPtr.Zero, 4); // SLGP_RAWPATH
                var previous = buffer.ToString();
                if (!Path.IsPathFullyQualified(previous) || File.Exists(previous)) return false;
                // Rebuild a broken shortcut from scratch, without inheriting arguments.
                Marshal.FinalReleaseComObject(link);
                link = new ShellLink();
                file = (IPersistFile)link;
                shortcut = (IShellLinkW)link;
            }

            shortcut.SetPath(exe);
            shortcut.SetWorkingDirectory(home);
            shortcut.SetDescription(Description);
            shortcut.SetIconLocation(exe, 0);
            temp = Path.Combine(programs, $"ScreenShare-{Guid.NewGuid():N}.lnk");
            file.Save(temp, true);
            File.Move(temp, path, repair);
            temp = null;
            using var created = new FileStream(marker, FileMode.CreateNew, FileAccess.Write);
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ExternalException
            or InvalidCastException or NotSupportedException or ArgumentException) { return false; }
        finally
        {
            if (link != null) Marshal.FinalReleaseComObject(link);
            if (temp != null)
            {
                try { File.Delete(temp); }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
            }
        }
    }

    [ComImport, Guid("00021401-0000-0000-C000-000000000046")]
    class ShellLink { }

    // Native IShellLinkW vtable order up to SetPath. Unused methods reserve slots.
    [ComImport, Guid("000214F9-0000-0000-C000-000000000046"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IShellLinkW
    {
        void GetPath([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder path, int capacity, IntPtr data, uint flags);
        void GetIDList();
        void SetIDList();
        void GetDescription([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder text, int capacity);
        void SetDescription([MarshalAs(UnmanagedType.LPWStr)] string value);
        void GetWorkingDirectory();
        void SetWorkingDirectory([MarshalAs(UnmanagedType.LPWStr)] string value);
        void GetArguments();
        void SetArguments();
        void GetHotkey();
        void SetHotkey();
        void GetShowCmd();
        void SetShowCmd();
        void GetIconLocation();
        void SetIconLocation([MarshalAs(UnmanagedType.LPWStr)] string path, int index);
        void SetRelativePath();
        void Resolve();
        void SetPath([MarshalAs(UnmanagedType.LPWStr)] string value);
    }
}
