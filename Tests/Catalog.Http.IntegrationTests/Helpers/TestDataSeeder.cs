using Catalog.API.Products.CreateProduct;
using System.Net.Http.Json;

namespace Catalog.Http.IntegrationTests.Helpers;

/// <summary>
/// Helper para crear datos de prueba en Catalog.API mediante requests HTTP directos.
/// Garantiza que los datos sean insertados en PostgreSQL real, no en mocks.
/// </summary>
public static class TestDataSeeder
{
    /// <summary>
    /// Crea un producto de prueba en el catálogo con datos realistas de E-commerce
    /// </summary>
    public static async Task<Guid> SeedProductAsync(
        HttpClient catalogClient,
        string name = "Samsung Galaxy S24 Ultra",
        List<string>? categories = null,
        string description = "Smartphone premium con cámara de 200MP y pantalla AMOLED de 6.8 pulgadas",
        string imageFile = "samsung-s24-ultra.png",
        decimal price = 1299.99m)
    {
        categories ??= new List<string> { "Electronics", "Smartphones" };

        var createProductRequest = new CreateProductCommand(
            Name: name,
            Category: categories,
            Description: description,
            ImageFile: imageFile,
            Price: price
        );

        var response = await catalogClient.PostAsJsonAsync("/products", createProductRequest);
        response.EnsureSuccessStatusCode();

        var result = await response.Content.ReadFromJsonAsync<CreateProductResult>();
        return result!.Id;
    }

    /// <summary>
    /// Crea múltiples productos para pruebas de paginación y filtrado
    /// </summary>
    public static async Task<List<Guid>> SeedMultipleProductsAsync(
        HttpClient catalogClient,
        int count = 15)
    {
        var productIds = new List<Guid>();
        
        var testProducts = new[]
        {
            ("iPhone 15 Pro Max", new List<string> { "Electronics", "Smartphones", "Apple" }, 1199.99m),
            ("MacBook Pro 16\"", new List<string> { "Electronics", "Computers", "Apple" }, 2499.99m),
            ("Sony WH-1000XM5", new List<string> { "Electronics", "Audio", "Headphones" }, 399.99m),
            ("Samsung QLED TV 65\"", new List<string> { "Electronics", "TVs", "Samsung" }, 1899.99m),
            ("Dell XPS 15", new List<string> { "Electronics", "Computers", "Laptops" }, 1799.99m),
            ("iPad Pro 12.9\"", new List<string> { "Electronics", "Tablets", "Apple" }, 1099.99m),
            ("AirPods Pro 2", new List<string> { "Electronics", "Audio", "Apple" }, 249.99m),
            ("PlayStation 5", new List<string> { "Electronics", "Gaming", "Consoles" }, 499.99m),
            ("Canon EOS R6", new List<string> { "Electronics", "Cameras", "Photography" }, 2499.99m),
            ("Bose SoundLink", new List<string> { "Electronics", "Audio", "Speakers" }, 179.99m),
            ("Nintendo Switch OLED", new List<string> { "Electronics", "Gaming", "Consoles" }, 349.99m),
            ("GoPro Hero 12", new List<string> { "Electronics", "Cameras", "Action" }, 399.99m),
            ("Kindle Paperwhite", new List<string> { "Electronics", "E-Readers", "Amazon" }, 139.99m),
            ("Logitech MX Master 3S", new List<string> { "Electronics", "Accessories", "Mouse" }, 99.99m),
            ("Samsung Galaxy Buds Pro", new List<string> { "Electronics", "Audio", "Samsung" }, 199.99m)
        };

        for (int i = 0; i < Math.Min(count, testProducts.Length); i++)
        {
            var (name, categories, price) = testProducts[i];
            var productId = await SeedProductAsync(
                catalogClient,
                name,
                categories,
                $"Descripción detallada del producto {name}",
                $"{name.ToLower().Replace(" ", "-")}.png",
                price
            );
            productIds.Add(productId);
        }

        return productIds;
    }

    /// <summary>
    /// Crea un producto sin stock para pruebas de disponibilidad
    /// </summary>
    public static async Task<Guid> SeedOutOfStockProductAsync(HttpClient catalogClient)
    {
        // Nota: El modelo actual no tiene campo Stock, pero esto simula
        // cómo se podría extender para pruebas de inventario
        return await SeedProductAsync(
            catalogClient,
            name: "Producto Agotado",
            categories: new List<string> { "Electronics" },
            description: "Este producto está temporalmente agotado",
            price: 99.99m
        );
    }
}
