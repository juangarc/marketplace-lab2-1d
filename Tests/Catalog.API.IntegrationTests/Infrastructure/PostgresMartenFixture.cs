using DotNet.Testcontainers.Builders;
using Marten;
using Testcontainers.PostgreSql;
using Weasel.Core;

namespace Catalog.API.IntegrationTests.Infrastructure;

/// <summary>
/// Fixture de integracion para el limite Catalog.API ↔ PostgreSQL.
///
/// Levanta un contenedor PostgreSQL REAL (postgres:16) mediante
/// Testcontainers y construye un DocumentStore de Marten REAL apuntando a
/// ese contenedor. NO hay mocks de la base de datos: cada test ejecuta SQL
/// real contra una BD efimera y aislada que se crea y destruye con la suite.
///
/// Esto es exactamente lo opuesto a las pruebas unitarias del Lab 1, donde
/// IDocumentSession se sustituia con NSubstitute. Aqui validamos que el
/// mapeo objeto → documento JSONB, la generacion de identidad y el
/// round-trip de persistencia funcionan de extremo a extremo.
/// </summary>
public sealed class PostgresMartenFixture : IAsyncLifetime
{
    private readonly PostgreSqlContainer _postgres = new PostgreSqlBuilder()
        .WithImage("postgres:16")
        .WithDatabase("catalogdb_test")
        .WithUsername("postgres")
        .WithPassword("postgres")
        .WithWaitStrategy(Wait.ForUnixContainer().UntilCommandIsCompleted("pg_isready"))
        .Build();

    public DocumentStore Store { get; private set; } = default!;

    public async Task InitializeAsync()
    {
        await _postgres.StartAsync();

        // DocumentStore real de Marten contra el Postgres del contenedor.
        // CreateOrUpdate permite que Marten genere automaticamente la tabla
        // mt_doc_product en el primer uso, igual que en produccion.
        Store = DocumentStore.For(options =>
        {
            options.Connection(_postgres.GetConnectionString());
            options.AutoCreateSchemaObjects = AutoCreate.CreateOrUpdate;
        });
    }

    public async Task DisposeAsync()
    {
        Store.Dispose();
        await _postgres.DisposeAsync();
    }

    /// <summary>
    /// Deja la tabla de productos vacia entre tests para garantizar
    /// aislamiento y determinismo (cada caso parte de un estado limpio).
    /// </summary>
    public async Task ResetAsync()
    {
        await using var session = Store.LightweightSession();
        session.DeleteWhere<Catalog.API.Models.Product>(_ => true);
        await session.SaveChangesAsync();
    }
}

/// <summary>
/// Coleccion xUnit que comparte un unico contenedor PostgreSQL entre todas
/// las clases de prueba del proyecto, evitando el costo de arrancar un
/// contenedor por clase.
/// </summary>
[CollectionDefinition("PostgresMarten")]
public class PostgresMartenCollection : ICollectionFixture<PostgresMartenFixture>
{
}
