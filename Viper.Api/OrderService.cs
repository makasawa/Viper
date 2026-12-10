using Dapper;
using Npgsql;
using Viper.Contracts;

namespace Viper.Api;

internal sealed class OrderService(NpgsqlDataSource db)
{
    private sealed record PurchaseLine(int ProductId, int Quantity, decimal Price, int Stock, bool IsActive);

    private const string SelectOrder =
        """
        SELECT o.id, u.login, o.created_at AS CreatedAt, o.status_id::int AS StatusId, s.name AS Status,
               o.delivery_address AS DeliveryAddress, p.address AS PickupAddress,
               (SELECT sum(i.unit_price * i.quantity) FROM order_items i WHERE i.order_id = o.id) AS Total
        FROM orders o
        JOIN users u ON u.id = o.user_id
        JOIN order_statuses s ON s.id = o.status_id
        LEFT JOIN pickup_points p ON p.id = o.pickup_point_id

        """;

    public async Task<IEnumerable<Order>> ListAsync(int? userId, bool oldestFirst)
    {
        await using var connection = await db.OpenConnectionAsync();
        var direction = oldestFirst ? "ASC" : "DESC";
        return await connection.QueryAsync<Order>(SelectOrder +
            $"WHERE (CAST(@userId AS integer) IS NULL OR o.user_id = @userId) ORDER BY o.created_at {direction}, o.id {direction}",
            new { userId });
    }

    public async Task<OrderDetails> GetAsync(int id, int? userId)
    {
        await using var connection = await db.OpenConnectionAsync();
        var order = await connection.QuerySingleOrDefaultAsync<Order>(SelectOrder +
            "WHERE o.id = @id AND (CAST(@userId AS integer) IS NULL OR o.user_id = @userId)", new { id, userId })
            ?? throw RequestError.NotFound("Заказ не найден.");
        var items = await connection.QueryAsync<OrderLine>(
            """
            SELECT i.product_id AS ProductId, p.name, i.quantity, i.unit_price AS UnitPrice
            FROM order_items i JOIN products p ON p.id = i.product_id WHERE i.order_id = @id ORDER BY i.product_id
            """, new { id });
        return new OrderDetails(order, items.AsList());
    }

    public async Task<int> CheckoutAsync(int userId, Checkout request)
    {
        if (request.ProductId is not null && request.Quantity is not > 0 ||
            request.ProductId is null && request.Quantity is not null)
            throw new RequestError("Проверьте товар и количество.");

        var address = request.DeliveryAddress?.Trim();
        if (string.IsNullOrEmpty(address) == (request.PickupPointId is null))
            throw new RequestError("Укажите один способ получения.");
        if (address?.Length > 300)
            throw new RequestError("Адрес должен содержать не более 300 символов.");

        await using var connection = await db.OpenConnectionAsync();
        await using var transaction = await connection.BeginTransactionAsync();
        var parameters = new { userId, request.ProductId, request.Quantity };
        IEnumerable<PurchaseLine> lines;
        if (request.ProductId is not null)
        {
            lines = await connection.QueryAsync<PurchaseLine>(
                """
                SELECT p.id AS ProductId, @Quantity AS Quantity, p.price, p.stock, p.is_active AS IsActive
                FROM products p WHERE p.id = @ProductId FOR UPDATE
                """, parameters, transaction);
        }
        else
        {
            await LockCartAsync(connection, transaction, userId);
            lines = await connection.QueryAsync<PurchaseLine>(
                """
                SELECT p.id AS ProductId, ci.quantity, p.price, p.stock, p.is_active AS IsActive
                FROM cart_items ci JOIN products p ON p.id = ci.product_id
                WHERE ci.user_id = @userId ORDER BY p.id FOR UPDATE OF p
                """, parameters, transaction);
        }

        var items = lines.AsList();
        if (items.Count == 0)
        {
            if (request.ProductId is not null)
                throw RequestError.NotFound("Товар не найден.");
            throw new RequestError("Корзина пуста.");
        }

        if (items.Any(item => !item.IsActive || item.Stock < item.Quantity))
            throw RequestError.Conflict("Товар недоступен в выбранном количестве. Обновите заказ.");
        var total = items.Sum(item => item.Price * item.Quantity);
        if (!string.IsNullOrEmpty(address) && total < OrderRules.DeliveryMinimum)
            throw new RequestError($"Доставка доступна при сумме от {OrderRules.DeliveryMinimum:0} ₽.");
        if (request.PickupPointId is not null && await connection.ExecuteScalarAsync<int?>(
            "SELECT id FROM pickup_points WHERE id = @PickupPointId AND is_active FOR SHARE",
            request, transaction) is null)
            throw new RequestError("Выберите действующий ПВЗ.");

        var id = await connection.ExecuteScalarAsync<int>(
            """
            INSERT INTO orders(user_id, status_id, delivery_address, pickup_point_id)
            VALUES (@userId, 1, @address, @PickupPointId) RETURNING id
            """, new { userId, address = string.IsNullOrEmpty(address) ? null : address, request.PickupPointId }, transaction);
        foreach (var item in items)
        {
            await connection.ExecuteAsync(
                """
                INSERT INTO order_items(order_id, product_id, quantity, unit_price)
                VALUES (@id, @ProductId, @Quantity, @Price);
                UPDATE products SET stock = stock - @Quantity WHERE id = @ProductId;
                """, new { id, item.ProductId, item.Quantity, item.Price }, transaction);
        }

        if (request.ProductId is null)
            await connection.ExecuteAsync("DELETE FROM cart_items WHERE user_id = @userId", new { userId }, transaction);

        await transaction.CommitAsync();
        return id;
    }

    public async Task UpdateStatusAsync(int id, int statusId)
    {
        await using var connection = await db.OpenConnectionAsync();
        await using var transaction = await connection.BeginTransactionAsync();
        var current = await connection.QuerySingleOrDefaultAsync<(int StatusId, bool Delivery)?>(
            "SELECT status_id::int, delivery_address IS NOT NULL FROM orders WHERE id = @id FOR UPDATE",
            new { id }, transaction) ?? throw RequestError.NotFound("Заказ не найден.");

        if (current.StatusId != statusId)
        {
            var nextAllowed = current.StatusId switch
            {
                1 => statusId == 2,
                2 => statusId == (current.Delivery ? 3 : 4),
                3 or 4 => statusId == 5,
                _ => false
            };
            var canCancel = statusId == 6 && current.StatusId is >= 1 and <= 4;
            if (!nextAllowed && !canCancel)
                throw new RequestError("Этот переход статуса недоступен.");

            if (canCancel)
            {
                await connection.QueryAsync<int>(
                    """
                    SELECT p.id FROM products p JOIN order_items i ON i.product_id = p.id
                    WHERE i.order_id = @id ORDER BY p.id FOR UPDATE OF p
                    """, new { id }, transaction);
                await connection.ExecuteAsync(
                    """
                    UPDATE products p SET stock = p.stock + i.quantity FROM order_items i
                    WHERE i.order_id = @id AND i.product_id = p.id
                    """, new { id }, transaction);
            }

            await connection.ExecuteAsync("UPDATE orders SET status_id = @statusId WHERE id = @id",
                new { id, statusId }, transaction);
        }

        await transaction.CommitAsync();
    }

    internal static async Task LockCartAsync(NpgsqlConnection connection, NpgsqlTransaction transaction, int userId)
    {
        await connection.ExecuteScalarAsync<int>("SELECT user_id FROM carts WHERE user_id = @userId FOR UPDATE",
            new { userId }, transaction);
    }
}
