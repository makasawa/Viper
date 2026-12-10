using System.IO;
using System.Globalization;
using System.Net;
using System.Net.Http;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Viper.Contracts;
using Viper.Desktop.Services;

namespace Viper.Desktop.ViewModels;

internal sealed partial class MainViewModel(MarketplaceClient client) : ObservableObject
{
    public sealed record CatalogCard(Product Product, Uri Image);
    private sealed record CreatedOrder(int Id);

    private const int CatalogPage = 0;
    private const int AuthPage = 1;
    private const int CartPage = 2;
    private const int FavoritesPage = 3;
    private const int CheckoutPage = 4;
    private const int OrdersPage = 5;
    private const int AdminPage = 6;

    [ObservableProperty] private int _page;
    [ObservableProperty] private bool _isBusy;
    [ObservableProperty] private string _message = "";
    [ObservableProperty] private Account? _account;
    [ObservableProperty] private string _login = "";
    [ObservableProperty] private bool _registerMode;
    [ObservableProperty] private string _search = "";
    [ObservableProperty] private string _minimumPrice = "";
    [ObservableProperty] private string _maximumPrice = "";
    [ObservableProperty] private Category[] _catalogCategories = [];
    [ObservableProperty] private int _filterCategoryId;
    [ObservableProperty] private CatalogCard[] _products = [];
    [ObservableProperty] private CatalogCard? _selectedProduct;
    [ObservableProperty] private string _productQuantity = "1";
    [ObservableProperty] private Review[] _reviews = [];
    [ObservableProperty] private Review? _selectedReview;
    [ObservableProperty] private string _reviewComment = "";
    [ObservableProperty] private int _rating = 5;
    [ObservableProperty] private CatalogCard[] _favorites = [];
    [ObservableProperty] private CartLine[] _cart = [];
    [ObservableProperty] private CartLine? _selectedLine;
    [ObservableProperty] private string _cartQuantity = "1";
    [ObservableProperty] private decimal _checkoutTotal;
    [ObservableProperty] private string _checkoutSummary = "";
    [ObservableProperty] private PickupPoint[] _pickupPoints = [];
    [ObservableProperty] private PickupPoint? _pickupPoint;
    [ObservableProperty] private bool _useDelivery;
    [ObservableProperty] private string _deliveryAddress = "";
    [ObservableProperty] private bool _oldestFirst;
    [ObservableProperty] private bool _allOrders;
    [ObservableProperty] private Order[] _orders = [];
    [ObservableProperty] private Order? _selectedOrder;
    [ObservableProperty] private OrderDetails? _orderDetails;

    private int? _checkoutProductId;
    private int? _checkoutQuantity;

    public int[] Ratings { get; } = [1, 2, 3, 4, 5];
    public bool IsSignedIn => Account is not null;
    public bool IsGuest => Account is null;
    public bool IsAdmin => Account?.IsAdmin == true;
    public string AccountLabel => Account is null ? "Гостевой режим" : Account.Login;
    public decimal CartTotal => Cart.Sum(line => line.Subtotal);
    public bool HasCart => Cart.Length > 0;
    public bool HasProducts => Products.Length > 0;
    public bool HasFavorites => Favorites.Length > 0;
    public bool HasOrders => Orders.Length > 0;
    public bool CanDeliver => CheckoutTotal >= OrderRules.DeliveryMinimum;
    public bool HasSelectedProduct => SelectedProduct is not null;
    public bool HasOrderDetails => OrderDetails is not null;
    public string AuthAction => RegisterMode ? "Создать аккаунт" : "Войти";
    public string OrderTitle => AllOrders ? "Все заказы" : "Мои заказы";
    private string OrderRoute => IsAdmin && AllOrders ? "admin/orders" : "orders";

    partial void OnAccountChanged(Account? value)
    {
        OnPropertyChanged(nameof(IsSignedIn));
        OnPropertyChanged(nameof(IsGuest));
        OnPropertyChanged(nameof(IsAdmin));
        OnPropertyChanged(nameof(AccountLabel));
    }

    partial void OnRegisterModeChanged(bool value) => OnPropertyChanged(nameof(AuthAction));
    partial void OnProductsChanged(CatalogCard[] value) => OnPropertyChanged(nameof(HasProducts));
    partial void OnFavoritesChanged(CatalogCard[] value) => OnPropertyChanged(nameof(HasFavorites));
    partial void OnOrdersChanged(Order[] value) => OnPropertyChanged(nameof(HasOrders));
    partial void OnCartChanged(CartLine[] value)
    {
        OnPropertyChanged(nameof(CartTotal));
        OnPropertyChanged(nameof(HasCart));
    }

