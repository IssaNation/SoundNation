using System.Runtime.InteropServices;
using NAudio.CoreAudioApi;

namespace SoundNation.Audio.Tests;

public sealed class AudioDeviceCatalogTests
{
    private const int ClassNotRegistered = unchecked((int)0x80040154);
    private const int AudioServiceNotRunning = unchecked((int)0x88890010);

    private static readonly AudioDeviceInfo Headphones =
        new("{0.0.0.00000000}.{headphones}", "Headphones", AudioDeviceDirection.Render, 48000, 2);

    [Fact]
    public void EnumerateReturnsTheSourceEndpoints()
    {
        var source = new FakeEndpointSource { GetEndpoints = () => [Headphones] };
        using var catalog = new AudioDeviceCatalog(() => source);

        Assert.Equal([Headphones], catalog.Enumerate());
    }

    [Fact]
    public void EnumerateReturnsAnEmptyListWhenTheAudioServiceCannotBeCreated()
    {
        using var catalog = new AudioDeviceCatalog(() => throw Marshal.GetExceptionForHR(ClassNotRegistered)!);

        Assert.Empty(catalog.Enumerate());
    }

    [Fact]
    public void EnumerateReturnsAnEmptyListWhenTheAudioServiceIsNotRunning()
    {
        var source = new FakeEndpointSource
        {
            GetEndpoints = () => throw new CoreAudioException(AudioServiceNotRunning),
        };
        using var catalog = new AudioDeviceCatalog(() => source);

        Assert.Empty(catalog.Enumerate());
        Assert.Null(catalog.TryEnumerate());
        Assert.True(SpinWait.SpinUntil(() => source.IsDisposed, TimeSpan.FromSeconds(30)));
    }

    [Fact]
    public void AHandlerCanListTheDevicesWhenThatDropsTheSourceThatIsNotifying()
    {
        // Unregistering from Windows waits for a notification that is being delivered, so it must
        // hold up neither the handler that lists the devices nor another thread that does.
        var working = new FakeEndpointSource { GetEndpoints = () => [Headphones] };
        var failing = new FakeEndpointSource();
        var sources = new Queue<FakeEndpointSource>([failing, working]);
        using var catalog = new AudioDeviceCatalog(sources.Dequeue);
        Assert.Empty(catalog.Enumerate());

        using var delivered = new ManualResetEventSlim();
        using var disposed = new ManualResetEventSlim();
        var deliveredInTime = false;
        IReadOnlyList<AudioDeviceInfo>? listed = null;
        failing.GetEndpoints = () => throw new CoreAudioException(AudioServiceNotRunning);
        failing.Disposing = () =>
        {
            deliveredInTime = delivered.Wait(TimeSpan.FromSeconds(10), CancellationToken.None);
            disposed.Set();
        };
        catalog.DevicesChanged += (_, _) => listed = catalog.Enumerate();

        failing.RaiseChanged();
        delivered.Set();

        Assert.True(disposed.Wait(TimeSpan.FromSeconds(30), TestContext.Current.CancellationToken), "The dropped source was never disposed.");
        Assert.True(deliveredInTime, "The notification waited for its own source to be disposed.");
        Assert.Equal([Headphones], listed);
        Assert.False(working.IsDisposed);
    }

    [Fact]
    public void EnumerateReturnsAnEmptyListWhenAccessIsDenied()
    {
        using var catalog = new AudioDeviceCatalog(() => throw new UnauthorizedAccessException());

        Assert.Empty(catalog.Enumerate());
    }

    [Fact]
    public void EnumerateTriesAgainAfterTheAudioServiceComesBack()
    {
        var attempts = 0;
        var working = new FakeEndpointSource { GetEndpoints = () => [Headphones] };
        using var catalog = new AudioDeviceCatalog(() =>
            ++attempts == 1 ? throw new CoreAudioException(AudioServiceNotRunning) : working);

        Assert.Empty(catalog.Enumerate());
        Assert.Equal([Headphones], catalog.Enumerate());
        Assert.Equal(2, attempts);
    }

    [Fact]
    public void AfterTheAudioServiceWasRestartedOneCallIsEnough()
    {
        // What came from the old service keeps failing, also when the new one is there.
        var old = new FakeEndpointSource { GetEndpoints = () => [Headphones] };
        var working = new FakeEndpointSource { GetEndpoints = () => [Headphones] };
        var sources = new Queue<FakeEndpointSource>([old, working]);
        using var catalog = new AudioDeviceCatalog(sources.Dequeue);
        var raised = 0;
        catalog.DevicesChanged += (_, _) => raised++;
        _ = catalog.Enumerate();
        old.GetEndpoints = () => throw new CoreAudioException(AudioServiceNotRunning);

        Assert.Equal([Headphones], catalog.TryEnumerate());

        working.RaiseChanged();
        Assert.Equal(1, raised);
        Assert.True(SpinWait.SpinUntil(() => old.IsDisposed, TimeSpan.FromSeconds(30)));
    }

    [Fact]
    public void ErrorsThatAreNotAboutTheAudioServiceAreNotHidden()
    {
        using var catalog = new AudioDeviceCatalog(() => throw new InvalidOperationException("bug"));

        Assert.Throws<InvalidOperationException>(() => catalog.Enumerate());
    }

    [Fact]
    public void SourceChangesRaiseDevicesChanged()
    {
        var source = new FakeEndpointSource();
        using var catalog = new AudioDeviceCatalog(() => source);
        var raised = 0;
        catalog.DevicesChanged += (_, _) => raised++;

        _ = catalog.Enumerate();
        source.RaiseChanged();

        Assert.True(source.IsWatching);
        Assert.Equal(1, raised);
    }

    [Fact]
    public void TheSourceIsCreatedOnceAndDisposedWithTheCatalog()
    {
        var created = 0;
        var source = new FakeEndpointSource();
        var catalog = new AudioDeviceCatalog(() =>
        {
            created++;
            return source;
        });

        _ = catalog.Enumerate();
        _ = catalog.Enumerate();
        catalog.Dispose();

        Assert.Equal(1, created);
        Assert.True(source.IsDisposed);
        Assert.Throws<ObjectDisposedException>(() => catalog.Enumerate());
    }

    [Fact]
    public void TheRealCatalogDoesNotThrowWithOrWithoutAudioHardware()
    {
        // CI runners have no audio service: this must return an empty list there, and this PC's
        // endpoints on a desktop. Either way it only reads; nothing is opened or played.
        using var catalog = new AudioDeviceCatalog();

        var endpoints = catalog.Enumerate();

        Assert.All(endpoints, endpoint => Assert.False(string.IsNullOrEmpty(endpoint.Id)));
    }
}
