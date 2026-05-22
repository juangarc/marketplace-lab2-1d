using Catalog.API.IntegrationTests.Infrastructure;
using Catalog.API.Models;
using Catalog.API.Products.CreateProduct;
using Catalog.API.Products.GetProductById;
using Catalog.API.Products.GetProducts;
using Catalog.API.Products.UpdateProduct;
using Catalog.API.Products.DeleteProduct;
using FluentAssertions;

namespace Catalog.API.IntegrationTests.Products;

/// <summary>
/// Pruebas de INTEGRACION para el limite Catalog.API (backend) ↔ PostgreSQL (BD).
///
/// Cada test instancia el handler REAL de la aplicacion (el mismo que usa el
/// endpoint Carter en produccion) y le inyecta una sesion REAL de Marten
/// conectada al contenedor PostgreSQL del fixture. No hay test doubles: el
/// comando recorre handler → Marten → SQL → JSONB → PostgreSQL y vuelve.
///
/// Mapa a los casos de diseno del informe:
///   BEINT-01  Crear y leer por Id     (Create  → GetById)
///   BEINT-02  Listar tras insertar     (Create  → GetProducts)
///   BEINT-03  Actualizar y releer      (Update  → GetById)
///   BEINT-04  Eliminar y verificar     (Delete  → GetById lanza excepcion)
/// </summary>
[Collection("PostgresMarten")]
public class CatalogDatabaseIntegrationTests : IAsyncLifetime
{
    private readonly PostgresMartenFixture _fixture;

    public CatalogDatabaseIntegrationTests(PostgresMartenFixture fixture)
    {
        _fixture = fixture;
    }

    // Estado limpio antes de cada caso → aislamiento y determinismo.
    public Task InitializeAsync() => _fixture.ResetAsync();
    public Task DisposeAsync() => Task.CompletedTask;

    // ─────────────────────────────────────────────────────────────────────
    // BEINT-01 — Crear un producto y recuperarlo por Id desde la BD real
    // ─────────────────────────────────────────────────────────────────────
    [Fact]
    public async Task CreateProduct_ThenGetById_ShouldPersistAndReturnSameProduct()
    {
        // Arrange — handlers reales con sesiones reales de Marten
        await using var writeSession = _fixture.Store.LightweightSession();
        var createHandler = new CreateProductCommandHandler(writeSession);

        var command = new CreateProductCommand(
            Name: "iPhone 15",
            Category: new List<string> { "Electronics", "Smartphones" },
            Description: "Latest iPhone model",
            ImageFile: "iphone15.png",
            Price: 999.99m);

        // Act — INSERT real contra PostgreSQL
        var createResult = await createHandler.Handle(command, CancellationToken.None);

        // En integracion real (a diferencia del Lab 1) Marten SI genera un Id
        // valido al persistir. Esto solo se puede comprobar con BD real.
        createResult.Id.Should().NotBe(Guid.Empty);

        // Act — lectura en una sesion NUEVA para forzar ida a la BD, no a memoria
        await using var readSession = _fixture.Store.LightweightSession();
        var getHandler = new GetProductByIdQueryHandler(readSession);
        var getResult = await getHandler.Handle(
            new GetProductByIdQuery(createResult.Id), CancellationToken.None);

        // Assert — el documento JSONB conserva todos los campos del modelo
        getResult.Product.Should().NotBeNull();
        getResult.Product.Id.Should().Be(createResult.Id);
        getResult.Product.Name.Should().Be("iPhone 15");
        getResult.Product.Price.Should().Be(999.99m);
        getResult.Product.Category.Should().BeEquivalentTo(
            new List<string> { "Electronics", "Smartphones" });
    }

