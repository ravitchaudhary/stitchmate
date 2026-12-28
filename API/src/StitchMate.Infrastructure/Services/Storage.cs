using System.Security.Cryptography;
using System.Text;
using Azure;
using Azure.Storage.Blobs;
using Azure.Storage.Blobs.Models;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using StitchMate.Application.Common;
using StitchMate.Infrastructure.Persistence;

namespace StitchMate.Infrastructure.Services;

public class StorageOptions
{
    /// <summary>"Local" (disk, fine for development / a single server) or "AzureBlob" (private container).</summary>
    public string Provider { get; set; } = "Local";
    public string LocalPath { get; set; } = "App_Data/uploads";
    /// <summary>Connection string (use user-secrets / env var). Alternative: set AccountUrl and use a managed identity.</summary>
    public string ConnectionString { get; set; } = "";
    /// <summary>e.g. https://myaccount.blob.core.windows.net — authenticates with DefaultAzureCredential (managed identity in Azure, az login locally). Preferred for production.</summary>
    public string AccountUrl { get; set; } = "";
    public string Container { get; set; } = "stitchmate-private";
    /// <summary>Prepended to every blob name (Azure only). Lets this app share a container with other data without ever touching it.</summary>
    public string KeyPrefix { get; set; } = "";
}

/// <summary>Stores files outside the web root; nothing here is ever served statically.</summary>
public class LocalFileStorage(IOptions<StorageOptions> opts, IHostEnvironment env) : IBlobStorage
{
    private readonly string _root = Path.GetFullPath(Path.IsPathRooted(opts.Value.LocalPath) ? opts.Value.LocalPath : Path.Combine(env.ContentRootPath, opts.Value.LocalPath));

    private string Resolve(string key)
    {
        var full = Path.GetFullPath(Path.Combine(_root, key));
        if (!full.StartsWith(_root + Path.DirectorySeparatorChar, StringComparison.Ordinal)) throw new InvalidOperationException("Invalid storage key.");
        return full;
    }

    public async Task PutAsync(string key, Stream content, string contentType, CancellationToken ct)
    {
        var path = Resolve(key);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        await using var f = File.Create(path);
        await content.CopyToAsync(f, ct);
    }

    public Task<Stream?> OpenReadAsync(string key, CancellationToken ct)
    {
        var path = Resolve(key);
        return Task.FromResult<Stream?>(File.Exists(path) ? new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, 4096, true) : null);
    }

    public Task DeleteAsync(string key, CancellationToken ct) { var p = Resolve(key); if (File.Exists(p)) File.Delete(p); return Task.CompletedTask; }

    public async Task<StorageStatus> CheckAsync(CancellationToken ct)
    {
        var sw = System.Diagnostics.Stopwatch.StartNew();
        var key = $"_probe/{Guid.NewGuid():N}.bin";
        using (var m = new MemoryStream([1, 2, 3])) await PutAsync(key, m, "application/octet-stream", ct);
        await using (var r = await OpenReadAsync(key, ct) ?? throw new InvalidOperationException("Probe could not be read back.")) { }
        await DeleteAsync(key, ct);
        return new StorageStatus("Local", _root, true, sw.ElapsedMilliseconds);
    }
}

/// <summary>Azure Blob Storage with a private container (no public access). Use a managed identity/connection string from secrets.</summary>
public class AzureBlobStorage : IBlobStorage
{
    private readonly BlobContainerClient _c;
    private readonly string _location;
    private readonly string _prefix;

    public AzureBlobStorage(IOptions<StorageOptions> opts)
    {
        var o = opts.Value;
        _prefix = string.IsNullOrWhiteSpace(o.KeyPrefix) ? "" : o.KeyPrefix.Trim().TrimStart('/').TrimEnd('/') + "/";
        if (!string.IsNullOrWhiteSpace(o.AccountUrl))
        {
            _c = new BlobContainerClient(new Uri($"{o.AccountUrl.TrimEnd('/')}/{o.Container}"), new Azure.Identity.DefaultAzureCredential());
            _location = _c.Uri.ToString();
        }
        else
        {
            _c = new BlobContainerClient(o.ConnectionString, o.Container);
            _location = $"{_c.AccountName}/{o.Container}"; // account name only; never the key
        }
    }

