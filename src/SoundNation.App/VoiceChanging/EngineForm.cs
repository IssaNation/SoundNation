using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Media;
using FluentAvalonia.UI.Controls;
using SoundNation.App.Controls;
using SoundNation.App.Services;
using SoundNation.Core.Localization;
using SoundNation.Core.VoiceChanging.Fetching;

namespace SoundNation.App.VoiceChanging;

/// <summary>
/// What the user should know before the engine of the voice changer is downloaded, and where it goes.
/// </summary>
internal sealed class EngineForm : StackPanel
{
    private static readonly Uri CudaTerms = new("https://docs.nvidia.com/cuda/eula/index.html");

    private readonly IDialogs _dialogs;
    private readonly Func<Task<EngineOffer?>> _change;
    private readonly TextBlock _space = NewText(null);
    private readonly TextBlock _path = NewText(null);
    private readonly TextBlock _problem = NewText(null);
    private readonly Button _changeButton = new() { Name = "ChangePlaceButton", Content = Texts.Engine_Change };
    private EnginePlace _place;
    private bool _isChanging;

    /// <param name="offer">Where it would go.</param>
    /// <param name="list">The parts of the engine.</param>
    /// <param name="dialogs">Opens the websites.</param>
    /// <param name="change">Asks for another folder and looks at it. It gives <see langword="null"/> if the user chose none.</param>
    public EngineForm(EngineOffer offer, EngineList list, IDialogs dialogs, Func<Task<EngineOffer?>> change)
    {
        ArgumentNullException.ThrowIfNull(offer);
        ArgumentNullException.ThrowIfNull(list);
        ArgumentNullException.ThrowIfNull(dialogs);
        ArgumentNullException.ThrowIfNull(change);

        _place = offer.Place;
        _dialogs = dialogs;
        _change = change;
        Spacing = 12;
        AutomationProperties.SetName(_changeButton, Texts.Engine_ChangeName);
        _changeButton.Click += async (_, _) => await ChangeAsync();
        foreach (var text in new[] { _path, _problem })
        {
            LiveText.SetIsOn(text, true);
        }

        var sources = new Expander
        {
            Name = "SourcesExpander",
            Header = NewText(Texts.Engine_Sources),
            Content = NewSources(list),
            HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Stretch,
        };
        AutomationProperties.SetName(sources, Texts.Engine_Sources);
        Children.AddRange(
        [
            NewText(Texts.Engine_FormWhat),
            NewText(Texts.Engine_FormSize.With(FileSize.Describe(list.DownloadBytes), FileSize.Describe(list.InstalledBytes))),
            _space,
            _path,
            _problem,
            _changeButton,
            sources,
            NewText(Texts.Engine_Rules),
            NewText(Texts.Engine_Servers),
        ]);

        Dialog = new()
        {
            Title = Texts.Engine_FormTitle,
            Content = this,
            PrimaryButtonText = Texts.Updates_Download,
            CloseButtonText = Texts.Common_Cancel,
            DefaultButton = FAContentDialogButton.Primary,
        };
        Refresh();
    }

    /// <summary>Gets the dialog around it. While the engine cannot be in the folder, there is nothing to confirm.</summary>
    public FAContentDialog Dialog { get; }

    /// <summary>Gets the place that the user agreed to.</summary>
    public string Home => _place.Home;

    /// <summary>
    /// Gets the website that a part is from, by the name that people know.
    /// </summary>
    internal static string SiteOf(EnginePart part)
    {
        var host = new Uri(part.Url).Host;
        return host switch
        {
            "files.pythonhosted.org" => "pypi.org",
            "raw.githubusercontent.com" => "github.com",
            _ => string.Join('.', host.Split('.')[^2..]),
        };
    }

    /// <summary>
    /// Makes a link to a website.
    /// </summary>
    internal static HyperlinkButton NewLink(IDialogs dialogs, string text, Uri address)
    {
        // Its text begins where the text above it does.
        var link = new HyperlinkButton { Content = NewText(text), Padding = new(4, 2), Margin = new(-4, 0, 0, 0) };
        AutomationProperties.SetName(link, text);
        link.Click += (_, _) => _ = dialogs.OpenAsync(address);
        return link;
    }

    private static TextBlock NewText(string? text) => new() { Text = text, TextWrapping = TextWrapping.Wrap };

    private static bool IsOfMany(string site) => site is "github.com" or "huggingface.co";

    // The page of the project, where a website has many.
    private static Uri PageOf(EnginePart part) =>
        new($"https://{SiteOf(part)}{(IsOfMany(SiteOf(part)) ? string.Concat(new Uri(part.Url).Segments[..3]).TrimEnd('/') : "/")}");

    private StackPanel NewSources(EngineList list)
    {
        var sources = new StackPanel { Spacing = 12 };

        // What is on the websites of many projects is all RVC's. The small packages come last, because there are so many of them.
        foreach (var parts in list.Parts.GroupBy(part => IsOfMany(SiteOf(part)) ? "RVC" : SiteOf(part)).OrderBy(parts => parts.Key == "pypi.org"))
        {
            var licenses = string.Join(", ", parts.Select(part => part.License).Distinct().Order(StringComparer.Ordinal));
            var names = string.Join(", ", parts.Select(part => $"{part.Name} {part.Version}").Distinct());
            var source = new StackPanel
            {
                Children =
                {
                    NewText(parts.Key == "pypi.org"
                        ? TextFormat.Count(parts.Count(), Texts.Engine_PackagesOne, Texts.Engine_PackagesOther, licenses)
                        : Texts.Engine_Part.With(names, licenses)),
                },
            };
            source.Children.AddRange(parts.DistinctBy(PageOf).Select(part => NewLink(_dialogs, Texts.Engine_OpenSite.With(SiteOf(part)), PageOf(part))));
            if (parts.Key == "pytorch.org")
            {
                source.Children.Add(NewText(Texts.Engine_Cuda));
                source.Children.Add(NewLink(_dialogs, Texts.Engine_CudaTerms, CudaTerms));
            }

            sources.Children.Add(source);
        }

        return sources;
    }

    private async Task ChangeAsync()
    {
        if (_isChanging)
        {
            return;
        }

        // The button stays as it is, because the focus is on it.
        _isChanging = true;
        Refresh();
        try
        {
            _place = (await _change())?.Place ?? _place;
        }
        finally
        {
            _isChanging = false;
            Refresh();
        }
    }

    private void Refresh()
    {
        var needed = FileSize.Describe(_place.NeededBytes);
        _space.Text = _place.FreeBytes is { } free ? Texts.Engine_FormSpace.With(needed, FileSize.Describe(free)) : Texts.Engine_FormSpaceUnknown.With(needed);
        _path.Text = Texts.Engine_FormPlace.With(_place.Home);
        _problem.Text = FetchTexts.Describe(_place.Problem);
        _problem.IsVisible = _problem.Text is not null;
        Dialog.IsPrimaryButtonEnabled = _place.Problem == PlaceProblem.None && !_isChanging;
    }
}
