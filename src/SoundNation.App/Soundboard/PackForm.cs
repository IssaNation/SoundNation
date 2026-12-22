using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Media;
using SoundNation.Core.Localization;
using SoundNation.Core.Packs;

namespace SoundNation.App.Soundboard;

/// <summary>
/// What the user can say about a pack they make. Only the name is filled in; nothing else is added unasked.
/// </summary>
internal sealed class PackForm : StackPanel
{
    private readonly TextBox _name;
    private readonly TextBox _author = NewBox(Texts.Pack_Author, Texts.Pack_AuthorHint);
    private readonly TextBox _license = NewBox(Texts.Pack_LicenseField, Texts.Pack_LicenseHint);
    private readonly TextBox _description = NewBox(Texts.Pack_Description, null);

    /// <param name="name">The name to begin with.</param>
    public PackForm(string name)
    {
        Spacing = 12;
        _name = NewBox(Texts.Common_Name, null);
        _name.Text = name;
        _description.AcceptsReturn = true;
        _description.TextWrapping = TextWrapping.Wrap;
        _description.MaxHeight = 96;
        _description.MaxLength = 1000;
        foreach (var box in new[] { _name, _author, _license, _description })
        {
            Children.Add(new StackPanel
            {
                Spacing = 4,
                Children = { new TextBlock { Text = AutomationProperties.GetName(box) }, box },
            });
        }
    }

    /// <summary>Gets what the user wrote. The name may be empty.</summary>
    public PackInfo Info => new()
    {
        Name = _name.Text ?? "",
        Author = _author.Text,
        License = _license.Text,
        Description = _description.Text,
    };

    /// <summary>
    /// Puts the keyboard into the first field.
    /// </summary>
    public void FocusFirst()
    {
        _name.Focus();
        _name.SelectAll();
    }

    private static TextBox NewBox(string name, string? hint)
    {
        var box = new TextBox { MaxLength = 200, PlaceholderText = hint };
        AutomationProperties.SetName(box, name);
        return box;
    }
}
