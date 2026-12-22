namespace SoundNation.Core.Library;

/// <summary>
/// What storing a file in the media folder did.
/// </summary>
public enum MediaStoreOutcome
{
    /// <summary>The file was not there yet.</summary>
    New,

    /// <summary>The same content was there already and is intact.</summary>
    AlreadyStored,

    /// <summary>A damaged file under the same name was replaced by the good copy.</summary>
    ReplacedDamaged,
}
