namespace SoundNation.App.ViewModels;

/// <summary>
/// A page shown in the main window's content area. It is made once and kept while the app runs.
/// </summary>
internal abstract class PageViewModel : ViewModelBase
{
    /// <summary>
    /// Called each time the page is shown, so a page does its work only then. Register with the poll here.
    /// </summary>
    public virtual void OnNavigatedTo()
    {
    }

    /// <summary>
    /// Called each time another page takes this one's place.
    /// </summary>
    public virtual void OnNavigatedFrom()
    {
    }
}
