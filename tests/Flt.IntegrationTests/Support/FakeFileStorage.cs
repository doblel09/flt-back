using Flt.Application.Files;

namespace Flt.IntegrationTests.Support;

/// <summary>Almacenamiento en memoria: guarda los objetos, falla cuando se le pide y firma URL con vencimiento propio.</summary>
public sealed class FakeFileStorage : IFileStorage
{
    public Dictionary<string, byte[]> Objects { get; } = new();
    public Dictionary<string, string> ContentTypes { get; } = new();
    public bool Fails { get; set; }
    public TimeSpan? LastUrlLifetime { get; private set; }

    public async Task PutAsync(string key, Stream content, string contentType, CancellationToken cancellationToken)
    {
        if (Fails) throw new StorageUnavailableException("El almacenamiento no responde.");
        using var memory = new MemoryStream();
        await content.CopyToAsync(memory, cancellationToken);
        Objects[key] = memory.ToArray();
        ContentTypes[key] = contentType;
    }

    public Task DeleteAsync(string key, CancellationToken cancellationToken)
    {
        if (Fails) throw new StorageUnavailableException("El almacenamiento no responde.");
        Objects.Remove(key);
        return Task.CompletedTask;
    }

    public string CreateReadUrl(string key, TimeSpan lifetime)
    {
        LastUrlLifetime = lifetime;
        return $"https://files.flt.example/flt-files/{key}?X-Expires={(int)lifetime.TotalSeconds}&X-Signature=fake";
    }
}
