// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Net;
using System.Net.Http.Headers;
using System.Net.Security;
using System.Net.Sockets;
using System.Security.Cryptography.X509Certificates;
using Microsoft.Extensions.Logging;
using Microsoft.NET.Build.Containers.Resources;
using OrasProject.Oras.Registry;
using OrasProject.Oras.Registry.Remote;
using OrasProject.Oras.Registry.Remote.Auth;

namespace Microsoft.NET.Build.Containers;

internal interface IRepositoryFactory
{
    IRepository Create(string repositoryName);
}

internal sealed class OrasRepositoryFactory : IRepositoryFactory
{
    private const int DefaultChunkSizeBytes = 64 * 1024;
    // Preserve the SDK's ECR default when the registry does not advertise a minimum.
    private const int DefaultEcrChunkSizeBytes = 5_248_080;
    private static readonly TimeSpan s_longRequestTimeout = TimeSpan.FromMinutes(30);

    private readonly Uri _baseUri;
    private readonly IClient _client;
    private readonly RegistrySettings _settings;
    private readonly string _partitionId = Guid.NewGuid().ToString("N");

    internal OrasRepositoryFactory(Uri baseUri, IClient client, RegistrySettings settings)
    {
        _baseUri = baseUri;
        _client = client;
        _settings = settings;
    }

    internal OrasRepositoryFactory(string registryName, Uri baseUri, RegistrySettings settings, ILogger logger, RegistryMode mode)
        : this(baseUri, CreateClient(registryName, baseUri, settings, logger, mode), settings)
    {
    }

    public IRepository Create(string repositoryName) => new Repository(new RepositoryOptions
    {
        BlobUploadChunkSize = _settings.ChunkedUploadSizeBytes ?? (_baseUri.IsAmazonECRRegistry() ? DefaultEcrChunkSizeBytes : DefaultChunkSizeBytes),
        BlobUploadMode = _settings.ForceChunkedUpload ?
            BlobUploadMode.Chunked :
            BlobUploadMode.MonolithicWithChunkedFallback,
        Client = _client,
        PartitionId = _partitionId,
        PlainHttp = _baseUri.Scheme == Uri.UriSchemeHttp,
        Reference = Reference.Parse($"{_baseUri.Authority}/{repositoryName}"),
    });

    internal static Client CreateClient(string registryName, Uri baseUri, RegistrySettings settings, ILogger logger, RegistryMode mode,
        HttpMessageHandler? registryHandler = null, Func<Uri, HttpMessageHandler>? realmHandlerFactory = null,
        Func<TimeSpan, CancellationToken, Task>? retryDelay = null)
    {
        bool isInsecureRegistry = settings.IsInsecure;
        Client client = new(
            CreateHttpClient(registryName, baseUri, logger, isInsecureRegistry, allowAutoRedirect: true, registryHandler, retryDelay),
            CreateHttpClient(registryName, baseUri, logger, isInsecureRegistry, allowAutoRedirect: false, registryHandler: null, retryDelay),
            new OrasCredentialProvider(mode, baseUri.Authority),
            accessTokenProvider: null,
            cache: null)
        {
            ClientId = "netsdkcontainers",
            AttemptOAuth2Fallback = true,
            TokenClient = new HttpClient(new TransientRetryHandler(
                new RealmTransportHandler(realmHandlerFactory ??
                    new AuthRealmHandlerFactory(registryName, baseUri, isInsecureRegistry).Create),
                logger,
                retryDelay))
            {
                Timeout = s_longRequestTimeout,
            },
            RealmValidator = new OrasRealmValidator(registryName, isInsecureRegistry),
        };
        client.SetUserAgent($".NET Container Library v{Constants.Version}");
        return client;
    }

    private static HttpClient CreateHttpClient(string registryName, Uri baseUri, ILogger logger, bool isInsecureRegistry,
        bool allowAutoRedirect, HttpMessageHandler? registryHandler = null,
        Func<TimeSpan, CancellationToken, Task>? retryDelay = null)
    {
        HttpMessageHandler clientHandler = registryHandler ??
            CreateHttpHandler(registryName, baseUri, isInsecureRegistry, allowAutoRedirect, logger);

        HttpMessageHandler originHandler = new RegistryOriginHandler(registryName, baseUri, isInsecureRegistry, clientHandler);
        return new HttpClient(new TransientRetryHandler(originHandler, logger, retryDelay, baseUri, registryName, isInsecureRegistry))
        {
            Timeout = s_longRequestTimeout,
        };
    }

