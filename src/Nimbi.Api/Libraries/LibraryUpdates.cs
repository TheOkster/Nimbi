namespace Nimbi.Api.Libraries;

internal sealed class LibraryUpdates
{
    private long _revision;

    public long Revision => Interlocked.Read(ref _revision);
    public void NotifyUpdated() => Interlocked.Increment(ref _revision);
}
