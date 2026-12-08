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
using Cadence.Database;
using Cadence.Deid;
using Cadence.Kernel.Time;

using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Cadence.Apps.Imaging.Services;

public sealed partial class DicomIngestionService
{
    public async Task<BatchIngestionResult> IngestBatchAsync(
        BatchIngestionRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        ValidateScopeIdentifiers(request.SubjectId, request.SiteId, request.StudyId);

        string subjectId = request.SubjectId;
        string siteId = request.SiteId;
        string studyId = request.StudyId;
        string opIdentity = string.IsNullOrWhiteSpace(request.OperatorIdentity) ? "cadence.imaging.pipeline" : request.OperatorIdentity;

        DateTimeOffset now = _clock.UtcNow;

        var (validList, skippedList, totalFilesProcessed) = await ProcessSlicesBoundedAsync(
            request,
            subjectId: subjectId,
            siteId: siteId,
            studyId: studyId,
            cancellationToken: cancellationToken).ConfigureAwait(false);

        if (validList.Count == 0)
        {
            var emptyManifest = new BatchDeidentificationManifest
            {
                ManifestId = Guid.NewGuid().ToString(),
                StudyEnvelopeId = string.Empty,
                StudyId = studyId,
                SiteId = siteId,
                SubjectId = subjectId,
                TotalFilesProcessed = totalFilesProcessed,
                IngestedSliceCount = 0,
                SkippedNonDicomCount = skippedList.Count,
                SkippedNonDicomFiles = skippedList,
                ScrubbedTagsCount = 0,
                ScrubbedTags = [],
                PixelMaskApplied = false,
                PixelMasks = [],
                OperatorIdentity = opIdentity,
                Timestamp = now.UtcDateTime.ToString("o")
            };

            var emptyPayload = CreateBatchManifestPayloadWithoutSignature(emptyManifest);
            emptyManifest.Signature = _deidentifier.SignPayload(emptyPayload);

            return new BatchIngestionResult(
                StudyEnvelopeId: string.Empty,
                CertificateId: emptyManifest.ManifestId,
                AnonymizedStudyUid: string.Empty,
                TotalFilesReceived: totalFilesProcessed,
                IngestedSliceCount: 0,
                SkippedNonDicomCount: skippedList.Count,
                SkippedNonDicomFiles: skippedList,
                SeriesSummary: [],
                Manifest: emptyManifest,
                Signature: emptyManifest.Signature);
        }

        var studyGroups = validList
            .GroupBy(x => x.DeidResult.AnonymizedStudyUid, StringComparer.Ordinal)
            .ToList();

        var existingEnvelopesByUid = new Dictionary<string, ImagingStudyEnvelope?>(studyGroups.Count, StringComparer.Ordinal);
        foreach (var studyGroup in studyGroups)
        {
            var existingStudy = await _dbContext.ImagingStudyEnvelopes
                .FirstOrDefaultAsync(s => s.StudyInstanceUid == studyGroup.Key, cancellationToken)
                .ConfigureAwait(false);
            if (existingStudy != null)
            {
                EnsureStudyEnvelopeOwnership(existingStudy, studyId, siteId, subjectId);
            }

            existingEnvelopesByUid[studyGroup.Key] = existingStudy;
        }

        var candidateSopUids = validList
            .Select(x => x.DeidResult.AnonymizedSopUid)
            .Distinct(StringComparer.Ordinal)
            .ToList();
        var existingSopOwners = await (
                from inst in _dbContext.ImagingInstanceEnvelopes
                join series in _dbContext.ImagingSeriesEnvelopes on inst.SeriesEnvelopeId equals series.Id
                join study in _dbContext.ImagingStudyEnvelopes on series.StudyEnvelopeId equals study.Id
                where candidateSopUids.Contains(inst.SopInstanceUid)
                select new { study.StudyId, study.SiteId, study.SubjectId })
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);

        if (existingSopOwners.Any(owner => !IsMatchingScope(owner.StudyId, owner.SiteId, owner.SubjectId, studyId, siteId, subjectId)))
        {
            throw new InvalidOperationException("Existing imaging instance envelope ownership does not match the requested study, site, and subject.");
        }

        var seriesSummaries = new List<SeriesIngestionSummary>();
        ImagingStudyEnvelope? primaryStudyEnvelope = null;
        string mainAnonymizedStudyUid = studyGroups[0].Key;

