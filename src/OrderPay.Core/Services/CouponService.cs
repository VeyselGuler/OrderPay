using System.Text.RegularExpressions;
using OrderPay.Core.Dtos;
using OrderPay.Core.Entities;
using OrderPay.Core.Exceptions;
using OrderPay.Core.Interfaces;

namespace OrderPay.Core.Services;

public partial class CouponService
{
    private readonly ICouponRepository _coupons;
    private readonly IOrderRepository _orders;
    private readonly IUnitOfWork _uow;

    public CouponService(ICouponRepository coupons, IOrderRepository orders, IUnitOfWork uow)
    {
        _coupons = coupons;
        _orders = orders;
        _uow = uow;
    }

    public async Task<CouponQuoteDto> QuoteAsync(string code, decimal subtotal, CancellationToken ct = default)
    {
        code = CouponRules.NormalizeCode(code);
        var coupon = await _coupons.GetByCodeAsync(code, ct);
        return new CouponQuoteDto(code, CouponRules.Discount(coupon, subtotal, DateTime.UtcNow));
    }

    public async Task<List<AdminCouponDto>> GetAllAsync(CancellationToken ct = default) =>
        (await _coupons.GetAllAsync(ct)).Select(c => c.ToAdminDto()).ToList();

    public async Task<AdminCouponDto> CreateAsync(CreateCouponRequest request, CancellationToken ct = default)
    {
        var partner = string.IsNullOrWhiteSpace(request.PartnerName) ? null : request.PartnerName.Trim();
        var coupon = new Coupon
        {
            Code = CouponRules.NormalizeCode(request.Code),
            DiscountType = request.DiscountType,
            Value = request.Value,
            MinOrderTotal = request.MinOrderTotal,
            MaxUses = request.MaxUses,
            ExpiresAt = request.ExpiresAt?.ToUniversalTime(),
            PartnerName = partner,
            CommissionRate = request.CommissionRate
        };
        Validate(coupon);

        try
        {
            await _coupons.AddAsync(coupon, ct);
            await _uow.SaveChangesAsync(ct);
        }
        catch (DuplicateKeyException)
        {
            throw new BusinessRuleException($"'{coupon.Code}' kodu zaten kullanılıyor.");
        }
        return coupon.ToAdminDto();
    }

    public async Task<AdminCouponDto> SetActiveAsync(int id, bool isActive, CancellationToken ct = default)
    {
        var coupon = await _coupons.GetByIdAsync(id, ct) ?? throw new NotFoundException($"Kupon bulunamadı: {id}");
        coupon.IsActive = isActive;
        await _uow.SaveChangesAsync(ct);
        return coupon.ToAdminDto();
    }

    /// <summary>Komisyon, müşterinin iade süresi dolunca kesinleşir; öncesinde ödenirse iadede geri istemek gerekir.</summary>
    public Task<List<PartnerCommissionDto>> GetCommissionsAsync(CancellationToken ct = default) =>
        _orders.GetCommissionsAsync(deliveredBefore: DateTime.UtcNow.AddDays(-OrderRules.ReturnDays), ct);

    private static void Validate(Coupon c)
    {
        if (!CodePattern().IsMatch(c.Code))
            throw new BusinessRuleException("Kupon kodu 3-30 karakter olmalı; sadece İngilizce harf, rakam ve tire içerebilir.");
        if (!Enum.IsDefined(c.DiscountType))
            throw new BusinessRuleException("İndirim türü geçersiz.");
        if (HasMoreThanTwoDecimals(c.Value) || HasMoreThanTwoDecimals(c.MinOrderTotal) || HasMoreThanTwoDecimals(c.CommissionRate))
            throw new BusinessRuleException("Tutar ve oranlarda en fazla iki ondalık basamak olabilir.");
        if (c.MinOrderTotal is < 0 or > 1_000_000)
            throw new BusinessRuleException("Alt sepet tutarı 0 ile 1.000.000 arasında olmalı.");
        if (c.DiscountType == DiscountType.Percent && c.Value is <= 0 or > 90)
            throw new BusinessRuleException("İndirim yüzdesi 0'dan büyük, en fazla 90 olabilir.");
        if (c.DiscountType == DiscountType.Amount && (c.Value <= 0 || c.Value >= c.MinOrderTotal))
            throw new BusinessRuleException("İndirim tutarı 0'dan büyük ve alt sepet tutarından küçük olmalı.");
        if (c.MaxUses <= 0)
            throw new BusinessRuleException("Kullanım hakkı en az 1 olmalı; sınırsız için boş bırak.");
        if (c.ExpiresAt <= DateTime.UtcNow)
            throw new BusinessRuleException("Son kullanma tarihi geçmişte olamaz.");
        if (c.PartnerName?.Length > 100)
            throw new BusinessRuleException("Satış ortağının adı en fazla 100 karakter olabilir.");
        if (c.CommissionRate is < 0 or > 50 || (c.PartnerName is null) != (c.CommissionRate == 0))
            throw new BusinessRuleException("Satış ortağı varsa komisyon oranı 0'dan büyük, en fazla 50 olmalı; yoksa boş kalmalı.");
    }

    private static bool HasMoreThanTwoDecimals(decimal value) => decimal.Round(value, 2) != value;

    [GeneratedRegex("^[A-Z0-9-]{3,30}$")]
    private static partial Regex CodePattern();
}
