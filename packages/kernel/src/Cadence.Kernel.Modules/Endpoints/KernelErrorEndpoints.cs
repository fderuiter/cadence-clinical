using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.Json.Nodes;
using System.Threading;
using System.Threading.Tasks;

using Cadence.Kernel.Commands;
using Cadence.Kernel.Explanations;
using Cadence.Kernel.References;

using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.OpenApi;

namespace Cadence.Kernel.Modules;

/// <summary>
/// Endpoint metadata naming the registered kernel errors an endpoint answers with (K-ERR-1, #5366). Added by
/// <see cref="KernelErrorEndpoints.ProducesKernelErrors"/>; the OpenAPI document lists the same codes.
/// </summary>
public sealed class KernelErrorsMetadata
{
    internal KernelErrorsMetadata(IReadOnlyList<KernelError> errors) => Errors = errors;

    /// <summary>The declared errors, ordered by status and then code.</summary>
    public IReadOnlyList<KernelError> Errors { get; }
}

/// <summary>
/// How kernel and module endpoints declare and return kernel errors, so every error a client can see is a registered
/// code in the endpoint's OpenAPI contract (K-ERR-1, #5366).
/// </summary>
public static class KernelErrorEndpoints
{
    /// <summary>The OpenAPI extension on an operation that lists its kernel errors.</summary>
    public const string OpenApiExtension = "x-kernel-errors";

    /// <summary>
    /// Declares an endpoint that sends <typeparamref name="TCommand"/>: the errors the pipeline returns for any command
    /// (<see cref="KernelErrors.CommandPipeline"/>) plus those the command declares with
    /// <see cref="RaisesKernelErrorsAttribute"/>. Throws when the command declares none, so a command endpoint can't
    /// publish an incomplete contract.
    /// </summary>
    public static RouteHandlerBuilder ProducesKernelCommand<TCommand>(this RouteHandlerBuilder builder)
        where TCommand : ICommand
    {
        var declared = RaisesKernelErrorsAttribute.Of(typeof(TCommand))
            ?? throw new InvalidOperationException(
                $"{typeof(TCommand).Name} declares no errors; add [RaisesKernelErrors] before mapping it to an endpoint.");
        return builder.ProducesKernelErrors([.. KernelErrors.CommandPipeline, .. declared]);
    }

    /// <summary>
    /// Declares the registered kernel errors an endpoint answers with: a problem response for each of their statuses,
    /// <see cref="KernelErrorsMetadata"/>, and the codes in the OpenAPI operation (the <see cref="OpenApiExtension"/>
    /// extension and each response's description).
    /// </summary>
    public static RouteHandlerBuilder ProducesKernelErrors(this RouteHandlerBuilder builder, params KernelError[] errors)
    {
        ArgumentNullException.ThrowIfNull(builder);
        ArgumentNullException.ThrowIfNull(errors);

        var declared = Declare(errors);
        builder.WithMetadata(new KernelErrorsMetadata(declared));
        foreach (var status in declared.Select(e => e.HttpStatus).Distinct())
        {
            builder.ProducesProblem(status);
        }

        builder.AddOpenApiOperationTransformer((operation, _, _) =>
        {
            Describe(operation, declared);
            return Task.CompletedTask;
        });
        return builder;
    }

    /// <summary>
    /// A kernel error as RFC 9457 problem details: its status, its stable code as the title and as the <c>code</c>
    /// member, its message as the detail, and the invalid fields as the <c>errors</c> member when validation failed.
    /// </summary>
    public static ProblemHttpResult Problem(KernelError error, IReadOnlyDictionary<NodeRef, MaskReason>? masks = null)
    {
        ArgumentNullException.ThrowIfNull(error);
        var extensions = new Dictionary<string, object?> { ["code"] = error.Code };
        if (error.Errors is { } fields)
        {
            extensions["errors"] = fields;
        }

        if (error.Explanation is { } explanation)
        {
            extensions["explanation"] = ProblemExplanation.From(explanation, masks);
        }

        var detail = ExplanationMasking.ScrubInlineRefs(error.Message, masks);
        return TypedResults.Problem(title: error.Code, detail: detail, statusCode: error.HttpStatus, extensions: extensions);
    }

