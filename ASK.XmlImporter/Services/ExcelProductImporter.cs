using System.IO.Compression;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using ASK.Domain.Entities;
using ASK.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace ASK.XmlImporter.Services;

public class ExcelRawProduct
{
    public string UrunId { get; set; } = string.Empty;
    public string Baslik { get; set; } = string.Empty;
    public string CleanBaslik { get; set; } = string.Empty;
    public int Durum { get; set; } = 1;
    public decimal Vergi { get; set; } = 20;
    public decimal Desi { get; set; }
    public decimal Deger1 { get; set; } // Kdv'siz birim fiyat
    public decimal Fiyat { get; set; }
    public string UrunKodu { get; set; } = string.Empty;
    public string? EntegrasyonKodu { get; set; }
    public string? Barkod { get; set; }
    public string Marka { get; set; } = "Retta";
    public int Stok { get; set; } = 100;
    public decimal Indirim { get; set; }
    public string ParaBirimi { get; set; } = "USD";
    public string Kategori1 { get; set; } = "El Aletleri";
    public string? Kategori2 { get; set; }
    public string? Link { get; set; }
    public string? Resim1 { get; set; }
}

public class ExcelProductImporter(AppDbContext db)
{
    public async Task ImportFromExcelAsync(string excelFilePath, CancellationToken ct = default)
    {
        Console.WriteLine($"\n[1/5] Excel dosyası okunuyor: {excelFilePath}");
        var rawProducts = ReadExcelFile(excelFilePath);
        Console.WriteLine($"Toplam {rawProducts.Count} adet satır okundu.");

        Console.WriteLine("\n[2/5] Veritabanı tabloları temizleniyor (Truncate/Clean)...");
        await CleanDatabaseAsync(ct);

        Console.WriteLine("\n[3/5] Kategoriler ve Markalar oluşturuluyor...");
        var (categoryMap, brandMap) = await EnsureCategoriesAndBrandsAsync(rawProducts, ct);

        Console.WriteLine("\n[4/5] Products ve ProductVariants tabloları dolduruluyor...");
        await ProcessAndInsertProductsAsync(rawProducts, categoryMap, brandMap, ct);

        Console.WriteLine("\n[5/5] İçe aktarma başarıyla tamamlandı!");
    }

