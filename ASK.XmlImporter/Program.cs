using ASK.Infrastructure.Persistence;
using ASK.XmlImporter.Services;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

// ─── Konfigürasyon ────────────────────────────────────────────────────────────
var config = new ConfigurationBuilder()
    .SetBasePath(AppContext.BaseDirectory)
    .AddJsonFile("appsettings.json", optional: false)
    .Build();

var connectionString = config.GetConnectionString("DefaultConnection")
    ?? "Server=localhost;Port=3306;Database=askteknikhir_b2bdb;User=askteknikhir_admin;Password=ASK_b2badmin2026.;CharSet=utf8mb4;";

var candidateStrings = new[]
{
    connectionString,
    "Server=localhost;Port=3306;Database=ask_ecommerce;User=root;Password=admin;CharSet=utf8mb4;",
    "Server=localhost;Port=3306;Database=ask_ecommerce;User=root;Password=;CharSet=utf8mb4;",
    "Server=localhost;Port=3306;Database=ask_ecommerce;User=root;Password=root;CharSet=utf8mb4;",
    "Server=localhost;Port=3306;Database=askteknikhir_b2bdb;User=root;Password=admin;CharSet=utf8mb4;",
    "Server=localhost;Port=3306;Database=askteknikhir_b2bdb;User=root;Password=;CharSet=utf8mb4;",
    "Server=localhost;Port=3306;Database=askteknikhir_b2bdb;User=root;Password=root;CharSet=utf8mb4;",
    "Server=127.0.0.1;Port=3306;Database=ask_ecommerce;User=root;Password=admin;CharSet=utf8mb4;"
};

string? activeConnStr = null;
foreach (var cs in candidateStrings)
{
    try
    {
        var builder = new DbContextOptionsBuilder<AppDbContext>();
        builder.UseMySql(cs, new MySqlServerVersion(new Version(8, 0, 35)));
        using var testDb = new AppDbContext(builder.Options);
        if (await testDb.Database.CanConnectAsync())
        {
            activeConnStr = cs;
            Console.WriteLine($"[BAĞLANTI BAŞARILI] {cs}");
            break;
        }
    }
    catch
    {
        // Try next
    }
}

if (activeConnStr == null)
{
    Console.WriteLine("[UYARI] Aday bağlantılarla bağlanılamadı, varsayılan deneniyor: " + connectionString);
    activeConnStr = connectionString;
}

var eryazXmlUrl = config["XmlImport:EryazUrl"]
    ?? "https://share.eryaz.net/api/Integration/getdataurlxml?CompanyKey=WcK30NVw2xc2&FunctionName=GetList_Product_XML&UserName=mitacan_11908&Password=evjDnsxkfbpV&Tag=products";
var excelPath = @"C:\Users\User\Desktop\BATUHAN\ASK\retta_urunler (1).xlsx";
var templatePath = @"C:\Users\User\Desktop\BATUHAN\ASK\ASK_Urun_Yukleme_Sablonu.xlsx";
var runRettaReset = args.Any(a => a.Equals("--retta-reset", StringComparison.OrdinalIgnoreCase));

// ─── Bağımlılık enjeksiyonu ───────────────────────────────────────────────────
var services = new ServiceCollection();

services.AddDbContext<AppDbContext>(opt =>
    opt.UseMySql(activeConnStr, new MySqlServerVersion(new Version(8, 0, 35))));

services.AddTransient<ExcelProductImporter>();
services.AddTransient<EryazXmlImporter>();

var provider = services.BuildServiceProvider();

// ─── Çalıştır ─────────────────────────────────────────────────────────────────
Console.WriteLine("=== ASK XML & Excel Ürün Aktarıcı (Parent - Varyant Mimarisi) ===");
Console.WriteLine(runRettaReset
    ? $"Mod : Retta Excel Sıfırdan Aktarım ({excelPath})"
    : $"Mod : Eryaz XML Canlı Aktarım (Stok=100, VaryasyonID Gruplama)");
Console.WriteLine();