    partial void OnSelectedLineChanged(CartLine? value) =>
        CartQuantity = value?.Quantity.ToString(CultureInfo.CurrentCulture) ?? "1";

    partial void OnSelectedProductChanged(CatalogCard? value) => OnPropertyChanged(nameof(HasSelectedProduct));
    partial void OnOrderDetailsChanged(OrderDetails? value) => OnPropertyChanged(nameof(HasOrderDetails));
    partial void OnCheckoutTotalChanged(decimal value) => OnPropertyChanged(nameof(CanDeliver));
    partial void OnAllOrdersChanged(bool value) => OnPropertyChanged(nameof(OrderTitle));

    public Task InitializeAsync() => NavigateAsync("catalog");

    public async Task<bool> AuthenticateAsync(string password, string repeatPassword)
    {
        var success = false;
        await RunAsync(async () =>
        {
            var route = RegisterMode ? "auth/register" : "auth/login";
            Account = await client.PostAsync<Account>(route, new Credentials(Login, password, repeatPassword));
            success = true;
            Page = CatalogPage;
            await LoadCatalogAsync();
            Message = $"Вы вошли как {Account.Login}.";
        });
        return success;
    }

    [RelayCommand]
    private Task LogoutAsync() => RunAsync(async () =>
    {
        await client.PostAsync("auth/logout");
        ClearAccount();
        Page = CatalogPage;
        await LoadCatalogAsync();
    });

    [RelayCommand]
    private Task NavigateAsync(string? destination) => RunAsync(async () =>
    {
        switch (destination)
        {
            case "catalog":
                Page = CatalogPage;
                await LoadCatalogAsync();
                break;
            case "auth":
                Page = AuthPage;
                break;
            case "cart" when RequireAccount():
                Page = CartPage;
                await LoadCartAsync();
                break;
            case "favorites" when RequireAccount():
                Page = FavoritesPage;
                await LoadFavoritesAsync();
                break;
            case "orders" when RequireAccount():
                AllOrders = false;
                Page = OrdersPage;
                await LoadOrdersAsync();
                break;
            case "admin-orders" when IsAdmin:
                AllOrders = true;
                Page = OrdersPage;
                await LoadOrdersAsync();
                Statuses = await client.GetAsync<OrderStatus[]>("admin/order-statuses");
                break;
            case "admin" when IsAdmin:
                Page = AdminPage;
                await LoadAdminAsync();
                break;
        }
    });

    [RelayCommand]
    private Task SearchCatalogAsync() => RunAsync(LoadCatalogAsync);

    [RelayCommand]
    private Task ResetFiltersAsync() => RunAsync(async () =>
    {
        Search = MinimumPrice = MaximumPrice = "";
        FilterCategoryId = 0;
        await LoadCatalogAsync();
    });

    [RelayCommand]
    private Task OpenProductAsync(CatalogCard? card) => RunAsync(async () =>
    {
        if (card is null)
            return;

        Page = CatalogPage;
        ProductQuantity = "1";
        await LoadProductAsync(card.Product.Id);
    });

    [RelayCommand]
    private void CloseProduct() => SelectedProduct = null;

    [RelayCommand]
    private Task WriteReviewAsync() => RunAsync(async () =>
    {
        if (!RequireAccount() || SelectedProduct is null)
            return;
        var id = SelectedProduct.Product.Id;
        await client.PutAsync($"products/{id}/reviews", new ReviewChange(Rating, ReviewComment));
        await LoadProductAsync(id);
        await LoadCatalogAsync();
        Message = "Отзыв сохранён.";
    });

    [RelayCommand]
    private Task DeleteReviewAsync() => RunAsync(async () =>
    {
        if (!IsAdmin || SelectedProduct is null || SelectedReview is null)
            return;

        var id = SelectedProduct.Product.Id;
        await client.DeleteAsync($"products/{id}/reviews/{SelectedReview.UserId}");
        await LoadProductAsync(id);
        await LoadCatalogAsync();
        Message = "Отзыв удалён.";
    });

