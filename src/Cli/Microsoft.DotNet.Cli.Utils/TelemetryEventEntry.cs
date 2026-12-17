// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

namespace Microsoft.DotNet.Cli.Utils;

public static class TelemetryEventEntry
{
    public static event EventHandler<InstrumentationEventArgs>? EntryPosted;

    public static void TrackEvent(string eventName, IDictionary<string, string?>? properties = null)
    {
        EntryPosted?.Invoke(typeof(TelemetryEventEntry), new InstrumentationEventArgs(eventName, properties));
    }

    public static void Subscribe(Action<string, IDictionary<string, string?>?> subscriber)
    {
        void Handler(object? sender, InstrumentationEventArgs eventArgs)
        {
            subscriber(eventArgs.EventName, eventArgs.Properties);
        }

        EntryPosted += Handler;
    }
}

public class InstrumentationEventArgs(string eventName, IDictionary<string, string?>? properties = null) : EventArgs
{
    public string EventName { get; } = eventName;
    public IDictionary<string, string?>? Properties { get; } = properties;
}
