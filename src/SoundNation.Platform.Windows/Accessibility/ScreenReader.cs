using System.Runtime.InteropServices;
using System.Runtime.InteropServices.Marshalling;

namespace SoundNation.Platform.Windows.Accessibility;

/// <summary>
/// Has a screen reader such as Narrator say something, whatever the user is doing in the window.
/// </summary>
public static partial class ScreenReader
{
    // Something other than an item that came or went, or an action that ended. Everything is said, one after another.
    private const int OtherKind = 4;
    private const int SayAll = 2;

    /// <summary>
    /// Says a text. Nothing happens when no screen reader or similar program is running.
    /// </summary>
    /// <param name="window">The handle of the window it is about, on whose thread this must be called.</param>
    /// <param name="text">The text.</param>
    public static void Say(nint window, string text)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(text);
        if (UiaClientsAreListening())
        {
            // It is only heard or not, so there is nothing to do about a failure.
            _ = UiaRaiseNotificationEvent(new Voice(window), OtherKind, SayAll, text, "SoundNation");
        }
    }

    [LibraryImport("UIAutomationCore.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool UiaClientsAreListening();

    [LibraryImport("UIAutomationCore.dll")]
    private static partial int UiaHostProviderFromHwnd(nint window, out nint provider);

    [LibraryImport("UIAutomationCore.dll")]
    private static partial int UiaRaiseNotificationEvent(
        IRawElementProviderSimple provider,
        int kind,
        int processing,
        [MarshalAs(UnmanagedType.BStr)] string text,
        [MarshalAs(UnmanagedType.BStr)] string activity);

    /// <summary>UI Automation's interface of the same name, with the methods in its order.</summary>
    [GeneratedComInterface]
    [Guid("d6dd68d1-86fd-4332-8666-9abedea2d24c")]
    internal partial interface IRawElementProviderSimple
    {
        int GetProviderOptions();

        nint GetPatternProvider(int pattern);

        void GetPropertyValue(int property, nint result);

        nint GetHostRawElementProvider();
    }

    // Stands for the window, which is all that UI Automation needs to know who speaks.
    [GeneratedComClass]
    internal sealed partial class Voice(nint window) : IRawElementProviderSimple
    {
        // Not 1, which is a client's: Windows then reports success, and no screen reader hears anything.
        private const int ServerSideProvider = 2;

        public int GetProviderOptions() => ServerSideProvider;

        public nint GetPatternProvider(int pattern) => 0;

        // An empty variant: ask the window.
        public unsafe void GetPropertyValue(int property, nint result) => *(ComVariant*)result = default;

        public nint GetHostRawElementProvider()
        {
            Marshal.ThrowExceptionForHR(UiaHostProviderFromHwnd(window, out var provider));
            return provider;
        }
    }
}
