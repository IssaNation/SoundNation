using NAudio.CoreAudioApi;
using SoundNation.Core.Outputs;
using SoundNation.Lab;

namespace SoundNation.Audio.Tests.Outputs;

/// <summary>
/// The Lab's <c>output try</c>. Windows is a dictionary here.
/// </summary>
public sealed class OutputTrialTests
{
    private readonly Dictionary<Role, string> _windows = new() { [Role.Console] = "a", [Role.Multimedia] = "a", [Role.Communications] = "a" };
    private readonly HashSet<Role> _refused = [];
    private readonly List<string> _changes = [];
    private bool _isSilent;
    private Action? _onPause;
    private Action<Role>? _onChange;

    [Theory]
    [InlineData("a", "b b b")]
    [InlineData("x", "b b x")]
    public void WhatHasToMoveDoesAndComesBack(string calls, string moved)
    {
        _windows[Role.Communications] = calls;
        var trial = Create();

        trial.Move();
        Assert.Equal(moved, Show());
        Assert.True(trial.IsTaken);
        Assert.False(trial.IsRestored);

        trial.Restore();
        Assert.Equal($"a a {calls}", Show());
        Assert.True(trial.IsRestored);
        Assert.Empty(trial.ChangedByOthers);

        // Once is enough, also if the user chose that device meanwhile.
        _windows[Role.Multimedia] = "b";
        trial.Restore();
        Assert.Equal("b", _windows[Role.Multimedia]);
    }

    [Theory]
    [InlineData(Role.Console)]
    [InlineData(Role.Multimedia)]
    [InlineData(Role.Communications)]
    public void WhatSomebodyElseChangedIsLeftAlone(Role role)
    {
        var trial = Create();
        trial.Move();

        _windows[role] = "c";
        trial.Restore();

        Assert.Equal([role], trial.ChangedByOthers);
        Assert.All(_windows, pair => Assert.Equal(pair.Key == role ? "c" : "a", pair.Value));
        Assert.False(trial.IsRestored);
    }

    [Theory]
    [InlineData(Role.Console)]
    [InlineData(Role.Multimedia)]
    [InlineData(Role.Communications)]
    public void WhatWindowsDidNotMoveIsSeenAndTheRestComesBack(Role role)
    {
        _refused.Add(role);
        var trial = Create();

        trial.Move();
        Assert.False(trial.IsTaken);
        trial.Restore();

        Assert.Equal("a a a", Show());
        Assert.True(trial.IsRestored);
    }

    [Fact]
    public void WhatDoesNotComeBackIsSeenAndTheRestDoes()
    {
        var trial = Create();
        trial.Move();

        _refused.Add(Role.Console);
        trial.Restore();

        Assert.Equal("b a a", Show());
        Assert.False(trial.IsRestored);
    }

    [Fact]
    public void IfWindowsDoesNotSayItIsPutBackButNotCalledRestored()
    {
        var trial = Create();
        trial.Move();

        _isSilent = true;
        trial.Restore();

        Assert.Equal("a a a", Show());
        Assert.False(trial.IsRestored);
    }

    [Fact]
    public void WithoutAMoveNothingIsChangedAndNoneBeginsAfterwards()
    {
        var trial = Create();

        // The window was closed just before.
        trial.Restore();
        trial.Move();

        Assert.Empty(_changes);
    }

    [Fact]
    public void WhatWindowsRefusesAtFirstIsTriedAgain()
    {
        var trial = Create();
        trial.Move();

        _refused.Add(Role.Multimedia);
        _onPause = _refused.Clear;
        trial.Restore();

        Assert.Equal("a a a", Show());
        Assert.True(trial.IsRestored);
    }

    [Fact]
    public void AChoiceOfSomebodyElseIsLeftAloneAlsoIfWindowsDoesNotSaySoAtFirst()
    {
        var trial = Create();
        trial.Move();

        (_windows[Role.Multimedia], _isSilent) = ("c", true);
        _onPause = () => _isSilent = false;
        trial.Restore();

        Assert.Equal("a c a", Show());
        Assert.Equal([Role.Multimedia], trial.ChangedByOthers);
    }

    [Fact]
    public void AChoiceDuringTheWayBackIsLeftAlone()
    {
        var trial = Create();
        trial.Move();

        _onChange = role => _windows[Role.Communications] = "c";
        trial.Restore();

        Assert.Equal("a a c", Show());
        Assert.Equal([Role.Communications], trial.ChangedByOthers);
    }

    [Fact]
    public void WhenOneThrowsTheOthersStillComeBack()
    {
        var trial = Create();
        trial.Move();

        _onChange = role =>
        {
            if (role == Role.Console)
            {
                throw new IOException();
            }
        };
        trial.Restore();

        Assert.Equal("b a a", Show());
        Assert.False(trial.IsRestored);
    }

    [Fact]
    public void AnythingButAConnectedDeviceOfTheUserIsRefused()
    {
        AudioDeviceInfo[] devices =
        [
            Device("b"),
            Device("cable") with { DeviceName = "VB-Audio Virtual Cable" },
            Device("mixer") with { DeviceName = "VB-Audio VoiceMeeter VAIO" },
            Device("steam") with { DeviceName = "Steam Streaming Microphone" },
            Device("microphone") with { Direction = AudioDeviceDirection.Capture },
        ];
        var before = new OutputDefaults("a", "a");

        Assert.Null(OutputTrial.FindRefusal("b", devices, before));
        Assert.Null(OutputTrial.FindRefusal("B", devices, before));
        Assert.All(["cable", "mixer", "steam", "microphone", "gone"], id => Assert.NotNull(OutputTrial.FindRefusal(id, devices, before)));
        Assert.All(
            [null, new(null, "a"), new("b", "a"), new("a", "a") { Console = "b" }],
            (OutputDefaults? other) => Assert.NotNull(OutputTrial.FindRefusal("b", devices, other)));
    }

    private static AudioDeviceInfo Device(string id) => new(id, id, AudioDeviceDirection.Render, 48000, 2);

    private OutputTrial Create() => new("b", Read()!, Read, Change, () => _onPause?.Invoke());

    private OutputDefaults? Read() =>
        _isSilent ? null : new(_windows[Role.Multimedia], _windows[Role.Communications]) { Console = _windows[Role.Console] };

    // As Windows does it: one after another, up to the first that fails.
    private void Change(string id, IReadOnlyList<Role> roles)
    {
        foreach (var role in roles.TakeWhile(role => !_refused.Contains(role)))
        {
            _onChange?.Invoke(role);
            _changes.Add(id);
            _windows[role] = id;
        }
    }

    private string Show() => $"{_windows[Role.Console]} {_windows[Role.Multimedia]} {_windows[Role.Communications]}";
}
