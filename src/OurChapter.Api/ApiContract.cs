using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.OpenApi;
using Microsoft.OpenApi;

namespace OurChapter.Api;

internal static class ApiContract
{
    public static void Configure(OpenApiOptions options)
    {
        options.AddDocumentTransformer((document, _, _) =>
        {
            document.Components ??= new();
            document.Components.SecuritySchemes ??= new Dictionary<string, IOpenApiSecurityScheme>();
            document.Components.SecuritySchemes["Bearer"] = new OpenApiSecurityScheme
            {
                Type = SecuritySchemeType.Http, Scheme = "bearer", BearerFormat = "JWT"
            };
            return Task.CompletedTask;
        });
        options.AddOperationTransformer((operation, context, _) =>
        {
            var metadata = context.Description.ActionDescriptor.EndpointMetadata;
            if (metadata.OfType<IAuthorizeData>().Any() && !metadata.OfType<IAllowAnonymous>().Any())
                operation.Security = [new OpenApiSecurityRequirement { [new("Bearer", context.Document)] = [] }];
            if (string.Equals(context.Description.HttpMethod, "POST", StringComparison.OrdinalIgnoreCase) &&
                string.Equals(context.Description.RelativePath, "api/v1/auth/login", StringComparison.OrdinalIgnoreCase) &&
                operation.Responses?.TryGetValue("401", out var response) == true &&
                response is OpenApiResponse unauthorized)
            {
                unauthorized.Description = "Authentication failed (code: auth.denied) or a second factor is required after valid primary credentials (code: auth.two_factor_required).";
            }
            return Task.CompletedTask;
        });
    }

    public static RouteHandlerBuilder MediaDownload(this RouteHandlerBuilder route, params string[] attachments) =>
        route.Download("image/jpeg", ["image/png", "image/webp", "image/heic", "video/mp4", "video/quicktime",
            "video/webm", "audio/mpeg", "audio/wav", "audio/ogg", "audio/mp4", "audio/aac", .. attachments]);

    public static RouteHandlerBuilder Download(this RouteHandlerBuilder route, string type, params string[] additional) =>
        route.Produces<Stream>(200, type, additional)
            .Produces<Stream>(206, type, additional)
            .Produces(416);
}
