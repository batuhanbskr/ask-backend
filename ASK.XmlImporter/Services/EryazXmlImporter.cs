using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using ASK.Domain.Entities;
using ASK.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace ASK.XmlImporter.Services;

public class EryazRawItem
{
    public string UrunKartiId { get; set; } = string.Empty;
    public string UrunAdi { get; set; } = string.Empty;
    public string Marka { get; set; } = string.Empty;
    public string AnaKategori { get; set; } = "Genel Hırdavat";
    public string? AltKategori { get; set; }
    public string? LeafKategori { get; set; }
    public string? ImageUrl { get; set; }
    public string VaryasyonId { get; set; } = string.Empty;
    public string StokKodu { get; set; } = string.Empty;
    public string? Barkod { get; set; }
    public decimal KdvsizFiyat { get; set; }
    public decimal KdvOrani { get; set; } = 20m;
    public string ParaBirimi { get; set; } = "USD";
    public decimal Desi { get; set; }
    public string? OnYazi { get; set; }
    public string? Aciklama { get; set; }
}

public record EryazImportResult(
    int TotalXmlRows,
    int ParentProductsAdded,
    int ParentProductsUpdated,
    int VariantsUpserted,
    int SingleProductsAdded,
    int SingleProductsUpdated,
    int CategoriesCreated,
    int BrandsCreated
);

public class EryazXmlImporter(AppDbContext db)
{
    private static readonly HttpClient Http = new()
    {
        Timeout = TimeSpan.FromMinutes(3)
    };

    public async Task<EryazImportResult> ImportFromUrlOrFileAsync(
        string sourceUrlOrPath,
        int fixedStock = 100,
        CancellationToken ct = default)
    {
        Console.WriteLine($"[1/5] XML kaynağı okunuyor: {sourceUrlOrPath}");
        string xmlContent;
        if (sourceUrlOrPath.StartsWith("http://", StringComparison.OrdinalIgnoreCase) ||
            sourceUrlOrPath.StartsWith("https://", StringComparison.OrdinalIgnoreCase))
        {
            xmlContent = await Http.GetStringAsync(sourceUrlOrPath, ct);
        }
        else
        {
            xmlContent = await File.ReadAllTextAsync(sourceUrlOrPath, ct);
        }

        Console.WriteLine($"      XML boyutu: {xmlContent.Length / 1024.0 / 1024.0:N2} MB");

        Console.WriteLine("[2/5] XML ürünleri ayrıştırılıyor...");
        var rawItems = ParseXml(xmlContent);
        Console.WriteLine($"      Aktif ürün satırı: {rawItems.Count}");

        Console.WriteLine("[3/5] Kategoriler ve Markalar senkronize ediliyor (mevcut veriler korunuyor)...");
        var (categoryMap, brandMap, catsCreated, brandsCreated) = await EnsureCategoriesAndBrandsAsync(rawItems, ct);
        Console.WriteLine($"      Yeni kategori: {catsCreated}, Yeni marka: {brandsCreated}");

        Console.WriteLine("[4/5] VaryasyonID'ye göre gruplanıyor ve veritabanına aktarılıyor...");
        var (pAdded, pUpdated, vUpserted, sAdded, sUpdated) =
            await UpsertProductsAndVariantsAsync(rawItems, categoryMap, brandMap, fixedStock, ct);

        Console.WriteLine("[5/5] Eryaz XML aktarımı tamamlandı!");
        return new EryazImportResult(
            rawItems.Count, pAdded, pUpdated, vUpserted, sAdded, sUpdated, catsCreated, brandsCreated);
    }

