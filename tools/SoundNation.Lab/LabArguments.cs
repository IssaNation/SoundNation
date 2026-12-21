using System.Globalization;

namespace SoundNation.Lab;

/// <summary>
/// The options of one command: <c>--name value</c> pairs and <c>--flag</c> switches. Hand-rolled like
/// the rest of the command line; unknown options are an error so that a typo never runs a test on
/// the wrong device.
/// </summary>
internal sealed class LabArguments
{
    private readonly Dictionary<string, List<string>> _values = new(StringComparer.OrdinalIgnoreCase);
    private readonly HashSet<string> _flags = new(StringComparer.OrdinalIgnoreCase);

    private LabArguments()
    {
    }

    /// <summary>Parses <paramref name="args"/> against the accepted value options and flags.</summary>
    /// <exception cref="LabUsageException">An option is unknown, repeated or missing its value.</exception>
    public static LabArguments Parse(
        IEnumerable<string> args,
        IReadOnlyCollection<string> valueOptions,
        IReadOnlyCollection<string> flagOptions,
        IReadOnlyCollection<string>? repeatableOptions = null)
    {
        var result = new LabArguments();
        using var enumerator = args.GetEnumerator();
        while (enumerator.MoveNext())
        {
            var name = enumerator.Current;
            if (flagOptions.Contains(name, StringComparer.OrdinalIgnoreCase))
            {
                result._flags.Add(name);
            }
            else if (valueOptions.Contains(name, StringComparer.OrdinalIgnoreCase))
            {
                if (!enumerator.MoveNext() || enumerator.Current.StartsWith("--", StringComparison.Ordinal))
                {
                    throw new LabUsageException($"Option '{name}' needs a value.");
                }

                if (!result._values.TryGetValue(name, out var list))
                {
                    list = [];
                    result._values[name] = list;
                }
                else if (repeatableOptions?.Contains(name, StringComparer.OrdinalIgnoreCase) != true)
                {
                    throw new LabUsageException($"Option '{name}' is given twice.");
                }

                list.Add(enumerator.Current);
            }
            else
            {
                throw new LabUsageException($"Unknown option '{name}'.");
            }
        }

        return result;
    }

    public bool HasFlag(string name) => _flags.Contains(name);

    public string? GetValue(string name) => _values.TryGetValue(name, out var list) ? list[0] : null;

    public IReadOnlyList<string> GetValues(string name) => _values.TryGetValue(name, out var list) ? list : [];

    public string GetRequired(string name) => GetValue(name) ?? throw new LabUsageException($"Option '{name}' is required.");

    public int GetInt(string name, int defaultValue, int min, int max)
    {
        var text = GetValue(name);
        if (text is null)
        {
            return defaultValue;
        }

        if (!int.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out var value) || value < min || value > max)
        {
            throw new LabUsageException($"Option '{name}' must be a whole number from {min} to {max}.");
        }

        return value;
    }

    public double GetDouble(string name, double defaultValue, double min, double max)
    {
        var text = GetValue(name);
        if (text is null)
        {
            return defaultValue;
        }

        if (!double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out var value) || value < min || value > max)
        {
            throw new LabUsageException($"Option '{name}' must be a number from {min} to {max}.");
        }

        return value;
    }
}
