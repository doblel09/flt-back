using Amazon.Runtime;
using Amazon.S3;
using Amazon.S3.Model;
using Flt.Application.Files;

namespace Flt.Infrastructure.Files;

/// <summary>Garage (compatible con S3). Es lo único que conoce al almacenamiento; mañana puede ser otro.</summary>
public sealed class S3FileStorage : IFileStorage, IDisposable
{
    private readonly StorageOptions _options;
    private readonly AmazonS3Client _internal;
    private readonly AmazonS3Client _signer;

    public S3FileStorage(StorageOptions options)
    {
        _options = options;
        var credentials = new BasicAWSCredentials(options.AccessKey!, options.SecretKey!);
        _internal = Create(credentials, options.Endpoint!);
        // Las URL que abre el navegador se firman con el nombre público; firmar no necesita red.
        _signer = Create(credentials, options.PublicUrl ?? options.Endpoint!);
    }

    private AmazonS3Client Create(AWSCredentials credentials, string serviceUrl) => new(credentials, new AmazonS3Config
    {
        ServiceURL = serviceUrl,
        ForcePathStyle = true,
        AuthenticationRegion = _options.Region,
        RequestChecksumCalculation = RequestChecksumCalculation.WHEN_REQUIRED,
        ResponseChecksumValidation = ResponseChecksumValidation.WHEN_REQUIRED,
    });

    public async Task PutAsync(string key, Stream content, string contentType, CancellationToken cancellationToken)
    {
        try
        {
            await _internal.PutObjectAsync(new PutObjectRequest
            {
                BucketName = _options.Bucket, Key = key, InputStream = content, ContentType = contentType, UseChunkEncoding = false,
            }, cancellationToken);
        }
        catch (Exception e) when (e is AmazonServiceException or AmazonClientException or HttpRequestException or IOException or TaskCanceledException && !cancellationToken.IsCancellationRequested)
        {
            throw new StorageUnavailableException("No se pudo guardar el objeto.", e);
        }
    }

    public async Task DeleteAsync(string key, CancellationToken cancellationToken)
    {
        try
        {
            await _internal.DeleteObjectAsync(_options.Bucket, key, cancellationToken);
        }
        catch (Exception e) when (e is AmazonServiceException or AmazonClientException or HttpRequestException or IOException or TaskCanceledException && !cancellationToken.IsCancellationRequested)
        {
            throw new StorageUnavailableException("No se pudo borrar el objeto.", e);
        }
    }

    public string CreateReadUrl(string key, TimeSpan lifetime)
        => _signer.GetPreSignedURL(new GetPreSignedUrlRequest
        {
            BucketName = _options.Bucket, Key = key, Verb = HttpVerb.GET, Expires = DateTime.UtcNow.Add(lifetime),
            Protocol = (_options.PublicUrl ?? _options.Endpoint!).StartsWith("https", StringComparison.OrdinalIgnoreCase) ? Protocol.HTTPS : Protocol.HTTP,
        });

    public void Dispose()
    {
        _internal.Dispose();
        _signer.Dispose();
    }
}
