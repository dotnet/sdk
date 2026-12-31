// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Net;
using System.Net.Http.Headers;
using System.Net.Sockets;
using System.Security.Authentication;
using System.Text;
using Microsoft.DotNet.Cli.Utils;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.NET.Build.Containers.Credentials;
using Moq;
using Moq.Protected;
using OrasProject.Oras.Oci;
using OrasProject.Oras.Registry.Remote;
using OrasProject.Oras.Registry.Remote.Auth;

namespace Microsoft.NET.Build.Containers.UnitTests;

[TestClass]
[DoNotParallelize]
public class OrasRegistryAdapterTests
{
    public TestContext TestContext { get; set; } = default!;

    private static readonly string[] CredentialEnvironmentVariables =
    [
        ContainerHelpers.PushHostObjectUser,
        ContainerHelpers.PushHostObjectPass,
        ContainerHelpers.PullHostObjectUser,
        ContainerHelpers.PullHostObjectPass,
        ContainerHelpers.HostObjectUser,
        ContainerHelpers.HostObjectPass,
        ContainerHelpers.HostObjectUserLegacy,
        ContainerHelpers.HostObjectPassLegacy,
    ];

    [TestMethod]
    public async Task ForeignUploadBasicChallengeCannotObtainEnvironmentCredentials()
    {
        string? oldUser = Environment.GetEnvironmentVariable(ContainerHelpers.PushHostObjectUser);
        string? oldPassword = Environment.GetEnvironmentVariable(ContainerHelpers.PushHostObjectPass);
        try
        {
            Environment.SetEnvironmentVariable(ContainerHelpers.PushHostObjectUser, "synthetic-user");
            Environment.SetEnvironmentVariable(ContainerHelpers.PushHostObjectPass, "synthetic-password");
            string registryHost = Guid.NewGuid().ToString("N") + ".example.com";
            int foreignRequests = 0;
            var handler = new Mock<HttpMessageHandler>(MockBehavior.Strict);
            handler.Protected().Setup("Dispose", ItExpr.IsAny<bool>());
            handler.Protected().Setup<Task<HttpResponseMessage>>("SendAsync", ItExpr.IsAny<HttpRequestMessage>(), ItExpr.IsAny<CancellationToken>())
                .ReturnsAsync((HttpRequestMessage request, CancellationToken _) =>
                {
                    Assert.AreEqual("http", request.RequestUri!.Scheme);
                    var response = new HttpResponseMessage(HttpStatusCode.Accepted) { RequestMessage = request };
                    if (request.Method == HttpMethod.Post)
                    {
                        response.Headers.Location = new Uri("http://upload.example.com/session");
                    }
                    else
                    {
                        Assert.AreEqual("upload.example.com", request.RequestUri.Host);
                        Assert.IsNull(request.Headers.Authorization);
                        foreignRequests++;
                        response.StatusCode = HttpStatusCode.Unauthorized;
                        response.Headers.WwwAuthenticate.ParseAdd("Basic realm=foreign");
                    }
                    return response;
                });
            using var http = new HttpClient(handler.Object);
            var client = new Client(http, new OrasCredentialProvider(RegistryMode.Push, registryHost));
            var factory = new OrasRepositoryFactory(new Uri($"http://{registryHost}"), client,
                new RegistrySettings(TestContext.CancellationToken) { ForceChunkedUpload = true });
            using var content = new MemoryStream();
            await Assert.ThrowsExactlyAsync<AuthenticationException>(() =>
                factory.Create("app").Blobs.PushAsync(Descriptor.Create([], "application/octet-stream"), content, TestContext.CancellationToken));
            Assert.AreEqual(1, foreignRequests);
        }
        finally
        {
            Environment.SetEnvironmentVariable(ContainerHelpers.PushHostObjectUser, oldUser);
            Environment.SetEnvironmentVariable(ContainerHelpers.PushHostObjectPass, oldPassword);
        }
    }

    [TestMethod]
    [DataRow("http://registry.example.com:5000", false, null, (int)BlobUploadMode.MonolithicWithChunkedFallback, 64 * 1024)]
    [DataRow("https://registry.example.com", false, null, (int)BlobUploadMode.MonolithicWithChunkedFallback, 64 * 1024)]
    [DataRow("https://registry.example.com", true, 1024 * 1024, (int)BlobUploadMode.Chunked, 1024 * 1024)]
    [DataRow("https://123456789012.dkr.ecr.eu-west-1.amazonaws.com", false, null, (int)BlobUploadMode.MonolithicWithChunkedFallback, 5_248_080)]
    [DataRow("https://123456789012.dkr.ecr.eu-west-1.amazonaws.com", true, 6 * 1024 * 1024, (int)BlobUploadMode.Chunked, 6 * 1024 * 1024)]
    public void RepositoryFactoryPreservesUploadConfiguration(
        string registryUri,
        bool forceChunkedUpload,
        int? configuredChunkSize,
        int expectedUploadMode,
        int expectedChunkSize)
    {
        var settings = new RegistrySettings(TestContext.CancellationToken)
        {
            ForceChunkedUpload = forceChunkedUpload,
            ChunkedUploadSizeBytes = configuredChunkSize,
        };
        var factory = new OrasRepositoryFactory(new Uri(registryUri), Mock.Of<IClient>(), settings);

        var repository = (Repository)factory.Create("test/repository");

        Assert.AreEqual((BlobUploadMode)expectedUploadMode, repository.Options.BlobUploadMode);
        Assert.AreEqual(expectedChunkSize, repository.Options.BlobUploadChunkSize);
        Assert.AreEqual(new Uri(registryUri).Scheme == Uri.UriSchemeHttp, repository.Options.PlainHttp);
    }

