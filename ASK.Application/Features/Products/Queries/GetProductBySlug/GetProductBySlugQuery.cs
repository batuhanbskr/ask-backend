using ASK.Application.Common.Exceptions;
using ASK.Application.Common.Interfaces;
using ASK.Application.DTOs.Product;
using ASK.Application.Features.Products.Queries.GetProducts;
using ASK.Domain.Entities;
using ASK.Domain.Interfaces;
using MediatR;

namespace ASK.Application.Features.Products.Queries.GetProductBySlug;

public record GetProductBySlugQuery(string Slug) : IRequest<ProductDto>;

public class GetProductBySlugQueryHandler(IUnitOfWork unitOfWork, ICurrentUserService currentUser)
    : IRequestHandler<GetProductBySlugQuery, ProductDto>
{
    public async Task<ProductDto> Handle(GetProductBySlugQuery request, CancellationToken cancellationToken)
    {
        var product = await unitOfWork.Products.GetBySlugAsync(request.Slug, cancellationToken)
            ?? throw new NotFoundException(nameof(Product), request.Slug);

        decimal globalDiscountRate = 0;
        IEnumerable<UserCategoryDiscount>? categoryDiscounts = null;
        if (currentUser.IsAuthenticated && currentUser.UserId.HasValue)
        {
            var user = await unitOfWork.Users.GetByIdAsync(currentUser.UserId.Value, cancellationToken);
            if (user != null)
            {
                globalDiscountRate = user.GlobalDiscountRate;
                categoryDiscounts = user.CategoryDiscounts;
            }
        }

        var rate = GetProductsQueryHandler.ResolveDiscountRate(product, globalDiscountRate, categoryDiscounts);
        return GetProductsQueryHandler.MapToDto(product, rate);
    }
}
