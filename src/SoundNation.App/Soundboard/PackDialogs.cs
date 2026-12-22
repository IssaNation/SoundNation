using System.Collections.Immutable;
using Avalonia.Controls;
using Avalonia.Media;
using FluentAvalonia.UI.Controls;
using SoundNation.App.Services;
using SoundNation.Core.Library;
using SoundNation.Core.Localization;
using SoundNation.Core.Packs;

namespace SoundNation.App.Soundboard;

/// <summary>
/// The dialogs about sound packs, and what is wrong with a pack in words for the user.
/// </summary>
internal static class PackDialogs
{
    // The most sounds that are named. The rest is counted.
    private const int MaxNames = 10;

    /// <summary>
    /// Makes the dialog that asks whether to add a pack, and says what is in it.
    /// </summary>
    public static FAContentDialog CreateImport(SoundPack pack)
    {
        ArgumentNullException.ThrowIfNull(pack);

        // Everything here was written by whoever made the pack.
        var name = NewText(pack.Name.Length > 0 ? pack.Name : Texts.Pack_NoName);
        name.FontWeight = FontWeight.SemiBold;
        var content = new StackPanel { Spacing = 8, Children = { name } };
        if (pack.Author is { } author)
        {
            content.Children.Add(NewText(Texts.Pack_MadeBy.With(author)));
        }

        if (pack.License is { } license)
        {
            content.Children.Add(NewText(Texts.Pack_License.With(license)));
        }

        content.Children.Add(NewText(Count(pack.Sounds.Length, pack.FileBytes)));
        if (pack.Description is { } description)
        {
            content.Children.Add(NewText(description));
        }

        content.Children.Add(NewText(Texts.Pack_ImportText));
        return new()
        {
            Title = Texts.Pack_ImportTitle,
            Content = content,
            PrimaryButtonText = Texts.Pack_Import,
            CloseButtonText = Texts.Common_Cancel,
            DefaultButton = FAContentDialogButton.Primary,
        };
    }

    /// <summary>
    /// Makes the dialog that asks what to write into a new pack, or that says why there can be none.
    /// </summary>
    /// <param name="export">The sounds.</param>
    /// <param name="form">The fields the user fills in.</param>
    public static FAContentDialog CreateExport(PackExport export, PackForm form)
    {
        ArgumentNullException.ThrowIfNull(export);
        ArgumentNullException.ThrowIfNull(form);

        var isPossible = export is { Problem: null, Sounds.IsEmpty: false };
        var content = new StackPanel { Spacing = 12 };
        if (isPossible)
        {
            content.Children.Add(form);
            content.Children.Add(NewText(Count(export.Sounds.Length, export.TotalBytes)));
            content.Children.Add(NewText(Texts.Pack_ExportText));
            if (export.TrimmedSounds > 0)
            {
                content.Children.Add(NewText(TextFormat.Count(export.TrimmedSounds, Texts.Pack_TrimmedOne, Texts.Pack_TrimmedOther)));
            }

            content.Children.Add(NewText(Texts.Pack_ExportRights));
        }
        else
        {
            content.Children.Add(NewText(export.Problem switch
            {
                PackProblem.TooLong => Texts.Pack_ExportTooLong,
                not null => Texts.Pack_ExportTooMany,
                null => Texts.Pack_ExportNothing,
            }));
        }

        if (!export.LeftOut.IsEmpty)
        {
            content.Children.Add(NewText(DescribeLeftOut(export.LeftOut)));
        }

        var dialog = new FAContentDialog
        {
            Title = Texts.Pack_ExportTitle,
            Content = content,
            PrimaryButtonText = isPossible ? Texts.Pack_ChooseTarget : null,
            CloseButtonText = isPossible ? Texts.Common_Cancel : Texts.Common_Close,
            DefaultButton = isPossible ? FAContentDialogButton.Primary : FAContentDialogButton.Close,
        };
        dialog.Opened += (_, _) => form.FocusFirst();
        return dialog;
    }

    /// <summary>
    /// Makes a dialog that only says something.
    /// </summary>
    public static FAContentDialog CreateNote(string title, string text) => new()
    {
        Title = title,
        Content = NewText(text),
        CloseButtonText = Texts.Common_Close,
        DefaultButton = FAContentDialogButton.Close,
    };

    /// <summary>
    /// Says why a pack was not imported.
    /// </summary>
    public static string DescribeImport(PackException exception)
    {
        ArgumentNullException.ThrowIfNull(exception);
        return exception.Problem switch
        {
            PackProblem.NotAPack => Texts.Pack_NotAPack,
            PackProblem.NewerVersion => Texts.Pack_NewerVersion,
            PackProblem.TooLarge => Texts.Pack_TooLarge,
            PackProblem.TooLong => Texts.Pack_TooLong,
            PackProblem.LibraryFull => Texts.Pack_LibraryFull,
            PackProblem.UnusableSound when exception is { SoundName: { } name, Reason: { } reason } => $"{Texts.Pack_UnusableSound.With(name)} {reason}",
            _ => Texts.Pack_Damaged,
        };
    }

    /// <summary>
    /// Says why a pack was not written.
    /// </summary>
    public static string DescribeExport(PackException exception)
    {
        ArgumentNullException.ThrowIfNull(exception);
        return exception is { Problem: PackProblem.UnusableSound, SoundName: { } name }
            ? Texts.Pack_ExportDamagedSound.With(name)
            : Texts.Pack_ExportTooMuch;
    }

    private static string Count(int sounds, long bytes) =>
        TextFormat.Count(sounds, Texts.Pack_ContentOne, Texts.Pack_ContentOther, FileSize.Describe(bytes));

    private static string DescribeLeftOut(ImmutableArray<Sound> sounds)
    {
        var names = string.Join(", ", sounds.Take(MaxNames).Select(sound => sound.Name));
        return sounds.Length switch
        {
            1 => Texts.Pack_LeftOutOne.With(names),
            <= MaxNames => Texts.Pack_LeftOutSome.With(names),
            _ => Texts.Pack_LeftOutMany.With(names, sounds.Length - MaxNames),
        };
    }

    private static TextBlock NewText(string text) => new() { Text = text, TextWrapping = TextWrapping.Wrap };
}