    [RelayCommand]
    private Task AddCartAsync() => RunAsync(async () =>
    {
        if (!RequireAccount() || SelectedProduct is null)
            return;
        await client.PostAsync($"cart/{SelectedProduct.Product.Id}", new QuantityChange(Quantity(ProductQuantity)));
        Message = "Товар добавлен в корзину.";
    });

    [RelayCommand]
    private Task SaveFavoriteAsync() => RunAsync(async () =>
    {
        if (!RequireAccount() || SelectedProduct is null)
            return;
        await client.PutAsync($"favorites/{SelectedProduct.Product.Id}");
        Message = "Товар в избранном.";
    });

    [RelayCommand]
    private Task RemoveFavoriteAsync(CatalogCard? card) => RunAsync(async () =>
    {
        if (card is null)
            return;
        await client.DeleteAsync($"favorites/{card.Product.Id}");
        await LoadFavoritesAsync();
        Message = "Товар удалён из избранного.";
    });

    [RelayCommand]
    private Task MoveFavoriteAsync(CatalogCard? card) => RunAsync(async () =>
    {
        if (card is null)
            return;
        await client.PostAsync($"favorites/{card.Product.Id}/move-to-cart");
        await LoadFavoritesAsync();
        Message = "Товар перенесён в корзину.";
    });

    [RelayCommand]
    private Task SetCartQuantityAsync() => RunAsync(async () =>
    {
        if (SelectedLine is null)
            return;
        var id = SelectedLine.ProductId;
        await client.PutAsync($"cart/{id}", new QuantityChange(Quantity(CartQuantity)));
        await LoadCartAsync();
        SelectedLine = Cart.FirstOrDefault(line => line.ProductId == id);
    });

    [RelayCommand]
    private Task RemoveCartLineAsync() => RunAsync(async () =>
    {
        if (SelectedLine is null)
            return;
        await client.DeleteAsync($"cart/{SelectedLine.ProductId}");
        await LoadCartAsync();
    });

    [RelayCommand]
    private Task BuyNowAsync() => RunAsync(async () =>
    {
        if (!RequireAccount() || SelectedProduct is null)
            return;

        var product = await client.GetAsync<Product>($"products/{SelectedProduct.Product.Id}");
        var quantity = Quantity(ProductQuantity);
        if (!product.CanBuy || quantity > product.Stock)
            throw new InvalidDataException("Товар недоступен в таком количестве.");
        await OpenCheckoutAsync(product.Price * quantity, $"{product.Name} · {quantity} шт.", product.Id, quantity);
    });

    [RelayCommand]
    private Task CheckoutCartAsync() => RunAsync(async () =>
    {
        await LoadCartAsync();
        if (!HasCart || Cart.Any(line => !line.CanBuy))
            throw new InvalidDataException("Проверьте наличие товаров и их количество в корзине.");
        await OpenCheckoutAsync(CartTotal, string.Join("\n", Cart.Select(line => $"{line.Name} · {line.Quantity} шт.")));
    });

    [RelayCommand]
    private Task ConfirmOrderAsync() => RunAsync(async () =>
    {
        if (!UseDelivery && PickupPoint is null)
            throw new InvalidDataException("Выберите пункт выдачи.");
        if (UseDelivery && string.IsNullOrWhiteSpace(DeliveryAddress))
            throw new InvalidDataException("Введите адрес доставки.");
        var request = new Checkout(_checkoutProductId, _checkoutQuantity, UseDelivery ? null : PickupPoint?.Id,
            UseDelivery ? DeliveryAddress : null);
        var order = await client.PostAsync<CreatedOrder>("orders", request);
        AllOrders = false;
        Page = OrdersPage;
        Message = $"Заказ №{order.Id} оформлен.";
        await LoadOrdersAsync();
        SelectedOrder = Orders.FirstOrDefault(item => item.Id == order.Id);
        await LoadOrderAsync(order.Id);
    });

    [RelayCommand]
    private Task RefreshOrdersAsync() => RunAsync(LoadOrdersAsync);

    [RelayCommand]
    private Task OpenOrderAsync() => RunAsync(async () =>
    {
        if (SelectedOrder is not null)
            await LoadOrderAsync(SelectedOrder.Id);
    });

