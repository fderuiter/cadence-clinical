using System;

using Cadence.Core.Domain;
using Cadence.Database.Temporal;

using NpgsqlTypes;

namespace Cadence.Apps.Ctms.Domain;

public sealed class CtmsMonitoringVisit : StatefulAggregateRoot<string, CtmsMonitoringVisitStatus, CtmsMonitoringVisitTrigger>
{
    private static readonly StateMachineDefinition<CtmsMonitoringVisitStatus, CtmsMonitoringVisitTrigger> VisitStateMachine =
        new StateMachineBuilder<CtmsMonitoringVisitStatus, CtmsMonitoringVisitTrigger>(CtmsMonitoringVisitStatus.Scheduled)
            .WithTerminalStates(CtmsMonitoringVisitStatus.Signed_Off, CtmsMonitoringVisitStatus.Cancelled)
            .In(CtmsMonitoringVisitStatus.Scheduled)
                .Permit(CtmsMonitoringVisitTrigger.Start, CtmsMonitoringVisitStatus.InProgress)
                .Permit(CtmsMonitoringVisitTrigger.Complete, CtmsMonitoringVisitStatus.Completed)
                .Permit(CtmsMonitoringVisitTrigger.Cancel, CtmsMonitoringVisitStatus.Cancelled)
            .In(CtmsMonitoringVisitStatus.InProgress)
                .Permit(CtmsMonitoringVisitTrigger.Complete, CtmsMonitoringVisitStatus.Completed)
                .Permit(CtmsMonitoringVisitTrigger.Cancel, CtmsMonitoringVisitStatus.Cancelled)
            .In(CtmsMonitoringVisitStatus.Completed)
                .Permit(CtmsMonitoringVisitTrigger.SignOff, CtmsMonitoringVisitStatus.Signed_Off)
            .Build();

    protected override StateMachineDefinition<CtmsMonitoringVisitStatus, CtmsMonitoringVisitTrigger> StateMachine => VisitStateMachine;

    public string StudyId { get; set; } = string.Empty;
    public string SiteId { get; set; } = string.Empty;
    public string CraId { get; set; } = string.Empty;
    public string VisitType { get; set; } = string.Empty;
    public DateTimeOffset ScheduledDate { get; set; }
    public DateTimeOffset? ActualDate { get; set; }
    public string? SignatureManifestation { get; set; }
    public string? Signer { get; set; }
    public DateTimeOffset? SigningTimestamp { get; set; }
    public string? OfflineSyncMarkers { get; set; }
    public string? SyncStatus { get; set; }

    public CtmsMonitoringVisit() : base(Guid.NewGuid().ToString(), CtmsMonitoringVisitStatus.Scheduled) { }
    public CtmsMonitoringVisit(string id, CtmsMonitoringVisitStatus initialStatus = CtmsMonitoringVisitStatus.Scheduled) : base(id, initialStatus) { }

    public Result<CtmsMonitoringVisitStatus> Complete(
        DateTimeOffset actualDate,
        string reasonForChange,
        string userId,
        DateTimeOffset timestamp,
        string? userRole = null)
    {
        ActualDate = actualDate;
        return Transition(CtmsMonitoringVisitTrigger.Complete, userId, timestamp, reasonForChange, userRole);
    }

    public Result<CtmsMonitoringVisitStatus> SignOff(
        string signer,
        DateTimeOffset signingTimestamp,
        string signatureManifestation,
        string reasonForChange,
        string userId,
        string? userRole = null)
    {
        var result = Transition(CtmsMonitoringVisitTrigger.SignOff, userId, signingTimestamp, reasonForChange, userRole);
        if (result.IsSuccess)
        {
            Signer = signer;
            SigningTimestamp = signingTimestamp;
            SignatureManifestation = signatureManifestation;
        }
        return result;
    }
}
