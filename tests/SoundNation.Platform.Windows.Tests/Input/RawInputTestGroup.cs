namespace SoundNation.Platform.Windows.Tests.Input;

/// <summary>
/// Tests that start a <see cref="Windows.Input.RawInputListener"/>. Only one listener can run in a
/// process, so they never run in parallel.
/// </summary>
[CollectionDefinition(Name, DisableParallelization = true)]
public sealed class RawInputTestGroup
{
    public const string Name = "Raw Input";
}
