using Dapper;
using Npgsql;
using Viper.Contracts;

namespace Viper.Api;

internal static class AdminEndpoints
{
    public static void MapAdministration(this RouteGroupBuilder api)
    {
        var admin = api.MapGroup("/admin").RequireAuthorization("Admin").WithTags("Администрирование");

        admin.MapPost("/products", (ProductChange product, NpgsqlDataSource db, IWebHostEnvironment env) =>
            SaveProductAsync(null, product, db, env));
        admin.MapPut("/products/{id:int}", (int id, ProductChange product, NpgsqlDataSource db, IWebHostEnvironment env) =>
            SaveProductAsync(id, product, db, env));
        admin.MapGet("/product-images", (IWebHostEnvironment env) =>
            Directory.EnumerateFiles(Path.Combine(env.WebRootPath, "products"))
                .Where(path => IsImageName(Path.GetFileName(path)))
                .Select(Path.GetFileName).Order().ToArray());

        admin.MapPost("/categories", (CategoryChange category, NpgsqlDataSource db) => SaveCategoryAsync(null, category, db));
        admin.MapPut("/categories/{id:int}", (int id, CategoryChange category, NpgsqlDataSource db) =>
            SaveCategoryAsync(id, category, db));

        admin.MapGet("/pickup-points", async (NpgsqlDataSource db) =>
        {
            await using var connection = await db.OpenConnectionAsync();
            return await connection.QueryAsync<PickupPoint>(
                "SELECT id, name, address, is_active AS IsActive FROM pickup_points ORDER BY name");
        });
        admin.MapPost("/pickup-points", (PickupChange point, NpgsqlDataSource db) => SavePickupAsync(null, point, db));
        admin.MapPut("/pickup-points/{id:int}", (int id, PickupChange point, NpgsqlDataSource db) =>
            SavePickupAsync(id, point, db));

        admin.MapGet("/orders", (bool? oldestFirst, OrderService service) => service.ListAsync(null, oldestFirst == true));
        admin.MapGet("/orders/{id:int}", (int id, OrderService service) => service.GetAsync(id, null));
        admin.MapGet("/order-statuses", async (NpgsqlDataSource db) =>
        {
            await using var connection = await db.OpenConnectionAsync();
            return await connection.QueryAsync<OrderStatus>("SELECT id::int, name FROM order_statuses ORDER BY id");
        });
        admin.MapPut("/orders/{id:int}/status", async (int id, StatusChange status, OrderService service) =>
        {
            await service.UpdateStatusAsync(id, status.StatusId);
            return Results.NoContent();
        });
    }

    private static async Task<IResult> SaveProductAsync(int? id, ProductChange product, NpgsqlDataSource db,
        IWebHostEnvironment env)
    {
        var name = RequestError.Text(product.Name, "Название", 120);
        var description = RequestError.Text(product.Description, "Описание", 2000);
        var imageFile = RequestError.Text(product.ImageFile, "Фото", 120);
        if (!IsImageName(imageFile) || !File.Exists(Path.Combine(env.WebRootPath, "products", imageFile)))
            throw new RequestError("Выберите файл изображения из проекта.");
        if (product.Price is <= 0 or > 9_999_999_999.99m || decimal.Round(product.Price, 2) != product.Price ||
            product.Stock < 0 || product.UnitsPerPack <= 0)
            throw new RequestError("Проверьте цену, остаток и размер упаковки.");

        await using var connection = await db.OpenConnectionAsync();
        if (!await connection.ExecuteScalarAsync<bool>(
            "SELECT EXISTS(SELECT 1 FROM categories WHERE id = @CategoryId)", new { product.CategoryId }))
            throw new RequestError("Выберите существующую категорию.");

        var values = new { id, product.CategoryId, name, description, imageFile, product.Price,
            product.Stock, product.UnitsPerPack, product.IsActive };
        return await SaveAsync(connection, id, "/api/products", values,
            """
            INSERT INTO products(category_id, name, description, image_file, price, stock, units_per_pack, is_active)
            VALUES (@CategoryId, @name, @description, @imageFile, @Price, @Stock, @UnitsPerPack, @IsActive) RETURNING id
            """,
            """
            UPDATE products SET category_id = @CategoryId, name = @name, description = @description,
                image_file = @imageFile, price = @Price, stock = @Stock,
                units_per_pack = @UnitsPerPack, is_active = @IsActive WHERE id = @id
            """);
    }

    private static bool IsImageName(string name) =>
        name == Path.GetFileName(name) && !name.Contains('\\') &&
        Path.GetExtension(name).ToLowerInvariant() is ".jpg" or ".jpeg" or ".png";

    private static async Task<IResult> SaveCategoryAsync(int? id, CategoryChange category, NpgsqlDataSource db)
    {
        var name = RequestError.Text(category.Name, "Категория", 100);
        await using var connection = await db.OpenConnectionAsync();
        return await SaveAsync(connection, id, null, new { id, name },
            "INSERT INTO categories(name) VALUES (@name) RETURNING id",
            "UPDATE categories SET name = @name WHERE id = @id");
    }

    private static async Task<IResult> SavePickupAsync(int? id, PickupChange point, NpgsqlDataSource db)
    {
        var name = RequestError.Text(point.Name, "Название ПВЗ", 100);
        var address = RequestError.Text(point.Address, "Адрес ПВЗ", 300);
        await using var connection = await db.OpenConnectionAsync();
        return await SaveAsync(connection, id, null, new { id, name, address, point.IsActive },
            "INSERT INTO pickup_points(name, address, is_active) VALUES (@name, @address, @IsActive) RETURNING id",
            "UPDATE pickup_points SET name = @name, address = @address, is_active = @IsActive WHERE id = @id");
    }

    private static async Task<IResult> SaveAsync(NpgsqlConnection connection, int? id, string? resource,
        object values, string insertSql, string updateSql)
    {
        if (id is null)
        {
            var createdId = await connection.ExecuteScalarAsync<int>(insertSql, values);
            return Results.Created(resource is null ? null : $"{resource}/{createdId}", new { id = createdId });
        }

        if (await connection.ExecuteAsync(updateSql, values) == 0)
            throw RequestError.NotFound("Запись не найдена.");
        return Results.NoContent();
    }
}
