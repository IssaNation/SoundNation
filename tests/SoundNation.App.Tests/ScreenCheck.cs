using System.Globalization;
using System.Text;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Automation.Peers;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Media.Imaging;
using Avalonia.VisualTree;
using FluentAvalonia.UI.Controls;
using SoundNation.App.Views;

namespace SoundNation.App.Tests;

/// <summary>
/// Goes through everything the window shows, with its dialogs and menus. Every test that draws the window does this, so
/// each state that is worth a picture is checked: that a screen reader has a name for every control the keyboard
/// reaches and, in the <see cref="PseudoLanguage"/>, that every text can be translated and fits once it is.
/// </summary>
internal static class ScreenCheck
{
    // What is called the same in every language.
    private static readonly string[] Brands = ["SoundNation", "WAV"];

    // What Windows calls the keys in the tests, and Avalonia those beside the entries of a menu.
    private static readonly string[] Keys = ["F6", "K", "Page Down", "Num 1", "Num 3", "Pause", "F2", "Delete", "Alt+Left Arrow", "Alt+Right Arrow", "Alt+Up Arrow", "Alt+Down Arrow"];

    /// <summary>
    /// Fails if something is wrong with what the window shows now.
    /// </summary>
    public static void Check(Window window)
    {
        var problems = new List<string>();
        CheckNames(window, problems);
        if (PseudoLanguage.IsOn)
        {
            // Both the usual size and the smallest one. A menu that is open stays where it is, so it needs a picture of its own,
            // and the small windows have one size.
            var size = window.ClientSize;
            var sizes = window is not MainWindow || window.GetVisualDescendants().OfType<OverlayPopupHost>().Any() ? [size] : (IEnumerable<Size>)[size, size.Width > 640 ? new(640, 480) : new(1280, 800), size];
            foreach (var next in sizes)
            {
                if (window is MainWindow)
                {
                    (window.Width, window.Height) = (next.Width, next.Height);
                    Rest(window);
                }

                CheckTexts(window, problems);
                CheckLayout(window, problems);
                Keep(window);
            }
        }

        Assert.True(problems.Count == 0, string.Join(Environment.NewLine, problems.Distinct()));
    }

    private static IEnumerable<Control> VisibleIn(Window window) =>
        window.GetVisualDescendants().OfType<Control>().Where(control =>
            control.IsEffectivelyVisible

            // The other text of a switch, and rows that a list keeps for later, far away.
            && !control.GetSelfAndVisualAncestors().Any(parent => parent.Opacity == 0)
            && PlaceOf(control, window) is { Right: > -1000 });

    // Also of what only a screen reader goes to. A picture or a part of a control that says nothing has to be hidden from it.
    private static void CheckNames(Window window, List<string> problems) => problems.AddRange(
        from control in VisibleIn(window)
        let peer = PeerOf(control)
        where (control is { Focusable: true, IsEffectivelyEnabled: true } || (peer.IsControlElement() && control is not (ScrollViewer or ScrollBar or Separator or MenuFlyoutPresenter or TextBlock)))
            && string.IsNullOrWhiteSpace(peer.GetName())
        select $"No name: {Describe(control)}");

    private static void CheckTexts(Window window, List<string> problems)
    {
        var names = TestApp.Current!.AllNames.Concat(Brands).OrderByDescending(name => name.Length).ToList();
        foreach (var control in VisibleIn(window))
        {
            // What a screen reader is not told has no use for a name.
            var peer = PeerOf(control);
            var isTold = peer.IsControlElement();
            foreach (var text in (IEnumerable<string?>)
            [
                (control as TextBlock)?.Text, isTold ? peer.GetName() : null, isTold ? peer.GetHelpText() : null, AutomationProperties.GetItemStatus(control), ToolTip.GetTip(control) as string,
            ])
            {
                var rest = names.Aggregate(PseudoLanguage.RemoveTexts(text ?? ""), (rest, name) => rest.Replace(name, "", StringComparison.Ordinal)).Trim(' ', '+');

                // One letter is in place of a sound's picture.
                if (rest.Any(char.IsLetter) && rest.Length > 1 && !Keys.Contains(rest) && !DateTime.TryParse(rest, CultureInfo.CurrentCulture, out _))
                {
                    problems.Add($"Not translated: \"{text}\" in {Describe(control)}");
                }
            }
        }
    }

