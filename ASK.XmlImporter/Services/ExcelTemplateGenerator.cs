using System.Globalization;
using System.IO.Compression;
using System.Text;

namespace ASK.XmlImporter.Services;

public record ExcelCatalogRow(
    string AnaUrunAdi,
    string UrunKodu,
    string VaryantOlcusu,
    string AnaKategori,
    string AltKategori,
    string Marka,
    decimal KdvsizFiyat,
    decimal KdvOrani,
    string ParaBirimi,
    int Stok,
    string Barkod,
    string ResimUrl,
    string KisaAciklama
);

public class ExcelTemplateGenerator
{
    public static void GenerateTemplate(string outputPath)
    {
        var sampleRows = new List<ExcelCatalogRow>
        {
            new("AÇIK İKİ AĞIZ ANAHTAR", "RAA0607", "6 X 7 MM", "El Aletleri", "Anahtarlar", "Retta", 2.73m, 20m, "USD", 100, "8690001001", "https://ornek.com/resimler/raa.jpg", "Krom Vanadyum çelikten imal edilmiş DIN 3110 standartlarında iki ağız anahtar."),
            new("AÇIK İKİ AĞIZ ANAHTAR", "RAA0809", "8 X 9 MM", "El Aletleri", "Anahtarlar", "Retta", 2.88m, 20m, "USD", 150, "8690001002", "https://ornek.com/resimler/raa.jpg", "Krom Vanadyum çelikten imal edilmiş DIN 3110 standartlarında iki ağız anahtar."),
            new("DÜZ KARGABURUN", "RKB0160", "160 MM", "El Aletleri", "Penseler", "Retta", 8.50m, 20m, "USD", 75, "8690002001", "https://ornek.com/resimler/rkb.jpg", "Ergonomik çift bileşenli izole saplı profesyonel düz kargaburun."),
            new("1/2 HAVALI SOMUN SÖKME", "MASPOT644", "", "Havalı Aletler", "Somun Sökme", "Retta", 145.00m, 20m, "USD", 30, "8690003001", "https://ornek.com/resimler/havali.jpg", "1350 Nm tork kapasiteli ikiz çekiç mekanizmalı somun sökme tabancası.")
        };
        ExportCatalog(outputPath, sampleRows);
    }

