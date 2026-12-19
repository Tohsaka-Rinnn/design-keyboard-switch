using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows.Forms;
using Microsoft.Win32;

internal enum InputMode { Keep, Chinese, English }

internal sealed class InputChoice
{
    internal static readonly InputChoice Restore = new InputChoice("", InputMode.Keep);
    internal readonly string Key;
    internal readonly InputMode Mode;

    internal InputChoice(string key, InputMode mode)
    {
        Key = key;
        Mode = mode;
    }

    internal bool SameAs(InputChoice other)
    {
        return other != null && StringComparer.OrdinalIgnoreCase.Equals(Key, other.Key) && Mode == other.Mode;
    }
}

internal sealed class InputMethod
{
    internal const uint UsKeyboard = 0x04090409;
    internal readonly string Key, Name;
    internal readonly ushort Language;
    internal readonly IntPtr Layout;
    internal readonly Guid ClassId, ProfileId;
    internal readonly bool HasModes;

    internal InputMethod(IntPtr layout, string name) : this(layout, name, ImmIsIME(layout)) { }

    internal InputMethod(IntPtr layout, string name, bool ime)
    {
        Key = LayoutKey(unchecked((uint)layout.ToInt64()));
        Layout = layout;
        Language = unchecked((ushort)layout.ToInt64());
        Name = name;
        HasModes = ime && IsChinese(Language);
    }

    internal InputMethod(TextServices.Profile profile, string name)
    {
        Language = profile.Language;
        ClassId = profile.ClassId;
        ProfileId = profile.Id;
        Key = ProfileKey(profile);
        Name = name;
        HasModes = IsChinese(Language);
    }

    internal static string LayoutKey(uint layout) { return "hkl:" + layout.ToString("X8"); }

    internal static string ProfileKey(TextServices.Profile profile)
    {
        return "tip:" + profile.Language.ToString("X4") + ":" + profile.ClassId.ToString("B") + profile.Id.ToString("B");
    }

    private static bool IsChinese(ushort language) { return (language & 0x03FF) == 4; }

    [DllImport("imm32.dll")]
    private static extern bool ImmIsIME(IntPtr layout);
}

internal sealed class InputMethods : IDisposable
{
    private readonly object service;
    private readonly TextServices.ProfileManager manager;
    private List<InputMethod> methods;

    internal InputMethods()
    {
        try
        {
            service = TextServices.Open();
            manager = (TextServices.ProfileManager)service;
        }
        catch (COMException)
        {
            // InputLanguage still enumerates legacy keyboards if TSF is unavailable.
        }
        catch (InvalidCastException)
        {
            // InputLanguage still enumerates legacy keyboards if TSF is unavailable.
        }
        Scan();
    }

    internal IList<InputMethod> Scan()
    {
        var result = new List<InputMethod>();
        var layoutEntries = new HashSet<uint>();
        if (manager != null)
        {
            try
            {
                AddTextServices(result, layoutEntries);
            }
            catch (COMException)
            {
                // A failing text service must not prevent loading ordinary keyboards.
            }
        }

        foreach (InputLanguage language in InputLanguage.InstalledInputLanguages)
        {
            var layout = unchecked((uint)language.Handle.ToInt64());
            if (layoutEntries.Contains(layout))
                continue;

            string description = LegacyDescription(language.Handle);
            // Windows also reports an anonymous HKL for a TSF profile. A real legacy IME
            // has its own description and must remain selectable next to a TSF IME.
            bool isAnonymous = description.Length == 0 && (layout >> 16) == (layout & 0xFFFF);
            if (isAnonymous && result.Any(method => method.ClassId != Guid.Empty && method.Language == (ushort)layout))
                continue;

            Add(result, new InputMethod(language.Handle, description.Length == 0 ? LayoutName(language, language.Handle) : description));
        }

        methods = result;
        return methods.AsReadOnly();
    }

    private void AddTextServices(List<InputMethod> result, HashSet<uint> layoutEntries)
    {
        var names = (TextServices.ProfileNames)service;
        var userTips = GetUserTips();
        TextServices.ProfileEnumerator profiles;
        if (manager.EnumProfiles(0, out profiles) != 0 || profiles == null)
            return;

        try
        {
            TextServices.Profile profile;
            uint fetched;
            while (profiles.Next(1, out profile, out fetched) == 0 && fetched == 1)
            {
                if (profile.Type == TextServices.KeyboardLayout)
                {
                    if ((profile.Flags & TextServices.Enabled) == 0 || profile.Layout == IntPtr.Zero)
                        continue;
                    var layout = unchecked((uint)profile.Layout.ToInt64());
                    layoutEntries.Add(layout);
                    var activeLayout = InputLanguage.InstalledInputLanguages.Cast<InputLanguage>()
                        .FirstOrDefault(item => item.Handle == profile.Layout);
                    string legacyName = LegacyDescription(profile.Layout);
                    Add(result, new InputMethod(profile.Layout, legacyName.Length == 0 ?
                        LayoutName(activeLayout, profile.Layout) : legacyName));
                }
                else if (profile.Type == TextServices.InputProcessor && profile.Category == TextServices.KeyboardCategory &&
                    ((profile.Flags & TextServices.Enabled) != 0 ||
                    userTips.Contains(InputMethod.ProfileKey(profile).Substring(4))))
                {
                    string name;
                    if (names.GetLanguageProfileDescription(ref profile.ClassId, profile.Language, ref profile.Id,
                        out name) != 0 || string.IsNullOrWhiteSpace(name))
                        name = LanguageName(profile.Language) + " 输入法";
                    Add(result, new InputMethod(profile, name));
                }
            }
        }
        finally
        {
            Marshal.ReleaseComObject(profiles);
        }
    }

