using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows.Forms;
using System.Xml.Linq;

[assembly: System.Reflection.AssemblyTitle("输入法自动切换")]
[assembly: System.Reflection.AssemblyDescription("按软件自动切换输入法和输入模式")]
[assembly: System.Reflection.AssemblyProduct("输入法自动切换")]
[assembly: System.Reflection.AssemblyVersion("3.1.0.0")]
[assembly: System.Reflection.AssemblyFileVersion("3.1.0.0")]

internal sealed class SwitchApplication : ApplicationContext
{
    internal const string Name = "输入法自动切换";
    private const int ShowWindowInCurrentSize = 5;

    [DllImport("user32.dll")]
    private static extern bool IsWindowVisible(IntPtr window);

    [DllImport("user32.dll")]
    private static extern bool ShowWindow(IntPtr window, int command);
    private readonly string settingsPath;
    private readonly DesignKeyboardSwitch engine;
    private readonly InputMethods inputMethods;
    private readonly Icon icon;
    private readonly NotifyIcon tray;
    private readonly ContextMenuStrip menu;
    private readonly Control dispatcher;
    private readonly RegisteredWaitHandle openRequest;
    private SwitchSettings settings;
    private SettingsWindow window;

    private SwitchApplication(string settingsPath, SwitchSettings settings, DesignKeyboardSwitch engine,
        InputMethods inputMethods, EventWaitHandle request)
    {
        this.settingsPath = settingsPath;
        this.settings = settings;
        this.engine = engine;
        this.inputMethods = inputMethods;

        icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath);
        menu = new ContextMenuStrip();
        menu.Items.Add("打开设置", null, delegate { OpenSettings(); });
        menu.Items.Add("退出", null, delegate { ExitThread(); });
        tray = new NotifyIcon { Icon = icon, Text = Name, ContextMenuStrip = menu, Visible = true };
        tray.DoubleClick += delegate { OpenSettings(); };

        dispatcher = new Control();
        IntPtr handle = dispatcher.Handle;
        openRequest = ThreadPool.RegisterWaitForSingleObject(request, (state, timedOut) =>
        {
            try
            {
                dispatcher.BeginInvoke((MethodInvoker)OpenSettings);
            }
            catch (InvalidOperationException)
            {
                // The application is already closing.
            }
        }, null, Timeout.Infinite, false);
    }

    [STAThread]
    private static void Main(string[] args)
    {
        bool showSettings = Array.IndexOf(args, "--background") < 0;
        bool firstInstance;
        using (var request = new EventWaitHandle(false, EventResetMode.AutoReset,
            @"Local\DesignKeyboardSwitch.OpenSettings"))
        using (var instance = new Mutex(true, @"Local\DesignKeyboardSwitch", out firstInstance))
        {
            if (!firstInstance)
            {
                if (showSettings)
                    request.Set();
                return;
            }

            string folder = AppDomain.CurrentDomain.BaseDirectory;
            try
            {
                DesignKeyboardSwitch.UsePerMonitorDpi();
                Application.EnableVisualStyles();
                Application.SetCompatibleTextRenderingDefault(false);

                string settingsPath = Path.Combine(folder, "settings.xml");
                using (var methods = new InputMethods())
                {
                    SwitchSettings settings = SwitchSettings.Load(settingsPath, methods);
                    using (var engine = new DesignKeyboardSwitch(settings, methods))
                    using (var app = new SwitchApplication(settingsPath, settings, engine, methods, request))
                    {
                        if (showSettings)
                            app.OpenSettings();
                        Application.Run(app);
                    }
                }
            }
            catch (Exception error)
            {
                File.WriteAllText(Path.Combine(folder, "startup-error.txt"), error.ToString());
                if (showSettings)
                    MessageBox.Show("启动失败：" + error.Message, Name, MessageBoxButtons.OK,
                        MessageBoxIcon.Error);
            }
        }
    }

    private void OpenSettings()
    {
        if (window == null)
        {
            window = new SettingsWindow(icon, settings, inputMethods, SaveSettings);
            window.FormClosed += delegate { window = null; };
            window.Show();
        }

        if (window.WindowState == FormWindowState.Minimized)
            window.WindowState = FormWindowState.Normal;
        // A hidden launch can suppress the first native ShowWindow call.
        if (!IsWindowVisible(window.Handle))
            ShowWindow(window.Handle, ShowWindowInCurrentSize);
        window.Activate();
    }

    private void SaveSettings(SwitchSettings next)
    {
        next.Save(settingsPath);
        settings = next;
        engine.UseSettings(next);
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            openRequest.Unregister(null);
            dispatcher.Dispose();
            if (window != null)
                window.Dispose();
            tray.Visible = false;
            tray.Dispose();
            menu.Dispose();
            icon.Dispose();
        }
        base.Dispose(disposing);
    }
}