    [TestMethod]
    [DataRow("SDK_CONTAINER_REGISTRY_UNAME", "SDK_CONTAINER_REGISTRY_PWORD", (int)RegistryMode.Push)]
    [DataRow("DOTNET_CONTAINER_PUSH_REGISTRY_UNAME", "DOTNET_CONTAINER_PUSH_REGISTRY_PWORD", (int)RegistryMode.Push)]
    [DataRow("DOTNET_CONTAINER_PULL_REGISTRY_UNAME", "DOTNET_CONTAINER_PULL_REGISTRY_PWORD", (int)RegistryMode.Pull)]
    [DataRow("DOTNET_CONTAINER_PULL_REGISTRY_UNAME", "DOTNET_CONTAINER_PULL_REGISTRY_PWORD", (int)RegistryMode.PullFromOutput)]
    [DataRow("SDK_CONTAINER_REGISTRY_UNAME", "SDK_CONTAINER_REGISTRY_PWORD", (int)RegistryMode.PullFromOutput)]
    public async Task CredentialProviderUsesEnvironmentOverrides(string usernameVariable, string passwordVariable, int mode)
    {
        Dictionary<string, string?> originalValues = CredentialEnvironmentVariables.ToDictionary(
            variable => variable,
            Environment.GetEnvironmentVariable);

        try
        {
            foreach (string variable in CredentialEnvironmentVariables)
            {
                Environment.SetEnvironmentVariable(variable, null);
            }
            Environment.SetEnvironmentVariable(usernameVariable, "uname");
            Environment.SetEnvironmentVariable(passwordVariable, "pword");

            var provider = new OrasCredentialProvider((RegistryMode)mode, "registry.example.com");
            OrasProject.Oras.Registry.Remote.Auth.Credential credential =
                await provider.ResolveCredentialAsync("registry.example.com", TestContext.CancellationToken);

            Assert.AreEqual("uname", credential.Username);
            Assert.AreEqual("pword", credential.Password);
            var foreignCredential = await provider.ResolveCredentialAsync("upload.example.com", TestContext.CancellationToken);
            Assert.IsTrue(foreignCredential.IsEmpty());
            var differentPort = await provider.ResolveCredentialAsync("registry.example.com:5000", TestContext.CancellationToken);
            Assert.IsTrue(differentPort.IsEmpty());
        }
        finally
        {
            foreach ((string variable, string? value) in originalValues)
            {
                Environment.SetEnvironmentVariable(variable, value);
            }
        }
    }

    [TestMethod]
    public async Task CredentialProviderReadsDockerAuthFile()
    {
        const string usernameRegistry = "username.registry.test";
        const string tokenRegistry = "token.registry.test";
        string authFile = Path.GetTempFileName();
        string? originalAuthFile = Environment.GetEnvironmentVariable("REGISTRY_AUTH_FILE");
        Dictionary<string, string?> originalValues = CredentialEnvironmentVariables.ToDictionary(
            variable => variable,
            Environment.GetEnvironmentVariable);

        try
        {
            foreach (string variable in CredentialEnvironmentVariables)
            {
                Environment.SetEnvironmentVariable(variable, null);
            }

            string usernamePassword = Convert.ToBase64String(Encoding.UTF8.GetBytes("user:password"));
            string placeholder = Convert.ToBase64String(Encoding.UTF8.GetBytes("__:__"));
            await File.WriteAllTextAsync(
                authFile,
                $$"""
                {
                  "auths": {
                    "{{usernameRegistry}}": { "auth": "{{usernamePassword}}" },
                    "{{tokenRegistry}}": { "auth": "{{placeholder}}", "identitytoken": "refresh-token" }
                  }
                }
                """,
                TestContext.CancellationToken);
            Environment.SetEnvironmentVariable("REGISTRY_AUTH_FILE", authFile);

            var provider = new OrasCredentialProvider(RegistryMode.Push, usernameRegistry);
            OrasProject.Oras.Registry.Remote.Auth.Credential usernameCredential =
                await provider.ResolveCredentialAsync(usernameRegistry, TestContext.CancellationToken);
            OrasProject.Oras.Registry.Remote.Auth.Credential tokenCredential =
                await new OrasCredentialProvider(RegistryMode.Push, tokenRegistry).ResolveCredentialAsync(tokenRegistry, TestContext.CancellationToken);

            Assert.AreEqual("user", usernameCredential.Username);
            Assert.AreEqual("password", usernameCredential.Password);
            Assert.AreEqual("refresh-token", tokenCredential.RefreshToken);
        }
        finally
        {
            Environment.SetEnvironmentVariable("REGISTRY_AUTH_FILE", originalAuthFile);
            foreach ((string variable, string? value) in originalValues)
            {
                Environment.SetEnvironmentVariable(variable, value);
            }
            File.Delete(authFile);
        }
    }

    [TestMethod]
    [DataRow("docker.io")]
    [DataRow("https://index.docker.io/v1/")]
    [DataRow("registry-1.docker.io")]
    public async Task DockerHubCredentialsSurviveRegistryAliasRewriting(string credentialKey)
    {
        string authFile = Path.GetTempFileName();
        string? previousFile = Environment.GetEnvironmentVariable("REGISTRY_AUTH_FILE");
        var previousCredentials = CredentialEnvironmentVariables.ToDictionary(variable => variable, Environment.GetEnvironmentVariable);
        try
        {
            foreach (string variable in CredentialEnvironmentVariables)
            {
                Environment.SetEnvironmentVariable(variable, null);
            }
            string auth = Convert.ToBase64String(Encoding.UTF8.GetBytes("hub-user:hub-password"));
            await File.WriteAllTextAsync(authFile,
                System.Text.Json.JsonSerializer.Serialize(new { auths = new Dictionary<string, object> { [credentialKey] = new { auth } } }), TestContext.CancellationToken);
            Environment.SetEnvironmentVariable("REGISTRY_AUTH_FILE", authFile);
            var provider = new OrasCredentialProvider(RegistryMode.Pull, "registry-1.docker.io");
            var credential = await provider.ResolveCredentialAsync("registry-1.docker.io", TestContext.CancellationToken);
            Assert.AreEqual("hub-user", credential.Username);
            Assert.AreEqual("hub-password", credential.Password);
        }
        finally
        {
            Environment.SetEnvironmentVariable("REGISTRY_AUTH_FILE", previousFile);
            foreach ((string variable, string? value) in previousCredentials)
            {
                Environment.SetEnvironmentVariable(variable, value);
            }
            File.Delete(authFile);
        }
    }

