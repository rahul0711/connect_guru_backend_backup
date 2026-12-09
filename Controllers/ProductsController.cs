using Connect_Guru.DTOs;
using Connect_Guru.Models;
using Connect_Guru.Repositories;
using Connect_Guru.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Connect_Guru.Controllers
{
    /// <summary>Products shown on the business "Products" tab; managed by the owner from the dashboard.</summary>
    [ApiController]
    public class ProductsController : ControllerBase
    {
        private readonly ProductRepository _products;
        private readonly BusinessRepository _businesses;
        private readonly ImageStorageService _images;
        private readonly ILogger<ProductsController> _logger;

        public ProductsController(ProductRepository products, BusinessRepository businesses,
                                  ImageStorageService images, ILogger<ProductsController> logger)
        {
            _products = products;
            _businesses = businesses;
            _images = images;
            _logger = logger;
        }

        /// <summary>Public: active products of an approved business.</summary>
        [HttpGet("api/businesses/{businessId:int}/products")]
        [AllowAnonymous]
        public async Task<IActionResult> GetForBusiness(int businessId)
        {
            try
            {
                var business = await _businesses.GetBusinessByIdAsync(businessId);
                if (business == null || business.Status != "Approved")
                    return NotFound(ApiResponseDto.Fail("Business not found."));
                var list = await _products.GetForBusinessAsync(businessId, activeOnly: true);
                return Ok(ApiResponseDto<List<ProductDto>>.Ok(list.Select(BusinessDtoComposer.MapProduct).ToList()));
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error fetching products for business {Id}.", businessId);
                return StatusCode(StatusCodes.Status500InternalServerError, ApiResponseDto.Fail("An unexpected error occurred."));
            }
        }

        /// <summary>Owner: all products including inactive ones.</summary>
        [HttpGet("api/businesses/my/products")]
        [Authorize(Roles = "Business")]
        public async Task<IActionResult> GetMine()
        {
            try
            {
                var business = await MyBusinessAsync();
                if (business == null) return NotFound(ApiResponseDto.Fail("You do not have a business registered."));
                var list = await _products.GetForBusinessAsync(business.BusinessId, activeOnly: false);
                return Ok(ApiResponseDto<List<ProductDto>>.Ok(list.Select(BusinessDtoComposer.MapProduct).ToList()));
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error fetching own products.");
                return StatusCode(StatusCodes.Status500InternalServerError, ApiResponseDto.Fail("An unexpected error occurred."));
            }
        }

        [HttpPost("api/businesses/my/products")]
        [Authorize(Roles = "Business")]
        [Consumes("multipart/form-data")]
        public async Task<IActionResult> Create([FromForm] CreateProductRequestDto dto)
        {
            if (!ModelState.IsValid)
                return BadRequest(ApiResponseDto.Fail("Product name is required and price cannot be negative."));

            string? imageUrl = null;
            try
            {
                var business = await MyBusinessAsync();
                if (business == null) return NotFound(ApiResponseDto.Fail("You do not have a business registered."));

                if (dto.Image != null)
                {
                    if (ImageStorageService.Validate(dto.Image) is string err) return BadRequest(ApiResponseDto.Fail(err));
                    imageUrl = await _images.SaveAsync(dto.Image, "products");
                }

                var id = await _products.CreateAsync(new BusinessProduct
                {
                    BusinessId  = business.BusinessId,
                    ProductName = dto.ProductName.Trim(),
                    Description = string.IsNullOrWhiteSpace(dto.Description) ? null : dto.Description.Trim(),
                    Price       = dto.Price,
                    ImageUrl    = imageUrl
                });
                var created = await _products.GetByIdAsync(id);
                return StatusCode(StatusCodes.Status201Created,
                    ApiResponseDto<ProductDto>.Ok(BusinessDtoComposer.MapProduct(created!), "Product added."));
            }
            catch (Exception ex)
            {
                _images.Delete(imageUrl);
                _logger.LogError(ex, "Error creating product.");
                return StatusCode(StatusCodes.Status500InternalServerError, ApiResponseDto.Fail("An unexpected error occurred."));
            }
        }

        [HttpPatch("api/businesses/my/products/{productId:int}")]
        [Authorize(Roles = "Business")]
        [Consumes("multipart/form-data")]
        public async Task<IActionResult> Update(int productId, [FromForm] UpdateProductRequestDto dto)
        {
            if (!ModelState.IsValid)
                return BadRequest(ApiResponseDto.Fail("Invalid data provided."));

            string? newImageUrl = null;
            try
            {
                var business = await MyBusinessAsync();
                if (business == null) return NotFound(ApiResponseDto.Fail("You do not have a business registered."));

                var product = await _products.GetByIdAsync(productId);
                if (product == null || product.BusinessId != business.BusinessId)
                    return NotFound(ApiResponseDto.Fail("Product not found."));

                if (dto.Image != null)
                {
                    if (ImageStorageService.Validate(dto.Image) is string err) return BadRequest(ApiResponseDto.Fail(err));
                    newImageUrl = await _images.SaveAsync(dto.Image, "products");
                }

                var oldImage = product.ImageUrl;
                if (dto.ProductName != null)
                {
                    if (string.IsNullOrWhiteSpace(dto.ProductName)) return BadRequest(ApiResponseDto.Fail("Product name cannot be empty."));
                    product.ProductName = dto.ProductName.Trim();
                }
                if (dto.Description != null) product.Description = string.IsNullOrWhiteSpace(dto.Description) ? null : dto.Description.Trim();
                if (dto.Price.HasValue) product.Price = dto.Price;
                if (dto.IsActive.HasValue) product.IsActive = dto.IsActive.Value;
                if (newImageUrl != null) product.ImageUrl = newImageUrl;
                else if (dto.RemoveImage) product.ImageUrl = null;

                await _products.UpdateAsync(product);
                if (oldImage != null && oldImage != product.ImageUrl) _images.Delete(oldImage);

                return Ok(ApiResponseDto<ProductDto>.Ok(BusinessDtoComposer.MapProduct(product), "Product updated."));
            }
            catch (Exception ex)
            {
                _images.Delete(newImageUrl);
                _logger.LogError(ex, "Error updating product {Id}.", productId);
                return StatusCode(StatusCodes.Status500InternalServerError, ApiResponseDto.Fail("An unexpected error occurred."));
            }
        }

        [HttpDelete("api/businesses/my/products/{productId:int}")]
        [Authorize(Roles = "Business")]
        public async Task<IActionResult> Delete(int productId)
        {
            try
            {
                var business = await MyBusinessAsync();
                if (business == null) return NotFound(ApiResponseDto.Fail("You do not have a business registered."));

                var product = await _products.GetByIdAsync(productId);
                if (product == null || product.BusinessId != business.BusinessId)
                    return NotFound(ApiResponseDto.Fail("Product not found."));

                await _products.DeleteAsync(productId, business.BusinessId);
                _images.Delete(product.ImageUrl);
                return Ok(ApiResponseDto.Ok("Product deleted."));
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error deleting product {Id}.", productId);
                return StatusCode(StatusCodes.Status500InternalServerError, ApiResponseDto.Fail("An unexpected error occurred."));
            }
        }

        private async Task<Business?> MyBusinessAsync()
            => await _businesses.GetBusinessByOwnerIdAsync(User.GetUserIdOrNull()!.Value);
    }
}
