using SoundNation.App.Services;
using SoundNation.Core.Localization;

namespace SoundNation.App.Setup;

/// <summary>
/// Where to get a virtual cable. SoundNation neither contains nor downloads one.
/// </summary>
internal static class VirtualCable
{
    /// <summary>The page of VB-Audio, who make VB-CABLE.</summary>
    internal static readonly Uri MakerPage = new("https://vb-audio.com/Cable/");

    /// <summary>
    /// Opens the maker's page in the user's browser. Only for a click on a button that says so.
    /// </summary>
    /// <param name="services">The app's services.</param>
    public static async Task OpenMakerPageAsync(AppServices services)
    {
        if (!await services.Dialogs.OpenAsync(MakerPage))
        {
            services.Notices.Show(Texts.Cable_BrowserFailed.With(MakerPage));
        }
    }
}
