using System;
using System.Security.Cryptography;
using System.Text;

namespace Cadence.Apps.Econsent.Domain;

public class SubjectConsentOptionSelection
{
    public string Id { get; set; } = Guid.NewGuid().ToString();
    public string ConsentId { get; set; } = string.Empty;
    public string SubjectPseudonym { get; set; } = string.Empty;
    public string OptionCode { get; set; } = string.Empty;
    public bool Selected { get; set; }
    public required DateTimeOffset SelectedAt { get; set; }
    public string CreatedBy { get; set; } = string.Empty;
    public string ReasonForChange { get; set; } = string.Empty;
}