    private async Task OpenCheckoutAsync(decimal total, string summary, int? id = null, int? quantity = null)
    {
        PickupPoints = await client.GetAsync<PickupPoint[]>("pickup-points");
        PickupPoint = PickupPoints.FirstOrDefault();
        CheckoutSummary = summary;
        CheckoutTotal = total;
        UseDelivery = false;
        DeliveryAddress = "";
        _checkoutProductId = id;
        _checkoutQuantity = quantity;
        Page = CheckoutPage;
    }

    private async Task LoadCatalogAsync()
    {
        var categories = await client.GetAsync<Category[]>("categories");
        var category = FilterCategoryId;
        CatalogCategories = [new(0, "Все категории"), .. categories];
        FilterCategoryId = categories.Any(item => item.Id == category) ? category : 0;
        var query = new List<string>();
        if (!string.IsNullOrWhiteSpace(Search))
            query.Add($"search={Uri.EscapeDataString(Search.Trim())}");
        if (FilterCategoryId > 0)
            query.Add($"categoryId={FilterCategoryId}");
        AddPriceFilter(query, "minPrice", MinimumPrice);
        AddPriceFilter(query, "maxPrice", MaximumPrice);
        Products = (await client.GetAsync<Product[]>("products?" + string.Join("&", query))).Select(Card).ToArray();
    }

    private async Task LoadProductAsync(int id)
    {
        SelectedProduct = Card(await client.GetAsync<Product>($"products/{id}"));
        Reviews = await client.GetAsync<Review[]>($"products/{id}/reviews");
        SelectedReview = null;
        var ownReview = Reviews.FirstOrDefault(review => review.UserId == Account?.Id);
        ReviewComment = ownReview?.Comment ?? "";
        Rating = ownReview?.Rating ?? 5;
    }

    private async Task LoadFavoritesAsync() =>
        Favorites = (await client.GetAsync<Product[]>("favorites")).Select(Card).ToArray();

    private async Task LoadCartAsync() => Cart = await client.GetAsync<CartLine[]>("cart");

    private async Task LoadOrdersAsync()
    {
        OrderDetails = null;
        Orders = await client.GetAsync<Order[]>($"{OrderRoute}?oldestFirst={OldestFirst.ToString().ToLowerInvariant()}");
        SelectedOrder = null;
    }

    private async Task LoadOrderAsync(int id)
    {
        OrderDetails = await client.GetAsync<OrderDetails>($"{OrderRoute}/{id}");
        SelectedStatus = Statuses.FirstOrDefault(status => status.Id == OrderDetails.Order.StatusId);
    }

    private CatalogCard Card(Product product) =>
        new(product, new Uri(client.BaseAddress, $"products/{Uri.EscapeDataString(product.ImageFile)}"));

    private static int Quantity(string value) =>
        int.TryParse(value, out var quantity) && quantity > 0
            ? quantity
            : throw new InvalidDataException("Введите целое положительное количество.");

    private static decimal Money(string value)
    {
        var normalized = value.Trim().Replace(',', '.');
        return decimal.TryParse(normalized, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var amount)
            ? amount
            : throw new InvalidDataException("Введите корректную цену.");
    }

    private static void AddPriceFilter(List<string> query, string name, string value)
    {
        if (!string.IsNullOrWhiteSpace(value))
            query.Add($"{name}={Money(value).ToString(CultureInfo.InvariantCulture)}");
    }

    private bool RequireAccount()
    {
        if (IsSignedIn)
            return true;
        Page = AuthPage;
        Message = "Войдите в аккаунт, чтобы продолжить.";
        return false;
    }

    private void ClearAccount()
    {
        Account = null;
        Login = "";
        OrderDetails = null;
        Orders = [];
        Cart = [];
        Favorites = [];
        Reviews = [];
        SelectedProduct = null;
        AllOrders = false;
    }

    private async Task RunAsync(Func<Task> action)
    {
        if (IsBusy)
            return;

        IsBusy = true;
        Message = "";
        try
        {
            await action();
        }
        catch (HttpRequestException error)
        {
            if (error.StatusCode == HttpStatusCode.Unauthorized && IsSignedIn)
            {
                ClearAccount();
                Page = AuthPage;
            }

            Message = error.StatusCode is null ? "Не удалось подключиться к Viper API. Проверьте запуск сервера." : error.Message;
        }
        catch (TaskCanceledException)
        {
            Message = "API занял слишком много времени. Повторите попытку.";
        }
        catch (InvalidDataException error)
        {
            Message = error.Message;
        }
        finally
        {
            IsBusy = false;
        }
    }
}
