namespace ASK.Application.DTOs.Cart;

public record CartItemDto(
    int Id,
    int ProductId,
    int? ProductVariantId,
    string ProductName,
    string? ProductCode,
    string? VariantValue,
    string? ProductImageUrl,
    decimal UnitPrice,
    decimal DiscountedPrice,
    int Quantity,
    decimal LineTotal,
    string Currency = "USD",
    decimal TaxRate = 20
);

public record CartDto(
    int Id,
    List<CartItemDto> Items,
    decimal SubTotal,
    int TotalItems
);

public record AddToCartDto(
    int ProductId,
    int? ProductVariantId,
    int Quantity
);

public record UpdateCartItemDto(
    int Quantity
);