    private static List<EryazRawItem> ParseXml(string xmlContent)
    {
        var doc = XDocument.Parse(xmlContent);
        var list = new List<EryazRawItem>();

        foreach (var urun in doc.Descendants("Urun"))
        {
            var urunAktif = (urun.Element("Aktif")?.Value ?? "").Trim();
            if (!urunAktif.Equals("Evet", StringComparison.OrdinalIgnoreCase) && urunAktif != "1")
                continue;

            var secenek = urun.Element("UrunSecenek")?.Element("Secenek");
            if (secenek == null) continue;

            var secAktif = (secenek.Element("Aktif")?.Value ?? "").Trim();
            if (!secAktif.Equals("Evet", StringComparison.OrdinalIgnoreCase) && secAktif != "1")
                continue;

            var kartId = (urun.Element("UrunKartiID")?.Value ?? "").Trim();
            var rawAdi = CollapseSpaces((urun.Element("UrunAdi")?.Value ?? "").Trim());
            var stokKodu = (secenek.Element("StokKodu")?.Value ?? "").Trim();
            if (string.IsNullOrWhiteSpace(stokKodu)) stokKodu = $"ERYAZ-{kartId}";
            if (string.IsNullOrWhiteSpace(rawAdi)) rawAdi = stokKodu;

            var marka = CollapseSpaces((urun.Element("Marka")?.Value ?? "").Trim());
            if (string.IsNullOrWhiteSpace(marka)) marka = "Mitacan";

            var katTree = (urun.Element("KategoriTree")?.Value ?? "").Trim();
            var katFallback = (urun.Element("Kategori")?.Value ?? "").Trim();
            var treeParts = katTree
                .Split('/', StringSplitOptions.RemoveEmptyEntries)
                .Select(p => CollapseSpaces(p.Trim()))
                .Where(p => !string.IsNullOrWhiteSpace(p))
                .ToArray();

            var anaKat = treeParts.Length > 0
                ? treeParts[0]
                : (!string.IsNullOrWhiteSpace(katFallback) ? katFallback : "Genel Hırdavat");
            string? altKat = treeParts.Length >= 2 ? treeParts[1] : null;
            string? leafKat = treeParts.Length >= 3 ? treeParts[^1] : altKat;

            var img = urun.Element("Resimler")?.Elements("Resim")
                .Select(r => (r.Value ?? "").Trim())
                .FirstOrDefault(r => !string.IsNullOrWhiteSpace(r));

            var varId = (secenek.Element("VaryasyonID")?.Value ?? "").Trim();
            if (varId == "0") varId = string.Empty;

            var barkod = (secenek.Element("Barkod")?.Value ?? "").Trim();
            if (string.IsNullOrWhiteSpace(barkod)) barkod = null;

            decimal.TryParse(secenek.Element("SatisFiyati")?.Value?.Trim().Replace(",", "."),
                NumberStyles.Any, CultureInfo.InvariantCulture, out var satisFiyati);
            decimal.TryParse(secenek.Element("KdvOrani")?.Value?.Trim().Replace(",", "."),
                NumberStyles.Any, CultureInfo.InvariantCulture, out var kdvOrani);
            if (kdvOrani <= 0) kdvOrani = 20m;

            var kdvDahilVal = (secenek.Element("KDVDahil")?.Value ?? "").Trim();
            var kdvDahil = kdvDahilVal == "1" || kdvDahilVal.Equals("true", StringComparison.OrdinalIgnoreCase);
            var kdvsizFiyat = kdvDahil
                ? Math.Round(satisFiyati / (1m + kdvOrani / 100m), 4, MidpointRounding.AwayFromZero)
                : Math.Round(satisFiyati, 4, MidpointRounding.AwayFromZero);

            var paraBirimi = (secenek.Element("ParaBirimiKodu")?.Value ?? secenek.Element("ParaBirimi")?.Value ?? "USD").Trim().ToUpperInvariant();
            if (string.IsNullOrWhiteSpace(paraBirimi) || paraBirimi == "TL") paraBirimi = "USD";

            decimal.TryParse(secenek.Element("Desi")?.Value?.Trim().Replace(",", "."),
                NumberStyles.Any, CultureInfo.InvariantCulture, out var desi);

            var onYazi = CollapseSpaces((urun.Element("OnYazi")?.Value ?? "").Trim());
            var aciklama = (urun.Element("Aciklama")?.Value ?? "").Trim();

            list.Add(new EryazRawItem
            {
                UrunKartiId = kartId,
                UrunAdi = rawAdi,
                Marka = marka,
                AnaKategori = anaKat,
                AltKategori = altKat,
                LeafKategori = leafKat,
                ImageUrl = img,
                VaryasyonId = varId,
                StokKodu = stokKodu,
                Barkod = barkod,
                KdvsizFiyat = kdvsizFiyat,
                KdvOrani = kdvOrani,
                ParaBirimi = paraBirimi,
                Desi = desi,
                OnYazi = string.IsNullOrWhiteSpace(onYazi) ? null : onYazi,
                Aciklama = string.IsNullOrWhiteSpace(aciklama) ? null : aciklama
            });
        }

        return list;
    }

