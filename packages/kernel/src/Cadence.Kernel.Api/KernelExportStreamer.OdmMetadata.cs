using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using System.Xml;
using System.Xml.Linq;

using Cadence.Kernel.Evidence;
using Cadence.Kernel.Exports;
using Cadence.Kernel.Protocol.Design;
using Cadence.Kernel.References;
using Cadence.Kernel.Time;
using Cadence.Security.Exports;

namespace Cadence.Kernel.Api;

internal static partial class KernelExportStreamer
{
    private static async Task WriteOdmStudyMetadataAsync(
        XmlWriter xml,
        string studyCode,
        string studyTitle,
        IReadOnlyList<ExportProtocolSnapshot> protocols,
        IReadOnlyList<ProjectedObservationRow> visibleRows)
    {
        await xml.WriteStartElementAsync(null, "Study", OdmNamespace).ConfigureAwait(false);
        await xml.WriteAttributeStringAsync(null, "OID", null, studyCode).ConfigureAwait(false);

        await xml.WriteStartElementAsync(null, "GlobalVariables", OdmNamespace).ConfigureAwait(false);
        await xml.WriteElementStringAsync(null, "StudyName", OdmNamespace, studyCode).ConfigureAwait(false);
        await xml.WriteElementStringAsync(null, "StudyDescription", OdmNamespace, studyTitle).ConfigureAwait(false);
        await xml.WriteElementStringAsync(null, "ProtocolName", OdmNamespace, studyCode).ConfigureAwait(false);
        await xml.WriteEndElementAsync().ConfigureAwait(false);

        if (protocols.Count == 0)
        {
            await WriteSingleMetaDataVersionAsync(xml, 1, design: null, compiledOdmXml: null, visibleRows).ConfigureAwait(false);
        }
        else
        {
            foreach (var protocol in protocols)
            {
                var compiledXml = protocol.CompiledOdmXml ?? TryCompileUsdmOdmViaReflection(protocol.RawContent, studyCode, protocol.Number.ToString(CultureInfo.InvariantCulture));
                await WriteSingleMetaDataVersionAsync(xml, protocol.Number, protocol.Design, compiledXml, visibleRows).ConfigureAwait(false);
            }
        }

        await xml.WriteEndElementAsync().ConfigureAwait(false);
    }

