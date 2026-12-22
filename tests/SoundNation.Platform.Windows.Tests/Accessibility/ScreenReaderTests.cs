using SoundNation.Platform.Windows.Accessibility;

namespace SoundNation.Platform.Windows.Tests.Accessibility;

public sealed class ScreenReaderTests
{
    [Fact]
    public void WithoutAWindowNothingIsSaidAndNothingFails() => ScreenReader.Say(0, "Text");
}