        foreach (var studyGroup in studyGroups)
        {
            string studyUid = studyGroup.Key;
            var studySlices = studyGroup.ToList();
            var studyModalities = studySlices
                .Select(x => x.DeidResult.Modality)
                .Where(m => !string.IsNullOrEmpty(m))
                .Distinct(StringComparer.Ordinal)
                .ToList();
            var seriesGroups = studySlices
                .GroupBy(x => x.DeidResult.AnonymizedSeriesUid, StringComparer.Ordinal)
                .ToList();

            var studyEnvelope = existingEnvelopesByUid[studyUid];
            bool isNewStudyEnvelope = studyEnvelope == null;

            if (studyEnvelope == null)
            {
                studyEnvelope = new ImagingStudyEnvelope
                {
                    Id = Guid.NewGuid().ToString(),
                    StudyInstanceUid = studyUid,
                    StudyId = studyId,
                    SiteId = siteId,
                    SubjectId = subjectId,
                    ModalitiesJson = JsonSerializer.Serialize(studyModalities),
                    StudyDate = now.ToString("yyyyMMdd"),
                    StudyDescription = "Anonymized Clinical Trial DICOM Study",
                    SeriesCount = seriesGroups.Count,
                    InstanceCount = studySlices.Count,
                    Status = "STORED",
                    AdjudicationStatus = "UNASSIGNED",
                    CreatedAt = now,
                    CreatedBy = opIdentity,
                    UpdatedAt = now,
                    VersionIndex = 1
                };
                _dbContext.ImagingStudyEnvelopes.Add(studyEnvelope);
            }
            else
            {
                studyEnvelope.InstanceCount += studySlices.Count;
                var existingModalities = JsonSerializer.Deserialize<List<string>>(studyEnvelope.ModalitiesJson) ?? [];
                var mergedModalities = existingModalities.Union(studyModalities, StringComparer.Ordinal).ToList();
                studyEnvelope.ModalitiesJson = JsonSerializer.Serialize(mergedModalities);
                studyEnvelope.UpdatedAt = now;
            }

            primaryStudyEnvelope ??= studyEnvelope;

            int seriesIndex = isNewStudyEnvelope ? 1 : studyEnvelope.SeriesCount + 1;

            foreach (var seriesGroup in seriesGroups)
            {
                string seriesUid = seriesGroup.Key;
                var seriesSlices = seriesGroup.ToList();
                var firstInstance = seriesSlices[0].DeidResult;

                var seriesEnvelope = await _dbContext.ImagingSeriesEnvelopes
                    .FirstOrDefaultAsync(s => s.StudyEnvelopeId == studyEnvelope.Id && s.SeriesInstanceUid == seriesUid, cancellationToken)
                    .ConfigureAwait(false);

                int startingInstanceNumber;
                if (seriesEnvelope == null)
                {
                    if (!isNewStudyEnvelope)
                    {
                        studyEnvelope.SeriesCount++;
                    }

                    seriesEnvelope = new ImagingSeriesEnvelope
                    {
                        Id = Guid.NewGuid().ToString(),
                        StudyEnvelopeId = studyEnvelope.Id,
                        SeriesInstanceUid = seriesUid,
                        SeriesNumber = seriesIndex++,
                        Modality = firstInstance.Modality,
                        SeriesDescription = $"{firstInstance.Modality} Series",
                        InstanceCount = seriesSlices.Count
                    };
                    _dbContext.ImagingSeriesEnvelopes.Add(seriesEnvelope);
                    startingInstanceNumber = 1;
                }
                else
                {
                    startingInstanceNumber = seriesEnvelope.InstanceCount + 1;
                    seriesEnvelope.InstanceCount += seriesSlices.Count;
                }

                seriesSummaries.Add(new SeriesIngestionSummary(
                    SeriesEnvelopeId: seriesEnvelope.Id,
                    AnonymizedSeriesUid: seriesUid,
                    Modality: firstInstance.Modality,
                    InstanceCount: seriesEnvelope.InstanceCount));

                int instNum = startingInstanceNumber;
                foreach (var (_, deidResult) in seriesSlices)
                {
                    var instEnvelope = new ImagingInstanceEnvelope
                    {
                        Id = Guid.NewGuid().ToString(),
                        SeriesEnvelopeId = seriesEnvelope.Id,
                        SopInstanceUid = deidResult.AnonymizedSopUid,
                        SopClassUid = "1.2.840.10008.5.1.4.1.1.2", // deid-ignore
                        InstanceNumber = instNum++,
                        Rows = deidResult.Rows,
                        Columns = deidResult.Columns,
                        BitsAllocated = deidResult.BitsAllocated,
                        PixelSpacingJson = JsonSerializer.Serialize(deidResult.PixelSpacing),
                        SliceThickness = deidResult.SliceThickness,
                        SliceLocation = deidResult.SliceLocation,
                        WindowCenter = deidResult.WindowCenter,
                        WindowWidth = deidResult.WindowWidth,
                        ObjectKey = $"dicom/{studyEnvelope.Id}/{seriesEnvelope.Id}/{deidResult.AnonymizedSopUid}.dcm",
                        ChecksumSha256 = deidResult.TargetSha256,
                        SizeBytes = deidResult.DeidentifiedSizeBytes,
                        BurnedInPhiMasked = deidResult.PixelMaskApplied
                    };
                    _dbContext.ImagingInstanceEnvelopes.Add(instEnvelope);
                }
            }
        }

