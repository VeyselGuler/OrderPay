using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using OrderPay.Core.Interfaces;

namespace OrderPay.Infrastructure.Storage;

public class LocalImageStorage : IImageStorage
{
    public const string UrlPrefix = "/images/";
    private readonly ILogger<LocalImageStorage> _logger;

    /// <summary>Storage:ImagePath ayarı; verilmezse uygulama klasöründeki uploads/images.</summary>
    public string Folder { get; }

    public LocalImageStorage(IConfiguration config, IHostEnvironment env, ILogger<LocalImageStorage> logger)
    {
        _logger = logger;
        Folder = Path.GetFullPath(config["Storage:ImagePath"] ?? "uploads/images", env.ContentRootPath);
        Directory.CreateDirectory(Folder);
    }

    public async Task<string> SaveAsync(byte[] content, string extension, CancellationToken ct = default)
    {
        // Dosya adını biz üretiyoruz: istemciden gelen ad "../../x" gibi bir yol içerebilir veya başka dosyayı ezebilir.
        var name = Guid.NewGuid().ToString("N") + extension;
        await File.WriteAllBytesAsync(Path.Combine(Folder, name), content, ct);
        return UrlPrefix + name;
    }

    public Task DeleteAsync(string? url)
    {
        if (url is null || !url.StartsWith(UrlPrefix, StringComparison.Ordinal))
            return Task.CompletedTask;

        try
        {
            File.Delete(Path.Combine(Folder, Path.GetFileName(url)));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Eski dosya silinemedi diye ürün kaydı başarısız sayılmaz.
            _logger.LogWarning(ex, "Eski görsel silinemedi: {Url}", url);
        }
        return Task.CompletedTask;
    }
}