    // ─────────────────────────────────────────────────────────────────────
    // BEINT-02 — Insertar varios productos y listarlos vía GetProductsQuery
    // ─────────────────────────────────────────────────────────────────────
    [Fact]
    public async Task CreateMultipleProducts_ThenGetProducts_ShouldReturnAllInserted()
    {
        // Arrange
        await using var writeSession = _fixture.Store.LightweightSession();
        var createHandler = new CreateProductCommandHandler(writeSession);

        await createHandler.Handle(new CreateProductCommand(
            "Samsung Galaxy S24", new List<string> { "Electronics" },
            "Samsung flagship", "s24.png", 899.99m), CancellationToken.None);
        await createHandler.Handle(new CreateProductCommand(
            "Mechanical Keyboard", new List<string> { "Peripherals" },
            "RGB keyboard", "keyboard.png", 120.00m), CancellationToken.None);
        await createHandler.Handle(new CreateProductCommand(
            "Gaming Mouse", new List<string> { "Peripherals" },
            "Wireless mouse", "mouse.png", 60.00m), CancellationToken.None);

        // Act — la query real ejecuta paginacion sobre PostgreSQL
        await using var readSession = _fixture.Store.LightweightSession();
        var getProductsHandler = new GetProductsQueryHandler(readSession);
        var result = await getProductsHandler.Handle(
            new GetProductsQuery(PageNumber: 1, PageSize: 10), CancellationToken.None);

        // Assert
        result.Products.Should().HaveCount(3);
        result.Products.Select(p => p.Name).Should().Contain(new[]
        {
            "Samsung Galaxy S24", "Mechanical Keyboard", "Gaming Mouse"
        });
    }

    // ─────────────────────────────────────────────────────────────────────
    // BEINT-03 — Actualizar un producto y verificar el cambio releyendo
    // ─────────────────────────────────────────────────────────────────────
    [Fact]
    public async Task UpdateProduct_ThenGetById_ShouldReflectChangesInDatabase()
    {
        // Arrange — primero crear
        await using var writeSession = _fixture.Store.LightweightSession();
        var createHandler = new CreateProductCommandHandler(writeSession);
        var created = await createHandler.Handle(new CreateProductCommand(
            "Old Name", new List<string> { "Cat1" },
            "Old description", "old.png", 100m), CancellationToken.None);

        // Act — actualizar con el handler real (LoadAsync + Update + Save)
        await using var updateSession = _fixture.Store.LightweightSession();
        var updateHandler = new UpdateProductCommandHandler(updateSession);
        var updateResult = await updateHandler.Handle(new UpdateProductCommand(
            Id: created.Id,
            Name: "New Name",
            Category: new List<string> { "Cat1", "Cat2" },
            Description: "New description",
            ImageFile: "new.png",
            Price: 250m), CancellationToken.None);

        updateResult.IsSuccess.Should().BeTrue();

        // Assert — releer en sesion nueva confirma persistencia del UPDATE
        await using var readSession = _fixture.Store.LightweightSession();
        var getHandler = new GetProductByIdQueryHandler(readSession);
        var product = (await getHandler.Handle(
            new GetProductByIdQuery(created.Id), CancellationToken.None)).Product;

        product.Name.Should().Be("New Name");
        product.Price.Should().Be(250m);
        product.Category.Should().Contain("Cat2");
    }

    // ─────────────────────────────────────────────────────────────────────
    // BEINT-04 — Eliminar un producto y verificar que ya no existe en la BD
    // ─────────────────────────────────────────────────────────────────────
    [Fact]
    public async Task DeleteProduct_ThenGetById_ShouldThrowProductNotFound()
    {
        // Arrange — crear el producto a eliminar
        await using var writeSession = _fixture.Store.LightweightSession();
        var createHandler = new CreateProductCommandHandler(writeSession);
        var created = await createHandler.Handle(new CreateProductCommand(
            "To Delete", new List<string> { "Temp" },
            "Temporary", "tmp.png", 10m), CancellationToken.None);

        // Act — DELETE real contra PostgreSQL
        await using var deleteSession = _fixture.Store.LightweightSession();
        var deleteHandler = new DeleteProductCommandHandler(deleteSession);
        var deleteResult = await deleteHandler.Handle(
            new DeleteProductCommand(created.Id), CancellationToken.None);

        deleteResult.IsSuccess.Should().BeTrue();

        // Assert — el handler real lanza ProductNotFoundException porque la
        // fila ya no existe en la base de datos. Esto prueba que el DELETE
        // realmente impacto el almacenamiento, no solo la memoria.
        await using var readSession = _fixture.Store.LightweightSession();
        var getHandler = new GetProductByIdQueryHandler(readSession);

        var act = async () => await getHandler.Handle(
            new GetProductByIdQuery(created.Id), CancellationToken.None);

        await act.Should().ThrowAsync<Catalog.API.Exceptions.ProductNotFoundException>();
    }
}
