using System.Security.Claims;
using Dapper;
using Npgsql;
using Viper.Contracts;

namespace Viper.Api;

internal static class ShoppingEndpoints
{
    public static void MapShopping(this RouteGroupBuilder api)
    {
        var cart = api.MapGroup("/cart").RequireAuthorization().WithTags("Корзина");
        cart.MapGet("", CartAsync);
        cart.MapPut("/{id:int}", (int id, QuantityChange item, ClaimsPrincipal user, NpgsqlDataSource db) =>
            ChangeCartAsync(id, item.Quantity, CartAction.Set, user, db));
        cart.MapPost("/{id:int}", (int id, QuantityChange item, ClaimsPrincipal user, NpgsqlDataSource db) =>
            ChangeCartAsync(id, item.Quantity, CartAction.Add, user, db));
        cart.MapDelete("/{id:int}", (int id, ClaimsPrincipal user, NpgsqlDataSource db) =>
            ChangeCartAsync(id, 0, CartAction.Remove, user, db));

        var favorites = api.MapGroup("/favorites").RequireAuthorization().WithTags("Избранное");
        favorites.MapGet("", FavoritesAsync);
        favorites.MapPut("/{id:int}", SaveFavoriteAsync);
        favorites.MapDelete("/{id:int}", DeleteFavoriteAsync);
        favorites.MapPost("/{id:int}/move-to-cart", (int id, ClaimsPrincipal user, NpgsqlDataSource db) =>
            ChangeCartAsync(id, 1, CartAction.MoveFavorite, user, db));

        var orders = api.MapGroup("/orders").RequireAuthorization().WithTags("Заказы");
        orders.MapGet("", (bool? oldestFirst, ClaimsPrincipal user, OrderService service) =>
            service.ListAsync(RequestError.UserId(user), oldestFirst == true));
        orders.MapGet("/{id:int}", (int id, ClaimsPrincipal user, OrderService service) =>
            service.GetAsync(id, RequestError.UserId(user)));
        orders.MapPost("", async (Checkout request, ClaimsPrincipal user, OrderService service) =>
        {
            var id = await service.CheckoutAsync(RequestError.UserId(user), request);
            return Results.Created($"/api/orders/{id}", new { id });
        });
    }

    private enum CartAction { Set, Add, Remove, MoveFavorite }
    private sealed record StockInfo(bool IsActive, int Stock);

    private static async Task<IEnumerable<CartLine>> CartAsync(ClaimsPrincipal user, NpgsqlDataSource db)
    {
        await using var connection = await db.OpenConnectionAsync();
        return await connection.QueryAsync<CartLine>(
            """
            SELECT p.id AS ProductId, p.name, ci.quantity, p.price, p.stock,
                   (p.is_active AND p.stock >= ci.quantity) AS CanBuy
            FROM cart_items ci JOIN products p ON p.id = ci.product_id
            WHERE ci.user_id = @userId ORDER BY p.id
            """, new { userId = RequestError.UserId(user) });
    }

    private static async Task<IResult> ChangeCartAsync(int id, int quantity, CartAction action,
        ClaimsPrincipal user, NpgsqlDataSource db)
    {
        if (action != CartAction.Remove && quantity <= 0)
            throw new RequestError("Количество должно быть больше нуля.");

        var userId = RequestError.UserId(user);
        await using var connection = await db.OpenConnectionAsync();
        await using var transaction = await connection.BeginTransactionAsync();
        await OrderService.LockCartAsync(connection, transaction, userId);

        if (action == CartAction.Remove)
        {
            await connection.ExecuteAsync("DELETE FROM cart_items WHERE user_id = @userId AND product_id = @id",
                new { userId, id }, transaction);
        }
        else
        {
            var product = await connection.QuerySingleOrDefaultAsync<StockInfo>(
                "SELECT is_active AS IsActive, stock FROM products WHERE id = @id FOR UPDATE",
                new { id }, transaction) ?? throw RequestError.NotFound("Товар не найден.");

            if (action == CartAction.MoveFavorite && await connection.ExecuteAsync(
                "DELETE FROM favorites WHERE user_id = @userId AND product_id = @id",
                new { userId, id }, transaction) == 0)
                throw RequestError.NotFound("Товар отсутствует в избранном.");

            var current = action == CartAction.Set ? 0 : await connection.ExecuteScalarAsync<int>(
                "SELECT quantity FROM cart_items WHERE user_id = @userId AND product_id = @id",
                new { userId, id }, transaction);
            var total = (long)current + quantity;
            if (!product.IsActive || total > product.Stock)
                throw RequestError.Conflict("Товар недоступен в таком количестве.");

            await connection.ExecuteAsync(
                """
                INSERT INTO cart_items(user_id, product_id, quantity) VALUES (@userId, @id, @quantity)
                ON CONFLICT (user_id, product_id) DO UPDATE SET quantity = EXCLUDED.quantity
                """, new { userId, id, quantity = (int)total }, transaction);
        }

        await transaction.CommitAsync();
        return Results.NoContent();
    }

    private static async Task<IEnumerable<Product>> FavoritesAsync(ClaimsPrincipal user, NpgsqlDataSource db)
    {
        await using var connection = await db.OpenConnectionAsync();
        return await connection.QueryAsync<Product>(CatalogEndpoints.ProductSelect +
            "JOIN favorites f ON f.product_id = p.id WHERE f.user_id = @userId ORDER BY p.id",
            new { userId = RequestError.UserId(user) });
    }

    private static async Task<IResult> SaveFavoriteAsync(int id, ClaimsPrincipal user, NpgsqlDataSource db)
    {
        await using var connection = await db.OpenConnectionAsync();
        await CatalogEndpoints.EnsureProductAsync(connection, id);
        await connection.ExecuteAsync(
            "INSERT INTO favorites(user_id, product_id) VALUES (@userId, @id) ON CONFLICT DO NOTHING",
            new { userId = RequestError.UserId(user), id });
        return Results.NoContent();
    }

    private static async Task<IResult> DeleteFavoriteAsync(int id, ClaimsPrincipal user, NpgsqlDataSource db)
    {
        await using var connection = await db.OpenConnectionAsync();
        await connection.ExecuteAsync("DELETE FROM favorites WHERE user_id = @userId AND product_id = @id",
            new { userId = RequestError.UserId(user), id });
        return Results.NoContent();
    }
}
