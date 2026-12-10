namespace Viper.Contracts;

public sealed record Account(int Id, string Login, string Role)
{
    public bool IsAdmin => Role == "admin";
}

public sealed record Credentials(string Login, string Password, string? RepeatPassword = null);
public sealed record Category(int Id, string Name);
public sealed record PickupPoint(int Id, string Name, string Address, bool IsActive)
{
    public string Label => $"{Name} • {Address}";
}

public sealed record Product(int Id, int CategoryId, string Category, string Name, string Description,
    string ImageFile, decimal Price, int Stock, int? UnitsPerPack, bool IsActive, decimal? Rating)
{
    public bool CanBuy => IsActive && Stock > 0;
    public string RatingLabel => Rating is null ? "Пока без оценок" : $"★ {Rating:0.0}";
    public string Availability => CanBuy ? $"В наличии · {Stock} шт." : "Недоступен";
}

public sealed record ProductChange(int CategoryId, string Name, string Description, string ImageFile,
    decimal Price, int Stock, int? UnitsPerPack, bool IsActive);
public sealed record CategoryChange(string Name);
public sealed record PickupChange(string Name, string Address, bool IsActive);
public sealed record QuantityChange(int Quantity);
public sealed record CartLine(int ProductId, string Name, int Quantity, decimal Price, int Stock, bool CanBuy)
{
    public decimal Subtotal => Price * Quantity;
}

public sealed record Review(int UserId, string Login, int Rating, string Comment, DateTime CreatedAt);
public sealed record ReviewChange(int Rating, string Comment);
public sealed record Checkout(int? ProductId, int? Quantity, int? PickupPointId, string? DeliveryAddress);
public sealed record OrderStatus(int Id, string Name);
public sealed record StatusChange(int StatusId);
public sealed record OrderLine(int ProductId, string Name, int Quantity, decimal UnitPrice)
{
    public decimal Subtotal => UnitPrice * Quantity;
}

public sealed record Order(int Id, string Login, DateTime CreatedAt, int StatusId, string Status,
    string? DeliveryAddress, string? PickupAddress, decimal Total)
{
    public string Receiving => DeliveryAddress is null ? $"Самовывоз · {PickupAddress}" : $"Доставка · {DeliveryAddress}";
}

public sealed record OrderDetails(Order Order, IReadOnlyList<OrderLine> Items);

public static class OrderRules
{
    public const decimal DeliveryMinimum = 600m;
}
