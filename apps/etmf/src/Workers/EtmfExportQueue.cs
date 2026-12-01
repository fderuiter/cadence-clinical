using System.Threading;
using System.Threading.Channels;
using System.Threading.Tasks;

namespace Cadence.Apps.Etmf.Workers;

public sealed class EtmfExportQueue
{
    private readonly Channel<(string JobId, string? TenantCode)> _channel =
        Channel.CreateBounded<(string JobId, string? TenantCode)>(new BoundedChannelOptions(100)
        {
            FullMode = BoundedChannelFullMode.Wait,
        });

    public async ValueTask EnqueueAsync(string jobId, string? tenantCode, CancellationToken ct = default)
    {
        await _channel.Writer.WriteAsync((jobId, tenantCode), ct);
    }

    public ValueTask<(string JobId, string? TenantCode)> DequeueWithTenantAsync(CancellationToken ct = default) =>
        _channel.Reader.ReadAsync(ct);

    public bool TryDequeue(out string jobId, out string? tenantCode)
    {
        if (_channel.Reader.TryRead(out var item))
        {
            jobId = item.JobId;
            tenantCode = item.TenantCode;
            return true;
        }

        jobId = default!;
        tenantCode = null;
        return false;
    }
}
