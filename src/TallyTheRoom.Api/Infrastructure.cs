using System.Security.Claims;
using Amazon.S3;
using Amazon.S3.Model;
using Microsoft.AspNetCore.Diagnostics;
using Microsoft.AspNetCore.Mvc;
using TallyTheRoom.Core;

namespace TallyTheRoom.Api;

public class AppErrorHandler(IProblemDetailsService problems) : IExceptionHandler
{
    public async ValueTask<bool> TryHandleAsync(HttpContext http, Exception exception, CancellationToken ct)
    {
        if (exception is not AppError error) return false;
        http.Response.StatusCode = error.Status;
        var details = new ProblemDetails { Status = error.Status, Detail = error.Message };
        if (error.Field is { } field)
            details.Extensions["errors"] = new Dictionary<string, string[]> { [field] = [error.Message] };
        return await problems.TryWriteAsync(new() { HttpContext = http, ProblemDetails = details });
    }
}

public static class Http
{
    public static Guid UserId(this ClaimsPrincipal user) => Guid.Parse(user.FindFirstValue(ClaimTypes.NameIdentifier)!);

    public static string Required(string? value, string field, string label, int max = 200)
    {
        var text = value?.Trim() ?? "";
        if (text.Length == 0) throw new AppError($"Enter {label}.", errorField: field);
        if (text.Length > max) throw new AppError($"Keep {label} under {max} characters.", errorField: field);
        return text;
    }

    public static string Optional(string? value, int max = 200)
    {
        var text = value?.Trim() ?? "";
        return text.Length > max ? text[..max] : text;
    }
}

public interface IFileStore
{
    Task SaveAsync(string key, byte[] content, string contentType, CancellationToken ct);
    Task<Stream?> OpenAsync(string key, CancellationToken ct);
}

/// <summary>Local development, or a host with a persistent disk.</summary>
public class DiskFileStore(string root) : IFileStore
{
    public async Task SaveAsync(string key, byte[] content, string contentType, CancellationToken ct)
    {
        var path = Path.Combine(root, key);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        await File.WriteAllBytesAsync(path, content, ct);
    }

    public Task<Stream?> OpenAsync(string key, CancellationToken ct)
    {
        var path = Path.Combine(root, key);
        return Task.FromResult<Stream?>(File.Exists(path) ? File.OpenRead(path) : null);
    }
}

/// <summary>Any S3-compatible object storage.</summary>
public class S3FileStore(IAmazonS3 s3, string bucket) : IFileStore
{
    public async Task SaveAsync(string key, byte[] content, string contentType, CancellationToken ct) =>
        await s3.PutObjectAsync(new PutObjectRequest
        {
            BucketName = bucket, Key = key, InputStream = new MemoryStream(content), ContentType = contentType,
            // Several S3-compatible services do not accept the newer checksum trailers.
            DisablePayloadSigning = false,
        }, ct);

    public async Task<Stream?> OpenAsync(string key, CancellationToken ct)
    {
        try { return (await s3.GetObjectAsync(bucket, key, ct)).ResponseStream; }
        catch (AmazonS3Exception e) when (e.StatusCode == System.Net.HttpStatusCode.NotFound) { return null; }
    }

    public static IFileStore Create(IConfiguration config)
    {
        var bucket = config["Storage:S3:Bucket"];
        if (string.IsNullOrEmpty(bucket))
            return new DiskFileStore(Path.GetFullPath(config["Storage:LocalPath"] ?? "uploads"));
        var options = new AmazonS3Config
        {
            ServiceURL = config["Storage:S3:ServiceUrl"],
            ForcePathStyle = config.GetValue("Storage:S3:ForcePathStyle", true),
            AuthenticationRegion = config["Storage:S3:Region"] ?? "auto",
            RequestChecksumCalculation = Amazon.Runtime.RequestChecksumCalculation.WHEN_REQUIRED,
            ResponseChecksumValidation = Amazon.Runtime.ResponseChecksumValidation.WHEN_REQUIRED,
        };
        return new S3FileStore(
            new AmazonS3Client(config["Storage:S3:AccessKey"], config["Storage:S3:SecretKey"], options), bucket);
    }
}
