using Microsoft.AspNetCore.Mvc;
using Perfiumes.Api.Models;
using Perfiumes.Api.Services;

namespace Perfiumes.Api.Controllers;

[ApiController]
[Route("api/products")]
public sealed class ProductsController(ProductRepository products, AdminAuthService auth) : ControllerBase
{
    [HttpGet]
    public async Task<IResult> GetAll() => Results.Ok(await products.GetAllAsync());

    [HttpGet("{id:int}")]
    public async Task<IResult> GetById(int id)
    {
        var product = await products.GetByIdAsync(id);
        return product is null ? Results.NotFound() : Results.Ok(product);
    }

    [HttpGet("{id:int}/image")]
    public async Task<IResult> GetImage(int id)
    {
        var image = await products.GetImageAsync(id);
        return image is null ? Results.NotFound() : Results.File(image.Value.Data, image.Value.ContentType);
    }

    [HttpPost]
    public async Task<IResult> Create(
        [FromForm] ProductCreateRequest request,
        [FromForm] IFormFile? imageFile)
    {
        if (!auth.IsAuthorized(HttpContext))
        {
            return Results.Unauthorized();
        }
        if (request.StockQuantity < 0)
        {
            return Results.BadRequest(new { message = "Stock quantity cannot be negative." });
        }

        var upload = await ReadImageAsync(imageFile, required: true);
        if (upload.Error is not null)
        {
            return upload.Error;
        }

        var product = await products.CreateAsync(request, upload.Data!, upload.ContentType!);
        return Results.Created($"/api/products/{product.Id}", product);
    }

    [HttpPut("{id:int}")]
    public async Task<IResult> Update(
        int id,
        [FromForm] ProductUpdateRequest request,
        [FromForm] IFormFile? imageFile)
    {
        if (!auth.IsAuthorized(HttpContext))
        {
            return Results.Unauthorized();
        }
        if (request.StockQuantity < 0)
        {
            return Results.BadRequest(new { message = "Stock quantity cannot be negative." });
        }

        var upload = await ReadImageAsync(imageFile, required: false);
        if (upload.Error is not null)
        {
            return upload.Error;
        }

        var product = await products.UpdateAsync(id, request, upload.Data, upload.ContentType);
        return product is null ? Results.NotFound() : Results.Ok(product);
    }

    [HttpDelete("{id:int}")]
    public async Task<IResult> Delete(int id)
    {
        if (!auth.IsAuthorized(HttpContext))
        {
            return Results.Unauthorized();
        }

        return await products.DeleteAsync(id) ? Results.NoContent() : Results.NotFound();
    }

    private static async Task<(byte[]? Data, string? ContentType, IResult? Error)> ReadImageAsync(
        IFormFile? imageFile,
        bool required)
    {
        if (imageFile is null || imageFile.Length == 0)
        {
            return required
                ? (null, null, Results.BadRequest(new { message = "A product image is required." }))
                : (null, null, null);
        }

        const int maxImageSizeBytes = 5 * 1024 * 1024;
        if (imageFile.Length > maxImageSizeBytes)
        {
            return (null, null, Results.BadRequest(new { message = "Product images cannot exceed 5 MB." }));
        }

        var contentType = imageFile.ContentType.ToLowerInvariant();
        if (contentType is not ("image/jpeg" or "image/png" or "image/webp" or "image/gif"))
        {
            return (null, null, Results.BadRequest(new { message = "Upload a JPG, PNG, WebP, or GIF image." }));
        }

        await using var stream = imageFile.OpenReadStream();
        using var buffer = new MemoryStream((int)imageFile.Length);
        await stream.CopyToAsync(buffer);
        var data = buffer.ToArray();
        if (!MatchesImageSignature(data, contentType))
        {
            return (null, null, Results.BadRequest(new { message = "The uploaded file is not a valid image." }));
        }

        return (data, contentType, null);
    }

    private static bool MatchesImageSignature(byte[] data, string contentType)
    {
        return contentType switch
        {
            "image/jpeg" => data.Length >= 3 && data[0] == 0xFF && data[1] == 0xD8 && data[2] == 0xFF,
            "image/png" => data.AsSpan().StartsWith(new byte[] { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A }),
            "image/webp" => data.Length >= 12
                && data.AsSpan(0, 4).SequenceEqual("RIFF"u8)
                && data.AsSpan(8, 4).SequenceEqual("WEBP"u8),
            "image/gif" => data.Length >= 6
                && (data.AsSpan(0, 6).SequenceEqual("GIF87a"u8) || data.AsSpan(0, 6).SequenceEqual("GIF89a"u8)),
            _ => false
        };
    }
}
