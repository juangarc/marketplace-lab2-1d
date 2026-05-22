// ════════════════════════════════════════════════════════════════════════
//  ProgramAccess.cs
// ════════════════════════════════════════════════════════════════════════
//  COLOCAR ESTE ARCHIVO EN: src/Services/Catalog/Catalog.API/
//
//  Catalog.API usa top-level statements en Program.cs, por lo que su clase
//  Program es `internal` por defecto. WebApplicationFactory<Catalog.API.Program>
//  necesita que el tipo sea accesible desde el assembly de pruebas. Esta clase
//  parcial pública expone el punto de entrada sin alterar la lógica existente.
//
//  (Resuelve el motivo por el que la primera versión de las pruebas de
//  integración del equipo no compilaba: faltaba este tipo público.)
// ════════════════════════════════════════════════════════════════════════

namespace Catalog.API;

public partial class Program
{
}
