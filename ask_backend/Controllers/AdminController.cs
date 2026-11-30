using ASK.Application.DTOs.Product;
using ASK.Application.Features.Products.Commands.CreateProduct;
using ASK.Application.Features.Products.Commands.DeleteProduct;
using ASK.Application.Features.Products.Commands.UpdateProduct;
using ASK.Application.Features.Products.Queries.GetProducts;
using ASK.Application.DTOs.Category;
using ASK.Application.Features.Categories.Commands.CreateCategory;
using ASK.Application.Features.Categories.Commands.DeleteCategory;
using ASK.Application.Features.Categories.Commands.UpdateCategory;
using ASK.Application.Features.Orders.Queries.GetOrders;
using ASK.Application.Features.Orders.Commands.UpdateOrderStatus;
using ASK.Application.DTOs.Order;
using ASK.Domain.Entities;
using ASK.Domain.Enums;
using MediatR;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using ASK.Infrastructure.Persistence;

using ASK.Application.Common.Interfaces;

namespace ask_backend.Controllers;

/// <summary>
/// Tüm admin operasyonlarının tek giriş noktası.
/// Tüm action'lar [Authorize(Roles = "Admin,SuperAdmin")] gerektirir.
/// </summary>
[ApiController]
[Route("api/admin")]
[Authorize(Roles = "Admin,SuperAdmin")]
public class AdminController(IMediator mediator, AppDbContext db, ICurrentUserService currentUser, IPasswordHasher passwordHasher)
    : ControllerBase
{
    // ═══════════════════════════════════════════════════════════
    // DASHBOARD — Özet istatistikler
    // ═══════════════════════════════════════════════════════════

    [HttpGet("dashboard")]
    public async Task<IActionResult> GetDashboard(CancellationToken ct)
    {
        var currentUserId = currentUser.UserId ?? 0;
        var isSuperAdmin = currentUser.Role == "SuperAdmin";

        var totalProducts  = await db.Products.CountAsync(p => p.Status == 1, ct);
        var totalVariants  = await db.ProductVariants.CountAsync(v => v.Status == 1 && v.Product.Status == 1, ct);
        var singleProducts = await db.Products.CountAsync(p => p.Status == 1 && !p.HasVariants, ct);
        var totalSkus      = singleProducts + totalVariants;
        
        var usersQuery = db.Users.AsQueryable();
        var ordersQuery = db.Orders.AsQueryable();
        var paymentsQuery = db.Payments.Where(p => p.Status == PaymentStatus.Completed).AsQueryable();

        if (!isSuperAdmin)
        {
            usersQuery = usersQuery.Where(u => u.SalesRepresentativeId == currentUserId);
            ordersQuery = ordersQuery.Where(o => o.User.SalesRepresentativeId == currentUserId);
            paymentsQuery = paymentsQuery.Where(p =>
                p.User != null && p.User.SalesRepresentativeId == currentUserId);
        }

        var totalUsers     = await usersQuery.CountAsync(ct);
        var totalOrders    = await ordersQuery.CountAsync(ct);
        var pendingOrders  = await ordersQuery.CountAsync(o => o.Status == OrderStatus.Pending, ct);
        var pendingReturnRequests = await ordersQuery.CountAsync(o => o.Status == OrderStatus.ReturnRequested, ct);
        var totalRevenue   = await ordersQuery
            .Where(o => o.Status != OrderStatus.Cancelled && o.Status != OrderStatus.Returned)
            .SumAsync(o => o.TotalAmount, ct);
        var totalPayments  = await paymentsQuery.SumAsync(p => p.Amount, ct);
        
        var recentOrders   = await ordersQuery
            .Include(o => o.User)
            .OrderByDescending(o => o.CreatedAt)
            .Take(5)
            .Select(o => new {
                o.Id, o.OrderNumber, o.Status, o.TotalAmount, o.CreatedAt,
                CustomerName = o.User.FirstName + " " + o.User.LastName
            })
            .ToListAsync(ct);
            
        var lowStockSingle = await db.Products
            .Where(p => p.Status == 1 && !p.HasVariants && p.Stock < 10)
            .OrderBy(p => p.Stock)
            .Take(10)
            .Select(p => new { p.Id, p.Name, p.Code, p.Stock, IsVariant = false })
            .ToListAsync(ct);

        var lowStockVariants = await db.ProductVariants
            .Include(v => v.Product)
            .Where(v => v.Status == 1 && v.Product.Status == 1 && v.Stock < 10)
            .OrderBy(v => v.Stock)
            .Take(10)
            .Select(v => new {
                Id = v.ProductId,
                Name = v.Product.Name + " (" + v.VariantValue + ")",
                v.Code,
                v.Stock,
                IsVariant = true
            })
            .ToListAsync(ct);

        var lowStock = lowStockSingle
            .Concat(lowStockVariants)
            .OrderBy(x => x.Stock)
            .Take(10)
            .ToList();

        return Ok(new { success = true, data = new {
            totalProducts, totalVariants, totalSkus, totalUsers, totalOrders, pendingOrders, pendingReturnRequests,
            totalRevenue, totalPayments, recentOrders, lowStock
        }});
    }

    // ═══════════════════════════════════════════════════════════
    // PRODUCTS
    // ═══════════════════════════════════════════════════════════

    [HttpGet("products")]
    public async Task<IActionResult> GetProducts(
        [FromQuery] int? categoryId, [FromQuery] int? brandId,
        [FromQuery] bool? isNew, [FromQuery] bool? isFeatured, [FromQuery] bool? isDealOfTheDay,
        [FromQuery] string? search, [FromQuery] int page = 1, [FromQuery] int limit = 20,
        CancellationToken ct = default)
    {
        limit = Math.Clamp(limit, 1, 100);
        var result = await mediator.Send(
            new GetProductsQuery(categoryId, brandId, isNew, isFeatured, isDealOfTheDay, null, search, page, limit, ActiveOnly: false, SkipUserDiscounts: true), ct);
        return Ok(result);
    }

    [HttpPost("products")]
    public async Task<IActionResult> CreateProduct([FromBody] CreateProductDto dto, CancellationToken ct)
    {
        var result = await mediator.Send(new CreateProductCommand(dto), ct);
        return StatusCode(201, new { success = true, data = result });
    }

    [HttpPut("products/{id:int}")]
    public async Task<IActionResult> UpdateProduct(int id, [FromBody] UpdateProductDto dto, CancellationToken ct)
    {
        var result = await mediator.Send(new UpdateProductCommand(id, dto), ct);
        return Ok(new { success = true, data = result });
    }

    [HttpDelete("products/{id:int}")]
    public async Task<IActionResult> DeleteProduct(int id, CancellationToken ct)
    {
        await mediator.Send(new DeleteProductCommand(id), ct);
        return Ok(new { success = true, message = "Ürün silindi." });
    }

    // ─── PRODUCT VARIANTS CRUD ──────────────────────────────────

    [HttpPost("products/{productId:int}/variants")]
    public async Task<IActionResult> CreateProductVariant(int productId, [FromBody] AdminProductVariantDto dto, CancellationToken ct)
    {
        var product = await db.Products.Include(p => p.Variants).FirstOrDefaultAsync(p => p.Id == productId, ct);
        if (product is null) return NotFound(new { success = false, message = "Ürün bulunamadı." });

        var nextOrder = dto.DisplayOrder > 0
            ? dto.DisplayOrder
            : (product.Variants.Count > 0 ? product.Variants.Max(v => v.DisplayOrder) + 1 : 1);

        var variant = new ProductVariant
        {
            ProductId = productId,
            Code = dto.Code.Trim(),
            IntegrationCode = dto.IntegrationCode,
            Barcode = dto.Barcode,
            VariantName = string.IsNullOrWhiteSpace(dto.VariantName) ? "Ölçü" : dto.VariantName.Trim(),
            VariantValue = dto.VariantValue.Trim(),
            Price = dto.Price,
            DiscountedPrice = dto.DiscountedPrice > 0 ? dto.DiscountedPrice : dto.Price,
            Discount = dto.Discount,
            TaxRate = dto.TaxRate > 0 ? dto.TaxRate : product.TaxRate,
            Stock = Math.Max(0, dto.Stock),
            Currency = string.IsNullOrWhiteSpace(dto.Currency) ? product.Currency : dto.Currency.ToUpper(),
            DisplayOrder = nextOrder,
            Status = dto.Status,
            CreatedAt = DateTime.UtcNow,
            UpdatedAt = DateTime.UtcNow
        };

        db.ProductVariants.Add(variant);
        await db.SaveChangesAsync(ct);
        await SyncParentProductFromVariantsAsync(productId, ct);

        return StatusCode(201, new { success = true, data = new ProductVariantDto(
            variant.Id, variant.ProductId, variant.Code, variant.IntegrationCode, variant.Barcode,
            variant.VariantName, variant.VariantValue, variant.Stock, variant.Price, variant.DiscountedPrice,
            variant.Discount, variant.TaxRate, variant.Currency, variant.Status, variant.DisplayOrder
        )});
    }

    [HttpPut("products/variants/{variantId:int}")]
    public async Task<IActionResult> UpdateProductVariant(int variantId, [FromBody] AdminProductVariantDto dto, CancellationToken ct)
    {
        var variant = await db.ProductVariants.FirstOrDefaultAsync(v => v.Id == variantId, ct);
        if (variant is null) return NotFound(new { success = false, message = "Varyant bulunamadı." });

        variant.Code = dto.Code.Trim();
        variant.IntegrationCode = dto.IntegrationCode;
        variant.Barcode = dto.Barcode;
        variant.VariantName = string.IsNullOrWhiteSpace(dto.VariantName) ? "Ölçü" : dto.VariantName.Trim();
        variant.VariantValue = dto.VariantValue.Trim();
        variant.Price = dto.Price;
        variant.DiscountedPrice = dto.DiscountedPrice > 0 ? dto.DiscountedPrice : dto.Price;
        variant.Discount = dto.Discount;
        variant.TaxRate = dto.TaxRate > 0 ? dto.TaxRate : variant.TaxRate;
        variant.Stock = Math.Max(0, dto.Stock);
        variant.Currency = string.IsNullOrWhiteSpace(dto.Currency) ? variant.Currency : dto.Currency.ToUpper();
        variant.DisplayOrder = dto.DisplayOrder;
        variant.Status = dto.Status;
        variant.UpdatedAt = DateTime.UtcNow;

        await db.SaveChangesAsync(ct);
        await SyncParentProductFromVariantsAsync(variant.ProductId, ct);

        return Ok(new { success = true, data = new ProductVariantDto(
            variant.Id, variant.ProductId, variant.Code, variant.IntegrationCode, variant.Barcode,
            variant.VariantName, variant.VariantValue, variant.Stock, variant.Price, variant.DiscountedPrice,
            variant.Discount, variant.TaxRate, variant.Currency, variant.Status, variant.DisplayOrder
        )});
    }

    [HttpDelete("products/variants/{variantId:int}")]
    public async Task<IActionResult> DeleteProductVariant(int variantId, CancellationToken ct)
    {
        var variant = await db.ProductVariants.FirstOrDefaultAsync(v => v.Id == variantId, ct);
        if (variant is null) return NotFound(new { success = false, message = "Varyant bulunamadı." });

        var productId = variant.ProductId;
        db.ProductVariants.Remove(variant);
        await db.SaveChangesAsync(ct);
        await SyncParentProductFromVariantsAsync(productId, ct);

        return Ok(new { success = true, message = "Varyant silindi." });
    }

    private async Task SyncParentProductFromVariantsAsync(int productId, CancellationToken ct)
    {
        var product = await db.Products.Include(p => p.Variants).FirstOrDefaultAsync(p => p.Id == productId, ct);
        if (product is null) return;

        var activeVariants = product.Variants.Where(v => v.Status == 1).ToList();
        product.HasVariants = activeVariants.Count > 0;

        if (activeVariants.Count > 0)
        {
            product.Price = activeVariants.Min(v => v.Price);
            product.DiscountedPrice = activeVariants.Min(v => v.DiscountedPrice > 0 ? v.DiscountedPrice : v.Price);
            product.Stock = activeVariants.Sum(v => v.Stock);
        }

        product.UpdatedAt = DateTime.UtcNow;
        await db.SaveChangesAsync(ct);
    }

    [HttpPost("products/bulk-update")]
    public async Task<IActionResult> BulkUpdateProducts([FromBody] BulkUpdateProductsDto dto, CancellationToken ct)
    {
        var currentRole = currentUser.Role;
        if (currentRole != "SuperAdmin")
        {
            return Forbid("Bu işlemi yalnızca SuperAdmin gerçekleştirebilir.");
        }

        var query = db.Products.Include(p => p.Variants).AsQueryable();

        if (dto.CategoryId.HasValue)
        {
            var allCategories = await db.Categories
                .Select(c => new { c.Id, c.ParentCategoryId })
                .ToListAsync(ct);

            var categoryIds = new List<int> { dto.CategoryId.Value };
            for (int i = 0; i < categoryIds.Count; i++)
            {
                var currentId = categoryIds[i];
                foreach (var childId in allCategories.Where(c => c.ParentCategoryId == currentId).Select(c => c.Id))
                {
                    if (!categoryIds.Contains(childId))
                        categoryIds.Add(childId);
                }
            }

            query = query.Where(p => categoryIds.Contains(p.CategoryId));
        }

        if (dto.BrandId.HasValue)
        {
            query = query.Where(p => p.BrandId == dto.BrandId.Value);
        }

        var products = await query.ToListAsync(ct);
        if (products.Count == 0)
        {
            return Ok(new { success = true, message = "Güncellenecek ürün bulunamadı.", count = 0 });
        }

        var actionType = dto.ActionType.ToLowerInvariant();
        var valueType = dto.ValueType.ToLowerInvariant();

        foreach (var p in products)
        {
            switch (actionType)
            {
                case "price":
                    if (valueType == "percentage")
                    {
                        p.Price = Math.Round(p.Price * (1 + dto.Value / 100), 2);
                        if (p.DiscountedPrice > 0)
                            p.DiscountedPrice = Math.Round(p.DiscountedPrice * (1 + dto.Value / 100), 2);

                        foreach (var v in p.Variants)
                        {
                            v.Price = Math.Round(v.Price * (1 + dto.Value / 100), 2);
                            if (v.DiscountedPrice > 0)
                                v.DiscountedPrice = Math.Round(v.DiscountedPrice * (1 + dto.Value / 100), 2);
                            v.UpdatedAt = DateTime.UtcNow;
                        }
                    }
                    else // fixed
                    {
                        p.Price = Math.Max(0, Math.Round(p.Price + dto.Value, 2));
                        if (p.DiscountedPrice > 0)
                            p.DiscountedPrice = Math.Max(0, Math.Round(p.DiscountedPrice + dto.Value, 2));

                        foreach (var v in p.Variants)
                        {
                            v.Price = Math.Max(0, Math.Round(v.Price + dto.Value, 2));
                            if (v.DiscountedPrice > 0)
                                v.DiscountedPrice = Math.Max(0, Math.Round(v.DiscountedPrice + dto.Value, 2));
                            v.UpdatedAt = DateTime.UtcNow;
                        }
                    }
                    break;

                case "discount":
                    if (valueType == "percentage")
                    {
                        p.Discount = Math.Clamp(Math.Round(p.Discount * (1 + dto.Value / 100), 2), 0, 100);
                    }
                    else // set
                    {
                        p.Discount = Math.Clamp(Math.Round(dto.Value, 2), 0, 100);
                    }
                    p.DiscountedPrice = p.Discount > 0 ? Math.Round(p.Price * (1 - p.Discount / 100), 2) : 0;

                    foreach (var v in p.Variants)
                    {
                        v.Discount = valueType == "percentage"
                            ? Math.Clamp(Math.Round(v.Discount * (1 + dto.Value / 100), 2), 0, 100)
                            : Math.Clamp(Math.Round(dto.Value, 2), 0, 100);
                        v.DiscountedPrice = v.Discount > 0 ? Math.Round(v.Price * (1 - v.Discount / 100), 2) : v.Price;
                        v.UpdatedAt = DateTime.UtcNow;
                    }
                    break;

                case "stock":
                    if (p.Variants.Count > 0)
                    {
                        foreach (var v in p.Variants)
                        {
                            v.Stock = valueType == "add"
                                ? Math.Max(0, v.Stock + (int)dto.Value)
                                : Math.Max(0, (int)dto.Value);
                            v.UpdatedAt = DateTime.UtcNow;
                        }
                        p.Stock = p.Variants.Where(v => v.Status == 1).Sum(v => v.Stock);
                    }
                    else
                    {
                        p.Stock = valueType == "add"
                            ? Math.Max(0, p.Stock + (int)dto.Value)
                            : Math.Max(0, (int)dto.Value);
                    }
                    break;

                case "status":
                    if (dto.StatusValue.HasValue)
                    {
                        var st = dto.StatusValue.Value ? 1 : 0;
                        p.Status = st;
                        foreach (var v in p.Variants)
                        {
                            v.Status = st;
                            v.UpdatedAt = DateTime.UtcNow;
                        }
                    }
                    break;

                case "currency":
                    if (!string.IsNullOrWhiteSpace(dto.Currency))
                    {
                        var cur = dto.Currency.ToUpperInvariant();
                        p.Currency = cur;
                        foreach (var v in p.Variants)
                        {
                            v.Currency = cur;
                            v.UpdatedAt = DateTime.UtcNow;
                        }
                    }
                    break;
            }

            // Varyantlı ürünlerde ana ürün özet fiyatını en düşük aktif varyanttan senkronize et
            var activeVariants = p.Variants.Where(v => v.Status == 1).ToList();
            if (activeVariants.Count > 0 && (dto.ActionType.Equals("price", StringComparison.OrdinalIgnoreCase) || dto.ActionType.Equals("discount", StringComparison.OrdinalIgnoreCase)))
            {
                p.Price = activeVariants.Min(v => v.Price);
                p.DiscountedPrice = activeVariants.Min(v => v.DiscountedPrice > 0 ? v.DiscountedPrice : v.Price);
            }
            p.UpdatedAt = DateTime.UtcNow;
        }

        await db.SaveChangesAsync(ct);
        var updatedList = products.Select(p => new {
            p.Id,
            p.Code,
            p.Name,
            p.Price,
            p.Stock,
            p.Discount,
            p.Currency
        }).ToList();
        return Ok(new { success = true, message = $"{products.Count} adet ürün başarıyla güncellendi.", count = products.Count, products = updatedList });
    }

    // ═══════════════════════════════════════════════════════════
    // CATEGORIES
    // ═══════════════════════════════════════════════════════════

    [HttpGet("categories")]
    public async Task<IActionResult> GetCategories(CancellationToken ct)
    {
        var cats = await db.Categories
            .OrderBy(c => c.Name)
            .Select(c => new CategoryDto(c.Id, c.Name, c.Slug, c.Description, c.Icon,
                c.Products.Count, c.ParentCategoryId))
            .ToListAsync(ct);
        return Ok(new { success = true, data = cats });
    }

    [HttpPost("categories")]
    public async Task<IActionResult> CreateCategory([FromBody] CreateCategoryDto dto, CancellationToken ct)
    {
        var result = await mediator.Send(
            new CreateCategoryCommand(dto.Name, dto.Slug, dto.Description, dto.Icon, dto.ParentCategoryId), ct);
        return StatusCode(201, new { success = true, data = result });
    }

    [HttpPut("categories/{id:int}")]
    public async Task<IActionResult> UpdateCategory(int id, [FromBody] UpdateCategoryDto dto, CancellationToken ct)
    {
        var result = await mediator.Send(
            new UpdateCategoryCommand(id, dto.Name, dto.Slug, dto.Description, dto.Icon, dto.IsActive, dto.ParentCategoryId), ct);
        return Ok(new { success = true, data = result });
    }

    [HttpDelete("categories/{id:int}")]
    public async Task<IActionResult> DeleteCategory(int id, CancellationToken ct)
    {
        await mediator.Send(new DeleteCategoryCommand(id), ct);
        return Ok(new { success = true, message = "Kategori silindi." });
    }

    // ═══════════════════════════════════════════════════════════
    // USERS
    // ═══════════════════════════════════════════════════════════

    [HttpGet("users")]
    public async Task<IActionResult> GetUsers(
        [FromQuery] string? search, [FromQuery] int page = 1, [FromQuery] int limit = 20,
        CancellationToken ct = default)
    {
        var currentUserId = currentUser.UserId ?? 0;
        var isSuperAdmin = currentUser.Role == "SuperAdmin";

        limit = Math.Clamp(limit, 1, 100);
        var query = db.Users.AsQueryable();

        if (!isSuperAdmin)
        {
            query = query.Where(u => u.SalesRepresentativeId == currentUserId);
        }

        if (!string.IsNullOrWhiteSpace(search))
            query = query.Where(u =>
                u.FirstName.Contains(search) || u.LastName.Contains(search) ||
                u.Email.Contains(search) || (u.Company != null && u.Company.Contains(search)));

        var total = await query.CountAsync(ct);
        var users = await query
            .OrderByDescending(u => u.CreatedAt)
            .Skip((page - 1) * limit).Take(limit)
            .Select(u => new {
                u.Id, u.FirstName, u.LastName, u.Email, u.Phone,
                u.Company, u.City, u.Role, u.IsActive, u.GlobalDiscountRate, u.CurrentBalance, u.CreatedAt,
                CategoryDiscountCount = u.CategoryDiscounts.Count,
                SalesRepresentativeId = u.SalesRepresentativeId,
                SalesRepresentativeName = u.SalesRepresentative != null ? u.SalesRepresentative.FirstName + " " + u.SalesRepresentative.LastName : null
            })
            .ToListAsync(ct);

        return Ok(new { success = true, data = users, total, page, limit });
    }

    [HttpGet("users/{id:int}")]
    public async Task<IActionResult> GetUser(int id, CancellationToken ct)
    {
        var currentUserId = currentUser.UserId ?? 0;
        var isSuperAdmin = currentUser.Role == "SuperAdmin";

        var query = db.Users
            .Include(u => u.Orders)
            .Include(u => u.CategoryDiscounts)
                .ThenInclude(cd => cd.Category)
            .Where(u => u.Id == id);

        if (!isSuperAdmin)
        {
            query = query.Where(u => u.SalesRepresentativeId == currentUserId);
        }

        var user = await query.FirstOrDefaultAsync(ct);

        if (user is null) return NotFound(new { success = false, message = "Kullanıcı bulunamadı veya yetkiniz yok." });
        return Ok(new { success = true, data = new {
            user.Id, user.FirstName, user.LastName, user.Email, user.Phone,
            user.Company, user.Address, user.City, user.Role, user.IsActive,
            user.GlobalDiscountRate, user.CurrentBalance, user.CreatedAt,
            SalesRepresentativeId = user.SalesRepresentativeId,
            OrderCount = user.Orders.Count,
            CategoryDiscounts = user.CategoryDiscounts.Select(cd => new {
                cd.CategoryId,
                CategoryName = cd.Category != null ? cd.Category.Name : null,
                cd.DiscountRate
            }).ToList()
        }});
    }

    [HttpPut("users/{id:int}")]
    public async Task<IActionResult> UpdateUser(int id, [FromBody] AdminUpdateUserDto dto, CancellationToken ct)
    {
        var currentUserId = currentUser.UserId ?? 0;
        var isSuperAdmin = currentUser.Role == "SuperAdmin";

        var user = await db.Users.FindAsync([id], ct);
        if (user is null) return NotFound(new { success = false, message = "Kullanıcı bulunamadı." });

        if (!isSuperAdmin && user.SalesRepresentativeId != currentUserId)
            return Forbid();

        user.FirstName = dto.FirstName;
        user.LastName  = dto.LastName;
        user.Phone     = dto.Phone;
        user.Company   = dto.Company;
        user.City      = dto.City;
        user.Address   = dto.Address;
        user.Role      = dto.Role;
        user.IsActive  = dto.IsActive;
        user.GlobalDiscountRate = dto.GlobalDiscountRate;
        user.SalesRepresentativeId = dto.SalesRepresentativeId;
        user.CurrentBalance = dto.CurrentBalance;
        user.UpdatedAt = DateTime.UtcNow;

        // Update category discounts
        var existingDiscounts = await db.UserCategoryDiscounts.Where(cd => cd.UserId == id).ToListAsync(ct);
        db.UserCategoryDiscounts.RemoveRange(existingDiscounts);

        if (dto.CategoryDiscounts != null && dto.CategoryDiscounts.Count > 0)
        {
            foreach (var item in dto.CategoryDiscounts)
            {
                if (item.CategoryId > 0 && item.DiscountRate > 0)
                {
                    db.UserCategoryDiscounts.Add(new UserCategoryDiscount
                    {
                        UserId = id,
                        CategoryId = item.CategoryId,
                        DiscountRate = Math.Clamp(item.DiscountRate, 0, 100),
                        CreatedAt = DateTime.UtcNow,
                        UpdatedAt = DateTime.UtcNow
                    });
                }
            }
        }

        await db.SaveChangesAsync(ct);
        return Ok(new { success = true, message = "Kullanıcı güncellendi." });
    }

    [HttpDelete("users/{id:int}")]
    public async Task<IActionResult> DeleteUser(int id, CancellationToken ct)
    {
        var currentUserId = currentUser.UserId ?? 0;
        var isSuperAdmin = currentUser.Role == "SuperAdmin";

        var user = await db.Users.FindAsync([id], ct);
        if (user is null) return NotFound(new { success = false, message = "Kullanıcı bulunamadı." });

        if (!isSuperAdmin && user.SalesRepresentativeId != currentUserId)
            return Forbid();

        // Soft delete — tamamen silmek yerine pasif yap
        user.IsActive  = false;
        user.UpdatedAt = DateTime.UtcNow;
        await db.SaveChangesAsync(ct);
        return Ok(new { success = true, message = "Kullanıcı pasif yapıldı." });
    }

    [HttpPost("users")]
    public async Task<IActionResult> CreateUser([FromBody] AdminCreateUserDto dto, CancellationToken ct)
    {
        var isSuperAdmin = currentUser.Role == "SuperAdmin";
        if (!isSuperAdmin)
            return Forbid();

        var exists = await db.Users.AnyAsync(u => u.Email == dto.Email, ct);
        if (exists)
            return BadRequest(new { success = false, message = "Bu e-posta adresi zaten kullanımda." });

        var user = new User
        {
            FirstName = dto.FirstName,
            LastName = dto.LastName,
            Email = dto.Email.ToLowerInvariant().Trim(),
            PasswordHash = passwordHasher.Hash(dto.Password),
            Phone = dto.Phone,
            Company = dto.Company,
            City = dto.City,
            Address = dto.Address,
            Role = dto.Role,
            IsActive = true,
            GlobalDiscountRate = dto.GlobalDiscountRate,
            SalesRepresentativeId = dto.SalesRepresentativeId,
            CurrentBalance = dto.CurrentBalance,
            CreatedAt = DateTime.UtcNow,
            UpdatedAt = DateTime.UtcNow
        };

        if (dto.CategoryDiscounts != null && dto.CategoryDiscounts.Count > 0)
        {
            foreach (var item in dto.CategoryDiscounts)
            {
                if (item.CategoryId > 0 && item.DiscountRate > 0)
                {
                    user.CategoryDiscounts.Add(new UserCategoryDiscount
                    {
                        CategoryId = item.CategoryId,
                        DiscountRate = Math.Clamp(item.DiscountRate, 0, 100),
                        CreatedAt = DateTime.UtcNow,
                        UpdatedAt = DateTime.UtcNow
                    });
                }
            }
        }

        db.Users.Add(user);

        if (dto.Role == UserRole.Customer)
        {
            var cart = new Cart { User = user };
            db.Carts.Add(cart);
        }

        await db.SaveChangesAsync(ct);
        return StatusCode(201, new { success = true, message = "Kullanıcı başarıyla oluşturuldu.", data = new { user.Id } });
    }

    // ═══════════════════════════════════════════════════════════
    // ORDERS
    // ═══════════════════════════════════════════════════════════

    [HttpGet("orders")]
    public async Task<IActionResult> GetOrders(
        [FromQuery] int? status, [FromQuery] string? search,
        [FromQuery] int page = 1, [FromQuery] int limit = 20,
        CancellationToken ct = default)
    {
        var currentUserId = currentUser.UserId ?? 0;
        var isSuperAdmin = currentUser.Role == "SuperAdmin";

        limit = Math.Clamp(limit, 1, 100);
        var query = db.Orders.Include(o => o.User).Include(o => o.OrderItems).AsQueryable();

        if (!isSuperAdmin)
        {
            query = query.Where(o => o.User.SalesRepresentativeId == currentUserId);
        }

        if (status.HasValue)
            query = query.Where(o => (int)o.Status == status.Value);

        if (!string.IsNullOrWhiteSpace(search))
            query = query.Where(o =>
                o.OrderNumber.Contains(search) ||
                o.User.Email.Contains(search) ||
                o.User.FirstName.Contains(search) ||
                o.User.LastName.Contains(search) ||
                (o.User.Company != null && o.User.Company.Contains(search)) ||
                o.OrderItems.Any(i => i.ProductName.Contains(search) || (i.ProductCode != null && i.ProductCode.Contains(search))));

        var total = await query.CountAsync(ct);
        var orders = await query
            .OrderByDescending(o => o.CreatedAt)
            .Skip((page - 1) * limit).Take(limit)
            .ToListAsync(ct);

        var dto = orders.Select(o => new {
            o.Id, o.OrderNumber, o.Status,
            StatusLabel = GetOrderStatusLabel(o.Status),
            o.TotalAmount, o.ShippingAddress, o.Notes, o.CreatedAt,
            CustomerName = o.User != null ? o.User.FirstName + " " + o.User.LastName : "Müşteri",
            CustomerEmail = o.User != null ? o.User.Email : "",
            Items = o.OrderItems.Select(i => new {
                i.Id, i.ProductId, i.ProductVariantId, i.ProductName, i.ProductCode, i.VariantValue, i.Quantity, i.UnitPrice,
                Status = (int)i.Status,
                StatusLabel = GetOrderItemStatusLabel(i.Status),
                LineTotal = i.Quantity * i.UnitPrice
            })
        });

        return Ok(new { success = true, data = dto, total, page, limit });
    }

    [HttpPatch("orders/{id:int}/status")]
    public async Task<IActionResult> UpdateOrderStatus(int id, [FromBody] UpdateOrderStatusDto dto, CancellationToken ct)
    {
        var result = await mediator.Send(new UpdateOrderStatusCommand(id, dto.Status), ct);
        return Ok(new { success = true, data = result });
    }

    [HttpPatch("orders/items/{itemId:int}/status")]
    public async Task<IActionResult> UpdateOrderItemStatus(int itemId, [FromBody] UpdateOrderItemStatusRequest request, CancellationToken ct)
    {
        var item = await db.OrderItems.Include(i => i.Order).ThenInclude(o => o.User).FirstOrDefaultAsync(i => i.Id == itemId, ct);
        if (item is null) return NotFound(new { success = false, message = "Sipariş kalemi bulunamadı." });

        var oldStatus = item.Status;
        var newStatus = request.Status;

        var wasCancelled = oldStatus == ASK.Domain.Enums.OrderItemStatus.Cancelled;
        var isNowCancelled = newStatus == ASK.Domain.Enums.OrderItemStatus.Cancelled;

        item.Status = newStatus;
        item.UpdatedAt = DateTime.UtcNow;

        var order = item.Order;

        // Sipariş aktifse kalem iptal/geri alma işleminde stokları da güncelle
        if (order.Status != OrderStatus.Cancelled && order.Status != OrderStatus.Returned && wasCancelled != isNowCancelled)
        {
            var delta = isNowCancelled ? item.Quantity : -item.Quantity;
            if (item.ProductVariantId.HasValue)
            {
                var variant = await db.ProductVariants.FindAsync([item.ProductVariantId.Value], ct);
                if (variant != null)
                {
                    variant.Stock = Math.Max(0, variant.Stock + delta);
                }
            }
            var product = await db.Products.FindAsync([item.ProductId], ct);
            if (product != null)
            {
                product.Stock = Math.Max(0, product.Stock + delta);
            }
        }

        var allItems = await db.OrderItems.Where(i => i.OrderId == order.Id).ToListAsync(ct);

        // Calculate total for active (Approved / Pending) items
        var newTotalAmount = allItems
            .Where(i => i.Status == ASK.Domain.Enums.OrderItemStatus.Approved || i.Status == ASK.Domain.Enums.OrderItemStatus.Pending)
            .Sum(i => i.Quantity * i.UnitPrice);

        var difference = newTotalAmount - order.TotalAmount;
        order.TotalAmount = newTotalAmount;
        order.UpdatedAt = DateTime.UtcNow;

        if (order.Status != OrderStatus.Cancelled && order.Status != OrderStatus.Returned && order.User != null)
        {
            order.User.CurrentBalance -= difference;
        }

        await db.SaveChangesAsync(ct);

        return Ok(new {
            success = true,
            message = $"Kalem durumu '{GetOrderItemStatusLabel(newStatus)}' olarak güncellendi.",
            orderTotal = order.TotalAmount,
            itemStatus = (int)newStatus,
            itemStatusLabel = GetOrderItemStatusLabel(newStatus)
        });
    }

    private static string GetOrderItemStatusLabel(ASK.Domain.Enums.OrderItemStatus status) => status switch
    {
        ASK.Domain.Enums.OrderItemStatus.Pending => "Beklemede",
        ASK.Domain.Enums.OrderItemStatus.Approved => "Onaylandı",
        ASK.Domain.Enums.OrderItemStatus.Cancelled => "İptal",
        _ => "Onaylandı"
    };

    [HttpDelete("orders/{id:int}")]
    public async Task<IActionResult> DeleteOrder(int id, CancellationToken ct)
    {
        var order = await db.Orders.Include(o => o.OrderItems).Include(o => o.User).FirstOrDefaultAsync(o => o.Id == id, ct);
        if (order is null) return NotFound(new { success = false, message = "Sipariş bulunamadı." });

        // İptal veya iade edilmemiş bir sipariş siliniyorsa, bakiyeyi iade et ve stokları geri ekle
        if (order.Status != OrderStatus.Cancelled && order.Status != OrderStatus.Returned)
        {
            if (order.User != null)
            {
                order.User.CurrentBalance += order.TotalAmount;
            }
            foreach (var item in order.OrderItems)
            {
                if (item.ProductVariantId.HasValue)
                {
                    var variant = await db.ProductVariants.FindAsync([item.ProductVariantId.Value], ct);
                    if (variant != null)
                    {
                        variant.Stock += item.Quantity;
                    }
                }
                var product = await db.Products.FindAsync([item.ProductId], ct);
                if (product != null)
                {
                    product.Stock += item.Quantity;
                }
            }
        }

        // Delete items explicitly
        if (order.OrderItems.Any())
        {
            db.OrderItems.RemoveRange(order.OrderItems);
        }

        db.Orders.Remove(order);
        await db.SaveChangesAsync(ct);

        return Ok(new { success = true, message = "Sipariş ve ilişkili tüm kayıtlar silindi. Cari bakiye güncellendi." });
    }

    [HttpDelete("orders/{orderId:int}/items/{itemId:int}")]
    public async Task<IActionResult> DeleteOrderItem(int orderId, int itemId, CancellationToken ct)
    {
        var order = await db.Orders.Include(o => o.OrderItems).Include(o => o.User).FirstOrDefaultAsync(o => o.Id == orderId, ct);
        if (order is null) return NotFound(new { success = false, message = "Sipariş bulunamadı." });

        var item = order.OrderItems.FirstOrDefault(i => i.Id == itemId);
        if (item is null) return NotFound(new { success = false, message = "Sipariş kalemi bulunamadı." });

        var itemTotal = item.Quantity * item.UnitPrice;

        // Ürün ve varyant stoğunu geri iade et
        if (item.ProductVariantId.HasValue)
        {
            var variant = await db.ProductVariants.FindAsync([item.ProductVariantId.Value], ct);
            if (variant != null)
            {
                variant.Stock += item.Quantity;
            }
        }
        var product = await db.Products.FindAsync([item.ProductId], ct);
        if (product != null)
        {
            product.Stock += item.Quantity;
        }

        db.OrderItems.Remove(item);
        
        // Sipariş toplam tutarını yeniden hesapla
        order.TotalAmount = order.OrderItems.Where(i => i.Id != itemId).Sum(i => i.Quantity * i.UnitPrice);
        order.UpdatedAt = DateTime.UtcNow;

        // Sipariş iptal durumunda değilse, çıkarılan ürünün tutarını müşterinin cari bakiyesine iade et
        if (order.Status != OrderStatus.Cancelled && order.User != null)
        {
            order.User.CurrentBalance += itemTotal;
        }

        await db.SaveChangesAsync(ct);

        return Ok(new { 
            success = true, 
            message = "Sipariş kalemi silindi, stok iade edildi ve cari bakiye güncellendi.",
            data = new {
                order.TotalAmount,
                UserBalance = order.User?.CurrentBalance
            }
        });
    }

    // ═══════════════════════════════════════════════════════════
    // PAYMENTS
    // ═══════════════════════════════════════════════════════════

    [HttpGet("payments")]
    public async Task<IActionResult> GetPayments(
        [FromQuery] int? method, [FromQuery] int? status,
        [FromQuery] string? search, [FromQuery] DateTime? from, [FromQuery] DateTime? to,
        [FromQuery] int page = 1, [FromQuery] int limit = 20,
        CancellationToken ct = default)
    {
        var currentUserId = currentUser.UserId ?? 0;
        var isSuperAdmin = currentUser.Role == "SuperAdmin";

        limit = Math.Clamp(limit, 1, 100);
        var query = db.Payments
            .Include(p => p.User)
            .AsQueryable();

        if (!isSuperAdmin)
        {
            query = query.Where(p => p.User != null && p.User.SalesRepresentativeId == currentUserId);
        }

        if (method.HasValue) query = query.Where(p => (int)p.Method == method.Value);
        if (status.HasValue) query = query.Where(p => (int)p.Status == status.Value);
        if (from.HasValue)   query = query.Where(p => p.PaidAt >= from.Value);
        if (to.HasValue)     query = query.Where(p => p.PaidAt <= to.Value);
        if (!string.IsNullOrWhiteSpace(search))
            query = query.Where(p =>
                p.PaymentNumber.Contains(search) ||
                (p.Reference != null && p.Reference.Contains(search)));

        var total = await query.CountAsync(ct);
        var totalAmount = await query.SumAsync(p => p.Amount, ct);
        var payments = await query
            .OrderByDescending(p => p.PaidAt)
            .Skip((page - 1) * limit).Take(limit)
            .Select(p => new {
                p.Id, p.PaymentNumber, p.Amount, p.Method, p.Status,
                MethodLabel = GetPaymentMethodLabel(p.Method),
                StatusLabel = GetPaymentStatusLabel(p.Status),
                p.Description, p.Reference, p.PaidAt,
                p.UserId,
                CustomerName = p.User != null ? p.User.FirstName + " " + p.User.LastName : null
            })
            .ToListAsync(ct);

        return Ok(new { success = true, data = payments, total, totalAmount, page, limit });
    }

    [HttpPost("payments")]
    public async Task<IActionResult> CreatePayment([FromBody] CreatePaymentDto dto, CancellationToken ct)
    {
        if (!dto.UserId.HasValue)
        {
            return BadRequest(new { success = false, message = "Ödeme bir müşteri ile ilişkilendirilmelidir." });
        }

        var count = await db.Payments.CountAsync(ct) + 1;
        var payment = new Payment
        {
            PaymentNumber = $"PAY-{DateTime.UtcNow:yyyyMMdd}-{count:D5}",
            Amount      = dto.Amount,
            Method      = dto.Method,
            Status      = dto.Status,
            Description = dto.Description,
            Reference   = dto.Reference,
            PaidAt      = dto.PaidAt ?? DateTime.UtcNow,
            UserId      = dto.UserId.Value,
        };
        db.Payments.Add(payment);
        await db.SaveChangesAsync(ct);
        return StatusCode(201, new { success = true, data = new { payment.Id, payment.PaymentNumber } });
    }

    [HttpPut("payments/{id:int}")]
    public async Task<IActionResult> UpdatePayment(int id, [FromBody] CreatePaymentDto dto, CancellationToken ct)
    {
        if (!dto.UserId.HasValue)
        {
            return BadRequest(new { success = false, message = "Ödeme bir müşteri ile ilişkilendirilmelidir." });
        }

        var payment = await db.Payments.FindAsync(new object[] { id }, ct);
        if (payment is null) return NotFound(new { success = false, message = "Ödeme bulunamadı." });

        payment.Amount      = dto.Amount;
        payment.Method      = dto.Method;
        payment.Status      = dto.Status;
        payment.Description = dto.Description;
        payment.Reference   = dto.Reference;
        payment.PaidAt      = dto.PaidAt ?? payment.PaidAt;
        payment.UserId      = dto.UserId.Value;
        payment.UpdatedAt   = DateTime.UtcNow;

        await db.SaveChangesAsync(ct);
        return Ok(new { success = true, message = "Ödeme güncellendi." });
    }

    [HttpDelete("payments/{id:int}")]
    public async Task<IActionResult> DeletePayment(int id, CancellationToken ct)
    {
        var payment = await db.Payments.FindAsync([id], ct);
        if (payment is null) return NotFound(new { success = false, message = "Ödeme bulunamadı." });
        db.Payments.Remove(payment);
        await db.SaveChangesAsync(ct);
        return Ok(new { success = true, message = "Ödeme silindi." });
    }

    // ═══════════════════════════════════════════════════════════
    // Helpers
    // ═══════════════════════════════════════════════════════════
    private static string GetOrderStatusLabel(OrderStatus s) => s switch {
        OrderStatus.Pending         => "Beklemede",
        OrderStatus.Confirmed       => "Onaylandı",
        OrderStatus.Shipped         => "Kargoda",
        OrderStatus.Delivered       => "Teslim Edildi",
        OrderStatus.Cancelled       => "İptal Edildi",
        OrderStatus.ReturnRequested => "İade Talebi",
        OrderStatus.Returned        => "İade Edildi",
        _ => "Bilinmiyor"
    };

    private static string GetPaymentMethodLabel(PaymentMethod m) => m switch {
        PaymentMethod.Cash         => "Nakit",
        PaymentMethod.CreditCard   => "Kredi Kartı",
        PaymentMethod.VirtualPos   => "Sanal POS",
        PaymentMethod.BankTransfer => "Havale/EFT",
        PaymentMethod.Check        => "Çek",
        _ => "Diğer"
    };

    private static string GetPaymentStatusLabel(PaymentStatus s) => s switch {
        PaymentStatus.Pending   => "Beklemede",
        PaymentStatus.Completed => "Tamamlandı",
        PaymentStatus.Failed    => "Başarısız",
        PaymentStatus.Refunded  => "İade Edildi",
        _ => "Bilinmiyor"
    };

    [HttpGet("sales-representatives")]
    public async Task<IActionResult> GetSalesRepresentatives(CancellationToken ct)
    {
        var admins = await db.Users
            .Where(u => u.Role == UserRole.Admin || u.Role == UserRole.SuperAdmin)
            .OrderBy(u => u.FirstName).ThenBy(u => u.LastName)
            .Select(u => new { u.Id, u.FirstName, u.LastName, u.Email })
            .ToListAsync(ct);
        return Ok(new { success = true, data = admins });
    }

    [HttpGet("sales-representatives/performances")]
    [Authorize(Roles = "SuperAdmin")]
    public async Task<IActionResult> GetSalesRepresentativePerformances(CancellationToken ct)
    {
        var admins = await db.Users
            .Where(u => u.Role == UserRole.Admin || u.Role == UserRole.SuperAdmin)
            .OrderBy(u => u.FirstName).ThenBy(u => u.LastName)
            .ToListAsync(ct);

        var result = new List<object>();

        foreach (var admin in admins)
        {
            var totalClients = await db.Users
                .CountAsync(u => u.SalesRepresentativeId == admin.Id, ct);

            var totalOrders = await db.Orders
                .CountAsync(o => o.User.SalesRepresentativeId == admin.Id, ct);

            var totalSales = await db.Orders
                .Where(o => o.User.SalesRepresentativeId == admin.Id && o.Status != OrderStatus.Cancelled && o.Status != OrderStatus.Returned)
                .SumAsync(o => o.TotalAmount, ct);

            var totalPayments = await db.Payments
                .Where(p => p.Status == PaymentStatus.Completed &&
                    p.User != null && p.User.SalesRepresentativeId == admin.Id)
                .SumAsync(p => p.Amount, ct);

            result.Add(new {
                admin.Id,
                FullName = admin.FirstName + " " + admin.LastName,
                admin.Email,
                Role = admin.Role.ToString(),
                TotalClients = totalClients,
                TotalOrders = totalOrders,
                TotalSales = totalSales,
                TotalPayments = totalPayments
            });
        }

        return Ok(new { success = true, data = result });
    }
}

