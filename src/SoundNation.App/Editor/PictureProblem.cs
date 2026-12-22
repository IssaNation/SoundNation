namespace SoundNation.App.Editor;

/// <summary>
/// Why a picture cannot be drawn. The process that draws sends this, and the app has the sentence for the user.
/// </summary>
internal enum PictureProblem : byte
{
    /// <summary>It can be drawn.</summary>
    None,

    /// <summary>The file is broken. Also what an unknown value stands for.</summary>
    Damaged,

    /// <summary>The file is not a picture that can be read.</summary>
    NotAPicture,

    /// <summary>It is wider or higher than <see cref="PictureDrawing.MaxSourcePixels"/>.</summary>
    TooManyPixels,

    /// <summary>There is not enough memory.</summary>
    NoMemory,
}