    private List<ExcelRawProduct> ReadExcelFile(string excelPath)
    {
        var list = new List<ExcelRawProduct>();

        using var zip = ZipFile.OpenRead(excelPath);
        var sstEntry = zip.GetEntry("xl/sharedStrings.xml");
        var sheetEntry = zip.GetEntry("xl/worksheets/sheet1.xml")
            ?? throw new FileNotFoundException("sheet1.xml bulunamadı.");

        var sst = new List<string>();
        if (sstEntry != null)
        {
            using var sstStream = sstEntry.Open();
            var sstDoc = XDocument.Load(sstStream);
            var ns = sstDoc.Root?.Name.Namespace ?? XNamespace.None;
            foreach (var si in sstDoc.Descendants(ns + "si"))
            {
                var tElem = si.Element(ns + "t");
                if (tElem != null)
                {
                    sst.Add(tElem.Value);
                }
                else
                {
                    var rText = string.Concat(si.Descendants(ns + "t").Select(x => x.Value));
                    sst.Add(rText);
                }
            }
        }

        using var sheetStream = sheetEntry.Open();
        var sheetDoc = XDocument.Load(sheetStream);
        var sNs = sheetDoc.Root?.Name.Namespace ?? XNamespace.None;

        var rows = sheetDoc.Descendants(sNs + "row").ToList();
        if (rows.Count <= 1) return list;

        for (int i = 1; i < rows.Count; i++)
        {
            var row = rows[i];
            var colDict = new Dictionary<string, string>();

            foreach (var c in row.Elements(sNs + "c"))
            {
                var rAttr = c.Attribute("r")?.Value ?? string.Empty;
                var colLetters = Regex.Replace(rAttr, @"[\d]", "");
                var tAttr = c.Attribute("t")?.Value;
                var vElem = c.Element(sNs + "v");
                var val = vElem?.Value ?? string.Empty;

                if (tAttr == "s" && int.TryParse(val, out var sstIdx) && sstIdx >= 0 && sstIdx < sst.Count)
                {
                    val = sst[sstIdx];
                }

                colDict[colLetters] = val;
            }

            var urunKodu = colDict.GetValueOrDefault("O", "").Trim();
            if (string.IsNullOrWhiteSpace(urunKodu)) continue;

            var rawBaslik = colDict.GetValueOrDefault("C", "").Trim();
            var cleanBaslik = FixTurkish(rawBaslik);

            decimal.TryParse(colDict.GetValueOrDefault("E", "20"), System.Globalization.NumberStyles.Any, System.Globalization.CultureInfo.InvariantCulture, out var vergi);
            if (vergi <= 0) vergi = 20;

            decimal.TryParse(colDict.GetValueOrDefault("H", "0"), System.Globalization.NumberStyles.Any, System.Globalization.CultureInfo.InvariantCulture, out var deger1);
            decimal.TryParse(colDict.GetValueOrDefault("W", "0"), System.Globalization.NumberStyles.Any, System.Globalization.CultureInfo.InvariantCulture, out var fiyat);
            if (deger1 <= 0 && fiyat > 0) deger1 = Math.Round(fiyat / (1 + vergi / 100m), 4);
            if (fiyat <= 0 && deger1 > 0) fiyat = Math.Round(deger1 * (1 + vergi / 100m), 2);

            int.TryParse(colDict.GetValueOrDefault("S", "100"), out var stok);
            if (stok <= 0) stok = 100;

            list.Add(new ExcelRawProduct
            {
                UrunId = colDict.GetValueOrDefault("A", ""),
                Baslik = rawBaslik,
                CleanBaslik = cleanBaslik,
                Durum = 1,
                Vergi = vergi,
                Deger1 = deger1,
                Fiyat = fiyat,
                UrunKodu = urunKodu,
                EntegrasyonKodu = colDict.GetValueOrDefault("P", ""),
                Barkod = colDict.GetValueOrDefault("Q", ""),
                Marka = string.IsNullOrWhiteSpace(colDict.GetValueOrDefault("R", "")) ? "Retta" : colDict.GetValueOrDefault("R", "").Trim(),
                Stok = stok,
                ParaBirimi = string.IsNullOrWhiteSpace(colDict.GetValueOrDefault("U", "")) ? "USD" : colDict.GetValueOrDefault("U", "").Trim(),
                Kategori1 = string.IsNullOrWhiteSpace(colDict.GetValueOrDefault("Y", "")) ? "El Aletleri" : colDict.GetValueOrDefault("Y", "").Trim(),
                Kategori2 = string.IsNullOrWhiteSpace(colDict.GetValueOrDefault("Z", "")) ? null : colDict.GetValueOrDefault("Z", "").Trim(),
                Link = colDict.GetValueOrDefault("AA", ""),
                Resim1 = colDict.GetValueOrDefault("AB", "")
            });
        }

        return list;
    }

