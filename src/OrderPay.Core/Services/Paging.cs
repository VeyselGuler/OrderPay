namespace OrderPay.Core.Services;

internal static class Paging
{
    // Üst sınır olmazsa (page - 1) * pageSize int'i taşırır ve SQL'e negatif OFFSET gider.
    public static (int Page, int PageSize) Clamp(int page, int pageSize) =>
        (Math.Clamp(page, 1, 1_000_000), Math.Clamp(pageSize, 1, 100));
}
