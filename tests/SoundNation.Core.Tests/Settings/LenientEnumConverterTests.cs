using System.Text.Json;
using System.Text.Json.Serialization;
using SoundNation.Core.Settings;

namespace SoundNation.Core.Tests.Settings;

public sealed class LenientEnumConverterTests
{
    // The tests use the reflection-based serializer for brevity. The app uses the source generator,
    // which the settings store tests cover with the real settings.
    private static readonly JsonSerializerOptions Options = new() { PropertyNamingPolicy = JsonNamingPolicy.CamelCase };

    // Any enum stored by name can use the converter; its zero member is what an unknown value reads as.
    public enum Speed
    {
        Safe,
        Fast,
        Fastest,
    }

    [Theory]
    [InlineData("\"Fast\"", Speed.Fast)]
    [InlineData("\"fastest\"", Speed.Fastest)]
    [InlineData("\"SAFE\"", Speed.Safe)]
    public void AKnownNameIsReadWhateverTheCase(string json, Speed expected)
    {
        Assert.Equal(expected, Read<Holder>($$"""{ "speed": {{json}}, "after": 7 }""").Speed);
    }

    [Theory]
    [InlineData("\"Warp\"")]
    [InlineData("\"\"")]
    [InlineData("\"1\"")]
    [InlineData("\"Fast, Fastest\"")]
    [InlineData("2")]
    [InlineData("true")]
    [InlineData("null")]
    [InlineData("{ \"name\": \"Fast\", \"nested\": [1, 2] }")]
    [InlineData("[\"Fast\"]")]
    public void AnythingElseReadsAsTheZeroMemberAndTheNextValueIsStillRead(string json)
    {
        var holder = Read<Holder>($$"""{ "speed": {{json}}, "after": 7 }""");

        Assert.Equal(Speed.Safe, holder.Speed);
        Assert.Equal(7, holder.After);
    }

    [Theory]
    [InlineData("\"Warp\"")]
    [InlineData("3")]
    [InlineData("false")]
    [InlineData("null")]
    [InlineData("{ \"x\": 1 }")]
    public void TheOptionalFormReadsAnythingElseAsNotSet(string json)
    {
        var holder = Read<OptionalHolder>($$"""{ "speed": {{json}}, "after": 7 }""");

        Assert.Null(holder.Speed);
        Assert.Equal(7, holder.After);
    }

    [Fact]
    public void TheOptionalFormReadsAKnownName()
    {
        Assert.Equal(Speed.Fastest, Read<OptionalHolder>("""{ "speed": "fastest" }""").Speed);
    }

    [Fact]
    public void ValuesAreWrittenByName()
    {
        Assert.Equal("""{"speed":"Fastest","after":0}""", JsonSerializer.Serialize(new Holder { Speed = Speed.Fastest }, Options));
        Assert.Equal("""{"speed":"Fast","after":0}""", JsonSerializer.Serialize(new OptionalHolder { Speed = Speed.Fast }, Options));
        Assert.Equal("""{"speed":null,"after":0}""", JsonSerializer.Serialize(new OptionalHolder(), Options));
    }

    [Fact]
    public void AValueThatIsNotAMemberIsWrittenAsItsNumberAndReadsBackAsTheZeroMember()
    {
        var json = JsonSerializer.Serialize(new Holder { Speed = (Speed)42 }, Options);

        Assert.Equal("""{"speed":"42","after":0}""", json);
        Assert.Equal(Speed.Safe, Read<Holder>(json).Speed);
    }

    private static T Read<T>(string json) => JsonSerializer.Deserialize<T>(json, Options)!;

    public sealed class Holder
    {
        [JsonConverter(typeof(LenientEnumConverter<Speed>))]
        public Speed Speed { get; set; }

        public int After { get; set; }
    }

    public sealed class OptionalHolder
    {
        [JsonConverter(typeof(LenientEnumConverter<Speed>.Optional))]
        public Speed? Speed { get; set; }

        public int After { get; set; }
    }
}