    private async Task<(Dictionary<string, int> CategoryMap, Dictionary<string, int> BrandMap, int CatsCreated, int BrandsCreated)>
        EnsureCategoriesAndBrandsAsync(List<EryazRawItem> rawItems, CancellationToken ct)
    {
        var brandMap = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        var existingBrands = await db.Brands.ToListAsync(ct);
        foreach (var b in existingBrands)
            brandMap[b.Name] = b.Id;

        int brandsCreated = 0;
        foreach (var bName in rawItems.Select(i => i.Marka).Distinct(StringComparer.OrdinalIgnoreCase))
        {
            var trimmed = Truncate(bName, 200);
            if (!brandMap.ContainsKey(trimmed))
            {
                db.Brands.Add(new Brand { Name = trimmed, IsActive = true });
                brandsCreated++;
            }
        }
        if (brandsCreated > 0)
        {
            await db.SaveChangesAsync(ct);
            foreach (var b in await db.Brands.ToListAsync(ct))
                brandMap[b.Name] = b.Id;
        }

        // Categories (2-level hierarchy: Main -> Sub)
        var existingCats = await db.Categories.ToListAsync(ct);
        var usedSlugs = new HashSet<string>(existingCats.Select(c => c.Slug), StringComparer.OrdinalIgnoreCase);
        var mainCatMap = new Dictionary<string, Category>(StringComparer.OrdinalIgnoreCase);
        var categoryMap = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);

        foreach (var c in existingCats.Where(c => c.ParentCategoryId == null))
        {
            mainCatMap[c.Name] = c;
            categoryMap[c.Name] = c.Id;
        }

        int catsCreated = 0;
        foreach (var mainName in rawItems.Select(i => i.AnaKategori).Distinct(StringComparer.OrdinalIgnoreCase))
        {
            var trimmed = Truncate(mainName, 200);
            if (!mainCatMap.ContainsKey(trimmed))
            {
                var slug = UniqueSlug(GenerateSlug(trimmed), usedSlugs, 200);
                var cat = new Category
                {
                    Name = trimmed,
                    Slug = slug,
                    Description = $"{trimmed} Ürünleri",
                    IsActive = true,
                    ParentCategoryId = null
                };
                db.Categories.Add(cat);
                mainCatMap[trimmed] = cat;
                catsCreated++;
            }
        }
        if (catsCreated > 0)
        {
            await db.SaveChangesAsync(ct);
            foreach (var kv in mainCatMap)
                categoryMap[kv.Key] = kv.Value.Id;
        }

        // Map existing subcategories
        var existingSubKeyMap = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        var parentIdToName = mainCatMap.ToDictionary(k => k.Value.Id, k => k.Key);
        foreach (var sc in existingCats.Where(c => c.ParentCategoryId != null))
        {
            if (parentIdToName.TryGetValue(sc.ParentCategoryId!.Value, out var pName))
            {
                var key = $"{pName}||{sc.Name}";
                existingSubKeyMap[key] = sc.Id;
                categoryMap[key] = sc.Id;
            }
        }

        int subCreated = 0;
        var distinctSubs = rawItems
            .Where(i => !string.IsNullOrWhiteSpace(i.AltKategori))
            .Select(i => new { Main = Truncate(i.AnaKategori, 200), Sub = Truncate(i.AltKategori!, 200) })
            .Distinct()
            .ToList();

        foreach (var pair in distinctSubs)
        {
            var key = $"{pair.Main}||{pair.Sub}";
            if (!existingSubKeyMap.ContainsKey(key) && categoryMap.TryGetValue(pair.Main, out var parentId))
            {
                var slug = UniqueSlug(GenerateSlug($"{pair.Main}-{pair.Sub}"), usedSlugs, 200);
                db.Categories.Add(new Category
                {
                    Name = pair.Sub,
                    Slug = slug,
                    Description = $"{pair.Main} - {pair.Sub} Ürünleri",
                    IsActive = true,
                    ParentCategoryId = parentId
                });
                existingSubKeyMap[key] = -1; // mark pending
                subCreated++;
            }
        }

