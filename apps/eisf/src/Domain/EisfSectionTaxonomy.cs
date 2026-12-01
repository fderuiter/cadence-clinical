using System;

namespace Cadence.Apps.Eisf.Domain;

public class EisfSectionTaxonomy
{
    public string SectionCode { get; set; } = string.Empty;
    public string SectionNumber { get; set; } = string.Empty;
    public string Title { get; set; } = string.Empty;
    public string Description { get; set; } = string.Empty;
    public bool IsMandatory { get; set; } = true;
}