internal sealed class SettingsWindow : Form
{
    private static readonly Color Ink = Color.FromArgb(23, 35, 54);
    private static readonly Color Muted = Color.FromArgb(67, 81, 105);
    private static readonly Color Accent = Color.FromArgb(38, 83, 190);

    private readonly ComboBox exitInput = new ComboBox();
    private readonly ComboBox clickInput = new ComboBox();
    private readonly Label status = new Label();
    private readonly InputMethods inputMethods;
    private readonly ListView applications = new ListView();
    private readonly Button remove = new Button();
    private readonly Action<SwitchSettings> save;

    internal SettingsWindow(Icon icon, SwitchSettings settings, InputMethods inputMethods, Action<SwitchSettings> save)
    {
        this.save = save;
        this.inputMethods = inputMethods;
        Text = SwitchApplication.Name;
        Icon = icon;
        StartPosition = FormStartPosition.CenterScreen;
        Font = new Font("Microsoft YaHei UI", 10F);
        AutoScaleMode = AutoScaleMode.Font;
        ClientSize = new Size(670, 548);
        MinimumSize = new Size(565, 478);
        BackColor = Color.FromArgb(248, 250, 253);
        ForeColor = Ink;

        var layout = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 1,
            RowCount = 10,
            Padding = new Padding(24, 19, 24, 20)
        };
        for (int row = 0; row < layout.RowCount; row++)
            layout.RowStyles.Add(row == 7 ? new RowStyle(SizeType.Percent, 100F) :
                new RowStyle(SizeType.AutoSize));
        Controls.Add(layout);

        layout.Controls.Add(new Label
        {
            Text = "输入法切换设置",
            AutoSize = true,
            Font = new Font(Font.FontFamily, 18F, FontStyle.Bold),
            Margin = new Padding(0, 0, 0, 16)
        }, 0, 0);
        layout.Controls.Add(MakeLabel("切出名单软件后", true, 4), 0, 1);

