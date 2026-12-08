using System.Linq;
using System.Threading.Tasks;

using Cadence.Apps.Payments.Application.Services;
using Cadence.Security.Authentication;
using Cadence.Security.DependencyInjection;

using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Routing;

namespace Cadence.Apps.Payments.Endpoints;

/// <summary>
/// Self-billing invoice compilation, 21 CFR Part 11 remittance signing, reconciliation, and ERP export endpoints (9 routes).
/// </summary>
public static class InvoiceEndpoints
{
    public const string InvoiceApproveSemanticAction = "payments.invoice.approve";

    public static IEndpointRouteBuilder MapInvoiceEndpoints(this IEndpointRouteBuilder routes)
    {
        var group = routes.MapGroup("/api/v1/payments")
            .WithTags("Payments");

        group.MapGet("/invoices", ListInvoices)
            .WithName("ListInvoices")
            .RequireDynamicCapability("payments_invoice:read").RequireCallerStudyScope()
            .WithSummary("Lists compiled self-billing invoices matching filter criteria.");

        group.MapGet("/invoices/{id}", GetInvoiceById)
            .WithName("GetInvoiceById")
            .RequireDynamicCapability("payments_invoice:read").RequireCallerStudyScope()
            .WithSummary("Retrieve single self-billing invoice details with line items.");

        group.MapPost("/invoices/compile", CompileBillingCycle)
            .WithName("CompileBillingCycle")
            .RequireDynamicCapability("payments_invoice:compile").RequireCallerStudyScope()
            .WithSummary("Automates single-site billing cycle compilation into a self-billing invoice.")
            .RequireElectronicSignatureWhen(
                RequiresSignatureForCompile,
                ResolveInvoiceApproveSemanticAction,
                http => http.Request.Path.Value ?? string.Empty);

        group.MapPost("/invoices/batch-compile", BatchCompileBillingCycles)
            .WithName("BatchCompileBillingCycles")
            .RequireDynamicCapability("payments_invoice:compile").RequireCallerStudyScope()
            .WithSummary("Executes study-wide batch milestone invoice compilation across all active trial sites.")
            .RequireElectronicSignatureWhen(
                RequiresSignatureForBatchCompile,
                ResolveInvoiceApproveSemanticAction,
                http => http.Request.Path.Value ?? string.Empty);

        group.MapPost("/invoices/{id}/approve", ApproveInvoice)
            .WithName("ApproveInvoice")
            .RequireDynamicCapability("payments_invoice:approve").RequireCallerStudyScope()
            .WithSummary("Approve draft self-billing invoice for ERP export and settlement.")
            .RequireElectronicSignature(InvoiceApproveSemanticAction, http => http.Request.Path.Value ?? string.Empty);

        group.MapPost("/invoices/{id}/remittance-advice/sign", SignRemittanceAdvice)
            .WithName("SignRemittanceAdvice")
            .RequireDynamicCapability("payments_invoice:sign_remittance").RequireCallerStudyScope()
            .WithSummary("Applies 21 CFR Part 11 electronic signature to cryptographic remittance advice.")
            .RequireElectronicSignature("payments.remittance.sign", http => http.Request.Path.Value ?? string.Empty);

        group.MapGet("/invoices/{id}/remittance-advice/pdf", DownloadRemittancePdf)
            .WithName("DownloadRemittancePdf")
            .RequireDynamicCapability("payments_invoice:read").RequireCallerStudyScope()
            .WithSummary("Downloads cryptographic PDF remittance statement.");

        group.MapPost("/invoices/{id}/reconcile", ReconcileInvoice)
            .WithName("ReconcileInvoice")
            .RequireDynamicCapability("payments_invoice:reconcile").RequireCallerStudyScope()
            .WithSummary("Reconciles invoice settlement against bank wire or ERP clearing statement.");

        group.MapPost("/invoices/{id}/erp-export", ExportInvoiceToErp)
            .WithName("ExportInvoiceToErp")
            .RequireDynamicCapability("payments_invoice:export_erp").RequireCallerStudyScope()
            .WithSummary("Exports self-billing invoice to ERP gateway (e.g. SAP).");

        return routes;
    }

    public static Task<IResult> ListInvoices(
        [FromServices] InvoiceCompilationService service,
        HttpContext httpContext,
        string? study_id = null,
        string? site_id = null,
        string? billing_cycle = null,
        string? status = null,
        string? erp_sync_status = null,
        string? batch_execution_id = null) =>
        service.ListInvoicesAsync(httpContext, study_id, site_id, billing_cycle, status, erp_sync_status, batch_execution_id);

    public static Task<IResult> GetInvoiceById(
        string id,
        [FromServices] InvoiceCompilationService service,
        HttpContext httpContext) =>
        service.GetInvoiceByIdAsync(id, httpContext);

    public static Task<IResult> CompileBillingCycle(
        BillingCycleCompilationRequest request,
        [FromServices] InvoiceCompilationService service,
        HttpContext httpContext) =>
        service.CompileBillingCycleAsync(request, httpContext);

    public static Task<IResult> BatchCompileBillingCycles(
        BatchBillingCycleCompilationRequest request,
        [FromServices] InvoiceCompilationService service,
        HttpContext httpContext) =>
        service.BatchCompileBillingCyclesAsync(request, httpContext);

    public static Task<IResult> ApproveInvoice(
        string id,
        [FromServices] InvoiceLifecycleService service,
        HttpContext httpContext) =>
        service.ApproveInvoiceAsync(id, httpContext);

    public static Task<IResult> SignRemittanceAdvice(
        string id,
        SignRemittanceRequest request,
        [FromServices] InvoiceLifecycleService service,
        HttpContext httpContext) =>
        service.SignRemittanceAdviceAsync(id, request, httpContext);

    public static Task<IResult> DownloadRemittancePdf(
        string id,
        [FromServices] InvoiceLifecycleService service,
        HttpContext httpContext) =>
        service.DownloadRemittancePdfAsync(id, httpContext);

    public static Task<IResult> ReconcileInvoice(
        string id,
        ReconcileInvoiceRequest request,
        [FromServices] InvoiceLifecycleService service,
        HttpContext httpContext) =>
        service.ReconcileInvoiceAsync(id, request, httpContext);

    public static Task<IResult> ExportInvoiceToErp(
        string id,
        [FromServices] InvoiceLifecycleService service,
        HttpContext httpContext,
        string? erp_system = "SAP") =>
        service.ExportInvoiceToErpAsync(id, httpContext, erp_system);

    private static bool RequiresSignatureForCompile(EndpointFilterInvocationContext context) =>
        context.Arguments.OfType<BillingCycleCompilationRequest>().FirstOrDefault()?.AutoApprove is true;

    private static bool RequiresSignatureForBatchCompile(EndpointFilterInvocationContext context) =>
        context.Arguments.OfType<BatchBillingCycleCompilationRequest>().FirstOrDefault()?.AutoApprove is true;

    private static string ResolveInvoiceApproveSemanticAction(HttpContext _)
    {
        return InvoiceApproveSemanticAction;
    }
}
