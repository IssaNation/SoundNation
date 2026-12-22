using System.Collections.Immutable;
using Avalonia.Controls;
using Avalonia.Media;
using FluentAvalonia.UI.Controls;
using SoundNation.App.Services;
using SoundNation.Core.Library;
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
        var name = NewText(pack.Name.Length > 0 ? pack.Name : "This pack has no name");
        name.FontWeight = FontWeight.SemiBold;
        var content = new StackPanel { Spacing = 8, Children = { name } };
        if (pack.Author is { } author)
        {
            content.Children.Add(NewText($"Made by: {author}"));
        }

        if (pack.License is { } license)
        {
            content.Children.Add(NewText($"License: {license}"));
        }

        content.Children.Add(NewText(Count(pack.Sounds.Length, pack.FileBytes)));
        if (pack.Description is { } description)
        {
            content.Children.Add(NewText(description));
        }

        content.Children.Add(NewText("The sounds are added on a new board. What you have already stays as it is."));
        return new()
        {
            Title = "Import a sound pack",
            Content = content,
            PrimaryButtonText = "Import",
            CloseButtonText = "Cancel",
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
            content.Children.Add(NewText("The pack holds the complete original files, with everything that is written in them, such as titles, names and pictures."));
            if (export.TrimmedSounds > 0)
            {
                content.Children.Add(NewText(export.TrimmedSounds == 1
                    ? "1 sound is trimmed. The parts you cut off are in the pack too, and whoever gets it can hear them."
                    : $"{export.TrimmedSounds} sounds are trimmed. The parts you cut off are in the pack too, and whoever gets it can hear them."));
            }

            content.Children.Add(NewText("Share only sounds that you are allowed to share."));
        }
        else
        {
            content.Children.Add(NewText(export.Problem switch
            {
                PackProblem.TooLong => "These sounds are longer than 10 hours all together, which is more than a pack can hold. Put some of them on a board and export that.",
                not null => "These are too many sounds for one pack, which can hold up to 1,000 sounds and 2 GB. Put some of them on a board and export that.",
                null => "None of these sounds can be played, so there is nothing to put into a pack.",
            }));
        }

        if (!export.LeftOut.IsEmpty)
        {
            content.Children.Add(NewText(DescribeLeftOut(export.LeftOut)));
        }

        var dialog = new FAContentDialog
        {
            Title = "Export as a sound pack",
            Content = content,
            PrimaryButtonText = isPossible ? "Choose where to save..." : null,
            CloseButtonText = isPossible ? "Cancel" : "Close",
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
        CloseButtonText = "Close",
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
            PackProblem.NotAPack => "This file is not a sound pack.",
            PackProblem.NewerVersion => "This pack was made with a newer version of SoundNation. Update SoundNation, then import it again.",
            PackProblem.TooLarge => "This pack is too large. A pack can hold up to 1,000 sounds and 2 GB.",
            PackProblem.TooLong => "The sounds in this pack are longer than 10 hours all together, which is more than a pack can hold.",
            PackProblem.LibraryFull => "There is no room in your library for this many more sounds. Nothing was added.",
            PackProblem.UnusableSound when exception is { SoundName: { } name, Reason: { } reason } => $"The sound {name} cannot be used, so nothing was added. {reason}",
            _ => "This pack is damaged, so nothing was added. Get the file again from where you have it, and try once more.",
        };
    }

    /// <summary>
    /// Says why a pack was not written.
    /// </summary>
    public static string DescribeExport(PackException exception)
    {
        ArgumentNullException.ThrowIfNull(exception);
        return exception is { Problem: PackProblem.UnusableSound, SoundName: { } name }
            ? $"SoundNation's copy of the file of {name} is damaged. Take the sound off the board or find its file again, then export once more."
            : "These sounds are too much for one pack. Put some of them on a board and export that.";
    }

    private static string Count(int sounds, long bytes) =>
        sounds == 1 ? $"1 sound, {FileSize.Describe(bytes)}" : $"{sounds:N0} sounds, {FileSize.Describe(bytes)}";

    private static string DescribeLeftOut(ImmutableArray<Sound> sounds)
    {
        var names = string.Join(", ", sounds.Take(MaxNames).Select(sound => sound.Name));
        return sounds.Length switch
        {
            1 => $"Not in the pack, because its file is missing or cannot be played: {names}",
            <= MaxNames => $"Not in the pack, because their files are missing or cannot be played: {names}",
            _ => $"Not in the pack, because their files are missing or cannot be played: {names} and {sounds.Length - MaxNames:N0} more",
        };
    }

    private static TextBlock NewText(string text) => new() { Text = text, TextWrapping = TextWrapping.Wrap };
}
