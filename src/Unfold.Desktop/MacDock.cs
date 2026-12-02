using System.Runtime.InteropServices;
using Avalonia.Controls;

namespace Unfold.Desktop;

/// <summary>Shows Unfold in the Dock only while the settings window is open; otherwise it stays a menu-bar app
/// so the pet keeps joining other apps' full-screen Spaces.</summary>
internal static class MacDock
{
    // NSApplicationActivationPolicy (NSRunningApplication.h).
    internal const nint Regular = 0, Accessory = 1;

    internal static bool Follow(Window window)
    {
        // Headless tests also run on Macs, but do not own an AppKit application.
        if (!OperatingSystem.IsMacOS() || !MacPetWindow.HasNativeHandle(window.TryGetPlatformHandle())) return false;
        var application = Application();
        return application != 0 && SetPolicy(application, Selector("setActivationPolicy:"), window.IsVisible ? Regular : Accessory);
    }

    internal static nint? Policy() =>
        OperatingSystem.IsMacOS() && Application() is var application and not 0 ? GetPolicy(application, Selector("activationPolicy")) : null;

    private static nint Application() => Send(Class("NSApplication"), Selector("sharedApplication"));

    [DllImport("/usr/lib/libobjc.A.dylib", EntryPoint = "objc_getClass")]
    private static extern nint Class(string name);
    [DllImport("/usr/lib/libobjc.A.dylib", EntryPoint = "sel_registerName")]
    private static extern nint Selector(string name);
    [DllImport("/usr/lib/libobjc.A.dylib", EntryPoint = "objc_msgSend")]
    private static extern nint Send(nint receiver, nint selector);
    [DllImport("/usr/lib/libobjc.A.dylib", EntryPoint = "objc_msgSend")]
    private static extern nint GetPolicy(nint receiver, nint selector);
    [DllImport("/usr/lib/libobjc.A.dylib", EntryPoint = "objc_msgSend")]
    [return: MarshalAs(UnmanagedType.I1)]
    private static extern bool SetPolicy(nint receiver, nint selector, nint policy);
}
