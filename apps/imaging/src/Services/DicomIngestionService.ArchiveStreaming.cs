using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Runtime.ExceptionServices;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Channels;
using System.Threading.Tasks;

using Cadence.Apps.Imaging.Domain;
using Cadence.Apps.Imaging.Infrastructure.Persistence;
using Cadence.Deid;
using Cadence.Kernel.Time;

using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Cadence.Apps.Imaging.Services;

public sealed partial class DicomIngestionService
{
    private static async Task ProduceSliceWorkItemsAsync(
        BatchIngestionRequest request,
        ChannelWriter<QueuedSliceWorkItem> writer,
        ConcurrentBag<string> skippedNonDicomFiles,
        Action<int> incrementTotalFiles,
        BatchQuotaTracker quotaTracker,
        CancellationToken cancellationToken)
    {
        await foreach (var item in EnumerateUnifiedBatchStreamsAsync(request, skippedNonDicomFiles, incrementTotalFiles, quotaTracker, cancellationToken).ConfigureAwait(false))
        {
            byte[] headerBytes = new byte[4];
            int headerRead = await item.ContentStream.ReadAtLeastAsync(headerBytes, headerBytes.Length, throwOnEndOfStream: false, cancellationToken).ConfigureAwait(false);

            if (headerRead == 0)
            {
                quotaTracker.RecordEntry();
                incrementTotalFiles(1);
                skippedNonDicomFiles.Add(item.FileName);
                continue;
            }

            bool isZipCandidate = headerRead >= 4 && IsZipSignatureOrExtension(item.FileName, item.IsZipHint, headerBytes);
            if (!isZipCandidate)
            {
                quotaTracker.RecordEntry();
                await using var combined = new PrefixReadStream(headerBytes, headerRead, item.ContentStream);
                var (pooledSlice, sha256, _) = await quotaTracker.CopyAndHashSliceBoundedAsync(combined, item.FileName, cancellationToken).ConfigureAwait(false);
                try
                {
                    incrementTotalFiles(1);
                    await writer.WriteAsync(new QueuedSliceWorkItem(item.FileName, pooledSlice, sha256), cancellationToken).ConfigureAwait(false);
                }
                catch
                {
                    await pooledSlice.DisposeAsync().ConfigureAwait(false);
                    throw;
                }

                continue;
            }

            await ProcessZipCandidateAsync(
                item,
                headerBytes,
                headerRead,
                writer,
                skippedNonDicomFiles,
                incrementTotalFiles,
                quotaTracker,
                cancellationToken).ConfigureAwait(false);
        }
    }

    private static async Task ProcessZipCandidateAsync(
        BatchStreamItem item,
        byte[] headerBytes,
        int headerRead,
        ChannelWriter<QueuedSliceWorkItem> writer,
        ConcurrentBag<string> skippedNonDicomFiles,
        Action<int> incrementTotalFiles,
        BatchQuotaTracker quotaTracker,
        CancellationToken cancellationToken)
    {
        string? tempZipPath = null;
        FileStream? tempZipStream = null;
        try
        {
            Stream seekableZipStream;
            long archiveStartPosition = 0;

            if (item.ContentStream.CanSeek)
            {
                archiveStartPosition = item.ContentStream.Position - headerRead;
                item.ContentStream.Position = archiveStartPosition;
                quotaTracker.ValidateCompressedArchiveLength(item.ContentStream.Length - archiveStartPosition);
                seekableZipStream = item.ContentStream;
            }
            else
            {
                tempZipPath = Path.Combine(Path.GetTempPath(), $"cadence-dicom-batch-{Guid.NewGuid():N}.zip");
                tempZipStream = new FileStream(
                    tempZipPath,
                    FileMode.CreateNew,
                    FileAccess.ReadWrite,
                    FileShare.None,
                    bufferSize: BatchStreamHelpers.PooledBufferSize,
                    FileOptions.Asynchronous);

                await tempZipStream.WriteAsync(headerBytes.AsMemory(0, headerRead), cancellationToken).ConfigureAwait(false);
                await quotaTracker.CopySpooledArchiveBoundedAsync(item.ContentStream, tempZipStream, headerRead, cancellationToken).ConfigureAwait(false);
                await tempZipStream.FlushAsync(cancellationToken).ConfigureAwait(false);
                tempZipStream.Position = 0;
                seekableZipStream = tempZipStream;
            }

            ZipArchive? zip = null;
            try
            {
                zip = await ZipArchive.CreateAsync(seekableZipStream, ZipArchiveMode.Read, leaveOpen: true, entryNameEncoding: null, cancellationToken).ConfigureAwait(false);
            }
            catch (Exception ex) when (ex is not OperationCanceledException and not BatchPayloadTooLargeException)
            {
                quotaTracker.RecordEntry();
                seekableZipStream.Position = archiveStartPosition;
                var (fallbackSlice, fallbackSha256, _) = await quotaTracker.CopyAndHashSliceBoundedAsync(seekableZipStream, item.FileName, cancellationToken).ConfigureAwait(false);
                try
                {
                    incrementTotalFiles(1);
                    await writer.WriteAsync(new QueuedSliceWorkItem(item.FileName, fallbackSlice, fallbackSha256), cancellationToken).ConfigureAwait(false);
                }
                catch
                {
                    await fallbackSlice.DisposeAsync().ConfigureAwait(false);
                    throw;
                }
            }

            if (zip is not null)
            {
                await using (zip.ConfigureAwait(false))
                {
                    long compressedArchiveBytes = Math.Max(1L, seekableZipStream.Length - archiveStartPosition);
                    await EnumerateZipEntriesBoundedAsync(
                        zip,
                        compressedArchiveBytes,
                        writer,
                        skippedNonDicomFiles,
                        incrementTotalFiles,
                        quotaTracker,
                        cancellationToken).ConfigureAwait(false);
                }
            }
        }
        finally
        {
            if (tempZipStream is not null)
            {
                await tempZipStream.DisposeAsync().ConfigureAwait(false);
            }

            BatchStreamHelpers.DeleteTempFileSafely(tempZipPath);
        }
    }

