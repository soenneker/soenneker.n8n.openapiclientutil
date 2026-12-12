using System;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Soenneker.N8n.OpenApiClientUtil.Abstract;
using Soenneker.N8n.OpenApiClientUtil.Registrars;

namespace Soenneker.N8n.OpenApiClientUtil.Tests;

public sealed class ConnectionKeyTests
{
    [Test]
    public async Task LookupIncludesBothCredentialAndEndpoint(CancellationToken cancellationToken)
    {
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddSingleton<IConfiguration>(new ConfigurationBuilder().AddInMemoryCollection().Build());
        services.AddN8nOpenApiClientUtilAsScoped();
        await using var provider = services.BuildServiceProvider();
        await using var scope = provider.CreateAsyncScope();
        var util = scope.ServiceProvider.GetRequiredService<IN8nOpenApiClientUtil>();
        const string endpoint = "https://example.invalid/api";
        var client = await util.Get("first", endpoint, cancellationToken);
        if (!ReferenceEquals(client, await util.Get("first", endpoint + "/", cancellationToken)))
            throw new InvalidOperationException("Trailing slash changed the client.");
        if (ReferenceEquals(client, await util.Get("first", endpoint + "/v2", cancellationToken)))
            throw new InvalidOperationException("Endpoint change reused the client.");
        if (ReferenceEquals(client, await util.Get("second", endpoint, cancellationToken)))
            throw new InvalidOperationException("Key change reused the client.");
    }
}
