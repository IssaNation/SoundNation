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
        Assert.True(source.IsDisposed);
    }

    [Fact]
    public void ANotificationInDeliveryCanListTheDevicesWhileTheOldSourceIsDropped()
    {
        // Unregistering from Windows waits for a notification that is being delivered. If its
        // handler lists the devices, that must not wait for the call that is unregistering.
        var working = new FakeEndpointSource { GetEndpoints = () => [Headphones] };
        var failing = new FakeEndpointSource
        {
            GetEndpoints = () => throw new CoreAudioException(AudioServiceNotRunning),
        };
        var sources = new Queue<FakeEndpointSource>([failing, working]);
        using var catalog = new AudioDeviceCatalog(sources.Dequeue);
        IReadOnlyList<AudioDeviceInfo>? listed = null;
        var finished = false;
        failing.Disposing = () =>
        {
            var delivery = new Thread(() => listed = catalog.Enumerate()) { IsBackground = true };
            delivery.Start();
            finished = delivery.Join(TimeSpan.FromSeconds(10));
        };

        Assert.Empty(catalog.Enumerate());

        Assert.True(finished, "Listing the devices waited for the source that was being dropped.");
        Assert.Equal([Headphones], listed);
        Assert.True(failing.IsDisposed);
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
