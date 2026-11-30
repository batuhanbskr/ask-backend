using System.Text.Json;
using ASK.Application.Common.Interfaces;
using ASK.Application.Common.Models;
using ASK.Application.DTOs.Product;
using ASK.Domain.Interfaces;
using MediatR;

namespace ASK.Application.Features.Products.Queries.GetProducts;

public record GetProductsQuery(
    int? CategoryId,
    int? BrandId,
    bool? IsNew,
    bool? IsFeatured,
    bool? IsDealOfTheDay,
    bool? InStockOnly,
    string? Search,
    int Page = 1,
    int Limit = 12,
    bool ActiveOnly = true,
    bool SkipUserDiscounts = false
) : IRequest<PaginatedResponse<ProductDto>>;

public class GetProductsQueryHandler(IUnitOfWork unitOfWork, ICurrentUserService currentUser)
    : IRequestHandler<GetProductsQuery, PaginatedResponse<ProductDto>>
{
    public async Task<PaginatedResponse<ProductDto>> Handle(
        GetProductsQuery request, CancellationToken cancellationToken)
    {
        var (items, total) = await unitOfWork.Products.GetPagedAsync(
            request.CategoryId, request.BrandId, request.IsNew, request.IsFeatured, request.IsDealOfTheDay, request.InStockOnly,
            request.Search, request.Page, request.Limit, request.ActiveOnly, cancellationToken);

        List<Domain.Entities.UserCategoryDiscount> categoryDiscounts = [];
        decimal globalDiscountRate = 0;

        if (!request.SkipUserDiscounts && currentUser.IsAuthenticated && currentUser.UserId.HasValue)
        {
            var user = await unitOfWork.Users.GetByIdAsync(currentUser.UserId.Value, cancellationToken);
            if (user != null)
            {
                globalDiscountRate = user.GlobalDiscountRate;
                categoryDiscounts = user.CategoryDiscounts?.ToList() ?? [];
            }
        }

        var dtos = items.Select(p =>
        {
            var rate = ResolveDiscountRate(p, globalDiscountRate, categoryDiscounts);
            return MapToDto(p, rate);
        }).ToList();

        return PaginatedResponse<ProductDto>.Ok(dtos, total, request.Page, request.Limit);
    }

    internal static decimal ResolveDiscountRate(
        Domain.Entities.Product? product,
        decimal globalDiscountRate,
        IEnumerable<Domain.Entities.UserCategoryDiscount>? categoryDiscounts)
    {
        if (product is null || categoryDiscounts is null)
            return globalDiscountRate;

        var discounts = categoryDiscounts as ICollection<Domain.Entities.UserCategoryDiscount>
            ?? categoryDiscounts.ToList();

        var catDisc = discounts.FirstOrDefault(cd => cd.CategoryId == product.CategoryId);
        if (catDisc is not null && catDisc.DiscountRate > 0)
            return catDisc.DiscountRate;

        if (product.Category?.ParentCategoryId is int parentCategoryId)
        {
            var parentDisc = discounts.FirstOrDefault(cd => cd.CategoryId == parentCategoryId);
            if (parentDisc is not null && parentDisc.DiscountRate > 0)
                return parentDisc.DiscountRate;
        }

        return globalDiscountRate;
    }

    internal static ProductDto MapToDto(Domain.Entities.Product p) => MapToDto(p, 0);

    internal static ProductDto MapToDto(Domain.Entities.Product p, decimal globalDiscountRate)
    {
        var price = p.Price;
        var discountedPrice = p.DiscountedPrice;

        var hasVariants = p.Variants != null && p.Variants.Any(v => v.Status == 1);
        List<ProductVariantDto>? variantDtos = null;

        if (hasVariants)
        {
            variantDtos = p.Variants!
                .Where(v => v.Status == 1)
                .OrderBy(v => v.DisplayOrder)
                .Select(v => {
                    var vPrice = v.Price;
                    var vDiscPrice = v.DiscountedPrice <= 0 || v.DiscountedPrice > vPrice ? vPrice : v.DiscountedPrice;
                    if (globalDiscountRate > 0)
                    {
                        vDiscPrice = vDiscPrice * (1 - globalDiscountRate / 100);
                    }
                    decimal vDisc = vPrice > 0 ? Math.Round((1 - (vDiscPrice / vPrice)) * 100, 2) : 0;

                    return new ProductVariantDto(
                        v.Id, v.ProductId, v.Code, v.IntegrationCode, v.Barcode,
                        v.VariantName, v.VariantValue, v.Stock, vPrice, vDiscPrice,
                        vDisc, v.TaxRate, v.Currency, v.Status, v.DisplayOrder
                    );
                })
                .ToList();

            if (variantDtos.Count > 0)
            {
                price = variantDtos.Min(v => v.Price);
                discountedPrice = variantDtos.Min(v => v.DiscountedPrice);
            }
        }
        else
        {
            if (discountedPrice <= 0 || discountedPrice > price)
            {
                discountedPrice = price;
            }

            if (globalDiscountRate > 0)
            {
                discountedPrice = discountedPrice * (1 - globalDiscountRate / 100);
            }
        }

        decimal discount = 0;
        if (price > 0 && discountedPrice < price)
        {
            discount = Math.Round((1 - (discountedPrice / price)) * 100, 2);
        }

        int totalStock = hasVariants && variantDtos != null && variantDtos.Count > 0
            ? variantDtos.Sum(v => v.Stock)
            : p.Stock;

        return new(
            p.Id, p.Name, p.Slug, p.Code, p.IntegrationCode, p.Barcode,
            p.ShortDescription, p.Description, p.ImageUrl,
            JsonSerializer.Deserialize<List<string>>(p.FeaturesJson) ?? [],
            JsonSerializer.Deserialize<Dictionary<string, string>>(p.SpecificationsJson) ?? [],
            totalStock, price, discountedPrice, discount, p.TaxRate, p.Currency,
            p.IsNew, p.IsFeatured, p.IsDealOfTheDay, p.Status,
            p.CategoryId, p.Category?.Name ?? string.Empty,
            p.BrandId, p.Brand?.Name ?? string.Empty,
            hasVariants,
            variantDtos
        );
    }
}