        var primaryEnvelope = primaryStudyEnvelope!;

        var distinctScrubbedTags = validList
            .SelectMany(x => x.DeidResult.ScrubbedTags)
            .Distinct(StringComparer.Ordinal)
            .OrderBy(x => x, StringComparer.Ordinal)
            .ToList();

        var allPixelMasks = validList
            .SelectMany(x => x.DeidResult.PixelMasks)
            .Distinct()
            .ToList();

        bool anyPixelMask = validList.Any(x => x.DeidResult.PixelMaskApplied);

        var manifest = new BatchDeidentificationManifest
        {
            ManifestId = Guid.NewGuid().ToString(),
            StudyEnvelopeId = primaryEnvelope.Id,
            StudyId = studyId,
            SiteId = siteId,
            SubjectId = subjectId,
            TotalFilesProcessed = totalFilesProcessed,
            IngestedSliceCount = validList.Count,
            SkippedNonDicomCount = skippedList.Count,
            SkippedNonDicomFiles = skippedList,
            ScrubbedTagsCount = distinctScrubbedTags.Count,
            ScrubbedTags = distinctScrubbedTags,
            PixelMaskApplied = anyPixelMask,
            PixelMasks = allPixelMasks,
            OperatorIdentity = opIdentity,
            Timestamp = now.UtcDateTime.ToString("o")
        };

        var manifestPayload = CreateBatchManifestPayloadWithoutSignature(manifest);
        string signature = _deidentifier.SignPayload(manifestPayload);
        manifest.Signature = signature;