    private static async Task WriteSingleMetaDataVersionAsync(
        XmlWriter xml,
        int versionNumber,
        ProtocolDesign? design,
        string? compiledOdmXml,
        IReadOnlyList<ProjectedObservationRow> visibleRows)
    {
        var numText = versionNumber.ToString(CultureInfo.InvariantCulture);
        await xml.WriteStartElementAsync(null, "MetaDataVersion", OdmNamespace).ConfigureAwait(false);
        await xml.WriteAttributeStringAsync(null, "OID", null, $"MDV.{numText}").ConfigureAwait(false);
        await xml.WriteAttributeStringAsync(null, "Name", null, $"Version {numText}").ConfigureAwait(false);

        var writtenItemOids = new HashSet<string>(StringComparer.Ordinal);

        if (design is not null)
        {
            if (design.PlannedActivities.Count > 0)
            {
                await xml.WriteStartElementAsync(null, "Protocol", OdmNamespace).ConfigureAwait(false);
                foreach (var activity in design.PlannedActivities)
                {
                    await xml.WriteStartElementAsync(null, "StudyEventRef", OdmNamespace).ConfigureAwait(false);
                    await xml.WriteAttributeStringAsync(null, "StudyEventOID", null, $"SE.{SanitizeOid(activity.Id)}").ConfigureAwait(false);
                    await xml.WriteAttributeStringAsync(null, "Mandatory", null, "Yes").ConfigureAwait(false);
                    await xml.WriteEndElementAsync().ConfigureAwait(false);
                }

                await xml.WriteEndElementAsync().ConfigureAwait(false);

                foreach (var activity in design.PlannedActivities)
                {
                    await xml.WriteStartElementAsync(null, "StudyEventDef", OdmNamespace).ConfigureAwait(false);
                    await xml.WriteAttributeStringAsync(null, "OID", null, $"SE.{SanitizeOid(activity.Id)}").ConfigureAwait(false);
                    await xml.WriteAttributeStringAsync(null, "Name", null, activity.Name).ConfigureAwait(false);
                    await xml.WriteAttributeStringAsync(null, "Repeating", null, "No").ConfigureAwait(false);
                    await xml.WriteAttributeStringAsync(null, "Type", null, "Scheduled").ConfigureAwait(false);
                    foreach (var specId in activity.CollectionSpecIds)
                    {
                        await xml.WriteStartElementAsync(null, "FormRef", OdmNamespace).ConfigureAwait(false);
                        await xml.WriteAttributeStringAsync(null, "FormOID", null, $"FORM.{SanitizeOid(specId)}").ConfigureAwait(false);
                        await xml.WriteAttributeStringAsync(null, "Mandatory", null, "Yes").ConfigureAwait(false);
                        await xml.WriteEndElementAsync().ConfigureAwait(false);
                    }

                    await xml.WriteEndElementAsync().ConfigureAwait(false);
                }
            }

            foreach (var spec in design.CollectionSpecs)
            {
                var sanitizedSpec = SanitizeOid(spec.Id);
                await xml.WriteStartElementAsync(null, "FormDef", OdmNamespace).ConfigureAwait(false);
                await xml.WriteAttributeStringAsync(null, "OID", null, $"FORM.{sanitizedSpec}").ConfigureAwait(false);
                await xml.WriteAttributeStringAsync(null, "Name", null, spec.Name).ConfigureAwait(false);
                await xml.WriteAttributeStringAsync(null, "Repeating", null, "No").ConfigureAwait(false);
                await xml.WriteStartElementAsync(null, "ItemGroupRef", OdmNamespace).ConfigureAwait(false);
                await xml.WriteAttributeStringAsync(null, "ItemGroupOID", null, $"IG.{sanitizedSpec}").ConfigureAwait(false);
                await xml.WriteAttributeStringAsync(null, "Mandatory", null, "Yes").ConfigureAwait(false);
                await xml.WriteEndElementAsync().ConfigureAwait(false);
                await xml.WriteEndElementAsync().ConfigureAwait(false);

                await xml.WriteStartElementAsync(null, "ItemGroupDef", OdmNamespace).ConfigureAwait(false);
                await xml.WriteAttributeStringAsync(null, "OID", null, $"IG.{sanitizedSpec}").ConfigureAwait(false);
                await xml.WriteAttributeStringAsync(null, "Name", null, spec.Name).ConfigureAwait(false);
                await xml.WriteAttributeStringAsync(null, "Repeating", null, "No").ConfigureAwait(false);
                foreach (var item in spec.Items)
                {
                    var itemOid = $"IT.{SanitizeOid(item.Id)}";
                    await xml.WriteStartElementAsync(null, "ItemRef", OdmNamespace).ConfigureAwait(false);
                    await xml.WriteAttributeStringAsync(null, "ItemOID", null, itemOid).ConfigureAwait(false);
                    await xml.WriteAttributeStringAsync(null, "Mandatory", null, item.Required ? "Yes" : "No").ConfigureAwait(false);
                    await xml.WriteEndElementAsync().ConfigureAwait(false);
                }

                await xml.WriteEndElementAsync().ConfigureAwait(false);

                foreach (var item in spec.Items)
                {
                    var itemOid = $"IT.{SanitizeOid(item.Id)}";
                    if (!writtenItemOids.Add(itemOid))
                    {
                        continue;
                    }

                    await xml.WriteStartElementAsync(null, "ItemDef", OdmNamespace).ConfigureAwait(false);
                    await xml.WriteAttributeStringAsync(null, "OID", null, itemOid).ConfigureAwait(false);
                    await xml.WriteAttributeStringAsync(null, "Name", null, item.Id).ConfigureAwait(false);
                    await xml.WriteAttributeStringAsync(null, "DataType", null, item.Unit is not null ? "decimal" : "text").ConfigureAwait(false);
                    await xml.WriteStartElementAsync(null, "Alias", OdmNamespace).ConfigureAwait(false);
                    await xml.WriteAttributeStringAsync(null, "Context", null, "Cadence.Concept").ConfigureAwait(false);
                    await xml.WriteAttributeStringAsync(null, "Name", null, item.Concept.ToString()).ConfigureAwait(false);
                    await xml.WriteEndElementAsync().ConfigureAwait(false);
                    await xml.WriteEndElementAsync().ConfigureAwait(false);
                }
            }
        }
        else if (!string.IsNullOrWhiteSpace(compiledOdmXml))
        {
            TryCopyCompiledMetaDataChildren(xml, compiledOdmXml, writtenItemOids);
        }

        foreach (var row in visibleRows)
        {
            var itemOid = $"IT.{SanitizeOid(row.ItemId)}";
            if (!writtenItemOids.Add(itemOid))
            {
                continue;
            }

            await xml.WriteStartElementAsync(null, "ItemDef", OdmNamespace).ConfigureAwait(false);
            await xml.WriteAttributeStringAsync(null, "OID", null, itemOid).ConfigureAwait(false);
            await xml.WriteAttributeStringAsync(null, "Name", null, row.ConceptLabel).ConfigureAwait(false);
            await xml.WriteAttributeStringAsync(null, "DataType", null, row.ResultDecimal is not null ? "decimal" : "text").ConfigureAwait(false);
            await xml.WriteEndElementAsync().ConfigureAwait(false);
        }

        await xml.WriteEndElementAsync().ConfigureAwait(false);
    }

