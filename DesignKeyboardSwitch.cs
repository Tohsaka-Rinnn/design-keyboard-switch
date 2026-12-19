using System;
using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Windows.Forms;

internal sealed class DesignKeyboardSwitch : IDisposable
{
    private const uint ImeControl = 0x0283;
    private const int GetConversionMode = 1, SetConversionMode = 2, SetOpenStatus = 6;
    private const long NativeMode = 1, FullWidthMode = 8;
    private const int LowLevelMouse = 14;
    private const uint ForegroundEvent = 3;
    private const uint InputLanguageChangeRequest = 0x0050;
    private const uint RootWindow = 2;

    private readonly System.Windows.Forms.Timer settle = new System.Windows.Forms.Timer { Interval = 30 };
    private readonly MouseHook mouseCallback;
    private readonly WinEventHook foregroundCallback;
    private readonly IntPtr mouseHook;
    private readonly IntPtr foregroundHook;

    private Click pendingClick;
    private Click taskbarClick;
    private SwitchSettings settings;
    private readonly InputMethods inputMethods;
    private readonly Timer modeTimer = new Timer { Interval = 60 };
    private IntPtr modeWindow;
    private ushort modeLanguage;
    private InputMode queuedMode;
    private int modeAttempts;
    private InputChoice savedInput;
    private bool switchSession;
    private IntPtr savedLayout;

    internal DesignKeyboardSwitch(SwitchSettings settings, InputMethods inputMethods)
    {
        this.settings = settings;
        this.inputMethods = inputMethods;
        modeTimer.Tick += delegate { ApplyMode(); };
        settle.Tick += (_, __) => Apply();
        mouseCallback = OnMouse;
        foregroundCallback = OnForeground;
        mouseHook = SetWindowsHookEx(LowLevelMouse, mouseCallback, GetModuleHandle(null), 0);
        if (mouseHook == IntPtr.Zero)
            throw new Win32Exception();

        foregroundHook = SetWinEventHook(ForegroundEvent, ForegroundEvent, IntPtr.Zero,
            foregroundCallback, 0, 0, 0);
        if (foregroundHook == IntPtr.Zero)
        {
            var error = new Win32Exception();
            UnhookWindowsHookEx(mouseHook);
            throw error;
        }
    }

    internal static void UsePerMonitorDpi()
    {
        SetProcessDpiAwarenessContext(new IntPtr(-4));
    }

    internal void UseSettings(SwitchSettings next)
    {
        settings = next;
        if (switchSession)
            QueueCheck();
    }

    private IntPtr OnMouse(int code, IntPtr message, IntPtr data)
    {
        if (code >= 0)
        {
            int action = message.ToInt32();
            if (action == 0x0201 || action == 0x0204 || action == 0x0207)
            {
                Point point = Marshal.PtrToStructure<Point>(data);
                IntPtr hit = WindowFromPoint(point);
                IntPtr before = GetForegroundWindow();
                uint hitProcess;
                GetWindowThreadProcessId(hit, out hitProcess);
                bool fromTaskbar = IsTaskbar(hit);
                pendingClick = new Click(hitProcess, before, LayoutOf(before), fromTaskbar);
                taskbarClick = fromTaskbar ? pendingClick : null;
                QueueCheck();
            }
            else if ((action == 0x0202 || action == 0x0205 || action == 0x0208) && taskbarClick != null)
            {
                // Taskbar buttons generally activate their windows on mouse release.
                pendingClick = taskbarClick;
                taskbarClick = null;
                QueueCheck();
            }
        }

        return CallNextHookEx(mouseHook, code, message, data);
    }

    private void OnForeground(IntPtr hook, uint eventType, IntPtr window, int objectId,
        int childId, uint eventThread, uint timestamp)
    {
        if (switchSession || pendingClick != null)
            QueueCheck();
    }

    private void QueueCheck()
    {
        settle.Stop();
        settle.Start();
    }

