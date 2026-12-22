using System;
using System.Collections.Generic;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Configuration;
using Soenneker.Dtos.HttpClientOptions;
using Soenneker.Extensions.Configuration;
using Soenneker.Tailscale.HttpClients.Abstract;
using Soenneker.Utils.HttpClientCache.Abstract;

namespace Soenneker.Tailscale.HttpClients;

/// <inheritdoc cref="ITailscaleOpenApiHttpClient" />
public sealed class TailscaleOpenApiHttpClient : ITailscaleOpenApiHttpClient
{
    private readonly IHttpClientCache _httpClientCache;
    private readonly IConfiguration _config;
    private string? _cacheKey;

    private static readonly Uri _prodBaseAddress = new("https://api.tailscale.com/api/v2/");

    public TailscaleOpenApiHttpClient(IHttpClientCache httpClientCache, IConfiguration config)
    {
        _httpClientCache = httpClientCache;
        _config = config;
    }

    public ValueTask<HttpClient> Get(CancellationToken cancellationToken = default)
    {
        return _httpClientCache.Get(Volatile.Read(ref _cacheKey) ?? InitializeCacheKey(), _config, static config =>
        {
            string? baseUrl = config["Tailscale:ClientBaseUrl"];
            if (baseUrl is not null && (!baseUrl.EndsWith('/') || baseUrl.EndsWith("//", StringComparison.Ordinal)))
                baseUrl = string.Concat(baseUrl.AsSpan().TrimEnd('/'), "/");

            var apiKey = config.GetStringStrict("Tailscale:ApiKey");
            string authHeaderName = config["Tailscale:AuthHeaderName"] ?? "Authorization";
            string? template = config["Tailscale:AuthHeaderValueTemplate"];
            string authHeaderValue = template is null ? "Bearer " + apiKey : template.Replace("{token}", apiKey, StringComparison.Ordinal);

            return new HttpClientOptions
            {
                BaseAddress = baseUrl is null ? _prodBaseAddress : new Uri(baseUrl),
                DefaultRequestHeaders = new Dictionary<string, string>
                {
                    {authHeaderName, authHeaderValue},
                }
            };
        }, cancellationToken);
    }

    private string InitializeCacheKey()
    {
        Span<byte> bytes = stackalloc byte[16];
        Guid.NewGuid().TryWriteBytes(bytes);
        string key = System.Buffers.Text.Base64Url.EncodeToString(bytes);
        return Interlocked.CompareExchange(ref _cacheKey, key, null) ?? key;
    }

    public void Dispose()
    {
        if (Volatile.Read(ref _cacheKey) is { } key)
            _httpClientCache.RemoveSync(key);
    }

    public ValueTask DisposeAsync()
    {
        return Volatile.Read(ref _cacheKey) is { } key ? _httpClientCache.Remove(key) : default;
    }
}