    private static void TryCopyCompiledMetaDataChildren(
        XmlWriter xml,
        string compiledOdmXml,
        HashSet<string> writtenItemOids,
        HashSet<string>? writtenFormOids = null,
        HashSet<string>? writtenItemGroupOids = null,
        HashSet<string>? writtenEventOids = null)
    {
        try
        {
            var doc = XDocument.Parse(compiledOdmXml);
            var ns = XNamespace.Get(OdmNamespace);
            var mdv = doc.Descendants(ns + "MetaDataVersion").FirstOrDefault();
            if (mdv is null)
            {
                return;
            }

            foreach (var element in mdv.Elements())
            {
                var oidAttr = element.Attribute("OID")?.Value;
                if (oidAttr is not null)
                {
                    switch (element.Name.LocalName)
                    {
                        case "ItemDef":
                            writtenItemOids.Add(oidAttr);
                            break;
                        case "FormDef":
                            writtenFormOids?.Add(oidAttr);
                            break;
                        case "ItemGroupDef":
                            writtenItemGroupOids?.Add(oidAttr);
                            break;
                        case "StudyEventDef":
                            writtenEventOids?.Add(oidAttr);
                            break;
                    }
                }

                element.WriteTo(xml);
            }
        }
        catch (XmlException)
        {
            // Ignore malformed precompiled XML and fall back to row-synthesized ItemDefs.
        }
    }

    private static string? TryCompileUsdmOdmViaReflection(string rawContent, string studyCode, string versionTag)
    {
        if (string.IsNullOrWhiteSpace(rawContent))
        {
            return null;
        }

        try
        {
            var ddfAssembly = AppDomain.CurrentDomain.GetAssemblies().FirstOrDefault(a => a.GetName().Name == "Cadence.Ddf")
                ?? System.Reflection.Assembly.Load("Cadence.Ddf");
            var compilerType = ddfAssembly?.GetType("Cadence.Ddf.UsdmCompiler");
            if (compilerType is null)
            {
                return null;
            }

            var methods = compilerType.GetMethods().Where(m => m.Name == "CompileUsdm").ToList();
            var target = methods.FirstOrDefault(m => m.GetParameters().Length == 6);
            if (target is null)
            {
                return null;
            }

            var compilation = target.Invoke(null, [rawContent, studyCode, versionTag, null, null, null]);
            return compilation?.GetType().GetProperty("OdmXml")?.GetValue(compilation) as string;
        }
        catch (Exception)
        {
            return null;
        }
    }