    private static HttpMessageHandler CreateHttpHandler(string registryName, Uri baseUri, bool allowInsecure, bool allowAutoRedirect, ILogger logger)
    {
        var socketsHttpHandler = new SocketsHttpHandler
        {
            AllowAutoRedirect = allowAutoRedirect,
            UseCookies = false,
            ConnectTimeout = TimeSpan.FromSeconds(30),
        };

        if (!allowInsecure)
        {
            return socketsHttpHandler;
        }

        socketsHttpHandler.SslOptions = new SslClientAuthenticationOptions
        {
            RemoteCertificateValidationCallback = IgnoreCertificateErrorsForSpecificHost(baseUri.Host),
        };

        return new FallbackToHttpMessageHandler(registryName, baseUri.Host, baseUri.Port, socketsHttpHandler, logger);
    }

    internal static RemoteCertificateValidationCallback IgnoreCertificateErrorsForSpecificHost(string host)
    {
        return (object sender, X509Certificate? certificate, X509Chain? chain, SslPolicyErrors sslPolicyErrors) =>
            sslPolicyErrors == SslPolicyErrors.None || (sender as SslStream)?.TargetHostName == host;
    }

    private static bool IsRegistryOrigin(Uri uri, Uri registryUri, string registryName, bool insecure) =>
        uri.IdnHost.Equals(registryUri.IdnHost, StringComparison.OrdinalIgnoreCase) &&
        ((uri.Scheme == registryUri.Scheme && uri.Port == registryUri.Port) ||
        (insecure && registryUri.Scheme == Uri.UriSchemeHttps && uri.Scheme == Uri.UriSchemeHttp &&
            uri.Port == (new Uri($"container://{registryName}").Port == -1 ? 80 : registryUri.Port)));

    private sealed class TransientRetryHandler(
        HttpMessageHandler inner,
        ILogger logger,
        Func<TimeSpan, CancellationToken, Task>? delay = null,
        Uri? registryUri = null,
        string? registryName = null,
        bool isInsecureRegistry = false)
        : DelegatingHandler(inner)
    {
        private const int MaxRequestRetries = 5;
        private const long MaxBufferedManifestBytes = 4 * 1024 * 1024;
        private readonly Func<TimeSpan, CancellationToken, Task> _delay = delay ?? Task.Delay;

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            await BufferManifestPutContentAsync(request, cancellationToken).ConfigureAwait(false);
            if (!CanReplayRequest(request))
            {
                return await base.SendAsync(request, cancellationToken).ConfigureAwait(false);
            }

            AuthenticationHeaderValue? initialAuthorization = request.Headers.Authorization;
            int retryCount = 0;
            List<Exception>? requestExceptions = null;

            while (retryCount < MaxRequestRetries)
            {
                try
                {
                    // Redirects can clear Authorization even on same-origin hops. Restore only
                    // the caller's existing credential, and only when still targeting the registry.
                    if (retryCount > 0 && initialAuthorization is not null &&
                        registryUri is not null && registryName is not null &&
                        request.RequestUri is not null &&
                        IsRegistryOrigin(request.RequestUri, registryUri, registryName, isInsecureRegistry))
                    {
                        request.Headers.Authorization = initialAuthorization;
                    }

                    return await base.SendAsync(request, cancellationToken).ConfigureAwait(false);
                }
                catch (HttpRequestException e) when (IsRetryableRequestException(e))
                {
                    requestExceptions ??= [];
                    requestExceptions.Add(e);

                    retryCount++;
                    Exception retryException = e.GetBaseException();
                    logger.LogInformation(
                        "Encountered a HttpRequestException {error} with message \"{message}\". Pausing before retry.",
                        e.HttpRequestError,
                        retryException.Message);
                    logger.LogTrace("Exception details: {ex}", e);

                    if (retryCount < MaxRequestRetries)
                    {
                        await _delay(TimeSpan.FromSeconds(Math.Pow(2, retryCount)), cancellationToken).ConfigureAwait(false);
                    }
                }
            }

            throw new ApplicationException(Resource.GetString(nameof(Strings.TooManyRetries)), new AggregateException(requestExceptions!));
        }

