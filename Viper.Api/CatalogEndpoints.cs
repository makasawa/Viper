using System.Security.Claims;
using Dapper;
using Npgsql;
using Viper.Contracts;

namespace Viper.Api;

internal static class CatalogEndpoints
{
    internal const string ProductSelect =
        """
        SELECT p.id, p.category_id AS CategoryId, c.name AS Category, p.name, p.description,
               p.image_file AS ImageFile, p.price, p.stock, p.units_per_pack AS UnitsPerPack,
               p.is_active AS IsActive,
               (SELECT round(avg(r.rating), 1) FROM reviews r WHERE r.product_id = p.id) AS Rating
        FROM products p JOIN categories c ON c.id = p.category_id

        """;

    public static void MapCatalog(this RouteGroupBuilder api)
    {
        api.MapGet("/products", ProductsAsync).WithTags("Каталог");
        api.MapGet("/products/{id:int}", ProductAsync).WithTags("Каталог");
        api.MapGet("/categories", async (NpgsqlDataSource db) =>
        {
            await using var connection = await db.OpenConnectionAsync();
            return await connection.QueryAsync<Category>("SELECT id, name FROM categories ORDER BY name");
        }).WithTags("Каталог");
        api.MapGet("/pickup-points", async (NpgsqlDataSource db) =>
        {
            await using var connection = await db.OpenConnectionAsync();
            return await connection.QueryAsync<PickupPoint>(
                "SELECT id, name, address, is_active AS IsActive FROM pickup_points WHERE is_active ORDER BY name");
        }).WithTags("Каталог");

        var reviews = api.MapGroup("/products/{id:int}/reviews").WithTags("Отзывы");
        reviews.MapGet("", ReviewsAsync);
        reviews.MapPut("", WriteReviewAsync).RequireAuthorization();
        reviews.MapDelete("/{userId:int}", DeleteReviewAsync).RequireAuthorization("Admin");
    }

    private static async Task<IEnumerable<Product>> ProductsAsync(string? search, int? categoryId,
        decimal? minPrice, decimal? maxPrice, NpgsqlDataSource db)
    {
        if (minPrice < 0 || maxPrice < 0 || minPrice > maxPrice)
            throw new RequestError("Проверьте диапазон цен.");
        var term = search?.Trim() ?? "";
        if (term.Length > 120)
            throw new RequestError("Запрос поиска слишком длинный.");

        await using var connection = await db.OpenConnectionAsync();
        return await connection.QueryAsync<Product>(ProductSelect +
            """
            WHERE (@term = '' OR strpos(lower(p.name), lower(@term)) > 0)
              AND (CAST(@categoryId AS integer) IS NULL OR p.category_id = @categoryId)
              AND (CAST(@minPrice AS numeric) IS NULL OR p.price >= @minPrice)
              AND (CAST(@maxPrice AS numeric) IS NULL OR p.price <= @maxPrice)
            ORDER BY p.is_active DESC, p.id
            """, new { term, categoryId, minPrice, maxPrice });
    }

    private static async Task<Product> ProductAsync(int id, NpgsqlDataSource db)
    {
        await using var connection = await db.OpenConnectionAsync();
        return await connection.QuerySingleOrDefaultAsync<Product>(ProductSelect + "WHERE p.id = @id", new { id })
            ?? throw RequestError.NotFound("Товар не найден.");
    }

    private static async Task<IEnumerable<Review>> ReviewsAsync(int id, NpgsqlDataSource db)
    {
        await using var connection = await db.OpenConnectionAsync();
        await EnsureProductAsync(connection, id);
        return await connection.QueryAsync<Review>(
            """
            SELECT r.user_id AS UserId, u.login, r.rating::int AS Rating, r.comment, r.created_at AS CreatedAt
            FROM reviews r JOIN users u ON u.id = r.user_id
            WHERE r.product_id = @id ORDER BY r.created_at DESC, r.user_id
            """, new { id });
    }

    private static async Task<IResult> WriteReviewAsync(int id, ReviewChange request, ClaimsPrincipal user, NpgsqlDataSource db)
    {
        if (request.Rating is < 1 or > 5)
            throw new RequestError("Оценка должна быть от 1 до 5.");
        var comment = RequestError.Text(request.Comment, "Отзыв", 1000);
        await using var connection = await db.OpenConnectionAsync();
        await EnsureProductAsync(connection, id);
        await connection.ExecuteAsync(
            """
            INSERT INTO reviews(user_id, product_id, rating, comment) VALUES (@userId, @id, @rating, @comment)
            ON CONFLICT (user_id, product_id) DO UPDATE
            SET rating = EXCLUDED.rating, comment = EXCLUDED.comment, created_at = now()
            """, new { userId = RequestError.UserId(user), id, request.Rating, comment });
        return Results.NoContent();
    }

    private static async Task<IResult> DeleteReviewAsync(int id, int userId, NpgsqlDataSource db)
    {
        await using var connection = await db.OpenConnectionAsync();
        var affected = await connection.ExecuteAsync(
            "DELETE FROM reviews WHERE product_id = @id AND user_id = @userId", new { id, userId });
        if (affected == 0)
            throw RequestError.NotFound("Отзыв не найден.");
        return Results.NoContent();
    }

    internal static async Task EnsureProductAsync(NpgsqlConnection connection, int id)
    {
        if (!await connection.ExecuteScalarAsync<bool>("SELECT EXISTS(SELECT 1 FROM products WHERE id = @id)", new { id }))
            throw RequestError.NotFound("Товар не найден.");
    }
}
