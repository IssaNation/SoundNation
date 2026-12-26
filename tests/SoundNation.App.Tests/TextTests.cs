using System.Text.RegularExpressions;
using System.Xml.Linq;

namespace SoundNation.App.Tests;

/// <summary>
/// Reads the source files: no page has a text of its own, and the texts are complete enough to be translated.
/// </summary>
public sealed partial class TextTests
{
    // The attributes that hold something the user sees or hears. A new control may bring another one.
    private static readonly string[] TextAttributes =
    [
        "Text", "Content", "Header", "Title", "Description", "Message", "PlaceholderText", "OnContent", "OffContent", "Help", "MoreHelp",
        "PrimaryButtonText", "SecondaryButtonText", "CloseButtonText", "ToolTip.Tip",
        "AutomationProperties.Name", "AutomationProperties.HelpText", "AutomationProperties.ItemStatus", "AutomationProperties.ItemType",
    ];

    // Names and formats, which are the same in every language.
    private static readonly string[] Allowed = ["SoundNation", "?"];

    private static readonly string Sources = Path.Combine(FindRepository(), "src");

    public static TheoryData<string> Translations =>
        [.. Directory.EnumerateFiles(Path.Combine(Sources, "SoundNation.Core", "Localization"), "Texts*.resx").Select(file => Path.GetFileName(file)!)];

    [Fact]
    public void NoPageHasATextOfItsOwn()
    {
        var files = Directory.EnumerateFiles(Path.Combine(Sources, "SoundNation.App"), "*.axaml", SearchOption.AllDirectories)
            .Where(file => !file.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}", StringComparison.Ordinal))
            .ToList();
        Assert.NotEmpty(files);
        Assert.Empty(files.SelectMany(file => FindTexts(XDocument.Load(file)).Select(text => $"{Path.GetFileName(file)}: {text}")));
    }

    [Theory]
    [InlineData("<TextBlock Text='Hello' />", "Hello")]
    [InlineData("<TextBlock>Hello</TextBlock>", "Hello")]
    [InlineData("<Button ToolTip.Tip='Close it' />", "Close it")]
    [InlineData("<Setter Property='AutomationProperties.Name' Value='Close it' />", "Close it")]
    [InlineData("<TextBlock Text=\"{Binding Name, TargetNullValue=Nothing}\" />", "Nothing")]
    [InlineData("<TextBlock Text=\"{Binding Name, TargetNullValue={x:Static texts:Texts.Player_Nothing}}\" />", null)]
    [InlineData("<TextBlock Text=\"{Binding Count, StringFormat='{}{0} sounds'}\" />", "{}{0} sounds")]
    [InlineData("<TextBlock Text='SoundNation' Tag='Page' />", null)]
    [InlineData("<TextBlock Text='+' />", null)]
    public void ATextInAPageIsFound(string xaml, string? text) =>
        Assert.Equal(text is null ? [] : [text], FindTexts(XDocument.Parse(xaml)));

    [Theory]
    [MemberData(nameof(Translations))]
    public void TextsFitTheEnglishOnesAndSayWhatIsFilledIn(string file)
    {
        var english = Read("Texts.resx");
        foreach (var (key, (text, comment)) in Read(file))
        {
            Assert.True(english.ContainsKey(key), $"{file}: there is no text {key} any more.");
            Assert.False(string.IsNullOrWhiteSpace(text), $"{file}: {key} is empty.");
            Assert.True(Placeholders(text).SetEquals(Placeholders(english[key].Text)), $"{file}: {key} does not have the same placeholders as the English text.");

            // Throws when a brace has no partner.
            _ = string.Format(null, text, [.. Enumerable.Repeat<object>(0, 10)]);
            if (file == "Texts.resx")
            {
                Assert.All(Placeholders(text), placeholder => Assert.True(comment.Contains(placeholder, StringComparison.Ordinal), $"The comment of {key} does not say what {placeholder} is."));
            }
        }
    }

    private static IEnumerable<string> FindTexts(XDocument document) =>
        from element in document.Descendants()
        where element.Name.LocalName is not ("Color" or "StreamGeometry")
        from text in element.Nodes().OfType<XText>().Select(node => node.Value.Trim())
            .Concat(element.Attributes().Where(attribute => TextAttributes.Contains(attribute.Name.LocalName)).SelectMany(attribute => LiteralsIn(attribute.Value)))
            .Concat(TextAttributes.Contains(element.Attribute("Property")?.Value) ? LiteralsIn(element.Attribute("Value")?.Value ?? "") : [])
        where text.Any(char.IsLetter) && !Allowed.Contains(text)
        select text;

    // Text itself, or what a binding shows instead of its value or around it.
    private static IEnumerable<string> LiteralsIn(string value) =>
        !value.StartsWith('{') || value.StartsWith("{}", StringComparison.Ordinal)
            ? [value]
            : InBinding.Matches(value).Select(match => match.Groups["text"].Value.Trim('\''));

    private static Dictionary<string, (string Text, string Comment)> Read(string file) =>
        XDocument.Load(Path.Combine(Sources, "SoundNation.Core", "Localization", file)).Root!.Elements("data")
            .ToDictionary(data => data.Attribute("name")!.Value, data => (data.Element("value")!.Value, data.Element("comment")?.Value ?? ""));

    private static HashSet<string> Placeholders(string text) => [.. Placeholder.Matches(text).Select(match => $"{{{match.Groups[1].Value}}}")];

    private static string FindRepository()
    {
        var folder = AppContext.BaseDirectory;
        while (!File.Exists(Path.Combine(folder, "SoundNation.slnx")))
        {
            folder = Path.GetDirectoryName(folder) ?? throw new InvalidOperationException("The tests do not run in the repository.");
        }

        return folder;
    }

    [GeneratedRegex(@"(?:TargetNullValue|FallbackValue|StringFormat)=(?<text>'[^']*'|[^'{},][^,}]*)")]
    private static partial Regex InBinding { get; }

    [GeneratedRegex(@"\{(\d+)[^}]*\}")]
    private static partial Regex Placeholder { get; }
}