        private static async Task BufferManifestPutContentAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            if (request.Method != HttpMethod.Put ||
                request.Content is null ||
                CanReplayRequest(request) ||
                request.RequestUri is null ||
                !IsManifestUploadPath(request.RequestUri) ||
                request.Content.Headers.ContentLength is not long contentLength ||
                contentLength < 0 ||
                contentLength > MaxBufferedManifestBytes)
            {
                return;
            }

            HttpContent originalContent = request.Content;
            byte[] payload = await originalContent.ReadAsByteArrayAsync(cancellationToken).ConfigureAwait(false);
            var buffered = new ByteArrayContent(payload);
            foreach (KeyValuePair<string, IEnumerable<string>> header in originalContent.Headers)
            {
                if (!header.Key.Equals("Content-Length", StringComparison.OrdinalIgnoreCase))
                {
                    buffered.Headers.TryAddWithoutValidation(header.Key, header.Value);
                }
            }

            // Do not dispose originalContent: ORAS Auth.Client clones requests sharing the
            // original StreamContent and rewinds it on 401 authentication retries.
            request.Content = buffered;
        }

        private static bool IsManifestUploadPath(Uri requestUri)
        {
            if (!string.IsNullOrEmpty(requestUri.Query))
            {
                return false;
            }

            string path = requestUri.AbsolutePath;
            int lastSlash = path.LastIndexOf('/');
            return lastSlash > 0 &&
                lastSlash < path.Length - 1 &&
                path.StartsWith("/v2/", StringComparison.Ordinal) &&
                path.AsSpan(0, lastSlash).EndsWith("/manifests", StringComparison.Ordinal);
        }

        private static bool CanReplayRequest(HttpRequestMessage request) =>
            request.Content is null or ByteArrayContent or ReadOnlyMemoryContent;

        private static bool IsRetryableRequestException(HttpRequestException exception) =>
            exception.HttpRequestError is HttpRequestError.NameResolutionError or HttpRequestError.ConnectionError
            || exception.InnerException is SocketException
            || exception.InnerException is IOException { InnerException: SocketException };
    }

    private sealed class RealmTransportHandler(Func<Uri, HttpMessageHandler> create) : HttpMessageHandler
    {
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            using var transport = new HttpMessageInvoker(create(request.RequestUri!));
            var response = await transport.SendAsync(request, cancellationToken).ConfigureAwait(false);
            try
            {
                // Buffer the token before disposing its dedicated transport.
                await response.Content.LoadIntoBufferAsync(cancellationToken).ConfigureAwait(false);
                return response;
            }
            catch
            {
                response.Dispose();
                throw;
            }
        }
    }

    private sealed class RegistryOriginHandler(string registryName, Uri registryUri, bool insecure, HttpMessageHandler inner)
        : DelegatingHandler(inner)
    {
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Uri originalUri = request.RequestUri!;
            if (!IsRegistryOrigin(originalUri, registryUri, registryName, insecure))
            {
                request.Headers.Authorization = null;
            }
            var response = await base.SendAsync(request, cancellationToken).ConfigureAwait(false);
            Uri effectiveUri = response.RequestMessage?.RequestUri ?? originalUri;
            if (response.StatusCode == HttpStatusCode.Unauthorized &&
                !IsRegistryOrigin(effectiveUri, registryUri, registryName, insecure) &&
                response.Headers.WwwAuthenticate.Any(challenge =>
                    challenge.Scheme.Equals("Basic", StringComparison.OrdinalIgnoreCase) ||
                    challenge.Scheme.Equals("Bearer", StringComparison.OrdinalIgnoreCase)))
            {
                response.Dispose();
                throw new InvalidAuthResponseException(registryName,
                    Resource.FormatString(nameof(Strings.InvalidAuthResponse_UnexpectedAuthOrigin),
                        effectiveUri.GetLeftPart(UriPartial.Authority), registryUri.GetLeftPart(UriPartial.Authority)));
            }
            return response;
        }
    }
}