    private static HashSet<string> GetUserTips()
    {
        var ids = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        using (var root = Registry.CurrentUser.OpenSubKey(@"Control Panel\International\User Profile"))
        {
            if (root == null)
                return ids;
            foreach (string language in root.GetSubKeyNames())
            {
                using (var key = root.OpenSubKey(language))
                {
                    if (key == null)
                        continue;
                    foreach (string name in key.GetValueNames())
                        if (name.Length > 5 && name[4] == ':' && Convert.ToString(key.GetValue(name)) == "1")
                            ids.Add(name);
                }
            }
        }
        return ids;
    }

    private static void Add(List<InputMethod> result, InputMethod method)
    {
        if (!result.Any(entry => StringComparer.OrdinalIgnoreCase.Equals(entry.Key, method.Key)))
            result.Add(method);
    }

    private static string LayoutName(InputLanguage language, IntPtr layout)
    {
        if (unchecked((uint)layout.ToInt64()) == InputMethod.UsKeyboard)
            return "英语（美国） · 美式键盘（ENG）";
        string name = LanguageName(unchecked((ushort)layout.ToInt64()));
        if (language == null)
            return name + " 键盘";
        try { return name + " · " + language.LayoutName; }
        catch (CultureNotFoundException) { return name + " 键盘"; }
    }

    private static string LanguageName(ushort id)
    {
        try { return CultureInfo.GetCultureInfo(id).NativeName; }
        catch (CultureNotFoundException) { return "语言 " + id.ToString("X4"); }
    }

    private static string LegacyDescription(IntPtr layout)
    {
        var text = new StringBuilder(128);
        return ImmGetDescription(layout, text, (uint)text.Capacity) == 0 ? "" : text.ToString();
    }

    internal InputMethod Find(string key)
    {
        return methods.FirstOrDefault(entry => StringComparer.OrdinalIgnoreCase.Equals(entry.Key, key));
    }

    internal InputMethod FromLayout(uint layout)
    {
        var direct = Find(InputMethod.LayoutKey(layout));
        if (direct != null)
            return direct;

        TextServices.Profile active;
        try
        {
            var category = TextServices.KeyboardCategory;
            if (manager != null && manager.GetActiveProfile(ref category, out active) == 0 &&
                active.Type == TextServices.InputProcessor && active.Language == (ushort)layout)
            {
                var matched = Find(InputMethod.ProfileKey(active));
                if (matched != null)
                    return matched;
            }
        }
        catch (COMException)
        {
            // The current legacy HKL can still be restored.
        }
        var profiles = methods.Where(entry => entry.Language == (ushort)layout && entry.ClassId != Guid.Empty).ToList();
        return profiles.Count == 1 ? profiles[0] : null;
    }

    internal InputChoice LegacyChoice(uint layout)
    {
        if (layout == 0)
            return InputChoice.Restore;
        var method = FromLayout(layout);
        return new InputChoice(method == null ? InputMethod.LayoutKey(layout) : method.Key, InputMode.Keep);
    }

    internal InputChoice DefaultTarget()
    {
        var english = Find(InputMethod.LayoutKey(InputMethod.UsKeyboard));
        if (english != null)
            return new InputChoice(english.Key, InputMode.Keep);
        var chinese = methods.FirstOrDefault(entry => entry.HasModes);
        return chinese == null ? InputChoice.Restore : new InputChoice(chinese.Key, InputMode.English);
    }

    internal bool Activate(InputMethod method)
    {
        if (manager == null)
            return false;
        Guid clsid = method.ClassId, profile = method.ProfileId;
        try
        {
            return manager.ActivateProfile(TextServices.InputProcessor, method.Language, ref clsid, ref profile,
                IntPtr.Zero, TextServices.ForSession | TextServices.QueueUntilLanguageMatches) == 0;
        }
        catch (COMException)
        {
            return false;
        }
    }

    public void Dispose()
    {
        if (service != null)
            Marshal.ReleaseComObject(service);
    }

    [DllImport("imm32.dll", CharSet = CharSet.Unicode)]
    private static extern uint ImmGetDescription(IntPtr layout, StringBuilder description, uint capacity);
}

