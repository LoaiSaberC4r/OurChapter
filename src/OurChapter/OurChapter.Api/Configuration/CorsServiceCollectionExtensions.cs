using Microsoft.AspNetCore.Cors.Infrastructure;
using Microsoft.Extensions.Options;

namespace OurChapter.Api.Configuration;

public static class CorsServiceCollectionExtensions
{
    public static IServiceCollection AddOurChapterCors(
        this IServiceCollection services,
        IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(configuration);

        services.AddOptions<OurChapterCorsOptions>()
            .Bind(configuration.GetSection(OurChapterCorsOptions.SectionName))
            .ValidateOnStart();
        services.AddSingleton<
            IValidateOptions<OurChapterCorsOptions>,
            OurChapterCorsOptionsValidator>();
        services.AddCors();
        services.AddSingleton<
            IConfigureOptions<CorsOptions>,
            OurChapterCorsPolicyConfigurator>();

        return services;
    }
}

internal sealed class OurChapterCorsPolicyConfigurator
    : IConfigureOptions<CorsOptions>
{
    private readonly IOptions<OurChapterCorsOptions> _configuredOptions;

    public OurChapterCorsPolicyConfigurator(
        IOptions<OurChapterCorsOptions> configuredOptions)
    {
        ArgumentNullException.ThrowIfNull(configuredOptions);
        _configuredOptions = configuredOptions;
    }

    public void Configure(CorsOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);

        var configuredOptions = _configuredOptions.Value;
        var allowedOrigins = (configuredOptions.AllowedOrigins ?? [])
            .Select(origin => origin.Trim())
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToArray();

        options.AddPolicy(CorsPolicyNames.Default, policy =>
        {
            policy.AllowAnyHeader();
            policy.AllowAnyMethod();

            if (configuredOptions.AllowAnyOrigin)
            {
                policy.AllowAnyOrigin();
            }
            else
            {
                policy.WithOrigins(allowedOrigins);
            }

            if (configuredOptions.AllowCredentials)
            {
                policy.AllowCredentials();
            }
        });
    }
}
