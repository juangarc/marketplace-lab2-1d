using Discount.Grpc;
using Discount.Grpc.IntegrationTests.Infrastructure;
using Discount.Grpc.Services;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using NSubstitute;

namespace Discount.Grpc.IntegrationTests.Services;

/// <summary>
/// Pruebas de INTEGRACION para el limite Discount.Grpc (servicio) ↔ SQLite (BD).
///
/// Se instancia el DiscountService REAL con un DiscountContext REAL sobre
/// SQLite. El unico doble es el ILogger (cross-cutting) y el
/// ServerCallContext (transporte gRPC). Toda la logica de datos —consultas
/// LINQ traducidas a SQL, Add/Remove, SaveChanges, datos semilla— se ejecuta
/// de verdad contra la base de datos.
///
/// Mapa a los casos de diseno del informe:
///   BEINT-07  GetDiscount sobre cupon semilla devuelve el monto persistido
///   BEINT-08  CreateDiscount + GetDiscount: round-trip de escritura/lectura
/// </summary>
public class DiscountServiceIntegrationTests : IClassFixture<SqliteDiscountFixture>
{
    private readonly SqliteDiscountFixture _fixture;
    private readonly ILogger<DiscountService> _logger;

    public DiscountServiceIntegrationTests(SqliteDiscountFixture fixture)
    {
        _fixture = fixture;
        _logger = Substitute.For<ILogger<DiscountService>>();
    }

    // ─────────────────────────────────────────────────────────────────────
    // BEINT-07 — GetDiscount recupera un cupon semilla real desde SQLite
    // ─────────────────────────────────────────────────────────────────────
    [Fact]
    public async Task GetDiscount_ForSeededProduct_ShouldReturnPersistedCoupon()
    {
        // Arrange — contexto real con los datos semilla (IPhone X = 150)
        await using var context = _fixture.CreateContext();
        var service = new DiscountService(context, _logger);

        // Act — consulta LINQ → SQL real contra SQLite
        var coupon = await service.GetDiscount(
            new GetDiscountRequest { ProductName = "IPhone X" },
            TestServerCallContext.Create());

        // Assert — coincide con el HasData de DiscountContext
        coupon.Should().NotBeNull();
        coupon.ProductName.Should().Be("IPhone X");
        coupon.Amount.Should().Be(150);
        coupon.Description.Should().Be("IPhone Discount");
    }

    // ─────────────────────────────────────────────────────────────────────
    //  GetDiscount para producto inexistente devuelve el cupon "No Discount"
    // ─────────────────────────────────────────────────────────────────────
    [Fact]
    public async Task GetDiscount_ForUnknownProduct_ShouldReturnNoDiscountFallback()
    {
        // Arrange
        await using var context = _fixture.CreateContext();
        var service = new DiscountService(context, _logger);

        // Act
        var coupon = await service.GetDiscount(
            new GetDiscountRequest { ProductName = "Producto Inexistente" },
            TestServerCallContext.Create());

        // Assert — comportamiento de respaldo del servicio cuando la consulta
        // real a SQLite no encuentra filas.
        coupon.Amount.Should().Be(0);
        coupon.ProductName.Should().Be("No Discount");
    }

    // ─────────────────────────────────────────────────────────────────────
    // BEINT-08 — CreateDiscount escribe en SQLite y GetDiscount lo recupera
    // ─────────────────────────────────────────────────────────────────────
    [Fact]
    public async Task CreateDiscount_ThenGetDiscount_ShouldRoundTripThroughDatabase()
    {
        // Arrange
        await using var context = _fixture.CreateContext();
        var service = new DiscountService(context, _logger);

        var newCoupon = new CouponModel
        {
            ProductName = "Macbook Pro",
            Description = "Apple laptop discount",
            Amount = 300
        };

        // Act 1 — INSERT real (Add + SaveChanges) contra SQLite
        var created = await service.CreateDiscount(
            new CreateDiscountRequest { Coupon = newCoupon },
            TestServerCallContext.Create());

        created.ProductName.Should().Be("Macbook Pro");

        // Act 2 — lectura del cupon recien creado en un contexto NUEVO,
        // forzando una consulta real a la BD (no a EF change-tracker).
        await using var freshContext = _fixture.CreateContext(seed: false);
        var freshService = new DiscountService(freshContext, _logger);
        var fetched = await freshService.GetDiscount(
            new GetDiscountRequest { ProductName = "Macbook Pro" },
            TestServerCallContext.Create());

        // Assert — el dato sobrevivio el viaje completo a SQLite y de vuelta
        fetched.ProductName.Should().Be("Macbook Pro");
        fetched.Amount.Should().Be(300);
        fetched.Description.Should().Be("Apple laptop discount");
    }
}
