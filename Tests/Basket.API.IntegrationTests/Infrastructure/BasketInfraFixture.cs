using Marten;
using Microsoft.Extensions.Caching.Distributed;
using Microsoft.Extensions.Caching.StackExchangeRedis;
using Microsoft.Extensions.Options;
using Testcontainers.PostgreSql;
using Testcontainers.Redis;
using Weasel.Core;

namespace Basket.API.IntegrationTests.Infrastructure;

/// <summary>
/// Fixture de integracion para el limite Basket.API ↔ (PostgreSQL + Redis).
///
/// Levanta DOS contenedores reales con Testcontainers:
///   • postgres:16  → almacen persistente de Marten (BasketRepository)
///   • redis:7      → cache distribuida (CachedBasketRepository)
///
/// Con ambos disponibles podemos validar el comportamiento real del patron
/// decorador Cache-Aside del sistema: el CachedBasketRepository envuelve al
/// BasketRepository y mantiene Redis y PostgreSQL sincronizados. Nada de
/// esto es observable con mocks; requiere infraestructura real.
/// </summary>
public sealed class BasketInfraFixture : IAsyncLifetime
{
    private readonly PostgreSqlContainer _postgres = new PostgreSqlBuilder()
        .WithImage("postgres:16")
        .WithDatabase("basketdb_test")
        .WithUsername("postgres")
        .WithPassword("postgres")
        .Build();

    private readonly RedisContainer _redis = new RedisBuilder()
        .WithImage("redis:7")
        .Build();

    public DocumentStore Store { get; private set; } = default!;
    public IDistributedCache Cache { get; private set; } = default!;

    public async Task InitializeAsync()
    {
        await Task.WhenAll(_postgres.StartAsync(), _redis.StartAsync());

        // Marten configurado igual que en Basket.API.Program: identidad por UserName.
        Store = DocumentStore.For(options =>
        {
            options.Connection(_postgres.GetConnectionString());
            options.AutoCreateSchemaObjects = AutoCreate.CreateOrUpdate;
            options.Schema.For<Basket.API.Models.ShoppingCart>().Identity(x => x.UserName);
        });

        // Cache Redis real usando el mismo proveedor que produccion.
        var redisOptions = Options.Create(new RedisCacheOptions
        {
            Configuration = _redis.GetConnectionString()
        });
        Cache = new RedisCache(redisOptions);
    }

    public async Task DisposeAsync()
    {
        Store.Dispose();
        await Task.WhenAll(_postgres.DisposeAsync().AsTask(), _redis.DisposeAsync().AsTask());
    }

    public async Task ResetAsync()
    {
        await using var session = Store.LightweightSession();
        session.DeleteWhere<Basket.API.Models.ShoppingCart>(_ => true);
        await session.SaveChangesAsync();
    }
}

[CollectionDefinition("BasketInfra")]
public class BasketInfraCollection : ICollectionFixture<BasketInfraFixture>
{
}
