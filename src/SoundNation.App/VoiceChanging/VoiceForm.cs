using System.Collections.Immutable;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Media;
using FluentAvalonia.UI.Controls;
using SoundNation.App.Controls;
using SoundNation.App.Services;
using SoundNation.App.Setup;
using SoundNation.Core.Localization;
using SoundNation.Core.VoiceChanging;

namespace SoundNation.App.VoiceChanging;

/// <summary>
/// What the user says about voices before they are added: what to call a single one or which of several they want, and where they are from.
/// </summary>
internal sealed class VoiceForm : StackPanel
{
    private readonly ImmutableArray<NewVoice> _voices;
    private readonly Func<string, bool> _isTaken;
    private readonly TextBox _name = NewBox(Texts.Common_Name, null, VoiceLibrary.MaxNameLength);
    private readonly TextBlock _nameProblem = NewText(null);
    private readonly TextBlock _size = NewText(null);
    private readonly TextBox _origin = NewBox(Texts.VoiceChanger_From, Texts.VoiceChanger_FromHint, 200);

    // None for a single voice.
    private readonly List<CheckBox> _choices = [];
    private readonly CheckBox _all = new() { Content = NewText(Texts.VoiceChanger_All) };

    /// <param name="voices">The voices that were found, at least one.</param>
    /// <param name="isTaken">Tells whether another voice has a name.</param>
    public VoiceForm(ImmutableArray<NewVoice> voices, Func<string, bool> isTaken)
    {
        ArgumentOutOfRangeException.ThrowIfZero(voices.Length);
        ArgumentNullException.ThrowIfNull(isTaken);

        _voices = voices;
        _isTaken = isTaken;
        Spacing = 12;
        if (voices is [var only])
        {
            _name.Text = only.Name;
            LiveText.SetIsOn(_nameProblem, true);
            LiveText.SetFollowsTyping(_nameProblem, true);
            Children.Add(NewField(_name, _nameProblem));
        }
        else
        {
            // A training leaves many files that are all nearly the same voice. Those that somebody made a preset of are the good ones.
            var hasPresets = voices.Any(voice => voice.IsPreset);
            _choices.AddRange(voices.Select(voice => NewChoice(Texts.VoiceChanger_NameAndSize.With(voice.Name, FileSize.Describe(voice.Bytes)), voice.IsPreset || !hasPresets)));
            AutomationProperties.SetName(_all, Texts.VoiceChanger_All);
            _all.Click += (_, _) =>
            {
                // Each of them changes this box too, as soon as it is changed.
                var isChosen = _all.IsChecked == true;
                _choices.ForEach(choice => choice.IsChecked = isChosen);
            };
            Children.Add(_all);

            // With many of them, the rest of the dialog stays in view.
            var list = new StackPanel();
            list.Children.AddRange(_choices);
            Children.Add(new ScrollViewer { MaxHeight = 180, Content = list });
            LiveText.SetIsOn(_size, true);
        }

        Children.Add(_size);
        Children.Add(NewField(_origin));
        Children.Add(NewText(Texts.VoiceChanger_Trust));
    }

    /// <summary>Gets the voices the user wants, with what they wrote about them.</summary>
    public ImmutableArray<NewVoice> Chosen
    {
        get
        {
            var origin = string.IsNullOrWhiteSpace(_origin.Text) ? null : _origin.Text.Trim();
            return IsSingle
                ? [_voices[0] with { Name = WrittenName, Origin = origin }]
                : [.. _voices.Where((_, index) => _choices[index].IsChecked == true).Select(voice => voice with { Origin = origin })];
        }
    }

    private bool IsSingle => _choices.Count == 0;

    private string WrittenName => _name.Text?.Trim() ?? "";

    /// <summary>
    /// Makes the dialog around it. Without a voice, or with a name that is empty or taken, there is nothing to confirm.
    /// </summary>
    /// <param name="title">The question.</param>
    public FAContentDialog CreateDialog(string title)
    {
        var dialog = new FAContentDialog
        {
            Title = title,
            Content = this,
            PrimaryButtonText = Texts.VoiceChanger_Add,
            CloseButtonText = Texts.Common_Cancel,
            DefaultButton = FAContentDialogButton.Primary,
        };
        if (IsSingle)
        {
            DeviceNameDialog.TakeName(dialog, _name);
            _name.TextChanged += (_, _) => Check();
        }

        foreach (var choice in _choices)
        {
            choice.IsCheckedChanged += (_, _) => Check();
        }

        Check();
        return dialog;

        void Check()
        {
            var chosen = Chosen;
            var hasOther = IsSingle && _isTaken(WrittenName);
            _all.IsChecked = chosen.Length == _voices.Length ? true : chosen.Length == 0 ? false : null;
            _nameProblem.Text = hasOther ? Texts.VoiceChanger_NameTaken : null;
            _nameProblem.IsVisible = hasOther;
            _size.Text = TextFormat.Count(chosen.Length, Texts.VoiceChanger_SizeOne, Texts.VoiceChanger_SizeOther, FileSize.Describe(chosen.Sum(voice => voice.Bytes)));
            dialog.IsPrimaryButtonEnabled = IsSingle ? WrittenName.Length > 0 && !hasOther : chosen.Length > 0;
        }
    }

    /// <summary>
    /// Makes a line of a list of voices.
    /// </summary>
    internal static CheckBox NewChoice(string text, bool isChosen)
    {
        var choice = new CheckBox { IsChecked = isChosen, Content = NewText(text) };
        AutomationProperties.SetName(choice, text);
        return choice;
    }

    private static StackPanel NewField(TextBox box, TextBlock? below = null)
    {
        var field = new StackPanel { Spacing = 4, Children = { NewText(AutomationProperties.GetName(box)), box } };
        if (below is not null)
        {
            field.Children.Add(below);
        }

        return field;
    }

    private static TextBlock NewText(string? text) => new() { Text = text, TextWrapping = TextWrapping.Wrap };

    private static TextBox NewBox(string name, string? hint, int maxLength)
    {
        var box = new TextBox { MaxLength = maxLength, PlaceholderText = hint };
        AutomationProperties.SetName(box, name);
        return box;
    }
}