    private async Task CleanDatabaseAsync(CancellationToken ct)
    {
        await db.Database.ExecuteSqlRawAsync(@"
            SET FOREIGN_KEY_CHECKS = 0;
            DELETE FROM CartItems;
            DELETE FROM OrderItems;
            DELETE FROM ProductVariants;
            DELETE FROM Products;
            DELETE FROM Categories;
            DELETE FROM Brands;
            SET FOREIGN_KEY_CHECKS = 1;
        ", ct);
    }

    private async Task<(Dictionary<string, int> CategoryMap, Dictionary<string, int> BrandMap)> EnsureCategoriesAndBrandsAsync(
        List<ExcelRawProduct> rawProducts, CancellationToken ct)
    {
        var categoryMap = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        var brandMap = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);

        // 1. Brands
        var distinctBrands = rawProducts.Select(p => p.Marka).Distinct().ToList();
        foreach (var bName in distinctBrands)
        {
            var brand = new Brand
            {
                Name = bName,
                IsActive = true
            };
            db.Brands.Add(brand);
        }
        await db.SaveChangesAsync(ct);
        foreach (var b in await db.Brands.ToListAsync(ct))
        {
            brandMap[b.Name] = b.Id;
        }

        // 2. Parent Categories (Kategori1)
        var distinctCat1 = rawProducts.Select(p => p.Kategori1).Distinct().ToList();
        foreach (var c1Name in distinctCat1)
        {
            var cat = new Category
            {
                Name = c1Name,
                Slug = GenerateSlug(c1Name),
                Description = $"{c1Name} Ürünleri",
                IsActive = true,
                ParentCategoryId = null
            };
            db.Categories.Add(cat);
        }
        await db.SaveChangesAsync(ct);

        var parentCats = await db.Categories.Where(c => c.ParentCategoryId == null).ToListAsync(ct);
        foreach (var pc in parentCats)
        {
            categoryMap[pc.Name] = pc.Id;
        }

        // 3. Sub Categories (Kategori2)
        var distinctCat2 = rawProducts
            .Where(p => !string.IsNullOrWhiteSpace(p.Kategori2))
            .Select(p => new { Parent = p.Kategori1, Sub = p.Kategori2! })
            .Distinct()
            .ToList();

        foreach (var pair in distinctCat2)
        {
            if (categoryMap.TryGetValue(pair.Parent, out var parentId))
            {
                var subCat = new Category
                {
                    Name = pair.Sub,
                    Slug = GenerateSlug($"{pair.Parent}-{pair.Sub}"),
                    Description = $"{pair.Sub} Ürünleri",
                    IsActive = true,
                    ParentCategoryId = parentId
                };
                db.Categories.Add(subCat);
            }
        }
        await db.SaveChangesAsync(ct);

        foreach (var c in await db.Categories.ToListAsync(ct))
        {
            var key = c.ParentCategoryId.HasValue
                ? $"{c.ParentCategory?.Name ?? ""}_{c.Name}"
                : c.Name;
            categoryMap[key] = c.Id;
            categoryMap[c.Name] = c.Id;
        }

        return (categoryMap, brandMap);
    }