        var exitRow = new TableLayoutPanel
        {
            Dock = DockStyle.Fill, AutoSize = true, ColumnCount = 2, Margin = new Padding(0, 0, 0, 10)
        };
        exitRow.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        exitRow.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        ConfigureChoice(exitInput, "切出后的默认输入法");
        exitInput.Margin = new Padding(0, 3, 10, 0);
        exitRow.Controls.Add(exitInput, 0, 0);
        var scan = new Button();
        ConfigureButton(scan, "扫描输入法", false);
        scan.Margin = new Padding(0);
        scan.Click += delegate
        {
            try
            {
                status.Text = "扫描完成，找到 " + RefreshChoices(Selected(exitInput), Selected(clickInput)) + " 个可用输入法。";
            }
            catch (Exception error)
            {
                MessageBox.Show(this, error.Message, "无法扫描输入法", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            }
        };
        exitRow.Controls.Add(scan, 1, 0);
        layout.Controls.Add(exitRow, 0, 2);

        layout.Controls.Add(MakeLabel("切入名单软件后", true, 4), 0, 3);
        ConfigureChoice(clickInput, "点击后的输入法");
        clickInput.Margin = new Padding(0, 0, 0, 14);
        layout.Controls.Add(clickInput, 0, 4);
        RefreshChoices(settings.Leave, settings.Enter);

        layout.Controls.Add(MakeLabel("自动切换软件名单", true, 4), 0, 5);
        layout.Controls.Add(MakeLabel("添加软件时，选择它的 .exe 文件或快捷方式。", false, 7), 0, 6);
        applications.Name = "Applications";
        applications.AccessibleName = "自动切换软件名单";
        applications.Dock = DockStyle.Fill;
        applications.Margin = new Padding(0);
        applications.View = View.Details;
        applications.HeaderStyle = ColumnHeaderStyle.Nonclickable;
        applications.FullRowSelect = true;
        applications.HideSelection = false;
        applications.MultiSelect = true;
        applications.BorderStyle = BorderStyle.FixedSingle;
        applications.Columns.Add("软件名称");
        applications.Columns.Add("程序文件");
        applications.SizeChanged += delegate { SizeColumns(); };
        applications.SelectedIndexChanged += delegate { remove.Enabled = applications.SelectedItems.Count > 0; };
        foreach (ApplicationRule app in settings.Apps)
            AddRow(app);
        layout.Controls.Add(applications, 0, 7);

        var actions = new TableLayoutPanel
        {
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            Dock = DockStyle.Fill,
            ColumnCount = 2,
            Margin = new Padding(0, 14, 0, 0)
        };
        actions.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));
        actions.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        var left = new FlowLayoutPanel { AutoSize = true, WrapContents = false, Margin = new Padding(0) };
        var right = new FlowLayoutPanel { AutoSize = true, WrapContents = false, Margin = new Padding(0) };

        var add = new Button();
        ConfigureButton(add, "添加软件…", false);
        add.Click += AddApplication;

        ConfigureButton(remove, "移除所选", false);
        remove.Enabled = false;
        remove.Click += delegate
        {
            while (applications.SelectedItems.Count > 0)
                applications.Items.Remove(applications.SelectedItems[0]);
            status.Text = "";
        };

        var cancel = new Button();
        ConfigureButton(cancel, "关闭", false);
        cancel.DialogResult = DialogResult.Cancel;
        cancel.Click += delegate { Close(); };

        var apply = new Button();
        ConfigureButton(apply, "保存", true);
        apply.Margin = new Padding(0);
        apply.Click += SaveChanges;
        AcceptButton = apply;
        CancelButton = cancel;

        left.Controls.Add(add);
        left.Controls.Add(remove);
        left.Controls.Add(CreateStartupSwitch());
        right.Controls.Add(cancel);
        right.Controls.Add(apply);
        actions.Controls.Add(left, 0, 0);
        actions.Controls.Add(right, 1, 0);
        layout.Controls.Add(actions, 0, 8);
        status.AutoSize = true;
        status.MinimumSize = new Size(0, 19);
        status.Margin = new Padding(0, 6, 0, 0);
        status.ForeColor = Muted;
        status.AccessibleName = "设置状态";
        layout.Controls.Add(status, 0, 9);
        ActiveControl = exitInput;
    }

    private CheckBox CreateStartupSwitch()
    {
        var registration = new StartupRegistration(
            Environment.GetFolderPath(Environment.SpecialFolder.Startup, Environment.SpecialFolderOption.DoNotVerify),
            Application.ExecutablePath);
        var toggle = new CheckBox
        {
            Text = "开机自启动",
            AccessibleDescription = "登录 Windows 后启动。勾选或取消后立即生效。",
            AutoSize = true,
            Margin = new Padding(9, 8, 0, 0)
        };
        try
        {
            toggle.Checked = registration.IsEnabled();
        }
        catch (Exception error)
        {
            toggle.Enabled = false;
            status.Text = "无法读取启动项：" + error.Message;
        }

        toggle.Click += delegate
        {
            try
            {
                registration.SetEnabled(toggle.Checked);
                status.Text = toggle.Checked ? "已开启登录自启动。" : "已关闭登录自启动。";
            }
            catch (Exception error)
            {
                toggle.Checked = !toggle.Checked;
                MessageBox.Show(this, error.Message, "无法更改启动项", MessageBoxButtons.OK,
                    MessageBoxIcon.Warning);
            }
        };
        return toggle;
    }


    private Label MakeLabel(string text, bool prominent, int gap)
    {
        return new Label
        {
            Text = text,
            Font = prominent ? new Font(Font, FontStyle.Bold) : Font,
            ForeColor = prominent ? Ink : Muted,
            AutoSize = true,
            Margin = new Padding(0, 0, 0, gap)
        };
    }

    private static void ConfigureButton(Button button, string text, bool primary)
    {
        button.Text = text;
        button.AutoSize = true;
        button.AutoSizeMode = AutoSizeMode.GrowAndShrink;
        button.MinimumSize = new Size(75, 34);
        button.Padding = new Padding(8, 2, 8, 2);
        button.Margin = new Padding(0, 0, 9, 0);
        if (primary)
        {
            button.FlatStyle = FlatStyle.Flat;
            button.FlatAppearance.BorderSize = 0;
            button.BackColor = Accent;
            button.ForeColor = Color.White;
        }
    }

    private void ConfigureChoice(ComboBox control, string name)
    {
        control.DropDownStyle = ComboBoxStyle.DropDownList;
        control.AccessibleName = name;
        control.Dock = DockStyle.Top;
        control.SelectionChangeCommitted += delegate { status.Text = ""; };
    }

    private int RefreshChoices(InputChoice leave, InputChoice enter)
    {
        IList<InputMethod> found = inputMethods.Scan();
        FillChoices(exitInput, "恢复进入前的输入法", leave, found);
        FillChoices(clickInput, "保留当前输入法", enter, found);
        return found.Count;
    }

    private static void FillChoices(ComboBox box, string unchanged, InputChoice selected, IList<InputMethod> methods)
    {
        box.BeginUpdate();
        try
        {
            box.Items.Clear();
            box.Items.Add(new LayoutChoice(InputChoice.Restore, unchanged));
            box.SelectedIndex = 0;
            foreach (InputMethod method in methods)
            {
                AddChoice(box, method, InputMode.Keep, method.HasModes ? " · 保持模式" : "", selected);
                if (method.HasModes)
                {
                    AddChoice(box, method, InputMode.Chinese, " · 中文模式", selected);
                    AddChoice(box, method, InputMode.English, " · 英文模式", selected);
                }
            }
            if (selected.Key.Length != 0 && box.SelectedIndex == 0)
                box.SelectedIndex = box.Items.Add(new LayoutChoice(selected, "此前选择的输入法当前不可用"));
        }
        finally
        {
            box.EndUpdate();
        }
    }

    private static void AddChoice(ComboBox box, InputMethod method, InputMode mode, string suffix, InputChoice selected)
    {
        var choice = new InputChoice(method.Key, mode);
        int index = box.Items.Add(new LayoutChoice(choice, method.Name + suffix));
        if (choice.SameAs(selected))
            box.SelectedIndex = index;
    }

    private static InputChoice Selected(ComboBox box)
    {
        return ((LayoutChoice)box.SelectedItem).Choice;
    }

    private void SizeColumns()
    {
        int width = applications.ClientSize.Width - SystemInformation.VerticalScrollBarWidth;
        applications.Columns[0].Width = Math.Max(120, width * 48 / 100);
        applications.Columns[1].Width = Math.Max(120, width - applications.Columns[0].Width);
    }

    private void AddApplication(object sender, EventArgs args)
    {
        using (var dialog = new OpenFileDialog
        {
            Title = "选择要加入名单的软件",
            Filter = "程序或快捷方式 (*.exe;*.lnk)|*.exe;*.lnk",
            CheckFileExists = true,
            DereferenceLinks = false,
            InitialDirectory = Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory)
        })
        {
            if (dialog.ShowDialog(this) != DialogResult.OK)
                return;

            try
            {
                string path = dialog.FileName;
                if (string.Equals(Path.GetExtension(path), ".lnk", StringComparison.OrdinalIgnoreCase))
                    path = ReadShortcutTarget(path);

                if (!File.Exists(path) ||
                    !string.Equals(Path.GetExtension(path), ".exe", StringComparison.OrdinalIgnoreCase))
                    throw new IOException("请选择能打开该软件的 .exe 文件或有效快捷方式。");

                string file = Path.GetFileName(path);
                if (string.Equals(file, Path.GetFileName(Application.ExecutablePath),
                    StringComparison.OrdinalIgnoreCase))
                    throw new IOException("请选择需要切换输入法的软件。");

                foreach (ListViewItem row in applications.Items)
                {
                    var entry = (ApplicationRule)row.Tag;
                    if (string.Equals(entry.FileName, file, StringComparison.OrdinalIgnoreCase))
                    {
                        row.Selected = true;
                        row.EnsureVisible();
                        MessageBox.Show(this, "这个软件已经在名单里。", Text, MessageBoxButtons.OK,
                            MessageBoxIcon.Information);
                        return;
                    }
                }

                string name = FileVersionInfo.GetVersionInfo(path).FileDescription;
                var item = AddRow(new ApplicationRule(
                    string.IsNullOrWhiteSpace(name) ? Path.GetFileNameWithoutExtension(path) : name, file));
                item.Selected = true;
                item.EnsureVisible();
                status.Text = "";
            }
            catch (Exception error)
            {
                MessageBox.Show(this, error.Message, "无法添加软件", MessageBoxButtons.OK,
                    MessageBoxIcon.Warning);
            }
        }
    }

    private static string ReadShortcutTarget(string path)
    {
        using (var shortcut = new ShellShortcut(path))
            return shortcut.TargetPath;
    }

    private ListViewItem AddRow(ApplicationRule app)
    {
        var row = new ListViewItem(new[] { app.Name, app.FileName }) { Tag = app };
        return applications.Items.Add(row);
    }

    private void SaveChanges(object sender, EventArgs args)
    {
        var items = new List<ApplicationRule>();
        foreach (ListViewItem row in applications.Items)
            items.Add((ApplicationRule)row.Tag);

        try
        {
            save(new SwitchSettings(Selected(clickInput), Selected(exitInput), items));
            status.Text = "设置已保存。";
        }
        catch (Exception error)
        {
            MessageBox.Show(this, error.Message, "无法保存设置", MessageBoxButtons.OK,
                MessageBoxIcon.Error);
        }
    }

    private sealed class LayoutChoice
    {
        internal readonly InputChoice Choice;
        private readonly string name;

        internal LayoutChoice(InputChoice choice, string name)
        {
            Choice = choice;
            this.name = name;
        }

        public override string ToString()
        {
            return name;
        }
    }
}

