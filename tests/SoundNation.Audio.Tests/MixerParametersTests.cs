using Microsoft.Extensions.Time.Testing;
using SoundNation.Audio.Mixing;
using SoundNation.Audio.Realtime;

namespace SoundNation.Audio.Tests;

public sealed class MixerParametersTests
{
    [Fact]
    public void ByDefaultSoundsGoToBothAndTheMicrophoneOnlyToOthers()
    {
        var parameters = new MixerParameters(new VoiceSession(), new FakeTimeProvider());

        Assert.Equal(1f, parameters.GetEffectiveGain(EngineChannel.Sounds, AudioOutputs.Me));
        Assert.Equal(1f, parameters.GetEffectiveGain(EngineChannel.Sounds, AudioOutputs.Others));
        Assert.Equal(0f, parameters.GetEffectiveGain(EngineChannel.Microphone, AudioOutputs.Me));
        Assert.Equal(1f, parameters.GetEffectiveGain(EngineChannel.Microphone, AudioOutputs.Others));
    }

    [Fact]
    public void TheEffectiveGainIsLevelTimesSend()
    {
        var parameters = new MixerParameters(new VoiceSession(), new FakeTimeProvider());

        parameters.SetLevel(EngineChannel.Microphone, 0.5f);
        parameters.SetSend(EngineChannel.Microphone, AudioOutputs.Both, 0.4f);

        Assert.Equal(0.2f, parameters.GetEffectiveGain(EngineChannel.Microphone, AudioOutputs.Me), 6);
        Assert.Equal(0.2f, parameters.GetEffectiveGain(EngineChannel.Microphone, AudioOutputs.Others), 6);
        Assert.Equal(1f, parameters.GetEffectiveGain(EngineChannel.Sounds, AudioOutputs.Me));
    }

    [Fact]
    public void MuteSilencesAChannelAndKeepsItsLevel()
    {
        var parameters = new MixerParameters(new VoiceSession(), new FakeTimeProvider());
        parameters.SetLevel(EngineChannel.Sounds, 0.7f);

        parameters.SetMuted(EngineChannel.Sounds, true);
        Assert.Equal(0f, parameters.GetEffectiveGain(EngineChannel.Sounds, AudioOutputs.Me));

        parameters.SetMuted(EngineChannel.Sounds, false);
        Assert.Equal(0.7f, parameters.GetEffectiveGain(EngineChannel.Sounds, AudioOutputs.Me));
    }

    [Fact]
    public void ASendToOneOutputLeavesTheOtherAlone()
    {
        var parameters = new MixerParameters(new VoiceSession(), new FakeTimeProvider());

        parameters.SetSend(EngineChannel.Sounds, AudioOutputs.Me, 0.25f);

        Assert.Equal(0.25f, parameters.GetSend(EngineChannel.Sounds, AudioOutputs.Me));
        Assert.Equal(1f, parameters.GetSend(EngineChannel.Sounds, AudioOutputs.Others));
    }
}
