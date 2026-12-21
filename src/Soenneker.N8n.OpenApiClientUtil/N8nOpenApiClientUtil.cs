using System;
using System.Collections.Concurrent;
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
    private static readonly AnonymousAuthenticationProvider _authenticationProvider = new();
    private volatile Tuple<string, string>? _primaryEndpoint;
    private ConcurrentDictionary<string, string>? _otherEndpoints;
    private readonly SingletonKeyDictionary<(string ApiKey, string BaseUrl), N8nOpenApiClient> _clients;
    private readonly IConfiguration _configuration;
    private readonly string? _baseUrl;

    public N8nOpenApiClientUtil(IN8nOpenApiHttpClient httpClientUtil, IConfiguration configuration)
    {
        _configuration = configuration;
        _baseUrl = configuration["N8n:ClientBaseUrl"];
        _clients = new SingletonKeyDictionary<(string ApiKey, string BaseUrl), N8nOpenApiClient>();
        _clients.SetInitialization(httpClientUtil, CreateClient);
    }

    private static async ValueTask<N8nOpenApiClient> CreateClient(IN8nOpenApiHttpClient httpClientUtil,
        (string ApiKey, string BaseUrl) connectionKey, CancellationToken token)
    {
        (string apiKey, string baseUrl) = connectionKey;
        HttpClient httpClient = await httpClientUtil.Get(apiKey, baseUrl, token).NoSync();
        var requestAdapter = new HttpClientRequestAdapter(
            _authenticationProvider, httpClient: httpClient)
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
        Tuple<string, string>? endpoint = _primaryEndpoint;
        string normalized = endpoint?.Item1 == baseUrl ? endpoint.Item2 : NormalizeEndpoint(baseUrl, endpoint);
        return _clients.Get((apiKey, normalized), cancellationToken);
    }

    private static string Canonicalize(string baseUrl) => new Uri(baseUrl, UriKind.Absolute).AbsoluteUri.TrimEnd('/');

    private string NormalizeEndpoint(string baseUrl, Tuple<string, string>? previous)
    {
        // Keep single-endpoint providers free of extra cache storage.
        if (previous is null)
        {
            string normalized = Canonicalize(baseUrl);
            _primaryEndpoint = Tuple.Create(baseUrl, normalized);
            return normalized;
        }

        ConcurrentDictionary<string, string> cache = LazyInitializer.EnsureInitialized(ref _otherEndpoints,
            static () => new ConcurrentDictionary<string, string>(2, 7, StringComparer.Ordinal));
        if (cache.TryGetValue(baseUrl, out string? value))
            return value;

        value = Canonicalize(baseUrl);
        // Bound alternate spellings without taking a lock on cache hits.
        lock (cache)
        {
            if (cache.Count < 64)
                cache.TryAdd(baseUrl, value);
            else
                _primaryEndpoint = Tuple.Create(baseUrl, value);
        }

        return value;
    }

    private string GetConfiguredBaseUrl()
    {
        return _baseUrl ?? throw new InvalidOperationException("N8n:ClientBaseUrl must be configured when a base URL is not supplied explicitly.");
    }

    public void Dispose()
    {
        _primaryEndpoint = null;
        _otherEndpoints = null;
        _clients.Dispose();
    }

    public ValueTask DisposeAsync()
    {
        _primaryEndpoint = null;
        _otherEndpoints = null;
        return _clients.DisposeAsync();
    }
}
