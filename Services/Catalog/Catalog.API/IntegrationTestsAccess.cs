// ════════════════════════════════════════════════════════════════════════
//  IntegrationTestsAccess.cs
// ════════════════════════════════════════════════════════════════════════
//  COLOCAR ESTE ARCHIVO EN: src/Services/Catalog/Catalog.API/
//
//  Los CommandHandler / QueryHandler de Catalog.API estan declarados como
//  `internal`. Las pruebas de integracion instancian esos handlers reales
//  (en lugar de mockearlos) para ejercitar el camino completo
//  handler → Marten → PostgreSQL. Para que el assembly de pruebas pueda ver
//  los tipos internos, se expone explicitamente mediante InternalsVisibleTo.
//
//  Este es el mismo mecanismo que habilita las pruebas unitarias del Lab 1
//  (que tambien instancian `new CreateProductCommandHandler(...)`).
// ════════════════════════════════════════════════════════════════════════

using System.Runtime.CompilerServices;

[assembly: InternalsVisibleTo("Catalog.API.UnitTests")]
[assembly: InternalsVisibleTo("Catalog.API.IntegrationTests")]