    [TestMethod]
    [DataRow("https://auth.example.com/token", false)]
    [DataRow("https://auth.example.com:8443/token", false)]
    [DataRow("https://203.0.113.10/token", false)]
    [DataRow("http://auth.example.com/token", true)]
    public void ValidateRealmUriAcceptsAllowedSchemes(string realm, bool isInsecureRegistry)
    {
        Uri uri = OrasRealmValidator.ValidateRealmUri(realm, "registry.example.com", isInsecureRegistry);
        Assert.AreEqual(realm, uri.AbsoluteUri);
    }

    [TestMethod]
    [DataRow("http://auth.example.com/token", false)]
    [DataRow("https://user:pass@auth.example.com/token", false)]
    [DataRow("https://user@auth.example.com/token", true)]
    [DataRow("ftp://auth.example.com/token", false)]
    [DataRow("ftp://auth.example.com/token", true)]
    [DataRow("file:///etc/passwd", false)]
    public void ValidateRealmUriRejectsDisallowedSchemes(string realm, bool isInsecureRegistry)
    {
        Assert.ThrowsExactly<InvalidAuthResponseException>(() =>
            OrasRealmValidator.ValidateRealmUri(realm, "registry.example.com", isInsecureRegistry));
    }

    [TestMethod]
    [DataRow("not a url")]
    [DataRow("/relative/path")]
    [DataRow("auth.example.com/token")]
    public void ValidateRealmUriRejectsRelativeOrUnparseableRealms(string realm)
    {
        Assert.ThrowsExactly<InvalidAuthResponseException>(() =>
            OrasRealmValidator.ValidateRealmUri(realm, "registry.example.com", isInsecureRegistry: false));
    }

