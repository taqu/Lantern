using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using System.Text;
using Microsoft.Win32;

namespace Lantern.DesktopHelper.Platform;

[SupportedOSPlatform("windows")]
internal static class NativeMethods
{
    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    internal static extern int MessageBoxW(IntPtr hWnd, string text, string caption, uint type);

    [DllImport("comctl32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
    internal static extern int TaskDialogIndirect(ref TaskDialogConfig config, out int button, out int radioButton, out int verificationChecked);

    [DllImport("shell32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
    internal static extern int SHParseDisplayName(string name, IntPtr bindingContext, out IntPtr pidl, uint sfgaoIn, out uint sfgaoOut);

    [DllImport("shell32.dll", ExactSpelling = true)]
    internal static extern int SHOpenFolderAndSelectItems(IntPtr pidlFolder, uint cidl, IntPtr apidl, uint flags);

    [DllImport("ole32.dll", ExactSpelling = true)]
    internal static extern int CoInitializeEx(IntPtr reserved, uint coInit);

    [DllImport("ole32.dll", ExactSpelling = true)]
    internal static extern void CoTaskMemFree(IntPtr pv);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
    internal static extern IntPtr GetModuleHandleW(string? moduleName);

    [DllImport("kernel32.dll")]
    internal static extern bool AttachConsole(int processId);

    /// <summary>Shell and dialog APIs expect a single-threaded apartment; async continuations run on MTA pool threads.</summary>
    internal static T RunSta<T>(Func<T> action)
    {
        T result = default!;
        Exception? error = null;
        Thread thread = new(() =>
        {
            try { result = action(); }
            catch (Exception ex) { error = ex; }
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        thread.Join();
        if (error != null) System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(error).Throw();
        return result;
    }

    // commctrl.h declares the task dialog structures with 1-byte packing.
    [StructLayout(LayoutKind.Sequential, Pack = 1)]
    internal struct TaskDialogConfig
    {
        public uint cbSize;
        public IntPtr hwndParent;
        public IntPtr hInstance;
        public int dwFlags;
        public int dwCommonButtons;
        public IntPtr pszWindowTitle;
        public IntPtr pszMainIcon;
        public IntPtr pszMainInstruction;
        public IntPtr pszContent;
        public uint cButtons;
        public IntPtr pButtons;
        public int nDefaultButton;
        public uint cRadioButtons;
        public IntPtr pRadioButtons;
        public int nDefaultRadioButton;
        public IntPtr pszVerificationText;
        public IntPtr pszExpandedInformation;
        public IntPtr pszExpandedControlText;
        public IntPtr pszCollapsedControlText;
        public IntPtr pszFooterIcon;
        public IntPtr pszFooter;
        public IntPtr pfCallback;
        public IntPtr lpCallbackData;
        public uint cxWidth;
    }
}

/// <summary>
/// Windows confirmation using the system Task Dialog (comctl32 v6, enabled by app.manifest) with
/// explicit command buttons; Cancel is the default button and Esc cancels. Falls back to a
/// MessageBox with OK/Cancel (Cancel default) when the Task Dialog is unavailable.
/// </summary>
[SupportedOSPlatform("windows")]
public sealed class WindowsConfirmation : IUserConfirmation
{
    private const int ConfirmId = 1001, CancelId = 1002;

    public ConfirmationResult Confirm(ConfirmationRequest request) => NativeMethods.RunSta(() => ConfirmOnSta(request));

    private static ConfirmationResult ConfirmOnSta(ConfirmationRequest request)
    {
        if (!Environment.UserInteractive) return ConfirmationResult.Unavailable;
        string content = Body(request);
        try
        {
            return ShowTaskDialog(request, content);
        }
        catch (Exception ex) when (ex is EntryPointNotFoundException or DllNotFoundException or COMException or Win32Exception)
        {
            const uint MB_OKCANCEL = 0x1, MB_ICONQUESTION = 0x20, MB_DEFBUTTON2 = 0x100, MB_SETFOREGROUND = 0x10000, MB_TOPMOST = 0x40000;
            int r = NativeMethods.MessageBoxW(IntPtr.Zero, request.Question + "\n\n" + content, request.Title, MB_OKCANCEL | MB_ICONQUESTION | MB_DEFBUTTON2 | MB_SETFOREGROUND | MB_TOPMOST);
            return r switch { 1 => ConfirmationResult.Confirmed, 2 => ConfirmationResult.Cancelled, _ => ConfirmationResult.Unavailable };
        }
    }

    internal static string Body(ConfirmationRequest request)
    {
        StringBuilder sb = new();
        foreach ((string label, string value) in request.Details) sb.Append(label).Append(":\n    ").Append(value).Append('\n');
        foreach (string warning in request.Warnings) sb.Append('\n').Append("⚠ ").Append(warning);
        return sb.ToString().TrimEnd();
    }

    private static ConfirmationResult ShowTaskDialog(ConfirmationRequest request, string content)
    {
        List<IntPtr> allocations = [];
        IntPtr Str(string s) { IntPtr p = Marshal.StringToHGlobalUni(s); allocations.Add(p); return p; }
        int buttonSize = 4 + IntPtr.Size;
        IntPtr buttons = Marshal.AllocHGlobal(buttonSize * 2);
        allocations.Add(buttons);
        try
        {
            Marshal.WriteInt32(buttons, 0, ConfirmId);
            Marshal.WriteIntPtr(buttons, 4, Str(request.ConfirmLabel));
            Marshal.WriteInt32(buttons, buttonSize, CancelId);
            Marshal.WriteIntPtr(buttons, buttonSize + 4, Str(request.CancelLabel));
            const int TDF_ALLOW_DIALOG_CANCELLATION = 0x8, TDF_SIZE_TO_CONTENT = 0x01000000;
            NativeMethods.TaskDialogConfig config = new()
            {
                cbSize = (uint)Marshal.SizeOf<NativeMethods.TaskDialogConfig>(),
                hInstance = NativeMethods.GetModuleHandleW(null),
                dwFlags = TDF_ALLOW_DIALOG_CANCELLATION | TDF_SIZE_TO_CONTENT,
                pszWindowTitle = Str(request.Title),
                pszMainIcon = (IntPtr)32512, // the embedded Lantern application icon
                pszMainInstruction = Str(request.Question),
                pszContent = Str(content),
                cButtons = 2,
                pButtons = buttons,
                nDefaultButton = CancelId,
            };
            int hr = NativeMethods.TaskDialogIndirect(ref config, out int pressed, out _, out _);
            if (hr < 0)
            {
                // A missing icon resource is the only expected failure; retry with the standard information icon.
                config.pszMainIcon = (IntPtr)0xFFFD;
                hr = NativeMethods.TaskDialogIndirect(ref config, out pressed, out _, out _);
            }
            if (hr < 0) throw new Win32Exception(hr);
            return pressed == ConfirmId ? ConfirmationResult.Confirmed : ConfirmationResult.Cancelled;
        }
        finally
        {
            foreach (IntPtr p in allocations) Marshal.FreeHGlobal(p);
        }
    }

    public void ShowError(string title, string message)
    {
        if (!Environment.UserInteractive) return;
        NativeMethods.RunSta(() => ShowErrorOnSta(title, message));
    }

    private static int ShowErrorOnSta(string title, string message)
    {
        const uint MB_OK = 0x0, MB_ICONWARNING = 0x30, MB_SETFOREGROUND = 0x10000, MB_TOPMOST = 0x40000;
        return NativeMethods.MessageBoxW(IntPtr.Zero, message, title, MB_OK | MB_ICONWARNING | MB_SETFOREGROUND | MB_TOPMOST);
    }
}

/// <summary>Windows native operations through shell APIs; no cmd.exe or PowerShell is involved.</summary>
[SupportedOSPlatform("windows")]
public sealed class WindowsLauncher : INativeLauncher
{
    public LaunchAttempt OpenWithDefaultApplication(string file) => ShellOpen(file, "The default application was asked to open the file.");

    public LaunchAttempt OpenDirectory(string directory)
    {
        if (!Directory.Exists(directory)) return new(false, "The folder does not exist.");
        return ShellOpen(directory, "File Explorer was asked to open the folder.");
    }

    public LaunchAttempt RevealFile(string file) => NativeMethods.RunSta(() => RevealOnSta(file));

    private LaunchAttempt RevealOnSta(string file)
    {
        // SHOpenFolderAndSelectItems with a single fully qualified item opens its parent and selects it.
        NativeMethods.CoInitializeEx(IntPtr.Zero, 0x2 /* COINIT_APARTMENTTHREADED */);
        int hr = NativeMethods.SHParseDisplayName(file, IntPtr.Zero, out IntPtr pidl, 0, out _);
        if (hr < 0 || pidl == IntPtr.Zero)
            return OpenDirectory(Path.GetDirectoryName(file)!) is { Started: true } fallback
                ? fallback with { Detail = "File selection was unavailable; the containing folder was opened instead." }
                : new(false, "File Explorer could not be opened.");
        try
        {
            hr = NativeMethods.SHOpenFolderAndSelectItems(pidl, 0, IntPtr.Zero, 0);
            if (hr >= 0) return new(true, "File Explorer was asked to show the file.");
        }
        finally { NativeMethods.CoTaskMemFree(pidl); }
        return OpenDirectory(Path.GetDirectoryName(file)!) is { Started: true } folder
            ? folder with { Detail = "File selection was unavailable; the containing folder was opened instead." }
            : new(false, "File Explorer could not be opened.");
    }

    public LaunchAttempt StartEditor(string executable, IReadOnlyList<string> arguments)
    {
        ProcessStartInfo info = new(executable) { UseShellExecute = false, CreateNoWindow = true };
        foreach (string argument in arguments) info.ArgumentList.Add(argument);
        try
        {
            using Process? process = Process.Start(info);
            return process != null ? new(true, "Visual Studio Code was started.") : new(false, "Visual Studio Code could not be started.");
        }
        catch (Win32Exception) { return new(false, "Visual Studio Code could not be started."); }
    }

    // ShellExecuteEx "open" on a validated, allowlisted document or folder; no arguments are passed.
    private static LaunchAttempt ShellOpen(string path, string detail)
    {
        try
        {
            using Process? process = Process.Start(new ProcessStartInfo(path) { UseShellExecute = true, Verb = "open", ErrorDialog = false });
            return new(true, detail);
        }
        catch (Win32Exception ex) when (ex.NativeErrorCode == 1155) // ERROR_NO_ASSOCIATION
        {
            return new(false, "No application is associated with this file type on this computer.");
        }
        catch (Win32Exception ex) when (ex.NativeErrorCode == 1223) // ERROR_CANCELLED
        {
            return new(false, "The operation was cancelled.");
        }
        catch (Win32Exception)
        {
            return new(false, "The file could not be opened with your permissions.");
        }
    }
}

/// <summary>
/// Per-user lantern: scheme registration under HKCU\Software\Classes\lantern. The command runs
/// the Helper executable directly — no cmd.exe, PowerShell or script — and only removes keys it owns.
/// </summary>
[SupportedOSPlatform("windows")]
public static class WindowsProtocolRegistration
{
    public const string KeyPath = @"Software\Classes\lantern";
    private const string OwnerValue = "LanternDesktopHelper";

    public static string Command(string executable) => $"\"{executable}\" activate \"%1\"";

    public static string Register(string executable)
    {
        if (!Path.IsPathFullyQualified(executable) || executable.Contains('"')) throw new InvalidOperationException("Invalid Helper path.");
        using (RegistryKey? existing = Registry.CurrentUser.OpenSubKey(KeyPath))
        {
            if (existing != null && existing.GetValue(OwnerValue) == null)
                throw new InvalidOperationException("Another application already owns the lantern: URI scheme for this user. Remove it first.");
        }
        using RegistryKey key = Registry.CurrentUser.CreateSubKey(KeyPath, writable: true);
        key.SetValue("", "URL:Lantern Desktop Helper");
        key.SetValue("URL Protocol", "");
        key.SetValue(OwnerValue, "1");
        using (RegistryKey icon = key.CreateSubKey("DefaultIcon")) icon.SetValue("", $"\"{executable}\",0");
        using (RegistryKey command = key.CreateSubKey(@"shell\open\command")) command.SetValue("", Command(executable));
        return $@"HKEY_CURRENT_USER\{KeyPath}";
    }

    public static bool Unregister()
    {
        using (RegistryKey? existing = Registry.CurrentUser.OpenSubKey(KeyPath))
        {
            if (existing == null || existing.GetValue(OwnerValue) == null) return false;
        }
        Registry.CurrentUser.DeleteSubKeyTree(KeyPath, throwOnMissingSubKey: false);
        return true;
    }

    public static string? RegisteredCommand()
    {
        using RegistryKey? command = Registry.CurrentUser.OpenSubKey(KeyPath + @"\shell\open\command");
        return command?.GetValue("") as string;
    }
}
