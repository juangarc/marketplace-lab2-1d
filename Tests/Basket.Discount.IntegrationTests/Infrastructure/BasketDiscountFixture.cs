using Discount.Grpc;
using Discount.Grpc.Data;
using Discount.Grpc.Services;
using Grpc.Net.Client;
using Marten;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Testcontainers.PostgreSql;
using Weasel.Core;

namespace Basket.Discount.IntegrationTests.Infrastructure;

/// <summary>
/// Fixture para el limite servicio ↔ servicio: Basket.API ↔ Discount.Grpc.
///
/// Levanta DOS piezas de infraestructura real:
///
///  1. Un servidor gRPC in-process (TestServer de ASP.NET Core) que aloja el
///     DiscountService REAL de produccion, respaldado por un DiscountContext
///     EF Core REAL sobre SQLite (con los cupones semilla). Sobre ese servidor
///     se construye un DiscountProtoServiceClient REAL que viaja por HTTP/2.
///
///  2. Un PostgreSQL real (Testcontainers) + DocumentStore de Marten para que
///     el StoreBasketCommandHandler persista el carrito como en produccion.
///
/// Asi, cuando un test invoca el handler real de Basket, la llamada
/// GetDiscountAsync recorre de verdad el canal gRPC hasta el DiscountService y
/// vuelve con el cupon leido de SQLite. No hay mock del cliente de descuentos.
/// </summary>
public sealed class BasketDiscountFixture : IAsyncLifetime
{
    private readonly SqliteConnection _sqlite = new("DataSource=:memory:");
    private IHost _grpcHost = default!;
    private GrpcChannel _channel = default!;

    private readonly PostgreSqlContainer _postgres = new PostgreSqlBuilder()
        .WithImage("postgres:16")
        .WithDatabase("basketdb_test")
        .WithUsername("postgres")
        .WithPassword("postgres")
        .Build();

    public DocumentStore Store { get; private set; } = default!;
    public DiscountProtoService.DiscountProtoServiceClient DiscountClient { get; private set; } = default!;

    public async Task InitializeAsync()
    {
        _sqlite.Open();
        await _postgres.StartAsync();

        // ── Servidor gRPC in-process con el DiscountService real ──────────
        _grpcHost = await new HostBuilder()
            .ConfigureWebHost(webBuilder =>
            {
                webBuilder
                    .UseTestServer()
                    .ConfigureServices(services =>
                    {
                        services.AddGrpc();
                        services.AddDbContext<DiscountContext>(opts =>
                            opts.UseSqlite(_sqlite));
                    })
                    .Configure(app =>
                    {
                        // Crea el esquema + datos semilla en SQLite.
                        using (var scope = app.ApplicationServices.CreateScope())
                        {
                            var ctx = scope.ServiceProvider.GetRequiredService<DiscountContext>();
                            ctx.Database.EnsureCreated();
                        }

                        app.UseRouting();
                        app.UseEndpoints(endpoints =>
                            endpoints.MapGrpcService<DiscountService>());
                    });
            })
            .StartAsync();

        // Canal gRPC real sobre el TestServer (HTTP/2 in-process).
        var testServer = _grpcHost.GetTestServer();
        _channel = GrpcChannel.ForAddress(testServer.BaseAddress, new GrpcChannelOptions
        {
            HttpHandler = testServer.CreateHandler()
        });
        DiscountClient = new DiscountProtoService.DiscountProtoServiceClient(_channel);

        // ── PostgreSQL real para la persistencia del carrito ──────────────
        Store = DocumentStore.For(options =>
        {
            options.Connection(_postgres.GetConnectionString());
            options.AutoCreateSchemaObjects = AutoCreate.CreateOrUpdate;
            options.Schema.For<Basket.API.Models.ShoppingCart>().Identity(x => x.UserName);
        });
    }

    public async Task DisposeAsync()
    {
        _channel.Dispose();
        await _grpcHost.StopAsync();
        _grpcHost.Dispose();
        Store.Dispose();
        _sqlite.Dispose();
        await _postgres.DisposeAsync();
    }

    public async Task ResetBasketAsync()
    {
        await using var session = Store.LightweightSession();
        session.DeleteWhere<Basket.API.Models.ShoppingCart>(_ => true);
        await session.SaveChangesAsync();
    }
}

[CollectionDefinition("BasketDiscount")]
public class BasketDiscountCollection : ICollectionFixture<BasketDiscountFixture>
{
}
