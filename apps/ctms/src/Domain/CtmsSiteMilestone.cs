using System;

using Cadence.Core.Domain;
using Cadence.Database.Temporal;

using NpgsqlTypes;

namespace Cadence.Apps.Ctms.Domain;

public sealed class CtmsSiteMilestone : StatefulAggregateRoot<string, CtmsSiteMilestoneStatus, CtmsSiteMilestoneTrigger>
{
    private static readonly StateMachineDefinition<CtmsSiteMilestoneStatus, CtmsSiteMilestoneTrigger> MilestoneStateMachine =
        new StateMachineBuilder<CtmsSiteMilestoneStatus, CtmsSiteMilestoneTrigger>(CtmsSiteMilestoneStatus.Planned)
            .WithTerminalStates(CtmsSiteMilestoneStatus.Completed, CtmsSiteMilestoneStatus.Achieved, CtmsSiteMilestoneStatus.Cancelled)
            .In(CtmsSiteMilestoneStatus.Planned)
                .Permit(CtmsSiteMilestoneTrigger.Activate, CtmsSiteMilestoneStatus.Active)
                .Permit(CtmsSiteMilestoneTrigger.Achieve, CtmsSiteMilestoneStatus.Achieved)
                .Permit(CtmsSiteMilestoneTrigger.Complete, CtmsSiteMilestoneStatus.Completed)
                .Permit(CtmsSiteMilestoneTrigger.Delay, CtmsSiteMilestoneStatus.Delayed)
                .Permit(CtmsSiteMilestoneTrigger.Cancel, CtmsSiteMilestoneStatus.Cancelled)
            .In(CtmsSiteMilestoneStatus.Active)
                .Permit(CtmsSiteMilestoneTrigger.Achieve, CtmsSiteMilestoneStatus.Achieved)
                .Permit(CtmsSiteMilestoneTrigger.Complete, CtmsSiteMilestoneStatus.Completed)
                .Permit(CtmsSiteMilestoneTrigger.Delay, CtmsSiteMilestoneStatus.Delayed)
                .Permit(CtmsSiteMilestoneTrigger.Cancel, CtmsSiteMilestoneStatus.Cancelled)
            .In(CtmsSiteMilestoneStatus.Delayed)
                .Permit(CtmsSiteMilestoneTrigger.Activate, CtmsSiteMilestoneStatus.Active)
                .Permit(CtmsSiteMilestoneTrigger.Achieve, CtmsSiteMilestoneStatus.Achieved)
                .Permit(CtmsSiteMilestoneTrigger.Complete, CtmsSiteMilestoneStatus.Completed)
                .Permit(CtmsSiteMilestoneTrigger.Cancel, CtmsSiteMilestoneStatus.Cancelled)
            .Build();

    protected override StateMachineDefinition<CtmsSiteMilestoneStatus, CtmsSiteMilestoneTrigger> StateMachine => MilestoneStateMachine;

    public string SiteId { get; set; } = string.Empty;
    public string StudyId { get; set; } = string.Empty;
    public string MilestoneType { get; set; } = string.Empty;
    public DateTimeOffset? PlannedDate { get; set; }
    public DateTimeOffset? ActualDate { get; set; }

    public CtmsSiteMilestone() : base(Guid.NewGuid().ToString(), CtmsSiteMilestoneStatus.Planned) { }
    public CtmsSiteMilestone(string id, CtmsSiteMilestoneStatus initialStatus = CtmsSiteMilestoneStatus.Planned) : base(id, initialStatus) { }

    public Result<CtmsSiteMilestoneStatus> Activate(string userId, DateTimeOffset timestamp, string reasonForChange) =>
        Transition(CtmsSiteMilestoneTrigger.Activate, userId, timestamp, reasonForChange);

    public Result<CtmsSiteMilestoneStatus> Complete(string userId, DateTimeOffset timestamp, string reasonForChange, DateTimeOffset? actualDate = null)
    {
        if (actualDate.HasValue) ActualDate = actualDate;
        return Transition(CtmsSiteMilestoneTrigger.Complete, userId, timestamp, reasonForChange);
    }
}
