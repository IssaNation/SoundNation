using CommunityToolkit.Mvvm.ComponentModel;

namespace SoundNation.App.ViewModels;

/// <summary>
/// The base of every view model: change notification through CommunityToolkit.Mvvm's source generators.
/// </summary>
internal abstract class ViewModelBase : ObservableObject;
