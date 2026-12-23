using System.Collections.Immutable;
using Avalonia.Controls;
using Avalonia.Media;
using FluentAvalonia.UI.Controls;
using SoundNation.App.Controls;
using SoundNation.App.Services;
using SoundNation.Core.Localization;
using SoundNation.Core.VoiceChanging.Fetching;

namespace SoundNation.App.VoiceChanging;

/// <summary>
/// Which of the free voices the user wants, where they are from, and what to keep in mind about them.
/// </summary>
internal sealed class FreeVoicesForm : StackPanel
{
    private static readonly Uri VoicesPage = new("https://huggingface.co/Nekochu/RVC-VCTK_Voice-sample");
    private static readonly Uri RecordingsPage = new("https://doi.org/10.7488/ds/2645");

    // Only those that can be chosen: the others are there already.
    private readonly List<(CatalogVoice Voice, CheckBox Choice)> _choices = [];
    private readonly TextBlock _size = NewText(null);

    /// <param name="catalog">The voices.</param>
    /// <param name="isThere">Tells whether there is a voice with a name already.</param>
    /// <param name="dialogs">Opens the websites.</param>
    public FreeVoicesForm(VoiceCatalog catalog, Func<string, bool> isThere, IDialogs dialogs)
    {
        ArgumentNullException.ThrowIfNull(catalog);
        ArgumentNullException.ThrowIfNull(isThere);
        ArgumentNullException.ThrowIfNull(dialogs);

        Spacing = 12;

        // Beside the lines there is room for the scroll bar.
        var list = new StackPanel { Margin = new(0, 0, 16, 0) };
        foreach (var voice in catalog.Voices)
        {
            var isDone = isThere(voice.Name);
            var choice = VoiceForm.NewChoice(isDone ? Texts.FreeVoices_There.With(voice.Name) : Texts.VoiceChanger_NameAndSize.With(voice.Name, FileSize.Describe(voice.Bytes)), isDone);
            choice.IsEnabled = !isDone;
            choice.IsCheckedChanged += (_, _) => Refresh();
            list.Children.Add(choice);
            if (!isDone)
            {
                _choices.Add((voice, choice));
            }
        }

        LiveText.SetIsOn(_size, true);
        Children.AddRange(
        [
            new ScrollViewer { MaxHeight = 180, Content = list },
            _size,
            NewText(Texts.FreeVoices_People),
            NewText(Texts.FreeVoices_Voices),
            EngineForm.NewLink(dialogs, Texts.Engine_OpenSite.With("huggingface.co"), VoicesPage),
            NewText(Texts.FreeVoices_Recordings),
            EngineForm.NewLink(dialogs, Texts.Engine_OpenSite.With("doi.org"), RecordingsPage),
        ]);
        Dialog = new()
        {
            Title = Texts.FreeVoices_Title,
            Content = this,
            PrimaryButtonText = Texts.Updates_Download,
            CloseButtonText = Texts.Common_Cancel,
            DefaultButton = FAContentDialogButton.Primary,
        };
        Refresh();
    }

    /// <summary>Gets the dialog around it. Without a voice there is nothing to confirm.</summary>
    public FAContentDialog Dialog { get; }

    /// <summary>Gets the voices the user wants.</summary>
    public ImmutableArray<CatalogVoice> Chosen => [.. _choices.Where(line => line.Choice.IsChecked == true).Select(line => line.Voice)];

    private static TextBlock NewText(string? text) => new() { Text = text, TextWrapping = TextWrapping.Wrap };

    private void Refresh()
    {
        var chosen = Chosen;
        _size.Text = TextFormat.Count(chosen.Length, Texts.VoiceChanger_SizeOne, Texts.VoiceChanger_SizeOther, FileSize.Describe(chosen.Sum(voice => voice.Bytes)));
        Dialog.IsPrimaryButtonEnabled = !chosen.IsEmpty;
    }
}
