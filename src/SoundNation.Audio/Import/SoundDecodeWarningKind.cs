namespace SoundNation.Audio.Import;

/// <summary>
/// Something worth telling the user about a file that was decoded.
/// </summary>
public enum SoundDecodeWarningKind
{
    /// <summary>The file name's extension does not fit the contents.</summary>
    ExtensionMismatch,

    /// <summary>The file stops before its sound does; the part that is there was decoded.</summary>
    EndedEarly,

    /// <summary>Damaged parts were replaced by silence.</summary>
    DamagedPartsReplaced,

    /// <summary>The file holds several sounds one after another; only the first was decoded.</summary>
    OnlyFirstStream,

    /// <summary>The sound is long and takes a lot of memory.</summary>
    LongSound,

    /// <summary>Samples that were not numbers, or absurdly loud, were corrected.</summary>
    SamplesCorrected,
}
