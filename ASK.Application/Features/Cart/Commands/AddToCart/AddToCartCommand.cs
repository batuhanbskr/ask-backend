using ASK.Application.Common.Exceptions;
using ASK.Application.DTOs.Cart;
using ASK.Application.Features.Cart.Queries.GetCart;
using ASK.Domain.Entities;
using ASK.Domain.Interfaces;
using FluentValidation;
using MediatR;
using AppValidationException = ASK.Application.Common.Exceptions.ValidationException;
using DomainCart = ASK.Domain.Entities.Cart;

namespace ASK.Application.Features.Cart.Commands.AddToCart;

public record AddToCartCommand(int UserId, int ProductId, int? ProductVariantId, int Quantity) : IRequest<CartDto>;

public class AddToCartCommandHandler(IUnitOfWork unitOfWork)
    : IRequestHandler<AddToCartCommand, CartDto>
{
    public async Task<CartDto> Handle(AddToCartCommand request, CancellationToken cancellationToken)
    {
        var product = await unitOfWork.Products.GetByIdAsync(request.ProductId, cancellationToken)
            ?? throw new NotFoundException(nameof(Product), request.ProductId);

        if (product.Status != 1)
            throw new AppValidationException($"'{product.Name}' ürünü aktif değil.");

        ProductVariant? variant = null;
        var hasActiveVariants = product.HasVariants || product.Variants.Any(v => v.Status == 1);

        if (request.ProductVariantId.HasValue)
        {
            variant = product.Variants.FirstOrDefault(v => v.Id == request.ProductVariantId.Value)
                ?? throw new NotFoundException(nameof(ProductVariant), request.ProductVariantId.Value);

            if (variant.Status != 1)
                throw new AppValidationException($"'{product.Name} ({variant.VariantValue})' varyantı aktif değil.");

            if (variant.Stock < request.Quantity)
                throw new AppValidationException($"'{variant.VariantValue}' için yeterli stok yok. Mevcut: {variant.Stock}");
        }
        else
        {
            if (hasActiveVariants)
                throw new AppValidationException($"'{product.Name}' için lütfen önce bir ölçü/varyant seçiniz.");

            if (product.Stock < request.Quantity)
                throw new AppValidationException($"Yeterli stok yok. Mevcut: {product.Stock}");
        }

        var cart = await unitOfWork.Carts.GetByUserIdWithItemsAsync(request.UserId, cancellationToken);

        if (cart is null)
        {
            cart = new DomainCart { UserId = request.UserId };
            await unitOfWork.Carts.AddAsync(cart, cancellationToken);
            await unitOfWork.SaveChangesAsync(cancellationToken);
            cart = await unitOfWork.Carts.GetByUserIdWithItemsAsync(request.UserId, cancellationToken)!;
        }

        var existingItem = cart!.CartItems.FirstOrDefault(ci =>
            ci.ProductId == request.ProductId &&
            ci.ProductVariantId == request.ProductVariantId);

        if (existingItem is not null)
        {
            var newTotalQty = existingItem.Quantity + request.Quantity;
            var availableStock = variant is not null ? variant.Stock : product.Stock;
            if (newTotalQty > availableStock)
                throw new AppValidationException($"Sepetteki miktar ile birlikte yeterli stok yok. Mevcut stok: {availableStock}");

            existingItem.Quantity = newTotalQty;
            existingItem.UpdatedAt = DateTime.UtcNow;
        }
        else
        {
            cart.CartItems.Add(new CartItem
            {
                CartId = cart.Id,
                ProductId = request.ProductId,
                ProductVariantId = request.ProductVariantId,
                Quantity = request.Quantity
            });
        }

        cart.UpdatedAt = DateTime.UtcNow;
        unitOfWork.Carts.Update(cart);
        await unitOfWork.SaveChangesAsync(cancellationToken);

        cart = await unitOfWork.Carts.GetByUserIdWithItemsAsync(request.UserId, cancellationToken)!;
        return GetCartQueryHandler.MapToDto(cart!);
    }
}

public class AddToCartCommandValidator : AbstractValidator<AddToCartCommand>
{
    public AddToCartCommandValidator()
    {
        RuleFor(x => x.ProductId).GreaterThan(0);
        RuleFor(x => x.Quantity).GreaterThan(0).LessThanOrEqualTo(999);
    }
}
