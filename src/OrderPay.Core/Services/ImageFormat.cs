namespace OrderPay.Core.Services;

/// <summary>
/// Dosya türünü adından ya da Content-Type'tan değil, ilk baytlarından (magic number) anlar.
/// İkisini de istemci belirler; "resim.png" adlı bir HTML dosyası bu kontrole takılır.
/// SVG bilerek yok: içinde JavaScript çalıştırılabilir.
/// </summary>
internal static class ImageFormat
{
    private static readonly byte[] Png = { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A };
    private static readonly byte[] Jpeg = { 0xFF, 0xD8, 0xFF };

    public static string? DetectExtension(ReadOnlySpan<byte> content)
    {
        if (content.StartsWith(Png)) return ".png";
        if (content.StartsWith(Jpeg)) return ".jpg";
        if (content.Length >= 12 && content[..4].SequenceEqual("RIFF"u8) && content[8..12].SequenceEqual("WEBP"u8))
            return ".webp";
        return null;
    }
}
