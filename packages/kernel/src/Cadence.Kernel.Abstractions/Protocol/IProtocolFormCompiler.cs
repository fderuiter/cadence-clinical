using System.Collections.Generic;

using Cadence.Kernel.Protocol.Design;

namespace Cadence.Kernel.Protocol;

/// <summary>
/// Immutable compiled form artifacts derived from an approved <see cref="ProtocolDesign"/> (ADR-2809). One package
/// holds every form of the design: each collection specification with items is a form of its own inside it.
/// </summary>
/// <param name="FormId">Deterministic form snapshot identifier within the study and protocol version.</param>
/// <param name="FormHash">Lowercase hexadecimal SHA-256 digest of <paramref name="OpenRosaXml"/>.</param>
/// <param name="OpenRosaXml">Compiled OpenRosa XForms XML schema.</param>
/// <param name="DdfIrJson">Serialized DDF intermediate representation JSON.</param>
/// <param name="OdmXml">Compiled CDISC ODM v1.3 XML metadata document.</param>
/// <param name="Notes">What the design states that the compiled forms do not carry, one note per thing; also stored in <paramref name="DdfIrJson"/>.</param>
public sealed record CompiledProtocolForm(
    string FormId,
    string FormHash,
    string OpenRosaXml,
    string DdfIrJson,
    string OdmXml,
    IReadOnlyList<ProtocolImportNote>? Notes = null);

/// <summary>
/// Kernel port that compiles <see cref="ProtocolDesign.CollectionSpecs"/> into OpenRosa XForms, DDF IR JSON,
/// and ODM XML snapshots upon protocol version approval without coupling the kernel to DDF or templating assemblies.
/// </summary>
public interface IProtocolFormCompiler
{
    /// <summary>
    /// Compiles <paramref name="design"/>'s collection specifications into an immutable form snapshot,
    /// or returns <c>null</c> when <paramref name="design"/> defines no collection specifications.
    /// </summary>
    /// <param name="design">Approved protocol design document.</param>
    /// <param name="studyIdentifier">Study identifier used as the compiled form and ODM study key.</param>
    /// <param name="versionTag">Protocol version number or tag.</param>
    /// <param name="codelists">
    /// The registered content of the codelists the design binds (<see cref="ProtocolFormCodelists.LoadAsync"/>), which
    /// gives coded items their choices and labels. A binding whose content is missing compiles with a note.
    /// </param>
    CompiledProtocolForm? Compile(
        ProtocolDesign design,
        string studyIdentifier,
        string versionTag,
        IReadOnlyList<ProtocolFormCodelist>? codelists = null);
}