        var certEntity = new DeidentificationCertificate
        {
            Id = manifest.ManifestId,
            StudyEnvelopeId = primaryEnvelope.Id,
            SourceSha256 = Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(signature))),
            TargetSha256 = Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(manifest.ManifestId))),
            StudyId = studyId,
            SiteId = siteId,
            SubjectId = subjectId,
            OriginalStudyInstanceUidHash = validList[0].DeidResult.OriginalStudyInstanceUidHash,
            OriginalSopInstanceUidHash = validList[0].DeidResult.OriginalSopInstanceUidHash,
            AnonymizedStudyInstanceUid = mainAnonymizedStudyUid,
            AnonymizedSopInstanceUid = validList[0].DeidResult.AnonymizedSopUid,
            ScrubbedTagsCount = manifest.ScrubbedTagsCount,
            ScrubbedTagsJson = JsonSerializer.Serialize(manifest.ScrubbedTags),
            PixelMaskApplied = manifest.PixelMaskApplied,
            PixelMasksJson = JsonSerializer.Serialize(manifest.PixelMasks),
            OperatorIdentity = opIdentity,
            Timestamp = manifest.Timestamp,
            Signature = signature,
            CreatedAt = now
        };

        _dbContext.DeidentificationCertificates.Add(certEntity);

        await _dbContext.PersistAuditedChangesAsync(
            _ => Task.FromResult(true),
            cancellationToken).ConfigureAwait(false);

        return new BatchIngestionResult(
            StudyEnvelopeId: primaryEnvelope.Id,
            CertificateId: certEntity.Id,
            AnonymizedStudyUid: mainAnonymizedStudyUid,
            TotalFilesReceived: totalFilesProcessed,
            IngestedSliceCount: validList.Count,
            SkippedNonDicomCount: skippedList.Count,
            SkippedNonDicomFiles: skippedList,
            SeriesSummary: seriesSummaries,
            Manifest: manifest,
            Signature: signature);
    }

    private async Task<(List<SliceIngestionMetadata> ValidSlices, List<string> SkippedFiles, int TotalFilesProcessed)> ProcessSlicesBoundedAsync(
        BatchIngestionRequest request,
        string subjectId,
        string siteId,
        string studyId,
        CancellationToken cancellationToken)
    {
        int maxConcurrency = Math.Clamp(Environment.ProcessorCount, 2, 8);
        var channel = Channel.CreateBounded<QueuedSliceWorkItem>(new BoundedChannelOptions(maxConcurrency * 2)
        {
            SingleWriter = true,
            SingleReader = false,
            FullMode = BoundedChannelFullMode.Wait
        });

        var successfulSlices = new ConcurrentBag<SliceIngestionMetadata>();
        var skippedNonDicomFiles = new ConcurrentBag<string>();
        int totalFilesProcessed = 0;

        ExceptionDispatchInfo? fatalDeidException = null;
        ExceptionDispatchInfo? producerException = null;

        using var linkedCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        CancellationToken workerCt = linkedCts.Token;

        var workers = new Task[maxConcurrency];
        for (int i = 0; i < maxConcurrency; i++)
        {
            workers[i] = Task.Run(async () =>
            {
                try
                {
                    await foreach (var workItem in channel.Reader.ReadAllAsync(workerCt).ConfigureAwait(false))
                    {
                        try
                        {
                            if (workItem.PreloadedStream.Length == 0)
                            {
                                skippedNonDicomFiles.Add(workItem.FileName);
                                continue;
                            }

                            var sliceResult = _deidentifier.DeidentifyPreloadedSlice(
                                workItem.PreloadedStream,
                                sourceSha256: workItem.SourceSha256,
                                subjectId: subjectId,
                                siteId: siteId,
                                studyId: studyId,
                                applyPixelMask: true);

                            ValidateFrameDimensions(sliceResult.Rows, sliceResult.Columns, sliceResult.BitsAllocated);

                            successfulSlices.Add(new SliceIngestionMetadata(workItem.FileName, sliceResult));
                        }
                        catch (Exception ex) when (ex is DicomPixelDeidException or DicomInvalidDimensionsException or ArgumentException)
                        {
                            Interlocked.CompareExchange(ref fatalDeidException, ExceptionDispatchInfo.Capture(ex), null);
                            await linkedCts.CancelAsync().ConfigureAwait(false);
                            return;
                        }
                        catch
                        {
                            skippedNonDicomFiles.Add(workItem.FileName);
                        }
                        finally
                        {
                            await workItem.PreloadedStream.DisposeAsync().ConfigureAwait(false);
                        }
                    }
                }
                catch (OperationCanceledException) when (workerCt.IsCancellationRequested)
                {
                    // Propagated below once all workers and queued buffers have been cleaned up.
                }
            }, CancellationToken.None);
        }

        try
        {
            await ProduceSliceWorkItemsAsync(
                request,
                channel.Writer,
                skippedNonDicomFiles,
                count => Interlocked.Add(ref totalFilesProcessed, count),
                new BatchQuotaTracker(_quotas),
                workerCt).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is not OperationCanceledException || !workerCt.IsCancellationRequested || cancellationToken.IsCancellationRequested)
        {
            producerException = ExceptionDispatchInfo.Capture(ex);
            await linkedCts.CancelAsync().ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            // Worker aborted via linkedCts (e.g. DicomPixelDeidException).
        }
        finally
        {
            channel.Writer.TryComplete();
            await Task.WhenAll(workers).ConfigureAwait(false);

            while (channel.Reader.TryRead(out var leftover))
            {
                await leftover.PreloadedStream.DisposeAsync().ConfigureAwait(false);
            }
        }

        fatalDeidException?.Throw();
        producerException?.Throw();
        cancellationToken.ThrowIfCancellationRequested();

        var validList = successfulSlices.OrderBy(x => x.FileName, StringComparer.Ordinal).ToList();
        var skippedList = skippedNonDicomFiles.OrderBy(x => x, StringComparer.Ordinal).ToList();
        return (validList, skippedList, totalFilesProcessed);
    }
}
