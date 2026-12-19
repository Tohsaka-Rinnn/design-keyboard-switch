using System;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;

internal sealed class StartupRegistration
{
    private readonly string shortcutPath, executable;

    internal StartupRegistration(string startupFolder, string executable)
    {
        shortcutPath = Path.Combine(startupFolder, "DesignKeyboardSwitch.lnk");
        this.executable = executable;
    }

    internal bool IsEnabled()
    {
        return File.Exists(shortcutPath) && IsOwnShortcut();
    }

    internal void SetEnabled(bool enabled)
    {
        if (File.Exists(shortcutPath))
        {
            if (!IsOwnShortcut())
            {
                if (enabled)
                    throw new IOException("启动文件夹已有一个指向其他程序的同名快捷方式。");
                return;
            }

            if (!enabled)
                File.Delete(shortcutPath);
            return;
        }

        if (!enabled)
            return;

        Directory.CreateDirectory(Path.GetDirectoryName(shortcutPath));
        using (var shortcut = new ShellShortcut(shortcutPath))
            shortcut.SaveStartup(executable);
    }

    private bool IsOwnShortcut()
    {
        using (var shortcut = new ShellShortcut(shortcutPath))
            return string.Equals(shortcut.TargetPath, executable, StringComparison.OrdinalIgnoreCase);
    }
}

internal sealed class ShellShortcut : IDisposable
{
    private readonly object shortcut;
    private readonly Type shortcutType;

    internal ShellShortcut(string path)
    {
        Type shellType = Type.GetTypeFromProgID("WScript.Shell", true);
        object shell = Activator.CreateInstance(shellType);
        try
        {
            shortcut = shellType.InvokeMember("CreateShortcut", BindingFlags.InvokeMethod,
                null, shell, new object[] { path });
            shortcutType = shortcut.GetType();
        }
        finally
        {
            Marshal.FinalReleaseComObject(shell);
        }
    }

    internal string TargetPath
    {
        get
        {
            var target = (string)shortcutType.InvokeMember("TargetPath", BindingFlags.GetProperty,
                null, shortcut, null);
            return Environment.ExpandEnvironmentVariables(target ?? string.Empty);
        }
    }

    internal void SaveStartup(string executable)
    {
        Set("TargetPath", executable);
        Set("Arguments", "--background");
        Set("WorkingDirectory", Path.GetDirectoryName(executable));
        Set("Description", SwitchApplication.Name);
        shortcutType.InvokeMember("Save", BindingFlags.InvokeMethod, null, shortcut, null);
    }

    private void Set(string property, string value)
    {
        shortcutType.InvokeMember(property, BindingFlags.SetProperty, null, shortcut, new object[] { value });
    }

    public void Dispose()
    {
        Marshal.FinalReleaseComObject(shortcut);
    }
}