    private static void CheckLayout(Window window, List<string> problems)
    {
        var size = window.ClientSize;
        var texts = new List<(TextBlock Block, Rect Place, Visual Layer)>();
        foreach (var control in VisibleIn(window))
        {
            if (control.Focusable && PlaceOf(control, window) is { } place && !RoomFor(control, window).Inflate(1).Contains(place))
            {
                problems.Add($"Outside of {size}: {Describe(control)} at {place}");
            }

            if (control is not TextBlock { Text.Length: > 0 } text)
            {
                continue;
            }

            var layout = text.TextLayout;
            var seen = Clip(text, window, PlaceOf(text, window)!.Value);
            var isSeen = seen is { Width: > 2, Height: > 2 };
            var isCut = layout.TextLines.Any(line => line.HasCollapsed) || layout.Width > text.Bounds.Width + 2 || layout.Height > text.Bounds.Height + 2
                || (isSeen && double.IsFinite(RoomFor(text, window).Width) && layout.Width > seen.Width + 2);
            if (isCut && !text.GetSelfAndVisualAncestors().OfType<Control>().Any(parent => ToolTip.GetTip(parent) is not null))
            {
                problems.Add($"Cut at {size}: \"{text.Text}\" in {Describe(text)}");
            }

            if (isSeen)
            {
                texts.Add((text, seen, LayerOf(text)));
            }
        }

        for (var i = 0; i < texts.Count; i++)
        {
            for (var j = i + 1; j < texts.Count; j++)
            {
                if (texts[i].Layer == texts[j].Layer && texts[i].Place.Intersect(texts[j].Place) is { Width: > 2, Height: > 2 })
                {
                    problems.Add($"Overlap at {size}: \"{texts[i].Block.Text}\" and \"{texts[j].Block.Text}\"");
                }
            }
        }
    }

    // The navigation glides open and closed.
    private static void Rest(Window window)
    {
        SoundboardDriver.Settle();
        var navigation = window.GetVisualDescendants().OfType<FANavigationView>().Single();
        for (var (places, rest) = (Array.Empty<Rect?>(), 0); rest < 5;)
        {
            Thread.Sleep(10);
            SoundboardDriver.Settle();
            var now = navigation.GetVisualDescendants().Where(part => part is NavigationItem or UserControl).Select(part => PlaceOf(part, window)).ToArray();
            rest = now.SequenceEqual(places) ? rest + 1 : 0;
            places = now;
        }
    }

    private static AutomationPeer PeerOf(Control control) => ControlAutomationPeer.CreatePeerForElement(control);

    private static Rect? PlaceOf(Visual visual, Visual window) =>
        visual.TransformToVisual(window) is { } transform ? new Rect(visual.Bounds.Size).TransformToAABB(transform) : null;

    // The window, or what a control can be scrolled into.
    private static Rect RoomFor(Control control, Window window)
    {
        var room = new Rect(window.ClientSize);
        foreach (var viewer in control.GetVisualAncestors().OfType<ScrollViewer>())
        {
            room = viewer.HorizontalScrollBarVisibility == ScrollBarVisibility.Disabled
                ? new(room.X, double.MinValue / 2, room.Width, double.MaxValue)
                : new(double.MinValue / 2, double.MinValue / 2, double.PositiveInfinity, double.MaxValue);
        }

        return room;
    }

    private static Rect Clip(Visual visual, Visual window, Rect place) => visual.GetVisualAncestors()
        .Where(parent => parent.ClipToBounds)
        .Aggregate(place, (rest, parent) => PlaceOf(parent, window) is { } bounds ? rest.Intersect(bounds) : rest);

    // What lies over the page: a dialog, a menu, a list that is open, the notice, the devices to drop an app on.
    private static Visual LayerOf(Visual visual) => visual.GetVisualAncestors().First(parent =>
        parent is FAContentDialog or OverlayPopupHost or Window || (parent as Control)?.Name is "Notice" or "DeviceBar");

    private static string Describe(Control control)
    {
        var text = new StringBuilder();
        foreach (var parent in control.GetSelfAndVisualAncestors().OfType<Control>().Where((parent, index) => index == 0 || parent.Name is not null || parent is UserControl).Take(5))
        {
            text.Append(text.Length > 0 ? " < " : "").Append(parent.GetType().Name).Append(parent.Name is { } name ? " " + name : "");
        }

        return text.ToString();
    }

    private static void Keep(Window window)
    {
        if (Environment.GetEnvironmentVariable("SOUNDNATION_SCREENSHOTS") is { Length: > 0 } folder)
        {
            using var picture = TestApp.Draw(window);
            Directory.CreateDirectory(folder);
            var test = string.Concat(TestContext.Current.Test!.TestDisplayName.Split('.')[^1].Split(Path.GetInvalidFileNameChars())).Replace(" ", "", StringComparison.Ordinal);
            picture.Save(Path.Combine(folder, string.Create(CultureInfo.InvariantCulture, $"pseudo-{test}-{window.ClientSize.Width}.png")), new PngBitmapEncoderOptions());
        }
    }
}