    /// <summary>
    /// Returns <see cref="KernelErrors.ReasonForChangeRequired"/> (HTTP 422) when the verified
    /// <see cref="IKernelChangeReason"/> on <paramref name="context"/> is absent, blank, or shorter than
    /// <see cref="IKernelChangeReason.MinimumLength"/> trimmed characters, or null when valid.
    /// </summary>
    public static IResult? ValidateSignedChangeReason(HttpContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        var reason = context.RequestServices.GetService<IKernelChangeReason>()?.Read(context);
        return string.IsNullOrWhiteSpace(reason) || reason.Trim().Length < IKernelChangeReason.MinimumLength
            ? Problem(KernelErrors.ReasonForChangeRequired)
            : null;
    }

    internal static async ValueTask MaskProblemResultAsync(
        object? endpointResult,
        TenantId tenant,
        HttpContext http,
        CancellationToken cancellationToken)
    {
        var unwrapped = endpointResult is INestedHttpResult nested ? nested.Result : endpointResult;
        if (unwrapped is not ProblemHttpResult problem
            || !problem.ProblemDetails.Extensions.TryGetValue("explanation", out var raw)
            || raw is not ProblemExplanation { Source: { } source })
        {
            return;
        }

        var nodes = new HashSet<NodeRef>(ExplanationMasking.CollectNodes(source));
        foreach (var inlineNode in ExplanationMasking.CollectInlineNodes(problem.ProblemDetails.Detail))
        {
            nodes.Add(inlineNode);
        }

        if (nodes.Count == 0)
        {
            return;
        }

        var masker = http.RequestServices.GetService<IKernelExplanationMasker>();
        if (masker is null)
        {
            return;
        }

        var masks = await masker.MaskAsync(tenant, nodes, cancellationToken).ConfigureAwait(false);
        if (masks.Count == 0)
        {
            return;
        }

        problem.ProblemDetails.Extensions["explanation"] = ProblemExplanation.From(source, masks);
        problem.ProblemDetails.Detail = ExplanationMasking.ScrubInlineRefs(problem.ProblemDetails.Detail, masks);
    }

    private static KernelError[] Declare(IEnumerable<KernelError> errors)
    {
        var declared = new Dictionary<string, KernelError>(StringComparer.Ordinal);
        foreach (var error in errors)
        {
            ArgumentNullException.ThrowIfNull(error);
            if (declared.TryGetValue(error.Code, out var existing) && existing.HttpStatus != error.HttpStatus)
            {
                throw new ArgumentException($"{error.Code} is declared with two statuses, {existing.HttpStatus} and {error.HttpStatus}.", nameof(errors));
            }

            declared[error.Code] = error;
        }

        return [.. declared.Values.OrderBy(e => e.HttpStatus).ThenBy(e => e.Code, StringComparer.Ordinal)];
    }

    private static void Describe(OpenApiOperation operation, IReadOnlyList<KernelError> errors)
    {
        operation.Extensions ??= new Dictionary<string, IOpenApiExtension>(StringComparer.Ordinal);
        operation.Extensions[OpenApiExtension] = new JsonNodeExtension(new JsonArray(
            [.. errors.Select(e => (JsonNode)new JsonObject { ["code"] = e.Code, ["status"] = e.HttpStatus })]));

        if (operation.Responses is not { } responses)
        {
            return;
        }

        foreach (var status in errors.GroupBy(e => e.HttpStatus))
        {
            var key = status.Key.ToString(CultureInfo.InvariantCulture);
            if (responses.TryGetValue(key, out var response) && response is OpenApiResponse concrete)
            {
                var codes = string.Join(", ", status.Select(e => $"`{e.Code}`"));
                concrete.Description = string.IsNullOrWhiteSpace(concrete.Description)
                    ? $"Kernel errors: {codes}."
                    : $"{concrete.Description.TrimEnd('.')}. Kernel errors: {codes}.";
            }
        }
    }
}
