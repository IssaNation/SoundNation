using System.Text.Json;
using SoundNation.Core.VoiceChanging;

namespace SoundNation.Core.Tests.VoiceChanging;

public sealed class VoiceFinderTests : IDisposable
{
    private const long Megabyte = 1L << 20;

    private readonly TemporaryDirectory _directory = new();

    public void Dispose() => _directory.Dispose();

    [Fact]
    public void AFileIsAVoiceWithTheNameThatItsTrainingGaveIt()
    {
        var model = Make("Anna_e200_s27000.pth");
        Assert.Equal(new NewVoice("Anna", model, null, new(0, 0, 0, 0.5)) { Bytes = Megabyte }, VoiceFinder.FromFile(model));

        var index = Make("added_IVF10_Flat_nprobe_1_Anna_v2.index", 10);
        Assert.Equal(new NewVoice("Anna", model, index, VoiceTuning.Default) { Bytes = Megabyte + 10 }, VoiceFinder.FromFile(model));
    }

    [Theory]
    [InlineData("a_e1.pth", "a")]
    [InlineData("a_E20_S300.PTH", "a")]
    [InlineData("a_s300.pth", "a_s300")]
    [InlineData("a_e1_s2_x.pth", "a_e1_s2_x")]
    [InlineData("_e1_s2.pth", "_e1_s2")]
    [InlineData("a\u202Eb.pth", "ab")]
    public void TheNameIsTheFilesWithoutSuchAnEnding(string file, string name) => Assert.Equal(name, VoiceFinder.FromFile(Make(file))?.Name);

    [Theory]
    [InlineData("a.pth", Megabyte - 1)]
    [InlineData("a.pth", (4L << 30) + 1)]
    [InlineData("a.pt", Megabyte)]
    [InlineData("a.pth.zip", Megabyte)]
    public void AFileThatCannotBeAVoiceIsNone(string file, long size) => Assert.Null(VoiceFinder.FromFile(Make(file, size)));