    private bool _ready;

    private async Task<BlobContainerClient> ContainerAsync(CancellationToken ct)
    {
        if (!_ready) { await _c.CreateIfNotExistsAsync(PublicAccessType.None, cancellationToken: ct); _ready = true; }
        return _c;
    }

    public async Task PutAsync(string key, Stream content, string contentType, CancellationToken ct) =>
        await (await ContainerAsync(ct)).GetBlobClient(_prefix + key).UploadAsync(content, new BlobHttpHeaders { ContentType = contentType }, cancellationToken: ct);

    public async Task<Stream?> OpenReadAsync(string key, CancellationToken ct)
    {
        try { return await (await ContainerAsync(ct)).GetBlobClient(_prefix + key).OpenReadAsync(cancellationToken: ct); }
        catch (RequestFailedException e) when (e.Status == 404) { return null; }
    }

    public async Task DeleteAsync(string key, CancellationToken ct) =>
        await (await ContainerAsync(ct)).GetBlobClient(_prefix + key).DeleteIfExistsAsync(cancellationToken: ct);

    public async Task<StorageStatus> CheckAsync(CancellationToken ct)
    {
        var sw = System.Diagnostics.Stopwatch.StartNew();
        var c = await ContainerAsync(ct);
        var props = (await c.GetPropertiesAsync(cancellationToken: ct)).Value;
        var key = $"_probe/{Guid.NewGuid():N}.bin";
        using (var m = new MemoryStream([1, 2, 3])) await PutAsync(key, m, "application/octet-stream", ct);
        await using (var r = await OpenReadAsync(key, ct) ?? throw new InvalidOperationException("Probe could not be read back.")) { }
        await DeleteAsync(key, ct);
        return new StorageStatus("AzureBlob", _location, props.PublicAccess is null or PublicAccessType.None, sw.ElapsedMilliseconds);
    }
}

public class HmacUrlSigner(IOptions<JwtOptions> jwt) : IUrlSigner
{
    // Derived key so a leaked photo link can never be used to forge JWTs, and vice-versa.
    private readonly byte[] _key = HMACSHA256.HashData(Encoding.UTF8.GetBytes(jwt.Value.Key), Encoding.UTF8.GetBytes("stitchmate.attachment.url.v1"));

    public string Sign(Guid id, long exp) => Convert.ToHexString(HMACSHA256.HashData(_key, Encoding.UTF8.GetBytes($"{id:N}|{exp}"))).ToLowerInvariant();
    public bool Verify(Guid id, long exp, string sig) =>
        CryptographicOperations.FixedTimeEquals(Encoding.UTF8.GetBytes(Sign(id, exp)), Encoding.UTF8.GetBytes((sig ?? "").ToLowerInvariant()));
}

/// <summary>Deletes photos that were uploaded but never attached to a record (e.g. the user abandoned the form).</summary>
public class AttachmentCleanup(IServiceScopeFactory scopes, ILogger<AttachmentCleanup> log) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stop)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromHours(1));
        do
        {
            try
            {
                using var scope = scopes.CreateScope();
                var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
                var storage = scope.ServiceProvider.GetRequiredService<IBlobStorage>();
                var cutoff = DateTime.UtcNow.AddHours(-24);
                var stale = await db.Attachments.Where(a => !a.IsLinked && a.CreatedAtUtc < cutoff).Take(200).ToListAsync(stop);
                foreach (var a in stale) { await storage.DeleteAsync(a.StorageKey, stop); a.IsDeleted = true; }
                var oldKeys = await db.IdempotencyRecords.Where(r => r.CreatedAtUtc < DateTime.UtcNow.AddDays(-14)).Take(500).ToListAsync(stop);
                if (oldKeys.Count > 0) { db.IdempotencyRecords.RemoveRange(oldKeys); await db.SaveChangesAsync(stop); }
                if (stale.Count > 0) { await db.SaveChangesAsync(stop); log.LogInformation("Purged {Count} unattached photos", stale.Count); }
            }
            catch (Exception ex) when (ex is not OperationCanceledException) { log.LogWarning(ex, "Attachment cleanup failed"); }
        } while (await timer.WaitForNextTickAsync(stop));
    }
}
