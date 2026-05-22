using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Marten;
using Testcontainers.PostgreSql;

namespace Catalog.Http.IntegrationTests.Fixtures;

/// <summary>
/// Fixture que levanta Catalog.API completo con WebApplicationFactory sobre un
/// PostgreSQL real (Testcontainers). Garantiza una base de datos limpia y
/// aislada para cada sesión de pruebas.
///
/// Nota de equipo: esta infraestructura reutiliza el CatalogApiFixture
/// desarrollado por el equipo en su primera versión del laboratorio. Aquí se
/// emplea para probar el borde "cliente HTTP ↔ API REST ↔ PostgreSQL" de forma
/// directa (sin encadenar el Gateway ni un navegador), de modo que la suite
/// compila y se ejecuta de manera determinista.
/// </summary>
public class CatalogApiFixture : IAsyncLifetime
{
    private PostgreSqlContainer? _postgreSqlContainer;
    public WebApplicationFactory<Catalog.API.Program>? CatalogFactory { get; private set; }
    public HttpClient? CatalogClient { get; private set; }
    public string? CatalogApiUrl { get; private set; }

    public async Task InitializeAsync()
    {
        // 1. Iniciar contenedor PostgreSQL real
        _postgreSqlContainer = new PostgreSqlBuilder()
            .WithImage("postgres:16-alpine")
            .WithDatabase("CatalogDb")
            .WithUsername("postgres")
            .WithPassword("postgres")
            .WithCleanUp(true)
            .Build();

        await _postgreSqlContainer.StartAsync();

        // 2. Configurar Catalog.API con la cadena de conexión del contenedor
        CatalogFactory = new WebApplicationFactory<Catalog.API.Program>()
            .WithWebHostBuilder(builder =>
            {
                builder.UseEnvironment("Testing");
                
                builder.ConfigureAppConfiguration((context, config) =>
                {
                    config.AddInMemoryCollection(new Dictionary<string, string?>
                    {
                        ["ConnectionStrings:Database"] = _postgreSqlContainer.GetConnectionString()
                    });
                });

                builder.ConfigureTestServices(services =>
                {
                    // Reconfigurar Marten con la conexión del Testcontainer
                    var descriptor = services.SingleOrDefault(d => d.ServiceType == typeof(IDocumentStore));
                    if (descriptor != null)
                        services.Remove(descriptor);

                    services.AddMarten(opts =>
                    {
                        opts.Connection(_postgreSqlContainer.GetConnectionString());
                        opts.DatabaseSchemaName = "catalog";
                    }).UseLightweightSessions();
                });
            });

        CatalogClient = CatalogFactory.CreateClient();
        
        // Obtener URL real del servidor de prueba
        CatalogApiUrl = CatalogClient.BaseAddress?.ToString().TrimEnd('/');
        
        // 3. Inicializar esquema de BD
        await InitializeDatabaseSchema();
    }

    private async Task InitializeDatabaseSchema()
    {
        using var scope = CatalogFactory!.Services.CreateScope();
        var store = scope.ServiceProvider.GetRequiredService<IDocumentStore>();
        
        // Aplicar migraciones de Marten
        await store.Advanced.Clean.CompletelyRemoveAllAsync();
        await store.Storage.ApplyAllConfiguredChangesToDatabaseAsync();
    }

    public async Task DisposeAsync()
    {
        CatalogClient?.Dispose();
        CatalogFactory?.Dispose();
        
        if (_postgreSqlContainer != null)
            await _postgreSqlContainer.DisposeAsync();
    }

    /// <summary>
    /// Limpia todos los datos de la BD entre pruebas individuales
    /// </summary>
    public async Task ResetDatabaseAsync()
    {
        using var scope = CatalogFactory!.Services.CreateScope();
        var store = scope.ServiceProvider.GetRequiredService<IDocumentStore>();
        await store.Advanced.Clean.CompletelyRemoveAllAsync();
    }
}

/// <summary>
/// Colección xUnit que comparte el contenedor PostgreSQL + Catalog.API
/// entre todas las clases de prueba de esta suite.
/// </summary>
[CollectionDefinition("CatalogHttp")]
public class CatalogHttpCollection : ICollectionFixture<CatalogApiFixture>
{
}
