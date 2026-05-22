using Basket.API.Data;
using Basket.API.IntegrationTests.Infrastructure;
using Basket.API.Models;
using FluentAssertions;
using System.Text.Json;

namespace Basket.API.IntegrationTests.Basket;

/// <summary>
/// Pruebas de INTEGRACION para el limite Basket.API ↔ (PostgreSQL + Redis).
///
/// Se compone el repositorio REAL exactamente como en produccion:
///     CachedBasketRepository( BasketRepository(martenSession), redisCache )
/// y se ejercita contra un PostgreSQL real y un Redis real (Testcontainers).
///
/// Mapa a los casos de diseno del informe:
///   BEINT-05  Store escribe simultaneamente en Postgres y en Redis
///   BEINT-06  Delete elimina la entrada tanto de Redis como de Postgres
/// </summary>
[Collection("BasketInfra")]
public class BasketCacheIntegrationTests : IAsyncLifetime
{
    private readonly BasketInfraFixture _fixture;

    public BasketCacheIntegrationTests(BasketInfraFixture fixture)
    {
        _fixture = fixture;
    }

    public Task InitializeAsync() => _fixture.ResetAsync();
    public Task DisposeAsync() => Task.CompletedTask;

    private CachedBasketRepository BuildRealRepository(IDocumentSession session)
    {
        // Composicion identica a la del contenedor de DI de Basket.API:
        // el decorador de cache envuelve al repositorio Marten.
        var inner = new BasketRepository(session);
        return new CachedBasketRepository(inner, _fixture.Cache);
    }

    private static ShoppingCart SampleCart(string userName) => new()
    {
        UserName = userName,
        Items = new List<ShoppingCartItem>
        {
            new() { ProductId = Guid.NewGuid(), ProductName = "IPhone X",
                    Price = 950.00m, Quantity = 1, Color = "Black" },
            new() { ProductId = Guid.NewGuid(), ProductName = "Samsung S23",
                    Price = 850.00m, Quantity = 2, Color = "White" }
        }
    };

    // ─────────────────────────────────────────────────────────────────────
    // BEINT-05 — StoreBasket persiste en PostgreSQL Y escribe en Redis
    // ─────────────────────────────────────────────────────────────────────
    [Fact]
    public async Task StoreBasket_ShouldPersistInPostgresAndWriteToRedis()
    {
        // Arrange
        await using var session = _fixture.Store.LightweightSession();
        var repository = BuildRealRepository(session);
        var cart = SampleCart("alice");

        // Act — recorre decorador → Marten (INSERT real) → Redis (SET real)
        await repository.StoreBasket(cart);

        // Assert 1 — la entrada existe en Redis con el contenido correcto
        var cachedJson = await _fixture.Cache.GetStringAsync("alice");
        cachedJson.Should().NotBeNullOrEmpty();
        var cachedCart = JsonSerializer.Deserialize<ShoppingCart>(cachedJson!);
        cachedCart!.UserName.Should().Be("alice");
        cachedCart.Items.Should().HaveCount(2);
        cachedCart.TotalPrice.Should().Be(2650.00m); // 950*1 + 850*2

        // Assert 2 — la entrada tambien persiste en PostgreSQL (sesion nueva)
        await using var verifySession = _fixture.Store.LightweightSession();
        var fromDb = await verifySession.LoadAsync<ShoppingCart>("alice");
        fromDb.Should().NotBeNull();
        fromDb!.Items.Should().HaveCount(2);
    }

    // ─────────────────────────────────────────────────────────────────────
    // BEINT-06 — DeleteBasket elimina la entrada de Redis Y de PostgreSQL
    // ─────────────────────────────────────────────────────────────────────
    [Fact]
    public async Task DeleteBasket_ShouldRemoveFromBothRedisAndPostgres()
    {
        // Arrange — primero almacenar para tener algo que borrar
        await using var storeSession = _fixture.Store.LightweightSession();
        var storeRepo = BuildRealRepository(storeSession);
        await storeRepo.StoreBasket(SampleCart("bob"));

        // precondicion: Redis tiene la entrada
        (await _fixture.Cache.GetStringAsync("bob")).Should().NotBeNullOrEmpty();

        // Act — borrar mediante el repositorio real
        await using var deleteSession = _fixture.Store.LightweightSession();
        var deleteRepo = BuildRealRepository(deleteSession);
        var deleted = await deleteRepo.DeleteBasket("bob");

        // Assert 1 — operacion exitosa
        deleted.Should().BeTrue();

        // Assert 2 — Redis ya no tiene la entrada (RemoveAsync real)
        (await _fixture.Cache.GetStringAsync("bob")).Should().BeNullOrEmpty();

        // Assert 3 — PostgreSQL ya no tiene el documento
        await using var verifySession = _fixture.Store.LightweightSession();
        var fromDb = await verifySession.LoadAsync<ShoppingCart>("bob");
        fromDb.Should().BeNull();
    }
}
