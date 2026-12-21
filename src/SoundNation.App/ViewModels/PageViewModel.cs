namespace SoundNation.App.ViewModels;

/// <summary>
/// A page shown in the main window's content area.
/// </summary>
internal abstract class PageViewModel : ViewModelBase
{
    /// <summary>
    /// Called each time the user navigates to the page, so a page does its work only once it is shown.
    /// </summary>
    public virtual void OnNavigatedTo()
    {
    }
}
