namespace OrderPay.Core.Entities;

/// <summary>Siparişe kopyalanır; müşteri sonradan taşınsa da eski siparişin adresi değişmez.</summary>
public class ShippingAddress
{
    public string FullName { get; set; } = string.Empty;
    public string Phone { get; set; } = string.Empty;
    public string City { get; set; } = string.Empty;
    public string District { get; set; } = string.Empty;
    public string AddressLine { get; set; } = string.Empty;
}
