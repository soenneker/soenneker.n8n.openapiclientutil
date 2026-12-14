using System;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Configuration;
using Microsoft.Kiota.Abstractions.Authentication;
using Microsoft.Kiota.Http.HttpClientLibrary;
using Soenneker.Dictionaries.SingletonKeys;
using Soenneker.Extensions.Configuration;
using Soenneker.Extensions.ValueTask;
using Soenneker.N8n.HttpClients.Abstract;
using Soenneker.N8n.OpenApiClientUtil.Abstract;
using Soenneker.N8n.OpenApiClient;

namespace Soenneker.N8n.OpenApiClientUtil;

/// <inheritdoc cref="IN8nOpenApiClientUtil" />
public sealed class N8nOpenApiClientUtil : IN8nOpenApiClientUtil
{
    private volatile Tuple<string, string>? _lastBaseUrl;
    private readonly SingletonKeyDictionary<(string ApiKey, string BaseUrl), N8nOpenApiClient> _clients;
    private readonly IN8nOpenApiHttpClient _httpClientUtil;
    private readonly IConfiguration _configuration;
    private readonly string? _baseUrl;

    public N8nOpenApiClientUtil(IN8nOpenApiHttpClient httpClientUtil, IConfiguration configuration)
    {
        _httpClientUtil = httpClientUtil;
        _configuration = configuration;
        _baseUrl = configuration["N8n:ClientBaseUrl"];
        _clients = new SingletonKeyDictionary<(string ApiKey, string BaseUrl), N8nOpenApiClient>(CreateClient);
    }

    private async ValueTask<N8nOpenApiClient> CreateClient((string ApiKey, string BaseUrl) connectionKey, CancellationToken token)
    {
        (string apiKey, string baseUrl) = connectionKey;
        HttpClient httpClient = await _httpClientUtil.Get(apiKey, baseUrl, token).NoSync();
        var requestAdapter = new HttpClientRequestAdapter(
            new AnonymousAuthenticationProvider(), httpClient: httpClient)
        {
            BaseUrl = baseUrl
        };

        return new N8nOpenApiClient(requestAdapter);
    }

    public ValueTask<N8nOpenApiClient> Get(CancellationToken cancellationToken = default)
    {
        return Get(_configuration.GetStringStrict("N8n:ApiKey"), GetConfiguredBaseUrl(), cancellationToken);
    }

    public ValueTask<N8nOpenApiClient> Get(string apiKey, CancellationToken cancellationToken = default)
    {
        return Get(apiKey, GetConfiguredBaseUrl(), cancellationToken);
    }

    public ValueTask<N8nOpenApiClient> Get(string apiKey, string baseUrl, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(apiKey);
        ArgumentException.ThrowIfNullOrWhiteSpace(baseUrl);

        if (apiKey.Contains('\0'))
            throw new ArgumentException("A credential cannot contain a null character.", nameof(apiKey));

        // Cache only URI normalization. Different credentials for the same endpoint share this work.
        Tuple<string, string>? url = _lastBaseUrl;
        if (url == null || url.Item1 != baseUrl)
        {
            string normalized = new Uri(baseUrl, UriKind.Absolute).AbsoluteUri.TrimEnd('/');
            _lastBaseUrl = url = Tuple.Create(baseUrl, normalized);
        }

        return _clients.Get((apiKey, url.Item2), cancellationToken);
    }

    private string GetConfiguredBaseUrl()
    {
        return _baseUrl ?? throw new InvalidOperationException("N8n:ClientBaseUrl must be configured when a base URL is not supplied explicitly.");
    }

    public void Dispose()
    {
        _lastBaseUrl = null;
        _clients.Dispose();
    }

    public ValueTask DisposeAsync()
    {
        _lastBaseUrl = null;
        return _clients.DisposeAsync();
    }
}
