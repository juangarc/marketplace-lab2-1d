using Discount.Grpc.Data;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;

namespace Discount.Grpc.IntegrationTests.Infrastructure;

/// <summary>
/// Fixture de integracion para el limite Discount.Grpc ↔ SQLite (EF Core).
///
/// Crea un DiscountContext REAL respaldado por una base de datos SQLite REAL
/// en memoria (con conexion mantenida abierta para que la BD sobreviva entre
/// operaciones). Se invoca EnsureCreated + el mismo seed HasData que
/// produccion, de modo que los cupones semilla ("IPhone X", "Samsung 10")
/// existan tal como en el sistema desplegado.
///
/// A diferencia de una prueba unitaria que mockearia el DbContext, aqui las
/// consultas LINQ se traducen a SQL real y se ejecutan contra SQLite. Esto
/// valida el mapeo de la entidad Coupon y la semantica real de las consultas.
/// </summary>
public sealed class SqliteDiscountFixture : IDisposable
{
    private readonly SqliteConnection _connection;

    public SqliteDiscountFixture()
    {
        // "DataSource=:memory:" + conexion abierta = BD viva durante el test.
        _connection = new SqliteConnection("DataSource=:memory:");
        _connection.Open();
    }

    /// <summary>
    /// Devuelve un DiscountContext nuevo sobre la misma conexion SQLite,
    /// con el esquema creado y los datos semilla aplicados.
    /// </summary>
    public DiscountContext CreateContext(bool seed = true)
    {
        var options = new DbContextOptionsBuilder<DiscountContext>()
            .UseSqlite(_connection)
            .Options;

        var context = new DiscountContext(options);
        context.Database.EnsureCreated(); // aplica el HasData del OnModelCreating
        return context;
    }

    public void Dispose() => _connection.Dispose();
}