    [TestMethod]
    [DataRow(false, false)]
    [DataRow(true, false)]
    [DataRow(false, true)]
    [DataRow(true, true)]
    public async Task BearerHandshakeUsesProtectedRealmTransportAndNeverFollowsRedirect(bool redirect, bool passwordFallback)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(TestContext.CancellationToken);
        timeout.CancelAfter(TimeSpan.FromSeconds(20));
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        var realm = new Uri($"http://127.0.0.1:{((IPEndPoint)listener.LocalEndpoint).Port}/token");
        const string token = "{\"token\":\"local-token\",\"access_token\":\"local-token\"}";
        string reply = redirect
            ? "HTTP/1.1 307 Temporary Redirect\r\nLocation: http://127.0.0.1:1/never\r\nContent-Length: 0\r\nConnection: close\r\n\r\n"
            : $"HTTP/1.1 200 OK\r\nContent-Length: {token.Length}\r\nConnection: close\r\n\r\n{token}";
        Task<string> serve = ServeTokenRequestsAsync();
        async Task<string> ServeTokenRequestsAsync()
        {
            string? getRequest = null;
            if (passwordFallback)
                getRequest = await AuthRealmHandlerFactoryTests.ServeAsync(listener,
                    "HTTP/1.1 405 Method Not Allowed\r\nContent-Length: 0\r\nConnection: close\r\n\r\n", timeout.Token);
            string finalRequest = await AuthRealmHandlerFactoryTests.ServeAsync(listener, reply, timeout.Token);
            if (getRequest is not null) Assert.StartsWith("GET /token?", getRequest);
            return finalRequest;
        }
        var environment = new Mock<IEnvironmentProvider>();
        environment.Setup(e => e.GetEnvironmentVariable(RegistrySettings.EnvVariables.AuthRealmPolicy)).Returns("AllowlistOnly");
        environment.Setup(e => e.GetEnvironmentVariable(RegistrySettings.EnvVariables.AuthRealmAllowedAddresses)).Returns("127.0.0.1");
        string host = Guid.NewGuid().ToString("N") + ".example.com";
        var registryUri = new Uri($"https://{host}");
        var realmFactory = new AuthRealmHandlerFactory(host, registryUri, true, environment.Object);
        var transport = new Mock<HttpMessageHandler>();
        transport.Protected().Setup<Task<HttpResponseMessage>>("SendAsync", ItExpr.IsAny<HttpRequestMessage>(), ItExpr.IsAny<CancellationToken>())
            .ReturnsAsync((HttpRequestMessage request, CancellationToken _) =>
            {
                bool authenticated = request.Headers.Authorization?.ToString() == "Bearer local-token";
                var response = new HttpResponseMessage(authenticated ? HttpStatusCode.OK : HttpStatusCode.Unauthorized)
                {
                    RequestMessage = request,
                    Content = new ByteArrayContent([]),
                };
                if (!authenticated)
                    response.Headers.WwwAuthenticate.ParseAdd($"Bearer realm=\"{realm}\",service=\"registry\"");
                return response;
            });
        string authFile = Path.GetTempFileName();
        string? previousFile = Environment.GetEnvironmentVariable("REGISTRY_AUTH_FILE");
        var previousCredentials = CredentialEnvironmentVariables.ToDictionary(variable => variable, Environment.GetEnvironmentVariable);
        try
        {
            await File.WriteAllTextAsync(authFile, "{\"auths\":{}}", timeout.Token);
            Environment.SetEnvironmentVariable("REGISTRY_AUTH_FILE", authFile);
            foreach (string variable in CredentialEnvironmentVariables) Environment.SetEnvironmentVariable(variable, null);
            if (passwordFallback)
            {
                Environment.SetEnvironmentVariable(ContainerHelpers.PullHostObjectUser, "synthetic-user");
                Environment.SetEnvironmentVariable(ContainerHelpers.PullHostObjectPass, "synthetic-password");
            }
            var settings = new RegistrySettings(TestContext.CancellationToken) { IsInsecure = true };
            var client = OrasRepositoryFactory.CreateClient(host, registryUri, settings, NullLogger.Instance,
                RegistryMode.Pull, transport.Object, realmFactory.Create);
            using var registryHttp = client.BaseClient;
            using var tokenHttp = client.TokenClient;
            var factory = new OrasRepositoryFactory(registryUri, client, settings);
            Task<bool> exists = factory.Create("app").Blobs.ExistsAsync(Descriptor.Create([], "application/octet-stream"), timeout.Token);
            if (redirect)
                await Assert.ThrowsExactlyAsync<OrasProject.Oras.Registry.Remote.Exceptions.ResponseException>(() => exists);
            else
                Assert.IsTrue(await exists);
            string request = await serve;
            Assert.StartsWith(passwordFallback ? "POST /token " : "GET /token?", request);
            if (passwordFallback)
            {
                Assert.Contains("grant_type=password", request);
                Assert.Contains("username=synthetic-user", request);
                Assert.Contains("password=synthetic-password", request);
            }
        }
        finally
        {
            Environment.SetEnvironmentVariable("REGISTRY_AUTH_FILE", previousFile);
            foreach ((string variable, string? value) in previousCredentials) Environment.SetEnvironmentVariable(variable, value);
            File.Delete(authFile);
        }
    }

    [TestMethod]
    [DataRow("name-resolution")]
    [DataRow("connection")]
    [DataRow("direct-socket")]
    [DataRow("nested-socket")]
    public async Task CreateClient_RetriesRegistryTransportFailuresWithBackoff(string exceptionShape)
    {
        HttpRequestException expectedFailure = exceptionShape switch
        {
            "name-resolution" => new HttpRequestException(HttpRequestError.NameResolutionError),
            "connection" => new HttpRequestException(HttpRequestError.ConnectionError),
            "direct-socket" => new HttpRequestException("Simulated connection failure.", new SocketException()),
            "nested-socket" => new HttpRequestException(
                "Simulated connection failure.",
                new IOException("Simulated I/O failure.", new SocketException())),
            _ => throw new ArgumentOutOfRangeException(nameof(exceptionShape)),
        };

        int requestCount = 0;
        List<TimeSpan> delays = [];
        var transport = new DelegateHandler((request, _) =>
        {
            if (++requestCount == 1)
            {
                throw expectedFailure;
            }

            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
            {
                RequestMessage = request,
                Content = new ByteArrayContent([]),
            });
        });

        string host = $"{Guid.NewGuid():N}.example.com";
        var uri = new Uri($"https://{host}");
        var settings = new RegistrySettings(TestContext.CancellationToken);
        var client = OrasRepositoryFactory.CreateClient(
            host,
            uri,
            settings,
            NullLogger.Instance,
            RegistryMode.Pull,
            transport,
            retryDelay: (delay, _) =>
            {
                delays.Add(delay);
                return Task.CompletedTask;
            });
        using var registryHttp = client.BaseClient;
        using var tokenHttp = client.TokenClient;
        var factory = new OrasRepositoryFactory(uri, client, settings);

        bool exists = await factory.Create("app").Blobs.ExistsAsync(
            Descriptor.Create([], "application/octet-stream"),
            TestContext.CancellationToken);

        Assert.IsTrue(exists);
        Assert.AreEqual(2, requestCount);
        Assert.AreSequenceEqual([TimeSpan.FromSeconds(2)], delays);
    }

    [TestMethod]
    [DataRow(false)]
    [DataRow(true)]
    public async Task CreateClient_RetriesTokenTransportFailureDuringAuthentication(bool useIdentityToken)
    {
        string host = $"{Guid.NewGuid():N}.example.com";
        var uri = new Uri($"https://{host}");
        string realmUrl = "https://auth.example.com/token";
        int tokenRequests = 0;
        List<TimeSpan> delays = [];
        string authFile = Path.GetTempFileName();
        string? previousFile = Environment.GetEnvironmentVariable("REGISTRY_AUTH_FILE");
        var previousCredentials = CredentialEnvironmentVariables.ToDictionary(v => v, Environment.GetEnvironmentVariable);
        try
        {
            string auth = Convert.ToBase64String(Encoding.UTF8.GetBytes("user:pass"));
            string identityToken = useIdentityToken ? "refresh-token" : "";
            await File.WriteAllTextAsync(
                authFile,
                $$"""
                {
                  "auths": {
                    "{{host}}": { "auth": "{{auth}}", "identitytoken": "{{identityToken}}" }
                  }
                }
                """,
                TestContext.CancellationToken);
            Environment.SetEnvironmentVariable("REGISTRY_AUTH_FILE", authFile);
            foreach (string variable in CredentialEnvironmentVariables)
            {
                Environment.SetEnvironmentVariable(variable, null);
            }

            var registryTransport = new DelegateHandler((request, _) =>
            {
                if (request.Headers.Authorization?.Parameter == "recovered-token")
                {
                    return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
                    {
                        RequestMessage = request,
                        Content = new ByteArrayContent([]),
                    });
                }

                var challenge = new HttpResponseMessage(HttpStatusCode.Unauthorized) { RequestMessage = request };
                challenge.Headers.WwwAuthenticate.Add(new AuthenticationHeaderValue("Bearer", $"realm=\"{realmUrl}\",service=\"registry\""));
                return Task.FromResult(challenge);
            });

            var settings = new RegistrySettings(TestContext.CancellationToken);
            var client = OrasRepositoryFactory.CreateClient(
                host,
                uri,
                settings,
                NullLogger.Instance,
                RegistryMode.Pull,
                registryTransport,
                realmHandlerFactory: _ => new DelegateHandler((request, _) =>
                {
                    Assert.AreEqual(useIdentityToken ? HttpMethod.Post : HttpMethod.Get, request.Method);
                    if (++tokenRequests == 1)
                    {
                        throw new HttpRequestException(
                            HttpRequestError.ConnectionError,
                            "Simulated token connection failure.",
                            new IOException("Simulated I/O failure.", new SocketException()));
                    }

                    return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
                    {
                        RequestMessage = request,
                        Content = new StringContent("{\"token\":\"recovered-token\",\"access_token\":\"recovered-token\"}"),
                    });
                }),
                retryDelay: (delay, _) =>
                {
                    delays.Add(delay);
                    return Task.CompletedTask;
                });
            using var registryHttp = client.BaseClient;
            using var tokenHttp = client.TokenClient;
            var factory = new OrasRepositoryFactory(uri, client, settings);
            Descriptor blob = Descriptor.Create([], "application/octet-stream");

            Assert.IsTrue(await factory.Create("app").Blobs.ExistsAsync(blob, TestContext.CancellationToken));
            Assert.IsTrue(await factory.Create("app").Blobs.ExistsAsync(blob, TestContext.CancellationToken));
            Assert.AreEqual(2, tokenRequests);
            Assert.AreSequenceEqual([TimeSpan.FromSeconds(2)], delays);
        }
        finally
        {
            Environment.SetEnvironmentVariable("REGISTRY_AUTH_FILE", previousFile);
            foreach ((string variable, string? value) in previousCredentials)
            {
                Environment.SetEnvironmentVariable(variable, value);
            }
            File.Delete(authFile);
        }
    }

    [TestMethod]
    public async Task CreateClient_StopsRetryingAtLimitAndPreservesFailures()
    {
        string host = $"{Guid.NewGuid():N}.example.com";
        var uri = new Uri($"https://{host}");
        int attempts = 0;
        List<TimeSpan> delays = [];
        var expectedFailure = new HttpRequestException(
            HttpRequestError.ConnectionError,
            "Simulated connection failure.",
            new IOException("Simulated I/O failure.", new SocketException()));
        var transport = new DelegateHandler((_, _) =>
        {
            attempts++;
            throw expectedFailure;
        });

        var settings = new RegistrySettings(TestContext.CancellationToken);
        var client = OrasRepositoryFactory.CreateClient(
            host,
            uri,
            settings,
            NullLogger.Instance,
            RegistryMode.Pull,
            transport,
            retryDelay: (delay, _) =>
            {
                delays.Add(delay);
                return Task.CompletedTask;
            });
        using var registryHttp = client.BaseClient;
        using var tokenHttp = client.TokenClient;
        var factory = new OrasRepositoryFactory(uri, client, settings);

        ApplicationException exception = await Assert.ThrowsExactlyAsync<ApplicationException>(() =>
            factory.Create("app").Blobs.ExistsAsync(
                Descriptor.Create([], "application/octet-stream"),
                TestContext.CancellationToken));

        Assert.AreEqual(5, attempts);
        Assert.AreSequenceEqual(
            new[] { 2, 4, 8, 16 }.Select(seconds => TimeSpan.FromSeconds(seconds)),
            delays);
        AggregateException failures = Assert.IsInstanceOfType<AggregateException>(exception.InnerException);
        Assert.HasCount(5, failures.InnerExceptions);
        foreach (Exception failure in failures.InnerExceptions)
        {
            Assert.AreSame(expectedFailure, failure);
        }
    }

    [TestMethod]
    public async Task CreateClient_RetriesManifestPutStreamContentAfterTransientFailure()
    {
        string host = $"{Guid.NewGuid():N}.example.com";
        var uri = new Uri($"https://{host}");
        byte[] manifestBytes = "{\"schemaVersion\":2,\"mediaType\":\"application/vnd.oci.image.manifest.v1+json\",\"config\":{\"mediaType\":\"application/vnd.oci.image.config.v1+json\",\"digest\":\"sha256:44136fa355b3678a1146ad16f7e8649e94fb4fc21fe77e8310c060f61caaff8a\",\"size\":2},\"layers\":[]}"u8.ToArray();
        Descriptor descriptor = Descriptor.Create(manifestBytes, MediaType.ImageManifest);
        int putAttempts = 0;
        List<TimeSpan> delays = [];
        List<byte[]> receivedBodies = [];
        List<string?> receivedContentTypes = [];

        var transport = new DelegateHandler(async (request, token) =>
        {
            Assert.AreEqual(HttpMethod.Put, request.Method);
            receivedContentTypes.Add(request.Content?.Headers.ContentType?.MediaType);
            receivedBodies.Add(await request.Content!.ReadAsByteArrayAsync(token));

            if (++putAttempts == 1)
            {
                throw new HttpRequestException(
                    HttpRequestError.ConnectionError,
                    "Simulated dropped connection on manifest PUT.",
                    new IOException("Simulated I/O failure.", new SocketException()));
            }

            var created = new HttpResponseMessage(HttpStatusCode.Created) { RequestMessage = request };
            created.Headers.Add("Docker-Content-Digest", descriptor.Digest);
            return created;
        });

        var settings = new RegistrySettings(TestContext.CancellationToken);
        var client = OrasRepositoryFactory.CreateClient(
            host,
            uri,
            settings,
            NullLogger.Instance,
            RegistryMode.Push,
            transport,
            retryDelay: (delay, _) =>
            {
                delays.Add(delay);
                return Task.CompletedTask;
            });
        using var registryHttp = client.BaseClient;
        using var tokenHttp = client.TokenClient;
        var factory = new OrasRepositoryFactory(uri, client, settings);

        using var stream = new MemoryStream(manifestBytes, writable: false);
        await factory.Create("app").Manifests.PushAsync(descriptor, stream, "latest", TestContext.CancellationToken);

        Assert.AreEqual(2, putAttempts);
        Assert.AreSequenceEqual([TimeSpan.FromSeconds(2)], delays);
        Assert.HasCount(2, receivedBodies);
        Assert.AreSequenceEqual(manifestBytes, receivedBodies[0]);
        Assert.AreSequenceEqual(manifestBytes, receivedBodies[1]);
        Assert.AreEqual(MediaType.ImageManifest, receivedContentTypes[0]);
        Assert.AreEqual(MediaType.ImageManifest, receivedContentTypes[1]);
    }

    [TestMethod]
    public async Task CreateClient_DoesNotRetryNonManifestStreamContent()
    {
        string host = $"{Guid.NewGuid():N}.example.com";
        var uri = new Uri($"https://{host}");
        int attempts = 0;
        var expectedFailure = new HttpRequestException(
            HttpRequestError.ConnectionError,
            "Simulated dropped connection on blob upload.",
            new IOException("Simulated I/O failure.", new SocketException()));
        var transport = new DelegateHandler((_, _) =>
        {
            attempts++;
            throw expectedFailure;
        });

        var settings = new RegistrySettings(TestContext.CancellationToken);
        var client = OrasRepositoryFactory.CreateClient(
            host,
            uri,
            settings,
            NullLogger.Instance,
            RegistryMode.Push,
            transport,
            retryDelay: (_, _) => Task.CompletedTask);
        using var registryHttp = client.BaseClient;
        using var tokenHttp = client.TokenClient;

        using var request = new HttpRequestMessage(HttpMethod.Put, new Uri(uri, "/v2/org/manifests/blobs/uploads/session-1"))
        {
            Content = new StreamContent(new MemoryStream("blob-payload"u8.ToArray(), writable: false)),
        };

        HttpRequestException actual = await Assert.ThrowsExactlyAsync<HttpRequestException>(() =>
            client.BaseClient.SendAsync(request, TestContext.CancellationToken));

        Assert.AreSame(expectedFailure, actual);
        Assert.AreEqual(1, attempts);
    }

    [TestMethod]
    public async Task CreateClient_RetriesManifestPutAfter401AuthChallengeAndTransientFailure()
    {
        string host = $"{Guid.NewGuid():N}.example.com";
        var uri = new Uri($"https://{host}");
        string realmUrl = $"https://auth.{host}/token";
        byte[] manifestBytes = "{\"schemaVersion\":2,\"mediaType\":\"application/vnd.oci.image.manifest.v1+json\",\"config\":{\"mediaType\":\"application/vnd.oci.image.config.v1+json\",\"digest\":\"sha256:44136fa355b3678a1146ad16f7e8649e94fb4fc21fe77e8310c060f61caaff8a\",\"size\":2},\"layers\":[]}"u8.ToArray();
        Descriptor descriptor = Descriptor.Create(manifestBytes, MediaType.ImageManifest);
        int unauthenticatedPuts = 0;
        int authenticatedPuts = 0;
        byte[]? finalBody = null;
        string? finalContentType = null;
        List<TimeSpan> delays = [];

        var transport = new DelegateHandler(async (request, token) =>
        {
            Assert.AreEqual(HttpMethod.Put, request.Method);
            byte[] body = await request.Content!.ReadAsByteArrayAsync(token);

            if (request.Headers.Authorization is null)
            {
                unauthenticatedPuts++;
                var challenge = new HttpResponseMessage(HttpStatusCode.Unauthorized) { RequestMessage = request };
                challenge.Headers.WwwAuthenticate.Add(new AuthenticationHeaderValue("Bearer", $"realm=\"{realmUrl}\",service=\"registry\""));
                return challenge;
            }

            Assert.AreEqual("Bearer", request.Headers.Authorization.Scheme);
            Assert.AreEqual("manifest-token", request.Headers.Authorization.Parameter);

            if (++authenticatedPuts == 1)
            {
                throw new HttpRequestException(
                    HttpRequestError.ConnectionError,
                    "Simulated dropped connection on authenticated manifest PUT.",
                    new IOException("Simulated I/O failure.", new SocketException()));
            }

            finalBody = body;
            finalContentType = request.Content.Headers.ContentType?.MediaType;
            var created = new HttpResponseMessage(HttpStatusCode.Created) { RequestMessage = request };
            created.Headers.Add("Docker-Content-Digest", descriptor.Digest);
            return created;
        });

        var settings = new RegistrySettings(TestContext.CancellationToken);
        var client = OrasRepositoryFactory.CreateClient(
            host,
            uri,
            settings,
            NullLogger.Instance,
            RegistryMode.Push,
            transport,
            realmHandlerFactory: _ => new DelegateHandler((request, _) =>
                Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
                {
                    RequestMessage = request,
                    Content = new StringContent("{\"token\":\"manifest-token\"}"),
                })),
            retryDelay: (delay, _) =>
            {
                delays.Add(delay);
                return Task.CompletedTask;
            });
        using var registryHttp = client.BaseClient;
        using var tokenHttp = client.TokenClient;
        var factory = new OrasRepositoryFactory(uri, client, settings);

        using var stream = new MemoryStream(manifestBytes, writable: false);
        await factory.Create("app").Manifests.PushAsync(descriptor, stream, "latest", TestContext.CancellationToken);

        Assert.AreEqual(1, unauthenticatedPuts);
        Assert.AreEqual(2, authenticatedPuts);
        Assert.AreSequenceEqual([TimeSpan.FromSeconds(2)], delays);
        Assert.IsNotNull(finalBody);
        Assert.AreSequenceEqual(manifestBytes, finalBody);
        Assert.AreEqual(MediaType.ImageManifest, finalContentType);
    }

    [TestMethod]
    public async Task CredentialProvider_TreatsMissingAuthFileAsAnonymous()
    {
        string missingAuthFile = Path.Combine(Path.GetTempPath(), $"missing-docker-auth-{Guid.NewGuid():N}.json");
        string? previousFile = Environment.GetEnvironmentVariable("REGISTRY_AUTH_FILE");
        var previousCredentials = CredentialEnvironmentVariables.ToDictionary(v => v, Environment.GetEnvironmentVariable);
        try
        {
            Environment.SetEnvironmentVariable("REGISTRY_AUTH_FILE", missingAuthFile);
            foreach (string variable in CredentialEnvironmentVariables)
            {
                Environment.SetEnvironmentVariable(variable, null);
            }

            var provider = new OrasCredentialProvider(RegistryMode.Pull, "registry.example.com");
            Credential credential = await provider.ResolveCredentialAsync("registry.example.com", TestContext.CancellationToken);

            Assert.AreEqual(string.Empty, credential.Username);
            Assert.AreEqual(string.Empty, credential.Password);
            Assert.IsNull(credential.RefreshToken);
        }
        finally
        {
            Environment.SetEnvironmentVariable("REGISTRY_AUTH_FILE", previousFile);
            foreach ((string variable, string? value) in previousCredentials)
            {
                Environment.SetEnvironmentVariable(variable, value);
            }
        }
    }

    [TestMethod]
    [DataRow("basic-no-credentials", typeof(CredentialRetrievalException), "CONTAINER1008")]
    [DataRow("relative-realm", typeof(InvalidAuthResponseException), "CONTAINER1019")]
    [DataRow("missing-realm", typeof(UnableToAccessRepositoryException), "CONTAINER1016")]
    public async Task RegistryTranslatesOrasAuthenticationExceptions(string scenario, Type expectedExceptionType, string expectedCode)
    {
        string host = $"{Guid.NewGuid():N}.example.com";
        var uri = new Uri($"https://{host}");
        string authFile = Path.GetTempFileName();
        string? previousFile = Environment.GetEnvironmentVariable("REGISTRY_AUTH_FILE");
        var previousCredentials = CredentialEnvironmentVariables.ToDictionary(v => v, Environment.GetEnvironmentVariable);
        try
        {
            await File.WriteAllTextAsync(authFile, "{\"auths\":{}}", TestContext.CancellationToken);
            Environment.SetEnvironmentVariable("REGISTRY_AUTH_FILE", authFile);
            foreach (string variable in CredentialEnvironmentVariables)
            {
                Environment.SetEnvironmentVariable(variable, null);
            }

            var transport = new DelegateHandler((request, _) =>
            {
                var response = new HttpResponseMessage(HttpStatusCode.Unauthorized) { RequestMessage = request };
                AuthenticationHeaderValue challenge = scenario switch
                {
                    "basic-no-credentials" => new AuthenticationHeaderValue("Basic", "realm=\"registry\""),
                    "relative-realm" => new AuthenticationHeaderValue("Bearer", "realm=\"/relative/token\",service=\"registry\""),
                    "missing-realm" => new AuthenticationHeaderValue("Bearer", "service=\"registry\""),
                    _ => throw new ArgumentOutOfRangeException(nameof(scenario)),
                };
                response.Headers.WwwAuthenticate.Add(challenge);
                return Task.FromResult(response);
            });

            var settings = new RegistrySettings(TestContext.CancellationToken);
            var client = OrasRepositoryFactory.CreateClient(
                host,
                uri,
                settings,
                NullLogger.Instance,
                RegistryMode.Pull,
                transport);
            using var registryHttp = client.BaseClient;
            using var tokenHttp = client.TokenClient;
            var registry = new Registry(uri, NullLogger.Instance, new OrasRepositoryFactory(uri, client, settings), TestContext.CancellationToken);

            Exception exception = await Assert.ThrowsAsync<Exception>(() =>
                registry.GetImageManifestAsync("app", "latest", "linux-x64", Mock.Of<IManifestPicker>(), TestContext.CancellationToken));

            Assert.AreEqual(expectedExceptionType, exception.GetType(), exception.ToString());
            if (exception is InvalidAuthResponseException invalidAuth)
            {
                Assert.AreEqual(host, invalidAuth.Registry);
                Assert.Contains("/relative/token", invalidAuth.Reason);
            }
            else if (exception is CredentialRetrievalException)
            {
                Assert.Contains(expectedCode, exception.Message);
                Assert.Contains(host, exception.Message);
            }
        }
        finally
        {
            Environment.SetEnvironmentVariable("REGISTRY_AUTH_FILE", previousFile);
            foreach ((string variable, string? value) in previousCredentials)
            {
                Environment.SetEnvironmentVariable(variable, value);
            }
            File.Delete(authFile);
        }
    }

    [TestMethod]
    public async Task CachedCredentialsAreNotSentToDifferentOrigin()
    {
        string host = $"{Guid.NewGuid():N}.example.com";
        var uri = new Uri($"https://{host}");
        string? previousUser = Environment.GetEnvironmentVariable(ContainerHelpers.PullHostObjectUser);
        string? previousPass = Environment.GetEnvironmentVariable(ContainerHelpers.PullHostObjectPass);
        try
        {
            Environment.SetEnvironmentVariable(ContainerHelpers.PullHostObjectUser, "synthetic-user");
            Environment.SetEnvironmentVariable(ContainerHelpers.PullHostObjectPass, "synthetic-password");

            var transport = new DelegateHandler((request, _) =>
            {
                if (request.RequestUri!.Host == host)
                {
                    if (request.Headers.Authorization is not null)
                    {
                        return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
                        {
                            RequestMessage = request,
                            Content = new ByteArrayContent([]),
                        });
                    }

                    var challenge = new HttpResponseMessage(HttpStatusCode.Unauthorized) { RequestMessage = request };
                    challenge.Headers.WwwAuthenticate.Add(new AuthenticationHeaderValue("Basic", "realm=\"registry\""));
                    return Task.FromResult(challenge);
                }

                Assert.IsNull(request.Headers.Authorization, "Cached credentials must never be sent to another origin.");
                return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
                {
                    RequestMessage = request,
                    Content = new ByteArrayContent([]),
                });
            });

            var settings = new RegistrySettings(TestContext.CancellationToken);
            var client = OrasRepositoryFactory.CreateClient(host, uri, settings, NullLogger.Instance, RegistryMode.Pull, transport);
            using var registryHttp = client.BaseClient;
            using var tokenHttp = client.TokenClient;

            using var firstRequest = new HttpRequestMessage(HttpMethod.Get, $"https://{host}/v2/");
            using var firstResponse = await client.SendAsync(firstRequest, cancellationToken: TestContext.CancellationToken);
            Assert.AreEqual(HttpStatusCode.OK, firstResponse.StatusCode);

            using var foreignRequest = new HttpRequestMessage(HttpMethod.Get, "https://other.example.com/v2/");
            foreignRequest.Headers.Authorization = new AuthenticationHeaderValue("Basic", "should-be-stripped");
            using var foreignResponse = await client.BaseClient.SendAsync(foreignRequest, TestContext.CancellationToken);
            Assert.AreEqual(HttpStatusCode.OK, foreignResponse.StatusCode);
        }
        finally
        {
            Environment.SetEnvironmentVariable(ContainerHelpers.PullHostObjectUser, previousUser);
            Environment.SetEnvironmentVariable(ContainerHelpers.PullHostObjectPass, previousPass);
        }
    }

    [TestMethod]
    public async Task InsecureRegistryAuthenticatesAfterHttpsToHttpFallback()
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(TestContext.CancellationToken);
        timeout.CancelAfter(TimeSpan.FromSeconds(20));
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        int port = ((IPEndPoint)listener.LocalEndpoint).Port;
        string host = $"127.0.0.1:{port}";
        var uri = new Uri($"https://{host}");
        string expectedAuth = Convert.ToBase64String(Encoding.UTF8.GetBytes("fallback-user:fallback-pass"));
        string? previousUser = Environment.GetEnvironmentVariable(ContainerHelpers.PullHostObjectUser);
        string? previousPass = Environment.GetEnvironmentVariable(ContainerHelpers.PullHostObjectPass);

        Task serve = Task.Run(async () =>
        {
            bool authenticated = false;
            while (!authenticated && !timeout.IsCancellationRequested)
            {
                using TcpClient tcp = await listener.AcceptTcpClientAsync(timeout.Token);
                using NetworkStream stream = tcp.GetStream();
                byte[] peek = new byte[1];
                if (await stream.ReadAsync(peek, timeout.Token) != 1)
                {
                    continue;
                }

                // Close TLS ClientHello probes so FallbackToHttpMessageHandler switches to HTTP.
                if (peek[0] == 0x16)
                {
                    continue;
                }

                using var reader = new StreamReader(stream, Encoding.ASCII, detectEncodingFromByteOrderMarks: false, leaveOpen: true);
                var requestBuilder = new StringBuilder();
                requestBuilder.Append((char)peek[0]);
                string? line;
                while (!string.IsNullOrEmpty(line = await reader.ReadLineAsync(timeout.Token)))
                {
                    requestBuilder.AppendLine(line);
                }

                string requestText = requestBuilder.ToString();
                string responseText;
                if (requestText.Contains($"Authorization: Basic {expectedAuth}", StringComparison.Ordinal))
                {
                    authenticated = true;
                    responseText = "HTTP/1.1 200 OK\r\nContent-Length: 0\r\nConnection: close\r\n\r\n";
                }
                else
                {
                    responseText = "HTTP/1.1 401 Unauthorized\r\nWWW-Authenticate: Basic realm=\"registry\"\r\nContent-Length: 0\r\nConnection: close\r\n\r\n";
                }

                await stream.WriteAsync(Encoding.ASCII.GetBytes(responseText), timeout.Token);
            }
        }, timeout.Token);

        try
        {
            Environment.SetEnvironmentVariable(ContainerHelpers.PullHostObjectUser, "fallback-user");
            Environment.SetEnvironmentVariable(ContainerHelpers.PullHostObjectPass, "fallback-pass");
            var settings = new RegistrySettings(timeout.Token) { IsInsecure = true };
            var client = OrasRepositoryFactory.CreateClient(host, uri, settings, NullLogger.Instance, RegistryMode.Pull);
            using var registryHttp = client.BaseClient;
            using var tokenHttp = client.TokenClient;
            var factory = new OrasRepositoryFactory(uri, client, settings);

            bool exists = await factory.Create("app").Blobs.ExistsAsync(
                Descriptor.Create([], "application/octet-stream"),
                timeout.Token);

            Assert.IsTrue(exists);
            await serve;
        }
        finally
        {
            Environment.SetEnvironmentVariable(ContainerHelpers.PullHostObjectUser, previousUser);
            Environment.SetEnvironmentVariable(ContainerHelpers.PullHostObjectPass, previousPass);
        }
    }

    private sealed class DelegateHandler(Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> send) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
            => send(request, cancellationToken);
    }

}
