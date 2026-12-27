using Flt.Application.Files;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

namespace Flt.Infrastructure.Files;

public static class FilesRegistration
{
    public static IServiceCollection AddFltFiles(this IServiceCollection services, IConfiguration configuration)
    {
        services.AddSingleton<IValidateOptions<StorageOptions>, StorageOptionsValidator>();
        services.AddOptions<StorageOptions>().Bind(configuration.GetSection(StorageOptions.SectionName)).ValidateOnStart();
        services.AddSingleton(sp => sp.GetRequiredService<IOptions<StorageOptions>>().Value);
        services.AddSingleton<IFileStorage, S3FileStorage>();
        services.AddSingleton<IImageSanitizer, SkiaImageSanitizer>();
        services.AddScoped<IFileStore, FileStore>();
        return services;
    }
}

/// <summary>Sin almacenamiento configurado la API no arranca (como con la base o las claves de firma).</summary>
public sealed class StorageOptionsValidator : IValidateOptions<StorageOptions>
{
    public ValidateOptionsResult Validate(string? name, StorageOptions o)
    {
        var errors = new List<string>();
        if (string.IsNullOrWhiteSpace(o.Endpoint)) errors.Add("Falta Storage:Endpoint.");
        if (string.IsNullOrWhiteSpace(o.AccessKey)) errors.Add("Falta Storage:AccessKey.");
        if (string.IsNullOrWhiteSpace(o.SecretKey)) errors.Add("Falta Storage:SecretKey.");
        if (string.IsNullOrWhiteSpace(o.Bucket)) errors.Add("Falta Storage:Bucket.");
        if (o.UrlTtlSeconds is < 10 or > 3600) errors.Add("Storage:UrlTtlSeconds debe estar entre 10 y 3600.");
        if (!string.IsNullOrWhiteSpace(o.PublicUrl) && !Uri.TryCreate(o.PublicUrl, UriKind.Absolute, out _)) errors.Add("Storage:PublicUrl no es una dirección válida.");
        return errors.Count == 0 ? ValidateOptionsResult.Success : ValidateOptionsResult.Fail(errors);
    }
}
