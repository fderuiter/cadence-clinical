using Cadence.Kernel.Protocol;

namespace Cadence.Kernel.Api;

/// <summary>What a site is told when no protocol version is in force there.</summary>
internal static class KernelScheduleGuidance
{
    /// <summary>The next step for the latest version's status.</summary>
    public static string NoEffectiveVersion(ProtocolVersionStatus? latestStatus) =>
        latestStatus switch
        {
            ProtocolVersionStatus.Draft or ProtocolVersionStatus.InReview =>
                "No protocol version is effective at this study site yet. Submit and approve the protocol draft, then declare and activate site effectivity before capturing scheduled forms.",
            ProtocolVersionStatus.Approved =>
                "An approved protocol version exists for this study, but no effectivity is active at this study site yet. Declare and activate site effectivity in Governance to unlock casebook schedule columns.",
            ProtocolVersionStatus.Withdrawn =>
                "The latest protocol version was withdrawn, so it opens no new forms at this study site. Approve another version and activate its site effectivity before capturing scheduled forms.",
            _ =>
                "No protocol version is effective at this study site yet. Import and approve a protocol version, then activate site effectivity before capturing scheduled forms.",
        };
}