    private void Apply()
    {
        settle.Stop();
        IntPtr front = GetForegroundWindow();
        if (front == IntPtr.Zero)
            return;

        uint processId;
        uint thread = GetWindowThreadProcessId(front, out processId);
        Click click = pendingClick;
        pendingClick = null;

        if (IsDesignApp(processId))
        {
            if (click == null || (click.ProcessId != processId &&
                (!click.FromTaskbar || click.PreviousWindow == front)))
                return;

            if (!switchSession)
                SavePreviousInput(click);
            if (settings.Enter.Key.Length == 0 || ApplyChoice(front, thread, settings.Enter))
                switchSession = true;
            return;
        }

        if (!switchSession || IsTaskbar(front))
            return;

        modeTimer.Stop();
        if (!ApplyChoice(front, thread, settings.Leave) && !ApplyChoice(front, thread, savedInput) &&
            savedLayout != IntPtr.Zero && savedLayout != GetKeyboardLayout(thread))
            RequestLayout(front, thread, savedLayout);
        switchSession = false;
        savedInput = null;
        savedLayout = IntPtr.Zero;
    }

    private void SavePreviousInput(Click click)
    {
        savedLayout = click.PreviousLayout;
        var previous = inputMethods.FromLayout(unchecked((uint)savedLayout.ToInt64()));
        savedInput = previous == null ? null : new InputChoice(previous.Key, ReadMode(click.PreviousWindow, previous));
    }

    private static InputMode ReadMode(IntPtr window, InputMethod method)
    {
        if (!method.HasModes || window == IntPtr.Zero)
            return InputMode.Keep;

        uint ignored;
        uint thread = GetWindowThreadProcessId(window, out ignored);
        IntPtr ime = ImmGetDefaultIMEWnd(FocusOf(window, thread));
        long value;
        if (!ImeCommand(ime, GetConversionMode, 0, out value))
            return InputMode.Keep;
        return (value & NativeMode) == 0 ? InputMode.English : InputMode.Chinese;
    }

    private bool ApplyChoice(IntPtr window, uint thread, InputChoice choice)
    {
        if (choice == null)
            return false;
        var method = inputMethods.Find(choice.Key);
        if (method == null)
            return false;

        if (method.ClassId != Guid.Empty)
        {
            if (!inputMethods.Activate(method))
                return false;
        }
        else if (GetKeyboardLayout(thread) != method.Layout && !RequestLayout(window, thread, method.Layout))
            return false;

        modeTimer.Stop();
        if (method.HasModes && choice.Mode != InputMode.Keep)
        {
            modeWindow = window;
            modeLanguage = method.Language;
            queuedMode = choice.Mode;
            modeAttempts = 0;
            modeTimer.Start();
        }
        return true;
    }

    private void ApplyMode()
    {
        if (++modeAttempts >= 5)
            modeTimer.Stop();
        if (GetForegroundWindow() != modeWindow)
        {
            modeTimer.Stop();
            return;
        }

        uint ignored;
        uint thread = GetWindowThreadProcessId(modeWindow, out ignored);
        if (unchecked((ushort)GetKeyboardLayout(thread).ToInt64()) != modeLanguage)
            return;

        IntPtr ime = ImmGetDefaultIMEWnd(FocusOf(modeWindow, thread));
        long conversion;
        if (!ImeCommand(ime, GetConversionMode, 0, out conversion))
            return;

        bool chinese = queuedMode == InputMode.Chinese;
        if (((conversion & NativeMode) != 0) == chinese)
        {
            modeTimer.Stop();
            return;
        }

        long desired = chinese ? conversion | NativeMode : conversion & ~(NativeMode | FullWidthMode);
        long ignoredValue;
        ImeCommand(ime, SetConversionMode, desired, out ignoredValue);
        if (modeAttempts >= 3 && ImeCommand(ime, GetConversionMode, 0, out conversion) &&
            ((conversion & NativeMode) != 0) != chinese)
            ImeCommand(ime, SetOpenStatus, chinese ? 1 : 0, out ignoredValue);
    }

    private static bool ImeCommand(IntPtr ime, int command, long value, out long state)
    {
        state = 0;
        if (ime == IntPtr.Zero)
            return false;

        IntPtr result;
        if (SendMessageTimeout(ime, ImeControl, new IntPtr(command), new IntPtr(value), 2, 30,
            out result) == IntPtr.Zero)
            return false;
        state = result.ToInt64();
        return true;
    }

    private bool IsDesignApp(uint processId)
    {
        if (processId == 0)
            return false;

        try
        {
            using (var process = Process.GetProcessById((int)processId))
                return settings.Includes(process.ProcessName);
        }
        catch (ArgumentException)
        {
            return false;
        }
        catch (InvalidOperationException)
        {
            return false;
        }
        catch (Win32Exception)
        {
            return false;
        }
    }

