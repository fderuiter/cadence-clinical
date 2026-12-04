using System;
using System.IO;
using System.Text.Encodings.Web;
using System.Text.Unicode;
using System.Threading.Tasks;

using Cadence.Core.GxP.Security;
using Cadence.Core.GxP.Time;
using Cadence.Products.Vigil.Contracts;

using Fluid;

using Microsoft.AspNetCore.Http;

namespace Cadence.Products.Vigil.E2bExport;

internal static class VigilE2BExport
{
    private const string TemplateName = "e2b_r3_icsr.xml.liquid";

    private static readonly Lazy<IFluidTemplate> Template = new(ParseTemplate);
    private static readonly TemplateOptions Options = CreateOptions();
    private static readonly TextEncoder XmlEncoder = HtmlEncoder.Create(UnicodeRanges.All);

    internal static async Task<IResult> RenderAsync(IcsrReport report, IGxPClock clock, IGxPScopeGuard scope, HttpContext http)
    {
        GxPCallerContext caller = scope.ResolveCaller(http);
        string? study = report.Study?.SponsorStudyNumber;
        if (caller.IsParticipant || (string.IsNullOrWhiteSpace(study)
            ? !caller.AssignedStudies.Contains("*") : !scope.CanAccessStudy(caller, study)))
        {
            return TypedResults.StatusCode(403);
        }

        var errors = IcsrConformance.Check(report, clock.UtcNow);
        if (errors.Count != 0)
        {
            return TypedResults.ValidationProblem(errors, title: "The ICSR breaks E2B(R3) conformance rules");
        }

        var context = new TemplateContext(Options);
        context.SetValue("icsr", report);
        string rendered = await Template.Value.RenderAsync(context, XmlEncoder).ConfigureAwait(false);
        return IcsrSchema.Validate(rendered).Count == 0
            ? TypedResults.Content(rendered, "application/xml")
            : TypedResults.Problem("The generated ICSR failed ICH schema validation.", statusCode: 500);
    }

    private static IFluidTemplate ParseTemplate()
    {
        using Stream stream = typeof(VigilE2BExport).Assembly.GetManifestResourceStream(TemplateName)
            ?? throw new InvalidOperationException("The E2B(R3) Liquid template is missing.");
        using var reader = new StreamReader(stream);
        var parser = new FluidParser();
        return parser.TryParse(reader.ReadToEnd(), out IFluidTemplate? template, out string? error)
            ? template
            : throw new InvalidOperationException(error);
    }

    private static TemplateOptions CreateOptions()
    {
        var options = new TemplateOptions();
        var strategy = options.MemberAccessStrategy;
        strategy.MemberNameStrategy = MemberNameStrategies.SnakeCase;
        strategy.Register<IcsrHeader>();
        strategy.Register<IcsrSafetyReport>();
        strategy.Register<IcsrOtherCaseIdentifier>();
        strategy.Register<IcsrPrimarySource>();
        strategy.Register<IcsrSender>();
        strategy.Register<IcsrStudy>();
        strategy.Register<IcsrPatient>();
        strategy.Register<IcsrMeddraCoding>();
        strategy.Register<IcsrReaction>();
        strategy.Register<IcsrDrug>();
        strategy.Register<IcsrReport>();
        return options;
    }
}
