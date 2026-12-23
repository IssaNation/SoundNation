using System.Reflection;

namespace SoundNation.Audio.VoiceInput.Effects;

/// <summary>
/// The weights of RNNoise's "little" model, read where they lie: in the resource inside the program.
/// </summary>
/// <remarks>
/// The README in the folder Model says where the resource comes from. It holds one array after the other, in the order in which
/// the static constructor takes them.
/// </remarks>
internal static class RnNoiseWeights
{
    private const int Length = 1_473_956;

    private static readonly unsafe byte* Start = Open();

    static RnNoiseWeights()
    {
        var offset = 0;
        Conv1 = new(ref offset, inputs: 195, outputs: 128);
        Conv2 = new(ref offset, outputs: 384, indexLength: 48 * 97, hasDiagonal: false);
        foreach (ref var gru in Grus.AsSpan())
        {
            gru.Input = new(ref offset, outputs: 1152, indexLength: 4752, hasDiagonal: false);
            gru.Recurrent = new(ref offset, outputs: 1152, indexLength: 4752, hasDiagonal: true);
        }

        Gains = new(ref offset, inputs: 1536, outputs: 32);
        Voice = new(ref offset, inputs: 1536, outputs: 1);
        if (offset != Length)
        {
            throw new InvalidOperationException("The layers do not add up to the resource.");
        }
    }

    public static FloatLayer Conv1 { get; }

    public static QuantizedLayer Conv2 { get; }

    /// <summary>The three recurrent layers: the matrix for what comes in, and the one for the layer's own state.</summary>
    public static (QuantizedLayer Input, QuantizedLayer Recurrent)[] Grus { get; } = new (QuantizedLayer, QuantizedLayer)[3];

    public static FloatLayer Gains { get; }

    public static FloatLayer Voice { get; }

    // Windows maps the resource with the program, and it stays there as long as the program runs.
    private static unsafe byte* Open()
    {
        var stream = Assembly.GetExecutingAssembly().GetManifestResourceStream("rnnoise-little.bin") as UnmanagedMemoryStream;
        return stream?.Length == Length
            ? stream.PositionPointer
            : throw new InvalidOperationException("The weights of the noise suppression are missing.");
    }

    private static unsafe ReadOnlySpan<T> Read<T>(int offset, int count)
        where T : unmanaged => new(Start + offset, count);

    /// <summary>A layer with every weight as a floating-point number, column after column.</summary>
    internal sealed class FloatLayer
    {
        private readonly int _weights;
        private readonly int _bias;
        private readonly int _inputs;
        private readonly int _outputs;

        public FloatLayer(ref int offset, int inputs, int outputs)
        {
            (_inputs, _outputs) = (inputs, outputs);
            _weights = Take(ref offset, inputs * outputs * sizeof(float));
            _bias = Take(ref offset, outputs * sizeof(float));
        }

        public ReadOnlySpan<float> Weights => Read<float>(_weights, _inputs * _outputs);

        public ReadOnlySpan<float> Bias => Read<float>(_bias, _outputs);
    }

    /// <summary>A layer whose weights are whole numbers from -128 to 127, in blocks of 8 outputs by 4 inputs.</summary>
    internal sealed class QuantizedLayer
    {
        private const int Blocks = 4608;

        private readonly int _bias;
        private readonly int _scale;
        private readonly int _diagonal;
        private readonly int _index;
        private readonly int _indexLength;
        private readonly int _weights;

        public QuantizedLayer(ref int offset, int outputs, int indexLength, bool hasDiagonal)
        {
            (Outputs, _indexLength, HasDiagonal) = (outputs, indexLength, hasDiagonal);
            _bias = Take(ref offset, outputs * sizeof(float));
            _scale = Take(ref offset, outputs * sizeof(float));
            _diagonal = Take(ref offset, hasDiagonal ? outputs * sizeof(float) : 0);
            _index = Take(ref offset, indexLength * sizeof(ushort));
            _weights = Take(ref offset, Blocks * BlockLength);
        }

        /// <summary>The weights in a block: four for the first output, four for the second, and so on.</summary>
        public const int BlockLength = 32;

        public int Outputs { get; }

        public bool HasDiagonal { get; }

        /// <summary>
        /// What is added to each output. RNNoise calls it <c>subias</c>: it takes back that the inputs are 127 too high, see
        /// <see cref="RnNoiseNetwork"/>.
        /// </summary>
        public ReadOnlySpan<float> Bias => Read<float>(_bias, Outputs);

        /// <summary>What one step of each output's weights is worth.</summary>
        public ReadOnlySpan<float> Scale => Read<float>(_scale, Outputs);

        /// <summary>The weights from each state to itself. They are too large for whole numbers, so they are kept apart.</summary>
        public ReadOnlySpan<float> Diagonal => Read<float>(_diagonal, HasDiagonal ? Outputs : 0);

        /// <summary>
        /// For each 8 outputs, how many blocks they have, and then for each block its first input. These are the inputs' own
        /// numbers, not the distance from the block before.
        /// </summary>
        public ReadOnlySpan<ushort> Index => Read<ushort>(_index, _indexLength);

        /// <summary>The blocks, in the order of the index.</summary>
        public ReadOnlySpan<sbyte> Weights => Read<sbyte>(_weights, Blocks * BlockLength);
    }

    private static int Take(ref int offset, int length)
    {
        offset += length;
        return offset - length;
    }
}
