namespace ASK.Domain.Entities;

/// <summary>
/// Sepet içindeki ürün kalemlerini temsil eder.
/// Hem tekil ürünleri hem de ürün alt varyantlarını destekler.
/// </summary>
public class CartItem : BaseEntity
{
    public int CartId { get; set; }
    public int ProductId { get; set; }

    /// <summary>Eğer varyant seçildiyse ilgili varyant ID'si (FK -> ProductVariants.Id).</summary>
    public int? ProductVariantId { get; set; }

    public int Quantity { get; set; }

    // --- Navigation Properties ---
    public Cart Cart { get; set; } = null!;
    public Product Product { get; set; } = null!;
    public ProductVariant? ProductVariant { get; set; }
}