try
{
    var db = provider.GetRequiredService<AppDbContext>();

    Console.WriteLine("Veritabanı tabloları hazırlanıyor...");

    try
    {
        await db.Database.ExecuteSqlRawAsync(@"
            ALTER TABLE `Products` ADD COLUMN `HasVariants` tinyint(1) NOT NULL DEFAULT 0;
        ");
    } catch { }

    try
    {
        await db.Database.ExecuteSqlRawAsync(@"
            CREATE TABLE IF NOT EXISTS `ProductVariants` (
              `Id` int NOT NULL AUTO_INCREMENT,
              `ProductId` int NOT NULL,
              `Code` varchar(100) NOT NULL,
              `IntegrationCode` varchar(200) NULL,
              `Barcode` varchar(100) NULL,
              `VariantName` varchar(100) NOT NULL,
              `VariantValue` varchar(200) NOT NULL,
              `Price` decimal(18,4) NOT NULL,
              `DiscountedPrice` decimal(18,4) NOT NULL,
              `Discount` decimal(5,2) NOT NULL DEFAULT 0,
              `TaxRate` decimal(5,2) NOT NULL DEFAULT 20,
              `Stock` int NOT NULL DEFAULT 100,
              `Currency` varchar(10) NOT NULL DEFAULT 'USD',
              `DisplayOrder` int NOT NULL DEFAULT 0,
              `Status` int NOT NULL DEFAULT 1,
              `CreatedAt` datetime(6) NOT NULL DEFAULT CURRENT_TIMESTAMP(6),
              `UpdatedAt` datetime(6) NOT NULL DEFAULT CURRENT_TIMESTAMP(6),
              PRIMARY KEY (`Id`),
              KEY `IX_ProductVariants_ProductId` (`ProductId`),
              KEY `IX_ProductVariants_Code` (`Code`),
              CONSTRAINT `FK_ProductVariants_Products_ProductId` FOREIGN KEY (`ProductId`) REFERENCES `Products` (`Id`) ON DELETE CASCADE
            ) ENGINE=InnoDB DEFAULT CHARSET=utf8mb4;
        ");
    } catch { }

    try
    {
        await db.Database.ExecuteSqlRawAsync(@"
            ALTER TABLE `CartItems` ADD COLUMN `ProductVariantId` int NULL;
        ");
    } catch { }

    try
    {
        await db.Database.ExecuteSqlRawAsync(@"
            ALTER TABLE `OrderItems` ADD COLUMN `ProductVariantId` int NULL;
        ");
    } catch { }

    try
    {
        await db.Database.ExecuteSqlRawAsync(@"
            ALTER TABLE `OrderItems` ADD COLUMN `ProductCode` varchar(100) NULL;
        ");
    } catch { }

    try
    {
        await db.Database.ExecuteSqlRawAsync(@"
            ALTER TABLE `OrderItems` ADD COLUMN `VariantValue` varchar(200) NULL;
        ");
    } catch { }

    Console.WriteLine("Kullanılmayan eski kolonlar Products tablosundan temizleniyor...");
    try { await db.Database.ExecuteSqlRawAsync("ALTER TABLE `Products` DROP FOREIGN KEY `FK_Products_Products_ParentProductId`;"); } catch { }
    try { await db.Database.ExecuteSqlRawAsync("ALTER TABLE `Products` DROP INDEX `IX_Products_ParentProductId`;"); } catch { }
    try { await db.Database.ExecuteSqlRawAsync("ALTER TABLE `Products` DROP INDEX `IX_Products_IsParent`;"); } catch { }
    try { await db.Database.ExecuteSqlRawAsync("ALTER TABLE `Products` DROP COLUMN `SupplierProductId`;"); } catch { }
    try { await db.Database.ExecuteSqlRawAsync("ALTER TABLE `Products` DROP COLUMN `SupplierLink`;"); } catch { }
    try { await db.Database.ExecuteSqlRawAsync("ALTER TABLE `Products` DROP COLUMN `ParentProductId`;"); } catch { }
    try { await db.Database.ExecuteSqlRawAsync("ALTER TABLE `Products` DROP COLUMN `VariantName`;"); } catch { }
    try { await db.Database.ExecuteSqlRawAsync("ALTER TABLE `Products` DROP COLUMN `VariantValue`;"); } catch { }
    try { await db.Database.ExecuteSqlRawAsync("ALTER TABLE `Products` DROP COLUMN `IsParent`;"); } catch { }
    try { await db.Database.ExecuteSqlRawAsync("ALTER TABLE `Products` DROP COLUMN `DisplayOrder`;"); } catch { }

    Console.WriteLine("Veritabanı şeması hazır.");

    if (runRettaReset)
    {
        var excelImporter = provider.GetRequiredService<ExcelProductImporter>();
        await excelImporter.ImportFromExcelAsync(excelPath);
    }
    else
    {
        var eryazImporter = provider.GetRequiredService<EryazXmlImporter>();
        var res = await eryazImporter.ImportFromUrlOrFileAsync(eryazXmlUrl, fixedStock: 100);
        Console.WriteLine($"\n--- Eryaz XML Aktarım Raporu ---");
        Console.WriteLine($"XML Toplam Aktif Satır : {res.TotalXmlRows}");
        Console.WriteLine($"Varyantlı Ana Ürün     : +{res.ParentProductsAdded} yeni / {res.ParentProductsUpdated} güncellendi");
        Console.WriteLine($"Alt Varyant (SKU)      : {res.VariantsUpserted} adet işlendi (Stok=100)");
        Console.WriteLine($"Tekil Ürün             : +{res.SingleProductsAdded} yeni / {res.SingleProductsUpdated} güncellendi (Stok=100)");
        Console.WriteLine($"Yeni Kategori / Marka  : +{res.CategoriesCreated} kategori / +{res.BrandsCreated} marka");
    }

    // Tüm güncel DB kataloğunu ASK_Urun_Yukleme_Sablonu.xlsx dosyasına yaz
    Console.WriteLine($"\n[EXCEL] Tüm katalog (Retta + Eryaz XML) '{templatePath}' dosyasına aktarılıyor...");
    var allCats = await db.Categories.AsNoTracking().ToDictionaryAsync(c => c.Id);
    var allDbProducts = await db.Products
        .Include(p => p.Brand)
        .Include(p => p.Category)
        .Include(p => p.Variants.OrderBy(v => v.DisplayOrder))
        .AsNoTracking()
        .OrderBy(p => p.Brand.Name)
        .ThenBy(p => p.Name)
        .ToListAsync();

    var excelRows = new List<ExcelCatalogRow>(allDbProducts.Count * 4);
    foreach (var p in allDbProducts)
    {
        string anaKat = p.Category?.Name ?? "Genel Hırdavat";
        string altKat = "";
        if (p.Category?.ParentCategoryId is int pid && allCats.TryGetValue(pid, out var parentCat))
        {
            anaKat = parentCat.Name;
            altKat = p.Category.Name;
        }
        var brandName = p.Brand?.Name ?? "";

        if (p.HasVariants && p.Variants.Count > 0)
        {
            foreach (var v in p.Variants.OrderBy(x => x.DisplayOrder))
            {
                excelRows.Add(new ExcelCatalogRow(
                    p.Name,
                    v.Code,
                    v.VariantValue,
                    anaKat,
                    altKat,
                    brandName,
                    v.Price,
                    v.TaxRate,
                    v.Currency,
                    v.Stock,
                    v.Barcode ?? "",
                    p.ImageUrl ?? "",
                    p.ShortDescription ?? ""
                ));
            }
        }
        else
        {
            excelRows.Add(new ExcelCatalogRow(
                p.Name,
                p.Code,
                "",
                anaKat,
                altKat,
                brandName,
                p.Price,
                p.TaxRate,
                p.Currency,
                p.Stock,
                p.Barcode ?? "",
                p.ImageUrl ?? "",
                p.ShortDescription ?? ""
            ));
        }
    }

    ExcelTemplateGenerator.ExportCatalog(templatePath, excelRows);
    Console.WriteLine($"[EXCEL] {excelRows.Count} adet satır başarıyla '{templatePath}' dosyasına yazıldı!");

    var totalProducts = await db.Products.CountAsync();
    var variantProducts = await db.Products.Where(p => p.HasVariants).CountAsync();
    var singleProducts = await db.Products.Where(p => !p.HasVariants).CountAsync();
    var totalVariants = await db.ProductVariants.CountAsync();
    var categories = await db.Categories.CountAsync();
    var brands = await db.Brands.CountAsync();

    Console.WriteLine($"\n==========================================");
    Console.WriteLine($"      YENİ VERİTABANI MİMARİSİ ÖZETİ      ");
    Console.WriteLine($"==========================================");
    Console.WriteLine($"Products Tablosu (Katalog Ürünleri) : {totalProducts} adet");
    Console.WriteLine($"  - Çoklu Ölçülü (Varyantlı) Ürünler : {variantProducts} adet");
    Console.WriteLine($"  - Tekil (Standart) Ürünler         : {singleProducts} adet");
    Console.WriteLine($"ProductVariants Tablosu (Alt Ölçüler): {totalVariants} adet");
    Console.WriteLine($"Toplam Satılabilir Tekil SKU Adedi  : {singleProducts + totalVariants} adet");
    Console.WriteLine($"Kategori Sayısı                     : {categories}");
    Console.WriteLine($"Marka Sayısı                        : {brands}");
    Console.WriteLine($"==========================================");

    var sampleParent = await db.Products
        .Include(p => p.Variants)
        .Include(p => p.Category)
        .Include(p => p.Brand)
        .FirstOrDefaultAsync(p => p.HasVariants && p.Variants.Count > 3);

    if (sampleParent != null)
    {
        Console.WriteLine($"\n--- Örnek Varyantlı Ana Ürün (Products Tablosu) ---");
        Console.WriteLine($"ID       : {sampleParent.Id}");
        Console.WriteLine($"Ürün Adı : {sampleParent.Name}");
        Console.WriteLine($"Slug     : {sampleParent.Slug}");
        Console.WriteLine($"Kategori : {sampleParent.Category?.Name}");
        Console.WriteLine($"Fiyat    : {sampleParent.Price:N2} {sampleParent.Currency} (KDV: %{sampleParent.TaxRate})");
        Console.WriteLine($"Toplam Stok: {sampleParent.Stock}");
        Console.WriteLine($"\n--- Bağlı Alt Varyantlar (ProductVariants Tablosu) ---");
        foreach (var v in sampleParent.Variants.OrderBy(v => v.DisplayOrder).Take(6))
        {
            Console.WriteLine($"  [ID: {v.Id}] SKU: {v.Code} | Ölçü: {v.VariantValue} | Fiyat: {v.Price:N2} {v.Currency} | Stok: {v.Stock}");
        }
    }
}
catch (Exception ex)
{
    Console.ForegroundColor = ConsoleColor.Red;
    var current = ex;
    while (current is not null)
    {
        Console.WriteLine($"\n[HATA] {current.GetType().Name}: {current.Message}");
        current = current.InnerException;
    }
    Console.ResetColor();
    return 1;
}

Console.WriteLine("\nTüm ürünler ve varyantlar başarıyla veritabanına aktarıldı!");
return 0;
