// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Net;
using System.Text;
using System.Text.Json;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;

namespace Microsoft.NET.Build.Containers.UnitTests;

[TestClass]
public class ManifestPayloadTests
{
    public TestContext TestContext { get; set; } = default!;

    [TestMethod]
    [DataRow(false)]
    [DataRow(true)]
    public async Task MultipleTagsReuseAnnotatedUtf8PayloadBuffer(bool imageIndex)
    {
        const string json = """{"schemaVersion":2,"annotations":{"example.title":"café 🚀"}}""";
        byte[] expected = Encoding.UTF8.GetBytes(json);
        string mediaType = imageIndex ? SchemaTypes.OciImageIndexV1 : SchemaTypes.OciManifestV1;
        string[] tags = ["latest", "stable", "release"];
        var uploads = new List<string>();
        using var client = new HttpClient(new PayloadHandler(async (request, token) =>
        {
            if (request.Method == HttpMethod.Head)
            {
                // Existing manifests still need each requested tag published.
                return new HttpResponseMessage(HttpStatusCode.OK) { RequestMessage = request };
            }
            Assert.AreEqual(HttpMethod.Put, request.Method);
            uploads.Add(request.RequestUri!.Segments[^1]);
            Assert.AreEqual(mediaType, request.Content!.Headers.ContentType!.ToString());
            Assert.AreEqual(expected.Length, request.Content.Headers.ContentLength);
            Assert.AreSequenceEqual(expected, await request.Content.ReadAsByteArrayAsync(token));
            return new HttpResponseMessage(HttpStatusCode.Created) { RequestMessage = request };
        }));
        var api = new Mock<IRegistryAPI>(MockBehavior.Strict);
        var operations = new DefaultManifestOperations(new Uri("https://registry.example.com"),
            "registry.example.com", client, NullLogger.Instance);
        var manifests = new Mock<IManifestOperations>(MockBehavior.Strict);
        manifests.Setup(m => m.ExistsAsync(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .Returns((string repository, string reference, CancellationToken token) => operations.ExistsAsync(repository, reference, token));
        var payloads = new List<ReadOnlyMemory<byte>>();
        manifests.Setup(m => m.PutAsync(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<ReadOnlyMemory<byte>>(),
                It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .Returns((string repository, string reference, ReadOnlyMemory<byte> payload, string contentType, CancellationToken token) =>
            {
                payloads.Add(payload);
                return operations.PutAsync(repository, reference, payload, contentType, token);
            });
        api.SetupGet(a => a.Manifest).Returns(manifests.Object);
        var registry = new Registry("registry.example.com", NullLogger.Instance, api.Object, TestContext.CancellationToken);
        var source = new SourceImageReference(registry, "base/image", "latest", null);
        var destination = new DestinationImageReference(registry, "app", tags);
        if (imageIndex)
        {
            await registry.PushManifestListAsync(new MultiArchImage
            {
                ImageIndex = json,
                ImageIndexMediaType = mediaType,
            }, source, destination, TestContext.CancellationToken);
        }
        else
        {
            await registry.PushAsync(new BuiltImage
            {
                Config = "{}",
                Manifest = json,
                ManifestDigest = DigestUtils.ComputeSha256Digest(json),
                ManifestMediaType = mediaType,
                Layers = [],
                OS = "linux",
                Architecture = "amd64",
            }, source, destination, TestContext.CancellationToken);
        }
        Assert.AreSequenceEqual(tags, uploads);
        Assert.HasCount(tags.Length, payloads);
        // ReadOnlyMemory equality compares the backing object and slice, rather than the bytes.
        foreach (ReadOnlyMemory<byte> payload in payloads.Skip(1))
        {
            Assert.AreEqual(payloads[0], payload);
        }
        api.VerifyGet(a => a.Blob, Times.Never);
    }

    [TestMethod]
    public async Task ManifestUploadPreservesMemorySliceAndReportsFailure()
    {
        const string json = """{"schemaVersion":2,"annotations":{"example.title":"café"}}""";
        byte[] bytes = Encoding.UTF8.GetBytes("prefix" + json + "suffix");
        ReadOnlyMemory<byte> payload = bytes.AsMemory(6, Encoding.UTF8.GetByteCount(json));
        int requests = 0;
        using var client = new HttpClient(new PayloadHandler(async (request, token) =>
        {
            requests++;
            Assert.AreEqual("/v2/app/manifests/latest", request.RequestUri!.AbsolutePath);
            using var document = JsonDocument.Parse(await request.Content!.ReadAsByteArrayAsync(token));
            Assert.AreEqual("café", document.RootElement.GetProperty("annotations").GetProperty("example.title").GetString());
            return new HttpResponseMessage(HttpStatusCode.BadRequest) { RequestMessage = request };
        }));
        var operations = new DefaultManifestOperations(new Uri("https://registry.example.com"),
            "registry.example.com", client, NullLogger.Instance);
        var error = await Assert.ThrowsExactlyAsync<ContainerHttpException>(() =>
            operations.PutAsync("app", "latest", payload, SchemaTypes.OciManifestV1, TestContext.CancellationToken));
        Assert.Contains("HTTP status code: BadRequest", error.Message);
        Assert.AreEqual(1, requests);
    }

    private sealed class PayloadHandler(Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> send) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
            => send(request, cancellationToken);
    }
}
