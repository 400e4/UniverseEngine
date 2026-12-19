using System.Threading.Channels;

namespace Universe.Streaming;

/// <summary>Bounded handoff of immutable requests. Producers may retry when capacity becomes available.</summary>
public sealed class BoundedJobQueue<T>
{
    private readonly Channel<T> _channel;

    public BoundedJobQueue(int capacity)
    {
        _channel = Channel.CreateBounded<T>(new BoundedChannelOptions(capacity)
        {
            FullMode = BoundedChannelFullMode.Wait,
            AllowSynchronousContinuations = false,
        });
    }

    public bool TryEnqueue(T job) => _channel.Writer.TryWrite(job);

    public ValueTask<T> DequeueAsync(CancellationToken cancellationToken) =>
        _channel.Reader.ReadAsync(cancellationToken);

    public void Complete() => _channel.Writer.TryComplete();
}
