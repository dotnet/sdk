// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Globalization;
using Microsoft.DotNet.Cli.Utils;

namespace Microsoft.DotNet.Cli.Telemetry;

internal class TelemetryFilter(Func<string, string>? hash) : ITelemetryFilter
{
    private const string ExceptionEventName = "mainCatchException/exception";
    private readonly Func<string, string> _hash = hash ?? throw new ArgumentNullException(nameof(hash));

    public IEnumerable<TelemetryEntryFormat> Filter(InstallerSuccessReport report)
    {
        var reportProperties = new Dictionary<string, string?>
        {
            { "exeName", report.ExeName }
        };
        return Hash([new TelemetryEntryFormat("install/reportsuccess", reportProperties)]);
    }

    public IEnumerable<TelemetryEntryFormat> Filter(Exception exception)
    {
        var exceptionProperties = new Dictionary<string, string?>
        {
            { "exceptionType", exception.GetType().ToString() },
            { "detail", ExceptionToStringWithoutMessage(exception) }
        };
        return Hash([new TelemetryEntryFormat(ExceptionEventName, exceptionProperties)]);
    }

    public IEnumerable<TelemetryEntryFormat> Hash(IEnumerable<TelemetryEntryFormat> entries) =>
        entries.Select(entry => entry.EventName == ExceptionEventName ? entry : entry.WithAppliedToPropertiesValue(_hash));

    private static string ExceptionToStringWithoutMessage(Exception e)
    {
        const string AggregateException_ToString = "{0}{1}---> (Inner Exception #{2}) {3}{4}{5}";
        if (e is AggregateException aggregate)
        {
            string text = NonAggregateExceptionToStringWithoutMessage(aggregate);

            for (int i = 0; i < aggregate.InnerExceptions.Count; i++)
            {
                text = string.Format(CultureInfo.InvariantCulture,
                                     AggregateException_ToString,
                                     text,
                                     Environment.NewLine,
                                     i,
                                     ExceptionToStringWithoutMessage(aggregate.InnerExceptions[i]),
                                     "<---",
                                     Environment.NewLine);
            }

            return text;
        }
        else
        {
            return NonAggregateExceptionToStringWithoutMessage(e);
        }
    }

    private static string NonAggregateExceptionToStringWithoutMessage(Exception e)
    {
        string s;
        const string Exception_EndOfInnerExceptionStack = "--- End of inner exception stack trace ---";

        s = e.GetType().ToString();
        if (e.InnerException != null)
        {
            s = s + " ---> " + ExceptionToStringWithoutMessage(e.InnerException) + Environment.NewLine +
            "   " + Exception_EndOfInnerExceptionStack;
        }

        var stackTrace = e.StackTrace;
        if (stackTrace != null)
        {
            s += Environment.NewLine + stackTrace;
        }
        return s;
    }
}