internal sealed class SwitchSettings
{
    internal readonly InputChoice Enter, Leave;
    internal readonly IList<ApplicationRule> Apps;
    private readonly HashSet<string> processNames;

    internal SwitchSettings(InputChoice enter, InputChoice leave, List<ApplicationRule> apps)
    {
        Enter = enter;
        Leave = leave;
        Apps = apps.AsReadOnly();
        processNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (ApplicationRule app in Apps)
            processNames.Add(Path.GetFileNameWithoutExtension(app.FileName));
    }

    internal bool Includes(string processName)
    {
        return processNames.Contains(processName);
    }

    internal static SwitchSettings Load(string path, InputMethods methods)
    {
        if (!File.Exists(path))
            return new SwitchSettings(methods.DefaultTarget(), InputChoice.Restore, new List<ApplicationRule>
            {
                new ApplicationRule("SketchUp", "SketchUp.exe"),
                new ApplicationRule("AutoCAD", "acad.exe"),
                new ApplicationRule("Adobe Photoshop", "Photoshop.exe"),
                new ApplicationRule("Adobe Illustrator", "Illustrator.exe"),
                new ApplicationRule("Adobe Acrobat", "Acrobat.exe"),
                new ApplicationRule("Adobe Acrobat Reader", "AcroRd32.exe")
            });

        XElement root = XDocument.Load(path).Root;
        if (root == null || root.Name != "settings")
            throw new InvalidDataException("设置文件格式无效。");
        InputChoice enter = ReadChoice(root, "click") ?? methods.DefaultTarget();
        InputChoice leave = ReadChoice(root, "exit");
        if (leave == null)
        {
            uint legacy;
            leave = uint.TryParse((string)root.Attribute("defaultLayout"), NumberStyles.HexNumber,
                CultureInfo.InvariantCulture, out legacy) ? methods.LegacyChoice(legacy) : InputChoice.Restore;
        }

        var apps = new List<ApplicationRule>();
        foreach (XElement element in root.Elements("application"))
        {
            string name = (string)element.Attribute("name");
            string file = (string)element.Attribute("file");
            if (string.IsNullOrWhiteSpace(name) || string.IsNullOrWhiteSpace(file) ||
                file != Path.GetFileName(file) || !file.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException("设置文件中的软件条目无效。");
            apps.Add(new ApplicationRule(name, file));
        }
        return new SwitchSettings(enter, leave, apps);
    }

    private static InputChoice ReadChoice(XElement root, string attribute)
    {
        string key = (string)root.Attribute(attribute);
        if (key == null)
            return null;
        InputMode mode;
        if (!Enum.TryParse((string)root.Attribute(attribute + "Mode"), out mode) || !Enum.IsDefined(typeof(InputMode), mode))
            mode = InputMode.Keep;
        return new InputChoice(key, mode);
    }

    internal void Save(string path)
    {
        var root = new XElement("settings",
            new XAttribute("click", Enter.Key), new XAttribute("clickMode", Enter.Mode),
            new XAttribute("exit", Leave.Key), new XAttribute("exitMode", Leave.Mode));
        foreach (ApplicationRule app in Apps)
            root.Add(new XElement("application", new XAttribute("name", app.Name),
                new XAttribute("file", app.FileName)));

        string temporary = path + ".tmp";
        try
        {
            new XDocument(root).Save(temporary);
            if (File.Exists(path))
                File.Replace(temporary, path, null);
            else
                File.Move(temporary, path);
        }
        finally
        {
            if (File.Exists(temporary))
                File.Delete(temporary);
        }
    }
}

internal sealed class ApplicationRule
{
    internal readonly string Name;
    internal readonly string FileName;

    internal ApplicationRule(string name, string fileName)
    {
        Name = name;
        FileName = fileName;
    }
}