    private async Task ProcessAndInsertProductsAsync(
        List<ExcelRawProduct> rawProducts,
        Dictionary<string, int> categoryMap,
        Dictionary<string, int> brandMap,
        CancellationToken ct)
    {
        var groups = rawProducts.GroupBy(p => !string.IsNullOrWhiteSpace(p.Resim1) ? p.Resim1 : $"NO_IMG_{p.UrunKodu}").ToList();
        var slugSet = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (var group in groups)
        {
            var items = group.ToList();
            var first = items[0];

            int categoryId;
            if (!string.IsNullOrWhiteSpace(first.Kategori2) && categoryMap.TryGetValue(first.Kategori2, out var subCatId))
            {
                categoryId = subCatId;
            }
            else if (categoryMap.TryGetValue(first.Kategori1, out var cat1Id))
            {
                categoryId = cat1Id;
            }
            else
            {
                categoryId = categoryMap.Values.FirstOrDefault();
            }

            var brandId = brandMap.GetValueOrDefault(first.Marka, brandMap.Values.FirstOrDefault());

            if (items.Count > 1)
            {
                // Multi-variant Family Product
                var parentTitle = FindCommonPrefix(items.Select(i => i.CleanBaslik).ToList());
                if (parentTitle.Length < 4) parentTitle = first.CleanBaslik;

                var baseSlug = GenerateSlug(parentTitle);
                var parentSlug = baseSlug;
                int suffix = 1;
                while (slugSet.Contains(parentSlug))
                {
                    parentSlug = $"{baseSlug}-{suffix++}";
                }
                slugSet.Add(parentSlug);

                var minPrice = items.Min(i => i.Deger1);
                var totalStock = items.Sum(i => i.Stok);

                var product = new Product
                {
                    Name = parentTitle,
                    Slug = parentSlug,
                    Code = items[0].UrunKodu.Length >= 3 ? items[0].UrunKodu[..3] : items[0].UrunKodu,
                    IntegrationCode = first.EntegrasyonKodu,
                    Barcode = first.Barkod,
                    ShortDescription = $"{parentTitle} - Farklı ölçü ve boyut seçenekleriyle.",
                    Description = $"<p>{parentTitle} yüksek kaliteli endüstriyel standartlarda üretilmiştir.</p>",
                    ImageUrl = first.Resim1,
                    HasVariants = true,
                    Price = minPrice,
                    DiscountedPrice = minPrice,
                    Discount = 0,
                    TaxRate = first.Vergi,
                    Stock = totalStock,
                    Currency = first.ParaBirimi,
                    Status = 1,
                    CategoryId = categoryId,
                    BrandId = brandId,
                    FeaturesJson = "[\"Endüstriyel Kalite\",\"Garantili Ürün\",\"Hassas İmalat\"]",
                    SpecificationsJson = "{\"Marka\":\"" + first.Marka + "\",\"Menşei\":\"Türkiye\"}"
                };

                db.Products.Add(product);
                await db.SaveChangesAsync(ct);

                // Add to ProductVariants table
                int displayOrder = 1;
                foreach (var item in items)
                {
                    var variantVal = item.CleanBaslik;
                    if (variantVal.StartsWith(parentTitle, StringComparison.OrdinalIgnoreCase))
                    {
                        variantVal = variantVal[parentTitle.Length..].Trim();
                    }
                    if (string.IsNullOrWhiteSpace(variantVal))
                    {
                        variantVal = item.CleanBaslik;
                    }

                    var variant = new ProductVariant
                    {
                        ProductId = product.Id,
                        Code = item.UrunKodu,
                        IntegrationCode = item.EntegrasyonKodu,
                        Barcode = item.Barkod,
                        VariantName = "Ölçü",
                        VariantValue = variantVal,
                        Price = item.Deger1,
                        DiscountedPrice = item.Deger1,
                        Discount = 0,
                        TaxRate = item.Vergi,
                        Stock = item.Stok,
                        Currency = item.ParaBirimi,
                        DisplayOrder = displayOrder++,
                        Status = 1
                    };

                    db.ProductVariants.Add(variant);
                }
                await db.SaveChangesAsync(ct);
            }
            else
            {
                // Standalone Single Product
                var item = items[0];
                var baseSlug = GenerateSlug($"{item.CleanBaslik}-{item.UrunKodu}");
                var pSlug = baseSlug;
                int suffix = 1;
                while (slugSet.Contains(pSlug))
                {
                    pSlug = $"{baseSlug}-{suffix++}";
                }
                slugSet.Add(pSlug);

                var product = new Product
                {
                    Name = item.CleanBaslik,
                    Slug = pSlug,
                    Code = item.UrunKodu,
                    IntegrationCode = item.EntegrasyonKodu,
                    Barcode = item.Barkod,
                    ShortDescription = item.CleanBaslik,
                    Description = $"<p>{item.CleanBaslik} endüstriyel standartlara uygun olarak üretilmiştir.</p>",
                    ImageUrl = item.Resim1,
                    HasVariants = false,
                    Price = item.Deger1,
                    DiscountedPrice = item.Deger1,
                    Discount = 0,
                    TaxRate = item.Vergi,
                    Stock = item.Stok,
                    Currency = item.ParaBirimi,
                    Status = 1,
                    CategoryId = categoryId,
                    BrandId = brandId,
                    FeaturesJson = "[\"Orijinal Ürün\",\"Yüksek Dayanıklılık\"]",
                    SpecificationsJson = "{\"Marka\":\"" + item.Marka + "\"}"
                };

                db.Products.Add(product);
                await db.SaveChangesAsync(ct);
            }
        }
    }

