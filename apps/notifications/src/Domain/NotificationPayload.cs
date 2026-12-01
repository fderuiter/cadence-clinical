using System;

namespace Cadence.Apps.Notifications.Domain;

public record NotificationPayload(
    string SubjectId = "",
    string AdverseEventDescription = "",
    string FlagReason = "",
    string DiscrepancySource = "",
    string ProtocolVersion = "",
    string VersionNumber = "",
    string ChangeSummary = "",
    string SummaryOfChanges = "",
    string SiteId = "",
    string FormName = "",
    string FieldName = "",
    string QueryMessage = "",
    string DiaryName = "",
    string DueDate = "",
    string AmendmentTag = "",
    string VersionIndex = "",
    string ChangeReason = "",
    string SubmittedBy = "",
    string DocumentName = "",
    string ArtifactCode = "",
    string ExpirationDate = ""
);