    private static async Task EnumerateZipEntriesBoundedAsync(
        ZipArchive zip,
        long compressedArchiveBytes,
        ChannelWriter<QueuedSliceWorkItem> writer,
        ConcurrentBag<string> skippedNonDicomFiles,
        Action<int> incrementTotalFiles,
        BatchQuotaTracker quotaTracker,
        CancellationToken cancellationToken)
    {
        quotaTracker.ValidateDeclaredArchiveEntryCount(zip.Entries.Count);
        long archiveUncompressedBytes = 0;

        foreach (var entry in zip.Entries)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (string.IsNullOrEmpty(entry.Name) || entry.FullName.EndsWith('/') || entry.FullName.EndsWith('\\'))
            {
                continue;
            }

            quotaTracker.RecordEntry();
            quotaTracker.ValidateDeclaredEntryLength(entry.FullName, entry.Length);

            incrementTotalFiles(1);
            PooledBlockStream? entryPooled = null;
            string entrySha256;
            long effectiveEntryCompressedBytes = entry.CompressedLength > 0
                ? Math.Min(entry.CompressedLength, compressedArchiveBytes)
                : compressedArchiveBytes;

            try
            {
                await using var entryStream = await entry.OpenAsync(cancellationToken).ConfigureAwait(false);
                (entryPooled, entrySha256, long entryBytesRead) = await quotaTracker.CopyAndHashZipEntryBoundedAsync(
                    entryStream,
                    entryName: entry.FullName,
                    effectiveEntryCompressedBytes: effectiveEntryCompressedBytes,
                    compressedArchiveBytes: compressedArchiveBytes,
                    archiveUncompressedBeforeEntry: archiveUncompressedBytes,
                    cancellationToken: cancellationToken).ConfigureAwait(false);
                archiveUncompressedBytes += entryBytesRead;
            }
            catch (Exception ex) when (ex is not OperationCanceledException and not BatchPayloadTooLargeException)
            {
                if (entryPooled is not null)
                {
                    await entryPooled.DisposeAsync().ConfigureAwait(false);
                }

                skippedNonDicomFiles.Add(entry.FullName);
                continue;
            }

            try
            {
                await writer.WriteAsync(new QueuedSliceWorkItem(entry.FullName, entryPooled, entrySha256), cancellationToken).ConfigureAwait(false);
            }
            catch
            {
                await entryPooled.DisposeAsync().ConfigureAwait(false);
                throw;
            }
        }
    }

    private static async IAsyncEnumerable<BatchStreamItem> EnumerateUnifiedBatchStreamsAsync(
        BatchIngestionRequest request,
        ConcurrentBag<string> skippedNonDicomFiles,
        Action<int> incrementTotalFiles,
        BatchQuotaTracker quotaTracker,
        [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        if (request.Files is { Count: > 0 })
        {
            quotaTracker.ValidateDeclaredArchiveEntryCount(request.Files.Count);
            foreach (var file in request.Files)
            {
                cancellationToken.ThrowIfCancellationRequested();
                if (file is null)
                {
                    continue;
                }

                if (file.Content is null || file.Content.Length == 0)
                {
                    quotaTracker.RecordEntry();
                    incrementTotalFiles(1);
                    skippedNonDicomFiles.Add(file.FileName);
                    continue;
                }

                using var ms = new MemoryStream(file.Content, writable: false);
                yield return new BatchStreamItem(file.FileName, ms);
            }
        }

        if (request.StreamFiles is not null)
        {
            await foreach (var streamItem in request.StreamFiles.WithCancellation(cancellationToken).ConfigureAwait(false))
            {
                if (streamItem is null)
                {
                    continue;
                }

                yield return streamItem;
            }
        }
    }

    private static bool IsZipSignatureOrExtension(string? fileName, bool? isZipHint, ReadOnlySpan<byte> headerBytes)
    {
        if (isZipHint is true)
        {
            return true;
        }

        if (fileName is not null && fileName.EndsWith(".zip", StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        return headerBytes.Length >= 4
            && headerBytes[0] == 0x50
            && headerBytes[1] == 0x4B
            && ((headerBytes[2] == 0x03 && headerBytes[3] == 0x04)
                || (headerBytes[2] == 0x05 && headerBytes[3] == 0x06));
    }

    private static void ValidateScopeIdentifiers(string subjectId, string siteId, string studyId)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(subjectId);
        ArgumentException.ThrowIfNullOrWhiteSpace(siteId);
        ArgumentException.ThrowIfNullOrWhiteSpace(studyId);
    }

    private static bool IsMatchingScope(
        string storedStudy,
        string storedSite,
        string storedSubject,
        string expectedStudy,
        string expectedSite,
        string expectedSubject) =>
        string.Equals(storedStudy, expectedStudy, StringComparison.Ordinal)
        && string.Equals(storedSite, expectedSite, StringComparison.Ordinal)
        && string.Equals(storedSubject, expectedSubject, StringComparison.Ordinal);

    private static void EnsureStudyEnvelopeOwnership(
        ImagingStudyEnvelope studyEnvelope,
        string studyId,
        string siteId,
        string subjectId)
    {
        if (!IsMatchingScope(studyEnvelope.StudyId, studyEnvelope.SiteId, studyEnvelope.SubjectId, studyId, siteId, subjectId))
        {
            throw new InvalidOperationException("Existing imaging study envelope ownership does not match the requested study, site, and subject.");
        }
    }

    private sealed record QueuedSliceWorkItem(
        string FileName,
        PooledBlockStream PreloadedStream,
        string SourceSha256);

    private sealed record SliceIngestionMetadata(
        string FileName,
        DicomSliceDeidResult DeidResult);

    /// <summary>The canonical payload a batch manifest's signature covers: every field except the signature.</summary>
    public static object CreateBatchManifestPayloadWithoutSignature(BatchDeidentificationManifest manifest)
    {
        ArgumentNullException.ThrowIfNull(manifest);
        return new Dictionary<string, object?>
        {
            ["manifest_id"] = manifest.ManifestId,
            ["study_envelope_id"] = manifest.StudyEnvelopeId,
            ["study_id"] = manifest.StudyId,
            ["site_id"] = manifest.SiteId,
            ["subject_id"] = manifest.SubjectId,
            ["total_files_processed"] = manifest.TotalFilesProcessed,
            ["ingested_slice_count"] = manifest.IngestedSliceCount,
            ["skipped_non_dicom_count"] = manifest.SkippedNonDicomCount,
            ["skipped_non_dicom_files"] = manifest.SkippedNonDicomFiles,
            ["scrubbed_tags_count"] = manifest.ScrubbedTagsCount,
            ["scrubbed_tags"] = manifest.ScrubbedTags,
            ["pixel_mask_applied"] = manifest.PixelMaskApplied,
            ["pixel_masks"] = manifest.PixelMasks,
            ["operator_identity"] = manifest.OperatorIdentity,
            ["timestamp"] = manifest.Timestamp
        };
    }
}
