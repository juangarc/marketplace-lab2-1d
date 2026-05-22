using Grpc.Core;

namespace Discount.Grpc.IntegrationTests.Infrastructure;

/// <summary>
/// Implementacion minima de ServerCallContext para invocar los metodos del
/// DiscountService fuera de un host gRPC. Solo provee el contexto de
/// transporte que la firma exige; NO sustituye ninguna logica de negocio ni
/// la capa de datos (esas se ejercitan de verdad contra SQLite).
/// </summary>
public sealed class TestServerCallContext : ServerCallContext
{
    public static TestServerCallContext Create() => new();

    protected override string MethodCore => "/discount.DiscountProtoService/Test";
    protected override string HostCore => "localhost";
    protected override string PeerCore => "localhost";
    protected override DateTime DeadlineCore => DateTime.UtcNow.AddMinutes(1);
    protected override Metadata RequestHeadersCore => new();
    protected override CancellationToken CancellationTokenCore => CancellationToken.None;
    protected override Metadata ResponseTrailersCore { get; } = new();
    protected override Status StatusCore { get; set; }
    protected override WriteOptions? WriteOptionsCore { get; set; }
    protected override AuthContext AuthContextCore => new(string.Empty, new Dictionary<string, List<AuthProperty>>());

    protected override ContextPropagationToken CreatePropagationTokenCore(ContextPropagationOptions? options)
        => throw new NotImplementedException();
    protected override Task WriteResponseHeadersAsyncCore(Metadata responseHeaders)
        => Task.CompletedTask;
}