    private static bool IsTaskbar(IntPtr window)
    {
        IntPtr root = GetAncestor(window, RootWindow);
        if (root == IntPtr.Zero)
            return false;

        var name = new System.Text.StringBuilder(64);
        GetClassName(root, name, name.Capacity);
        return name.ToString() == "Shell_TrayWnd" || name.ToString() == "Shell_SecondaryTrayWnd";
    }

    private static IntPtr LayoutOf(IntPtr window)
    {
        uint ignored;
        uint thread = GetWindowThreadProcessId(window, out ignored);
        return thread == 0 ? IntPtr.Zero : GetKeyboardLayout(thread);
    }

    private static bool RequestLayout(IntPtr window, uint thread, IntPtr layout)
    {
        return PostMessage(FocusOf(window, thread), InputLanguageChangeRequest, IntPtr.Zero, layout);
    }

    private static IntPtr FocusOf(IntPtr window, uint thread)
    {
        var info = new GuiThreadInfo { Size = Marshal.SizeOf<GuiThreadInfo>() };
        return GetGUIThreadInfo(thread, ref info) && info.Focus != IntPtr.Zero ? info.Focus : window;
    }

    public void Dispose()
    {
        modeTimer.Dispose();
        settle.Dispose();
        UnhookWindowsHookEx(mouseHook);
        UnhookWinEvent(foregroundHook);
    }

    private sealed class Click
    {
        public readonly uint ProcessId;
        public readonly IntPtr PreviousWindow;
        public readonly IntPtr PreviousLayout;
        public readonly bool FromTaskbar;

        public Click(uint processId, IntPtr previousWindow, IntPtr previousLayout, bool fromTaskbar)
        {
            ProcessId = processId;
            PreviousWindow = previousWindow;
            PreviousLayout = previousLayout;
            FromTaskbar = fromTaskbar;
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct Point
    {
        public int X;
        public int Y;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct GuiThreadInfo
    {
        public int Size;
        public uint Flags;
        public IntPtr Active, Focus, Capture, MenuOwner, MoveSize, Caret;
        public int Left, Top, Right, Bottom;
    }

    private delegate IntPtr MouseHook(int code, IntPtr message, IntPtr data);
    private delegate void WinEventHook(IntPtr hook, uint eventType, IntPtr window, int objectId,
        int childId, uint eventThread, uint timestamp);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern IntPtr SetWindowsHookEx(int id, MouseHook callback, IntPtr module, uint thread);
    [DllImport("user32.dll")]
    private static extern IntPtr CallNextHookEx(IntPtr hook, int code, IntPtr message, IntPtr data);
    [DllImport("user32.dll")]
    private static extern bool UnhookWindowsHookEx(IntPtr hook);
    [DllImport("user32.dll", SetLastError = true)]
    private static extern IntPtr SetWinEventHook(uint min, uint max, IntPtr module, WinEventHook callback,
        uint process, uint thread, uint flags);
    [DllImport("user32.dll")]
    private static extern bool UnhookWinEvent(IntPtr hook);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
    private static extern IntPtr GetModuleHandle(string name);
    [DllImport("user32.dll")]
    private static extern bool SetProcessDpiAwarenessContext(IntPtr value);
    [DllImport("user32.dll")]
    private static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")]
    private static extern IntPtr WindowFromPoint(Point point);
    [DllImport("user32.dll")]
    private static extern IntPtr GetAncestor(IntPtr window, uint flags);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern int GetClassName(IntPtr window, System.Text.StringBuilder name, int length);
    [DllImport("user32.dll")]
    private static extern uint GetWindowThreadProcessId(IntPtr window, out uint process);
    [DllImport("user32.dll")]
    private static extern IntPtr GetKeyboardLayout(uint thread);
    [DllImport("user32.dll")]
    private static extern bool GetGUIThreadInfo(uint thread, ref GuiThreadInfo info);
    [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern bool PostMessage(IntPtr window, uint message, IntPtr wParam, IntPtr lParam);

    [DllImport("imm32.dll")]
    private static extern IntPtr ImmGetDefaultIMEWnd(IntPtr window);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern IntPtr SendMessageTimeout(IntPtr window, uint message, IntPtr wParam, IntPtr lParam,
        uint flags, uint milliseconds, out IntPtr result);
}