        if (subCreated > 0)
        {
            await db.SaveChangesAsync(ct);
            var allCats = await db.Categories.ToListAsync(ct);
            var idToMain = allCats.Where(c => c.ParentCategoryId == null).ToDictionary(c => c.Id, c => c.Name);
            foreach (var c in allCats)
            {
                if (c.ParentCategoryId == null)
                    categoryMap[c.Name] = c.Id;
                else if (idToMain.TryGetValue(c.ParentCategoryId.Value, out var pName))
                    categoryMap[$"{pName}||{c.Name}"] = c.Id;
            }
        }

        return (categoryMap, brandMap, catsCreated + subCreated, brandsCreated);
    }

    private async Task<(int ParentAdded, int ParentUpdated, int VariantsUpserted, int SingleAdded, int SingleUpdated)>
        UpsertProductsAndVariantsAsync(
            List<EryazRawItem> rawItems,
            Dictionary<string, int> categoryMap,
            Dictionary<string, int> brandMap,
            int fixedStock,
            CancellationToken ct)
    {
        var existingProducts = await db.Products.Include(p => p.Variants).ToListAsync(ct);
        var usedSlugs = new HashSet<string>(existingProducts.Select(p => p.Slug), StringComparer.OrdinalIgnoreCase);
        var byIntegrationCode = existingProducts
            .Where(p => !string.IsNullOrWhiteSpace(p.IntegrationCode))
            .GroupBy(p => p.IntegrationCode!, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(g => g.Key, g => g.First(), StringComparer.OrdinalIgnoreCase);

        var varGroups = rawItems
            .Where(i => !string.IsNullOrWhiteSpace(i.VaryasyonId))
            .GroupBy(i => i.VaryasyonId)
            .ToList();

        var standaloneItems = new List<EryazRawItem>();
        standaloneItems.AddRange(rawItems.Where(i => string.IsNullOrWhiteSpace(i.VaryasyonId)));

        var multiVarGroups = new List<(string VarId, List<EryazRawItem> Items)>();
        foreach (var g in varGroups)
        {
            // Deduplicate within group by StokKodu
            var deduped = g.GroupBy(x => x.StokKodu, StringComparer.OrdinalIgnoreCase).Select(x => x.First()).ToList();
            if (deduped.Count > 1)
                multiVarGroups.Add((g.Key, deduped));
            else
                standaloneItems.Add(deduped[0]);
        }

        int parentAdded = 0, parentUpdated = 0, variantsUpserted = 0;
        int singleAdded = 0, singleUpdated = 0;

        int ResolveCategoryId(EryazRawItem item)
        {
            if (!string.IsNullOrWhiteSpace(item.AltKategori) &&
                categoryMap.TryGetValue($"{Truncate(item.AnaKategori, 200)}||{Truncate(item.AltKategori, 200)}", out var subId))
                return subId;
            if (categoryMap.TryGetValue(Truncate(item.AnaKategori, 200), out var mainId))
                return mainId;
            return categoryMap.Values.First();
        }

        int ResolveBrandId(EryazRawItem item) =>
            brandMap.TryGetValue(Truncate(item.Marka, 200), out var bId) ? bId : brandMap.Values.First();

        // 1. Multi-variant groups
        Console.WriteLine($"      Varyantlı ürün grubu: {multiVarGroups.Count} | Tekil ürün: {standaloneItems.Count}");
        int processedGroups = 0;

        foreach (var (varId, items) in multiVarGroups)
        {
            var first = items[0];
            var (parentTitle, variantValues) = ExtractParentAndVariantNames(items);
            var groupImg = items.Select(i => i.ImageUrl).FirstOrDefault(u => !string.IsNullOrWhiteSpace(u));
            var minPrice = items.Min(i => i.KdvsizFiyat);
            var totalStock = items.Count * fixedStock;
            var parentCode = ComputeParentCode(items, varId);
            var integrationKey = $"ERYAZ-VAR-{varId}";
            var catId = ResolveCategoryId(first);
            var brandId = ResolveBrandId(first);

            var specs = new Dictionary<string, string> { ["Marka"] = first.Marka };
            if (!string.IsNullOrWhiteSpace(first.LeafKategori))
                specs["Ürün Grubu"] = first.LeafKategori;
            specs["Varyasyon Grubu"] = varId;

            var shortDesc = Truncate(
                !string.IsNullOrWhiteSpace(first.OnYazi)
                    ? first.OnYazi!
                    : $"{parentTitle} ({first.Marka}) - {items.Count} farklı ölçü/seçenek ile.",
                1000);
            var desc = !string.IsNullOrWhiteSpace(first.Aciklama)
                ? first.Aciklama!
                : $"<p>{System.Net.WebUtility.HtmlEncode(parentTitle)} — {System.Net.WebUtility.HtmlEncode(first.Marka)} marka endüstriyel ürün. Toplam {items.Count} farklı ölçü/varyant seçeneği mevcuttur.</p>";

            if (byIntegrationCode.TryGetValue(integrationKey, out var existing))
            {
                existing.Name = Truncate(parentTitle, 500);
                existing.Code = Truncate(parentCode, 100);
                existing.Barcode = TruncateNullable(first.Barkod, 100);
                existing.ShortDescription = shortDesc;
                existing.Description = desc;
                existing.ImageUrl = TruncateNullable(groupImg, 1000);
                existing.HasVariants = true;
                existing.Price = minPrice;
                existing.DiscountedPrice = minPrice;
                existing.TaxRate = first.KdvOrani;
                existing.Stock = totalStock;
                existing.Currency = first.ParaBirimi;
                existing.Status = 1;
                existing.CategoryId = catId;
                existing.BrandId = brandId;
                existing.SpecificationsJson = JsonSerializer.Serialize(specs);
                existing.UpdatedAt = DateTime.UtcNow;

                var existingVarsByCode = existing.Variants
                    .GroupBy(v => v.Code, StringComparer.OrdinalIgnoreCase)
                    .ToDictionary(g => g.Key, g => g.First(), StringComparer.OrdinalIgnoreCase);

                int order = 1;
                for (int i = 0; i < items.Count; i++)
                {
                    var it = items[i];
                    var vVal = Truncate(variantValues[i], 200);
                    var vCode = Truncate(it.StokKodu, 100);

                    if (existingVarsByCode.TryGetValue(vCode, out var ev))
                    {
                        ev.IntegrationCode = TruncateNullable($"ERYAZ-{it.UrunKartiId}", 200);
                        ev.Barcode = TruncateNullable(it.Barkod, 100);
                        ev.VariantName = "Ölçü";
                        ev.VariantValue = vVal;
                        ev.Price = it.KdvsizFiyat;
                        ev.DiscountedPrice = it.KdvsizFiyat;
                        ev.Discount = 0;
                        ev.TaxRate = it.KdvOrani;
                        ev.Stock = fixedStock;
                        ev.Currency = it.ParaBirimi;
                        ev.DisplayOrder = order++;
                        ev.Status = 1;
                        ev.UpdatedAt = DateTime.UtcNow;
                    }
                    else
                    {
                        existing.Variants.Add(new ProductVariant
                        {
                            ProductId = existing.Id,
                            Code = vCode,
                            IntegrationCode = TruncateNullable($"ERYAZ-{it.UrunKartiId}", 200),
                            Barcode = TruncateNullable(it.Barkod, 100),
                            VariantName = "Ölçü",
                            VariantValue = vVal,
                            Price = it.KdvsizFiyat,
                            DiscountedPrice = it.KdvsizFiyat,
                            Discount = 0,
                            TaxRate = it.KdvOrani,
                            Stock = fixedStock,
                            Currency = it.ParaBirimi,
                            DisplayOrder = order++,
                            Status = 1
                        });
                    }
                    variantsUpserted++;
                }
                parentUpdated++;
            }
            else
            {
                var slug = UniqueSlug(GenerateSlug($"{first.Marka}-{parentTitle}-{varId}"), usedSlugs, 480);
                var product = new Product
                {
                    Name = Truncate(parentTitle, 500),
                    Slug = slug,
                    Code = Truncate(parentCode, 100),
                    IntegrationCode = Truncate(integrationKey, 200),
                    Barcode = TruncateNullable(first.Barkod, 100),
                    ShortDescription = shortDesc,
                    Description = desc,
                    ImageUrl = TruncateNullable(groupImg, 1000),
                    HasVariants = true,
                    Price = minPrice,
                    DiscountedPrice = minPrice,
                    Discount = 0,
                    TaxRate = first.KdvOrani,
                    Desi = first.Desi,
                    Stock = totalStock,
                    Currency = first.ParaBirimi,
                    Status = 1,
                    CategoryId = catId,
                    BrandId = brandId,
                    FeaturesJson = JsonSerializer.Serialize(new[] { "Endüstriyel Kalite", "Orijinal Ürün", $"{items.Count} Farklı Ölçü Seçeneği" }),
                    SpecificationsJson = JsonSerializer.Serialize(specs)
                };

                int order = 1;
                for (int i = 0; i < items.Count; i++)
                {
                    var it = items[i];
                    product.Variants.Add(new ProductVariant
                    {
                        Code = Truncate(it.StokKodu, 100),
                        IntegrationCode = TruncateNullable($"ERYAZ-{it.UrunKartiId}", 200),
                        Barcode = TruncateNullable(it.Barkod, 100),
                        VariantName = "Ölçü",
                        VariantValue = Truncate(variantValues[i], 200),
                        Price = it.KdvsizFiyat,
                        DiscountedPrice = it.KdvsizFiyat,
                        Discount = 0,
                        TaxRate = it.KdvOrani,
                        Stock = fixedStock,
                        Currency = it.ParaBirimi,
                        DisplayOrder = order++,
                        Status = 1
                    });
                    variantsUpserted++;
                }

                db.Products.Add(product);
                byIntegrationCode[integrationKey] = product;
                parentAdded++;
            }

            processedGroups++;
            if (processedGroups % 100 == 0)
            {
                await db.SaveChangesAsync(ct);
                Console.WriteLine($"      Varyant grupları işleniyor: {processedGroups}/{multiVarGroups.Count}");
            }
        }
        await db.SaveChangesAsync(ct);

        // 2. Standalone single products
        int processedSingles = 0;
        var dedupedSingles = standaloneItems
            .GroupBy(x => x.StokKodu, StringComparer.OrdinalIgnoreCase)
            .Select(g => g.First())
            .ToList();

        foreach (var item in dedupedSingles)
        {
            var integrationKey = $"ERYAZ-{item.UrunKartiId}";
            var catId = ResolveCategoryId(item);
            var brandId = ResolveBrandId(item);

            var specs = new Dictionary<string, string> { ["Marka"] = item.Marka };
            if (!string.IsNullOrWhiteSpace(item.LeafKategori))
                specs["Ürün Grubu"] = item.LeafKategori;

            var shortDesc = Truncate(!string.IsNullOrWhiteSpace(item.OnYazi) ? item.OnYazi! : item.UrunAdi, 1000);
            var desc = !string.IsNullOrWhiteSpace(item.Aciklama)
                ? item.Aciklama!
                : $"<p>{System.Net.WebUtility.HtmlEncode(item.UrunAdi)} — {System.Net.WebUtility.HtmlEncode(item.Marka)} marka endüstriyel standartlara uygun ürün.</p>";

            if (byIntegrationCode.TryGetValue(integrationKey, out var existing))
            {
                existing.Name = Truncate(item.UrunAdi, 500);
                existing.Code = Truncate(item.StokKodu, 100);
                existing.Barcode = TruncateNullable(item.Barkod, 100);
                existing.ShortDescription = shortDesc;
                existing.Description = desc;
                existing.ImageUrl = TruncateNullable(item.ImageUrl, 1000);
                existing.HasVariants = false;
                existing.Price = item.KdvsizFiyat;
                existing.DiscountedPrice = item.KdvsizFiyat;
                existing.Discount = 0;
                existing.TaxRate = item.KdvOrani;
                existing.Desi = item.Desi;
                existing.Stock = fixedStock;
                existing.Currency = item.ParaBirimi;
                existing.Status = 1;
                existing.CategoryId = catId;
                existing.BrandId = brandId;
                existing.SpecificationsJson = JsonSerializer.Serialize(specs);
                existing.UpdatedAt = DateTime.UtcNow;
                singleUpdated++;
            }
            else
            {
                var slug = UniqueSlug(GenerateSlug($"{item.UrunAdi}-{item.StokKodu}"), usedSlugs, 480);
                var product = new Product
                {
                    Name = Truncate(item.UrunAdi, 500),
                    Slug = slug,
                    Code = Truncate(item.StokKodu, 100),
                    IntegrationCode = Truncate(integrationKey, 200),
                    Barcode = TruncateNullable(item.Barkod, 100),
                    ShortDescription = shortDesc,
                    Description = desc,
                    ImageUrl = TruncateNullable(item.ImageUrl, 1000),
                    HasVariants = false,
                    Price = item.KdvsizFiyat,
                    DiscountedPrice = item.KdvsizFiyat,
                    Discount = 0,
                    TaxRate = item.KdvOrani,
                    Desi = item.Desi,
                    Stock = fixedStock,
                    Currency = item.ParaBirimi,
                    Status = 1,
                    CategoryId = catId,
                    BrandId = brandId,
                    FeaturesJson = JsonSerializer.Serialize(new[] { "Orijinal Ürün", "Yüksek Dayanıklılık" }),
                    SpecificationsJson = JsonSerializer.Serialize(specs)
                };
                db.Products.Add(product);
                byIntegrationCode[integrationKey] = product;
                singleAdded++;
            }

            processedSingles++;
            if (processedSingles % 200 == 0)
            {
                await db.SaveChangesAsync(ct);
                Console.WriteLine($"      Tekil ürünler işleniyor: {processedSingles}/{dedupedSingles.Count}");
            }
        }
        await db.SaveChangesAsync(ct);

        return (parentAdded, parentUpdated, variantsUpserted, singleAdded, singleUpdated);
    }

    private static (string ParentTitle, List<string> VariantValues) ExtractParentAndVariantNames(List<EryazRawItem> items)
    {
        var tokenLists = items.Select(i => i.UrunAdi.Split(' ', StringSplitOptions.RemoveEmptyEntries)).ToList();
        var normLists = tokenLists.Select(arr => arr.Select(NormalizeToken).ToArray()).ToList();

        int minLen = normLists.Min(a => a.Length);

        // 1. Common word suffix (Eryaz mostly puts size at start: "0.4 mm. DIN338 HSS Matkap Ucu")
        int suffixCount = 0;
        while (suffixCount < minLen)
        {
            var candidate = normLists[0][^(suffixCount + 1)];
            if (normLists.All(a => a[^(suffixCount + 1)] == candidate))
                suffixCount++;
            else
                break;
        }

        // Keep measurement unit tokens (e.g. "mm.", "cm.", "mt.", "lt.", "kg.", "bar", "inç") attached to VariantValue instead of ParentTitle
        var unitTokens = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "mm", "mm.", "cm", "cm.", "mt", "mt.", "m", "m.", "inc", "inc.",
            "bar", "lt", "lt.", "kg", "kg.", "gr", "gr.", "nm", "nm.", "w", "v", "ah", "x", "-", "/"
        };
        while (suffixCount > 0 && unitTokens.Contains(normLists[0][^suffixCount]))
        {
            suffixCount--;
        }

        // 2. Common descriptive word prefix (stop if token contains digits so measurements like "40 x 0.5 mm." stay intact)
        int prefixCount = 0;
        while (prefixCount + suffixCount < minLen)
        {
            var candidate = normLists[0][prefixCount];
            if (Regex.IsMatch(candidate, @"\d"))
                break;
            if (normLists.All(a => a[prefixCount] == candidate))
                prefixCount++;
            else
                break;
        }

        // Pick cleanest Turkish spelling for prefix & suffix
        var bestPrefixTokens = new List<string>();
        for (int p = 0; p < prefixCount; p++)
            bestPrefixTokens.Add(PickBestTurkishWord(tokenLists.Select(t => t[p])));

        var bestSuffixTokens = new List<string>();
        for (int s = suffixCount; s >= 1; s--)
            bestSuffixTokens.Add(PickBestTurkishWord(tokenLists.Select(t => t[^s])));

        var parentTokens = bestPrefixTokens.Concat(bestSuffixTokens).ToList();
        var parentTitle = string.Join(" ", parentTokens).Trim('-', '/', ',', '.').Trim();

        if (parentTitle.Length < 4)
        {
            return (items[0].UrunAdi, items.Select(i => i.UrunAdi).ToList());
        }

        var variantValues = new List<string>(items.Count);
        for (int i = 0; i < items.Count; i++)
        {
            var tokens = tokenLists[i];
            int midCount = tokens.Length - prefixCount - suffixCount;
            var mid = midCount > 0
                ? string.Join(" ", tokens.Skip(prefixCount).Take(midCount)).Trim('-', '/', ',').Trim()
                : string.Empty;

            variantValues.Add(string.IsNullOrWhiteSpace(mid) ? items[i].StokKodu : mid);
        }

        return (parentTitle, variantValues);
    }

    private static string PickBestTurkishWord(IEnumerable<string> words)
    {
        return words
            .GroupBy(w => w)
            .OrderByDescending(g => HasTurkishDiacritic(g.Key))
            .ThenByDescending(g => g.Count())
            .First().Key;
    }

    private static bool HasTurkishDiacritic(string s) =>
        s.IndexOfAny(['ç', 'Ç', 'ğ', 'Ğ', 'ı', 'İ', 'ö', 'Ö', 'ş', 'Ş', 'ü', 'Ü']) >= 0;

    private static string NormalizeToken(string token)
    {
        return token.ToLowerInvariant()
            .Replace('ç', 'c').Replace('ğ', 'g').Replace('ı', 'i')
            .Replace('İ', 'i').Replace('ö', 'o').Replace('ş', 's').Replace('ü', 'u')
            .Trim();
    }

    private static string ComputeParentCode(List<EryazRawItem> items, string varId)
    {
        var prefix = items[0].StokKodu;
        for (int i = 1; i < items.Count; i++)
        {
            var cur = items[i].StokKodu;
            while (prefix.Length > 0 && !cur.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
                prefix = prefix[..^1];
        }
        prefix = prefix.Trim('-', '_', ' ');
        return prefix.Length >= 3 ? prefix : $"VAR-{varId}";
    }

    private static string CollapseSpaces(string s) =>
        Regex.Replace(s, @"\s+", " ").Trim();

    private static string Truncate(string s, int maxLen) =>
        s.Length <= maxLen ? s : s[..maxLen];

    private static string? TruncateNullable(string? s, int maxLen) =>
        string.IsNullOrWhiteSpace(s) ? null : (s.Length <= maxLen ? s : s[..maxLen]);

    private static string UniqueSlug(string baseSlug, HashSet<string> usedSlugs, int maxLen)
    {
        var trimmed = Truncate(baseSlug, maxLen);
        var slug = trimmed;
        int suffix = 1;
        while (usedSlugs.Contains(slug))
        {
            var suffixStr = $"-{suffix++}";
            slug = $"{Truncate(trimmed, maxLen - suffixStr.Length)}{suffixStr}";
        }
        usedSlugs.Add(slug);
        return slug;
    }

    private static string GenerateSlug(string text)
    {
        var str = text.ToLowerInvariant()
            .Replace("ç", "c").Replace("ğ", "g").Replace("ı", "i")
            .Replace("ö", "o").Replace("ş", "s").Replace("ü", "u")
            .Replace("\"", "").Replace("'", "")
            .Replace("/", "-").Replace(">", "-").Replace("<", "-");

        str = Regex.Replace(str, @"[^a-z0-9\s-]", "");
        str = Regex.Replace(str, @"\s+", "-").Trim('-');
        str = Regex.Replace(str, @"-+", "-");
        return string.IsNullOrWhiteSpace(str) ? "urun" : str;
    }
}
