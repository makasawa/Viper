using System.IO;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Viper.Contracts;

namespace Viper.Desktop.ViewModels;

internal sealed partial class MainViewModel
{
    [ObservableProperty] private Product[] _adminProducts = [];
    [ObservableProperty] private Category[] _adminCategories = [];
    [ObservableProperty] private PickupPoint[] _adminPickupPoints = [];
    [ObservableProperty] private string[] _imageFiles = [];
    [ObservableProperty] private OrderStatus[] _statuses = [];
    [ObservableProperty] private OrderStatus? _selectedStatus;

    [ObservableProperty] private Product? _editedProduct;
    [ObservableProperty] private int _editedCategoryId;
    [ObservableProperty] private string _productName = "";
    [ObservableProperty] private string _description = "";
    [ObservableProperty] private string? _imageFile;
    [ObservableProperty] private string _price = "";
    [ObservableProperty] private string _stock = "0";
    [ObservableProperty] private string _pack = "";
    [ObservableProperty] private bool _productActive = true;

    [ObservableProperty] private Category? _editedCategory;
    [ObservableProperty] private string _categoryName = "";

    [ObservableProperty] private PickupPoint? _editedPickup;
    [ObservableProperty] private string _pickupName = "";
    [ObservableProperty] private string _pickupAddress = "";
    [ObservableProperty] private bool _pickupActive = true;

    private async Task LoadAdminAsync()
    {
        await LoadAdminCategoriesAsync();
        await LoadAdminProductsAsync();
        await LoadAdminPickupsAsync();
        ImageFiles = await client.GetAsync<string[]>("admin/product-images");
    }

    private async Task LoadAdminCategoriesAsync()
    {
        var categoryId = EditedCategoryId;
        AdminCategories = await client.GetAsync<Category[]>("categories");
        EditedCategoryId = AdminCategories.Any(category => category.Id == categoryId) ? categoryId : 0;
    }

    private async Task LoadAdminProductsAsync()
    {
        var id = EditedProduct?.Id;
        AdminProducts = await client.GetAsync<Product[]>("products");
        EditedProduct = AdminProducts.FirstOrDefault(product => product.Id == id);
    }

    private async Task LoadAdminPickupsAsync()
    {
        var id = EditedPickup?.Id;
        AdminPickupPoints = await client.GetAsync<PickupPoint[]>("admin/pickup-points");
        EditedPickup = AdminPickupPoints.FirstOrDefault(pickup => pickup.Id == id);
    }

    partial void OnEditedProductChanged(Product? value)
    {
        ProductName = value?.Name ?? "";
        Description = value?.Description ?? "";
        EditedCategoryId = value?.CategoryId ?? 0;
        ImageFile = value?.ImageFile;
        Price = value?.Price.ToString("0.00", CultureInfo.CurrentCulture) ?? "";
        Stock = value?.Stock.ToString(CultureInfo.CurrentCulture) ?? "0";
        Pack = value?.UnitsPerPack?.ToString(CultureInfo.CurrentCulture) ?? "";
        ProductActive = value?.IsActive ?? true;
    }

    partial void OnEditedCategoryChanged(Category? value) => CategoryName = value?.Name ?? "";

    partial void OnEditedPickupChanged(PickupPoint? value)
    {
        PickupName = value?.Name ?? "";
        PickupAddress = value?.Address ?? "";
        PickupActive = value?.IsActive ?? true;
    }

    [RelayCommand]
    private void NewProduct()
    {
        EditedProduct = null;
        OnEditedProductChanged(null);
    }

    [RelayCommand]
    private void NewCategory()
    {
        EditedCategory = null;
        CategoryName = "";
    }

    [RelayCommand]
    private void NewPickup()
    {
        EditedPickup = null;
        OnEditedPickupChanged(null);
    }

    [RelayCommand]
    private Task SaveProductAsync() => RunAsync(async () =>
    {
        if (EditedCategoryId <= 0 || ImageFile is null)
            throw new InvalidDataException("Выберите категорию и фото.");
        if (!int.TryParse(Stock, out var stock) || stock < 0)
            throw new InvalidDataException("Остаток должен быть целым числом от нуля.");
        int? pack = string.IsNullOrWhiteSpace(Pack) ? null : Quantity(Pack);
        var data = new ProductChange(EditedCategoryId, ProductName, Description, ImageFile, Money(Price),
            stock, pack, ProductActive);
        await SaveAdminItemAsync("products", EditedProduct?.Id, data);
        await LoadAdminProductsAsync();
        Message = "Товар сохранён.";
    });

    [RelayCommand]
    private Task SaveCategoryAsync() => RunAsync(async () =>
    {
        var id = EditedCategory?.Id;
        await SaveAdminItemAsync("categories", id, new CategoryChange(CategoryName));
        await LoadAdminCategoriesAsync();
        EditedCategory = AdminCategories.FirstOrDefault(category => category.Id == id);
        Message = "Категория сохранена.";
    });

    [RelayCommand]
    private Task SavePickupAsync() => RunAsync(async () =>
    {
        await SaveAdminItemAsync("pickup-points", EditedPickup?.Id, new PickupChange(PickupName, PickupAddress, PickupActive));
        await LoadAdminPickupsAsync();
        Message = "ПВЗ сохранён.";
    });

    [RelayCommand]
    private Task SaveStatusAsync() => RunAsync(async () =>
    {
        if (!AllOrders || OrderDetails is null || SelectedStatus is null)
            return;
        var id = OrderDetails.Order.Id;
        await client.PutAsync($"admin/orders/{id}/status", new StatusChange(SelectedStatus.Id));
        await LoadOrdersAsync();
        SelectedOrder = Orders.FirstOrDefault(order => order.Id == id);
        await LoadOrderAsync(id);
        Message = "Статус заказа сохранён.";
    });

    private Task SaveAdminItemAsync(string route, int? id, object data) => id is null
        ? client.PostAsync($"admin/{route}", data)
        : client.PutAsync($"admin/{route}/{id}", data);
}
