namespace SoundNation.Audio.Library;

/// <summary>
/// What a <see cref="SoundCache"/> holds and does at one moment.
/// </summary>
/// <param name="LoadedSounds">How many different sound files are in memory.</param>
/// <param name="LoadedBytes">How much memory their samples take.</param>
/// <param name="WaitingSounds">How many files are waiting to be loaded or being loaded.</param>
/// <param name="StuckThreads">How many decoding threads were given up and have not ended yet.</param>
/// <param name="DecodeTime">How long decoding took so far, all threads added up.</param>
public readonly record struct SoundCacheStatistics(
    int LoadedSounds,
    long LoadedBytes,
    int WaitingSounds,
    int StuckThreads,
    TimeSpan DecodeTime);