    public static void ExportCatalog(string outputPath, IReadOnlyList<ExcelCatalogRow> rows)
    {
        if (File.Exists(outputPath))
        {
            File.Delete(outputPath);
        }

        using var zip = ZipFile.Open(outputPath, ZipArchiveMode.Create);

        // 1. [Content_Types].xml
        AddEntry(zip, "[Content_Types].xml", @"<?xml version=""1.0"" encoding=""UTF-8"" standalone=""yes""?>
<Types xmlns=""http://schemas.openxmlformats.org/package/2006/content-types"">
    <Default Extension=""rels"" ContentType=""application/vnd.openxmlformats-package.relationships+xml""/>
    <Default Extension=""xml"" ContentType=""application/xml""/>
    <Override PartName=""/xl/workbook.xml"" ContentType=""application/vnd.openxmlformats-officedocument.spreadsheetml.sheet.main+xml""/>
    <Override PartName=""/xl/worksheets/sheet1.xml"" ContentType=""application/vnd.openxmlformats-officedocument.spreadsheetml.worksheet+xml""/>
    <Override PartName=""/xl/worksheets/sheet2.xml"" ContentType=""application/vnd.openxmlformats-officedocument.spreadsheetml.worksheet+xml""/>
    <Override PartName=""/xl/sharedStrings.xml"" ContentType=""application/vnd.openxmlformats-officedocument.spreadsheetml.sharedStrings+xml""/>
    <Override PartName=""/xl/styles.xml"" ContentType=""application/vnd.openxmlformats-officedocument.spreadsheetml.styles+xml""/>
</Types>");

        // 2. _rels/.rels
        AddEntry(zip, "_rels/.rels", @"<?xml version=""1.0"" encoding=""UTF-8"" standalone=""yes""?>
<Relationships xmlns=""http://schemas.openxmlformats.org/package/2006/relationships"">
    <Relationship Id=""rId1"" Type=""http://schemas.openxmlformats.org/officeDocument/2006/relationships/officeDocument"" Target=""xl/workbook.xml""/>
</Relationships>");

        // 3. xl/_rels/workbook.xml.rels
        AddEntry(zip, "xl/_rels/workbook.xml.rels", @"<?xml version=""1.0"" encoding=""UTF-8"" standalone=""yes""?>
<Relationships xmlns=""http://schemas.openxmlformats.org/package/2006/relationships"">
    <Relationship Id=""rId1"" Type=""http://schemas.openxmlformats.org/officeDocument/2006/relationships/worksheet"" Target=""worksheets/sheet1.xml""/>
    <Relationship Id=""rId2"" Type=""http://schemas.openxmlformats.org/officeDocument/2006/relationships/worksheet"" Target=""worksheets/sheet2.xml""/>
    <Relationship Id=""rId3"" Type=""http://schemas.openxmlformats.org/officeDocument/2006/relationships/sharedStrings"" Target=""sharedStrings.xml""/>
    <Relationship Id=""rId4"" Type=""http://schemas.openxmlformats.org/officeDocument/2006/relationships/styles"" Target=""styles.xml""/>
</Relationships>");

        // 4. xl/workbook.xml
        AddEntry(zip, "xl/workbook.xml", @"<?xml version=""1.0"" encoding=""UTF-8"" standalone=""yes""?>
<workbook xmlns=""http://schemas.openxmlformats.org/spreadsheetml/2006/main"" xmlns:r=""http://schemas.openxmlformats.org/officeDocument/2006/relationships"">
    <sheets>
        <sheet name=""Urun_Listesi"" sheetId=""1"" r:id=""rId1""/>
        <sheet name=""Doldurma_Rehberi"" sheetId=""2"" r:id=""rId2""/>
    </sheets>
</workbook>");

        // 5. xl/styles.xml
        AddEntry(zip, "xl/styles.xml", @"<?xml version=""1.0"" encoding=""UTF-8"" standalone=""yes""?>
<styleSheet xmlns=""http://schemas.openxmlformats.org/spreadsheetml/2006/main"">
    <fonts count=""3"">
        <font><sz val=""11""/><name val=""Calibri""/></font>
        <font><b/><sz val=""11""/><color rgb=""FFFFFFFF""/><name val=""Calibri""/></font>
        <font><b/><sz val=""12""/><color rgb=""FF0F172A""/><name val=""Calibri""/></font>
    </fonts>
    <fills count=""4"">
        <fill><patternFill patternType=""none""/></fill>
        <fill><patternFill patternType=""gray125""/></fill>
        <fill><patternFill patternType=""solid""><fgColor rgb=""FF0F172A""/></patternFill></fill>
        <fill><patternFill patternType=""solid""><fgColor rgb=""FFF26522""/></patternFill></fill>
    </fills>
    <borders count=""1"">
        <border><left/><right/><top/><bottom/></border>
    </borders>
    <cellStyleXfs count=""1"">
        <xf numFmtId=""0"" fontId=""0"" fillId=""0"" borderId=""0""/>
    </cellStyleXfs>
    <cellXfs count=""3"">
        <xf numFmtId=""0"" fontId=""0"" fillId=""0"" borderId=""0"" xfId=""0""/>
        <xf numFmtId=""0"" fontId=""1"" fillId=""2"" borderId=""0"" xfId=""0"" applyFont=""1"" applyFill=""1""/>
        <xf numFmtId=""0"" fontId=""1"" fillId=""3"" borderId=""0"" xfId=""0"" applyFont=""1"" applyFill=""1""/>
    </cellXfs>
</styleSheet>");

        // 6. O(1) Shared Strings Table
        var sstList = new List<string>();
        var sstMap = new Dictionary<string, int>(StringComparer.Ordinal);
        int SstIndex(string text)
        {
            text ??= string.Empty;
            if (!sstMap.TryGetValue(text, out var idx))
            {
                idx = sstList.Count;
                sstList.Add(text);
                sstMap[text] = idx;
            }
            return idx;
        }

        // Sheet 1 (Urun_Listesi)
        var headers = new[]
        {
            "ana_urun_adi", "urun_kodu", "varyant_olcusu", "ana_kategori", "alt_kategori",
            "marka", "kdvsiz_fiyat", "kdv_orani", "para_birimi", "stok", "barkod", "resim_url", "kisa_aciklama"
        };

        var sheet1Sb = new StringBuilder(rows.Count * 220 + 2048);
        sheet1Sb.Append(@"<?xml version=""1.0"" encoding=""UTF-8"" standalone=""yes""?>
<worksheet xmlns=""http://schemas.openxmlformats.org/spreadsheetml/2006/main"">
    <cols>
        <col min=""1"" max=""1"" width=""36"" customWidth=""1""/>
        <col min=""2"" max=""2"" width=""18"" customWidth=""1""/>
        <col min=""3"" max=""3"" width=""20"" customWidth=""1""/>
        <col min=""4"" max=""4"" width=""22"" customWidth=""1""/>
        <col min=""5"" max=""5"" width=""24"" customWidth=""1""/>
        <col min=""6"" max=""6"" width=""16"" customWidth=""1""/>
        <col min=""7"" max=""7"" width=""14"" customWidth=""1""/>
        <col min=""8"" max=""8"" width=""12"" customWidth=""1""/>
        <col min=""9"" max=""9"" width=""12"" customWidth=""1""/>
        <col min=""10"" max=""10"" width=""10"" customWidth=""1""/>
        <col min=""11"" max=""11"" width=""18"" customWidth=""1""/>
        <col min=""12"" max=""12"" width=""40"" customWidth=""1""/>
        <col min=""13"" max=""13"" width=""45"" customWidth=""1""/>
    </cols>
    <sheetData>");

        // Header Row
        sheet1Sb.Append(@"<row r=""1"" ht=""26"" customHeight=""1"">");
        for (int c = 0; c < headers.Length; c++)
        {
            sheet1Sb.Append($@"<c r=""{GetColumnLetter(c + 1)}1"" t=""s"" s=""1""><v>{SstIndex(headers[c])}</v></c>");
        }
        sheet1Sb.Append("</row>");

        // Data Rows (numeric cells for kdvsiz_fiyat, kdv_orani, stok)
        for (int r = 0; r < rows.Count; r++)
        {
            var rowNum = r + 2;
            var item = rows[r];
            sheet1Sb.Append($@"<row r=""{rowNum}"">");
            sheet1Sb.Append($@"<c r=""A{rowNum}"" t=""s""><v>{SstIndex(item.AnaUrunAdi)}</v></c>");
            sheet1Sb.Append($@"<c r=""B{rowNum}"" t=""s""><v>{SstIndex(item.UrunKodu)}</v></c>");
            sheet1Sb.Append($@"<c r=""C{rowNum}"" t=""s""><v>{SstIndex(item.VaryantOlcusu)}</v></c>");
            sheet1Sb.Append($@"<c r=""D{rowNum}"" t=""s""><v>{SstIndex(item.AnaKategori)}</v></c>");
            sheet1Sb.Append($@"<c r=""E{rowNum}"" t=""s""><v>{SstIndex(item.AltKategori)}</v></c>");
            sheet1Sb.Append($@"<c r=""F{rowNum}"" t=""s""><v>{SstIndex(item.Marka)}</v></c>");
            sheet1Sb.Append($@"<c r=""G{rowNum}""><v>{Math.Round(item.KdvsizFiyat, 4).ToString(CultureInfo.InvariantCulture)}</v></c>");
            sheet1Sb.Append($@"<c r=""H{rowNum}""><v>{Math.Round(item.KdvOrani, 2).ToString(CultureInfo.InvariantCulture)}</v></c>");
            sheet1Sb.Append($@"<c r=""I{rowNum}"" t=""s""><v>{SstIndex(item.ParaBirimi)}</v></c>");
            sheet1Sb.Append($@"<c r=""J{rowNum}""><v>{item.Stok}</v></c>");
            sheet1Sb.Append($@"<c r=""K{rowNum}"" t=""s""><v>{SstIndex(item.Barkod)}</v></c>");
            sheet1Sb.Append($@"<c r=""L{rowNum}"" t=""s""><v>{SstIndex(item.ResimUrl)}</v></c>");
            sheet1Sb.Append($@"<c r=""M{rowNum}"" t=""s""><v>{SstIndex(item.KisaAciklama)}</v></c>");
            sheet1Sb.Append("</row>");
        }
        sheet1Sb.Append("</sheetData></worksheet>");
        AddEntry(zip, "xl/worksheets/sheet1.xml", sheet1Sb.ToString());

        // Sheet 2: Guide / Instructions (Doldurma_Rehberi)
        var guideRows = new List<(string Kolon, string Zorunlu, string Aciklama, string Ornek)>
        {
            ("ana_urun_adi", "EVET", "Katalogda ve sitede görünecek ana model başlığı. Aynı ürünün farklı ölçüleri için bu alan BİREBİR AYNI yazılmalıdır.", "AÇIK İKİ AĞIZ ANAHTAR"),
            ("urun_kodu", "EVET", "Satın alınabilir her kalemin tekil ve benzersiz stok kodu (SKU).", "RAA0607, RKB0160"),
            ("varyant_olcusu", "KOŞULLU", "Ürünün ölçü, boyut, milimetre veya tork değeri. Tekil ürünlerde BOŞ bırakılır.", "6 X 7 MM, 160 MM, T25"),
            ("ana_kategori", "EVET", "Ürünün bağlı olduğu ana kategori.", "El Aletleri, Havalı Grubu"),
            ("alt_kategori", "HAYIR", "Ürünün alt kategorisi (varsa).", "Anahtarlar, Matkap Uçları"),
            ("marka", "EVET", "Ürünün üretici / marka adı.", "Retta, Maier, Werka, Yama"),
            ("kdvsiz_fiyat", "EVET", "KDV hariç net liste birim satış fiyatı (Sayı olarak).", "2.73, 42.00"),
            ("kdv_orani", "EVET", "Uygulanacak KDV yüzdesi (örn: 20).", "20"),
            ("para_birimi", "EVET", "Satış para birimi kodu.", "USD, TRY, EUR"),
            ("stok", "EVET", "İlgili ölçü/ürüne ait mevcut stok adedi.", "100"),
            ("barkod", "HAYIR", "EAN / Barkod numarası.", "8690001001"),
            ("resim_url", "HAYIR", "Ürün görselinin web bağlantısı (JPG, PNG veya WebP).", "https://cdn.eryaz.net/..."),
            ("kisa_aciklama", "HAYIR", "Ürünün teknik detayı veya özellikleri.", "Krom vanadyum, DIN 3110")
        };

        var sheet2Sb = new StringBuilder();
        sheet2Sb.Append(@"<?xml version=""1.0"" encoding=""UTF-8"" standalone=""yes""?>
<worksheet xmlns=""http://schemas.openxmlformats.org/spreadsheetml/2006/main"">
    <cols>
        <col min=""1"" max=""1"" width=""20"" customWidth=""1""/>
        <col min=""2"" max=""2"" width=""14"" customWidth=""1""/>
        <col min=""3"" max=""3"" width=""65"" customWidth=""1""/>
        <col min=""4"" max=""4"" width=""30"" customWidth=""1""/>
    </cols>
    <sheetData>");

        sheet2Sb.Append(@"<row r=""1"" ht=""28"" customHeight=""1"">");
        var gHeaders = new[] { "Sütun Başlığı", "Zorunlu mu?", "Açıklama & Doldurma Kuralı", "Örnek Değer" };
        for (int c = 0; c < gHeaders.Length; c++)
        {
            sheet2Sb.Append($@"<c r=""{GetColumnLetter(c + 1)}1"" t=""s"" s=""2""><v>{SstIndex(gHeaders[c])}</v></c>");
        }
        sheet2Sb.Append("</row>");

        for (int r = 0; r < guideRows.Count; r++)
        {
            var rowNum = r + 2;
            var item = guideRows[r];
            var vals = new[] { item.Kolon, item.Zorunlu, item.Aciklama, item.Ornek };
            sheet2Sb.Append($@"<row r=""{rowNum}"" ht=""22"" customHeight=""1"">");
            for (int c = 0; c < vals.Length; c++)
            {
                sheet2Sb.Append($@"<c r=""{GetColumnLetter(c + 1)}{rowNum}"" t=""s"" s=""0""><v>{SstIndex(vals[c])}</v></c>");
            }
            sheet2Sb.Append("</row>");
        }
        sheet2Sb.Append("</sheetData></worksheet>");
        AddEntry(zip, "xl/worksheets/sheet2.xml", sheet2Sb.ToString());

        // 7. xl/sharedStrings.xml
        var sstSb = new StringBuilder(sstList.Count * 40 + 256);
        sstSb.Append($@"<?xml version=""1.0"" encoding=""UTF-8"" standalone=""yes""?>
<sst xmlns=""http://schemas.openxmlformats.org/spreadsheetml/2006/main"" count=""{sstList.Count}"" uniqueCount=""{sstList.Count}"">");
        foreach (var str in sstList)
        {
            sstSb.Append("<si><t>");
            sstSb.Append(EscapeXml(str));
            sstSb.Append("</t></si>");
        }
        sstSb.Append("</sst>");
        AddEntry(zip, "xl/sharedStrings.xml", sstSb.ToString());
    }

    private static void AddEntry(ZipArchive zip, string entryName, string content)
    {
        var entry = zip.CreateEntry(entryName, CompressionLevel.Optimal);
        using var stream = entry.Open();
        var bytes = Encoding.UTF8.GetBytes(content);
        stream.Write(bytes, 0, bytes.Length);
    }

    private static string GetColumnLetter(int colIndex)
    {
        int dividend = colIndex;
        string columnName = string.Empty;
        while (dividend > 0)
        {
            int modulo = (dividend - 1) % 26;
            columnName = Convert.ToChar(65 + modulo) + columnName;
            dividend = (dividend - modulo) / 26;
        }
        return columnName;
    }

    private static string EscapeXml(string s)
    {
        if (string.IsNullOrEmpty(s)) return string.Empty;
        var sb = new StringBuilder(s.Length);
        foreach (var ch in s)
        {
            // Strip illegal XML 1.0 control chars
            if (ch < 0x20 && ch != '\t' && ch != '\n' && ch != '\r')
                continue;

            switch (ch)
            {
                case '&': sb.Append("&amp;"); break;
                case '<': sb.Append("&lt;"); break;
                case '>': sb.Append("&gt;"); break;
                case '"': sb.Append("&quot;"); break;
                case '\'': sb.Append("&apos;"); break;
                default: sb.Append(ch); break;
            }
        }
        return sb.ToString();
    }
}
