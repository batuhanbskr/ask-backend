using ASK.Domain.Enums;

namespace ASK.Domain.Entities;

/// <summary>
/// Sipariş kalemlerini temsil eder.
/// Ürün fiyatı, varyantı ve kodu sipariş anında snapshot olarak saklanır.
/// </summary>
public class OrderItem : BaseEntity
{
    public int OrderId { get; set; }
    public int ProductId { get; set; }

    /// <summary>Eğer alt varyantsa ilgili varyant ID'si.</summary>
    public int? ProductVariantId { get; set; }

    public int Quantity { get; set; }

    /// <summary>Sipariş anındaki birim fiyat snapshot'ı.</summary>
    public decimal UnitPrice { get; set; }

    /// <summary>Sipariş anındaki ürün adı snapshot'ı.</summary>
    public string ProductName { get; set; } = string.Empty;

    /// <summary>Sipariş anındaki ürün kodu/SKU snapshot'ı.</summary>
    public string? ProductCode { get; set; }

    /// <summary>Sipariş anındaki ölçü/varyant snapshot'ı (örn: 6 X 7 MM).</summary>
    public string? VariantValue { get; set; }

    /// <summary>Kalem onay/iptal durumu.</summary>
    public OrderItemStatus Status { get; set; } = OrderItemStatus.Approved;

    // --- Navigation Properties ---
    public Order Order { get; set; } = null!;
    public Product Product { get; set; } = null!;
    public ProductVariant? ProductVariant { get; set; }
}
