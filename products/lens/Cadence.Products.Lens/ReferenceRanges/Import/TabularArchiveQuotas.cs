using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Xml;
using System.Xml.Linq;

namespace Cadence.Products.Lens.ReferenceRanges.Import;

/// <summary>
/// Archive, decompression ratio, and XML complexity quotas for OpenXML spreadsheet parsing.
/// </summary>
public sealed record TabularArchiveQuotas(
    int MaxEntryCount = TabularArchiveQuotas.DefaultMaxEntryCount,
    long MaxEntryUncompressedBytes = TabularArchiveQuotas.DefaultMaxEntryUncompressedBytes,
    long MaxTotalUncompressedBytes = TabularArchiveQuotas.DefaultMaxTotalUncompressedBytes,
    int MaxCompressionRatio = TabularArchiveQuotas.DefaultMaxCompressionRatio,
    long EntryRatioMinUncompressedBytes = TabularArchiveQuotas.DefaultEntryRatioMinUncompressedBytes,
    long ArchiveRatioMinUncompressedBytes = TabularArchiveQuotas.DefaultArchiveRatioMinUncompressedBytes,
    long MaxCompressedArchiveBytes = TabularArchiveQuotas.DefaultMaxCompressedArchiveBytes,
    long MaxCharactersInDocument = TabularArchiveQuotas.DefaultMaxCharactersInDocument,
    int MaxSharedStrings = TabularArchiveQuotas.DefaultMaxSharedStrings,
    int MaxWorksheetRows = TabularArchiveQuotas.DefaultMaxWorksheetRows)
{
    public const int DefaultMaxEntryCount = 256;
    public const long DefaultMaxEntryUncompressedBytes = 32L * 1024 * 1024; // 32 MiB
    public const long DefaultMaxTotalUncompressedBytes = 64L * 1024 * 1024; // 64 MiB
    public const int DefaultMaxCompressionRatio = 100;
    public const long DefaultEntryRatioMinUncompressedBytes = 1_024L; // 1 KiB
    public const long DefaultArchiveRatioMinUncompressedBytes = 4_096L; // 4 KiB
    public const long DefaultMaxCompressedArchiveBytes = 50L * 1024 * 1024; // 50 MiB
    public const long DefaultMaxCharactersInDocument = 32L * 1024 * 1024; // 32M characters
    public const int DefaultMaxSharedStrings = 262_144;
    public const int DefaultMaxWorksheetRows = 65_536;

    public static TabularArchiveQuotas Default { get; } = new();
}

internal sealed class TabularQuotaTracker
{
    private readonly TabularArchiveQuotas _quotas;
    private readonly long? _compressedArchiveBytes;
    private int _entriesOpened;
    private long _totalUncompressedBytes;

    public TabularQuotaTracker(TabularArchiveQuotas quotas, long? compressedArchiveBytes = null)
    {
        ArgumentNullException.ThrowIfNull(quotas);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(quotas.MaxEntryCount);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(quotas.MaxEntryUncompressedBytes);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(quotas.MaxTotalUncompressedBytes);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(quotas.MaxCompressionRatio);
        ArgumentOutOfRangeException.ThrowIfNegative(quotas.EntryRatioMinUncompressedBytes);
        ArgumentOutOfRangeException.ThrowIfNegative(quotas.ArchiveRatioMinUncompressedBytes);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(quotas.MaxCompressedArchiveBytes);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(quotas.MaxCharactersInDocument);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(quotas.MaxSharedStrings);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(quotas.MaxWorksheetRows);

        _quotas = quotas;
        _compressedArchiveBytes = compressedArchiveBytes;
    }

    public TabularArchiveQuotas Quotas => _quotas;

    public void ValidateCompressedArchiveLength(long compressedBytes)
    {
        if (compressedBytes > _quotas.MaxCompressedArchiveBytes)
        {
            throw new InvalidOperationException(
                $"XLSX archive compressed size ({compressedBytes} bytes) exceeds maximum limit of {_quotas.MaxCompressedArchiveBytes} bytes.");
        }
    }

    public void ValidateDeclaredArchiveEntryCount(int entryCount)
    {
        if (entryCount > _quotas.MaxEntryCount)
        {
            throw new InvalidOperationException(
                $"XLSX archive entry count ({entryCount}) exceeds maximum limit of {_quotas.MaxEntryCount}.");
        }
    }

    public Stream OpenBoundedEntryStream(ZipArchiveEntry entry)
    {
        int updatedEntries = Interlocked.Increment(ref _entriesOpened);
        if (updatedEntries > _quotas.MaxEntryCount)
        {
            throw new InvalidOperationException(
                $"XLSX archive exceeds maximum opened entry limit of {_quotas.MaxEntryCount}.");
        }

        long effectiveEntryCompressedBytes = ResolveEffectiveEntryCompressedBytes(entry.CompressedLength);

        long declaredLength = entry.Length;
        if (declaredLength > _quotas.MaxEntryUncompressedBytes)
        {
            throw new InvalidOperationException(
                $"ZIP entry '{entry.FullName}' declared length ({declaredLength} bytes) exceeds maximum per-entry limit of {_quotas.MaxEntryUncompressedBytes} bytes.");
        }

        long uncompressedBefore = Interlocked.Read(ref _totalUncompressedBytes);
        if (declaredLength > 0 && uncompressedBefore + declaredLength > _quotas.MaxTotalUncompressedBytes)
        {
            throw new InvalidOperationException(
                $"XLSX archive declared payload exceeds maximum total decompressed size limit of {_quotas.MaxTotalUncompressedBytes} bytes.");
        }

        EnforceExpansionRatio(
            entry.FullName,
            declaredLength,
            effectiveEntryCompressedBytes,
            uncompressedBefore + Math.Max(0L, declaredLength));

        Stream rawStream = entry.Open();
        return new TabularQuotaReadStream(rawStream, entry.FullName, effectiveEntryCompressedBytes, this);
    }

