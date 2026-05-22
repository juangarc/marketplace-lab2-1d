using Basket.API.Basket.StoreBasket;
using Basket.API.Data;
using Basket.API.Models;
using Basket.Discount.IntegrationTests.Infrastructure;
using FluentAssertions;

namespace Basket.Discount.IntegrationTests.Basket;

/// <summary>
/// Pruebas de INTEGRACION para el limite servicio ↔ servicio:
/// Basket.API ↔ Discount.Grpc.
///
/// Se instancia el StoreBasketCommandHandler REAL de Basket y se le inyecta:
///   • un BasketRepository REAL (Marten + PostgreSQL en Testcontainers)
///   • un DiscountProtoServiceClient REAL conectado por gRPC al DiscountService
///     REAL (sobre SQLite con datos semilla).
///
/// Cuando el handler procesa el carrito, su metodo DeductDiscount realiza
/// llamadas gRPC reales (GetDiscountAsync) que viajan hasta el servicio de
/// descuentos y vuelven con los cupones leidos de la base de datos. No hay
/// ningun doble del cliente gRPC: se valida la conversacion entre ambos
/// microservicios y el efecto del descuento sobre los precios.
///
/// Mapa a los casos de diseno del informe:
///   SVCINT-01  El descuento de un cupon semilla se aplica al precio del item
///   SVCINT-02  Un producto sin cupon conserva su precio (camino "No Discount")
///   SVCINT-03  Carrito mixto: solo los items con cupon reciben descuento, y el
///              carrito con precios ya descontados se persiste en PostgreSQL
/// </summary>
[Collection("BasketDiscount")]
public class BasketStoreWithDiscountIntegrationTests : IAsyncLifetime
{
    private readonly BasketDiscountFixture _fixture;

    public BasketStoreWithDiscountIntegrationTests(BasketDiscountFixture fixture)
    {
        _fixture = fixture;
    }

    public Task InitializeAsync() => _fixture.ResetBasketAsync();
    public Task DisposeAsync() => Task.CompletedTask;

    private StoreBasketCommandHandler BuildRealHandler(IDocumentSession session)
    {
        // Composicion equivalente a la de produccion: repositorio Marten real
        // + cliente gRPC real hacia Discount. (Se usa el BasketRepository base;
        // el decorador de cache no participa en este limite.)
        var repository = new BasketRepository(session);
        return new StoreBasketCommandHandler(repository, _fixture.DiscountClient);
    }

    // ─────────────────────────────────────────────────────────────────────
    // SVCINT-01 — El cupon semilla "IPhone X" (150) se aplica al precio
    // ─────────────────────────────────────────────────────────────────────
    [Fact]
    public async Task StoreBasket_WithSeededCoupon_ShouldApplyDiscountFromGrpcService()
    {
        // Arrange — item cuyo ProductName coincide con un cupon semilla.
        await using var session = _fixture.Store.LightweightSession();
        var handler = BuildRealHandler(session);

        var cart = new ShoppingCart
        {
            UserName = "alice",
            Items = new List<ShoppingCartItem>
            {
                new() { ProductId = Guid.NewGuid(), ProductName = "IPhone X",
                        Price = 950.00m, Quantity = 1, Color = "Black" }
            }
        };

        // Act — el handler llama por gRPC real a GetDiscount("IPhone X")=150
        var result = await handler.Handle(new StoreBasketCommand(cart), CancellationToken.None);

        // Assert — precio descontado: 950 - 150 = 800
        result.UserName.Should().Be("alice");

        await using var verify = _fixture.Store.LightweightSession();
        var stored = await verify.LoadAsync<ShoppingCart>("alice");
        stored.Should().NotBeNull();
        stored!.Items.Single().Price.Should().Be(800.00m);
    }

    // ─────────────────────────────────────────────────────────────────────
    // SVCINT-02 — Producto sin cupon: el servicio devuelve "No Discount" (0)
    // ─────────────────────────────────────────────────────────────────────
    [Fact]
    public async Task StoreBasket_WithUnknownProduct_ShouldKeepOriginalPrice()
    {
        // Arrange — ProductName que no existe en la tabla de cupones.
        await using var session = _fixture.Store.LightweightSession();
        var handler = BuildRealHandler(session);

        var cart = new ShoppingCart
        {
            UserName = "bob",
            Items = new List<ShoppingCartItem>
            {
                new() { ProductId = Guid.NewGuid(), ProductName = "Producto Sin Cupon",
                        Price = 500.00m, Quantity = 1, Color = "Red" }
            }
        };

        // Act — gRPC real devuelve el cupon de respaldo con Amount=0
        await handler.Handle(new StoreBasketCommand(cart), CancellationToken.None);

        // Assert — el precio no cambia: 500 - 0 = 500
        await using var verify = _fixture.Store.LightweightSession();
        var stored = await verify.LoadAsync<ShoppingCart>("bob");
        stored!.Items.Single().Price.Should().Be(500.00m);
    }

    // ─────────────────────────────────────────────────────────────────────
    // SVCINT-03 — Carrito mixto: descuento selectivo y persistencia final
    // ─────────────────────────────────────────────────────────────────────
    [Fact]
    public async Task StoreBasket_WithMixedItems_ShouldDiscountOnlyCoupledItemsAndPersist()
    {
        // Arrange — un item con cupon semilla y otro sin cupon.
        await using var session = _fixture.Store.LightweightSession();
        var handler = BuildRealHandler(session);

        var cart = new ShoppingCart
        {
            UserName = "carol",
            Items = new List<ShoppingCartItem>
            {
                new() { ProductId = Guid.NewGuid(), ProductName = "Samsung 10",
                        Price = 700.00m, Quantity = 1, Color = "Blue" },  // cupon = 100
                new() { ProductId = Guid.NewGuid(), ProductName = "Accesorio Generico",
                        Price = 50.00m,  Quantity = 2, Color = "Black" }  // sin cupon
            }
        };

        // Act — dos llamadas gRPC reales, una por item
        await handler.Handle(new StoreBasketCommand(cart), CancellationToken.None);

        // Assert — Samsung 10: 700-100=600 ; accesorio: 50-0=50
        await using var verify = _fixture.Store.LightweightSession();
        var stored = await verify.LoadAsync<ShoppingCart>("carol");
        stored.Should().NotBeNull();

        var samsung = stored!.Items.Single(i => i.ProductName == "Samsung 10");
        var accesorio = stored.Items.Single(i => i.ProductName == "Accesorio Generico");

        samsung.Price.Should().Be(600.00m);
        accesorio.Price.Should().Be(50.00m);

        // TotalPrice usa precios ya descontados: 600*1 + 50*2 = 700
        stored.TotalPrice.Should().Be(700.00m);
    }
}
