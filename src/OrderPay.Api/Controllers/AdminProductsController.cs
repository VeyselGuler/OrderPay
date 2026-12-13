using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using OrderPay.Core.Dtos;
using OrderPay.Core.Services;

namespace OrderPay.Api.Controllers;

/// <summary>Ürün yönetimi. Yetki controller seviyesinde: yeni eklenen bir uç yanlışlıkla açık kalmaz.</summary>
[ApiController]
[Route("api/admin/products")]
[Authorize(Roles = "Admin")]
public class AdminProductsController : ControllerBase
{
    private readonly ProductService _service;
    public AdminProductsController(ProductService service) => _service = service;

    /// <summary>Satışta olmayanlar dahil tüm ürünler.</summary>
    [HttpGet]
    public Task<List<AdminProductDto>> GetAll(CancellationToken ct) => _service.GetAllForAdminAsync(ct);

    [HttpGet("{id:int}")]
    public Task<AdminProductDto> GetById(int id, CancellationToken ct) => _service.GetForAdminAsync(id, ct);

    /// <summary>
    /// Ürünü günceller. "version" alanı, ürünü okurken gelen değerdir; ürün bu arada değiştiyse 409 döner.
    /// </summary>
    [HttpPut("{id:int}")]
    [ProducesResponseType(typeof(AdminProductDto), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status409Conflict)]
    public Task<AdminProductDto> Update(int id, UpdateProductRequest request, CancellationToken ct) =>
        _service.UpdateAsync(id, request, ct);

    /// <summary>Ürün görselini yükler veya değiştirir (PNG, JPEG, WebP; en fazla 2 MB).</summary>
    [HttpPost("{id:int}/image")]
    [RequestSizeLimit(ProductService.MaxImageBytes + 64 * 1024)] // + multipart başlıkları
    public async Task<AdminProductDto> UploadImage(int id, IFormFile file, CancellationToken ct)
    {
        using var buffer = new MemoryStream();
        await file.CopyToAsync(buffer, ct);
        return await _service.SetImageAsync(id, buffer.ToArray(), ct);
    }
}