// ─── DTOs (yalnızca Admin'e özel) ─────────────────────────────────────────────

public record UserCategoryDiscountItemDto(int CategoryId, string? CategoryName, decimal DiscountRate);

public record AdminUpdateUserDto(
    string FirstName, string LastName,
    string? Phone, string? Company, string? City, string? Address,
    UserRole Role, bool IsActive, decimal GlobalDiscountRate, int? SalesRepresentativeId,
    decimal CurrentBalance,
    List<UserCategoryDiscountItemDto>? CategoryDiscounts
);

public record AdminCreateUserDto(
    string FirstName, string LastName,
    string Email, string Password,
    string? Phone, string? Company, string? City, string? Address,
    UserRole Role, decimal GlobalDiscountRate, int? SalesRepresentativeId,
    decimal CurrentBalance,
    List<UserCategoryDiscountItemDto>? CategoryDiscounts
);

public record CreatePaymentDto(
    decimal Amount,
    PaymentMethod Method,
    PaymentStatus Status,
    string? Description,
    string? Reference,
    DateTime? PaidAt,
    int? OrderId,
    int? UserId
);

public record BulkUpdateProductsDto(
    int? CategoryId,
    int? BrandId,
    string ActionType,
    decimal Value,
    string ValueType,
    bool? StatusValue,
    string? Currency
);

public record UpdateOrderItemStatusRequest(ASK.Domain.Enums.OrderItemStatus Status);

public record AdminProductVariantDto(
    string Code,
    string? IntegrationCode,
    string? Barcode,
    string VariantName,
    string VariantValue,
    decimal Price,
    decimal DiscountedPrice,
    decimal Discount,
    decimal TaxRate,
    int Stock,
    string Currency,
    int DisplayOrder = 0,
    int Status = 1
);
