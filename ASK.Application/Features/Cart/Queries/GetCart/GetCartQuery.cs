using ASK.Application.DTOs.Cart;
using ASK.Application.Features.Products.Queries.GetProducts;
using ASK.Domain.Entities;
using ASK.Domain.Interfaces;
using MediatR;

namespace ASK.Application.Features.Cart.Queries.GetCart;

public record GetCartQuery(int UserId) : IRequest<CartDto>;

public class GetCartQueryHandler(IUnitOfWork unitOfWork)
    : IRequestHandler<GetCartQuery, CartDto>
{
    public async Task<CartDto> Handle(GetCartQuery request, CancellationToken cancellationToken)
    {
        var cart = await unitOfWork.Carts.GetByUserIdWithItemsAsync(request.UserId, cancellationToken);

        if (cart is null)
        {
            // Sepet yoksa oluştur
            cart = new Domain.Entities.Cart { UserId = request.UserId };
            await unitOfWork.Carts.AddAsync(cart, cancellationToken);
            await unitOfWork.SaveChangesAsync(cancellationToken);
        }

        return MapToDto(cart);
    }

    internal static CartDto MapToDto(Domain.Entities.Cart cart)
    {
        var globalDiscountRate = cart.User?.GlobalDiscountRate ?? 0;
        var categoryDiscounts = cart.User?.CategoryDiscounts;

        var items = cart.CartItems.Select(ci => {
            var isVariant = ci.ProductVariant != null;
            var price = isVariant ? ci.ProductVariant!.Price : (ci.Product?.Price ?? 0);
            var discountedPrice = isVariant ? ci.ProductVariant!.DiscountedPrice : (ci.Product?.DiscountedPrice ?? 0);
            var code = isVariant ? ci.ProductVariant!.Code : (ci.Product?.Code ?? string.Empty);
            var variantValue = isVariant ? ci.ProductVariant!.VariantValue : null;
            var name = ci.Product?.Name ?? string.Empty;
            var currency = isVariant ? ci.ProductVariant!.Currency : (ci.Product?.Currency ?? "USD");
            var taxRate = isVariant ? ci.ProductVariant!.TaxRate : (ci.Product?.TaxRate ?? 20);

            if (discountedPrice <= 0 || discountedPrice > price)
            {
                discountedPrice = price;
            }

            var effectiveDiscountRate = GetProductsQueryHandler.ResolveDiscountRate(
                ci.Product, globalDiscountRate, categoryDiscounts);

            if (effectiveDiscountRate > 0)
            {
                discountedPrice = discountedPrice * (1 - effectiveDiscountRate / 100);
            }

            return new CartItemDto(
                ci.Id,
                ci.ProductId,
                ci.ProductVariantId,
                name,
                code,
                variantValue,
                ci.Product?.ImageUrl,
                price,
                discountedPrice,
                ci.Quantity,
                discountedPrice * ci.Quantity,
                currency,
                taxRate
            );
        }).ToList();

        return new CartDto(
            cart.Id,
            items,
            items.Sum(i => i.LineTotal),
            items.Sum(i => i.Quantity)
        );
    }
}
