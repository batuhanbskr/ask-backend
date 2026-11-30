namespace ASK.Domain.Entities;

/// <summary>
/// Ürün Alt Varyantı (Ölçü / Boyut) Entity'si.
/// Bir ana ürüne (Product) ait satın alınabilir alt ölçü ve boyutları temsil eder.
/// </summary>
public class ProductVariant : BaseEntity
{
    /// <summary>Bağlı olduğu ana ürün ID'si (FK -> Products.Id).</summary>
    public int ProductId { get; set; }

    /// <summary>Varyant tekil SKU / Ürün Kodu (örn: RAA0607, MASPOT644).</summary>
    public string Code { get; set; } = string.Empty;

    /// <summary>Entegrasyon kodu.</summary>
    public string? IntegrationCode { get; set; }

    /// <summary>Barkod numarası.</summary>
    public string? Barcode { get; set; }

    /// <summary>Varyant özelliği tipi (örn: "Ölçü", "Boyut", "Ø x L").</summary>
    public string VariantName { get; set; } = "Ölçü";

    /// <summary>Varyant değeri (örn: "6 X 7 MM", "8 X 9 MM", "6.5 x 44mm").</summary>
    public string VariantValue { get; set; } = string.Empty;

    /// <summary>KDV'siz birim fiyat (Excel'deki deger1).</summary>
    public decimal Price { get; set; }

    /// <summary>İndirimli birim fiyat.</summary>
    public decimal DiscountedPrice { get; set; }

    /// <summary>İndirim oranı (%0-100).</summary>
    public decimal Discount { get; set; }

    /// <summary>KDV oranı (%20.00).</summary>
    public decimal TaxRate { get; set; } = 20;

    /// <summary>Bu varyantın stok adedi.</summary>
    public int Stock { get; set; } = 100;

    /// <summary>Para birimi (USD, TRY, EUR).</summary>
    public string Currency { get; set; } = "USD";

    /// <summary>Tablodaki sıralama sırası (1, 2, 3...).</summary>
    public int DisplayOrder { get; set; }

    /// <summary>1=Aktif, 0=Pasif.</summary>
    public int Status { get; set; } = 1;

    // --- Navigation Properties ---
    public Product Product { get; set; } = null!;
    public ICollection<CartItem> CartItems { get; set; } = [];
    public ICollection<OrderItem> OrderItems { get; set; } = [];
}
