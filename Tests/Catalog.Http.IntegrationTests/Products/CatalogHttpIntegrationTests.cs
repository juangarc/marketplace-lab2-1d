using System.Net;
using System.Net.Http.Json;
using Catalog.API.Models;
using Catalog.API.Products.CreateProduct;
using Catalog.API.Products.GetProductById;
using Catalog.API.Products.GetProducts;
using Catalog.Http.IntegrationTests.Fixtures;
using Catalog.Http.IntegrationTests.Helpers;
using FluentAssertions;

namespace Catalog.Http.IntegrationTests.Products;

/// <summary>
/// Pruebas de INTEGRACION para el borde "cliente HTTP ↔ API REST ↔ PostgreSQL".
///
/// A diferencia de las suites que invocan los handlers directamente, aquí las
/// peticiones recorren el PIPELINE COMPLETO de ASP.NET Core: enrutamiento de
/// Carter, model binding, MediatR, Marten y PostgreSQL real (Testcontainers),
/// y la respuesta vuelve serializada como JSON real. Es la prueba de
/// integración más cercana a cómo un cliente externo (el frontend) consume la
/// API en producción.
///
/// Reutiliza el CatalogApiFixture y el TestDataSeeder desarrollados por el
/// equipo, corrigiendo el bloqueante de compilación (Program público).
///
/// Mapa a los casos de diseño del informe:
///   HTTPINT-01  POST /products crea y devuelve 201 + Id; GET /products/{id} lo recupera
///   HTTPINT-02  GET /products lista los productos sembrados vía HTTP real
///   HTTPINT-03  GET /products/{id} inexistente responde 404 (no 500)
/// </summary>
[Collection("CatalogHttp")]
public class CatalogHttpIntegrationTests : IAsyncLifetime
{
    private readonly CatalogApiFixture _fixture;
    private readonly HttpClient _client;

    public CatalogHttpIntegrationTests(CatalogApiFixture fixture)
    {
        _fixture = fixture;
        _client = fixture.CatalogClient!;
    }

    // Estado limpio antes de cada caso → aislamiento y determinismo.
    public Task InitializeAsync() => _fixture.ResetDatabaseAsync();
    public Task DisposeAsync() => Task.CompletedTask;

    // ─────────────────────────────────────────────────────────────────────
    // HTTPINT-01 — POST /products (201 + Id) y luego GET /products/{id}
    // ─────────────────────────────────────────────────────────────────────
    [Fact]
    public async Task PostProduct_ThenGetById_ShouldRoundTripThroughHttpAndDatabase()
    {
        // Arrange — comando como lo enviaría un cliente externo
        var command = new CreateProductCommand(
            Name: "iPhone 15 Pro",
            Category: new List<string> { "Electronics", "Smartphones" },
            Description: "Latest iPhone model",
            ImageFile: "iphone15.png",
            Price: 1199.99m);

        // Act 1 — POST real por HTTP a través de todo el pipeline
        var postResponse = await _client.PostAsJsonAsync("/products", command);

        // Assert 1 — contrato HTTP de creación
        postResponse.StatusCode.Should().Be(HttpStatusCode.Created);
        var created = await postResponse.Content.ReadFromJsonAsync<CreateProductResponse>();
        created.Should().NotBeNull();
        created!.Id.Should().NotBe(Guid.Empty);

        // Act 2 — GET por Id, deserializando el JSON real de respuesta
        var getResponse = await _client.GetAsync($"/products/{created.Id}");

        // Assert 2 — el producto persistió en PostgreSQL y vuelve íntegro
        getResponse.StatusCode.Should().Be(HttpStatusCode.OK);
        var body = await getResponse.Content.ReadFromJsonAsync<GetProductByIdResponse>();
        body!.Product.Id.Should().Be(created.Id);
        body.Product.Name.Should().Be("iPhone 15 Pro");
        body.Product.Price.Should().Be(1199.99m);
        body.Product.Category.Should().Contain("Smartphones");
    }

    // ─────────────────────────────────────────────────────────────────────
    // HTTPINT-02 — GET /products lista lo sembrado vía HTTP real
    // ─────────────────────────────────────────────────────────────────────
    [Fact]
    public async Task GetProducts_AfterSeeding_ShouldReturnAllProductsAsJson()
    {
        // Arrange — sembrar varios productos usando el seeder del equipo
        // (cada uno se inserta con un POST real contra PostgreSQL)
        await TestDataSeeder.SeedMultipleProductsAsync(_client, count: 5);

        // Act — GET de la colección a través del pipeline real
        var response = await _client.GetAsync("/products");

        // Assert — el contrato JSON devuelve los productos sembrados
        response.StatusCode.Should().Be(HttpStatusCode.OK);
        var body = await response.Content.ReadFromJsonAsync<GetProductsResponse>();
        body.Should().NotBeNull();
        body!.Products.Should().HaveCountGreaterThanOrEqualTo(5);
        body.Products.Select(p => p.Name).Should().Contain("iPhone 15 Pro Max");
    }

    // ─────────────────────────────────────────────────────────────────────
    // HTTPINT-03 — GET /products/{id} inexistente responde 404, no 500
    // ─────────────────────────────────────────────────────────────────────
    [Fact]
    public async Task GetById_ForUnknownProduct_ShouldReturn404NotFound()
    {
        // Arrange — un Id que no existe en la base de datos
        var unknownId = Guid.NewGuid();

        // Act — GET por Id a través del pipeline real
        var response = await _client.GetAsync($"/products/{unknownId}");

        // Assert — el manejador de excepciones traduce la
        // ProductNotFoundException a un 404 limpio, sin filtrar un 500.
        response.StatusCode.Should().Be(HttpStatusCode.NotFound);
    }
}