    private static async Task WriteCasebookOdmStudyMetadataAsync(
        XmlWriter xml,
        KernelCasebookResponse casebook,
        int versionNumber,
        ProtocolDesign? design,
        string? compiledOdmXml,
        IReadOnlyList<CasebookOdmFormBucket> clinicalForms)
    {
        var numText = versionNumber.ToString(CultureInfo.InvariantCulture);
        await xml.WriteStartElementAsync(null, "Study", OdmNamespace).ConfigureAwait(false);
        await xml.WriteAttributeStringAsync(null, "OID", null, casebook.StudyCode).ConfigureAwait(false);

        await xml.WriteStartElementAsync(null, "GlobalVariables", OdmNamespace).ConfigureAwait(false);
        await xml.WriteElementStringAsync(null, "StudyName", OdmNamespace, casebook.StudyCode).ConfigureAwait(false);
        await xml.WriteElementStringAsync(null, "StudyDescription", OdmNamespace, casebook.StudyTitle).ConfigureAwait(false);
        await xml.WriteElementStringAsync(null, "ProtocolName", OdmNamespace, casebook.StudyCode).ConfigureAwait(false);
        await xml.WriteEndElementAsync().ConfigureAwait(false);

        await xml.WriteStartElementAsync(null, "MetaDataVersion", OdmNamespace).ConfigureAwait(false);
        await xml.WriteAttributeStringAsync(null, "OID", null, $"MDV.{numText}").ConfigureAwait(false);
        await xml.WriteAttributeStringAsync(null, "Name", null, $"Version {numText}").ConfigureAwait(false);

        if (design is null && !string.IsNullOrWhiteSpace(compiledOdmXml))
        {
            var copiedItemOids = new HashSet<string>(StringComparer.Ordinal);
            var copiedFormOids = new HashSet<string>(StringComparer.Ordinal);
            var copiedIgOids = new HashSet<string>(StringComparer.Ordinal);
            var copiedEventOids = new HashSet<string>(StringComparer.Ordinal);
            TryCopyCompiledMetaDataChildren(xml, compiledOdmXml, copiedItemOids, copiedFormOids, copiedIgOids, copiedEventOids);
            if (copiedFormOids.Count > 0)
            {
                foreach (var bucket in clinicalForms)
                {
                    foreach (var obs in bucket.Observations)
                    {
                        var rawItemId = obs.ItemId ?? obs.ConceptCode;
                        var itemOid = $"IT.{SanitizeOid(rawItemId)}";
                        if (copiedItemOids.Add(itemOid))
                        {
                            await xml.WriteStartElementAsync(null, "ItemDef", OdmNamespace).ConfigureAwait(false);
                            await xml.WriteAttributeStringAsync(null, "OID", null, itemOid).ConfigureAwait(false);
                            await xml.WriteAttributeStringAsync(null, "Name", null, obs.ConceptLabel).ConfigureAwait(false);
                            await xml.WriteAttributeStringAsync(null, "DataType", null, !obs.Masked && obs.NumericValue is not null ? "decimal" : "text").ConfigureAwait(false);
                            await xml.WriteEndElementAsync().ConfigureAwait(false);
                        }
                    }
                }

                await xml.WriteEndElementAsync().ConfigureAwait(false);
                await xml.WriteEndElementAsync().ConfigureAwait(false);
                return;
            }
        }

        var eventDefs = new List<(string EventOid, string EventName, bool IsScheduled, List<string> FormOids)>();
        var eventIndexByOid = new Dictionary<string, int>(StringComparer.Ordinal);
        if (design is not null)
        {
            foreach (var activity in design.PlannedActivities)
            {
                var eOid = $"SE.{SanitizeOid(activity.Id)}";
                if (!eventIndexByOid.ContainsKey(eOid))
                {
                    eventIndexByOid[eOid] = eventDefs.Count;
                    eventDefs.Add((eOid, activity.Name, true, activity.CollectionSpecIds.Select(id => $"FORM.{SanitizeOid(id)}").Distinct(StringComparer.Ordinal).ToList()));
                }
            }
        }

        foreach (var bucket in clinicalForms)
        {
            if (!eventIndexByOid.TryGetValue(bucket.EventOid, out var idx))
            {
                eventIndexByOid[bucket.EventOid] = eventDefs.Count;
                eventDefs.Add((bucket.EventOid, bucket.EventName, bucket.IsScheduled, [bucket.FormOid]));
            }
            else if (!eventDefs[idx].FormOids.Contains(bucket.FormOid, StringComparer.Ordinal))
            {
                eventDefs[idx].FormOids.Add(bucket.FormOid);
            }
        }

        if (eventDefs.Count > 0)
        {
            await xml.WriteStartElementAsync(null, "Protocol", OdmNamespace).ConfigureAwait(false);
            foreach (var ev in eventDefs)
            {
                await xml.WriteStartElementAsync(null, "StudyEventRef", OdmNamespace).ConfigureAwait(false);
                await xml.WriteAttributeStringAsync(null, "StudyEventOID", null, ev.EventOid).ConfigureAwait(false);
                await xml.WriteAttributeStringAsync(null, "Mandatory", null, ev.IsScheduled ? "Yes" : "No").ConfigureAwait(false);
                await xml.WriteEndElementAsync().ConfigureAwait(false);
            }

            await xml.WriteEndElementAsync().ConfigureAwait(false);

            foreach (var ev in eventDefs)
            {
                await xml.WriteStartElementAsync(null, "StudyEventDef", OdmNamespace).ConfigureAwait(false);
                await xml.WriteAttributeStringAsync(null, "OID", null, ev.EventOid).ConfigureAwait(false);
                await xml.WriteAttributeStringAsync(null, "Name", null, ev.EventName).ConfigureAwait(false);
                await xml.WriteAttributeStringAsync(null, "Repeating", null, "No").ConfigureAwait(false);
                await xml.WriteAttributeStringAsync(null, "Type", null, ev.IsScheduled ? "Scheduled" : "Unscheduled").ConfigureAwait(false);
                foreach (var fOid in ev.FormOids)
                {
                    await xml.WriteStartElementAsync(null, "FormRef", OdmNamespace).ConfigureAwait(false);
                    await xml.WriteAttributeStringAsync(null, "FormOID", null, fOid).ConfigureAwait(false);
                    await xml.WriteAttributeStringAsync(null, "Mandatory", null, ev.IsScheduled ? "Yes" : "No").ConfigureAwait(false);
                    await xml.WriteEndElementAsync().ConfigureAwait(false);
                }

                await xml.WriteEndElementAsync().ConfigureAwait(false);
            }
        }

        var formDefs = new List<(string FormOid, string IgOid, string Name, List<(string ItemOid, bool Mandatory)> ItemRefs)>();
        var formIndexByOid = new Dictionary<string, int>(StringComparer.Ordinal);
        var itemDefs = new List<(string ItemOid, string Name, string DataType, string? ConceptText)>();
        var seenItemOids = new HashSet<string>(StringComparer.Ordinal);

        if (design is not null)
        {
            foreach (var spec in design.CollectionSpecs)
            {
                var sanitizedSpec = SanitizeOid(spec.Id);
                var fOid = $"FORM.{sanitizedSpec}";
                var igOid = $"IG.{sanitizedSpec}";
                var itemRefs = new List<(string ItemOid, bool Mandatory)>(spec.Items.Count);
                foreach (var item in spec.Items)
                {
                    var itemOid = $"IT.{SanitizeOid(item.Id)}";
                    if (itemRefs.All(ir => !string.Equals(ir.ItemOid, itemOid, StringComparison.Ordinal)))
                    {
                        itemRefs.Add((itemOid, item.Required));
                    }

                    if (seenItemOids.Add(itemOid))
                    {
                        var dataType = MapItemDataType(item.ValueKind, item.Unit);
                        itemDefs.Add((itemOid, item.Id, dataType, item.Concept.ToString()));
                    }
                }

                if (!formIndexByOid.ContainsKey(fOid))
                {
                    formIndexByOid[fOid] = formDefs.Count;
                    formDefs.Add((fOid, igOid, spec.Name, itemRefs));
                }
            }
        }

        foreach (var bucket in clinicalForms)
        {
            if (!formIndexByOid.TryGetValue(bucket.FormOid, out var fIdx))
            {
                fIdx = formDefs.Count;
                formIndexByOid[bucket.FormOid] = fIdx;
                formDefs.Add((bucket.FormOid, bucket.ItemGroupOid, bucket.FormName, []));
            }

            foreach (var obs in bucket.Observations)
            {
                var rawItemId = obs.ItemId ?? obs.ConceptCode;
                var itemOid = $"IT.{SanitizeOid(rawItemId)}";
                if (formDefs[fIdx].ItemRefs.All(ir => !string.Equals(ir.ItemOid, itemOid, StringComparison.Ordinal)))
                {
                    formDefs[fIdx].ItemRefs.Add((itemOid, false));
                }

                if (seenItemOids.Add(itemOid))
                {
                    var dataType = !obs.Masked && obs.NumericValue is not null ? "decimal" : "text";
                    var conceptText = string.Equals(obs.ConceptRef, "masked", StringComparison.Ordinal) ? null : obs.ConceptRef;
                    itemDefs.Add((itemOid, obs.ConceptLabel, dataType, conceptText));
                }
            }
        }

        if (formDefs.Count == 0)
        {
            formDefs.Add(("FORM.casebook", "IG.casebook", "Participant Casebook", []));
        }

        foreach (var formDef in formDefs)
        {
            await xml.WriteStartElementAsync(null, "FormDef", OdmNamespace).ConfigureAwait(false);
            await xml.WriteAttributeStringAsync(null, "OID", null, formDef.FormOid).ConfigureAwait(false);
            await xml.WriteAttributeStringAsync(null, "Name", null, formDef.Name).ConfigureAwait(false);
            await xml.WriteAttributeStringAsync(null, "Repeating", null, "No").ConfigureAwait(false);
            await xml.WriteStartElementAsync(null, "ItemGroupRef", OdmNamespace).ConfigureAwait(false);
            await xml.WriteAttributeStringAsync(null, "ItemGroupOID", null, formDef.IgOid).ConfigureAwait(false);
            await xml.WriteAttributeStringAsync(null, "Mandatory", null, formDef.ItemRefs.Count > 0 ? "Yes" : "No").ConfigureAwait(false);
            await xml.WriteEndElementAsync().ConfigureAwait(false);
            await xml.WriteEndElementAsync().ConfigureAwait(false);
        }

        foreach (var formDef in formDefs)
        {
            await xml.WriteStartElementAsync(null, "ItemGroupDef", OdmNamespace).ConfigureAwait(false);
            await xml.WriteAttributeStringAsync(null, "OID", null, formDef.IgOid).ConfigureAwait(false);
            await xml.WriteAttributeStringAsync(null, "Name", null, formDef.Name).ConfigureAwait(false);
            await xml.WriteAttributeStringAsync(null, "Repeating", null, "No").ConfigureAwait(false);
            foreach (var (itemOid, mandatory) in formDef.ItemRefs)
            {
                await xml.WriteStartElementAsync(null, "ItemRef", OdmNamespace).ConfigureAwait(false);
                await xml.WriteAttributeStringAsync(null, "ItemOID", null, itemOid).ConfigureAwait(false);
                await xml.WriteAttributeStringAsync(null, "Mandatory", null, mandatory ? "Yes" : "No").ConfigureAwait(false);
                await xml.WriteEndElementAsync().ConfigureAwait(false);
            }

            await xml.WriteEndElementAsync().ConfigureAwait(false);
        }

        foreach (var itemDef in itemDefs)
        {
            await xml.WriteStartElementAsync(null, "ItemDef", OdmNamespace).ConfigureAwait(false);
            await xml.WriteAttributeStringAsync(null, "OID", null, itemDef.ItemOid).ConfigureAwait(false);
            await xml.WriteAttributeStringAsync(null, "Name", null, itemDef.Name).ConfigureAwait(false);
            await xml.WriteAttributeStringAsync(null, "DataType", null, itemDef.DataType).ConfigureAwait(false);
            if (itemDef.ConceptText is not null)
            {
                await xml.WriteStartElementAsync(null, "Alias", OdmNamespace).ConfigureAwait(false);
                await xml.WriteAttributeStringAsync(null, "Context", null, "Cadence.Concept").ConfigureAwait(false);
                await xml.WriteAttributeStringAsync(null, "Name", null, itemDef.ConceptText).ConfigureAwait(false);
                await xml.WriteEndElementAsync().ConfigureAwait(false);
            }

            await xml.WriteEndElementAsync().ConfigureAwait(false);
        }

        await xml.WriteEndElementAsync().ConfigureAwait(false);
        await xml.WriteEndElementAsync().ConfigureAwait(false);
    }

    private static string MapItemDataType(ObservationValueKind? kind, string? unit)
    {
        if (unit is not null)
        {
            return "decimal";
        }

        return kind switch
        {
            ObservationValueKind.Quantity => "decimal",
            ObservationValueKind.Boolean => "boolean",
            ObservationValueKind.DateTime => "datetime",
            _ => "text",
        };
    }

}