    private static string FindCommonPrefix(List<string> strings)
    {
        if (strings.Count == 0) return string.Empty;
        var prefix = strings[0];
        for (int i = 1; i < strings.Count; i++)
        {
            var cur = strings[i];
            while (prefix.Length > 0 && !cur.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
            {
                prefix = prefix[..^1];
            }
        }
        return prefix.Trim();
    }

    private static string FixTurkish(string s)
    {
        if (string.IsNullOrWhiteSpace(s)) return string.Empty;
        var t = s;
        t = t.Replace("A\uFFFD\uFFFDIK", "AÇIK")
             .Replace("A\uFFFD\uFFFD K", "AÇIK")
             .Replace("A\uFFFDIK", "AÇIK")
             .Replace("A\uFFFD\uFFFD", "AÇIK")
             .Replace("\uFFFD\uFFFDK\uFFFD", "İKİ")
             .Replace("\uFFFDIK\uFFFDI", "İKİ")
             .Replace("\uFFFDK\uFFFD", "İKİ")
             .Replace("A\uFFFD\uFFFDZ", "AĞIZ")
             .Replace("A\uFFFDIZ", "AĞIZ")
             .Replace("KOMB\uFFFDNE", "KOMBİNE")
             .Replace("D\uFFFD\uFFFDR\uFFFD C\uFFFD", "DÜŞÜRÜCÜ")
             .Replace("D\uFFFD\uFFFDR\uFFFD", "DÜŞÜRÜCÜ")
             .Replace("ADAPT\uFFFD R", "ADAPTÖR")
             .Replace("ADAPT\uFFFD\uFFFD", "ADAPTÖRÜ")
             .Replace("YEDE\uFFFD", "YEDEĞİ")
             .Replace("KESK\uFFFD", "KESKİ")
             .Replace("K\uFFFD\uFFFD E", "KÖŞE")
             .Replace("K\uFFFD\uFFFD", "KÖŞE")
             .Replace("P\uFFFD M", "PİM")
             .Replace("P\uFFFD\uFFFD", "PİM")
             .Replace("DEL\uFFFD KL\uFFFD", "DELİKLİ")
             .Replace("DEL\uFFFD\uFFFD KL\uFFFD", "DELİKLİ")
             .Replace("DEL\uFFFD", "DELİKLİ")
             .Replace("PAR\uFFFD A", "PARÇA")
             .Replace("PAR\uFFFD\uFFFD A", "PARÇA")
             .Replace("PAR\uFFFD", "PARÇA")
             .Replace("TOPBA\uFFFD LI", "TOPBAŞLI")
             .Replace("TOPBA\uFFFD", "TOPBAŞLI")
             .Replace("SET\uFFFD", "SETİ")
             .Replace("\uFFFD EKMECE", "ÇEKMECE")
             .Replace("\uFFFD\uFFFD EKMECE", "ÇEKMECE")
             .Replace("\uFFFD ST", "ÜST")
             .Replace("\uFFFD\uFFFD ST", "ÜST")
             .Replace("PLAST\uFFFD K", "PLASTİK")
             .Replace("PLAST\uFFFD\uFFFD K", "PLASTİK")
             .Replace("C\uFFFD RC\uFFFD R", "CIRCIR")
             .Replace("C\uFFFD\uFFFD RC\uFFFD\uFFFD R", "CIRCIR")
             .Replace("D\uFFFD", "DIŞ")
             .Replace("Y\uFFFD KSELT\uFFFD C\uFFFD", "YÜKSELTİCİ")
             .Replace("E\uFFFD R\uFFFD", "EĞRİ")
             .Replace("E\uFFFD\uFFFD R\uFFFD\uFFFD", "EĞRİ")
             .Replace("\uFFFD EMBER\uFFFD", "ÇEMBERİ")
             .Replace("B\uFFFD TSU\uFFFD", "BİTSUÇ")
             .Replace("B\uFFFD TSU", "BİTSUÇ")
             .Replace("B\uFFFD TS", "BİTS")
             .Replace("TORNAV\uFFFD DA", "TORNAVİDA")
             .Replace("TIRNAK KESK\uFFFD", "TIRNAK KESKİ")
             .Replace("BUJ\uFFFD", "BUJİ")
             .Replace("\uFFFD EKT\uFFFD RME", "ÇEKTİRME")
             .Replace("1D>3 4E", "1\" > 3/4\"")
             .Replace("3 4D>1 2E", "3/4\" > 1/2\"")
             .Replace("1 2D<3 4E", "1/2\" < 3/4\"")
             .Replace("1 4D < 3 8E", "1/4\" < 3/8\"")
             .Replace("3 8D>1 4E", "3/8\" > 1/4\"")
             .Replace("1 2D>1 4D", "1/2\" > 1/4\"")
             .Replace("1 2E", "1/2\"")
             .Replace("\uFFFD", "");

        return Regex.Replace(t, @"\s+", " ").Trim();
    }

    private static string GenerateSlug(string text)
    {
        var str = text.ToLowerInvariant()
            .Replace("ç", "c")
            .Replace("ğ", "g")
            .Replace("ı", "i")
            .Replace("ö", "o")
            .Replace("ş", "s")
            .Replace("ü", "u")
            .Replace("\"", "")
            .Replace("'", "")
            .Replace("/", "-")
            .Replace(">", "-")
            .Replace("<", "-")
            .Replace("x", "-");

        str = Regex.Replace(str, @"[^a-z0-9\s-]", "");
        str = Regex.Replace(str, @"\s+", "-").Trim('-');
        str = Regex.Replace(str, @"-+", "-");
        return string.IsNullOrWhiteSpace(str) ? "urun" : str;
    }
}
