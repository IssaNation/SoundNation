using System.Net;
using System.Net.Http.Headers;
using SoundNation.Core.VoiceChanging.Fetching;

namespace SoundNation.Core.Tests.VoiceChanging.Fetching;

public sealed class FileFetcherTests : IDisposable
{
    private readonly TemporaryDirectory _directory = new();
    private readonly CancellationToken _cancellationToken = TestContext.Current.CancellationToken;
    private readonly FakeServer _server = new();
    private readonly ImpatientTime _time = new();
    private readonly HttpClient _client;
    private readonly FileFetcher _fetcher;
    private readonly byte[] _content = MakeContent(1_000_000);
    private readonly RemoteFile _file;
    private readonly string _path;

    public FileFetcherTests()
    {
        _client = new(_server);
        _fetcher = new(_client, _time);
        _file = _server.Add("file", _content);
        _path = _directory.Combine("file.part");
    }

    public void Dispose()
    {
        _client.Dispose();
        _server.Dispose();
        _directory.Dispose();
    }

    [Fact]
    public async Task AFileIsDownloaded()
    {
        var progress = new List<long>();

        await _fetcher.FetchAsync(_file, _path, progress.Add, _cancellationToken);

        Assert.Equal(_content, File.ReadAllBytes(_path));
        Assert.Equal([("file", 0L)], _server.Requests);
        Assert.Equal(_content.Length, progress[^1]);
        Assert.Equal(progress.Order(), progress);
    }

    [Fact]
    public async Task ADownloadGoesOnWhereItBrokeOff()
    {
        _server.BreaksAfter = 400_000;

        await _fetcher.FetchAsync(_file, _path, null, _cancellationToken);

        Assert.Equal(_content, File.ReadAllBytes(_path));
        Assert.Equal([("file", 0L), ("file", 400_000L), ("file", 800_000L)], _server.Requests);
        Assert.Equal(FileFetcher.Pauses.Take(2), _time.Pauses);
    }

    [Fact]
    public async Task WhatIsThereFromAnotherTimeIsUsed()
    {
        File.WriteAllBytes(_path, _content[..700_000]);

        await _fetcher.FetchAsync(_file, _path, null, _cancellationToken);

        Assert.Equal(_content, File.ReadAllBytes(_path));
        Assert.Equal([("file", 700_000L)], _server.Requests);
    }

    [Fact]
    public async Task ACompleteFileIsCheckedWithoutARequest()
    {
        File.WriteAllBytes(_path, _content);

        await _fetcher.FetchAsync(_file, _path, null, _cancellationToken);

        Assert.Empty(_server.Requests);
    }

    [Theory]
    [InlineData(700_000)]
    [InlineData(1_000_000)]
    [InlineData(1_000_001)]
    public async Task AWrongBeginningIsDownloadedAgain(int length)
    {
        File.WriteAllBytes(_path, new byte[length]);

        await _fetcher.FetchAsync(_file, _path, null, _cancellationToken);

        Assert.Equal(_content, File.ReadAllBytes(_path));
        Assert.Equal(("file", 0L), _server.Requests[^1]);
    }

    [Fact]
    public async Task AServerThatOnlyGivesWholeFilesIsUnderstood()
    {
        File.WriteAllBytes(_path, _content[..700_000]);
        _server.Instead = (_, content) => FakeServer.Give(content);

        await _fetcher.FetchAsync(_file, _path, null, _cancellationToken);

        Assert.Equal(_content, File.ReadAllBytes(_path));
        Assert.Single(_server.Requests);
    }

    [Fact]
    public async Task AnotherPartThanTheOneAskedForIsNotUsed()
    {
        File.WriteAllBytes(_path, _content[..700_000]);
        _server.Instead = (request, content) => request.Headers.Range is null ? null : FakeServer.Give(content, from: 600_000);

        await _fetcher.FetchAsync(_file, _path, null, _cancellationToken);

        Assert.Equal(_content, File.ReadAllBytes(_path));
        Assert.Equal([("file", 700_000L), ("file", 0L)], _server.Requests);
    }

