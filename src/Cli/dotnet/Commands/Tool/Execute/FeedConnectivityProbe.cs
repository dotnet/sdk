// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Net;
using System.Net.Sockets;
using NuGet.Configuration;

namespace Microsoft.DotNet.Cli.Commands.Tool.Execute;

/// <summary>
/// Determines whether any connection at all can be established to a set of NuGet package sources.
/// </summary>
internal static class FeedConnectivityProbe
{
    /// <summary>
    /// Completes as soon as a connection has been established to any of <paramref name="sources"/>.
    /// For HTTP sources this is when a network connection (to the source or its proxy) is opened;
    /// for local sources this is when the source path is found to exist.
    /// If no source can be reached, the returned task completes only when <paramref name="cancellationToken"/> is canceled.
    /// </summary>
    public static async Task WaitForAnyConnectionAsync(IEnumerable<PackageSource> sources, CancellationToken cancellationToken)
    {
        var connected = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);

        // Not disposed: the probes may still be observing its token after this method returns.
        var probeCancellationTokenSource = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        foreach (PackageSource source in sources)
        {
            _ = ProbeSourceAsync(source, connected, probeCancellationTokenSource.Token);
        }

        try
        {
            await connected.Task.WaitAsync(cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            probeCancellationTokenSource.Cancel();
        }
    }

    private static async Task ProbeSourceAsync(PackageSource source, TaskCompletionSource connected, CancellationToken cancellationToken)
    {
        try
        {
            if (source.IsHttp)
            {
                using var handler = new SocketsHttpHandler
                {
                    ConnectCallback = async (context, token) =>
                    {
                        var socket = new Socket(SocketType.Stream, ProtocolType.Tcp) { NoDelay = true };
                        try
                        {
                            await socket.ConnectAsync(context.DnsEndPoint, token).ConfigureAwait(false);
                            connected.TrySetResult();
                            return new NetworkStream(socket, ownsSocket: true);
                        }
                        catch
                        {
                            socket.Dispose();
                            throw;
                        }
                    }
                };

                // Use the same proxy that NuGet would use for this source.
                IWebProxy? proxy = ProxyCache.Instance.GetProxy(source.SourceUri);
                if (proxy is not null)
                {
                    handler.Proxy = proxy;
                }

                using var client = new HttpClient(handler);
                using var request = new HttpRequestMessage(HttpMethod.Head, source.SourceUri);
                using HttpResponseMessage response = await client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, cancellationToken).ConfigureAwait(false);
                connected.TrySetResult();
            }
            else
            {
                string path = source.TrySourceAsUri is { IsFile: true } uri ? uri.LocalPath : source.Source;

                // Run on the thread pool so that an unresponsive network share can't block the caller past its timeout.
                if (await Task.Run(() => Directory.Exists(path) || File.Exists(path), cancellationToken).ConfigureAwait(false))
                {
                    connected.TrySetResult();
                }
            }
        }
        catch (Exception)
        {
            // This source can't be reached; another source may still be reachable.
        }
    }
}