    [Fact]
    public void TheLargestVoiceIsOne() => Assert.Equal(4L << 30, VoiceFinder.FromFile(Make("a.pth", 4L << 30))?.Bytes);

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("a.pth")]
    [InlineData("C:\\a\0.pth")]
    [InlineData(@"Q:\no\such.pth")]
    public void OddInputIsNoVoice(string? path)
    {
        Assert.Null(VoiceFinder.FromFile(path!));
        Assert.Empty(VoiceFinder.FindIn(path!));
    }

    [Theory]
    [InlineData("only.index", "only.index")]
    [InlineData("trained_IVF1_Flat_nprobe_1_anna_v2.index", null)]
    [InlineData("trained_anna.index", null)]
    [InlineData("x_trained_IVF1_Flat_nprobe_1_anna_v2.index", null)]
    [InlineData("one.index|two.index", null)]
    [InlineData("one.index|Anna.index", "Anna.index")]
    [InlineData("added_IVF1_Flat_nprobe_1_annabel_v2.index|added_IVF22_Flat_nprobe_16_anna_v2.index", "added_IVF22_Flat_nprobe_16_anna_v2.index")]
    [InlineData("added_IVF1_Flat_nprobe_1_annafull_v2.index|other.index", "added_IVF1_Flat_nprobe_1_annafull_v2.index")]
    [InlineData("trained_IVF1_Flat_nprobe_1_anna_v2.index|other.index", "other.index")]
    public void TheIndexIsTheOneWithItsNameOrTheOnlyOne(string files, string? expected)
    {
        var model = Make("anna_e5_s6.pth");
        foreach (var file in files.Split('|'))
        {
            Make(file, 1);
        }

        Assert.Equal(expected, Path.GetFileName(VoiceFinder.FromFile(model)!.Index));
    }

    [Fact]
    public void AnIndexOfTheVoiceBesideItOrWithoutContentIsNotTaken()
    {
        var bob = Make("bob.pth");
        Make("bob.index", 0);
        Assert.Null(VoiceFinder.FromFile(bob)!.Index);

        var index = Make("anna.index", 1);
        Assert.Equal(index, VoiceFinder.FromFile(bob)!.Index);
        Assert.Equal(index, VoiceFinder.FromFile(Make("anna.pth"))!.Index);
        Assert.Null(VoiceFinder.FromFile(bob)!.Index);
    }

    [Fact]
    public void TheVoicesOfAnEngineAreFoundWithTheirIndexesAndNothingElseOfIt()
    {
        var index = Make(@"engine\logs\anna\added_IVF1_Flat_nprobe_1_anna_v2.index", 1);
        Make(@"engine\logs\anna\trained_IVF1_Flat_nprobe_1_anna_v2.index", 1);
        Make(@"engine\logs\anna\G_2333333.pth");
        var other = Make(@"engine\assets\indices\bob.index", 1);
        Make(@"engine\assets\pretrained_v2\f0G48k.pth");
        Make(@"engine\runtime\x.pth");
        Make(@"engine\assets\weights\anna_e5_s6.pth");
        Make(@"engine\assets\weights\bob.pth");
        Make(@"engine\assets\weights\carl.pth");
        Make(@"mine\assets\dora.pth");
        Make(@"mine\logs\emil.pth");
        Make(@"1\2\3\4\fritz.pth");
        Make(@"1\2\3\4\5\deep.pth");

        var voices = VoiceFinder.FindIn(_directory.Path);

        Assert.Equal(["anna", "bob", "carl", "dora", "emil", "fritz"], voices.Select(voice => voice.Name));
        Assert.Equal([index, other, null, null, null, null], voices.Select(voice => voice.Index));
        Assert.Equal(["anna", "bob", "carl"], VoiceFinder.FindIn(_directory.Combine(@"engine\assets")).Select(voice => voice.Name));
    }

    [Fact]
    public void StatesOfOneTrainingKeepTheirEndings()
    {
        Make("anna_e5_s6.pth");
        Make("anna_e10_s12.pth");
        Make("bob_e1_s1.pth");
        Assert.Equal(["anna_e10_s12", "anna_e5_s6", "bob"], VoiceFinder.FindIn(_directory.Path).Select(voice => voice.Name));
    }

    [Theory]
    [InlineData("")]
    [InlineData("models")]
    [InlineData("..")]
    public void PresetsComeFirstWithTheirNamesAndValues(string chosen)
    {
        var (model, index) = (Make(@"project\models\anna\anna_e5_s6.pth"), Make(@"project\models\anna\full.index", 7));
        var absolute = Make(@"elsewhere\bob.pth");
        Make(@"project\models\a.pth");
        Preset("b", """{ "label": " Bob ", "voice": "bob", "settings": { "pth_path": PATH, "index_path": "", "pitch": 99, "index_rate": 0.7 } }""".Replace("PATH", JsonSerializer.Serialize(absolute), StringComparison.Ordinal));
        Preset("a2", """{ "label": "Second", "settings": { "pth_path": "models\\anna\\ANNA_e5_s6.pth" } }""");
        Preset("a1", """
            {
              "label": "Zoe", "voice": "anna", "locked": true,
              "settings": { "pth_path": "models/anna/anna_e5_s6.pth", "index_path": "models/anna/full.index", "pitch": 7, "formant": -1.5, "index_rate": 0.25, "rms_mix_rate": 0.75, "f0method": "rmvpe" }
            }
            """);

        var voices = VoiceFinder.FindIn(Path.GetFullPath(_directory.Combine(@"project\" + chosen)));

        Assert.Equal(new NewVoice("Bob", absolute, null, new(VoiceTuning.MaxPitch, 0, 0, 0.5)) { Bytes = Megabyte, IsPreset = true }, voices[0]);
        Assert.Equal(new NewVoice("Zoe", model, index, new(7, -1.5, 0.25, 0.75)) { Bytes = Megabyte + 7, IsPreset = true }, voices[1]);
        Assert.Equal(("a", false), (Assert.Single(voices[2..]).Name, voices[2].IsPreset));
    }

    [Theory]
    [InlineData("""{ "settings": { "pth_path": "models/gone.pth" } }""")]
    [InlineData("""{ "settings": { "pth_path": "../outside/x.pth" } }""")]
    [InlineData("""{ "settings": { "pth_path": "models/../../outside/x.pth" } }""")]
    [InlineData("""{ "settings": { "pth_path": "models/a.pth", "index_path": "../outside/x.index" } }""")]
    [InlineData("""{ "settings": { "pth_path": "models/a.pth", "index_path": "\\\\localhost\\share\\x.index" } }""")]
    [InlineData("""{ "settings": { "pth_path": "//localhost/share/x.pth" } }""")]
    [InlineData("""{ "settings": { "pth_path": "\\models\\a.pth" } }""")]
    [InlineData("""{ "settings": { "pth_path": "models/a\u0000.pth" } }""")]
    [InlineData("""{ "settings": { "pth_path": "models/a.pth", "pitch": "high" } }""")]
    [InlineData("""{ "settings": { "pth_path": "" } }""")]
    [InlineData("""{ "settings": null }""")]
    [InlineData("null")]
    [InlineData("[]")]
    [InlineData("{ \"settings\": ")]
    [InlineData("")]
    public void APresetThatIsDamagedOrLeadsElsewhereIsLeftOut(string json)
    {
        Make(@"outside\x.pth");
        Make(@"outside\x.index", 1);
        Make(@"project\models\a.pth");
        Preset("p", json.Replace("{ \"settings\"", "{ \"label\": \"Preset\", \"settings\"", StringComparison.Ordinal));
        Assert.Equal("a", Assert.Single(VoiceFinder.FindIn(_directory.Combine("project"))).Name);
    }

    [Fact]
    public void APresetThatIsTooLargeIsLeftOut()
    {
        Make(@"project\models\a.pth");
        var json = """{ "label": "Preset", "settings": { "pth_path": "models/a.pth" } }""";
        Preset("p", json);
        Assert.Equal("Preset", Assert.Single(VoiceFinder.FindIn(_directory.Combine("project"))).Name);
        Preset("p", json + new string(' ', 64 << 10));
        Assert.Equal("a", Assert.Single(VoiceFinder.FindIn(_directory.Combine("project"))).Name);
    }

    [Fact]
    public void LinksAreNotFollowed()
    {
        Make(@"outside\x.pth");
        Directory.CreateDirectory(_directory.Combine("search"));
        using var link = new FolderLink(_directory.Combine(@"search\link"), _directory.Combine("outside"));
        Assert.Empty(VoiceFinder.FindIn(_directory.Combine("search")));
    }

    private void Preset(string name, string json)
    {
        var folder = Directory.CreateDirectory(_directory.Combine(@"project\config\presets")).FullName;
        File.WriteAllText(Path.Combine(folder, name + ".json"), json);
    }

    // Only the size is set, so nothing is written, however large it is.
    private string Make(string path, long size = Megabyte)
    {
        path = _directory.Combine(path);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        using var file = File.Create(path);
        file.SetLength(size);
        return path;
    }
}
