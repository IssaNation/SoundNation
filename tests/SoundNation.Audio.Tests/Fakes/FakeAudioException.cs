using System.Runtime.InteropServices;

namespace SoundNation.Audio.Tests.Fakes;

/// <summary>A Windows audio error, as NAudio throws it.</summary>
internal sealed class FakeAudioException(int hresult) : COMException($"Audio error 0x{hresult:X8}.", hresult);