    public void RecordBytesRead(string entryName, long entryBytesRead, int deltaBytes, long effectiveEntryCompressedBytes)
    {
        if (entryBytesRead > _quotas.MaxEntryUncompressedBytes)
        {
            throw new InvalidOperationException(
                $"ZIP entry '{entryName}' exceeds maximum uncompressed size limit of {_quotas.MaxEntryUncompressedBytes} bytes.");
        }

        long totalUncompressed = Interlocked.Add(ref _totalUncompressedBytes, deltaBytes);
        if (totalUncompressed > _quotas.MaxTotalUncompressedBytes)
        {
            throw new InvalidOperationException(
                $"XLSX archive exceeds maximum total decompressed size limit of {_quotas.MaxTotalUncompressedBytes} bytes.");
        }

        EnforceExpansionRatio(entryName, entryBytesRead, effectiveEntryCompressedBytes, totalUncompressed);
    }

    private void EnforceExpansionRatio(
        string entryName,
        long entryUncompressedBytes,
        long effectiveEntryCompressedBytes,
        long archiveUncompressedBytes)
    {
        if (entryUncompressedBytes > _quotas.EntryRatioMinUncompressedBytes
            && (Int128)entryUncompressedBytes > (Int128)effectiveEntryCompressedBytes * _quotas.MaxCompressionRatio)
        {
            throw new InvalidOperationException(
                $"ZIP entry '{entryName}' exceeds maximum {_quotas.MaxCompressionRatio}:1 decompression ratio limit.");
        }

        if (_compressedArchiveBytes is > 0L and var archiveCompressed
            && archiveUncompressedBytes > _quotas.ArchiveRatioMinUncompressedBytes
            && (Int128)archiveUncompressedBytes > (Int128)archiveCompressed * _quotas.MaxCompressionRatio)
        {
            throw new InvalidOperationException(
                $"XLSX archive exceeds maximum {_quotas.MaxCompressionRatio}:1 decompression ratio limit.");
        }
    }

    private long ResolveEffectiveEntryCompressedBytes(long rawCompressedLength)
    {
        if (_compressedArchiveBytes is not (> 0L and var archiveBytes))
        {
            return Math.Max(1L, rawCompressedLength);
        }

        return rawCompressedLength > 0L ? Math.Min(rawCompressedLength, archiveBytes) : 1L;
    }
}

internal sealed class TabularQuotaReadStream(
    Stream inner,
    string entryName,
    long effectiveEntryCompressedBytes,
    TabularQuotaTracker tracker) : Stream
{
    private long _entryBytesRead;

    public override bool CanRead => true;

    public override bool CanSeek => false;

    public override bool CanWrite => false;

    public override long Length => throw new NotSupportedException();

    public override long Position
    {
        get => throw new NotSupportedException();
        set => throw new NotSupportedException();
    }

    public override void Flush()
    {
    }

    public override int Read(byte[] buffer, int offset, int count) =>
        Read(buffer.AsSpan(offset, count));

    public override int Read(Span<byte> buffer)
    {
        if (buffer.IsEmpty)
        {
            return 0;
        }

        int bytesRead;
        try
        {
            bytesRead = inner.Read(buffer);
        }
        catch (InvalidDataException ex)
        {
            throw new InvalidOperationException(
                $"Invalid XLSX compressed stream for '{entryName}': {ex.Message}", ex);
        }

        if (bytesRead > 0)
        {
            _entryBytesRead += bytesRead;
            tracker.RecordBytesRead(entryName, _entryBytesRead, bytesRead, effectiveEntryCompressedBytes);
        }

        return bytesRead;
    }

    public override Task<int> ReadAsync(byte[] buffer, int offset, int count, CancellationToken cancellationToken) =>
        ReadAsync(buffer.AsMemory(offset, count), cancellationToken).AsTask();

    public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
    {
        if (buffer.IsEmpty)
        {
            return 0;
        }

        int bytesRead;
        try
        {
            bytesRead = await inner.ReadAsync(buffer, cancellationToken).ConfigureAwait(false);
        }
        catch (InvalidDataException ex)
        {
            throw new InvalidOperationException(
                $"Invalid XLSX compressed stream for '{entryName}': {ex.Message}", ex);
        }

        if (bytesRead > 0)
        {
            _entryBytesRead += bytesRead;
            tracker.RecordBytesRead(entryName, _entryBytesRead, bytesRead, effectiveEntryCompressedBytes);
        }

        return bytesRead;
    }

    public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();

    public override void SetLength(long value) => throw new NotSupportedException();

    public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            inner.Dispose();
        }

        base.Dispose(disposing);
    }

    public override async ValueTask DisposeAsync()
    {
        await inner.DisposeAsync().ConfigureAwait(false);
        await base.DisposeAsync().ConfigureAwait(false);
    }
}