    [Fact]
    public async Task AnotherFileThanItShouldBeIsRefused()
    {
        var other = _content.ToArray();
        other[500_000]++;
        _server.Instead = (_, _) => FakeServer.Give(other);

        await AssertFailsAsync(FetchProblem.Changed);

        Assert.Single(_server.Requests);
        Assert.Equal(0, new FileInfo(_path).Length);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task AFileOfAnotherSizeIsRefused(bool saysSo)
    {
        _server.Instead = (_, content) =>
        {
            var response = FakeServer.Give([.. content, 1]);
            if (!saysSo)
            {
                response.Content = new StreamContent(new Unseekable([.. content, 1]));
            }

            return response;
        };

        await AssertFailsAsync(FetchProblem.Changed);

        Assert.Single(_server.Requests);
    }

    [Fact]
    public async Task AConnectionThatBreaksAgainAndAgainIsGivenUp()
    {
        _server.BreaksAfter = 1000;

        await AssertFailsAsync(FetchProblem.Connection);

        Assert.Equal(FileFetcher.Pauses, _time.Pauses);
        Assert.Equal(1000 * (FileFetcher.Pauses.Count + 1), new FileInfo(_path).Length);
    }

    // Each time it seems to get on, and never gets further.
    [Fact]
    public async Task AServerThatAlwaysBeginsAgainIsGivenUp()
    {
        var content = new byte[24 << 20];
        var file = _server.Add("large", content);
        _server.Instead = (request, _) => request.Headers.Range is null
            ? FakeServer.Give(content, breaksAfter: 20 << 20)
            : new(HttpStatusCode.RequestedRangeNotSatisfiable);

        var exception = await Assert.ThrowsAsync<FetchException>(() => _fetcher.FetchAsync(file, _path, null, _cancellationToken));

        Assert.Equal(FetchProblem.Connection, exception.Problem);
        Assert.InRange(_server.Requests.Count, 7, 15);
    }

    [Fact]
    public async Task AServerThatSaysNothingIsGivenUp()
    {
        _time.IsSilent = true;
        _server.Instead = (_, content) => new(HttpStatusCode.OK) { Content = new StreamContent(new Silent()) { Headers = { ContentLength = content.Length } } };

        await AssertFailsAsync(FetchProblem.Connection);

        Assert.Equal(FileFetcher.Pauses, _time.Pauses);
    }

    [Theory]
    [InlineData(HttpStatusCode.NotFound, FetchProblem.Gone)]
    [InlineData(HttpStatusCode.Forbidden, FetchProblem.Gone)]
    [InlineData(HttpStatusCode.ProxyAuthenticationRequired, FetchProblem.Proxy)]
    public async Task WhatNoTryChangesIsToldAtOnce(HttpStatusCode code, FetchProblem problem)
    {
        _server.Instead = (_, _) => new(code);

        await AssertFailsAsync(problem);

        Assert.Single(_server.Requests);
        Assert.Empty(_time.Pauses);
    }

    [Theory]
    [InlineData(30, 30)]
    [InlineData(9999, 120)]
    public async Task ABusyServerIsLeftAloneForAsLongAsItWants(int wanted, int waited)
    {
        var isBusy = true;
        _server.Instead = (_, _) =>
        {
            if (!isBusy)
            {
                return null;
            }

            isBusy = false;
            return new(HttpStatusCode.ServiceUnavailable) { Headers = { RetryAfter = new RetryConditionHeaderValue(TimeSpan.FromSeconds(wanted)) } };
        };

        await _fetcher.FetchAsync(_file, _path, null, _cancellationToken);

        Assert.Equal([TimeSpan.FromSeconds(waited)], _time.Pauses);
        Assert.Equal(_content, File.ReadAllBytes(_path));
    }

    [Fact]
    public async Task WhatIsThereStaysWhenTheUserStopsIt()
    {
        using var cancellation = CancellationTokenSource.CreateLinkedTokenSource(_cancellationToken);

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => _fetcher.FetchAsync(_file, _path, _ => cancellation.Cancel(), cancellation.Token));

        var there = File.ReadAllBytes(_path);
        Assert.NotEmpty(there);
        Assert.Equal(_content[..there.Length], there);
    }

    [Fact]
    public async Task AFileThatCannotBeWrittenIsAProblemOfTheDisk()
    {
        Directory.CreateDirectory(_path);

        await AssertFailsAsync(FetchProblem.Disk);

        Assert.Empty(_server.Requests);
    }

    internal static byte[] MakeContent(int length)
    {
        var content = new byte[length];
        new Random(length).NextBytes(content);
        return content;
    }

    private async Task AssertFailsAsync(FetchProblem problem)
    {
        var exception = await Assert.ThrowsAsync<FetchException>(() => _fetcher.FetchAsync(_file, _path, null, _cancellationToken));
        Assert.Equal(problem, exception.Problem);
        Assert.DoesNotContain(_directory.Path, exception.Message, StringComparison.OrdinalIgnoreCase);
    }

    // So that nobody can know how long it is.
    private sealed class Unseekable(byte[] content) : MemoryStream(content)
    {
        public override bool CanSeek => false;
    }

    private sealed class Silent : MemoryStream
    {
        public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
        {
            await Task.Delay(Timeout.Infinite, cancellationToken);
            return 0;
        }
    }
}
