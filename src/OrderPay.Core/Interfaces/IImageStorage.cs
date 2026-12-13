namespace OrderPay.Core.Interfaces;

/// <summary>
/// Ürün görsellerinin saklandığı yer. Şu an yerel disk; birden fazla sunucuya çıkıldığında
/// S3 / Azure Blob uygulaması yazılıp sadece kayıt satırı değiştirilir.
/// </summary>
public interface IImageStorage
{
    /// <summary>Görseli kaydeder ve adresini döner (ör. /images/ab12.png).</summary>
    Task<string> SaveAsync(byte[] content, string extension, CancellationToken ct = default);

    /// <summary>Bu depoya ait olmayan adresleri (ör. dış bağlantı) yok sayar.</summary>
    Task DeleteAsync(string? url);
}
