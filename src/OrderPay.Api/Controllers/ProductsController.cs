using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using OrderPay.Core.Dtos;
using OrderPay.Core.Services;

namespace OrderPay.Api.Controllers;

[ApiController]
[Route("api/products")]
public class ProductsController : ControllerBase
{
    private readonly ProductService _service;
    public ProductsController(ProductService service) => _service = service;

    /// <summary>Satıştaki ürünler (Redis cache'li).</summary>
    [HttpGet]
    public Task<List<ProductDto>> GetAll(CancellationToken ct) => _service.GetActiveAsync(ct);

    [HttpGet("{id:int}")]
    public Task<ProductDto> GetById(int id, CancellationToken ct) => _service.GetByIdAsync(id, ct);

    /// <summary>Yeni ürün ekler (sadece Admin).</summary>
    [HttpPost]
    [Authorize(Roles = "Admin")]
    [ProducesResponseType(typeof(ProductDto), StatusCodes.Status201Created)]
    public async Task<ActionResult<ProductDto>> Create(CreateProductRequest request, CancellationToken ct)
    {
        var product = await _service.CreateAsync(request, ct);
        return CreatedAtAction(nameof(GetById), new { id = product.Id }, product);
    }
}
