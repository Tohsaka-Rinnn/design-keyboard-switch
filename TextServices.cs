using System;
using System.Runtime.InteropServices;

internal static class TextServices
{
    internal const uint InputProcessor = 1, KeyboardLayout = 2, Enabled = 2;
    internal const uint ForSession = 0x20000000, QueueUntilLanguageMatches = 4;
    internal static readonly Guid KeyboardCategory = new Guid("34745c63-b2f0-4784-8b67-5e12c8701a31");

    internal static object Open()
    {
        return Activator.CreateInstance(Type.GetTypeFromCLSID(new Guid("33c53a50-f456-4884-b049-85fd643ecfed")));
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct Profile
    {
        internal uint Type;
        internal ushort Language;
        internal Guid ClassId, Id, Category;
        internal IntPtr Substitute;
        internal uint Capabilities;
        internal IntPtr Layout;
        internal uint Flags;
    }

    [ComImport, Guid("71c6e74c-0f28-11d8-a82a-00065b84435c"),
        InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    internal interface ProfileManager
    {
        [PreserveSig] int ActivateProfile(uint type, ushort language, ref Guid classId, ref Guid profile,
            IntPtr layout, uint flags);
        [PreserveSig] int DeactivateProfile(uint type, ushort language, ref Guid classId, ref Guid profile,
            IntPtr layout, uint flags);
        [PreserveSig] int GetProfile(uint type, ushort language, ref Guid classId, ref Guid profile,
            IntPtr layout, out Profile value);
        [PreserveSig] int EnumProfiles(ushort language, out ProfileEnumerator enumerator);
        // The following three vtable slots are unused.
        [PreserveSig] int ReservedReleaseInputProcessor();
        [PreserveSig] int ReservedRegisterProfile();
        [PreserveSig] int ReservedUnregisterProfile();
        [PreserveSig] int GetActiveProfile(ref Guid category, out Profile profile);
    }

    [ComImport, Guid("71c6e74d-0f28-11d8-a82a-00065b84435c"),
        InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    internal interface ProfileEnumerator
    {
        [PreserveSig] int Clone(out ProfileEnumerator result);
        [PreserveSig] int Next(uint count, out Profile profile, out uint fetched);
    }

    [ComImport, Guid("1f02b6c5-7842-4ee6-8a0b-9a24183a95ca"),
        InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    internal interface ProfileNames
    {
        // Preserve the native vtable offsets. This interface is used only to read names.
        [PreserveSig] int ReservedRegister();
        [PreserveSig] int ReservedUnregister();
        [PreserveSig] int ReservedAddLanguageProfile();
        [PreserveSig] int ReservedRemoveLanguageProfile();
        [PreserveSig] int ReservedEnumInputProcessorInfo();
        [PreserveSig] int ReservedGetDefaultLanguageProfile();
        [PreserveSig] int ReservedSetDefaultLanguageProfile();
        [PreserveSig] int ReservedActivateLanguageProfile();
        [PreserveSig] int ReservedGetActiveLanguageProfile();
        [PreserveSig] int GetLanguageProfileDescription(ref Guid classId, ushort language, ref Guid profile,
            [MarshalAs(UnmanagedType.BStr)] out string name);
    }
}

