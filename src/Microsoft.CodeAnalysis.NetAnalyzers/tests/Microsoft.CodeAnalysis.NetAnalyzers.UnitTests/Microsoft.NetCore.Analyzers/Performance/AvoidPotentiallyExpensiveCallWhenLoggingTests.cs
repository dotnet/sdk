// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Diagnostics.CodeAnalysis;
using System.Threading.Tasks;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Testing;
using Test.Utilities;

using VerifyCS = Test.Utilities.CSharpCodeFixVerifier<
    Microsoft.NetCore.Analyzers.Performance.AvoidPotentiallyExpensiveCallWhenLoggingAnalyzer,
    Microsoft.CodeAnalysis.Testing.EmptyCodeFixProvider>;
using VerifyVB = Test.Utilities.VisualBasicCodeFixVerifier<
    Microsoft.NetCore.Analyzers.Performance.AvoidPotentiallyExpensiveCallWhenLoggingAnalyzer,
    Microsoft.CodeAnalysis.Testing.EmptyCodeFixProvider>;

namespace Microsoft.NetCore.Analyzers.Performance.UnitTests
{
    [TestClass]
    public class AvoidPotentiallyExpensiveCallWhenLoggingTests
    {
        public static readonly TheoryData<string> LogLevels = new()
        {
            "Trace",
            "Debug",
            "Information",
            "Warning",
            "Error",
            "Critical"
        };

        [TestMethod]
        public async Task LiteralInLog_NoDiagnostic_CS()
        {
            string source = """
                using System;
                using Microsoft.Extensions.Logging;

                class C
                {
                    void M(ILogger logger, EventId eventId, Exception exception, Func<string, Exception, string> formatter)
                    {
                        logger.Log(LogLevel.Trace, eventId, "literal", exception, formatter);

                        logger.Log(LogLevel.Debug, "literal");
                        logger.Log(LogLevel.Information, eventId, "literal");
                        logger.Log(LogLevel.Warning, exception, "literal");
                        logger.Log(LogLevel.Error, eventId, exception, "literal");
                    }
                }
                """;

            await VerifyCSharpDiagnosticAsync(source);
        }

        [TestMethod]
        [DynamicData(nameof(LogLevels))]
        public async Task LiteralInLogNamed_NoDiagnostic_CS(string logLevel)
        {
            string source = $$"""
                using System;
                using Microsoft.Extensions.Logging;

                class C
                {
                    void M(ILogger logger, EventId eventId, Exception exception)
                    {
                        logger.Log{{logLevel}}("literal");
                        logger.Log{{logLevel}}(eventId, "literal");
                        logger.Log{{logLevel}}(exception, "literal");
                        logger.Log{{logLevel}}(eventId, exception, "literal");
                    }
                }
                """;

            await VerifyCSharpDiagnosticAsync(source);
        }

        [TestMethod]
        public async Task LiteralInLoggerMessage_NoDiagnostic_CS()
        {
            string source = """
                using System;
                using Microsoft.Extensions.Logging;

                static partial class C
                {
                    [LoggerMessage(EventId = 0, Level = LogLevel.Information, Message = "Static log level `{argument}`")]
                    static partial void StaticLogLevel(this ILogger logger, string argument);

                    [LoggerMessage(EventId = 1, Message = "Dynamic log level `{argument}`")]
                    static partial void DynamicLogLevel(this ILogger logger, LogLevel level, string argument);

                    static void M(ILogger logger)
                    {
                        logger.StaticLogLevel("literal");
                        logger.DynamicLogLevel(LogLevel.Debug, "literal");
                    }
                }
                """;

            await VerifyCSharpDiagnosticAsync(source);
        }

        [TestMethod]
        public async Task LocalInLog_NoDiagnostic_CS()
        {
            string source = """
                using System;
                using Microsoft.Extensions.Logging;

                class C
                {
                    void M(ILogger logger, EventId eventId, Exception exception, Func<string, Exception, string> formatter)
                    {
                        string local = "local";

                        logger.Log(LogLevel.Trace, eventId, local, exception, formatter);

                        logger.Log(LogLevel.Debug, local);
                        logger.Log(LogLevel.Information, eventId, local);
                        logger.Log(LogLevel.Warning, exception, local);
                        logger.Log(LogLevel.Error, eventId, exception, local);
                    }
                }
                """;

            await VerifyCSharpDiagnosticAsync(source);
        }

        [TestMethod]
        [DynamicData(nameof(LogLevels))]
        public async Task LocalInLogNamed_NoDiagnostic_CS(string logLevel)
        {
            string source = $$"""
                using System;
                using Microsoft.Extensions.Logging;

                class C
                {
                    void M(ILogger logger, EventId eventId, Exception exception)
                    {
                        string local = "local";

                        logger.Log{{logLevel}}(local);
                        logger.Log{{logLevel}}(eventId, local);
                        logger.Log{{logLevel}}(exception, local);
                        logger.Log{{logLevel}}(eventId, exception, local);
                    }
                }
                """;

            await VerifyCSharpDiagnosticAsync(source);
        }

        [TestMethod]
        public async Task LocalInLoggerMessage_NoDiagnostic_CS()
        {
            string source = """
                using System;
                using Microsoft.Extensions.Logging;

                static partial class C
                {
                    [LoggerMessage(EventId = 0, Level = LogLevel.Information, Message = "Static log level `{argument}`")]
                    static partial void StaticLogLevel(this ILogger logger, string argument);

                    [LoggerMessage(EventId = 1, Message = "Dynamic log level `{argument}`")]
                    static partial void DynamicLogLevel(this ILogger logger, LogLevel level, string argument);

                    static void M(ILogger logger)
                    {
                        string local = "local";

                        logger.StaticLogLevel(local);
                        logger.DynamicLogLevel(LogLevel.Debug, local);
                    }
                }
                """;

            await VerifyCSharpDiagnosticAsync(source);
        }

        [TestMethod]
        public async Task FieldInLog_NoDiagnostic_CS()
        {
            string source = """
                using System;
                using Microsoft.Extensions.Logging;

                class C
                {
                    private string _field;

                    void M(ILogger logger, EventId eventId, Exception exception, Func<string, Exception, string> formatter)
                    {
                        logger.Log(LogLevel.Trace, eventId, _field, exception, formatter);

                        logger.Log(LogLevel.Debug, _field);
                        logger.Log(LogLevel.Information, eventId, _field);
                        logger.Log(LogLevel.Warning, exception, _field);
                        logger.Log(LogLevel.Error, eventId, exception, _field);
                    }
                }
                """;

            await VerifyCSharpDiagnosticAsync(source);
        }

        [TestMethod]
        [DynamicData(nameof(LogLevels))]
        public async Task FieldInLogNamed_NoDiagnostic_CS(string logLevel)
        {
            string source = $$"""
                using System;
                using Microsoft.Extensions.Logging;

                class C
                {
                    private string _field;

                    void M(ILogger logger, EventId eventId, Exception exception)
                    {
                        logger.Log{{logLevel}}(_field);
                        logger.Log{{logLevel}}(eventId, _field);
                        logger.Log{{logLevel}}(exception, _field);
                        logger.Log{{logLevel}}(eventId, exception, _field);
                    }
                }
                """;

            await VerifyCSharpDiagnosticAsync(source);
        }

        [TestMethod]
        public async Task FieldInLoggerMessage_NoDiagnostic_CS()
        {
            string source = """
                using System;
                using Microsoft.Extensions.Logging;

                static partial class C
                {
                    private static string _field;

                    [LoggerMessage(EventId = 0, Level = LogLevel.Information, Message = "Static log level `{argument}`")]
                    static partial void StaticLogLevel(this ILogger logger, string argument);

                    [LoggerMessage(EventId = 1, Message = "Dynamic log level `{argument}`")]
                    static partial void DynamicLogLevel(this ILogger logger, LogLevel level, string argument);

                    static void M(ILogger logger)
                    {
                        logger.StaticLogLevel(_field);
                        logger.DynamicLogLevel(LogLevel.Debug, _field);
                    }
                }
                """;

            await VerifyCSharpDiagnosticAsync(source);
        }

        [TestMethod]
        public async Task PropertyInLog_NoDiagnostic_CS()
        {
            string source = """
                using System;
                using Microsoft.Extensions.Logging;

                class C
                {
                    public string Property { get; set; }

                    void M(ILogger logger, EventId eventId, Exception exception, Func<string, Exception, string> formatter)
                    {
                        logger.Log(LogLevel.Trace, eventId, Property, exception, formatter);

                        logger.Log(LogLevel.Debug, Property);
                        logger.Log(LogLevel.Information, eventId, Property);
                        logger.Log(LogLevel.Warning, exception, Property);
                        logger.Log(LogLevel.Error, eventId, exception, Property);
                    }
                }
                """;

            await VerifyCSharpDiagnosticAsync(source);
        }

        [TestMethod]
        [DynamicData(nameof(LogLevels))]
        public async Task PropertyInLogNamed_NoDiagnostic_CS(string logLevel)
        {
            string source = $$"""
                using System;
                using Microsoft.Extensions.Logging;

                class C
                {
                    public string Property { get; set; }

                    void M(ILogger logger, EventId eventId, Exception exception)
                    {
                        logger.Log{{logLevel}}(Property);
                        logger.Log{{logLevel}}(eventId, Property);
                        logger.Log{{logLevel}}(exception, Property);
                        logger.Log{{logLevel}}(eventId, exception, Property);
                    }
                }
                """;

            await VerifyCSharpDiagnosticAsync(source);
        }

        [TestMethod]
        public async Task PropertyInLoggerMessage_NoDiagnostic_CS()
        {
            string source = """
                using System;
                using Microsoft.Extensions.Logging;

                static partial class C
                {
                    public static string Property { get; set; }

                    [LoggerMessage(EventId = 0, Level = LogLevel.Information, Message = "Static log level `{argument}`")]
                    static partial void StaticLogLevel(this ILogger logger, string argument);

                    [LoggerMessage(EventId = 1, Message = "Dynamic log level `{argument}`")]
                    static partial void DynamicLogLevel(this ILogger logger, LogLevel level, string argument);

                    static void M(ILogger logger)
                    {
                        logger.StaticLogLevel(Property);
                        logger.DynamicLogLevel(LogLevel.Debug, Property);
                    }
                }
                """;

            await VerifyCSharpDiagnosticAsync(source);
        }

        [TestMethod]
        public async Task IndexerInLog_NoDiagnostic_CS()
        {
            string source = """
                using System;
                using System.Collections.Generic;
                using Microsoft.Extensions.Logging;

                class C
                {
                    private Dictionary<LogLevel, string> _messages;

                    void M(ILogger logger, EventId eventId, Exception exception, Func<string, Exception, string> formatter)
                    {
                        logger.Log(LogLevel.Trace, eventId, _messages[LogLevel.Trace], exception, formatter);

                        logger.Log(LogLevel.Debug, _messages[LogLevel.Debug]);
                        logger.Log(LogLevel.Information, eventId, _messages[LogLevel.Information]);
                        logger.Log(LogLevel.Warning, exception, _messages[LogLevel.Warning]);
                        logger.Log(LogLevel.Error, eventId, exception, _messages[LogLevel.Error]);
                    }
                }
                """;

            await VerifyCSharpDiagnosticAsync(source);
        }

        [TestMethod]
        [DynamicData(nameof(LogLevels))]
        public async Task IndexerInLogNamed_NoDiagnostic_CS(string logLevel)
        {
            string source = $$"""
                using System;
                using System.Collections.Generic;
                using Microsoft.Extensions.Logging;

                class C
                {
                    private Dictionary<LogLevel, string> _messages;

                    void M(ILogger logger, EventId eventId, Exception exception)
                    {
                        logger.Log{{logLevel}}(_messages[LogLevel.{{logLevel}}]);
                        logger.Log{{logLevel}}(eventId, _messages[LogLevel.{{logLevel}}]);
                        logger.Log{{logLevel}}(exception, _messages[LogLevel.{{logLevel}}]);
                        logger.Log{{logLevel}}(eventId, exception, _messages[LogLevel.{{logLevel}}]);
                    }
                }
                """;

            await VerifyCSharpDiagnosticAsync(source);
        }

        [TestMethod]
        public async Task IndexerInLoggerMessage_NoDiagnostic_CS()
        {
            string source = """
                using System;
                using System.Collections.Generic;
                using Microsoft.Extensions.Logging;

                static partial class C
                {
                    private static Dictionary<LogLevel, string> _messages;

                    [LoggerMessage(EventId = 0, Level = LogLevel.Information, Message = "Static log level `{argument}`")]
                    static partial void StaticLogLevel(this ILogger logger, string argument);

                    [LoggerMessage(EventId = 1, Message = "Dynamic log level `{argument}`")]
                    static partial void DynamicLogLevel(this ILogger logger, LogLevel level, string argument);

                    static void M(ILogger logger)
                    {
                        logger.StaticLogLevel(_messages[LogLevel.Information]);
                        logger.DynamicLogLevel(LogLevel.Debug, _messages[LogLevel.Debug]);
                    }
                }
                """;

            await VerifyCSharpDiagnosticAsync(source);
        }

        [TestMethod]
        public async Task ArrayIndexerInLog_NoDiagnostic_CS()
        {
            string source = """
                using System;
                using Microsoft.Extensions.Logging;

                class C
                {
                    private string[] _messages;

                    void M(ILogger logger, EventId eventId, Exception exception, Func<string, Exception, string> formatter)
                    {
                        logger.Log(LogLevel.Trace, eventId, _messages[0], exception, formatter);

                        logger.Log(LogLevel.Debug, _messages[0]);
                        logger.Log(LogLevel.Information, eventId, _messages[0]);
                        logger.Log(LogLevel.Warning, exception, _messages[0]);
                        logger.Log(LogLevel.Error, eventId, exception, _messages[0]);
                    }
                }
                """;

            await VerifyCSharpDiagnosticAsync(source);
        }

        [TestMethod]
        [DynamicData(nameof(LogLevels))]
        public async Task ArrayIndexerInLogNamed_NoDiagnostic_CS(string logLevel)
        {
            string source = $$"""
                using System;
                using Microsoft.Extensions.Logging;

                class C
                {
                    private string[] _messages;

                    void M(ILogger logger, EventId eventId, Exception exception)
                    {
                        logger.Log{{logLevel}}(_messages[0]);
                        logger.Log{{logLevel}}(eventId, _messages[0]);
                        logger.Log{{logLevel}}(exception, _messages[0]);
                        logger.Log{{logLevel}}(eventId, exception, _messages[0]);
                    }
                }
                """;

            await VerifyCSharpDiagnosticAsync(source);
        }

        [TestMethod]
        public async Task ArrayIndexerInLoggerMessage_NoDiagnostic_CS()
        {
            string source = """
                using System;
                using Microsoft.Extensions.Logging;

                static partial class C
                {
                    private static string[] _messages;

                    [LoggerMessage(EventId = 0, Level = LogLevel.Information, Message = "Static log level `{argument}`")]
                    static partial void StaticLogLevel(this ILogger logger, string argument);

                    [LoggerMessage(EventId = 1, Message = "Dynamic log level `{argument}`")]
                    static partial void DynamicLogLevel(this ILogger logger, LogLevel level, string argument);

                    static void M(ILogger logger)
                    {
                        logger.StaticLogLevel(_messages[0]);
                        logger.DynamicLogLevel(LogLevel.Debug, _messages[0]);
                    }
                }
                """;

            await VerifyCSharpDiagnosticAsync(source);
        }

        [TestMethod]
        public async Task ConditionalAccessInLog_NoDiagnostic_CS()
        {
            string source = """
                #nullable enable

                using System;
                using Microsoft.Extensions.Logging;

                class C
                {
                    void M(ILogger logger, EventId eventId, Exception? exception, Func<string?, Exception?, string> formatter)
                    {
                        logger.Log(LogLevel.Trace, eventId, exception?.Message, exception, formatter);

                        logger.Log(LogLevel.Debug, exception?.Message);
                        logger.Log(LogLevel.Information, eventId, exception?.Message);
                        logger.Log(LogLevel.Warning, exception, exception?.Message);
                        logger.Log(LogLevel.Error, eventId, exception, exception?.Message);
                    }
                }
                """;

            await VerifyCSharpDiagnosticAsync(source);
        }

        [TestMethod]
        [DynamicData(nameof(LogLevels))]
        public async Task ConditionalAccessInLogNamed_NoDiagnostic_CS(string logLevel)
        {
            string source = $$"""
                #nullable enable

                using System;
                using Microsoft.Extensions.Logging;

                class C
                {
                    void M(ILogger logger, EventId eventId, Exception? exception)
                    {
                        logger.Log{{logLevel}}(exception?.Message);
                        logger.Log{{logLevel}}(eventId, exception?.Message);
                        logger.Log{{logLevel}}(exception, exception?.Message);
                        logger.Log{{logLevel}}(eventId, exception, exception?.Message);
                    }
                }
                """;

            await VerifyCSharpDiagnosticAsync(source);
        }

        [TestMethod]
        public async Task ConditionalAccessInLoggerMessage_NoDiagnostic_CS()
        {
            string source = """
                #nullable enable

                using System;
                using Microsoft.Extensions.Logging;

                static partial class C
                {
                    [LoggerMessage(EventId = 0, Level = LogLevel.Information, Message = "Static log level `{argument}`")]
                    static partial void StaticLogLevel(this ILogger logger, string? argument);

                    [LoggerMessage(EventId = 1, Message = "Dynamic log level `{argument}`")]
                    static partial void DynamicLogLevel(this ILogger logger, LogLevel level, string? argument);

                    static void M(ILogger logger, Exception? exception)
                    {
                        logger.StaticLogLevel(exception?.Message);
                        logger.DynamicLogLevel(LogLevel.Debug, exception?.Message);
                    }
                }
                """;

            await VerifyCSharpDiagnosticAsync(source);
        }

        [TestMethod]
        public async Task BinaryOperationInLog_NoDiagnostic_CS()
        {
            string source = """
                using System;
                using Microsoft.Extensions.Logging;

                class C
                {
                    void M(ILogger logger, EventId eventId, Exception exception, Func<int, Exception, string> formatter)
                    {
                        logger.Log(LogLevel.Trace, eventId, 4 + 2, exception, formatter);
                    }
                }
                """;

            await VerifyCSharpDiagnosticAsync(source);
        }

        [TestMethod]
        [DynamicData(nameof(LogLevels))]
        public async Task BinaryOperationInLogNamed_NoDiagnostic_CS(string logLevel)
        {
            string source = $$"""
                using System;
                using Microsoft.Extensions.Logging;

                class C
                {
                    void M(ILogger logger, EventId eventId, Exception exception)
                    {
                        logger.Log{{logLevel}}("a" + "b");
                        logger.Log{{logLevel}}(eventId, "a" + "b");
                        logger.Log{{logLevel}}(exception, "a" + "b");
                        logger.Log{{logLevel}}(eventId, exception, "a" + "b");
                    }
                }
                """;

            await VerifyCSharpDiagnosticAsync(source);
        }

        [TestMethod]
        public async Task BinaryOperationInLoggerMessage_NoDiagnostic_CS()
        {
            string source = """
                using System;
                using Microsoft.Extensions.Logging;

                static partial class C
                {
                    [LoggerMessage(EventId = 0, Level = LogLevel.Information, Message = "Static log level `{argument}`")]
                    static partial void StaticLogLevel(this ILogger logger, string argument);

                    [LoggerMessage(EventId = 1, Message = "Dynamic log level `{argument}`")]
                    static partial void DynamicLogLevel(this ILogger logger, LogLevel level, string argument);

                    static void M(ILogger logger)
                    {
                        logger.StaticLogLevel("a" + "b");
                        logger.DynamicLogLevel(LogLevel.Debug, "a" + "b");
                    }
                }
                """;

            await VerifyCSharpDiagnosticAsync(source);
        }

        [TestMethod]
        public async Task CoalesceOperationInLog_NoDiagnostic_CS()
        {
            string source = """
                #nullable enable

                using System;
                using Microsoft.Extensions.Logging;

                class C
                {
                    void M(ILogger logger, EventId eventId, Exception? exception, Func<string, Exception?, string> formatter, string? message)
                    {
                        logger.Log(LogLevel.Trace, eventId, message ?? "null", exception, formatter);

                        logger.Log(LogLevel.Debug, message ?? "null");
                        logger.Log(LogLevel.Information, eventId, message ?? "null");
                        logger.Log(LogLevel.Warning, exception, message ?? "null");
                        logger.Log(LogLevel.Error, eventId, exception, message ?? "null");
                    }
                }
                """;

            await VerifyCSharpDiagnosticAsync(source);
        }

        [TestMethod]
        [DynamicData(nameof(LogLevels))]
        public async Task CoalesceOperationInLogNamed_NoDiagnostic_CS(string logLevel)
        {
            string source = $$"""
                #nullable enable

                using System;
                using Microsoft.Extensions.Logging;

                class C
                {
                    void M(ILogger logger, EventId eventId, Exception? exception, string? message)
                    {
                        logger.Log{{logLevel}}(message ?? "null");
                        logger.Log{{logLevel}}(eventId, message ?? "null");
                        logger.Log{{logLevel}}(exception, message ?? "null");
                        logger.Log{{logLevel}}(eventId, exception, message ?? "null");
                    }
                }
                """;

            await VerifyCSharpDiagnosticAsync(source);
        }

        [TestMethod]
        public async Task CoalesceOperationInLoggerMessage_NoDiagnostic_CS()
        {
            string source = """
                #nullable enable

                using System;
                using Microsoft.Extensions.Logging;

                static partial class C
                {
                    [LoggerMessage(EventId = 0, Level = LogLevel.Information, Message = "Static log level `{argument}`")]
                    static partial void StaticLogLevel(this ILogger logger, string argument);

                    [LoggerMessage(EventId = 1, Message = "Dynamic log level `{argument}`")]
                    static partial void DynamicLogLevel(this ILogger logger, LogLevel level, string argument);

                    static void M(ILogger logger, string? message)
                    {
                        logger.StaticLogLevel(message ?? "null");
                        logger.DynamicLogLevel(LogLevel.Debug, message ?? "null");
                    }
                }
                """;

            await VerifyCSharpDiagnosticAsync(source);
        }

        [TestMethod]
        public async Task DefaultValueOperationInLog_NoDiagnostic_CS()
        {
            string source = """
                using System;
                using Microsoft.Extensions.Logging;

                class C
                {
                    void M(ILogger logger, EventId eventId, Exception exception, Func<int, Exception, string> formatter)
                    {
                        logger.Log(LogLevel.Debug, eventId, default, exception, formatter);
                    }
                }
                """;

            await VerifyCSharpDiagnosticAsync(source);
        }

        [TestMethod]
        [DynamicData(nameof(LogLevels))]
        public async Task DefaultValueOperationInLogNamed_NoDiagnostic_CS(string logLevel)
        {
            string source = $$"""
                using System;
                using Microsoft.Extensions.Logging;

                class C
                {
                    void M(ILogger logger, EventId eventId, Exception exception)
                    {
                        logger.Log{{logLevel}}(default);
                        logger.Log{{logLevel}}(eventId, default);
                        logger.Log{{logLevel}}(exception, default);
                        logger.Log{{logLevel}}(eventId, exception, default);
                    }
                }
                """;

            await VerifyCSharpDiagnosticAsync(source);
        }

        [TestMethod]
        public async Task DefaultValueOperationInLoggerMessage_NoDiagnostic_CS()
        {
            string source = """
                using System;
                using Microsoft.Extensions.Logging;

                static partial class C
                {
                    [LoggerMessage(EventId = 0, Level = LogLevel.Information, Message = "Static log level `{argument}`")]
                    static partial void StaticLogLevel(this ILogger logger, string argument);

                    [LoggerMessage(EventId = 1, Message = "Dynamic log level `{argument}`")]
                    static partial void DynamicLogLevel(this ILogger logger, LogLevel level, string argument);

                    static void M(ILogger logger)
                    {
                        logger.StaticLogLevel(default);
                        logger.DynamicLogLevel(LogLevel.Debug, default);
                    }
                }
                """;

            await VerifyCSharpDiagnosticAsync(source);
        }

        [TestMethod]
        public async Task IncrementOrDecrementOperationInLog_NoDiagnostic_CS()
        {
            string source = """
                using System;
                using Microsoft.Extensions.Logging;

                class C
                {
                    void M(ILogger logger, EventId eventId, Exception exception, Func<int, Exception, string> formatter, int input)
                    {
                        logger.Log(LogLevel.Debug, eventId, input++, exception, formatter);
                    }
                }
                """;

            await VerifyCSharpDiagnosticAsync(source);
        }

        [TestMethod]
        public async Task IncrementOrDecrementOperationInLoggerMessage_NoDiagnostic_CS()
        {
            string source = """
                using System;
                using Microsoft.Extensions.Logging;

                static partial class C
                {
                    [LoggerMessage(EventId = 0, Level = LogLevel.Information, Message = "Static log level `{argument}`")]
                    static partial void StaticLogLevel(this ILogger logger, int argument);

                    [LoggerMessage(EventId = 1, Message = "Dynamic log level `{argument}`")]
                    static partial void DynamicLogLevel(this ILogger logger, LogLevel level, int argument);

                    static void M(ILogger logger, int input)
                    {
                        logger.StaticLogLevel(input++);
                        logger.DynamicLogLevel(LogLevel.Debug, input++);
                    }
                }
                """;

            await VerifyCSharpDiagnosticAsync(source);
        }

        [TestMethod]
        public async Task IsPatternOperationInLog_NoDiagnostic_CS()
        {
            string source = """
                #nullable enable

                using System;
                using Microsoft.Extensions.Logging;

                class C
                {
                    void M(ILogger logger, EventId eventId, Exception? exception, Func<bool, Exception?, string> formatter)
                    {
                        logger.Log(LogLevel.Debug, eventId, exception is not null, exception, formatter);
                    }
                }
                """;

            await VerifyCSharpDiagnosticAsync(source);
        }

        [TestMethod]
        public async Task IsPatternOperationInLoggerMessage_NoDiagnostic_CS()
        {
            string source = """
                #nullable enable

                using System;
                using Microsoft.Extensions.Logging;

                static partial class C
                {
                    [LoggerMessage(EventId = 0, Level = LogLevel.Information, Message = "Static log level `{argument}`")]
                    static partial void StaticLogLevel(this ILogger logger, bool argument);

                    [LoggerMessage(EventId = 1, Message = "Dynamic log level `{argument}`")]
                    static partial void DynamicLogLevel(this ILogger logger, LogLevel level, bool argument);

                    static void M(ILogger logger, Exception? exception)
                    {
                        logger.StaticLogLevel(exception is not null);
                        logger.DynamicLogLevel(LogLevel.Debug, exception is not null);
                    }
                }
                """;

            await VerifyCSharpDiagnosticAsync(source);
        }

        [TestMethod]
        public async Task IsTypeOperationInLog_NoDiagnostic_CS()
        {
            string source = """
                using System;
                using Microsoft.Extensions.Logging;

                class C
                {
                    void M(ILogger logger, EventId eventId, Exception exception, Func<bool, Exception, string> formatter, object input)
                    {
                        logger.Log(LogLevel.Debug, eventId, input is Exception, exception, formatter);
                    }
                }
                """;

            await VerifyCSharpDiagnosticAsync(source);
        }

        [TestMethod]
        public async Task IsTypeOperationInLoggerMessage_NoDiagnostic_CS()
        {
            string source = """
                using System;
                using Microsoft.Extensions.Logging;

                static partial class C
                {
                    [LoggerMessage(EventId = 0, Level = LogLevel.Information, Message = "Static log level `{argument}`")]
                    static partial void StaticLogLevel(this ILogger logger, bool argument);

                    [LoggerMessage(EventId = 1, Message = "Dynamic log level `{argument}`")]
                    static partial void DynamicLogLevel(this ILogger logger, LogLevel level, bool argument);

                    static void M(ILogger logger, object input)
                    {
                        logger.StaticLogLevel(input is Exception);
                        logger.DynamicLogLevel(LogLevel.Debug, input is Exception);
                    }
                }
                """;

            await VerifyCSharpDiagnosticAsync(source);
        }

        [TestMethod]
        public async Task NameOfOperationInLog_NoDiagnostic_CS()
        {
            string source = """
                using System;
                using Microsoft.Extensions.Logging;

                class C
                {
                    void M(ILogger logger, EventId eventId, Exception exception, Func<string, Exception, string> formatter)
                    {
                        logger.Log(LogLevel.Trace, eventId, nameof(logger), exception, formatter);

                        logger.Log(LogLevel.Debug, nameof(logger));
                        logger.Log(LogLevel.Information, eventId, nameof(logger));
                        logger.Log(LogLevel.Warning, exception, nameof(logger));
                        logger.Log(LogLevel.Error, eventId, exception, nameof(logger));
                    }
                }
                """;

            await VerifyCSharpDiagnosticAsync(source);
        }

        [TestMethod]
        [DynamicData(nameof(LogLevels))]
        public async Task NameOfOperationInLogNamed_NoDiagnostic_CS(string logLevel)
        {
            string source = $$"""
                using System;
                using Microsoft.Extensions.Logging;

                class C
                {
                    void M(ILogger logger, EventId eventId, Exception exception)
                    {
                        logger.Log{{logLevel}}(nameof(logger));
                        logger.Log{{logLevel}}(eventId, nameof(logger));
                        logger.Log{{logLevel}}(exception, nameof(logger));
                        logger.Log{{logLevel}}(eventId, exception, nameof(logger));
                    }
                }
                """;

            await VerifyCSharpDiagnosticAsync(source);
        }

        [TestMethod]
        public async Task NameOfOperationInLoggerMessage_NoDiagnostic_CS()
        {
            string source = """
                using System;
                using Microsoft.Extensions.Logging;

                static partial class C
                {
                    [LoggerMessage(EventId = 0, Level = LogLevel.Information, Message = "Static log level `{argument}`")]
                    static partial void StaticLogLevel(this ILogger logger, string argument);

                    [LoggerMessage(EventId = 1, Message = "Dynamic log level `{argument}`")]
                    static partial void DynamicLogLevel(this ILogger logger, LogLevel level, string argument);

                    static void M(ILogger logger)
                    {
                        logger.StaticLogLevel(nameof(logger));
                        logger.DynamicLogLevel(LogLevel.Debug, nameof(logger));
                    }
                }
                """;

            await VerifyCSharpDiagnosticAsync(source);
        }

        [TestMethod]
        public async Task ObjectCreationOperationValueTypeInLog_NoDiagnostic_CS()
        {
            string source = """
                using System;
                using Microsoft.Extensions.Logging;

                class C
                {
                    void M(ILogger logger, EventId eventId, Exception exception, Func<TimeSpan, Exception, string> formatter)
                    {
                        logger.Log(LogLevel.Debug, eventId, new TimeSpan(), exception, formatter);
                    }
                }
                """;

            await VerifyCSharpDiagnosticAsync(source);
        }

        [TestMethod]
        public async Task ObjectCreationOperationValueTypeInLoggerMessage_NoDiagnostic_CS()
        {
            string source = """
                using System;
                using Microsoft.Extensions.Logging;

                static partial class C
                {
                    [LoggerMessage(EventId = 0, Level = LogLevel.Information, Message = "Static log level `{argument}`")]
                    static partial void StaticLogLevel(this ILogger logger, TimeSpan argument);

                    [LoggerMessage(EventId = 1, Message = "Dynamic log level `{argument}`")]
                    static partial void DynamicLogLevel(this ILogger logger, LogLevel level, TimeSpan argument);

                    static void M(ILogger logger)
                    {
                        logger.StaticLogLevel(new TimeSpan());
                        logger.DynamicLogLevel(LogLevel.Debug, new TimeSpan());
                    }
                }
                """;

            await VerifyCSharpDiagnosticAsync(source);
        }

        [TestMethod]
        public async Task SizeOfOperationInLog_NoDiagnostic_CS()
        {
            string source = """
                using System;
                using Microsoft.Extensions.Logging;

                class C
                {
                    void M(ILogger logger, EventId eventId, Exception exception, Func<int, Exception, string> formatter)
                    {
                        logger.Log(LogLevel.Debug, eventId, sizeof(int), exception, formatter);
                    }
                }
                """;

            await VerifyCSharpDiagnosticAsync(source);
        }

        [TestMethod]
        public async Task SizeOfOperationInLoggerMessage_NoDiagnostic_CS()
        {
            string source = """
                using System;
                using Microsoft.Extensions.Logging;

                static partial class C
                {
                    [LoggerMessage(EventId = 0, Level = LogLevel.Information, Message = "Static log level `{argument}`")]
                    static partial void StaticLogLevel(this ILogger logger, int argument);

                    [LoggerMessage(EventId = 1, Message = "Dynamic log level `{argument}`")]
                    static partial void DynamicLogLevel(this ILogger logger, LogLevel level, int argument);

                    static void M(ILogger logger)
                    {
                        logger.StaticLogLevel(sizeof(int));
                        logger.DynamicLogLevel(LogLevel.Debug, sizeof(int));
                    }
                }
                """;

            await VerifyCSharpDiagnosticAsync(source);
        }

        [TestMethod]
        public async Task TypeOfOperationInLog_NoDiagnostic_CS()
        {
            string source = """
                using System;
                using Microsoft.Extensions.Logging;

                class C
                {
                    void M(ILogger logger, EventId eventId, Exception exception, Func<Type, Exception, string> formatter)
                    {
                        logger.Log(LogLevel.Debug, eventId, typeof(int), exception, formatter);
                    }
                }
                """;

            await VerifyCSharpDiagnosticAsync(source);
        }

        [TestMethod]
        public async Task TypeOfOperationInLoggerMessage_NoDiagnostic_CS()
        {
            string source = """
                using System;
                using Microsoft.Extensions.Logging;

                static partial class C
                {
                    [LoggerMessage(EventId = 0, Level = LogLevel.Information, Message = "Static log level `{argument}`")]
                    static partial void StaticLogLevel(this ILogger logger, Type argument);

                    [LoggerMessage(EventId = 1, Message = "Dynamic log level `{argument}`")]
                    static partial void DynamicLogLevel(this ILogger logger, LogLevel level, Type argument);

                    static void M(ILogger logger)
                    {
                        logger.StaticLogLevel(typeof(int));
                        logger.DynamicLogLevel(LogLevel.Debug, typeof(int));
                    }
                }
                """;

            await VerifyCSharpDiagnosticAsync(source);
        }

        [TestMethod]
        public async Task UnaryOperationInLog_NoDiagnostic_CS()
        {
            string source = """
                using System;
                using Microsoft.Extensions.Logging;

                class C
                {
                    void M(ILogger logger, EventId eventId, Exception exception, Func<bool, Exception, string> formatter, bool input)
                    {
                        logger.Log(LogLevel.Debug, eventId, !input, exception, formatter);
                    }
                }
                """;

            await VerifyCSharpDiagnosticAsync(source);
        }

        [TestMethod]
        public async Task UnaryOperationInLoggerMessage_NoDiagnostic_CS()
        {
            string source = """
                using System;
                using Microsoft.Extensions.Logging;

                static partial class C
                {
                    [LoggerMessage(EventId = 0, Level = LogLevel.Information, Message = "Static log level `{argument}`")]
                    static partial void StaticLogLevel(this ILogger logger, bool argument);

                    [LoggerMessage(EventId = 1, Message = "Dynamic log level `{argument}`")]
                    static partial void DynamicLogLevel(this ILogger logger, LogLevel level, bool argument);

                    static void M(ILogger logger, bool input)
                    {
                        logger.StaticLogLevel(!input);
                        logger.DynamicLogLevel(LogLevel.Debug, !input);
                    }
                }
                """;

            await VerifyCSharpDiagnosticAsync(source);
        }

        [TestMethod]
        public async Task InterpolatedStringOperationLiteralInLog_NoDiagnostic_CS()
        {
            string source = """
                using System;
                using Microsoft.Extensions.Logging;

                class C
                {
                    void M(ILogger logger, EventId eventId, Exception exception, Func<string, Exception, string> formatter)
                    {
                        logger.Log(LogLevel.Debug, eventId, $"literal", exception, formatter);

                        logger.Log(LogLevel.Debug, $"literal");
                        logger.Log(LogLevel.Information, eventId, $"literal");
                        logger.Log(LogLevel.Warning, exception, $"literal");
                        logger.Log(LogLevel.Error, eventId, exception, $"literal");
                    }
                }
                """;

            await VerifyCSharpDiagnosticAsync(source);
        }

        [TestMethod]
        [DynamicData(nameof(LogLevels))]
        public async Task InterpolatedStringOperationLiteralInLogNamed_NoDiagnostic_CS(string logLevel)
        {
            string source = $$"""
                using System;
                using Microsoft.Extensions.Logging;

                class C
                {
                    void M(ILogger logger, EventId eventId, Exception exception)
                    {
                        logger.Log{{logLevel}}($"literal");
                        logger.Log{{logLevel}}(eventId, $"literal");
                        logger.Log{{logLevel}}(exception, $"literal");
                        logger.Log{{logLevel}}(eventId, exception, $"literal");
                    }
                }
                """;

            await VerifyCSharpDiagnosticAsync(source);
        }

        [TestMethod]
        public async Task InterpolatedStringOperationLiteralInLoggerMessage_NoDiagnostic_CS()
        {
            string source = """
                using System;
                using Microsoft.Extensions.Logging;

                static partial class C
                {
                    [LoggerMessage(EventId = 0, Level = LogLevel.Information, Message = "Static log level `{argument}`")]
                    static partial void StaticLogLevel(this ILogger logger, string argument);

                    [LoggerMessage(EventId = 1, Message = "Dynamic log level `{argument}`")]
                    static partial void DynamicLogLevel(this ILogger logger, LogLevel level, string argument);

                    static void M(ILogger logger)
                    {
                        logger.StaticLogLevel($"literal");
                        logger.DynamicLogLevel(LogLevel.Debug, $"literal");
                    }
                }
                """;

            await VerifyCSharpDiagnosticAsync(source);
        }

        [TestMethod]
        public async Task InterpolatedStringOperationConstantInLog_NoDiagnostic_CS()
        {
            string source = """
                using System;
                using Microsoft.Extensions.Logging;

                class C
                {
                    void M(ILogger logger, EventId eventId, Exception exception, Func<string, Exception, string> formatter)
                    {
                        const string constant = "constant";

                        logger.Log(LogLevel.Debug, eventId, $"{constant}", exception, formatter);

                        logger.Log(LogLevel.Debug, $"{constant}");
                        logger.Log(LogLevel.Information, eventId, $"{constant}");
                        logger.Log(LogLevel.Warning, exception, $"{constant}");
                        logger.Log(LogLevel.Error, eventId, exception, $"{constant}");
                    }
                }
                """;

            await VerifyCSharpDiagnosticAsync(source);
        }

        [TestMethod]
        [DynamicData(nameof(LogLevels))]
        public async Task InterpolatedStringOperationConstantInLogNamed_NoDiagnostic_CS(string logLevel)
        {
            string source = $$"""
                using System;
                using Microsoft.Extensions.Logging;

                class C
                {
                    void M(ILogger logger, EventId eventId, Exception exception)
                    {
                        const string constant = "constant";

                        logger.Log{{logLevel}}($"{constant}");
                        logger.Log{{logLevel}}(eventId, $"{constant}");
                        logger.Log{{logLevel}}(exception, $"{constant}");
                        logger.Log{{logLevel}}(eventId, exception, $"{constant}");
                    }
                }
                """;

            await VerifyCSharpDiagnosticAsync(source);
        }

        [TestMethod]
        public async Task InterpolatedStringOperationConstantInLoggerMessage_NoDiagnostic_CS()
        {
            string source = """
                using System;
                using Microsoft.Extensions.Logging;

                static partial class C
                {
                    [LoggerMessage(EventId = 0, Level = LogLevel.Information, Message = "Static log level `{argument}`")]
                    static partial void StaticLogLevel(this ILogger logger, string argument);

                    [LoggerMessage(EventId = 1, Message = "Dynamic log level `{argument}`")]
                    static partial void DynamicLogLevel(this ILogger logger, LogLevel level, string argument);

                    static void M(ILogger logger)
                    {
                        const string constant = "constant";

                        logger.StaticLogLevel($"{constant}");
                        logger.DynamicLogLevel(LogLevel.Debug, $"{constant}");
                    }
                }
                """;

            await VerifyCSharpDiagnosticAsync(source);
        }

        [TestMethod]
        public async Task InterpolatedStringOperationNameOfInLog_NoDiagnostic_CS()
        {
            string source = """
                using System;
                using Microsoft.Extensions.Logging;

                class C
                {
                    void M(ILogger logger, EventId eventId, Exception exception, Func<string, Exception, string> formatter)
                    {
                        logger.Log(LogLevel.Debug, eventId, $"logger name: {nameof(logger)}", exception, formatter);

                        logger.Log(LogLevel.Debug, $"logger name: {nameof(logger)}");
                        logger.Log(LogLevel.Information, eventId, $"logger name: {nameof(logger)}");
                        logger.Log(LogLevel.Warning, exception, $"logger name: {nameof(logger)}");
                        logger.Log(LogLevel.Error, eventId, exception, $"logger name: {nameof(logger)}");
                    }
                }
                """;

            await VerifyCSharpDiagnosticAsync(source);
        }

        [TestMethod]
        [DynamicData(nameof(LogLevels))]
        public async Task InterpolatedStringOperationNameOfInLogNamed_NoDiagnostic_CS(string logLevel)
        {
            string source = $$"""
                using System;
                using Microsoft.Extensions.Logging;

                class C
                {
                    void M(ILogger logger, EventId eventId, Exception exception)
                    {
                        logger.Log{{logLevel}}($"logger name: {nameof(logger)}");
                        logger.Log{{logLevel}}(eventId, $"logger name: {nameof(logger)}");
                        logger.Log{{logLevel}}(exception, $"logger name: {nameof(logger)}");
                        logger.Log{{logLevel}}(eventId, exception, $"logger name: {nameof(logger)}");
                    }
                }
                """;

            await VerifyCSharpDiagnosticAsync(source);
        }

        [TestMethod]
        public async Task InterpolatedStringOperationNameOfInLoggerMessage_NoDiagnostic_CS()
        {
            string source = """
                using System;
                using Microsoft.Extensions.Logging;

                static partial class C
                {
                    [LoggerMessage(EventId = 0, Level = LogLevel.Information, Message = "Static log level `{argument}`")]
                    static partial void StaticLogLevel(this ILogger logger, string argument);

                    [LoggerMessage(EventId = 1, Message = "Dynamic log level `{argument}`")]
                    static partial void DynamicLogLevel(this ILogger logger, LogLevel level, string argument);

                    static void M(ILogger logger)
                    {
                        logger.StaticLogLevel($"logger name: {nameof(logger)}");
                        logger.DynamicLogLevel(LogLevel.Debug, $"logger name: {nameof(logger)}");
                    }
                }
                """;

            await VerifyCSharpDiagnosticAsync(source);
        }

        [TestMethod]
        public async Task OtherILoggerMethodCalled_NoDiagnostic_CS()
        {
            string source = """
                using System;
                using Microsoft.Extensions.Logging;

                class C
                {
                    void M(ILogger logger)
                    {
                        logger.BeginScope(ExpensiveMethodCall());
                        logger.BeginScope("Processing calculation result {CalculationResult}", ExpensiveMethodCall());
                    }

                    string ExpensiveMethodCall()
                    {
                        return "very expensive call";
                    }
                }
                """;

            await VerifyCSharpDiagnosticAsync(source);
        }

        // Tests for operations that get flagged.

        [TestMethod]
        public async Task AnonymousObjectCreationOperation_ReportsDiagnostic_CS()
        {
            string source = """
                using System;
                using Microsoft.Extensions.Logging;

                class C
                {
                    void M(ILogger logger, EventId eventId, Exception exception, Func<object, Exception, string> formatter)
                    {
                        logger.Log(LogLevel.Debug, eventId, [|new { Test = "42" }|], exception, formatter);
                    }
                }
                """;

            await VerifyCSharpDiagnosticAsync(source);
        }

        [TestMethod]
        public async Task ArrayCreationOperation_ReportsDiagnostic_CS()
        {
            string source = """
                using System;
                using Microsoft.Extensions.Logging;

                class C
                {
                    void M(ILogger logger, EventId eventId, Exception exception, Func<object, Exception, string> formatter)
                    {
                        logger.Log(LogLevel.Debug, eventId, [|new int[10]|], exception, formatter);
                    }
                }
                """;

            await VerifyCSharpDiagnosticAsync(source);
        }

        [TestMethod]
        public async Task AwaitOperation_ReportsDiagnostic_CS()
        {
            string source = """
                using System;
                using System.Threading.Tasks;
                using Microsoft.Extensions.Logging;

                class C
                {
                    async void M(ILogger logger, EventId eventId, Exception exception, Func<object, Exception, string> formatter, Task<string> task)
                    {
                        logger.Log(LogLevel.Debug, eventId, [|await task|], exception, formatter);
                    }
                }
                """;

            await VerifyCSharpDiagnosticAsync(source);
        }

        [TestMethod]
        public async Task CollectionExpressionOperation_ReportsDiagnostic_CS()
        {
            string source = """
                using System;
                using Microsoft.Extensions.Logging;

                class C
                {
                    void M(ILogger logger, EventId eventId, Exception exception, Func<int[], Exception, string> formatter)
                    {
                        logger.Log(LogLevel.Debug, eventId, [|[4, 2]|], exception, formatter);
                    }
                }
                """;

            await VerifyCSharpDiagnosticAsync(source, CodeAnalysis.CSharp.LanguageVersion.CSharp12);
        }

        [TestMethod]
        public async Task InterpolatedStringOperation_ReportsDiagnostic_CS()
        {
            string source = """
                using System;
                using Microsoft.Extensions.Logging;

                class C
                {
                    void M(ILogger logger, EventId eventId, Exception exception, Func<string, Exception, string> formatter, int input)
                    {
                        logger.Log(LogLevel.Debug, eventId, [|$"{input}"|], exception, formatter);
                    }
                }
                """;

            await VerifyCSharpDiagnosticAsync(source);
        }

        [TestMethod]
        public async Task InvocationOperation_ReportsDiagnostic_CS()
        {
            string source = """
                using System;
                using Microsoft.Extensions.Logging;

                class C
                {
                    void M(ILogger logger, EventId eventId, Exception exception, Func<string, Exception, string> formatter)
                    {
                        logger.Log(LogLevel.Debug, eventId, [|exception.ToString()|], exception, formatter);
                    }
                }
                """;

            await VerifyCSharpDiagnosticAsync(source);
        }

        [TestMethod]
        public async Task ObjectCreationOperationReferenceType_ReportsDiagnostic_CS()
        {
            string source = """
                using System;
                using Microsoft.Extensions.Logging;

                class C
                {
                    void M(ILogger logger, EventId eventId, Exception exception, Func<Exception, Exception, string> formatter)
                    {
                        logger.Log(LogLevel.Debug, eventId, [|new Exception()|], exception, formatter);
                    }
                }
                """;

            await VerifyCSharpDiagnosticAsync(source);
        }

        [TestMethod]
        public async Task WithOperation_ReportsDiagnostic_CS()
        {
            string source = """
                using System;
                using Microsoft.Extensions.Logging;

                class C
                {
                    record Point(int X, int Y);

                    void M(ILogger logger, EventId eventId, Exception exception, Func<Point, Exception, string> formatter, Point input)
                    {
                        logger.Log(LogLevel.Debug, eventId, [|input with { Y = 42 }|], exception, formatter);
                    }
                }
                """;

            await VerifyCSharpDiagnosticAsync(source);
        }

        // Tests for work done in other operations.

        [TestMethod]
        public async Task WorkInIndexerInstance_ReportsDiagnostic_CS()
        {
            string source = """
                using System;
                using System.Collections.Generic;
                using Microsoft.Extensions.Logging;

                class C
                {
                    void M(ILogger logger, EventId eventId, Exception exception, Func<object, Exception, string> formatter)
                    {
                        logger.Log(LogLevel.Debug, eventId, [|ExpensiveMethodCall()[LogLevel.Debug]|], exception, formatter);
                    }

                    Dictionary<LogLevel, string> ExpensiveMethodCall()
                    {
                        return default;
                    }
                }
                """;

            await VerifyCSharpDiagnosticAsync(source);
        }

        [TestMethod]
        public async Task WorkInIndexerArgument_ReportsDiagnostic_CS()
        {
            string source = """
                using System;
                using System.Collections.Generic;
                using Microsoft.Extensions.Logging;

                class C
                {
                    private Dictionary<LogLevel, string> _messages;

                    void M(ILogger logger, EventId eventId, Exception exception, Func<object, Exception, string> formatter)
                    {
                        logger.Log(LogLevel.Debug, eventId, [|_messages[ExpensiveMethodCall()]|], exception, formatter);
                    }

                    LogLevel ExpensiveMethodCall()
                    {
                        return LogLevel.Debug;
                    }
                }
                """;

            await VerifyCSharpDiagnosticAsync(source);
        }

        [TestMethod]
        public async Task WorkInConditionalAccess_ReportsDiagnostic_CS()
        {
            string source = """
                #nullable enable

                using System;
                using Microsoft.Extensions.Logging;

                class C
                {
                    void M(ILogger logger, EventId eventId, Exception? exception, Func<string?, Exception?, string> formatter)
                    {
                        logger.Log(LogLevel.Debug, eventId, [|exception?.ToString()|], exception, formatter);
                    }
                }
                """;

            await VerifyCSharpDiagnosticAsync(source);
        }

        [TestMethod]
        public async Task WorkInFieldInstance_ReportsDiagnostic_CS()
        {
            string source = """
                using System;
                using Microsoft.Extensions.Logging;

                class C
                {
                    private int _field;

                    void M(ILogger logger, EventId eventId, Exception exception, Func<int, Exception, string> formatter)
                    {
                        logger.Log(LogLevel.Debug, eventId, [|ExpensiveMethodCall()._field|], exception, formatter);
                    }

                    C ExpensiveMethodCall()
                    {
                        return new C();
                    }
                }
                """;

            await VerifyCSharpDiagnosticAsync(source);
        }

        [TestMethod]
        public async Task WorkInPropertyInstance_ReportsDiagnostic_CS()
        {
            string source = """
                using System;
                using Microsoft.Extensions.Logging;

                class C
                {
                    void M(ILogger logger, EventId eventId, Exception exception, Func<int, Exception, string> formatter)
                    {
                        logger.Log(LogLevel.Debug, eventId, [|ExpensiveMethodCall().Length|], exception, formatter);
                    }

                    string ExpensiveMethodCall()
                    {
                        return "very expensive call";
                    }
                }
                """;

            await VerifyCSharpDiagnosticAsync(source);
        }

        [TestMethod]
        public async Task WorkInArrayReference_ReportsDiagnostic_CS()
        {
            string source = """
                using System;
                using Microsoft.Extensions.Logging;

                class C
                {
                    void M(ILogger logger, EventId eventId, Exception exception, Func<int, Exception, string> formatter, int[] input)
                    {
                        logger.Log(LogLevel.Debug, eventId, [|input[ExpensiveMethodCall()]|], exception, formatter);
                    }

                    int ExpensiveMethodCall()
                    {
                        return 0;
                    }
                }
                """;

            await VerifyCSharpDiagnosticAsync(source);
        }

        [TestMethod]
        public async Task WorkInUnaryOperand_ReportsDiagnostic_CS()
        {
            string source = """
                using System;
                using Microsoft.Extensions.Logging;

                class C
                {
                    void M(ILogger logger, EventId eventId, Exception exception, Func<bool, Exception, string> formatter)
                    {
                        logger.Log(LogLevel.Debug, eventId, [|!ExpensiveMethodCall()|], exception, formatter);
                    }

                    bool ExpensiveMethodCall()
                    {
                        return true;
                    }
                }
                """;

            await VerifyCSharpDiagnosticAsync(source);
        }

        [TestMethod]
        public async Task WorkInBinaryOperand_ReportsDiagnostic_CS()
        {
            string source = """
                using System;
                using Microsoft.Extensions.Logging;

                class C
                {
                    void M(ILogger logger, EventId eventId, Exception exception, Func<int, Exception, string> formatter)
                    {
                        logger.Log(LogLevel.Debug, eventId, [|ExpensiveMethodCall() + ExpensiveMethodCall()|], exception, formatter);
                    }

                    int ExpensiveMethodCall()
                    {
                        return 0;
                    }
                }
                """;

            await VerifyCSharpDiagnosticAsync(source);
        }

        [TestMethod]
        public async Task WorkInCoalesceOperationValue_ReportsDiagnostic_CS()
        {
            string source = """
                #nullable enable
                
                using System;
                using Microsoft.Extensions.Logging;
                
                class C
                {
                    void M(ILogger logger, EventId eventId, Exception? exception, Func<object, Exception?, string> formatter)
                    {
                        logger.Log(LogLevel.Debug, eventId, [|ExpensiveMethodCall() ?? 0|], exception, formatter);
                    }

                    int? ExpensiveMethodCall()
                    {
                        return 0;
                    }
                }
                """;

            await VerifyCSharpDiagnosticAsync(source);
        }

        [TestMethod]
        public async Task WorkInCoalesceOperationWhenNull_ReportsDiagnostic_CS()
        {
            string source = """
                #nullable enable
                
                using System;
                using Microsoft.Extensions.Logging;
                
                class C
                {
                    void M(ILogger logger, EventId eventId, Exception? exception, Func<object, Exception?, string> formatter)
                    {
                        logger.Log(LogLevel.Debug, eventId, [|exception ?? new Exception()|], exception, formatter);
                    }
                }
                """;

            await VerifyCSharpDiagnosticAsync(source);
        }

        // Tests when log call is guarded.

        [TestMethod]
        public async Task GuardedWorkInLog_NoDiagnostic_CS()
        {
            string source = """
                using System;
                using Microsoft.Extensions.Logging;

                class C
                {
                    void M(ILogger logger, EventId eventId, Exception exception, Func<string, Exception, string> formatter)
                    {
                        if (logger.IsEnabled(LogLevel.Trace))
                            logger.Log(LogLevel.Trace, eventId, ExpensiveMethodCall(), exception, formatter);

                        if (logger.IsEnabled(LogLevel.Debug))
                            logger.Log(LogLevel.Debug, ExpensiveMethodCall());
                
                        if (logger.IsEnabled(LogLevel.Information))
                            logger.Log(LogLevel.Information, eventId, ExpensiveMethodCall());
                
                        if (logger.IsEnabled(LogLevel.Warning))
                            logger.Log(LogLevel.Warning, exception, ExpensiveMethodCall());
                
                        if (logger.IsEnabled(LogLevel.Error))
                            logger.Log(LogLevel.Error, eventId, exception, ExpensiveMethodCall());
                    }

                    string ExpensiveMethodCall()
                    {
                        return "very expensive call";
                    }
                }
                """;

            await VerifyCSharpDiagnosticAsync(source);
        }

        [TestMethod]
        public async Task GuardedWorkInLogConditionalAccess_NoDiagnostic_CS()
        {
            string source = """
                #nullable enable
                
                using System;
                using Microsoft.Extensions.Logging;
                
                class C
                {
                    void M(ILogger? logger, EventId eventId, Exception? exception, Func<object, Exception?, string> formatter)
                    {
                        if (logger?.IsEnabled(LogLevel.Debug) ?? false)
                            logger?.Log(LogLevel.Debug, eventId, new Exception(), exception, formatter);
                    }
                }
                """;

            await VerifyCSharpDiagnosticAsync(source);
        }

        [TestMethod]
        public async Task GuardedWorkInLogWithDynamicLogLevel_NoDiagnostic_CS()
        {
            string source = """
                using System;
                using Microsoft.Extensions.Logging;

                class C
                {
                    void M(ILogger logger, EventId eventId, Exception exception, Func<string, Exception, string> formatter, LogLevel level)
                    {
                        if (logger.IsEnabled(level))
                            logger.Log(level, eventId, ExpensiveMethodCall(), exception, formatter);

                        if (logger.IsEnabled(level))
                            logger.Log(level, ExpensiveMethodCall());
                
                        if (logger.IsEnabled(level))
                            logger.Log(level, eventId, ExpensiveMethodCall());
                
                        if (logger.IsEnabled(level))
                            logger.Log(level, exception, ExpensiveMethodCall());
                
                        if (logger.IsEnabled(level))
                            logger.Log(level, eventId, exception, ExpensiveMethodCall());
                    }

                    string ExpensiveMethodCall()
                    {
                        return "very expensive call";
                    }
                }
                """;

            await VerifyCSharpDiagnosticAsync(source);
        }

        [TestMethod]
        [DynamicData(nameof(LogLevels))]
        public async Task GuardedWorkInLogNamed_NoDiagnostic_CS(string logLevel)
        {
            string source = $$"""
                using System;
                using Microsoft.Extensions.Logging;

                class C
                {
                    void M(ILogger logger, EventId eventId, Exception exception)
                    {
                        if (logger.IsEnabled(LogLevel.{{logLevel}}))
                            logger.Log{{logLevel}}(ExpensiveMethodCall());
                        
                        if (logger.IsEnabled(LogLevel.{{logLevel}}))
                            logger.Log{{logLevel}}(eventId, ExpensiveMethodCall());

                        if (logger.IsEnabled(LogLevel.{{logLevel}}))
                            logger.Log{{logLevel}}(exception, ExpensiveMethodCall());

                        if (logger.IsEnabled(LogLevel.{{logLevel}}))
                            logger.Log{{logLevel}}(eventId, exception, ExpensiveMethodCall());
                    }

                    string ExpensiveMethodCall()
                    {
                        return "very expensive call";
                    }
                }
                """;

            await VerifyCSharpDiagnosticAsync(source);
        }

        [TestMethod]
        [DynamicData(nameof(LogLevels))]
        public async Task GuardedWorkInLoggerMessage_NoDiagnostic_CS(string logLevel)
        {
            string source = $$"""
                using System;
                using Microsoft.Extensions.Logging;

                static partial class C
                {
                    [LoggerMessage(EventId = 0, Level = LogLevel.{{logLevel}}, Message = "Static log level `{argument}`")]
                    static partial void StaticLogLevel(this ILogger logger, string argument);

                    [LoggerMessage(EventId = 1, Message = "Dynamic log level `{argument}`")]
                    static partial void DynamicLogLevel(this ILogger logger, LogLevel level, string argument);

                    static void M(ILogger logger)
                    {
                        if (logger.IsEnabled(LogLevel.{{logLevel}}))
                        {
                            logger.StaticLogLevel(ExpensiveMethodCall());
                        }

                        if (logger.IsEnabled(LogLevel.{{logLevel}}))
                        {
                            logger.DynamicLogLevel(LogLevel.{{logLevel}}, ExpensiveMethodCall());
                        }
                    }

                    static string ExpensiveMethodCall()
                    {
                        return "very expensive call";
                    }
                }
                """;

            await VerifyCSharpDiagnosticAsync(source);
        }

        [TestMethod]
        [DynamicData(nameof(LogLevels))]
        public async Task NestedGuardedWorkInLog_NoDiagnostic_CS(string logLevel)
        {
            string source = $$"""
                using System;
                using Microsoft.Extensions.Logging;

                class C
                {
                    void M(ILogger logger, EventId eventId, Exception exception, Func<string, Exception, string> formatter)
                    {
                        if (logger.IsEnabled(LogLevel.{{logLevel}}))
                        {
                            if (exception is not null)
                            {
                                logger.Log(LogLevel.{{logLevel}}, eventId, ExpensiveMethodCall(), exception, formatter);
                                logger.Log(LogLevel.{{logLevel}}, ExpensiveMethodCall());
                                logger.Log(LogLevel.{{logLevel}}, eventId, ExpensiveMethodCall());
                                logger.Log(LogLevel.{{logLevel}}, exception, ExpensiveMethodCall());
                                logger.Log(LogLevel.{{logLevel}}, eventId, exception, ExpensiveMethodCall());
                            }
                        }
                    }

                    string ExpensiveMethodCall()
                    {
                        return "very expensive call";
                    }
                }
                """;

            await VerifyCSharpDiagnosticAsync(source);
        }

        [TestMethod]
        public async Task NestedGuardedWorkInLogWithDynamicLogLevel_NoDiagnostic_CS()
        {
            string source = """
                using System;
                using Microsoft.Extensions.Logging;

                class C
                {
                    void M(ILogger logger, EventId eventId, Exception exception, Func<string, Exception, string> formatter, LogLevel level)
                    {
                        if (logger.IsEnabled(level))
                        {
                            if (exception is not null)
                            {
                                logger.Log(level, eventId, ExpensiveMethodCall(), exception, formatter);
                                logger.Log(level, ExpensiveMethodCall());
                                logger.Log(level, eventId, ExpensiveMethodCall());
                                logger.Log(level, exception, ExpensiveMethodCall());
                                logger.Log(level, eventId, exception, ExpensiveMethodCall());
                            }
                        }
                    }

                    string ExpensiveMethodCall()
                    {
                        return "very expensive call";
                    }
                }
                """;

            await VerifyCSharpDiagnosticAsync(source);
        }

        [TestMethod]
        [DynamicData(nameof(LogLevels))]
        public async Task NestedGuardedWorkInLogNamed_NoDiagnostic_CS(string logLevel)
        {
            string source = $$"""
                using System;
                using Microsoft.Extensions.Logging;

                class C
                {
                    void M(ILogger logger, EventId eventId, Exception exception)
                    {
                        if (logger.IsEnabled(LogLevel.{{logLevel}}))
                            if (exception is not null)
                                logger.Log{{logLevel}}(ExpensiveMethodCall());
                        
                        if (logger.IsEnabled(LogLevel.{{logLevel}}))
                            if (exception is not null)
                                logger.Log{{logLevel}}(eventId, ExpensiveMethodCall());

                        if (logger.IsEnabled(LogLevel.{{logLevel}}))
                            if (exception is not null)
                                logger.Log{{logLevel}}(exception, ExpensiveMethodCall());

                        if (logger.IsEnabled(LogLevel.{{logLevel}}))
                            if (exception is not null)
                                logger.Log{{logLevel}}(eventId, exception, ExpensiveMethodCall());
                    }

                    string ExpensiveMethodCall()
                    {
                        return "very expensive call";
                    }
                }
                """;

            await VerifyCSharpDiagnosticAsync(source);
        }

        [TestMethod]
        [DynamicData(nameof(LogLevels))]
        public async Task NestedGuardedWorkInLoggerMessage_NoDiagnostic_CS(string logLevel)
        {
            string source = $$"""
                using System;
                using Microsoft.Extensions.Logging;

                static partial class C
                {
                    static bool IsExpensiveComputationEnabled { get; set; }

                    [LoggerMessage(EventId = 0, Level = LogLevel.{{logLevel}}, Message = "Static log level `{argument}`")]
                    static partial void StaticLogLevel(this ILogger logger, string argument);

                    [LoggerMessage(EventId = 1, Message = "Dynamic log level `{argument}`")]
                    static partial void DynamicLogLevel(this ILogger logger, LogLevel level, string argument);

                    static void M(ILogger logger)
                    {
                        if (logger.IsEnabled(LogLevel.{{logLevel}}))
                        {
                            if (IsExpensiveComputationEnabled)
                            {
                                logger.StaticLogLevel(ExpensiveMethodCall());
                            }
                        }

                        if (logger.IsEnabled(LogLevel.{{logLevel}}))
                        {
                            if (IsExpensiveComputationEnabled)
                            {
                                logger.DynamicLogLevel(LogLevel.{{logLevel}}, ExpensiveMethodCall());
                            }
                        }
                    }

                    static string ExpensiveMethodCall()
                    {
                        return "very expensive call";
                    }
                }
                """;

            await VerifyCSharpDiagnosticAsync(source);
        }

        [TestMethod]
        [DynamicData(nameof(LogLevels))]
        public async Task GuardedWorkWithReturnInLog_NoDiagnostic_CS(string logLevel)
        {
            string source = $$"""
                using System;
                using Microsoft.Extensions.Logging;

                class C
                {
                    void M(ILogger logger, EventId eventId, Exception exception, Func<string, Exception, string> formatter)
                    {
                        if (!logger.IsEnabled(LogLevel.{{logLevel}}))
                            return;

                        logger.Log(LogLevel.{{logLevel}}, eventId, ExpensiveMethodCall(), exception, formatter);
                        logger.Log(LogLevel.{{logLevel}}, ExpensiveMethodCall());
                        logger.Log(LogLevel.{{logLevel}}, eventId, ExpensiveMethodCall());
                        logger.Log(LogLevel.{{logLevel}}, exception, ExpensiveMethodCall());
                        logger.Log(LogLevel.{{logLevel}}, eventId, exception, ExpensiveMethodCall());
                    }

                    string ExpensiveMethodCall()
                    {
                        return "very expensive call";
                    }
                }
                """;

            await VerifyCSharpDiagnosticAsync(source);
        }

        [TestMethod]
        public async Task GuardedWorkWithReturnInLogWithDynamicLogLevel_NoDiagnostic_CS()
        {
            string source = """
                using System;
                using Microsoft.Extensions.Logging;

                class C
                {
                    void M(ILogger logger, EventId eventId, Exception exception, Func<string, Exception, string> formatter, LogLevel level)
                    {
                        if (!logger.IsEnabled(level))
                            return;

                        logger.Log(level, eventId, ExpensiveMethodCall(), exception, formatter);
                        logger.Log(level, ExpensiveMethodCall());
                        logger.Log(level, eventId, ExpensiveMethodCall());
                        logger.Log(level, exception, ExpensiveMethodCall());
                        logger.Log(level, eventId, exception, ExpensiveMethodCall());
                    }

                    string ExpensiveMethodCall()
                    {
                        return "very expensive call";
                    }
                }
                """;

            await VerifyCSharpDiagnosticAsync(source);
        }

        [TestMethod]
        [DynamicData(nameof(LogLevels))]
        public async Task GuardedWorkWithReturnInLogNamed_NoDiagnostic_CS(string logLevel)
        {
            string source = $$"""
                using System;
                using Microsoft.Extensions.Logging;

                class C
                {
                    void M(ILogger logger, EventId eventId, Exception exception)
                    {
                        if (!logger.IsEnabled(LogLevel.{{logLevel}}))
                            return;

                        logger.Log{{logLevel}}(ExpensiveMethodCall());
                        logger.Log{{logLevel}}(eventId, ExpensiveMethodCall());
                        logger.Log{{logLevel}}(exception, ExpensiveMethodCall());
                        logger.Log{{logLevel}}(eventId, exception, ExpensiveMethodCall());
                    }

                    string ExpensiveMethodCall()
                    {
                        return "very expensive call";
                    }
                }
                """;

            await VerifyCSharpDiagnosticAsync(source);
        }

        [TestMethod]
        [DynamicData(nameof(LogLevels))]
        public async Task GuardedWorkWithReturnInLoggerMessage_NoDiagnostic_CS(string logLevel)
        {
            string source = $$"""
                using System;
                using Microsoft.Extensions.Logging;

                static partial class C
                {
                    [LoggerMessage(EventId = 0, Level = LogLevel.{{logLevel}}, Message = "Static log level `{argument}`")]
                    static partial void StaticLogLevel(this ILogger logger, string argument);

                    [LoggerMessage(EventId = 1, Message = "Dynamic log level `{argument}`")]
                    static partial void DynamicLogLevel(this ILogger logger, LogLevel level, string argument);

                    static void M(ILogger logger)
                    {
                        if (!logger.IsEnabled(LogLevel.{{logLevel}}))
                            return;

                        logger.StaticLogLevel(ExpensiveMethodCall());
                        logger.DynamicLogLevel(LogLevel.{{logLevel}}, ExpensiveMethodCall());
                    }

                    static string ExpensiveMethodCall()
                    {
                        return "very expensive call";
                    }
                }
                """;

            await VerifyCSharpDiagnosticAsync(source);
        }

        [TestMethod]
        [DynamicData(nameof(LogLevels))]
        public async Task NestedGuardedWorkWithReturnInLog_NoDiagnostic_CS(string logLevel)
        {
            string source = $$"""
                using System;
                using Microsoft.Extensions.Logging;

                class C
                {
                    void M(ILogger logger, EventId eventId, Exception exception, Func<string, Exception, string> formatter)
                    {
                        if (!logger.IsEnabled(LogLevel.{{logLevel}}))
                            return;

                        if (exception is not null)
                        {
                            logger.Log(LogLevel.{{logLevel}}, eventId, ExpensiveMethodCall(), exception, formatter);
                            logger.Log(LogLevel.{{logLevel}}, ExpensiveMethodCall());
                            logger.Log(LogLevel.{{logLevel}}, eventId, ExpensiveMethodCall());
                            logger.Log(LogLevel.{{logLevel}}, exception, ExpensiveMethodCall());
                            logger.Log(LogLevel.{{logLevel}}, eventId, exception, ExpensiveMethodCall());
                        }
                    }

                    string ExpensiveMethodCall()
                    {
                        return "very expensive call";
                    }
                }
                """;

            await VerifyCSharpDiagnosticAsync(source);
        }

        [TestMethod]
        public async Task NestedGuardedWorkWithReturnInLogWithDynamicLogLevel_NoDiagnostic_CS()
        {
            string source = """
                using System;
                using Microsoft.Extensions.Logging;

                class C
                {
                    void M(ILogger logger, EventId eventId, Exception exception, Func<string, Exception, string> formatter, LogLevel level)
                    {
                        if (!logger.IsEnabled(level))
                            return;

                        if (exception is not null)
                        {
                            logger.Log(level, eventId, ExpensiveMethodCall(), exception, formatter);
                            logger.Log(level, ExpensiveMethodCall());
                            logger.Log(level, eventId, ExpensiveMethodCall());
                            logger.Log(level, exception, ExpensiveMethodCall());
                            logger.Log(level, eventId, exception, ExpensiveMethodCall());
                        }
                    }

                    string ExpensiveMethodCall()
                    {
                        return "very expensive call";
                    }
                }
                """;

            await VerifyCSharpDiagnosticAsync(source);
        }

        [TestMethod]
        [DynamicData(nameof(LogLevels))]
        public async Task NestedGuardedWorkWithReturnInLogNamed_NoDiagnostic_CS(string logLevel)
        {
            string source = $$"""
                using System;
                using Microsoft.Extensions.Logging;

                class C
                {
                    void M(ILogger logger, EventId eventId, Exception exception)
                    {
                        if (!logger.IsEnabled(LogLevel.{{logLevel}}))
                            return;

                        if (exception is not null)
                        {
                            logger.Log{{logLevel}}(ExpensiveMethodCall());
                            logger.Log{{logLevel}}(eventId, ExpensiveMethodCall());
                            logger.Log{{logLevel}}(exception, ExpensiveMethodCall());
                            logger.Log{{logLevel}}(eventId, exception, ExpensiveMethodCall());
                        }
                    }

                    string ExpensiveMethodCall()
                    {
                        return "very expensive call";
                    }
                }
                """;

            await VerifyCSharpDiagnosticAsync(source);
        }

        [TestMethod]
        [DynamicData(nameof(LogLevels))]
        public async Task NestedGuardedWorkWithReturnInLoggerMessage_NoDiagnostic_CS(string logLevel)
        {
            string source = $$"""
                using System;
                using Microsoft.Extensions.Logging;

                static partial class C
                {
                    static bool IsExpensiveComputationEnabled { get; set; }

                    [LoggerMessage(EventId = 0, Level = LogLevel.{{logLevel}}, Message = "Static log level `{argument}`")]
                    static partial void StaticLogLevel(this ILogger logger, string argument);

                    [LoggerMessage(EventId = 1, Message = "Dynamic log level `{argument}`")]
                    static partial void DynamicLogLevel(this ILogger logger, LogLevel level, string argument);

                    static void M(ILogger logger)
                    {
                        if (!logger.IsEnabled(LogLevel.{{logLevel}}))
                            return;

                        if (IsExpensiveComputationEnabled)
                        {
                            logger.StaticLogLevel(ExpensiveMethodCall());
                            logger.DynamicLogLevel(LogLevel.{{logLevel}}, ExpensiveMethodCall());
                        }
                    }

                    static string ExpensiveMethodCall()
                    {
                        return "very expensive call";
                    }
                }
                """;

            await VerifyCSharpDiagnosticAsync(source);
        }

        [TestMethod]
        public async Task CustomLoggerGuardedWorkInLog_NoDiagnostic_CS()
        {
            string source = """
                using System;
                using Microsoft.Extensions.Logging;

                class CustomLogger : ILogger
                {
                    public IDisposable BeginScope<TState>(TState state) { return default; }
                    public bool IsEnabled(LogLevel logLevel) { return true; }
                    public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception exception, Func<TState, Exception, string> formatter) { }
                }

                class C
                {
                    void M(CustomLogger logger, EventId eventId, Exception exception, Func<string, Exception, string> formatter)
                    {
                        if (logger.IsEnabled(LogLevel.Trace))
                            logger.Log(LogLevel.Trace, eventId, ExpensiveMethodCall(), exception, formatter);

                        if (logger.IsEnabled(LogLevel.Debug))
                            logger.Log(LogLevel.Debug, ExpensiveMethodCall());
                
                        if (logger.IsEnabled(LogLevel.Information))
                            logger.Log(LogLevel.Information, eventId, ExpensiveMethodCall());
                
                        if (logger.IsEnabled(LogLevel.Warning))
                            logger.Log(LogLevel.Warning, exception, ExpensiveMethodCall());
                
                        if (logger.IsEnabled(LogLevel.Error))
                            logger.Log(LogLevel.Error, eventId, exception, ExpensiveMethodCall());
                    }

                    string ExpensiveMethodCall()
                    {
                        return "very expensive call";
                    }
                }
                """;

            await VerifyCSharpDiagnosticAsync(source);
        }

        [TestMethod]
        public async Task CustomLoggerGuardedWorkInLogWithDynamicLogLevel_NoDiagnostic_CS()
        {
            string source = """
                using System;
                using Microsoft.Extensions.Logging;

                class CustomLogger : ILogger
                {
                    public IDisposable BeginScope<TState>(TState state) { return default; }
                    public bool IsEnabled(LogLevel logLevel) { return true; }
                    public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception exception, Func<TState, Exception, string> formatter) { }
                }

                class C
                {
                    void M(CustomLogger logger, EventId eventId, Exception exception, Func<string, Exception, string> formatter, LogLevel level)
                    {
                        if (logger.IsEnabled(level))
                            logger.Log(level, eventId, ExpensiveMethodCall(), exception, formatter);

                        if (logger.IsEnabled(level))
                            logger.Log(level, ExpensiveMethodCall());
                
                        if (logger.IsEnabled(level))
                            logger.Log(level, eventId, ExpensiveMethodCall());
                
                        if (logger.IsEnabled(level))
                            logger.Log(level, exception, ExpensiveMethodCall());
                
                        if (logger.IsEnabled(level))
                            logger.Log(level, eventId, exception, ExpensiveMethodCall());
                    }

                    string ExpensiveMethodCall()
                    {
                        return "very expensive call";
                    }
                }
                """;

            await VerifyCSharpDiagnosticAsync(source);
        }

        [TestMethod]
        [DynamicData(nameof(LogLevels))]
        public async Task CustomLoggerGuardedWorkInLogNamed_NoDiagnostic_CS(string logLevel)
        {
            string source = $$"""
                using System;
                using Microsoft.Extensions.Logging;

                class CustomLogger : ILogger
                {
                    public IDisposable BeginScope<TState>(TState state) { return default; }
                    public bool IsEnabled(LogLevel logLevel) { return true; }
                    public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception exception, Func<TState, Exception, string> formatter) { }
                }

                class C
                {
                    void M(CustomLogger logger, EventId eventId, Exception exception)
                    {
                        if (logger.IsEnabled(LogLevel.{{logLevel}}))
                            logger.Log{{logLevel}}(ExpensiveMethodCall());
                        
                        if (logger.IsEnabled(LogLevel.{{logLevel}}))
                            logger.Log{{logLevel}}(eventId, ExpensiveMethodCall());

                        if (logger.IsEnabled(LogLevel.{{logLevel}}))
                            logger.Log{{logLevel}}(exception, ExpensiveMethodCall());

                        if (logger.IsEnabled(LogLevel.{{logLevel}}))
                            logger.Log{{logLevel}}(eventId, exception, ExpensiveMethodCall());
                    }

                    string ExpensiveMethodCall()
                    {
                        return "very expensive call";
                    }
                }
                """;

            await VerifyCSharpDiagnosticAsync(source);
        }

        [TestMethod]
        [DynamicData(nameof(LogLevels))]
        public async Task CustomLoggerGuardedWorkInLoggerMessage_NoDiagnostic_CS(string logLevel)
        {
            string source = $$"""
                using System;
                using Microsoft.Extensions.Logging;

                class CustomLogger : ILogger
                {
                    public IDisposable BeginScope<TState>(TState state) { return default; }
                    public bool IsEnabled(LogLevel logLevel) { return true; }
                    public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception exception, Func<TState, Exception, string> formatter) { }
                }

                static partial class C
                {
                    [LoggerMessage(EventId = 0, Level = LogLevel.{{logLevel}}, Message = "Static log level `{argument}`")]
                    static partial void StaticLogLevel(this ILogger logger, string argument);

                    [LoggerMessage(EventId = 1, Message = "Dynamic log level `{argument}`")]
                    static partial void DynamicLogLevel(this ILogger logger, LogLevel level, string argument);

                    static void M(CustomLogger logger)
                    {
                        if (logger.IsEnabled(LogLevel.{{logLevel}}))
                        {
                            logger.StaticLogLevel(ExpensiveMethodCall());
                        }

                        if (logger.IsEnabled(LogLevel.{{logLevel}}))
                        {
                            logger.DynamicLogLevel(LogLevel.{{logLevel}}, ExpensiveMethodCall());
                        }
                    }

                    static string ExpensiveMethodCall()
                    {
                        return "very expensive call";
                    }
                }
                """;

            await VerifyCSharpDiagnosticAsync(source);
        }

        [TestMethod]
        public async Task WrongLogLevelGuardedWorkInLog_ReportsDiagnostic_CS()
        {
            string source = """
                using System;
                using Microsoft.Extensions.Logging;

                class C
                {
                    void M(ILogger logger, EventId eventId, Exception exception, Func<string, Exception, string> formatter)
                    {
                        if (logger.IsEnabled(LogLevel.Critical))
                            logger.Log(LogLevel.Trace, eventId, [|ExpensiveMethodCall()|], exception, formatter);
                
                        if (logger.IsEnabled(LogLevel.Critical))
                            logger.Log(LogLevel.Debug, [|ExpensiveMethodCall()|]);
                
                        if (logger.IsEnabled(LogLevel.Critical))
                            logger.Log(LogLevel.Information, eventId, [|ExpensiveMethodCall()|]);
                
                        if (logger.IsEnabled(LogLevel.Critical))
                            logger.Log(LogLevel.Warning, exception, ExpensiveMethodCall());
                
                        if (logger.IsEnabled(LogLevel.Critical))
                            logger.Log(LogLevel.Error, eventId, exception, ExpensiveMethodCall());
                    }

                    string ExpensiveMethodCall()
                    {
                        return "very expensive call";
                    }
                }
                """;

            await VerifyCSharpDiagnosticAsync(source);
        }

        [TestMethod]
        public async Task WrongLogLevelGuardedWorkInLogNamed_ReportsDiagnostic_CS()
        {
            string source = """
                using System;
                using Microsoft.Extensions.Logging;

                class C
                {
                    void M(ILogger logger, EventId eventId, Exception exception)
                    {
                        if (logger.IsEnabled(LogLevel.None))
                            logger.LogInformation([|ExpensiveMethodCall()|]);
                        
                        if (logger.IsEnabled(LogLevel.None))
                            logger.LogInformation(eventId, [|ExpensiveMethodCall()|]);

                        if (logger.IsEnabled(LogLevel.None))
                            logger.LogInformation(exception, [|ExpensiveMethodCall()|]);

                        if (logger.IsEnabled(LogLevel.None))
                            logger.LogInformation(eventId, exception, [|ExpensiveMethodCall()|]);
                    }

                    string ExpensiveMethodCall()
                    {
                        return "very expensive call";
                    }
                }
                """;

            await VerifyCSharpDiagnosticAsync(source);
        }

        [TestMethod]
        public async Task WrongLogLevelGuardedWorkInLoggerMessage_ReportsDiagnostic_CS()
        {
            string source = """
                using System;
                using Microsoft.Extensions.Logging;

                static partial class C
                {
                    [LoggerMessage(EventId = 0, Level = LogLevel.Information, Message = "Static log level `{argument}`")]
                    static partial void StaticLogLevel(this ILogger logger, string argument);

                    [LoggerMessage(EventId = 1, Message = "Dynamic log level `{argument}`")]
                    static partial void DynamicLogLevel(this ILogger logger, LogLevel level, string argument);

                    static void M(ILogger logger)
                    {
                        if (logger.IsEnabled(LogLevel.None))
                        {
                            logger.StaticLogLevel([|ExpensiveMethodCall()|]);
                        }

                        if (logger.IsEnabled(LogLevel.None))
                        {
                            logger.DynamicLogLevel(LogLevel.Information, [|ExpensiveMethodCall()|]);
                        }
                    }

                    static string ExpensiveMethodCall()
                    {
                        return "very expensive call";
                    }
                }
                """;

            await VerifyCSharpDiagnosticAsync(source);
        }

        [TestMethod]
        public async Task WrongDynamicLogLevelGuardedWorkInLog_ReportsDiagnostic_CS()
        {
            string source = """
                using System;
                using Microsoft.Extensions.Logging;

                class C
                {
                    void M(ILogger logger, EventId eventId, Exception exception, Func<string, Exception, string> formatter, LogLevel level)
                    {
                        if (logger.IsEnabled(level))
                            logger.Log(LogLevel.Trace, eventId, [|ExpensiveMethodCall()|], exception, formatter);
                
                        if (logger.IsEnabled(level))
                            logger.Log(LogLevel.Debug, [|ExpensiveMethodCall()|]);
                
                        if (logger.IsEnabled(level))
                            logger.Log(LogLevel.Information, eventId, [|ExpensiveMethodCall()|]);
                
                        if (logger.IsEnabled(level))
                            logger.Log(LogLevel.Warning, exception, ExpensiveMethodCall());
                
                        if (logger.IsEnabled(level))
                            logger.Log(LogLevel.Error, eventId, exception, ExpensiveMethodCall());
                    }

                    string ExpensiveMethodCall()
                    {
                        return "very expensive call";
                    }
                }
                """;

            await VerifyCSharpDiagnosticAsync(source);
        }

        [TestMethod]
        public async Task WrongDynamicLogLevelGuardedWorkInLogNamed_ReportsDiagnostic_CS()
        {
            string source = """
                using System;
                using Microsoft.Extensions.Logging;

                class C
                {
                    void M(ILogger logger, EventId eventId, Exception exception, LogLevel level)
                    {
                        if (logger.IsEnabled(level))
                            logger.LogInformation([|ExpensiveMethodCall()|]);
                        
                        if (logger.IsEnabled(level))
                            logger.LogInformation(eventId, [|ExpensiveMethodCall()|]);

                        if (logger.IsEnabled(level))
                            logger.LogInformation(exception, [|ExpensiveMethodCall()|]);

                        if (logger.IsEnabled(level))
                            logger.LogInformation(eventId, exception, [|ExpensiveMethodCall()|]);
                    }

                    string ExpensiveMethodCall()
                    {
                        return "very expensive call";
                    }
                }
                """;

            await VerifyCSharpDiagnosticAsync(source);
        }

        [TestMethod]
        public async Task WrongDynamicLogLevelGuardedWorkInLoggerMessage_ReportsDiagnostic_CS()
        {
            string source = """
                using System;
                using Microsoft.Extensions.Logging;

                static partial class C
                {
                    [LoggerMessage(EventId = 0, Level = LogLevel.Information, Message = "Static log level `{argument}`")]
                    static partial void StaticLogLevel(this ILogger logger, string argument);

                    [LoggerMessage(EventId = 1, Message = "Dynamic log level `{argument}`")]
                    static partial void DynamicLogLevel(this ILogger logger, LogLevel level, string argument);

                    static void M(ILogger logger, LogLevel level)
                    {
                        if (logger.IsEnabled(level))
                        {
                            logger.StaticLogLevel([|ExpensiveMethodCall()|]);
                        }

                        if (logger.IsEnabled(level))
                        {
                            logger.DynamicLogLevel(LogLevel.Information, [|ExpensiveMethodCall()|]);
                        }
                    }

                    static string ExpensiveMethodCall()
                    {
                        return "very expensive call";
                    }
                }
                """;

            await VerifyCSharpDiagnosticAsync(source);
        }

        [TestMethod]
        public async Task WrongInstanceGuardedWorkInLog_ReportsDiagnostic_CS()
        {
            string source = """
                using System;
                using Microsoft.Extensions.Logging;

                class C
                {
                    private ILogger _otherLogger;

                    void M(ILogger logger, EventId eventId, Exception exception, Func<string, Exception, string> formatter)
                    {
                        if (_otherLogger.IsEnabled(LogLevel.Trace))
                            logger.Log(LogLevel.Trace, eventId, [|ExpensiveMethodCall()|], exception, formatter);
                
                        if (_otherLogger.IsEnabled(LogLevel.Debug))
                            logger.Log(LogLevel.Debug, [|ExpensiveMethodCall()|]);
                
                        if (_otherLogger.IsEnabled(LogLevel.Information))
                            logger.Log(LogLevel.Information, eventId, [|ExpensiveMethodCall()|]);
                
                        if (_otherLogger.IsEnabled(LogLevel.Warning))
                            logger.Log(LogLevel.Warning, exception, ExpensiveMethodCall());
                
                        if (_otherLogger.IsEnabled(LogLevel.Error))
                            logger.Log(LogLevel.Error, eventId, exception, ExpensiveMethodCall());
                    }

                    string ExpensiveMethodCall()
                    {
                        return "very expensive call";
                    }
                }
                """;

            await VerifyCSharpDiagnosticAsync(source);
        }

        [TestMethod]
        public async Task WrongInstanceGuardedWorkInLogNamed_ReportsDiagnostic_CS()
        {
            string source = """
                using System;
                using Microsoft.Extensions.Logging;

                class C
                {
                    private ILogger _otherLogger;

                    void M(ILogger logger, EventId eventId, Exception exception)
                    {
                        if (_otherLogger.IsEnabled(LogLevel.Information))
                            logger.LogInformation([|ExpensiveMethodCall()|]);
                        
                        if (_otherLogger.IsEnabled(LogLevel.Information))
                            logger.LogInformation(eventId, [|ExpensiveMethodCall()|]);

                        if (_otherLogger.IsEnabled(LogLevel.Information))
                            logger.LogInformation(exception, [|ExpensiveMethodCall()|]);

                        if (_otherLogger.IsEnabled(LogLevel.Information))
                            logger.LogInformation(eventId, exception, [|ExpensiveMethodCall()|]);
                    }

                    string ExpensiveMethodCall()
                    {
                        return "very expensive call";
                    }
                }
                """;

            await VerifyCSharpDiagnosticAsync(source);
        }

        [TestMethod]
        public async Task WrongInstanceGuardedWorkInLogWithMethodCallReceiver_ReportsDiagnostic_CS()
        {
            // A method call receiver may return a different logger on each call, so a guard on 'GetLogger()' is
            // never matched against a log invocation, even one on the same 'GetLogger()' expression.
            string source = """
                using System;
                using Microsoft.Extensions.Logging;

                class C
                {
                    private ILogger _logger;

                    void M(ILogger logger, EventId eventId)
                    {
                        if (GetLogger().IsEnabled(LogLevel.Information))
                        {
                            GetLogger().LogInformation([|ExpensiveMethodCall()|]);
                            GetLogger().Log(LogLevel.Information, eventId, [|ExpensiveMethodCall()|]);
                            logger.LogInformation([|ExpensiveMethodCall()|]);
                            _logger.LogInformation([|ExpensiveMethodCall()|]);
                        }

                        if (logger.IsEnabled(LogLevel.Information))
                        {
                            GetLogger().LogInformation([|ExpensiveMethodCall()|]);
                        }
                    }

                    ILogger GetLogger() => _logger;

                    string ExpensiveMethodCall()
                    {
                        return "very expensive call";
                    }
                }
                """;

            await VerifyCSharpDiagnosticAsync(source);
        }

        [TestMethod]
        public async Task WrongInstanceGuardedWorkInLoggerMessage_ReportsDiagnostic_CS()
        {
            string source = """
                using System;
                using Microsoft.Extensions.Logging;

                static partial class C
                {
                    private static ILogger _otherLogger;

                    [LoggerMessage(EventId = 0, Level = LogLevel.Information, Message = "Static log level `{argument}`")]
                    static partial void StaticLogLevel(this ILogger logger, string argument);

                    [LoggerMessage(EventId = 1, Message = "Dynamic log level `{argument}`")]
                    static partial void DynamicLogLevel(this ILogger logger, LogLevel level, string argument);

                    static void M(ILogger logger)
                    {
                        if (_otherLogger.IsEnabled(LogLevel.Information))
                        {
                            logger.StaticLogLevel([|ExpensiveMethodCall()|]);
                        }
                    }

                    static string ExpensiveMethodCall()
                    {
                        return "very expensive call";
                    }
                }
                """;

            await VerifyCSharpDiagnosticAsync(source);
        }

        [TestMethod]
        public async Task ReorderedNamedIndexerArgumentsGuardedWorkInLog_ReportsDiagnostic_CS()
        {
            // 'loggers[x: 0, y: 1]' and 'loggers[y: 0, x: 1]' have the same argument values in call-site order,
            // but they select different elements, so indexer arguments are matched by parameter.
            string source = """
                using System;
                using Microsoft.Extensions.Logging;

                class Loggers
                {
                    public ILogger this[int x, int y] => null;
                }

                class C
                {
                    void M(Loggers loggers)
                    {
                        if (loggers[x: 0, y: 1].IsEnabled(LogLevel.Information))
                        {
                            loggers[y: 0, x: 1].LogInformation([|ExpensiveMethodCall()|]);
                            loggers[1, 0].LogInformation([|ExpensiveMethodCall()|]);
                            loggers[y: 1, x: 0].LogInformation(ExpensiveMethodCall());
                            loggers[x: 0, y: 1].LogInformation(ExpensiveMethodCall());
                            loggers[0, 1].LogInformation(ExpensiveMethodCall());
                        }
                    }

                    string ExpensiveMethodCall()
                    {
                        return "very expensive call";
                    }
                }
                """;

            await VerifyCSharpDiagnosticAsync(source);
        }

        [TestMethod]
        public async Task GuardedWorkInLogOnMemberOfConditionalAccess_NoDiagnostic_CS()
        {
            string source = """
                using System;
                using Microsoft.Extensions.Logging;

                class Context
                {
                    public ILogger Logger { get; set; }
                }

                class C
                {
                    private Context _context;

                    void M()
                    {
                        if (_context?.Logger.IsEnabled(LogLevel.Debug) == true)
                        {
                            _context.Logger.LogDebug(ExpensiveMethodCall());
                        }

                        if (_context?.Logger?.IsEnabled(LogLevel.Debug) == true)
                        {
                            _context?.Logger?.LogDebug(ExpensiveMethodCall());
                            _context?.Logger.LogDebug(ExpensiveMethodCall());
                            _context.Logger?.LogDebug(ExpensiveMethodCall());
                        }

                        if (_context.Logger.IsEnabled(LogLevel.Debug))
                        {
                            _context?.Logger?.LogDebug(ExpensiveMethodCall());
                        }
                    }

                    string ExpensiveMethodCall()
                    {
                        return "very expensive call";
                    }
                }
                """;

            await VerifyCSharpDiagnosticAsync(source);
        }

        [TestMethod]
        public async Task WrongInstanceGuardedWorkInLogOnMemberOfConditionalAccess_ReportsDiagnostic_CS()
        {
            string source = """
                using System;
                using Microsoft.Extensions.Logging;

                class Context
                {
                    public ILogger Logger { get; set; }
                }

                class C
                {
                    private Context _context;
                    private Context _other;

                    void M()
                    {
                        if (_context?.Logger.IsEnabled(LogLevel.Debug) == true)
                        {
                            _other.Logger.LogDebug([|ExpensiveMethodCall()|]);
                            _other?.Logger.LogDebug([|ExpensiveMethodCall()|]);
                        }

                        if (_context?.Logger?.IsEnabled(LogLevel.Debug) == true)
                        {
                            _other?.Logger?.LogDebug([|ExpensiveMethodCall()|]);
                        }
                    }

                    string ExpensiveMethodCall()
                    {
                        return "very expensive call";
                    }
                }
                """;

            await VerifyCSharpDiagnosticAsync(source);
        }

        [TestMethod]
        public async Task GuardedWorkInInstanceLoggerMessageOnConditionalAccess_CS()
        {
            string source = """
                using System;
                using Microsoft.Extensions.Logging;

                partial class C
                {
                    private readonly ILogger<C> _logger;

                    [LoggerMessage(EventId = 0, Level = LogLevel.Information, Message = "Static log level `{argument}`")]
                    partial void StaticLogLevel(string argument);

                    void M(C other, C another)
                    {
                        if (other._logger.IsEnabled(LogLevel.Information))
                        {
                            other?.StaticLogLevel(ExpensiveMethodCall());
                            another?.StaticLogLevel([|ExpensiveMethodCall()|]);
                        }

                        if (other?._logger.IsEnabled(LogLevel.Information) == true)
                        {
                            other.StaticLogLevel(ExpensiveMethodCall());
                            StaticLogLevel([|ExpensiveMethodCall()|]);
                        }
                    }

                    string ExpensiveMethodCall()
                    {
                        return "very expensive call";
                    }
                }
                """;

            await VerifyCSharpDiagnosticAsync(source);
        }

        [TestMethod]
        public async Task WrongIndexerElementGuardedWorkInLog_ReportsDiagnostic_CS()
        {
            // 'loggers[0]' and 'loggers[1]' resolve to the same indexer on the same receiver, but they select
            // different elements, so a guard on one is not a guard on the other.
            string source = """
                using System;
                using System.Collections.Generic;
                using Microsoft.Extensions.Logging;

                class C
                {
                    private const int Index = 0;

                    void M(List<ILogger> loggers, int i, int j)
                    {
                        if (loggers[0].IsEnabled(LogLevel.Information))
                        {
                            loggers[1].LogInformation([|ExpensiveMethodCall()|]);
                            loggers[i].LogInformation([|ExpensiveMethodCall()|]);
                            loggers[0].LogInformation(ExpensiveMethodCall());
                            loggers[Index].LogInformation(ExpensiveMethodCall());
                        }

                        if (loggers[i].IsEnabled(LogLevel.Information))
                        {
                            loggers[j].LogInformation([|ExpensiveMethodCall()|]);
                            loggers[0].LogInformation([|ExpensiveMethodCall()|]);
                            loggers[i].LogInformation(ExpensiveMethodCall());
                        }

                        if (loggers[GetIndex()].IsEnabled(LogLevel.Information))
                        {
                            loggers[GetIndex()].LogInformation([|ExpensiveMethodCall()|]);
                        }
                    }

                    int GetIndex() => 0;

                    string ExpensiveMethodCall()
                    {
                        return "very expensive call";
                    }
                }
                """;

            await VerifyCSharpDiagnosticAsync(source);
        }

        [TestMethod]
        public async Task WrongArrayElementGuardedWorkInLog_ReportsDiagnostic_CS()
        {
            string source = """
                using System;
                using Microsoft.Extensions.Logging;

                class C
                {
                    private ILogger[] _loggers;

                    void M(ILogger[] loggers, int i, int j)
                    {
                        if (loggers[0].IsEnabled(LogLevel.Information))
                        {
                            loggers[1].LogInformation([|ExpensiveMethodCall()|]);
                            loggers[i].LogInformation([|ExpensiveMethodCall()|]);
                            _loggers[0].LogInformation([|ExpensiveMethodCall()|]);
                            loggers[0].LogInformation(ExpensiveMethodCall());
                        }

                        if (_loggers[i].IsEnabled(LogLevel.Information))
                        {
                            _loggers[j].LogInformation([|ExpensiveMethodCall()|]);
                            _loggers[i].LogInformation(ExpensiveMethodCall());
                        }
                    }

                    string ExpensiveMethodCall()
                    {
                        return "very expensive call";
                    }
                }
                """;

            await VerifyCSharpDiagnosticAsync(source);
        }

        [TestMethod]
        public async Task WrongIndexerElementGuardedWorkInLoggerMessage_ReportsDiagnostic_CS()
        {
            string source = """
                using System;
                using System.Collections.Generic;
                using Microsoft.Extensions.Logging;

                static partial class Log
                {
                    [LoggerMessage(EventId = 0, Level = LogLevel.Information, Message = "Static log level `{argument}`")]
                    public static partial void StaticLogLevel(ILogger logger, string argument);
                    public static partial void StaticLogLevel(ILogger logger, string argument) { } // Normally provided by the logging source generator.
                }

                class C
                {
                    void M(List<ILogger> loggers, ILogger[] array)
                    {
                        if (loggers[0].IsEnabled(LogLevel.Information))
                        {
                            Log.StaticLogLevel(loggers[1], [|ExpensiveMethodCall()|]);
                            Log.StaticLogLevel(loggers[0], ExpensiveMethodCall());
                        }

                        if (array[0].IsEnabled(LogLevel.Information))
                        {
                            Log.StaticLogLevel(array[1], [|ExpensiveMethodCall()|]);
                            Log.StaticLogLevel(array[0], ExpensiveMethodCall());
                        }
                    }

                    string ExpensiveMethodCall()
                    {
                        return "very expensive call";
                    }
                }
                """;

            await VerifyCSharpDiagnosticAsync(source);
        }

        [TestMethod]
        public async Task GuardAfterLogInvocation_ReportsDiagnostic_CS()
        {
            string source = """
                using System;
                using Microsoft.Extensions.Logging;

                class C
                {
                    void M(ILogger logger)
                    {
                        logger.Log(LogLevel.Debug, [|ExpensiveMethodCall()|]);

                        if (!logger.IsEnabled(LogLevel.Debug))
                        {
                            return;
                        }
                    }

                    string ExpensiveMethodCall()
                    {
                        return "very expensive call";
                    }
                }
                """;

            await VerifyCSharpDiagnosticAsync(source);
        }

        [TestMethod]
        [DynamicData(nameof(LogLevels))]
        public async Task GuardedWorkInStaticLoggerMessage_NoDiagnostic_CS(string logLevel)
        {
            string source = $$"""
                using System;
                using Microsoft.Extensions.Logging;

                static partial class Log
                {
                    [LoggerMessage(EventId = 0, Level = LogLevel.{{logLevel}}, Message = "Static log level `{argument}`")]
                    public static partial void StaticLogLevel(ILogger logger, string argument);
                    public static partial void StaticLogLevel(ILogger logger, string argument) { } // Normally provided by the logging source generator.

                    [LoggerMessage(EventId = 1, Message = "Dynamic log level `{argument}`")]
                    public static partial void DynamicLogLevel(ILogger logger, LogLevel level, string argument);
                    public static partial void DynamicLogLevel(ILogger logger, LogLevel level, string argument) { } // Normally provided by the logging source generator.

                    [LoggerMessage(EventId = 2, Level = LogLevel.{{logLevel}}, Message = "Logger not first `{argument}`")]
                    public static partial void LoggerNotFirst(string argument, ILogger logger);
                    public static partial void LoggerNotFirst(string argument, ILogger logger) { } // Normally provided by the logging source generator.

                    [LoggerMessage(EventId = 3, Level = LogLevel.{{logLevel}}, Message = "Generic logger `{argument}`")]
                    public static partial void GenericLogger(ILogger<C> logger, string argument);
                    public static partial void GenericLogger(ILogger<C> logger, string argument) { } // Normally provided by the logging source generator.
                }

                class C
                {
                    private readonly ILogger _logger;
                    private readonly ILogger<C> _genericLogger;

                    void M(ILogger logger)
                    {
                        if (logger.IsEnabled(LogLevel.{{logLevel}}))
                        {
                            Log.StaticLogLevel(logger, ExpensiveMethodCall());
                            Log.DynamicLogLevel(logger, LogLevel.{{logLevel}}, ExpensiveMethodCall());
                            Log.LoggerNotFirst(ExpensiveMethodCall(), logger);
                            Log.StaticLogLevel(argument: ExpensiveMethodCall(), logger: logger);
                        }

                        if (_logger.IsEnabled(LogLevel.{{logLevel}}))
                        {
                            Log.StaticLogLevel(_logger, ExpensiveMethodCall());
                        }

                        if (this._logger.IsEnabled(LogLevel.{{logLevel}}))
                        {
                            Log.StaticLogLevel(_logger, ExpensiveMethodCall());
                        }

                        if (_genericLogger.IsEnabled(LogLevel.{{logLevel}}))
                        {
                            Log.GenericLogger(_genericLogger, ExpensiveMethodCall());
                        }

                        if (logger?.IsEnabled(LogLevel.{{logLevel}}) == true)
                        {
                            Log.StaticLogLevel(logger, ExpensiveMethodCall());
                        }
                    }

                    string ExpensiveMethodCall()
                    {
                        return "very expensive call";
                    }
                }
                """;

            await VerifyCSharpDiagnosticAsync(source);
        }

        [TestMethod]
        [DynamicData(nameof(LogLevels))]
        public async Task GuardedWorkWithReturnInStaticLoggerMessage_NoDiagnostic_CS(string logLevel)
        {
            string source = $$"""
                using System;
                using Microsoft.Extensions.Logging;

                static partial class Log
                {
                    [LoggerMessage(EventId = 0, Level = LogLevel.{{logLevel}}, Message = "Static log level `{argument}`")]
                    public static partial void StaticLogLevel(ILogger logger, string argument);
                    public static partial void StaticLogLevel(ILogger logger, string argument) { } // Normally provided by the logging source generator.
                }

                class C
                {
                    void M(ILogger logger)
                    {
                        if (!logger.IsEnabled(LogLevel.{{logLevel}}))
                        {
                            return;
                        }

                        Log.StaticLogLevel(logger, ExpensiveMethodCall());
                    }

                    string ExpensiveMethodCall()
                    {
                        return "very expensive call";
                    }
                }
                """;

            await VerifyCSharpDiagnosticAsync(source);
        }

        [TestMethod]
        public async Task GuardedWorkInStaticLoggerMessageWithCollectionExpression_NoDiagnostic_CS()
        {
            // Regression test for https://github.com/dotnet/roslyn-analyzers/issues/7690.
            string source = """
                using System.Collections.Generic;
                using System.Linq;
                using Microsoft.Extensions.Logging;

                static partial class Log
                {
                    [LoggerMessage(EventId = 0, Level = LogLevel.Information, Message = "Keys: {Keys}")]
                    public static partial void SomeInformationalLog(ILogger logger, string[] keys);
                    public static partial void SomeInformationalLog(ILogger logger, string[] keys) { } // Normally provided by the logging source generator.
                }

                class C
                {
                    void M(ILogger logger, Dictionary<string, string> someDictionary)
                    {
                        if (logger.IsEnabled(LogLevel.Information))
                        {
                            Log.SomeInformationalLog(
                                logger,
                                [.. someDictionary.Select((p) => p.Key)]);
                        }
                    }
                }
                """;

            await VerifyCSharpDiagnosticAsync(source, CodeAnalysis.CSharp.LanguageVersion.CSharp12);
        }

        [TestMethod]
        [DynamicData(nameof(LogLevels))]
        public async Task GuardedWorkInInstanceLoggerMessage_NoDiagnostic_CS(string logLevel)
        {
            string source = $$"""
                using System;
                using Microsoft.Extensions.Logging;

                partial class C
                {
                    private readonly ILogger _logger;

                    [LoggerMessage(EventId = 0, Level = LogLevel.{{logLevel}}, Message = "Static log level `{argument}`")]
                    partial void StaticLogLevel(string argument);

                    [LoggerMessage(EventId = 1, Message = "Dynamic log level `{argument}`")]
                    partial void DynamicLogLevel(LogLevel level, string argument);

                    void M(C other)
                    {
                        if (_logger.IsEnabled(LogLevel.{{logLevel}}))
                        {
                            StaticLogLevel(ExpensiveMethodCall());
                            this.StaticLogLevel(ExpensiveMethodCall());
                            DynamicLogLevel(LogLevel.{{logLevel}}, ExpensiveMethodCall());
                        }

                        if (this._logger.IsEnabled(LogLevel.{{logLevel}}))
                        {
                            StaticLogLevel(ExpensiveMethodCall());
                        }

                        if (_logger?.IsEnabled(LogLevel.{{logLevel}}) == true)
                        {
                            StaticLogLevel(ExpensiveMethodCall());
                        }

                        if (other._logger.IsEnabled(LogLevel.{{logLevel}}))
                        {
                            other.StaticLogLevel(ExpensiveMethodCall());
                        }

                        if (!_logger.IsEnabled(LogLevel.{{logLevel}}))
                        {
                            return;
                        }

                        StaticLogLevel(ExpensiveMethodCall());
                    }

                    string ExpensiveMethodCall()
                    {
                        return "very expensive call";
                    }
                }
                """;

            await VerifyCSharpDiagnosticAsync(source);
        }

        [TestMethod]
        public async Task GuardedWorkInInstanceLoggerMessageWithOnlyLoggerProperty_NoDiagnostic_CS()
        {
            // The logging source generator in dotnet/runtime only resolves a logger from a field (or a primary
            // constructor parameter), but the one in 'Microsoft.Extensions.Telemetry.Abstractions' that replaces
            // it also resolves a logger from a property, so a guard on the only 'ILogger' property applies.
            string source = """
                using System;
                using Microsoft.Extensions.Logging;

                partial class C
                {
                    private ILogger<C> Logger { get; }

                    [LoggerMessage(EventId = 0, Level = LogLevel.Information, Message = "Static log level `{argument}`")]
                    partial void StaticLogLevel(string argument);

                    void M(C other)
                    {
                        if (Logger.IsEnabled(LogLevel.Information))
                        {
                            StaticLogLevel(ExpensiveMethodCall());
                            other.StaticLogLevel([|ExpensiveMethodCall()|]);
                        }
                    }

                    string ExpensiveMethodCall()
                    {
                        return "very expensive call";
                    }
                }
                """;

            await VerifyCSharpDiagnosticAsync(source);
        }

        [TestMethod]
        public async Task GuardedWorkInInstanceLoggerMessageWithInheritedLoggerProperty_NoDiagnostic_CS()
        {
            // A logger property of the most derived type is preferred over one of a base type, and a private
            // property of a base type is not accessible.
            string source = """
                using System;
                using Microsoft.Extensions.Logging;

                class A
                {
                    private ILogger PrivateLogger { get; }
                    protected ILogger BaseLogger { get; }
                }

                partial class B : A
                {
                    [LoggerMessage(EventId = 0, Level = LogLevel.Information, Message = "Static log level `{argument}`")]
                    partial void StaticLogLevel(string argument);

                    void M()
                    {
                        if (BaseLogger.IsEnabled(LogLevel.Information))
                        {
                            StaticLogLevel(ExpensiveMethodCall());
                        }
                    }

                    string ExpensiveMethodCall()
                    {
                        return "very expensive call";
                    }
                }

                partial class C : A
                {
                    private ILogger Logger { get; }

                    [LoggerMessage(EventId = 0, Level = LogLevel.Information, Message = "Static log level `{argument}`")]
                    partial void StaticLogLevel(string argument);

                    void M()
                    {
                        if (Logger.IsEnabled(LogLevel.Information))
                        {
                            StaticLogLevel(ExpensiveMethodCall());
                        }

                        if (BaseLogger.IsEnabled(LogLevel.Information))
                        {
                            StaticLogLevel([|ExpensiveMethodCall()|]);
                        }
                    }

                    string ExpensiveMethodCall()
                    {
                        return "very expensive call";
                    }
                }
                """;

            await VerifyCSharpDiagnosticAsync(source);
        }

        [TestMethod]
        public async Task GuardedWorkInInstanceLoggerMessageWithMultipleLoggerProperties_ReportsDiagnostic_CS()
        {
            // More than one 'ILogger' property on the same type is ambiguous, so no property is the logger.
            string source = """
                using System;
                using Microsoft.Extensions.Logging;

                partial class C
                {
                    private ILogger<C> Logger { get; }
                    private ILogger<C> OtherLogger { get; }

                    [LoggerMessage(EventId = 0, Level = LogLevel.Information, Message = "Static log level `{argument}`")]
                    partial void StaticLogLevel(string argument);

                    void M()
                    {
                        if (Logger.IsEnabled(LogLevel.Information))
                        {
                            StaticLogLevel([|ExpensiveMethodCall()|]);
                        }

                        if (OtherLogger.IsEnabled(LogLevel.Information))
                        {
                            StaticLogLevel([|ExpensiveMethodCall()|]);
                        }
                    }

                    string ExpensiveMethodCall()
                    {
                        return "very expensive call";
                    }
                }
                """;

            await VerifyCSharpDiagnosticAsync(source);
        }

        [TestMethod]
        public async Task GuardedWorkInInstanceLoggerMessageWithLoggerFieldAndProperty_ReportsDiagnostic_CS()
        {
            // Both logging source generators select a logger field over a logger property that is not backed by it.
            string source = """
                using System;
                using Microsoft.Extensions.Logging;

                partial class C
                {
                    private readonly ILogger<C> _logger;

                    private ILogger<C> Logger => null;

                    [LoggerMessage(EventId = 0, Level = LogLevel.Information, Message = "Static log level `{argument}`")]
                    partial void StaticLogLevel(string argument);

                    void M()
                    {
                        if (_logger.IsEnabled(LogLevel.Information))
                        {
                            StaticLogLevel(ExpensiveMethodCall());
                        }

                        if (Logger.IsEnabled(LogLevel.Information))
                        {
                            StaticLogLevel([|ExpensiveMethodCall()|]);
                        }
                    }

                    string ExpensiveMethodCall()
                    {
                        return "very expensive call";
                    }
                }
                """;

            await VerifyCSharpDiagnosticAsync(source);
        }

        [TestMethod]
        public async Task WrongInstanceGuardedWorkInInstanceLoggerMessageWithLoggerFieldAndProperty_ReportsDiagnostic_CS()
        {
            // The source generator prioritizes an 'ILogger' field over an 'ILogger' property, so guarding on
            // 'OtherLogger' does not guard the generated method, which actually logs through '_logger'.
            string source = """
                using System;
                using Microsoft.Extensions.Logging;

                partial class C
                {
                    private readonly ILogger _logger;

                    public ILogger OtherLogger { get; }

                    [LoggerMessage(EventId = 0, Level = LogLevel.Information, Message = "Static log level `{argument}`")]
                    partial void StaticLogLevel(string argument);

                    void M()
                    {
                        if (OtherLogger.IsEnabled(LogLevel.Information))
                        {
                            StaticLogLevel([|ExpensiveMethodCall()|]);
                        }
                    }

                    string ExpensiveMethodCall()
                    {
                        return "very expensive call";
                    }
                }
                """;

            await VerifyCSharpDiagnosticAsync(source);
        }

        [TestMethod]
        public async Task GuardedWorkInInstanceLoggerMessageWithAmbiguousLoggerFields_ReportsDiagnostic_CS()
        {
            // The source generator reports an error and does not emit the method when more than one 'ILogger'
            // field candidate exists, so no guard can be recognized for the generated method in that case,
            // regardless of which (or whether any) of the ambiguous fields is checked.
            string source = """
                using System;
                using Microsoft.Extensions.Logging;

                partial class C
                {
                    private readonly ILogger _logger;
                    private readonly ILogger _otherLogger;

                    [LoggerMessage(EventId = 0, Level = LogLevel.Information, Message = "Static log level `{argument}`")]
                    partial void StaticLogLevel(string argument);

                    void M()
                    {
                        if (_logger.IsEnabled(LogLevel.Information))
                        {
                            StaticLogLevel([|ExpensiveMethodCall()|]);
                        }
                    }

                    string ExpensiveMethodCall()
                    {
                        return "very expensive call";
                    }
                }
                """;

            await VerifyCSharpDiagnosticAsync(source);
        }

        [TestMethod]
        public async Task GuardedWorkInInstanceLoggerMessageWithAmbiguousPrimaryConstructorLoggerParameters_ReportsDiagnostic_CS()
        {
            // The source generator reports an error and does not emit the method when more than one 'ILogger'
            // primary constructor parameter candidate exists (and there is no field), so no guard can be
            // recognized for the generated method in that case.
            string source = """
                using System;
                using Microsoft.Extensions.Logging;

                partial class C(ILogger logger, ILogger otherLogger)
                {
                    [LoggerMessage(EventId = 0, Level = LogLevel.Information, Message = "Static log level `{argument}`")]
                    partial void StaticLogLevel(string argument);

                    void M()
                    {
                        if (logger.IsEnabled(LogLevel.Information))
                        {
                            StaticLogLevel([|ExpensiveMethodCall()|]);
                        }
                    }

                    string ExpensiveMethodCall()
                    {
                        return "very expensive call";
                    }
                }
                """;

            await VerifyCSharpDiagnosticAsync(source, CodeAnalysis.CSharp.LanguageVersion.CSharp12);
        }

        [TestMethod]
        public async Task GuardedWorkInStaticLoggerMessageWithGenericLoggerConstraint_NoDiagnostic_CS()
        {
            // 'TLogger' is constrained to 'ILogger' without a 'class' constraint, so converting a 'TLogger'
            // value to 'ILogger' is a boxing conversion, not the identity/implicit-reference conversion the
            // source generator requires; the generator therefore uses the 'logger' parameter, not 'candidate'.
            string source = """
                using System;
                using Microsoft.Extensions.Logging;

                static partial class Log
                {
                    [LoggerMessage(EventId = 0, Level = LogLevel.Information, Message = "Candidate `{candidate}` `{argument}`")]
                    public static partial void Message<TLogger>(TLogger candidate, ILogger logger, string argument) where TLogger : ILogger;
                    public static partial void Message<TLogger>(TLogger candidate, ILogger logger, string argument) where TLogger : ILogger { } // Normally provided by the logging source generator.
                }

                struct FakeLogger : ILogger
                {
                    public IDisposable BeginScope<TState>(TState state) { return default; }
                    public bool IsEnabled(LogLevel logLevel) { return true; }
                    public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception exception, Func<TState, Exception, string> formatter) { }
                }

                class C
                {
                    void M(FakeLogger candidate, ILogger logger)
                    {
                        if (logger.IsEnabled(LogLevel.Information))
                        {
                            Log.Message(candidate, logger, ExpensiveMethodCall());
                        }
                    }

                    string ExpensiveMethodCall()
                    {
                        return "very expensive call";
                    }
                }
                """;

            await VerifyCSharpDiagnosticAsync(source);
        }

        [TestMethod]
        public async Task GuardedWorkInLoggerMessageWithGenericLoggerConstraintInferredAsReferenceType_NoDiagnostic_CS()
        {
            // The source generator classifies the declared 'TLogger' parameter type, which has only a boxing
            // conversion to 'ILogger', so 'logger' is the logger even when 'TLogger' is inferred as 'ILogger'
            // (for which the substituted parameter type would have an identity conversion) at the call site.
            // This also applies when 'candidate' is an extension method's receiver.
            string source = """
                using System;
                using Microsoft.Extensions.Logging;

                static partial class Log
                {
                    [LoggerMessage(EventId = 0, Level = LogLevel.Information, Message = "Candidate `{candidate}` `{argument}`")]
                    public static partial void Message<TLogger>(TLogger candidate, ILogger logger, string argument) where TLogger : ILogger;
                    public static partial void Message<TLogger>(TLogger candidate, ILogger logger, string argument) where TLogger : ILogger { } // Normally provided by the logging source generator.

                    [LoggerMessage(EventId = 1, Level = LogLevel.Information, Message = "Candidate `{candidate}` `{argument}`")]
                    public static partial void ExtensionMessage<TLogger>(this TLogger candidate, ILogger logger, string argument) where TLogger : ILogger;
                    public static partial void ExtensionMessage<TLogger>(this TLogger candidate, ILogger logger, string argument) where TLogger : ILogger { } // Normally provided by the logging source generator.
                }

                struct FakeLogger : ILogger
                {
                    public IDisposable BeginScope<TState>(TState state) { return default; }
                    public bool IsEnabled(LogLevel logLevel) { return true; }
                    public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception exception, Func<TState, Exception, string> formatter) { }
                }

                class C
                {
                    void M(ILogger candidate, FakeLogger fakeCandidate, ILogger logger)
                    {
                        if (logger.IsEnabled(LogLevel.Information))
                        {
                            Log.Message(candidate, logger, ExpensiveMethodCall());
                            candidate.ExtensionMessage(logger, ExpensiveMethodCall());
                            fakeCandidate.ExtensionMessage(logger, ExpensiveMethodCall());
                            candidate.ExtensionMessage(argument: ExpensiveMethodCall(), logger: logger);
                        }
                    }

                    string ExpensiveMethodCall()
                    {
                        return "very expensive call";
                    }
                }
                """;

            await VerifyCSharpDiagnosticAsync(source);
        }

        [TestMethod]
        public async Task WrongInstanceGuardedWorkInLoggerMessageWithGenericLoggerConstraint_ReportsDiagnostic_CS()
        {
            // Guarding the 'TLogger' candidate (including an extension method's receiver) does not guard the
            // generated method, which logs through the later 'logger' parameter.
            string source = """
                using System;
                using Microsoft.Extensions.Logging;

                static partial class Log
                {
                    [LoggerMessage(EventId = 0, Level = LogLevel.Information, Message = "Candidate `{candidate}` `{argument}`")]
                    public static partial void Message<TLogger>(TLogger candidate, ILogger logger, string argument) where TLogger : ILogger;
                    public static partial void Message<TLogger>(TLogger candidate, ILogger logger, string argument) where TLogger : ILogger { } // Normally provided by the logging source generator.

                    [LoggerMessage(EventId = 1, Level = LogLevel.Information, Message = "Candidate `{candidate}` `{argument}`")]
                    public static partial void ExtensionMessage<TLogger>(this TLogger candidate, ILogger logger, string argument) where TLogger : ILogger;
                    public static partial void ExtensionMessage<TLogger>(this TLogger candidate, ILogger logger, string argument) where TLogger : ILogger { } // Normally provided by the logging source generator.
                }

                struct FakeLogger : ILogger
                {
                    public IDisposable BeginScope<TState>(TState state) { return default; }
                    public bool IsEnabled(LogLevel logLevel) { return true; }
                    public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception exception, Func<TState, Exception, string> formatter) { }
                }

                class C
                {
                    void M(ILogger candidate, FakeLogger fakeCandidate, ILogger logger)
                    {
                        if (candidate.IsEnabled(LogLevel.Information))
                        {
                            Log.Message(candidate, logger, [|ExpensiveMethodCall()|]);
                            candidate.ExtensionMessage(logger, [|ExpensiveMethodCall()|]);
                            candidate?.ExtensionMessage(logger, [|ExpensiveMethodCall()|]);
                        }

                        if (fakeCandidate.IsEnabled(LogLevel.Information))
                        {
                            fakeCandidate.ExtensionMessage(logger, [|ExpensiveMethodCall()|]);
                        }
                    }

                    string ExpensiveMethodCall()
                    {
                        return "very expensive call";
                    }
                }
                """;

            await VerifyCSharpDiagnosticAsync(source);
        }

        [TestMethod]
        public async Task GuardedWorkInInstanceLoggerMessageWithShadowedPrimaryConstructorLoggerParameter_NoDiagnostic_CS()
        {
            // The non-logger 'logger' field shadows the 'logger' primary constructor parameter, so the source
            // generator skips that parameter and uses 'other', which is therefore not ambiguous.
            string source = """
                using System;
                using Microsoft.Extensions.Logging;

                partial class C(ILogger logger, string name, ILogger other)
                {
                    private readonly object logger = logger;

                    [LoggerMessage(EventId = 0, Level = LogLevel.Information, Message = "Static log level `{argument}`")]
                    partial void StaticLogLevel(string argument);

                    void M()
                    {
                        if (other.IsEnabled(LogLevel.Information))
                        {
                            StaticLogLevel(ExpensiveMethodCall());
                        }
                    }

                    string ExpensiveMethodCall()
                    {
                        return "very expensive call";
                    }
                }
                """;

            await VerifyCSharpDiagnosticAsync(source, CodeAnalysis.CSharp.LanguageVersion.CSharp12);
        }

        [TestMethod]
        public async Task GuardedWorkInInstanceLoggerMessageWithOnlyShadowedPrimaryConstructorLoggerParameter_ReportsDiagnostic_CS()
        {
            // The only 'ILogger' primary constructor parameter is shadowed by a non-logger field, so the source
            // generator reports an error and does not emit the method, and no guard can be recognized for it.
            string source = """
                using System;
                using Microsoft.Extensions.Logging;

                partial class C(ILogger logger)
                {
                    private readonly object logger = logger;

                    [LoggerMessage(EventId = 0, Level = LogLevel.Information, Message = "Static log level `{argument}`")]
                    partial void StaticLogLevel(string argument);

                    void M()
                    {
                        if (((ILogger)logger).IsEnabled(LogLevel.Information))
                        {
                            StaticLogLevel([|ExpensiveMethodCall()|]);
                        }
                    }

                    string ExpensiveMethodCall()
                    {
                        return "very expensive call";
                    }
                }
                """;

            await VerifyCSharpDiagnosticAsync(source, CodeAnalysis.CSharp.LanguageVersion.CSharp12);
        }

        [TestMethod]
        public async Task GuardedWorkInInstanceLoggerMessageWithStaticLoggerField_NoDiagnostic_CS()
        {
            string source = """
                using System;
                using Microsoft.Extensions.Logging;

                partial class C
                {
                    private static ILogger s_logger;

                    [LoggerMessage(EventId = 0, Level = LogLevel.Information, Message = "Static log level `{argument}`")]
                    partial void StaticLogLevel(string argument);

                    void M()
                    {
                        if (s_logger.IsEnabled(LogLevel.Information))
                        {
                            StaticLogLevel(ExpensiveMethodCall());
                        }
                    }

                    string ExpensiveMethodCall()
                    {
                        return "very expensive call";
                    }
                }
                """;

            await VerifyCSharpDiagnosticAsync(source);
        }

        [TestMethod]
        public async Task WrongTypeArgumentGuardedWorkInInstanceLoggerMessageWithStaticLoggerField_ReportsDiagnostic_CS()
        {
            // Each construction of a generic type has its own static field, so 'Log<int>.s_logger' is a different
            // logger instance from the 's_logger' used by a [LoggerMessage] method invoked on 'Log<T>'.
            string source = """
                using System;
                using Microsoft.Extensions.Logging;

                partial class Log<T>
                {
                    private static ILogger s_logger;

                    [LoggerMessage(EventId = 0, Level = LogLevel.Information, Message = "Static log level `{argument}`")]
                    partial void StaticLogLevel(string argument);

                    void M(Log<string> other)
                    {
                        if (Log<int>.s_logger.IsEnabled(LogLevel.Information))
                        {
                            StaticLogLevel([|ExpensiveMethodCall()|]);
                            other.StaticLogLevel([|ExpensiveMethodCall()|]);
                        }

                        if (Log<string>.s_logger.IsEnabled(LogLevel.Information))
                        {
                            StaticLogLevel([|ExpensiveMethodCall()|]);
                            other.StaticLogLevel(ExpensiveMethodCall());
                        }

                        if (s_logger.IsEnabled(LogLevel.Information))
                        {
                            StaticLogLevel(ExpensiveMethodCall());
                            other.StaticLogLevel([|ExpensiveMethodCall()|]);
                        }

                        if (Log<T>.s_logger.IsEnabled(LogLevel.Information))
                        {
                            StaticLogLevel(ExpensiveMethodCall());
                        }
                    }

                    string ExpensiveMethodCall()
                    {
                        return "very expensive call";
                    }
                }
                """;

            await VerifyCSharpDiagnosticAsync(source);
        }

        [TestMethod]
        public async Task WrongTypeArgumentGuardedWorkInInstanceLoggerMessageWithBaseClassLoggerField_ReportsDiagnostic_CS()
        {
            string source = """
                using System;
                using Microsoft.Extensions.Logging;

                class B<T>
                {
                    public static ILogger s_logger;
                }

                partial class C : B<int>
                {
                    [LoggerMessage(EventId = 0, Level = LogLevel.Information, Message = "Static log level `{argument}`")]
                    partial void StaticLogLevel(string argument);

                    void M()
                    {
                        if (B<string>.s_logger.IsEnabled(LogLevel.Information))
                        {
                            StaticLogLevel([|ExpensiveMethodCall()|]);
                        }

                        if (B<int>.s_logger.IsEnabled(LogLevel.Information))
                        {
                            StaticLogLevel(ExpensiveMethodCall());
                        }

                        if (s_logger.IsEnabled(LogLevel.Information))
                        {
                            StaticLogLevel(ExpensiveMethodCall());
                        }
                    }

                    string ExpensiveMethodCall()
                    {
                        return "very expensive call";
                    }
                }
                """;

            await VerifyCSharpDiagnosticAsync(source);
        }

        [TestMethod]
        public async Task GuardedWorkInInstanceLoggerMessageWithBaseClassLoggerField_NoDiagnostic_CS()
        {
            string source = """
                using System;
                using Microsoft.Extensions.Logging;

                class B<T>
                {
                    protected ILogger _logger;
                }

                partial class C : B<int>
                {
                    [LoggerMessage(EventId = 0, Level = LogLevel.Information, Message = "Static log level `{argument}`")]
                    partial void StaticLogLevel(string argument);

                    void M()
                    {
                        if (_logger.IsEnabled(LogLevel.Information))
                        {
                            StaticLogLevel(ExpensiveMethodCall());
                        }

                        if (base._logger.IsEnabled(LogLevel.Information))
                        {
                            StaticLogLevel(ExpensiveMethodCall());
                        }
                    }

                    string ExpensiveMethodCall()
                    {
                        return "very expensive call";
                    }
                }
                """;

            await VerifyCSharpDiagnosticAsync(source);
        }

        [TestMethod]
        public async Task GuardedWorkInInstanceLoggerMessageWithAmbiguousLoggerFieldsAcrossBaseAndDerivedTypes_ReportsDiagnostic_CS()
        {
            // An accessible (non-private) 'ILogger' field on a base type is still a candidate alongside a field
            // declared on the derived type, so the source generator is unable to unambiguously resolve a logger
            // field here either, even though the two candidates are declared in different types.
            string source = """
                using System;
                using Microsoft.Extensions.Logging;

                class B
                {
                    protected ILogger _baseLogger;
                }

                partial class C : B
                {
                    private readonly ILogger _logger;

                    [LoggerMessage(EventId = 0, Level = LogLevel.Information, Message = "Static log level `{argument}`")]
                    partial void StaticLogLevel(string argument);

                    void M()
                    {
                        if (_logger.IsEnabled(LogLevel.Information))
                        {
                            StaticLogLevel([|ExpensiveMethodCall()|]);
                        }
                    }

                    string ExpensiveMethodCall()
                    {
                        return "very expensive call";
                    }
                }
                """;

            await VerifyCSharpDiagnosticAsync(source);
        }

        [TestMethod]
        public async Task GuardedWorkInInstanceLoggerMessageWithPrimaryConstructor_NoDiagnostic_CS()
        {
            string source = """
                using System;
                using Microsoft.Extensions.Logging;

                partial class C(ILogger<C> logger)
                {
                    [LoggerMessage(EventId = 0, Level = LogLevel.Information, Message = "Static log level `{argument}`")]
                    partial void StaticLogLevel(string argument);

                    void M()
                    {
                        if (logger.IsEnabled(LogLevel.Information))
                        {
                            StaticLogLevel(ExpensiveMethodCall());
                        }
                    }

                    string ExpensiveMethodCall()
                    {
                        return "very expensive call";
                    }
                }
                """;

            await VerifyCSharpDiagnosticAsync(source, CodeAnalysis.CSharp.LanguageVersion.CSharp12);
        }

        [TestMethod]
        public async Task GuardedWorkInInstanceLoggerMessageWithLoggerParameter_NoDiagnostic_CS()
        {
            string source = """
                using System;
                using Microsoft.Extensions.Logging;

                partial class C
                {
                    [LoggerMessage(EventId = 0, Level = LogLevel.Information, Message = "Static log level `{argument}`")]
                    partial void StaticLogLevel(ILogger logger, string argument);

                    void M(ILogger logger)
                    {
                        if (logger.IsEnabled(LogLevel.Information))
                        {
                            StaticLogLevel(logger, ExpensiveMethodCall());
                        }
                    }

                    string ExpensiveMethodCall()
                    {
                        return "very expensive call";
                    }
                }
                """;

            await VerifyCSharpDiagnosticAsync(source);
        }

        [TestMethod]
        public async Task WrongInstanceGuardedWorkInStaticLoggerMessage_ReportsDiagnostic_CS()
        {
            string source = """
                using System;
                using Microsoft.Extensions.Logging;

                static partial class Log
                {
                    [LoggerMessage(EventId = 0, Level = LogLevel.Information, Message = "Static log level `{argument}`")]
                    public static partial void StaticLogLevel(ILogger logger, string argument);
                    public static partial void StaticLogLevel(ILogger logger, string argument) { } // Normally provided by the logging source generator.

                    [LoggerMessage(EventId = 1, Level = LogLevel.Information, Message = "No logger `{argument}`")]
                    public static partial void NoLogger(string argument);
                    public static partial void NoLogger(string argument) { } // Normally provided by the logging source generator.
                }

                class C
                {
                    private ILogger _otherLogger;

                    void M(ILogger logger)
                    {
                        if (_otherLogger.IsEnabled(LogLevel.Information))
                        {
                            Log.StaticLogLevel(logger, [|ExpensiveMethodCall()|]);
                        }

                        if (logger.IsEnabled(LogLevel.Information))
                        {
                            Log.StaticLogLevel(_otherLogger, [|ExpensiveMethodCall()|]);
                            Log.StaticLogLevel([|GetLogger()|], [|ExpensiveMethodCall()|]);
                            Log.NoLogger([|ExpensiveMethodCall()|]);
                        }
                    }

                    ILogger GetLogger() => _otherLogger;

                    string ExpensiveMethodCall()
                    {
                        return "very expensive call";
                    }
                }
                """;

            await VerifyCSharpDiagnosticAsync(source);
        }

        [TestMethod]
        public async Task GuardedWorkInStaticLoggerMessageWithMultipleLoggerParameters_NoDiagnostic_CS()
        {
            string source = """
                using System;
                using Microsoft.Extensions.Logging;

                static partial class Log
                {
                    [LoggerMessage(EventId = 0, Level = LogLevel.Information, Message = "Other logger `{other}` `{argument}`")]
                    public static partial void TwoLoggers(ILogger logger, ILogger other, string argument);
                    public static partial void TwoLoggers(ILogger logger, ILogger other, string argument) { } // Normally provided by the logging source generator.
                }

                class C
                {
                    void M(ILogger logger, ILogger otherLogger)
                    {
                        if (logger.IsEnabled(LogLevel.Information))
                        {
                            Log.TwoLoggers(logger, otherLogger, ExpensiveMethodCall());
                            Log.TwoLoggers(other: otherLogger, logger: logger, argument: ExpensiveMethodCall());
                        }
                    }

                    string ExpensiveMethodCall()
                    {
                        return "very expensive call";
                    }
                }
                """;

            await VerifyCSharpDiagnosticAsync(source);
        }

        [TestMethod]
        public async Task WrongInstanceGuardedWorkInStaticLoggerMessageWithMultipleLoggerParameters_ReportsDiagnostic_CS()
        {
            string source = """
                using System;
                using Microsoft.Extensions.Logging;

                static partial class Log
                {
                    [LoggerMessage(EventId = 0, Level = LogLevel.Information, Message = "Other logger `{other}` `{argument}`")]
                    public static partial void TwoLoggers(ILogger logger, ILogger other, string argument);
                    public static partial void TwoLoggers(ILogger logger, ILogger other, string argument) { } // Normally provided by the logging source generator.
                }

                class C
                {
                    void M(ILogger logger, ILogger otherLogger)
                    {
                        if (otherLogger.IsEnabled(LogLevel.Information))
                        {
                            Log.TwoLoggers(logger, otherLogger, [|ExpensiveMethodCall()|]);
                            Log.TwoLoggers(other: otherLogger, logger: logger, [|argument: ExpensiveMethodCall()|]);
                        }
                    }

                    string ExpensiveMethodCall()
                    {
                        return "very expensive call";
                    }
                }
                """;

            await VerifyCSharpDiagnosticAsync(source);
        }

        [TestMethod]
        public async Task WrongLogLevelGuardedWorkInStaticLoggerMessage_ReportsDiagnostic_CS()
        {
            string source = """
                using System;
                using Microsoft.Extensions.Logging;

                static partial class Log
                {
                    [LoggerMessage(EventId = 0, Level = LogLevel.Information, Message = "Static log level `{argument}`")]
                    public static partial void StaticLogLevel(ILogger logger, string argument);
                    public static partial void StaticLogLevel(ILogger logger, string argument) { } // Normally provided by the logging source generator.

                    [LoggerMessage(EventId = 1, Message = "Dynamic log level `{argument}`")]
                    public static partial void DynamicLogLevel(ILogger logger, LogLevel level, string argument);
                    public static partial void DynamicLogLevel(ILogger logger, LogLevel level, string argument) { } // Normally provided by the logging source generator.
                }

                class C
                {
                    void M(ILogger logger)
                    {
                        if (logger.IsEnabled(LogLevel.Critical))
                        {
                            Log.StaticLogLevel(logger, [|ExpensiveMethodCall()|]);
                            Log.DynamicLogLevel(logger, LogLevel.Information, [|ExpensiveMethodCall()|]);
                        }
                    }

                    string ExpensiveMethodCall()
                    {
                        return "very expensive call";
                    }
                }
                """;

            await VerifyCSharpDiagnosticAsync(source);
        }

        [TestMethod]
        public async Task WrongInstanceGuardedWorkInInstanceLoggerMessage_ReportsDiagnostic_CS()
        {
            string source = """
                using System;
                using Microsoft.Extensions.Logging;

                static class Other
                {
                    public static ILogger Logger { get; set; }
                }

                partial class C
                {
                    private readonly ILogger _logger;

                    [LoggerMessage(EventId = 0, Level = LogLevel.Information, Message = "Static log level `{argument}`")]
                    partial void StaticLogLevel(string argument);

                    void M(ILogger logger, C other)
                    {
                        if (logger.IsEnabled(LogLevel.Information))
                        {
                            StaticLogLevel([|ExpensiveMethodCall()|]);
                        }

                        if (Other.Logger.IsEnabled(LogLevel.Information))
                        {
                            StaticLogLevel([|ExpensiveMethodCall()|]);
                        }

                        if (GetLogger().IsEnabled(LogLevel.Information))
                        {
                            StaticLogLevel([|ExpensiveMethodCall()|]);
                        }

                        var localLogger = _logger;
                        if (localLogger.IsEnabled(LogLevel.Information))
                        {
                            StaticLogLevel([|ExpensiveMethodCall()|]);
                        }

                        if (_logger.IsEnabled(LogLevel.Information))
                        {
                            other.StaticLogLevel([|ExpensiveMethodCall()|]);
                        }

                        if (other._logger.IsEnabled(LogLevel.Information))
                        {
                            StaticLogLevel([|ExpensiveMethodCall()|]);
                        }

                        if (GetOther()._logger.IsEnabled(LogLevel.Information))
                        {
                            GetOther().StaticLogLevel([|ExpensiveMethodCall()|]);
                        }
                    }

                    ILogger GetLogger() => _logger;

                    C GetOther() => this;

                    string ExpensiveMethodCall()
                    {
                        return "very expensive call";
                    }
                }
                """;

            await VerifyCSharpDiagnosticAsync(source);
        }

        [TestMethod]
        public async Task WrongLogLevelGuardedWorkInInstanceLoggerMessage_ReportsDiagnostic_CS()
        {
            string source = """
                using System;
                using Microsoft.Extensions.Logging;

                partial class C
                {
                    private readonly ILogger _logger;

                    [LoggerMessage(EventId = 0, Level = LogLevel.Information, Message = "Static log level `{argument}`")]
                    partial void StaticLogLevel(string argument);

                    void M()
                    {
                        if (_logger.IsEnabled(LogLevel.Critical))
                        {
                            StaticLogLevel([|ExpensiveMethodCall()|]);
                        }
                    }

                    string ExpensiveMethodCall()
                    {
                        return "very expensive call";
                    }
                }
                """;

            await VerifyCSharpDiagnosticAsync(source);
        }

        [TestMethod]
        public async Task WrongInstanceGuardedWorkInInstanceLoggerMessageWithPrimaryConstructor_ReportsDiagnostic_CS()
        {
            string source = """
                using System;
                using Microsoft.Extensions.Logging;

                partial class C(ILogger<C> logger)
                {
                    [LoggerMessage(EventId = 0, Level = LogLevel.Information, Message = "Static log level `{argument}`")]
                    partial void StaticLogLevel(string argument);

                    void M(C other)
                    {
                        if (logger.IsEnabled(LogLevel.Information))
                        {
                            other.StaticLogLevel([|ExpensiveMethodCall()|]);
                        }
                    }

                    void N(ILogger otherLogger)
                    {
                        if (otherLogger.IsEnabled(LogLevel.Information))
                        {
                            StaticLogLevel([|ExpensiveMethodCall()|]);
                        }
                    }

                    string ExpensiveMethodCall()
                    {
                        return "very expensive call";
                    }
                }
                """;

            await VerifyCSharpDiagnosticAsync(source, CodeAnalysis.CSharp.LanguageVersion.CSharp12);
        }

        [TestMethod]
        public async Task WrongInstanceGuardedWorkInInstanceLoggerMessageWithLoggerParameter_ReportsDiagnostic_CS()
        {
            string source = """
                using System;
                using Microsoft.Extensions.Logging;

                partial class C
                {
                    private readonly ILogger _logger;

                    [LoggerMessage(EventId = 0, Level = LogLevel.Information, Message = "Static log level `{argument}`")]
                    partial void StaticLogLevel(ILogger logger, string argument);

                    void M(ILogger logger)
                    {
                        if (_logger.IsEnabled(LogLevel.Information))
                        {
                            StaticLogLevel(logger, [|ExpensiveMethodCall()|]);
                        }
                    }

                    string ExpensiveMethodCall()
                    {
                        return "very expensive call";
                    }
                }
                """;

            await VerifyCSharpDiagnosticAsync(source);
        }

        [TestMethod]
        public async Task WrongInstanceGuardedWorkInStaticLoggerMessageWithLoggerArgumentFieldOnDifferentReceiver_ReportsDiagnostic_CS()
        {
            // 'other._logger' and '_logger' both resolve to the same '_logger' field symbol, but they are
            // accessed through different receivers ('other' vs. the implicit 'this'), so they are not the
            // same logger instance and the guard does not apply to the logged call.
            string source = """
                using System;
                using Microsoft.Extensions.Logging;

                static partial class Log
                {
                    [LoggerMessage(EventId = 0, Level = LogLevel.Information, Message = "Static log level `{argument}`")]
                    public static partial void StaticLogLevel(ILogger logger, string argument);
                    public static partial void StaticLogLevel(ILogger logger, string argument) { } // Normally provided by the logging source generator.
                }

                class C
                {
                    private readonly ILogger _logger;

                    void M(C other)
                    {
                        if (_logger.IsEnabled(LogLevel.Information))
                        {
                            Log.StaticLogLevel(other._logger, [|ExpensiveMethodCall()|]);
                        }
                    }

                    string ExpensiveMethodCall()
                    {
                        return "very expensive call";
                    }
                }
                """;

            await VerifyCSharpDiagnosticAsync(source);
        }

        // Boxing tests

        [TestMethod]
        public async Task ArgumentIsBoxed_ReportsDiagnostic_CS()
        {
            string source = $$"""
                using System;
                using Microsoft.Extensions.Logging;

                class C
                {
                    void M(ILogger logger, EventId eventId, Exception exception, Func<object, Exception, string> formatter)
                    {
                        logger.Log(LogLevel.Debug, eventId, [|42|], exception, formatter);
                    }
                }
                """;

            await VerifyCSharpDiagnosticAsync(source);
        }

        [TestMethod]
        public async Task ArgumentIsUnboxed_NoDiagnostic_CS()
        {
            string source = $$"""
                using System;
                using Microsoft.Extensions.Logging;

                class C
                {
                    void M(ILogger logger, EventId eventId, Exception exception, Func<int, Exception, string> formatter, object value)
                    {
                        logger.Log(LogLevel.Debug, eventId, (int)value, exception, formatter);
                    }
                }
                """;

            await VerifyCSharpDiagnosticAsync(source);
        }

        [TestMethod]
        public async Task SimpleValueTypeCast_NoDiagnostic_CS()
        {
            string source = """
                using System;
                using Microsoft.Extensions.Logging;

                class C
                {
                    void M(ILogger logger, EventId eventId, Exception exception, Func<long, Exception, string> formatter, int value)
                    {
                        logger.Log(LogLevel.Debug, eventId, (long)value, exception, formatter);
                    }
                }
                """;

            await VerifyCSharpDiagnosticAsync(source);
        }

        [TestMethod]
        public async Task ReferenceTypeCast_NoDiagnostic_CS()
        {
            string source = """
                using System;
                using Microsoft.Extensions.Logging;

                class C
                {
                    void M(ILogger logger, EventId eventId, Exception exception, Func<object, Exception, string> formatter, string value)
                    {
                        logger.Log(LogLevel.Debug, eventId, (object)value, exception, formatter);
                    }
                }
                """;

            await VerifyCSharpDiagnosticAsync(source);
        }

        [TestMethod]
        public async Task ReferenceTypeDowncast_NoDiagnostic_CS()
        {
            string source = """
                using System;
                using Microsoft.Extensions.Logging;

                class C
                {
                    void M(ILogger logger, EventId eventId, Exception exception, Func<string, Exception, string> formatter, object value)
                    {
                        logger.Log(LogLevel.Debug, eventId, (string)value, exception, formatter);
                    }
                }
                """;

            await VerifyCSharpDiagnosticAsync(source);
        }

        [TestMethod]
        public async Task BinaryOperationWithBoxing_ReportsDiagnostic_CS()
        {
            string source = """
                using System;
                using Microsoft.Extensions.Logging;

                class C
                {
                    void M(ILogger logger, EventId eventId, Exception exception, Func<string, Exception, string> formatter)
                    {
                        logger.Log(LogLevel.Debug, eventId, [|"Hello " + 42|], exception, formatter);
                    }
                }
                """;

            await VerifyCSharpDiagnosticAsync(source);
        }

        [TestMethod]
        public async Task ImplicitBoxingParamsArrayCreation_ReportsDiagnostic_CS()
        {
            string source = """
                using System;
                using Microsoft.Extensions.Logging;

                class C
                {
                    void M(ILogger logger)
                    {
                        [|logger.LogInformation("Test: {Number1} and {Number2}", 1, 2)|];
                    }
                }
                """;

            await VerifyCSharpDiagnosticAsync(source);
        }

        // VB tests

        [TestMethod]
        public async Task LiteralInLog_NoDiagnostic_VB()
        {
            string source = """
                Imports System
                Imports Microsoft.Extensions.Logging

                Class C
                    Sub M(logger As ILogger, eventId As EventId, exception As Exception, formatter As Func(Of String, Exception, String))
                        logger.Log(LogLevel.Trace, eventId, "literal", exception, formatter)

                        logger.Log(LogLevel.Debug, "literal")
                        logger.Log(LogLevel.Information, eventId, "literal")
                        logger.Log(LogLevel.Warning, exception, "literal")
                        logger.Log(LogLevel.[Error], eventId, exception, "literal")
                    End Sub
                End Class
                """;

            await VerifyBasicDiagnosticAsync(source);
        }

        [TestMethod]
        [DynamicData(nameof(LogLevels))]
        public async Task LiteralInLogNamed_NoDiagnostic_VB(string logLevel)
        {
            string source = $$"""
                Imports System
                Imports Microsoft.Extensions.Logging
                
                Class C
                    Sub M(logger As ILogger, eventId As EventId, exception As Exception, formatter As Func(Of String, Exception, String))
                        logger.Log{{logLevel}}("literal")
                        logger.Log{{logLevel}}(eventId, "literal")
                        logger.Log{{logLevel}}(exception, "literal")
                        logger.Log{{logLevel}}(eventId, exception, "literal")
                    End Sub
                End Class
                """;

            await VerifyBasicDiagnosticAsync(source);
        }

        [TestMethod]
        public async Task LiteralInLoggerMessage_NoDiagnostic_VB()
        {
            string source = """
                Imports System
                Imports System.Runtime.CompilerServices
                Imports Microsoft.Extensions.Logging

                Partial Module C
                	<Extension>
                	<LoggerMessage(EventId:=0, Level:=LogLevel.Information, Message:="Static log level `{argument}`")>
                	Partial Private Sub StaticLogLevel(logger As ILogger, argument As String)
                	End Sub

                	<Extension>
                	<LoggerMessage(EventId:=1, Message:="Dynamic log level `{argument}`")>
                	Partial Private Sub DynamicLogLevel(logger As ILogger, level As LogLevel, argument As String)
                	End Sub

                	Sub M(logger As ILogger)
                		logger.StaticLogLevel("literal")
                		logger.DynamicLogLevel(LogLevel.Debug, "literal")
                	End Sub
                End Module
                """;

            await VerifyBasicDiagnosticAsync(source);
        }

        [TestMethod]
        public async Task LocalInLog_NoDiagnostic_VB()
        {
            string source = """
                Imports System
                Imports Microsoft.Extensions.Logging

                Class C
                    Sub M(logger As ILogger, eventId As EventId, exception As Exception, formatter As Func(Of String, Exception, String))
                        Dim local As String = "local"

                        logger.Log(LogLevel.Trace, eventId, local, exception, formatter)

                        logger.Log(LogLevel.Debug, local)
                        logger.Log(LogLevel.Information, eventId, local)
                        logger.Log(LogLevel.Warning, exception, local)
                        logger.Log(LogLevel.[Error], eventId, exception, local)
                    End Sub
                End Class
                
                """;

            await VerifyBasicDiagnosticAsync(source);
        }

        [TestMethod]
        [DynamicData(nameof(LogLevels))]
        public async Task LocalInLogNamed_NoDiagnostic_VB(string logLevel)
        {
            string source = $$"""
                Imports System
                Imports Microsoft.Extensions.Logging
                
                Class C
                    Sub M(logger As ILogger, eventId As EventId, exception As Exception, formatter As Func(Of String, Exception, String))
                        Dim local As String = "local"

                        logger.Log{{logLevel}}("literal")
                        logger.Log{{logLevel}}(eventId, "literal")
                        logger.Log{{logLevel}}(exception, "literal")
                        logger.Log{{logLevel}}(eventId, exception, "literal")
                    End Sub
                End Class
                """;

            await VerifyBasicDiagnosticAsync(source);
        }

        [TestMethod]
        public async Task LocalInLoggerMessage_NoDiagnostic_VB()
        {
            string source = """
                Imports System
                Imports System.Runtime.CompilerServices
                Imports Microsoft.Extensions.Logging
                
                Partial Module C
                	<Extension>
                	<LoggerMessage(EventId:=0, Level:=LogLevel.Information, Message:="Static log level `{argument}`")>
                	Partial Private Sub StaticLogLevel(logger As ILogger, argument As String)
                	End Sub
                
                	<Extension>
                	<LoggerMessage(EventId:=1, Message:="Dynamic log level `{argument}`")>
                	Partial Private Sub DynamicLogLevel(logger As ILogger, level As LogLevel, argument As String)
                	End Sub
                
                	Sub M(logger As ILogger)
                        Dim local As String = "local"

                        logger.StaticLogLevel(local)
                        logger.DynamicLogLevel(LogLevel.Debug, local)
                	End Sub
                End Module
                """;

            await VerifyBasicDiagnosticAsync(source);
        }

        [TestMethod]
        public async Task FieldInLog_NoDiagnostic_VB()
        {
            string source = """
                Imports System
                Imports Microsoft.Extensions.Logging

                Class C
                    Private _field As String

                    Sub M(logger As ILogger, eventId As EventId, exception As Exception, formatter As Func(Of String, Exception, String))
                        logger.Log(LogLevel.Trace, eventId, _field, exception, formatter)

                        logger.Log(LogLevel.Debug, _field)
                        logger.Log(LogLevel.Information, eventId, _field)
                        logger.Log(LogLevel.Warning, exception, _field)
                        logger.Log(LogLevel.[Error], eventId, exception, _field)
                    End Sub
                End Class
                
                """;

            await VerifyBasicDiagnosticAsync(source);
        }

        [TestMethod]
        [DynamicData(nameof(LogLevels))]
        public async Task FieldInLogNamed_NoDiagnostic_VB(string logLevel)
        {
            string source = $$"""
                Imports System
                Imports Microsoft.Extensions.Logging
                
                Class C
                    Private _field As String

                    Sub M(logger As ILogger, eventId As EventId, exception As Exception, formatter As Func(Of String, Exception, String))
                        logger.Log{{logLevel}}(_field)
                        logger.Log{{logLevel}}(eventId, _field)
                        logger.Log{{logLevel}}(exception, _field)
                        logger.Log{{logLevel}}(eventId, exception, _field)
                    End Sub
                End Class
                """;

            await VerifyBasicDiagnosticAsync(source);
        }

        [TestMethod]
        public async Task FieldInLoggerMessage_NoDiagnostic_VB()
        {
            string source = """
                Imports System
                Imports System.Runtime.CompilerServices
                Imports Microsoft.Extensions.Logging
                
                Partial Module C
                    Private _field As String

                	<Extension>
                	<LoggerMessage(EventId:=0, Level:=LogLevel.Information, Message:="Static log level `{argument}`")>
                	Partial Private Sub StaticLogLevel(logger As ILogger, argument As String)
                	End Sub
                
                	<Extension>
                	<LoggerMessage(EventId:=1, Message:="Dynamic log level `{argument}`")>
                	Partial Private Sub DynamicLogLevel(logger As ILogger, level As LogLevel, argument As String)
                	End Sub
                
                	Sub M(logger As ILogger)
                        logger.StaticLogLevel(_field)
                        logger.DynamicLogLevel(LogLevel.Debug, _field)
                	End Sub
                End Module
                """;

            await VerifyBasicDiagnosticAsync(source);
        }

        [TestMethod]
        public async Task PropertyInLog_NoDiagnostic_VB()
        {
            string source = """
                Imports System
                Imports Microsoft.Extensions.Logging

                Class C
                    Public Property [Property] As String

                    Sub M(logger As ILogger, eventId As EventId, exception As Exception, formatter As Func(Of String, Exception, String))
                        logger.Log(LogLevel.Trace, eventId, [Property], exception, formatter)

                        logger.Log(LogLevel.Debug, [Property])
                        logger.Log(LogLevel.Information, eventId, [Property])
                        logger.Log(LogLevel.Warning, exception, [Property])
                        logger.Log(LogLevel.[Error], eventId, exception, [Property])
                    End Sub
                End Class
                """;

            await VerifyBasicDiagnosticAsync(source);
        }

        [TestMethod]
        [DynamicData(nameof(LogLevels))]
        public async Task PropertyInLogNamed_NoDiagnostic_VB(string logLevel)
        {
            string source = $$"""
                Imports System
                Imports Microsoft.Extensions.Logging
                
                Class C
                    Public Property [Property] As String

                    Sub M(logger As ILogger, eventId As EventId, exception As Exception, formatter As Func(Of String, Exception, String))
                        logger.Log{{logLevel}}([Property])
                        logger.Log{{logLevel}}(eventId, [Property])
                        logger.Log{{logLevel}}(exception, [Property])
                        logger.Log{{logLevel}}(eventId, exception, [Property])
                    End Sub
                End Class
                """;

            await VerifyBasicDiagnosticAsync(source);
        }

        [TestMethod]
        public async Task PropertyInLoggerMessage_NoDiagnostic_VB()
        {
            string source = """
                Imports System
                Imports System.Runtime.CompilerServices
                Imports Microsoft.Extensions.Logging
                
                Partial Module C
                    Public Property [Property] As String

                	<Extension>
                	<LoggerMessage(EventId:=0, Level:=LogLevel.Information, Message:="Static log level `{argument}`")>
                	Partial Private Sub StaticLogLevel(logger As ILogger, argument As String)
                	End Sub
                
                	<Extension>
                	<LoggerMessage(EventId:=1, Message:="Dynamic log level `{argument}`")>
                	Partial Private Sub DynamicLogLevel(logger As ILogger, level As LogLevel, argument As String)
                	End Sub
                
                	Sub M(logger As ILogger)
                        logger.StaticLogLevel([Property])
                        logger.DynamicLogLevel(LogLevel.Debug, [Property])
                	End Sub
                End Module
                """;

            await VerifyBasicDiagnosticAsync(source);
        }

        [TestMethod]
        public async Task IndexerInLog_NoDiagnostic_VB()
        {
            string source = """
                Imports System
                Imports System.Collections.Generic
                Imports Microsoft.Extensions.Logging

                Class C
                    Private _messages As Dictionary(Of LogLevel, String)

                    Sub M(logger As ILogger, eventId As EventId, exception As Exception, formatter As Func(Of String, Exception, String))
                        logger.Log(LogLevel.Trace, eventId, _messages(LogLevel.Trace), exception, formatter)

                        logger.Log(LogLevel.Debug, _messages(LogLevel.Debug))
                        logger.Log(LogLevel.Information, eventId, _messages(LogLevel.Information))
                        logger.Log(LogLevel.Warning, exception, _messages(LogLevel.Warning))
                        logger.Log(LogLevel.[Error], eventId, exception, _messages(LogLevel.[Error]))
                    End Sub
                End Class
                """;

            await VerifyBasicDiagnosticAsync(source);
        }

        [TestMethod]
        [DynamicData(nameof(LogLevels))]
        public async Task IndexerInLogNamed_NoDiagnostic_VB(string logLevel)
        {
            string source = $$"""
                Imports System
                Imports System.Collections.Generic
                Imports Microsoft.Extensions.Logging
                
                Class C
                    Private _messages As Dictionary(Of LogLevel, String)

                    Sub M(logger As ILogger, eventId As EventId, exception As Exception, formatter As Func(Of String, Exception, String))
                        logger.Log{{logLevel}}(_messages(LogLevel.{{logLevel}}))
                        logger.Log{{logLevel}}(eventId, _messages(LogLevel.{{logLevel}}))
                        logger.Log{{logLevel}}(exception, _messages(LogLevel.{{logLevel}}))
                        logger.Log{{logLevel}}(eventId, exception, _messages(LogLevel.{{logLevel}}))
                    End Sub
                End Class
                """;

            await VerifyBasicDiagnosticAsync(source);
        }

        [TestMethod]
        public async Task IndexerInLoggerMessage_NoDiagnostic_VB()
        {
            string source = """
                Imports System
                Imports System.Collections.Generic
                Imports System.Runtime.CompilerServices
                Imports Microsoft.Extensions.Logging
                
                Partial Module C
                    Private _messages As Dictionary(Of LogLevel, String)

                	<Extension>
                	<LoggerMessage(EventId:=0, Level:=LogLevel.Information, Message:="Static log level `{argument}`")>
                	Partial Private Sub StaticLogLevel(logger As ILogger, argument As String)
                	End Sub
                
                	<Extension>
                	<LoggerMessage(EventId:=1, Message:="Dynamic log level `{argument}`")>
                	Partial Private Sub DynamicLogLevel(logger As ILogger, level As LogLevel, argument As String)
                	End Sub
                
                	Sub M(logger As ILogger)
                        logger.StaticLogLevel(_messages(LogLevel.Information))
                        logger.DynamicLogLevel(LogLevel.Debug, _messages(LogLevel.Debug))
                	End Sub
                End Module
                """;

            await VerifyBasicDiagnosticAsync(source);
        }

        [TestMethod]
        public async Task ArrayIndexerInLog_NoDiagnostic_VB()
        {
            string source = """
                Imports System
                Imports Microsoft.Extensions.Logging

                Class C
                    Private _messages As String()

                    Sub M(logger As ILogger, eventId As EventId, exception As Exception, formatter As Func(Of String, Exception, String))
                        logger.Log(LogLevel.Trace, eventId, _messages(0), exception, formatter)

                        logger.Log(LogLevel.Debug, _messages(0))
                        logger.Log(LogLevel.Information, eventId, _messages(0))
                        logger.Log(LogLevel.Warning, exception, _messages(0))
                        logger.Log(LogLevel.[Error], eventId, exception, _messages(0))
                    End Sub
                End Class
                
                """;

            await VerifyBasicDiagnosticAsync(source);
        }

        [TestMethod]
        [DynamicData(nameof(LogLevels))]
        public async Task ArrayIndexerInLogNamed_NoDiagnostic_VB(string logLevel)
        {
            string source = $$"""
                Imports System
                Imports Microsoft.Extensions.Logging
                
                Class C
                    Private _messages As String()

                    Sub M(logger As ILogger, eventId As EventId, exception As Exception, formatter As Func(Of String, Exception, String))
                        logger.Log{{logLevel}}(_messages(0))
                        logger.Log{{logLevel}}(eventId, _messages(0))
                        logger.Log{{logLevel}}(exception, _messages(0))
                        logger.Log{{logLevel}}(eventId, exception, _messages(0))
                    End Sub
                End Class
                """;

            await VerifyBasicDiagnosticAsync(source);
        }

        [TestMethod]
        public async Task ArrayIndexerInLoggerMessage_NoDiagnostic_VB()
        {
            string source = """
                Imports System
                Imports System.Runtime.CompilerServices
                Imports Microsoft.Extensions.Logging
                
                Partial Module C
                    Private _messages As String()

                	<Extension>
                	<LoggerMessage(EventId:=0, Level:=LogLevel.Information, Message:="Static log level `{argument}`")>
                	Partial Private Sub StaticLogLevel(logger As ILogger, argument As String)
                	End Sub
                
                	<Extension>
                	<LoggerMessage(EventId:=1, Message:="Dynamic log level `{argument}`")>
                	Partial Private Sub DynamicLogLevel(logger As ILogger, level As LogLevel, argument As String)
                	End Sub
                
                	Sub M(logger As ILogger)
                        logger.StaticLogLevel(_messages(0))
                        logger.DynamicLogLevel(LogLevel.Debug, _messages(0))
                	End Sub
                End Module
                """;

            await VerifyBasicDiagnosticAsync(source);
        }

        [TestMethod]
        public async Task ConditionalAccessInLog_NoDiagnostic_VB()
        {
            string source = """
                Imports System
                Imports Microsoft.Extensions.Logging

                Class C
                    Sub M(logger As ILogger, eventId As EventId, exception As Exception, formatter As Func(Of String, Exception, String))
                        logger.Log(LogLevel.Trace, eventId, exception?.Message, exception, formatter)

                        logger.Log(LogLevel.Debug, exception?.Message)
                        logger.Log(LogLevel.Information, eventId, exception?.Message)
                        logger.Log(LogLevel.Warning, exception, exception?.Message)
                        logger.Log(LogLevel.[Error], eventId, exception, exception?.Message)
                    End Sub
                End Class
                """;

            await VerifyBasicDiagnosticAsync(source);
        }

        [TestMethod]
        [DynamicData(nameof(LogLevels))]
        public async Task ConditionalAccessInLogNamed_NoDiagnostic_VB(string logLevel)
        {
            string source = $$"""
                Imports System
                Imports Microsoft.Extensions.Logging
                
                Class C
                    Sub M(logger As ILogger, eventId As EventId, exception As Exception, formatter As Func(Of String, Exception, String))
                        logger.Log{{logLevel}}(exception?.Message)
                        logger.Log{{logLevel}}(eventId, exception?.Message)
                        logger.Log{{logLevel}}(exception, exception?.Message)
                        logger.Log{{logLevel}}(eventId, exception, exception?.Message)
                    End Sub
                End Class
                """;

            await VerifyBasicDiagnosticAsync(source);
        }

        [TestMethod]
        public async Task ConditionalAccessInLoggerMessage_NoDiagnostic_VB()
        {
            string source = """
                Imports System
                Imports System.Runtime.CompilerServices
                Imports Microsoft.Extensions.Logging
                
                Partial Module C
                	<Extension>
                	<LoggerMessage(EventId:=0, Level:=LogLevel.Information, Message:="Static log level `{argument}`")>
                	Partial Private Sub StaticLogLevel(logger As ILogger, argument As String)
                	End Sub
                
                	<Extension>
                	<LoggerMessage(EventId:=1, Message:="Dynamic log level `{argument}`")>
                	Partial Private Sub DynamicLogLevel(logger As ILogger, level As LogLevel, argument As String)
                	End Sub
                
                	Sub M(logger As ILogger, exception As Exception)
                        logger.StaticLogLevel(exception?.Message)
                        logger.DynamicLogLevel(LogLevel.Debug, exception?.Message)
                	End Sub
                End Module
                """;

            await VerifyBasicDiagnosticAsync(source);
        }

        [TestMethod]
        public async Task BinaryOperationInLog_NoDiagnostic_VB()
        {
            string source = """
                Imports System
                Imports Microsoft.Extensions.Logging

                Class C
                    Sub M(logger As ILogger, eventId As EventId, exception As Exception, formatter As Func(Of Integer, Exception, String))
                        logger.Log(LogLevel.Debug, eventId, 4 + 2, exception, formatter)
                    End Sub
                End Class
                """;

            await VerifyBasicDiagnosticAsync(source);
        }

        [TestMethod]
        [DynamicData(nameof(LogLevels))]
        public async Task BinaryOperationInLogNamed_NoDiagnostic_VB(string logLevel)
        {
            string source = $$"""
                Imports System
                Imports Microsoft.Extensions.Logging
                
                Class C
                    Sub M(logger As ILogger, eventId As EventId, exception As Exception)
                        logger.Log{{logLevel}}("4" + "2")
                        logger.Log{{logLevel}}(eventId, "4" + "2")
                        logger.Log{{logLevel}}(exception, "4" + "2")
                        logger.Log{{logLevel}}(eventId, exception, "4" + "2")
                    End Sub
                End Class
                """;

            await VerifyBasicDiagnosticAsync(source);
        }

        [TestMethod]
        public async Task BinaryOperationInLoggerMessage_NoDiagnostic_VB()
        {
            string source = """
                Imports System
                Imports System.Runtime.CompilerServices
                Imports Microsoft.Extensions.Logging
                
                Partial Module C
                	<Extension>
                	<LoggerMessage(EventId:=0, Level:=LogLevel.Information, Message:="Static log level `{argument}`")>
                	Partial Private Sub StaticLogLevel(logger As ILogger, argument As String)
                	End Sub
                
                	<Extension>
                	<LoggerMessage(EventId:=1, Message:="Dynamic log level `{argument}`")>
                	Partial Private Sub DynamicLogLevel(logger As ILogger, level As LogLevel, argument As String)
                	End Sub
                
                	Sub M(logger As ILogger)
                        logger.StaticLogLevel("4" + "2")
                        logger.DynamicLogLevel(LogLevel.Debug, "4" + "2")
                	End Sub
                End Module
                """;

            await VerifyBasicDiagnosticAsync(source);
        }

        [TestMethod]
        public async Task CoalesceOperationInLog_NoDiagnostic_VB()
        {
            string source = """
                Imports System
                Imports Microsoft.Extensions.Logging

                Class C
                    Sub M(logger As ILogger, eventId As EventId, exception As Exception, formatter As Func(Of Object, Exception, String), message As String)
                        logger.Log(LogLevel.Debug, eventId, If(message, "null"), exception, formatter)

                        logger.Log(LogLevel.Debug, If(message, "null"))
                        logger.Log(LogLevel.Information, eventId, If(message, "null"))
                        logger.Log(LogLevel.Warning, exception, If(message, "null"))
                        logger.Log(LogLevel.[Error], eventId, exception, If(message, "null"))
                    End Sub
                End Class
                """;

            await VerifyBasicDiagnosticAsync(source);
        }

        [TestMethod]
        [DynamicData(nameof(LogLevels))]
        public async Task CoalesceOperationInLogNamed_NoDiagnostic_VB(string logLevel)
        {
            string source = $$"""
                Imports System
                Imports Microsoft.Extensions.Logging
                
                Class C
                    Sub M(logger As ILogger, eventId As EventId, exception As Exception, message As String)
                        logger.Log{{logLevel}}(If(message, "null"))
                        logger.Log{{logLevel}}(eventId, If(message, "null"))
                        logger.Log{{logLevel}}(exception, If(message, "null"))
                        logger.Log{{logLevel}}(eventId, exception, If(message, "null"))
                    End Sub
                End Class
                """;

            await VerifyBasicDiagnosticAsync(source);
        }

        [TestMethod]
        public async Task CoalesceOperationInLoggerMessage_NoDiagnostic_VB()
        {
            string source = """
                Imports System
                Imports System.Runtime.CompilerServices
                Imports Microsoft.Extensions.Logging
                
                Partial Module C
                	<Extension>
                	<LoggerMessage(EventId:=0, Level:=LogLevel.Information, Message:="Static log level `{argument}`")>
                	Partial Private Sub StaticLogLevel(logger As ILogger, argument As String)
                	End Sub
                
                	<Extension>
                	<LoggerMessage(EventId:=1, Message:="Dynamic log level `{argument}`")>
                	Partial Private Sub DynamicLogLevel(logger As ILogger, level As LogLevel, argument As String)
                	End Sub
                
                	Sub M(logger As ILogger, message As String)
                        logger.StaticLogLevel(If(message, "null"))
                        logger.DynamicLogLevel(LogLevel.Debug, If(message, "null"))
                	End Sub
                End Module
                """;

            await VerifyBasicDiagnosticAsync(source);
        }

        [TestMethod]
        public async Task IsTypeOperationInLog_NoDiagnostic_VB()
        {
            string source = """
                Imports System
                Imports Microsoft.Extensions.Logging

                Class C
                    Sub M(logger As ILogger, eventId As EventId, exception As Exception, formatter As Func(Of Boolean, Exception, String), input As Object)
                        logger.Log(LogLevel.Debug, eventId, TypeOf input Is Exception, exception, formatter)
                    End Sub
                End Class
                """;

            await VerifyBasicDiagnosticAsync(source);
        }

        [TestMethod]
        public async Task IsTypeOperationInLoggerMessage_NoDiagnostic_VB()
        {
            string source = """
                Imports System
                Imports System.Runtime.CompilerServices
                Imports Microsoft.Extensions.Logging
                
                Partial Module C
                	<Extension>
                	<LoggerMessage(EventId:=0, Level:=LogLevel.Information, Message:="Static log level `{argument}`")>
                	Partial Private Sub StaticLogLevel(logger As ILogger, argument As Boolean)
                	End Sub
                
                	<Extension>
                	<LoggerMessage(EventId:=1, Message:="Dynamic log level `{argument}`")>
                	Partial Private Sub DynamicLogLevel(logger As ILogger, level As LogLevel, argument As Boolean)
                	End Sub
                
                	Sub M(logger As ILogger, input As Object)
                        logger.StaticLogLevel(TypeOf input Is Exception)
                        logger.DynamicLogLevel(LogLevel.Debug, TypeOf input Is Exception)
                	End Sub
                End Module
                """;

            await VerifyBasicDiagnosticAsync(source);
        }

        [TestMethod]
        public async Task NameOfOperationInLog_NoDiagnostic_VB()
        {
            string source = """
                Imports System
                Imports Microsoft.Extensions.Logging

                Class C
                    Sub M(logger As ILogger, eventId As EventId, exception As Exception, formatter As Func(Of String, Exception, String))
                        logger.Log(LogLevel.Debug, eventId, NameOf(logger), exception, formatter)

                        logger.Log(LogLevel.Debug, NameOf(logger))
                        logger.Log(LogLevel.Information, eventId, NameOf(logger))
                        logger.Log(LogLevel.Warning, exception, NameOf(logger))
                        logger.Log(LogLevel.[Error], eventId, exception, NameOf(logger))
                    End Sub
                End Class
                """;

            await VerifyBasicDiagnosticAsync(source);
        }

        [TestMethod]
        [DynamicData(nameof(LogLevels))]
        public async Task NameOfOperationInLogNamed_NoDiagnostic_VB(string logLevel)
        {
            string source = $$"""
                Imports System
                Imports Microsoft.Extensions.Logging
                
                Class C
                    Sub M(logger As ILogger, eventId As EventId, exception As Exception)
                        logger.Log{{logLevel}}(NameOf(logger))
                        logger.Log{{logLevel}}(eventId, NameOf(logger))
                        logger.Log{{logLevel}}(exception, NameOf(logger))
                        logger.Log{{logLevel}}(eventId, exception, NameOf(logger))
                    End Sub
                End Class
                """;

            await VerifyBasicDiagnosticAsync(source);
        }

        [TestMethod]
        public async Task NameOfOperationInLoggerMessage_NoDiagnostic_VB()
        {
            string source = """
                Imports System
                Imports System.Runtime.CompilerServices
                Imports Microsoft.Extensions.Logging
                
                Partial Module C
                	<Extension>
                	<LoggerMessage(EventId:=0, Level:=LogLevel.Information, Message:="Static log level `{argument}`")>
                	Partial Private Sub StaticLogLevel(logger As ILogger, argument As String)
                	End Sub
                
                	<Extension>
                	<LoggerMessage(EventId:=1, Message:="Dynamic log level `{argument}`")>
                	Partial Private Sub DynamicLogLevel(logger As ILogger, level As LogLevel, argument As String)
                	End Sub
                
                	Sub M(logger As ILogger)
                        logger.StaticLogLevel(NameOf(logger))
                        logger.DynamicLogLevel(LogLevel.Debug, NameOf(logger))
                	End Sub
                End Module
                """;

            await VerifyBasicDiagnosticAsync(source);
        }

        [TestMethod]
        public async Task ObjectCreationOperationValueTypeInLog_NoDiagnostic_VB()
        {
            string source = """
                Imports System
                Imports Microsoft.Extensions.Logging

                Class C
                    Sub M(logger As ILogger, eventId As EventId, exception As Exception, formatter As Func(Of TimeSpan, Exception, String))
                        logger.Log(LogLevel.Debug, eventId, New TimeSpan(), exception, formatter)
                    End Sub
                End Class
                """;

            await VerifyBasicDiagnosticAsync(source);
        }

        [TestMethod]
        public async Task ObjectCreationOperationValueTypeInLoggerMessage_NoDiagnostic_VB()
        {
            string source = """
                Imports System
                Imports System.Runtime.CompilerServices
                Imports Microsoft.Extensions.Logging
                
                Partial Module C
                	<Extension>
                	<LoggerMessage(EventId:=0, Level:=LogLevel.Information, Message:="Static log level `{argument}`")>
                	Partial Private Sub StaticLogLevel(logger As ILogger, argument As TimeSpan)
                	End Sub
                
                	<Extension>
                	<LoggerMessage(EventId:=1, Message:="Dynamic log level `{argument}`")>
                	Partial Private Sub DynamicLogLevel(logger As ILogger, level As LogLevel, argument As TimeSpan)
                	End Sub
                
                	Sub M(logger As ILogger)
                        logger.StaticLogLevel(New TimeSpan())
                        logger.DynamicLogLevel(LogLevel.Debug, New TimeSpan())
                	End Sub
                End Module
                """;

            await VerifyBasicDiagnosticAsync(source);
        }

        [TestMethod]
        public async Task TypeOfOperationInLog_NoDiagnostic_VB()
        {
            string source = """
                Imports System
                Imports Microsoft.Extensions.Logging

                Class C
                    Sub M(logger As ILogger, eventId As EventId, exception As Exception, formatter As Func(Of Type, Exception, String))
                        logger.Log(LogLevel.Debug, eventId, GetType(Integer), exception, formatter)
                    End Sub
                End Class
                """;

            await VerifyBasicDiagnosticAsync(source);
        }

        [TestMethod]
        public async Task TypeOfOperationInLoggerMessage_NoDiagnostic_VB()
        {
            string source = """
                Imports System
                Imports System.Runtime.CompilerServices
                Imports Microsoft.Extensions.Logging
                
                Partial Module C
                	<Extension>
                	<LoggerMessage(EventId:=0, Level:=LogLevel.Information, Message:="Static log level `{argument}`")>
                	Partial Private Sub StaticLogLevel(logger As ILogger, argument As Type)
                	End Sub
                
                	<Extension>
                	<LoggerMessage(EventId:=1, Message:="Dynamic log level `{argument}`")>
                	Partial Private Sub DynamicLogLevel(logger As ILogger, level As LogLevel, argument As Type)
                	End Sub
                
                	Sub M(logger As ILogger)
                        logger.StaticLogLevel(GetType(Integer))
                        logger.DynamicLogLevel(LogLevel.Debug, GetType(Integer))
                	End Sub
                End Module
                """;

            await VerifyBasicDiagnosticAsync(source);
        }

        [TestMethod]
        public async Task UnaryOperationInLog_NoDiagnostic_VB()
        {
            string source = """
                Imports System
                Imports Microsoft.Extensions.Logging

                Class C
                    Sub M(logger As ILogger, eventId As EventId, exception As Exception, formatter As Func(Of Boolean, Exception, String), input As Boolean)
                        logger.Log(LogLevel.Debug, eventId, Not input, exception, formatter)
                    End Sub
                End Class
                """;

            await VerifyBasicDiagnosticAsync(source);
        }

        [TestMethod]
        public async Task UnaryOperationInLoggerMessage_NoDiagnostic_VB()
        {
            string source = """
                Imports System
                Imports System.Runtime.CompilerServices
                Imports Microsoft.Extensions.Logging
                
                Partial Module C
                	<Extension>
                	<LoggerMessage(EventId:=0, Level:=LogLevel.Information, Message:="Static log level `{argument}`")>
                	Partial Private Sub StaticLogLevel(logger As ILogger, argument As Boolean)
                	End Sub
                
                	<Extension>
                	<LoggerMessage(EventId:=1, Message:="Dynamic log level `{argument}`")>
                	Partial Private Sub DynamicLogLevel(logger As ILogger, level As LogLevel, argument As Boolean)
                	End Sub
                
                	Sub M(logger As ILogger, input As Boolean)
                        logger.StaticLogLevel(Not input)
                        logger.DynamicLogLevel(LogLevel.Debug, Not input)
                	End Sub
                End Module
                """;

            await VerifyBasicDiagnosticAsync(source);
        }

        [TestMethod]
        public async Task InterpolatedStringOperationLiteralInLog_ReportsDiagnostic_VB()
        {
            string source = """
                Imports System
                Imports Microsoft.Extensions.Logging

                Class C
                    Sub M(logger As ILogger, eventId As EventId, exception As Exception, formatter As Func(Of String, Exception, String))
                        logger.Log(LogLevel.Debug, eventId, $"literal", exception, formatter)

                        logger.Log(LogLevel.Debug, $"literal")
                        logger.Log(LogLevel.Information, eventId, $"literal")
                        logger.Log(LogLevel.Warning, exception, $"literal")
                        logger.Log(LogLevel.[Error], eventId, exception, $"literal")
                    End Sub
                End Class
                """;

            await VerifyBasicDiagnosticAsync(source);
        }

        [TestMethod]
        [DynamicData(nameof(LogLevels))]
        public async Task InterpolatedStringOperationLiteralInLogNamed_NoDiagnostic_VB(string logLevel)
        {
            string source = $$"""
                Imports System
                Imports Microsoft.Extensions.Logging
                
                Class C
                    Sub M(logger As ILogger, eventId As EventId, exception As Exception)
                        logger.Log{{logLevel}}($"literal")
                        logger.Log{{logLevel}}(eventId, $"literal")
                        logger.Log{{logLevel}}(exception, $"literal")
                        logger.Log{{logLevel}}(eventId, exception, $"literal")
                    End Sub
                End Class
                """;

            await VerifyBasicDiagnosticAsync(source);
        }

        [TestMethod]
        public async Task InterpolatedStringOperationLiteralInLoggerMessage_NoDiagnostic_VB()
        {
            string source = """
                Imports System
                Imports System.Runtime.CompilerServices
                Imports Microsoft.Extensions.Logging
                
                Partial Module C
                	<Extension>
                	<LoggerMessage(EventId:=0, Level:=LogLevel.Information, Message:="Static log level `{argument}`")>
                	Partial Private Sub StaticLogLevel(logger As ILogger, argument As String)
                	End Sub
                
                	<Extension>
                	<LoggerMessage(EventId:=1, Message:="Dynamic log level `{argument}`")>
                	Partial Private Sub DynamicLogLevel(logger As ILogger, level As LogLevel, argument As String)
                	End Sub
                
                	Sub M(logger As ILogger)
                        logger.StaticLogLevel($"literal")
                        logger.DynamicLogLevel(LogLevel.Debug, $"literal")
                	End Sub
                End Module
                """;

            await VerifyBasicDiagnosticAsync(source);
        }

        [TestMethod]
        public async Task InterpolatedStringOperationConstantInLog_ReportsDiagnostic_VB()
        {
            string source = """
                Imports System
                Imports Microsoft.Extensions.Logging

                Class C
                    Sub M(logger As ILogger, eventId As EventId, exception As Exception, formatter As Func(Of String, Exception, String))
                        Const constant As String = "constant"

                        logger.Log(LogLevel.Debug, eventId, $"{constant}", exception, formatter)

                        logger.Log(LogLevel.Debug, $"{constant}")
                        logger.Log(LogLevel.Information, eventId, $"{constant}")
                        logger.Log(LogLevel.Warning, exception, $"{constant}")
                        logger.Log(LogLevel.[Error], eventId, exception, $"{constant}")
                    End Sub
                End Class
                """;

            await VerifyBasicDiagnosticAsync(source);
        }

        [TestMethod]
        [DynamicData(nameof(LogLevels))]
        public async Task InterpolatedStringOperationConstantInLogNamed_NoDiagnostic_VB(string logLevel)
        {
            string source = $$"""
                Imports System
                Imports Microsoft.Extensions.Logging
                
                Class C
                    Sub M(logger As ILogger, eventId As EventId, exception As Exception)
                        Const constant As String = "constant"

                        logger.Log{{logLevel}}($"{constant}")
                        logger.Log{{logLevel}}(eventId, $"{constant}")
                        logger.Log{{logLevel}}(exception, $"{constant}")
                        logger.Log{{logLevel}}(eventId, exception, $"{constant}")
                    End Sub
                End Class
                """;

            await VerifyBasicDiagnosticAsync(source);
        }

        [TestMethod]
        public async Task InterpolatedStringOperationConstantInLoggerMessage_NoDiagnostic_VB()
        {
            string source = """
                Imports System
                Imports System.Runtime.CompilerServices
                Imports Microsoft.Extensions.Logging
                
                Partial Module C
                	<Extension>
                	<LoggerMessage(EventId:=0, Level:=LogLevel.Information, Message:="Static log level `{argument}`")>
                	Partial Private Sub StaticLogLevel(logger As ILogger, argument As String)
                	End Sub
                
                	<Extension>
                	<LoggerMessage(EventId:=1, Message:="Dynamic log level `{argument}`")>
                	Partial Private Sub DynamicLogLevel(logger As ILogger, level As LogLevel, argument As String)
                	End Sub
                
                	Sub M(logger As ILogger)
                        Const constant As String = "constant"

                        logger.StaticLogLevel($"{constant}")
                        logger.DynamicLogLevel(LogLevel.Debug, $"{constant}")
                	End Sub
                End Module
                """;

            await VerifyBasicDiagnosticAsync(source);
        }

        [TestMethod]
        public async Task InterpolatedStringOperationNameOfInLog_ReportsDiagnostic_VB()
        {
            string source = """
                Imports System
                Imports Microsoft.Extensions.Logging

                Class C
                    Sub M(logger As ILogger, eventId As EventId, exception As Exception, formatter As Func(Of String, Exception, String))
                        logger.Log(LogLevel.Debug, eventId, $"logger name: {NameOf(logger)}", exception, formatter)

                        logger.Log(LogLevel.Debug, $"logger name: {NameOf(logger)}")
                        logger.Log(LogLevel.Information, eventId, $"logger name: {NameOf(logger)}")
                        logger.Log(LogLevel.Warning, exception, $"logger name: {NameOf(logger)}")
                        logger.Log(LogLevel.[Error], eventId, exception, $"logger name: {NameOf(logger)}")
                    End Sub
                End Class
                """;

            await VerifyBasicDiagnosticAsync(source);
        }

        [TestMethod]
        [DynamicData(nameof(LogLevels))]
        public async Task InterpolatedStringOperationNameOfInLogNamed_NoDiagnostic_VB(string logLevel)
        {
            string source = $$"""
                Imports System
                Imports Microsoft.Extensions.Logging
                
                Class C
                    Sub M(logger As ILogger, eventId As EventId, exception As Exception)
                        logger.Log{{logLevel}}($"logger name: {NameOf(logger)}")
                        logger.Log{{logLevel}}(eventId, $"logger name: {NameOf(logger)}")
                        logger.Log{{logLevel}}(exception, $"logger name: {NameOf(logger)}")
                        logger.Log{{logLevel}}(eventId, exception, $"logger name: {NameOf(logger)}")
                    End Sub
                End Class
                """;

            await VerifyBasicDiagnosticAsync(source);
        }

        [TestMethod]
        public async Task InterpolatedStringOperationNameOfInLoggerMessage_NoDiagnostic_VB()
        {
            string source = """
                Imports System
                Imports System.Runtime.CompilerServices
                Imports Microsoft.Extensions.Logging
                
                Partial Module C
                	<Extension>
                	<LoggerMessage(EventId:=0, Level:=LogLevel.Information, Message:="Static log level `{argument}`")>
                	Partial Private Sub StaticLogLevel(logger As ILogger, argument As String)
                	End Sub
                
                	<Extension>
                	<LoggerMessage(EventId:=1, Message:="Dynamic log level `{argument}`")>
                	Partial Private Sub DynamicLogLevel(logger As ILogger, level As LogLevel, argument As String)
                	End Sub
                
                	Sub M(logger As ILogger)
                        logger.StaticLogLevel($"logger name: {NameOf(logger)}")
                        logger.DynamicLogLevel(LogLevel.Debug, $"logger name: {NameOf(logger)}")
                	End Sub
                End Module
                """;

            await VerifyBasicDiagnosticAsync(source);
        }

        [TestMethod]
        public async Task OtherILoggerMethodCalled_NoDiagnostic_VB()
        {
            string source = """
                Imports System
                Imports Microsoft.Extensions.Logging

                Class C
                    Sub M(logger As ILogger)
                        logger.BeginScope(ExpensiveMethodCall())
                        logger.BeginScope("Processing calculation result {CalculationResult}", ExpensiveMethodCall())
                    End Sub

                    Function ExpensiveMethodCall() As String
                        Return "very expensive call"
                    End Function
                End Class
                """;

            await VerifyBasicDiagnosticAsync(source);
        }

        // Tests for operations that get flagged.

        [TestMethod]
        public async Task AnonymousObjectCreationOperation_ReportsDiagnostic_VB()
        {
            string source = """
                Imports System
                Imports Microsoft.Extensions.Logging

                Class C
                    Sub M(logger As ILogger, eventId As EventId, exception As Exception, formatter As Func(Of Object, Exception, String))
                        logger.Log(LogLevel.Debug, eventId, [|New With {.Test = "42"}|], exception, formatter)
                    End Sub
                End Class
                """;

            await VerifyBasicDiagnosticAsync(source);
        }

        [TestMethod]
        public async Task ArrayCreationOperation_ReportsDiagnostic_VB()
        {
            string source = """
                Imports System
                Imports Microsoft.Extensions.Logging

                Class C
                    Sub M(logger As ILogger, eventId As EventId, exception As Exception, formatter As Func(Of Object, Exception, String))
                        logger.Log(LogLevel.Debug, eventId, [|New Integer(9) {}|], exception, formatter)
                    End Sub
                End Class
                """;

            await VerifyBasicDiagnosticAsync(source);
        }

        [TestMethod]
        public async Task AwaitOperation_ReportsDiagnostic_VB()
        {
            string source = """
                Imports System
                Imports System.Threading.Tasks
                Imports Microsoft.Extensions.Logging

                Class C
                    Async Sub M(logger As ILogger, eventId As EventId, exception As Exception, formatter As Func(Of Object, Exception, String), task As Task(Of String))
                        logger.Log(LogLevel.Debug, eventId, [|Await task|], exception, formatter)
                    End Sub
                End Class
                """;

            await VerifyBasicDiagnosticAsync(source);
        }

        [TestMethod]
        public async Task InterpolatedStringOperation_ReportsDiagnostic_VB()
        {
            string source = """
                Imports System
                Imports Microsoft.Extensions.Logging

                Class C
                    Sub M(logger As ILogger, eventId As EventId, exception As Exception, formatter As Func(Of String, Exception, String), input As Integer)
                        logger.Log(LogLevel.Debug, eventId, [|$"{input}"|], exception, formatter)
                    End Sub
                End Class
                """;

            await VerifyBasicDiagnosticAsync(source);
        }

        [TestMethod]
        public async Task InvocationOperation_ReportsDiagnostic_VB()
        {
            string source = """
                Imports System
                Imports Microsoft.Extensions.Logging

                Class C
                    Sub M(logger As ILogger, eventId As EventId, exception As Exception, formatter As Func(Of String, Exception, String))
                        logger.Log(LogLevel.Debug, eventId, [|exception.ToString()|], exception, formatter)
                    End Sub
                End Class
                """;

            await VerifyBasicDiagnosticAsync(source);
        }

        [TestMethod]
        public async Task ObjectCreationOperationReferenceType_ReportsDiagnostic_VB()
        {
            string source = """
                Imports System
                Imports Microsoft.Extensions.Logging

                Class C
                    Sub M(logger As ILogger, eventId As EventId, exception As Exception, formatter As Func(Of Exception, Exception, String))
                        logger.Log(LogLevel.Debug, eventId, [|New Exception()|], exception, formatter)
                    End Sub
                End Class
                """;

            await VerifyBasicDiagnosticAsync(source);
        }

        // Tests for work done in other operations.

        [TestMethod]
        public async Task WorkInIndexerInstance_ReportsDiagnostic_VB()
        {
            string source = """
                Imports System
                Imports System.Collections.Generic
                Imports Microsoft.Extensions.Logging

                Class C
                    Sub M(logger As ILogger, eventId As EventId, exception As Exception, formatter As Func(Of Object, Exception, String))
                        logger.Log(LogLevel.Debug, eventId, [|ExpensiveMethodCall()(LogLevel.Debug)|], exception, formatter)
                    End Sub

                    Function ExpensiveMethodCall() As Dictionary(Of LogLevel, String)
                        Return Nothing
                    End Function
                End Class
                """;

            await VerifyBasicDiagnosticAsync(source);
        }

        [TestMethod]
        public async Task WorkInIndexerArgument_ReportsDiagnostic_VB()
        {
            string source = """
                Imports System
                Imports System.Collections.Generic
                Imports Microsoft.Extensions.Logging

                Class C
                    Private _messages As Dictionary(Of LogLevel, String)

                    Sub M(logger As ILogger, eventId As EventId, exception As Exception, formatter As Func(Of Object, Exception, String))
                        logger.Log(LogLevel.Debug, eventId, [|_messages(ExpensiveMethodCall())|], exception, formatter)
                    End Sub

                    Function ExpensiveMethodCall() As LogLevel
                        Return LogLevel.Debug
                    End Function
                End Class
                """;

            await VerifyBasicDiagnosticAsync(source);
        }

        [TestMethod]
        public async Task WorkInConditionalAccess_ReportsDiagnostic_VB()
        {
            string source = """
                Imports System
                Imports Microsoft.Extensions.Logging

                Class C
                    Sub M(logger As ILogger, eventId As EventId, exception As Exception, formatter As Func(Of String, Exception, String))
                        logger.Log(LogLevel.Debug, eventId, [|exception?.ToString()|], exception, formatter)
                    End Sub
                End Class
                """;

            await VerifyBasicDiagnosticAsync(source);
        }

        [TestMethod]
        public async Task WorkInFieldInstance_ReportsDiagnostic_VB()
        {
            string source = """
                Imports System
                Imports Microsoft.Extensions.Logging

                Class C
                    Private _field As Integer

                    Sub M(logger As ILogger, eventId As EventId, exception As Exception, formatter As Func(Of Integer, Exception, String))
                        logger.Log(LogLevel.Debug, eventId, [|ExpensiveMethodCall()._field|], exception, formatter)
                    End Sub

                    Function ExpensiveMethodCall() As C
                        Return New C()
                    End Function
                End Class
                """;

            await VerifyBasicDiagnosticAsync(source);
        }

        [TestMethod]
        public async Task WorkInPropertyInstance_ReportsDiagnostic_VB()
        {
            string source = """
                Imports System
                Imports Microsoft.Extensions.Logging

                Class C
                    Sub M(logger As ILogger, eventId As EventId, exception As Exception, formatter As Func(Of Integer, Exception, String))
                        logger.Log(LogLevel.Debug, eventId, [|ExpensiveMethodCall().Length|], exception, formatter)
                    End Sub

                    Function ExpensiveMethodCall() As String
                        Return "very expensive call"
                    End Function
                End Class
                """;

            await VerifyBasicDiagnosticAsync(source);
        }

        [TestMethod]
        public async Task WorkInArrayReference_ReportsDiagnostic_VB()
        {
            string source = """
                Imports System
                Imports Microsoft.Extensions.Logging

                Class C
                    Private _field As Integer

                    Sub M(logger As ILogger, eventId As EventId, exception As Exception, formatter As Func(Of Integer, Exception, String), input As Integer())
                        logger.Log(LogLevel.Debug, eventId, [|input(ExpensiveMethodCall())|], exception, formatter)
                    End Sub

                    Function ExpensiveMethodCall() As Integer
                        Return 0
                    End Function
                End Class
                """;

            await VerifyBasicDiagnosticAsync(source);
        }

        [TestMethod]
        public async Task WorkInUnaryOperand_ReportsDiagnostic_VB()
        {
            string source = """
                Imports System
                Imports Microsoft.Extensions.Logging
                
                Class C
                    Sub M(logger As ILogger, eventId As EventId, exception As Exception, formatter As Func(Of Boolean, Exception, String))
                        logger.Log(LogLevel.Debug, eventId, [|Not ExpensiveMethodCall()|], exception, formatter)
                    End Sub
                
                    Function ExpensiveMethodCall() As Boolean
                        Return 0
                    End Function
                End Class
                """;

            await VerifyBasicDiagnosticAsync(source);
        }

        [TestMethod]
        public async Task WorkInBinaryOperand_ReportsDiagnostic_VB()
        {
            string source = """
                Imports System
                Imports Microsoft.Extensions.Logging
                
                Class C
                    Sub M(logger As ILogger, eventId As EventId, exception As Exception, formatter As Func(Of Integer, Exception, String))
                        logger.Log(LogLevel.Debug, eventId, [|ExpensiveMethodCall() + ExpensiveMethodCall()|], exception, formatter)
                    End Sub

                    Function ExpensiveMethodCall() As Integer
                        Return 0
                    End Function
                End Class
                """;

            await VerifyBasicDiagnosticAsync(source);
        }

        [TestMethod]
        public async Task WorkInCoalesceOperationValue_ReportsDiagnostic_VB()
        {
            string source = """
                Imports System
                Imports Microsoft.Extensions.Logging
                
                Class C
                    Sub M(logger As ILogger, eventId As EventId, exception As Exception, formatter As Func(Of Object, Exception, String), message As String)
                        logger.Log(LogLevel.Debug, eventId, [|If(ExpensiveMethodCall(), exception)|], exception, formatter)
                    End Sub

                    Function ExpensiveMethodCall() As Exception
                        Return Nothing
                    End Function
                End Class
                """;

            await VerifyBasicDiagnosticAsync(source);
        }

        [TestMethod]
        public async Task WorkInCoalesceOperationWhenNull_ReportsDiagnostic_VB()
        {
            string source = """
                Imports System
                Imports Microsoft.Extensions.Logging
                
                Class C
                    Sub M(logger As ILogger, eventId As EventId, exception As Exception, formatter As Func(Of Object, Exception, String), message As String)
                        logger.Log(LogLevel.Debug, eventId, [|If(exception, new Exception())|], exception, formatter)
                    End Sub
                End Class
                """;

            await VerifyBasicDiagnosticAsync(source);
        }

        // Tests when log call is guarded.

        [TestMethod]
        public async Task GuardedWorkInLog_NoDiagnostic_VB()
        {
            string source = """
                Imports System
                Imports Microsoft.Extensions.Logging

                Class C
                    Sub M(logger As ILogger, eventId As EventId, exception As Exception, formatter As Func(Of String, Exception, String))
                        If logger.IsEnabled(LogLevel.Trace) Then logger.Log(LogLevel.Trace, eventId, ExpensiveMethodCall(), exception, formatter)
                        If logger.IsEnabled(LogLevel.Debug) Then logger.Log(LogLevel.Debug, ExpensiveMethodCall())
                        If logger.IsEnabled(LogLevel.Information) Then logger.Log(LogLevel.Information, eventId, ExpensiveMethodCall())
                        If logger.IsEnabled(LogLevel.Warning) Then logger.Log(LogLevel.Warning, exception, ExpensiveMethodCall())
                        If logger.IsEnabled(LogLevel.[Error]) Then logger.Log(LogLevel.[Error], eventId, exception, ExpensiveMethodCall())
                    End Sub

                    Function ExpensiveMethodCall() As String
                        Return "very expensive call"
                    End Function
                End Class
                """;

            await VerifyBasicDiagnosticAsync(source);
        }

        [TestMethod]
        public async Task GuardedWorkWithParenthesizedInstanceInLog_NoDiagnostic_VB()
        {
            // Unlike C#, VB's IOperation tree represents parenthesized expressions as a distinct
            // 'IParenthesizedOperation' node, so parentheses around the guard and/or logging instance must not
            // prevent matching the guard against the logging call.
            string source = """
                Imports System
                Imports Microsoft.Extensions.Logging

                Class C
                    Sub M(logger As ILogger, eventId As EventId, exception As Exception, formatter As Func(Of String, Exception, String))
                        If (logger).IsEnabled(LogLevel.Information) Then
                            Call (logger).Log(LogLevel.Information, eventId, ExpensiveMethodCall(), exception, formatter)
                        End If
                    End Sub

                    Function ExpensiveMethodCall() As String
                        Return "very expensive call"
                    End Function
                End Class
                """;

            await VerifyBasicDiagnosticAsync(source);
        }

        [TestMethod]
        public async Task GuardedWorkInLogConditionalAccess_NoDiagnostic_VB()
        {
            string source = """
                Imports System
                Imports Microsoft.Extensions.Logging
                
                Class C
                    Sub M(logger As ILogger, eventId As EventId, exception As Exception, formatter As Func(Of String, Exception, String))
                        If (logger?.IsEnabled(LogLevel.Debug)) Then
                            logger?.Log(LogLevel.Debug, eventId, ExpensiveMethodCall(), exception, formatter)
                        End If
                    End Sub

                    Function ExpensiveMethodCall() As String
                        Return "very expensive call"
                    End Function
                End Class
                """;

            await VerifyBasicDiagnosticAsync(source);
        }

        [TestMethod]
        public async Task GuardedWorkInLogWithDynamicLogLevel_NoDiagnostic_VB()
        {
            string source = """
                Imports System
                Imports Microsoft.Extensions.Logging

                Class C
                    Sub M(logger As ILogger, eventId As EventId, exception As Exception, formatter As Func(Of String, Exception, String), level As LogLevel)
                        If logger.IsEnabled(level) Then logger.Log(level, eventId, ExpensiveMethodCall(), exception, formatter)
                        If logger.IsEnabled(level) Then logger.Log(level, ExpensiveMethodCall())
                        If logger.IsEnabled(level) Then logger.Log(level, eventId, ExpensiveMethodCall())
                        If logger.IsEnabled(level) Then logger.Log(level, exception, ExpensiveMethodCall())
                        If logger.IsEnabled(level) Then logger.Log(level, eventId, exception, ExpensiveMethodCall())
                    End Sub

                    Function ExpensiveMethodCall() As String
                        Return "very expensive call"
                    End Function
                End Class
                """;

            await VerifyBasicDiagnosticAsync(source);
        }

        [TestMethod]
        [DynamicData(nameof(LogLevels))]
        public async Task GuardedWorkInLogNamed_NoDiagnostic_VB(string logLevel)
        {
            string source = $$"""
                Imports System
                Imports Microsoft.Extensions.Logging
                
                Class C
                    Sub M(logger As ILogger, eventId As EventId, exception As Exception, formatter As Func(Of String, Exception, String))
                        If logger.IsEnabled(LogLevel.{{logLevel}}) Then logger.Log{{logLevel}}(ExpensiveMethodCall())
                        If logger.IsEnabled(LogLevel.{{logLevel}}) Then logger.Log{{logLevel}}(eventId, ExpensiveMethodCall())
                        If logger.IsEnabled(LogLevel.{{logLevel}}) Then logger.Log{{logLevel}}(exception, ExpensiveMethodCall())
                        If logger.IsEnabled(LogLevel.{{logLevel}}) Then logger.Log{{logLevel}}(eventId, exception, ExpensiveMethodCall())
                    End Sub
                
                    Function ExpensiveMethodCall() As String
                        Return "very expensive call"
                    End Function
                End Class
                """;

            await VerifyBasicDiagnosticAsync(source);
        }

        [TestMethod]
        [DynamicData(nameof(LogLevels))]
        public async Task GuardedWorkInLoggerMessage_NoDiagnostic_VB(string logLevel)
        {
            string source = $$"""
                Imports System
                Imports System.Runtime.CompilerServices
                Imports Microsoft.Extensions.Logging
                
                Partial Module C
                	<Extension>
                	<LoggerMessage(EventId:=0, Level:=LogLevel.{{logLevel}}, Message:="Static log level `{argument}`")>
                	Partial Private Sub StaticLogLevel(logger As ILogger, argument As String)
                	End Sub
                
                	<Extension>
                	<LoggerMessage(EventId:=1, Message:="Dynamic log level `{argument}`")>
                	Partial Private Sub DynamicLogLevel(logger As ILogger, level As LogLevel, argument As String)
                	End Sub

                	Sub M(logger As ILogger)
                        If logger.IsEnabled(LogLevel.{{logLevel}}) Then logger.StaticLogLevel(ExpensiveMethodCall())
                        If logger.IsEnabled(LogLevel.{{logLevel}}) Then logger.DynamicLogLevel(LogLevel.{{logLevel}}, ExpensiveMethodCall())
                	End Sub

                    Function ExpensiveMethodCall() As String
                        Return "very expensive call"
                    End Function
                End Module
                """;

            await VerifyBasicDiagnosticAsync(source);
        }

        [TestMethod]
        public async Task NestedGuardedWorkInLog_NoDiagnostic_VB()
        {
            string source = """
                Imports System
                Imports Microsoft.Extensions.Logging
                
                Class C
                    Sub M(logger As ILogger, eventId As EventId, exception As Exception, formatter As Func(Of String, Exception, String))
                        If logger.IsEnabled(LogLevel.Debug)
                            If exception IsNot Nothing
                                logger.Log(LogLevel.Debug, eventId, ExpensiveMethodCall(), exception, formatter)
                                logger.Log(LogLevel.Debug, ExpensiveMethodCall())
                                logger.Log(LogLevel.Debug, eventId, ExpensiveMethodCall())
                                logger.Log(LogLevel.Debug, exception, ExpensiveMethodCall())
                                logger.Log(LogLevel.Debug, eventId, exception, ExpensiveMethodCall())
                            End If
                        End If
                    End Sub
                
                    Function ExpensiveMethodCall() As String
                        Return "very expensive call"
                    End Function
                End Class
                """;

            await VerifyBasicDiagnosticAsync(source);
        }

        [TestMethod]
        public async Task NestedGuardedWorkInLogWithDynamicLogLevel_NoDiagnostic_VB()
        {
            string source = """
                Imports System
                Imports Microsoft.Extensions.Logging

                Class C
                    Sub M(logger As ILogger, eventId As EventId, exception As Exception, formatter As Func(Of String, Exception, String), level As LogLevel)
                        If logger.IsEnabled(level) Then
                            If exception IsNot Nothing Then
                                logger.Log(level, eventId, ExpensiveMethodCall(), exception, formatter)
                                logger.Log(level, ExpensiveMethodCall())
                                logger.Log(level, eventId, ExpensiveMethodCall())
                                logger.Log(level, exception, ExpensiveMethodCall())
                                logger.Log(level, eventId, exception, ExpensiveMethodCall())
                            End If
                        End If
                    End Sub

                    Function ExpensiveMethodCall() As String
                        Return "very expensive call"
                    End Function
                End Class
                """;

            await VerifyBasicDiagnosticAsync(source);
        }

        [TestMethod]
        [DynamicData(nameof(LogLevels))]
        public async Task NestedGuardedWorkInLogNamed_NoDiagnostic_VB(string logLevel)
        {
            string source = $$"""
                Imports System
                Imports Microsoft.Extensions.Logging

                Class C
                    Sub M(logger As ILogger, eventId As EventId, exception As Exception, formatter As Func(Of String, Exception, String))
                        If logger.IsEnabled(LogLevel.{{logLevel}})
                            If exception IsNot Nothing
                                logger.Log{{logLevel}}(ExpensiveMethodCall())
                            End If
                        End If
                        
                        If logger.IsEnabled(LogLevel.{{logLevel}})
                            If exception IsNot Nothing
                                logger.Log{{logLevel}}(eventId, ExpensiveMethodCall())
                            End If
                        End If

                        If logger.IsEnabled(LogLevel.{{logLevel}})
                            If exception IsNot Nothing
                                logger.Log{{logLevel}}(exception, ExpensiveMethodCall())
                            End If
                        End If

                        If logger.IsEnabled(LogLevel.{{logLevel}})
                            If exception IsNot Nothing
                                logger.Log{{logLevel}}(eventId, exception, ExpensiveMethodCall())
                            End If
                        End If
                    End Sub
                
                    Function ExpensiveMethodCall() As String
                        Return "very expensive call"
                    End Function
                End Class
                """;

            await VerifyBasicDiagnosticAsync(source);
        }

        [TestMethod]
        [DynamicData(nameof(LogLevels))]
        public async Task NestedGuardedWorkInLoggerMessage_NoDiagnostic_VB(string logLevel)
        {
            string source = $$"""
                Imports System
                Imports System.Runtime.CompilerServices
                Imports Microsoft.Extensions.Logging
                
                Partial Module C
                    Public Property IsExpensiveComputationEnabled As Boolean

                	<Extension>
                	<LoggerMessage(EventId:=0, Level:=LogLevel.{{logLevel}}, Message:="Static log level `{argument}`")>
                	Partial Private Sub StaticLogLevel(logger As ILogger, argument As String)
                	End Sub
                
                	<Extension>
                	<LoggerMessage(EventId:=1, Message:="Dynamic log level `{argument}`")>
                	Partial Private Sub DynamicLogLevel(logger As ILogger, level As LogLevel, argument As String)
                	End Sub
                
                	Sub M(logger As ILogger)
                        If logger.IsEnabled(LogLevel.{{logLevel}})
                            If IsExpensiveComputationEnabled
                                logger.StaticLogLevel(ExpensiveMethodCall())
                            End If
                        End If

                        If logger.IsEnabled(LogLevel.{{logLevel}})
                            If IsExpensiveComputationEnabled
                                logger.DynamicLogLevel(LogLevel.{{logLevel}}, ExpensiveMethodCall())
                            End If
                        End If
                	End Sub
                
                    Function ExpensiveMethodCall() As String
                        Return "very expensive call"
                    End Function
                End Module
                """;

            await VerifyBasicDiagnosticAsync(source);
        }

        [TestMethod]
        [DynamicData(nameof(LogLevels))]
        public async Task GuardedWorkWithReturnInLog_NoDiagnostic_VB(string logLevel)
        {
            string source = $$"""
                Imports System
                Imports Microsoft.Extensions.Logging
                
                Class C
                    Sub M(logger As ILogger, eventId As EventId, exception As Exception, formatter As Func(Of String, Exception, String))
                        If Not logger.IsEnabled(LogLevel.{{logLevel}}) Then Return

                        logger.Log(LogLevel.{{logLevel}}, eventId, ExpensiveMethodCall(), exception, formatter)
                        logger.Log(LogLevel.{{logLevel}}, ExpensiveMethodCall())
                        logger.Log(LogLevel.{{logLevel}}, eventId, ExpensiveMethodCall())
                        logger.Log(LogLevel.{{logLevel}}, exception, ExpensiveMethodCall())
                        logger.Log(LogLevel.{{logLevel}}, eventId, exception, ExpensiveMethodCall())
                    End Sub
                
                    Function ExpensiveMethodCall() As String
                        Return "very expensive call"
                    End Function
                End Class
                """;

            await VerifyBasicDiagnosticAsync(source);
        }

        [TestMethod]
        public async Task GuardedWorkWithReturnInLogWithDynamicLogLevel_NoDiagnostic_VB()
        {
            string source = """
                Imports System
                Imports Microsoft.Extensions.Logging
                
                Class C
                    Sub M(logger As ILogger, eventId As EventId, exception As Exception, formatter As Func(Of String, Exception, String), level As LogLevel)
                        If Not logger.IsEnabled(level) Then Return

                        logger.Log(level, eventId, ExpensiveMethodCall(), exception, formatter)
                        logger.Log(level, ExpensiveMethodCall())
                        logger.Log(level, eventId, ExpensiveMethodCall())
                        logger.Log(level, exception, ExpensiveMethodCall())
                        logger.Log(level, eventId, exception, ExpensiveMethodCall())
                    End Sub
                
                    Function ExpensiveMethodCall() As String
                        Return "very expensive call"
                    End Function
                End Class
                """;

            await VerifyBasicDiagnosticAsync(source);
        }

        [TestMethod]
        [DynamicData(nameof(LogLevels))]
        public async Task GuardedWorkWithReturnInLogNamed_NoDiagnostic_VB(string logLevel)
        {
            string source = $$"""
                Imports System
                Imports Microsoft.Extensions.Logging
                
                Class C
                    Sub M(logger As ILogger, eventId As EventId, exception As Exception, formatter As Func(Of String, Exception, String))
                        If Not logger.IsEnabled(LogLevel.{{logLevel}}) Then Return
                        
                        logger.Log{{logLevel}}(ExpensiveMethodCall())
                        logger.Log{{logLevel}}(eventId, ExpensiveMethodCall())
                        logger.Log{{logLevel}}(exception, ExpensiveMethodCall())
                        logger.Log{{logLevel}}(eventId, exception, ExpensiveMethodCall())
                    End Sub
                
                    Function ExpensiveMethodCall() As String
                        Return "very expensive call"
                    End Function
                End Class
                """;

            await VerifyBasicDiagnosticAsync(source);
        }

        [TestMethod]
        [DynamicData(nameof(LogLevels))]
        public async Task GuardedWorkWithReturnInLoggerMessage_NoDiagnostic_VB(string logLevel)
        {
            string source = $$"""
                Imports System
                Imports System.Runtime.CompilerServices
                Imports Microsoft.Extensions.Logging
                
                Partial Module C
                	<Extension>
                	<LoggerMessage(EventId:=0, Level:=LogLevel.{{logLevel}}, Message:="Static log level `{argument}`")>
                	Partial Private Sub StaticLogLevel(logger As ILogger, argument As String)
                	End Sub
                
                	<Extension>
                	<LoggerMessage(EventId:=1, Message:="Dynamic log level `{argument}`")>
                	Partial Private Sub DynamicLogLevel(logger As ILogger, level As LogLevel, argument As String)
                	End Sub
                
                	Sub M(logger As ILogger)
                        If Not logger.IsEnabled(LogLevel.{{logLevel}}) Then Return
                        
                        logger.StaticLogLevel(ExpensiveMethodCall())
                        logger.DynamicLogLevel(LogLevel.{{logLevel}}, ExpensiveMethodCall())
                	End Sub
                
                    Function ExpensiveMethodCall() As String
                        Return "very expensive call"
                    End Function
                End Module
                """;

            await VerifyBasicDiagnosticAsync(source);
        }

        [TestMethod]
        [DynamicData(nameof(LogLevels))]
        public async Task NestedGuardedWorkWithReturnInLog_NoDiagnostic_VB(string logLevel)
        {
            string source = $$"""
                Imports System
                Imports Microsoft.Extensions.Logging
                
                Class C
                    Sub M(logger As ILogger, eventId As EventId, exception As Exception, formatter As Func(Of String, Exception, String))
                        If Not logger.IsEnabled(LogLevel.{{logLevel}}) Then Return

                        If exception IsNot Nothing
                            logger.Log(LogLevel.{{logLevel}}, eventId, ExpensiveMethodCall(), exception, formatter)
                            logger.Log(LogLevel.{{logLevel}}, ExpensiveMethodCall())
                            logger.Log(LogLevel.{{logLevel}}, eventId, ExpensiveMethodCall())
                            logger.Log(LogLevel.{{logLevel}}, exception, ExpensiveMethodCall())
                            logger.Log(LogLevel.{{logLevel}}, eventId, exception, ExpensiveMethodCall())
                        End If
                    End Sub
                
                    Function ExpensiveMethodCall() As String
                        Return "very expensive call"
                    End Function
                End Class
                """;

            await VerifyBasicDiagnosticAsync(source);
        }

        [TestMethod]
        public async Task NestedGuardedWorkWithReturnInLogWithDynamicLogLevel_NoDiagnostic_VB()
        {
            string source = """
                Imports System
                Imports Microsoft.Extensions.Logging
                
                Class C
                    Sub M(logger As ILogger, eventId As EventId, exception As Exception, formatter As Func(Of String, Exception, String), level As LogLevel)
                        If Not logger.IsEnabled(level) Then Return

                        If exception IsNot Nothing Then
                            logger.Log(level, eventId, ExpensiveMethodCall(), exception, formatter)
                            logger.Log(level, ExpensiveMethodCall())
                            logger.Log(level, eventId, ExpensiveMethodCall())
                            logger.Log(level, exception, ExpensiveMethodCall())
                            logger.Log(level, eventId, exception, ExpensiveMethodCall())
                        End If
                    End Sub
                
                    Function ExpensiveMethodCall() As String
                        Return "very expensive call"
                    End Function
                End Class
                """;

            await VerifyBasicDiagnosticAsync(source);
        }

        [TestMethod]
        [DynamicData(nameof(LogLevels))]
        public async Task NestedGuardedWorkWithReturnInLogNamed_NoDiagnostic_VB(string logLevel)
        {
            string source = $$"""
                Imports System
                Imports Microsoft.Extensions.Logging
                
                Class C
                    Sub M(logger As ILogger, eventId As EventId, exception As Exception, formatter As Func(Of String, Exception, String))
                        If Not logger.IsEnabled(LogLevel.{{logLevel}}) Then Return

                        If exception IsNot Nothing
                            logger.Log{{logLevel}}(ExpensiveMethodCall())
                            logger.Log{{logLevel}}(eventId, ExpensiveMethodCall())
                            logger.Log{{logLevel}}(exception, ExpensiveMethodCall())
                            logger.Log{{logLevel}}(eventId, exception, ExpensiveMethodCall())
                        End If
                    End Sub
                
                    Function ExpensiveMethodCall() As String
                        Return "very expensive call"
                    End Function
                End Class
                """;

            await VerifyBasicDiagnosticAsync(source);
        }

        [TestMethod]
        [DynamicData(nameof(LogLevels))]
        public async Task NestedGuardedWorkWithReturnInLoggerMessage_NoDiagnostic_VB(string logLevel)
        {
            string source = $$"""
                Imports System
                Imports System.Runtime.CompilerServices
                Imports Microsoft.Extensions.Logging
                
                Partial Module C
                    Public Property IsExpensiveComputationEnabled As Boolean
                
                	<Extension>
                	<LoggerMessage(EventId:=0, Level:=LogLevel.{{logLevel}}, Message:="Static log level `{argument}`")>
                	Partial Private Sub StaticLogLevel(logger As ILogger, argument As String)
                	End Sub
                
                	<Extension>
                	<LoggerMessage(EventId:=1, Message:="Dynamic log level `{argument}`")>
                	Partial Private Sub DynamicLogLevel(logger As ILogger, level As LogLevel, argument As String)
                	End Sub
                
                	Sub M(logger As ILogger)
                        If Not logger.IsEnabled(LogLevel.{{logLevel}}) Then Return

                        If IsExpensiveComputationEnabled
                            logger.StaticLogLevel(ExpensiveMethodCall())
                            logger.DynamicLogLevel(LogLevel.{{logLevel}}, ExpensiveMethodCall())
                        End If
                	End Sub
                
                    Function ExpensiveMethodCall() As String
                        Return "very expensive call"
                    End Function
                End Module
                """;

            await VerifyBasicDiagnosticAsync(source);
        }

        [TestMethod]
        public async Task CustomLoggerGuardedWorkInLog_NoDiagnostic_VB()
        {
            string source = """
                Imports System
                Imports Microsoft.Extensions.Logging

                Class CustomLogger
                  Implements ILogger

                  Public Sub Log(Of TState)(logLevel As LogLevel, eventId As EventId, state As TState, exception As Exception, formatter As Func(Of TState, Exception, String)) Implements ILogger.Log
                    Throw New NotImplementedException()
                  End Sub

                  Public Function IsEnabled(logLevel As LogLevel) As Boolean Implements ILogger.IsEnabled
                    Throw New NotImplementedException()
                  End Function

                  Public Function BeginScope(Of TState)(state As TState) As IDisposable Implements ILogger.BeginScope
                    Throw New NotImplementedException()
                  End Function
                End Class

                Class C
                    Sub M(logger As CustomLogger, eventId As EventId, exception As Exception, formatter As Func(Of String, Exception, String))
                        If logger.IsEnabled(LogLevel.Trace) Then logger.Log(LogLevel.Trace, eventId, ExpensiveMethodCall(), exception, formatter)
                        If logger.IsEnabled(LogLevel.Debug) Then logger.Log(LogLevel.Debug, ExpensiveMethodCall())
                        If logger.IsEnabled(LogLevel.Information) Then logger.Log(LogLevel.Information, eventId, ExpensiveMethodCall())
                        If logger.IsEnabled(LogLevel.Warning) Then logger.Log(LogLevel.Warning, exception, ExpensiveMethodCall())
                        If logger.IsEnabled(LogLevel.[Error]) Then logger.Log(LogLevel.[Error], eventId, exception, ExpensiveMethodCall())
                    End Sub

                    Function ExpensiveMethodCall() As String
                        Return "very expensive call"
                    End Function
                End Class
                """;

            await VerifyBasicDiagnosticAsync(source);
        }

        [TestMethod]
        public async Task CustomLoggerGuardedWorkInLogWithDynamicLogLevel_NoDiagnostic_VB()
        {
            string source = """
                Imports System
                Imports Microsoft.Extensions.Logging

                Class CustomLogger
                  Implements ILogger
                
                  Public Sub Log(Of TState)(logLevel As LogLevel, eventId As EventId, state As TState, exception As Exception, formatter As Func(Of TState, Exception, String)) Implements ILogger.Log
                    Throw New NotImplementedException()
                  End Sub
                
                  Public Function IsEnabled(logLevel As LogLevel) As Boolean Implements ILogger.IsEnabled
                    Throw New NotImplementedException()
                  End Function
                
                  Public Function BeginScope(Of TState)(state As TState) As IDisposable Implements ILogger.BeginScope
                    Throw New NotImplementedException()
                  End Function
                End Class

                Class C
                    Sub M(logger As CustomLogger, eventId As EventId, exception As Exception, formatter As Func(Of String, Exception, String), level As LogLevel)
                        If logger.IsEnabled(level) Then logger.Log(level, eventId, ExpensiveMethodCall(), exception, formatter)
                        If logger.IsEnabled(level) Then logger.Log(level, ExpensiveMethodCall())
                        If logger.IsEnabled(level) Then logger.Log(level, eventId, ExpensiveMethodCall())
                        If logger.IsEnabled(level) Then logger.Log(level, exception, ExpensiveMethodCall())
                        If logger.IsEnabled(level) Then logger.Log(level, eventId, exception, ExpensiveMethodCall())
                    End Sub

                    Function ExpensiveMethodCall() As String
                        Return "very expensive call"
                    End Function
                End Class
                """;

            await VerifyBasicDiagnosticAsync(source);
        }

        [TestMethod]
        [DynamicData(nameof(LogLevels))]
        public async Task CustomLoggerGuardedWorkInLogNamed_NoDiagnostic_VB(string logLevel)
        {
            string source = $$"""
                Imports System
                Imports Microsoft.Extensions.Logging
                
                Class CustomLogger
                  Implements ILogger
                
                  Public Sub Log(Of TState)(logLevel As LogLevel, eventId As EventId, state As TState, exception As Exception, formatter As Func(Of TState, Exception, String)) Implements ILogger.Log
                    Throw New NotImplementedException()
                  End Sub
                
                  Public Function IsEnabled(logLevel As LogLevel) As Boolean Implements ILogger.IsEnabled
                    Throw New NotImplementedException()
                  End Function
                
                  Public Function BeginScope(Of TState)(state As TState) As IDisposable Implements ILogger.BeginScope
                    Throw New NotImplementedException()
                  End Function
                End Class

                Class C
                    Sub M(logger As CustomLogger, eventId As EventId, exception As Exception, formatter As Func(Of String, Exception, String))
                        If logger.IsEnabled(LogLevel.{{logLevel}}) Then logger.Log(LogLevel.{{logLevel}}, ExpensiveMethodCall())
                        If logger.IsEnabled(LogLevel.{{logLevel}}) Then logger.Log(LogLevel.{{logLevel}}, eventId, ExpensiveMethodCall())
                        If logger.IsEnabled(LogLevel.{{logLevel}}) Then logger.Log(LogLevel.{{logLevel}}, exception, ExpensiveMethodCall())
                        If logger.IsEnabled(LogLevel.{{logLevel}}) Then logger.Log(LogLevel.{{logLevel}}, eventId, exception, ExpensiveMethodCall())
                    End Sub
                
                    Function ExpensiveMethodCall() As String
                        Return "very expensive call"
                    End Function
                End Class
                """;

            await VerifyBasicDiagnosticAsync(source);
        }

        [TestMethod]
        [DynamicData(nameof(LogLevels))]
        public async Task CustomLoggerGuardedWorkInLoggerMessage_NoDiagnostic_VB(string logLevel)
        {
            string source = $$"""
                Imports System
                Imports System.Runtime.CompilerServices
                Imports Microsoft.Extensions.Logging
                
                Class CustomLogger
                  Implements ILogger
                
                  Public Sub Log(Of TState)(logLevel As LogLevel, eventId As EventId, state As TState, exception As Exception, formatter As Func(Of TState, Exception, String)) Implements ILogger.Log
                    Throw New NotImplementedException()
                  End Sub
                
                  Public Function IsEnabled(logLevel As LogLevel) As Boolean Implements ILogger.IsEnabled
                    Throw New NotImplementedException()
                  End Function
                
                  Public Function BeginScope(Of TState)(state As TState) As IDisposable Implements ILogger.BeginScope
                    Throw New NotImplementedException()
                  End Function
                End Class

                Partial Module C
                	<Extension>
                	<LoggerMessage(EventId:=0, Level:=LogLevel.{{logLevel}}, Message:="Static log level `{argument}`")>
                	Partial Private Sub StaticLogLevel(logger As ILogger, argument As String)
                	End Sub
                
                	<Extension>
                	<LoggerMessage(EventId:=1, Message:="Dynamic log level `{argument}`")>
                	Partial Private Sub DynamicLogLevel(logger As ILogger, level As LogLevel, argument As String)
                	End Sub
                
                	Sub M(logger As CustomLogger)
                        If logger.IsEnabled(LogLevel.{{logLevel}}) Then logger.StaticLogLevel(ExpensiveMethodCall())
                        If logger.IsEnabled(LogLevel.{{logLevel}}) Then logger.DynamicLogLevel(LogLevel.{{logLevel}}, ExpensiveMethodCall())
                	End Sub
                
                    Function ExpensiveMethodCall() As String
                        Return "very expensive call"
                    End Function
                End Module
                """;

            await VerifyBasicDiagnosticAsync(source);
        }

        [TestMethod]
        public async Task WrongLogLevelGuardedWorkInLog_ReportsDiagnostic_VB()
        {
            string source = """
                Imports System
                Imports Microsoft.Extensions.Logging
                
                Class C
                    Sub M(logger As ILogger, eventId As EventId, exception As Exception, formatter As Func(Of String, Exception, String))
                        If logger.IsEnabled(LogLevel.Critical) Then logger.Log(LogLevel.Trace, eventId, [|ExpensiveMethodCall()|], exception, formatter)
                        If logger.IsEnabled(LogLevel.Critical) Then logger.Log(LogLevel.Debug, [|ExpensiveMethodCall()|])                
                        If logger.IsEnabled(LogLevel.Critical) Then logger.Log(LogLevel.Information, eventId, [|ExpensiveMethodCall()|])
                        If logger.IsEnabled(LogLevel.Critical) Then logger.Log(LogLevel.Warning, exception, ExpensiveMethodCall())
                        If logger.IsEnabled(LogLevel.Critical) Then logger.Log(LogLevel.[Error], eventId, exception, ExpensiveMethodCall())
                    End Sub
                
                    Function ExpensiveMethodCall() As String
                        Return "very expensive call"
                    End Function
                End Class
                """;

            await VerifyBasicDiagnosticAsync(source);
        }

        [TestMethod]
        public async Task WrongLogLevelGuardedWorkInLogNamed_ReportsDiagnostic_VB()
        {
            string source = """
                Imports System
                Imports Microsoft.Extensions.Logging
                
                Class C
                    Sub M(logger As ILogger, eventId As EventId, exception As Exception, formatter As Func(Of String, Exception, String))
                        If logger.IsEnabled(LogLevel.None) Then logger.Log(LogLevel.Information, eventId, [|ExpensiveMethodCall()|], exception, formatter)
                        If logger.IsEnabled(LogLevel.None) Then logger.Log(LogLevel.Information, [|ExpensiveMethodCall()|])
                        If logger.IsEnabled(LogLevel.None) Then logger.Log(LogLevel.Information, eventId, [|ExpensiveMethodCall()|])
                        If logger.IsEnabled(LogLevel.None) Then logger.Log(LogLevel.Information, exception, [|ExpensiveMethodCall()|])
                        If logger.IsEnabled(LogLevel.None) Then logger.Log(LogLevel.Information, eventId, exception, [|ExpensiveMethodCall()|])
                    End Sub
                
                    Function ExpensiveMethodCall() As String
                        Return "very expensive call"
                    End Function
                End Class
                """;

            await VerifyBasicDiagnosticAsync(source);
        }

        [TestMethod]
        public async Task WrongLogLevelGuardedWorkInLoggerMessage_ReportsDiagnostic_VB()
        {
            string source = """
                Imports System
                Imports System.Runtime.CompilerServices
                Imports Microsoft.Extensions.Logging
                
                Partial Module C
                	<Extension>
                	<LoggerMessage(EventId:=0, Level:=LogLevel.Information, Message:="Static log level `{argument}`")>
                	Partial Private Sub StaticLogLevel(logger As ILogger, argument As String)
                	End Sub
                
                	<Extension>
                	<LoggerMessage(EventId:=1, Message:="Dynamic log level `{argument}`")>
                	Partial Private Sub DynamicLogLevel(logger As ILogger, level As LogLevel, argument As String)
                	End Sub
                
                	Sub M(logger As ILogger)
                        If logger.IsEnabled(LogLevel.None) Then logger.StaticLogLevel([|ExpensiveMethodCall()|])
                        If logger.IsEnabled(LogLevel.None) Then logger.DynamicLogLevel(LogLevel.Information, [|ExpensiveMethodCall()|])
                	End Sub
                
                    Function ExpensiveMethodCall() As String
                        Return "very expensive call"
                    End Function
                End Module
                """;

            await VerifyBasicDiagnosticAsync(source);
        }

        [TestMethod]
        public async Task WrongDynamicLogLevelGuardedWorkInLog_ReportsDiagnostic_VB()
        {
            string source = """
                Imports System
                Imports Microsoft.Extensions.Logging
                
                Class C
                    Sub M(logger As ILogger, eventId As EventId, exception As Exception, formatter As Func(Of String, Exception, String), level As LogLevel)
                        If logger.IsEnabled(level) Then logger.Log(LogLevel.Trace, eventId, [|ExpensiveMethodCall()|], exception, formatter)
                        If logger.IsEnabled(level) Then logger.Log(LogLevel.Debug, [|ExpensiveMethodCall()|])                
                        If logger.IsEnabled(level) Then logger.Log(LogLevel.Information, eventId, [|ExpensiveMethodCall()|])
                        If logger.IsEnabled(level) Then logger.Log(LogLevel.Warning, exception, ExpensiveMethodCall())
                        If logger.IsEnabled(level) Then logger.Log(LogLevel.[Error], eventId, exception, ExpensiveMethodCall())
                    End Sub
                
                    Function ExpensiveMethodCall() As String
                        Return "very expensive call"
                    End Function
                End Class
                """;

            await VerifyBasicDiagnosticAsync(source);
        }

        [TestMethod]
        public async Task WrongDynamicLogLevelGuardedWorkInLogNamed_ReportsDiagnostic_VB()
        {
            string source = """
                Imports System
                Imports Microsoft.Extensions.Logging
                
                Class C
                    Sub M(logger As ILogger, eventId As EventId, exception As Exception, formatter As Func(Of String, Exception, String), level As LogLevel)
                        If logger.IsEnabled(level) Then logger.Log(LogLevel.Information, eventId, [|ExpensiveMethodCall()|], exception, formatter)
                        If logger.IsEnabled(level) Then logger.Log(LogLevel.Information, [|ExpensiveMethodCall()|])
                        If logger.IsEnabled(level) Then logger.Log(LogLevel.Information, eventId, [|ExpensiveMethodCall()|])
                        If logger.IsEnabled(level) Then logger.Log(LogLevel.Information, exception, [|ExpensiveMethodCall()|])
                        If logger.IsEnabled(level) Then logger.Log(LogLevel.Information, eventId, exception, [|ExpensiveMethodCall()|])
                    End Sub
                
                    Function ExpensiveMethodCall() As String
                        Return "very expensive call"
                    End Function
                End Class
                """;

            await VerifyBasicDiagnosticAsync(source);
        }

        [TestMethod]
        public async Task WrongDynamicLogLevelGuardedWorkInLoggerMessage_ReportsDiagnostic_VB()
        {
            string source = """
                Imports System
                Imports System.Runtime.CompilerServices
                Imports Microsoft.Extensions.Logging
                
                Partial Module C
                	<Extension>
                	<LoggerMessage(EventId:=0, Level:=LogLevel.Information, Message:="Static log level `{argument}`")>
                	Partial Private Sub StaticLogLevel(logger As ILogger, argument As String)
                	End Sub
                
                	<Extension>
                	<LoggerMessage(EventId:=1, Message:="Dynamic log level `{argument}`")>
                	Partial Private Sub DynamicLogLevel(logger As ILogger, level As LogLevel, argument As String)
                	End Sub
                
                	Sub M(logger As ILogger, level As LogLevel)
                        If logger.IsEnabled(level) Then logger.StaticLogLevel([|ExpensiveMethodCall()|])
                        If logger.IsEnabled(level) Then logger.DynamicLogLevel(LogLevel.Information, [|ExpensiveMethodCall()|])
                	End Sub
                
                    Function ExpensiveMethodCall() As String
                        Return "very expensive call"
                    End Function
                End Module
                """;

            await VerifyBasicDiagnosticAsync(source);
        }

        [TestMethod]
        public async Task WrongInstanceGuardedWorkInLog_ReportsDiagnostic_VB()
        {
            string source = """
                Imports System
                Imports Microsoft.Extensions.Logging
                
                Class C
                    Private _otherLogger As ILogger

                    Sub M(logger As ILogger, eventId As EventId, exception As Exception, formatter As Func(Of String, Exception, String))
                        If _otherLogger.IsEnabled(LogLevel.Critical) Then logger.Log(LogLevel.Trace, eventId, [|ExpensiveMethodCall()|], exception, formatter)
                        If _otherLogger.IsEnabled(LogLevel.Critical) Then logger.Log(LogLevel.Debug, [|ExpensiveMethodCall()|])                
                        If _otherLogger.IsEnabled(LogLevel.Critical) Then logger.Log(LogLevel.Information, eventId, [|ExpensiveMethodCall()|])
                        If _otherLogger.IsEnabled(LogLevel.Critical) Then logger.Log(LogLevel.Warning, exception, ExpensiveMethodCall())
                        If _otherLogger.IsEnabled(LogLevel.Critical) Then logger.Log(LogLevel.[Error], eventId, exception, ExpensiveMethodCall())
                    End Sub
                
                    Function ExpensiveMethodCall() As String
                        Return "very expensive call"
                    End Function
                End Class
                """;

            await VerifyBasicDiagnosticAsync(source);
        }

        [TestMethod]
        public async Task WrongIndexerElementGuardedWorkInLog_ReportsDiagnostic_VB()
        {
            string source = """
                Imports System
                Imports System.Collections.Generic
                Imports Microsoft.Extensions.Logging

                Class C
                    Private _loggers As ILogger()

                    Sub M(loggers As List(Of ILogger), i As Integer, j As Integer)
                        If loggers(0).IsEnabled(LogLevel.Information) Then loggers(1).LogInformation([|ExpensiveMethodCall()|])
                        If loggers(0).IsEnabled(LogLevel.Information) Then loggers(i).LogInformation([|ExpensiveMethodCall()|])
                        If loggers(0).IsEnabled(LogLevel.Information) Then loggers(0).LogInformation(ExpensiveMethodCall())
                        If loggers(i).IsEnabled(LogLevel.Information) Then loggers(j).LogInformation([|ExpensiveMethodCall()|])
                        If loggers(i).IsEnabled(LogLevel.Information) Then loggers(i).LogInformation(ExpensiveMethodCall())

                        If _loggers(0).IsEnabled(LogLevel.Information) Then _loggers(1).LogInformation([|ExpensiveMethodCall()|])
                        If _loggers(0).IsEnabled(LogLevel.Information) Then _loggers(0).LogInformation(ExpensiveMethodCall())
                        If _loggers(i).IsEnabled(LogLevel.Information) Then _loggers(j).LogInformation([|ExpensiveMethodCall()|])
                        If _loggers(i).IsEnabled(LogLevel.Information) Then _loggers(i).LogInformation(ExpensiveMethodCall())
                    End Sub

                    Function ExpensiveMethodCall() As String
                        Return "very expensive call"
                    End Function
                End Class
                """;

            await VerifyBasicDiagnosticAsync(source);
        }

        [TestMethod]
        public async Task WrongInstanceGuardedWorkInLogWithImplicitReceiver_ReportsDiagnostic_VB()
        {
            // Inside a 'With' block, '.Logger' is accessed through the block's implicit receiver, which is a
            // different object from 'Me' even though both are represented as instance references.
            string source = """
                Imports System
                Imports Microsoft.Extensions.Logging

                Class C
                    Public Property Logger As ILogger

                    Sub M(other As C)
                        With other
                            If .Logger.IsEnabled(LogLevel.Information) Then
                                Me.Logger.LogInformation([|ExpensiveMethodCall()|])
                                Logger.LogInformation([|ExpensiveMethodCall()|])
                            End If

                            If Me.Logger.IsEnabled(LogLevel.Information) Then
                                .Logger.LogInformation([|ExpensiveMethodCall()|])
                                Me.Logger.LogInformation(ExpensiveMethodCall())
                            End If

                            If other.Logger.IsEnabled(LogLevel.Information) Then
                                other.Logger.LogInformation(ExpensiveMethodCall())
                            End If
                        End With
                    End Sub

                    Function ExpensiveMethodCall() As String
                        Return "very expensive call"
                    End Function
                End Class
                """;

            await VerifyBasicDiagnosticAsync(source);
        }

        [TestMethod]
        public async Task WrongInstanceGuardedWorkInLogNamed_ReportsDiagnostic_VB()
        {
            string source = """
                Imports System
                Imports Microsoft.Extensions.Logging
                
                Class C
                    Private _otherLogger As ILogger

                    Sub M(logger As ILogger, eventId As EventId, exception As Exception, formatter As Func(Of String, Exception, String))
                        If _otherLogger.IsEnabled(LogLevel.None) Then logger.Log(LogLevel.Information, eventId, [|ExpensiveMethodCall()|], exception, formatter)
                        If _otherLogger.IsEnabled(LogLevel.None) Then logger.Log(LogLevel.Information, [|ExpensiveMethodCall()|])
                        If _otherLogger.IsEnabled(LogLevel.None) Then logger.Log(LogLevel.Information, eventId, [|ExpensiveMethodCall()|])
                        If _otherLogger.IsEnabled(LogLevel.None) Then logger.Log(LogLevel.Information, exception, [|ExpensiveMethodCall()|])
                        If _otherLogger.IsEnabled(LogLevel.None) Then logger.Log(LogLevel.Information, eventId, exception, [|ExpensiveMethodCall()|])
                    End Sub
                
                    Function ExpensiveMethodCall() As String
                        Return "very expensive call"
                    End Function
                End Class
                """;

            await VerifyBasicDiagnosticAsync(source);
        }

        [TestMethod]
        public async Task WrongInstanceGuardedWorkInLoggerMessage_ReportsDiagnostic_VB()
        {
            string source = """
                Imports System
                Imports System.Runtime.CompilerServices
                Imports Microsoft.Extensions.Logging
                
                Partial Module C
                    Private _otherLogger As ILogger

                	<Extension>
                	<LoggerMessage(EventId:=0, Level:=LogLevel.Information, Message:="Static log level `{argument}`")>
                	Partial Private Sub StaticLogLevel(logger As ILogger, argument As String)
                	End Sub
                
                	<Extension>
                	<LoggerMessage(EventId:=1, Message:="Dynamic log level `{argument}`")>
                	Partial Private Sub DynamicLogLevel(logger As ILogger, level As LogLevel, argument As String)
                	End Sub
                
                	Sub M(logger As ILogger)
                        If _otherLogger.IsEnabled(LogLevel.None) Then logger.StaticLogLevel([|ExpensiveMethodCall()|])
                        If _otherLogger.IsEnabled(LogLevel.None) Then logger.DynamicLogLevel(LogLevel.Information, [|ExpensiveMethodCall()|])
                	End Sub
                
                    Function ExpensiveMethodCall() As String
                        Return "very expensive call"
                    End Function
                End Module
                """;

            await VerifyBasicDiagnosticAsync(source);
        }

        [TestMethod]
        public async Task GuardAfterLogInvocation_ReportsDiagnostic_VB()
        {
            string source = """
                Imports System
                Imports Microsoft.Extensions.Logging
                
                Class C
                    Sub M(logger As ILogger)
                        logger.Log(LogLevel.Debug, [|ExpensiveMethodCall()|])

                        If logger.IsEnabled(LogLevel.Debug) Then Return
                    End Sub
                
                    Function ExpensiveMethodCall() As String
                        Return "very expensive call"
                    End Function
                End Class
                """;

            await VerifyBasicDiagnosticAsync(source);
        }

        [TestMethod]
        [DynamicData(nameof(LogLevels))]
        public async Task GuardedWorkInStaticLoggerMessage_NoDiagnostic_VB(string logLevel)
        {
            string source = $$"""
                Imports System
                Imports Microsoft.Extensions.Logging

                Partial Class C
                    Private _logger As ILogger

                    <LoggerMessage(EventId:=0, Level:=LogLevel.{{logLevel}}, Message:="Static log level `{argument}`")>
                    Partial Private Shared Sub StaticLogLevel(logger As ILogger, argument As String)
                    End Sub

                    <LoggerMessage(EventId:=1, Message:="Dynamic log level `{argument}`")>
                    Partial Private Shared Sub DynamicLogLevel(logger As ILogger, level As LogLevel, argument As String)
                    End Sub

                    Sub M(logger As ILogger)
                        If logger.IsEnabled(LogLevel.{{logLevel}}) Then StaticLogLevel(logger, ExpensiveMethodCall())
                        If logger.IsEnabled(LogLevel.{{logLevel}}) Then C.DynamicLogLevel(logger, LogLevel.{{logLevel}}, ExpensiveMethodCall())
                        If _logger.IsEnabled(LogLevel.{{logLevel}}) Then StaticLogLevel(_logger, ExpensiveMethodCall())
                    End Sub

                    Function ExpensiveMethodCall() As String
                        Return "very expensive call"
                    End Function
                End Class
                """;

            await VerifyBasicDiagnosticAsync(source);
        }

        [TestMethod]
        [DynamicData(nameof(LogLevels))]
        public async Task GuardedWorkInInstanceLoggerMessage_NoDiagnostic_VB(string logLevel)
        {
            string source = $$"""
                Imports System
                Imports Microsoft.Extensions.Logging

                Partial Class C
                    Private _logger As ILogger

                    <LoggerMessage(EventId:=0, Level:=LogLevel.{{logLevel}}, Message:="Static log level `{argument}`")>
                    Partial Private Sub StaticLogLevel(argument As String)
                    End Sub

                    <LoggerMessage(EventId:=1, Message:="Dynamic log level `{argument}`")>
                    Partial Private Sub DynamicLogLevel(level As LogLevel, argument As String)
                    End Sub

                    Sub M(other As C)
                        If _logger.IsEnabled(LogLevel.{{logLevel}}) Then StaticLogLevel(ExpensiveMethodCall())
                        If Me._logger.IsEnabled(LogLevel.{{logLevel}}) Then Me.DynamicLogLevel(LogLevel.{{logLevel}}, ExpensiveMethodCall())
                        If other._logger.IsEnabled(LogLevel.{{logLevel}}) Then other.StaticLogLevel(ExpensiveMethodCall())
                    End Sub

                    Function ExpensiveMethodCall() As String
                        Return "very expensive call"
                    End Function
                End Class
                """;

            await VerifyBasicDiagnosticAsync(source);
        }

        [TestMethod]
        public async Task WrongInstanceGuardedWorkInStaticLoggerMessage_ReportsDiagnostic_VB()
        {
            string source = """
                Imports System
                Imports Microsoft.Extensions.Logging

                Partial Class C
                    Private _otherLogger As ILogger

                    <LoggerMessage(EventId:=0, Level:=LogLevel.Information, Message:="Static log level `{argument}`")>
                    Partial Private Shared Sub StaticLogLevel(logger As ILogger, argument As String)
                    End Sub

                    Sub M(logger As ILogger)
                        If _otherLogger.IsEnabled(LogLevel.Information) Then StaticLogLevel(logger, [|ExpensiveMethodCall()|])
                        If logger.IsEnabled(LogLevel.Information) Then StaticLogLevel(_otherLogger, [|ExpensiveMethodCall()|])
                    End Sub

                    Function ExpensiveMethodCall() As String
                        Return "very expensive call"
                    End Function
                End Class
                """;

            await VerifyBasicDiagnosticAsync(source);
        }

        [TestMethod]
        public async Task GuardedWorkInStaticLoggerMessageWithMultipleLoggerParameters_UsesFirstLoggerParameter_VB()
        {
            string source = """
                Imports System
                Imports Microsoft.Extensions.Logging

                Partial Class C
                    <LoggerMessage(EventId:=0, Level:=LogLevel.Information, Message:="Other logger `{other}` `{argument}`")>
                    Partial Private Shared Sub TwoLoggers(logger As ILogger, other As ILogger, argument As String)
                    End Sub

                    Sub M(logger As ILogger, otherLogger As ILogger)
                        If logger.IsEnabled(LogLevel.Information) Then TwoLoggers(other:=otherLogger, logger:=logger, argument:=ExpensiveMethodCall())
                        If otherLogger.IsEnabled(LogLevel.Information) Then TwoLoggers(other:=otherLogger, logger:=logger, [|argument:=ExpensiveMethodCall()|])
                    End Sub

                    Function ExpensiveMethodCall() As String
                        Return "very expensive call"
                    End Function
                End Class
                """;

            await VerifyBasicDiagnosticAsync(source);
        }

        [TestMethod]
        public async Task GuardedWorkInExtensionLoggerMessageWithGenericLoggerConstraint_UsesLoggerParameter_VB()
        {
            // 'TLogger' has only a boxing conversion to 'ILogger', so the source generator uses the 'logger'
            // parameter rather than the extension method's receiver.
            string source = """
                Imports System
                Imports System.Runtime.CompilerServices
                Imports Microsoft.Extensions.Logging

                Partial Module C
                    <Extension>
                    <LoggerMessage(EventId:=0, Level:=LogLevel.Information, Message:="Candidate `{candidate}` `{argument}`")>
                    Partial Private Sub Message(Of TLogger As ILogger)(candidate As TLogger, logger As ILogger, argument As String)
                    End Sub

                    Sub M(candidate As ILogger, logger As ILogger)
                        If logger.IsEnabled(LogLevel.Information) Then candidate.Message(logger, ExpensiveMethodCall())
                        If logger.IsEnabled(LogLevel.Information) Then candidate.Message(argument:=ExpensiveMethodCall(), logger:=logger)
                        If candidate.IsEnabled(LogLevel.Information) Then candidate.Message(logger, [|ExpensiveMethodCall()|])
                    End Sub

                    Function ExpensiveMethodCall() As String
                        Return "very expensive call"
                    End Function
                End Module
                """;

            await VerifyBasicDiagnosticAsync(source);
        }

        [TestMethod]
        public async Task WrongInstanceGuardedWorkInInstanceLoggerMessage_ReportsDiagnostic_VB()
        {
            string source = """
                Imports System
                Imports Microsoft.Extensions.Logging

                Partial Class C
                    Private _logger As ILogger

                    <LoggerMessage(EventId:=0, Level:=LogLevel.Information, Message:="Static log level `{argument}`")>
                    Partial Private Sub StaticLogLevel(argument As String)
                    End Sub

                    Sub M(logger As ILogger, other As C)
                        If logger.IsEnabled(LogLevel.Information) Then StaticLogLevel([|ExpensiveMethodCall()|])
                        If _logger.IsEnabled(LogLevel.Information) Then other.StaticLogLevel([|ExpensiveMethodCall()|])
                        If _logger.IsEnabled(LogLevel.Critical) Then StaticLogLevel([|ExpensiveMethodCall()|])
                    End Sub

                    Function ExpensiveMethodCall() As String
                        Return "very expensive call"
                    End Function
                End Class
                """;

            await VerifyBasicDiagnosticAsync(source);
        }

        // Boxing tests

        [TestMethod]
        public async Task ArgumentIsBoxed_ReportsDiagnostic_VB()
        {
            string source = $$"""
                Imports System
                Imports Microsoft.Extensions.Logging

                Class C
                    Sub M(logger As ILogger, eventId As EventId, exception As Exception, formatter As Func(Of Object, Exception, String))
                        logger.Log(LogLevel.Debug, eventId, [|42|], exception, formatter)
                    End Sub
                End Class
                """;

            await VerifyBasicDiagnosticAsync(source);
        }

        [TestMethod]
        public async Task ArgumentIsUnboxed_NoDiagnostic_VB()
        {
            string source = $$"""
                Imports System
                Imports Microsoft.Extensions.Logging

                Class C
                    Sub M(logger As ILogger, eventId As EventId, exception As Exception, formatter As Func(Of Integer, Exception, String), value As Object)
                        logger.Log(LogLevel.Debug, eventId, CType(value, Integer), exception, formatter)
                    End Sub
                End Class
                """;

            await VerifyBasicDiagnosticAsync(source);
        }

        [TestMethod]
        public async Task SimpleValueTypeCast_NoDiagnostic_VB()
        {
            string source = """
                Imports System
                Imports Microsoft.Extensions.Logging

                Class C
                    Sub M(logger As ILogger, eventId As EventId, exception As Exception, formatter As Func(Of Long, Exception, String), value As Integer)
                        logger.Log(LogLevel.Debug, eventId, CLng(value), exception, formatter)
                    End Sub
                End Class
                """;

            await VerifyBasicDiagnosticAsync(source);
        }

        [TestMethod]
        public async Task ReferenceTypeCast_NoDiagnostic_VB()
        {
            string source = """
                Imports System
                Imports Microsoft.Extensions.Logging

                Class C
                    Sub M(logger As ILogger, eventId As EventId, exception As Exception, formatter As Func(Of Object, Exception, String), value As String)
                        logger.Log(LogLevel.Debug, eventId, CObj(value), exception, formatter)
                    End Sub
                End Class
                """;

            await VerifyBasicDiagnosticAsync(source);
        }

        [TestMethod]
        public async Task ReferenceTypeDowncast_NoDiagnostic_VB()
        {
            string source = """
                Imports System
                Imports Microsoft.Extensions.Logging

                Class C
                    Sub M(logger As ILogger, eventId As EventId, exception As Exception, formatter As Func(Of String, Exception, String), value As Object)
                        logger.Log(LogLevel.Debug, eventId, CStr(value), exception, formatter)
                    End Sub
                End Class
                """;

            await VerifyBasicDiagnosticAsync(source);
        }

        [TestMethod]
        public async Task BinaryOperationWithBoxing_ReportsDiagnostic_VB()
        {
            string source = """
                Imports System
                Imports Microsoft.Extensions.Logging

                Class C
                    Sub M(logger As ILogger, eventId As EventId, exception As Exception, formatter As Func(Of String, Exception, String))
                        logger.Log(LogLevel.Debug, eventId, [|"Hello " + 42|], exception, formatter)
                    End Sub
                End Class
                """;

            await VerifyBasicDiagnosticAsync(source);
        }

        [TestMethod]
        public async Task ImplicitBoxingParamsArrayCreation_ReportsDiagnostic_VB()
        {
            string source = """
                Imports System
                Imports Microsoft.Extensions.Logging

                Class C
                    Sub M(logger As ILogger)
                        [|logger.LogInformation("Test: {Number1} and {Number2}", 1, 2)|]
                    End Sub
                End Class
                """;

            await VerifyBasicDiagnosticAsync(source);
        }

        // Tests for trivial operations that should not be flagged

        [TestMethod]
        public async Task GetTypeInLog_NoDiagnostic_CS()
        {
            string source = """
                using System;
                using Microsoft.Extensions.Logging;

                class C
                {
                    void M(ILogger logger, EventId eventId, Exception exception, Func<Type, Exception, string> formatter, object obj)
                    {
                        logger.Log(LogLevel.Debug, eventId, obj.GetType(), exception, formatter);
                    }
                }
                """;

            await VerifyCSharpDiagnosticAsync(source);
        }

        [TestMethod]
        public async Task GetTypeNameInLog_NoDiagnostic_CS()
        {
            string source = """
                using System;
                using Microsoft.Extensions.Logging;

                class C
                {
                    void M(ILogger logger, EventId eventId, Exception exception, Func<string, Exception, string> formatter, object obj)
                    {
                        logger.Log(LogLevel.Debug, eventId, obj.GetType().Name, exception, formatter);
                    }
                }
                """;

            await VerifyCSharpDiagnosticAsync(source);
        }

        [TestMethod]
        public async Task GetTypeFullNameInLog_NoDiagnostic_CS()
        {
            string source = """
                using System;
                using Microsoft.Extensions.Logging;

                class C
                {
                    void M(ILogger logger, EventId eventId, Exception exception, Func<string, Exception, string> formatter, object obj)
                    {
                        logger.Log(LogLevel.Debug, eventId, obj.GetType().FullName, exception, formatter);
                    }
                }
                """;

            await VerifyCSharpDiagnosticAsync(source);
        }

        [TestMethod]
        [DynamicData(nameof(LogLevels))]
        public async Task GetTypeInLogNamed_NoDiagnostic_CS(string logLevel)
        {
            string source = $$"""
                using System;
                using Microsoft.Extensions.Logging;

                class C
                {
                    void M(ILogger logger, EventId eventId, Exception exception, object obj)
                    {
                        logger.Log{{logLevel}}(obj.GetType().Name);
                        logger.Log{{logLevel}}(eventId, obj.GetType().FullName);
                    }
                }
                """;

            await VerifyCSharpDiagnosticAsync(source);
        }

        [TestMethod]
        public async Task GetHashCodeOnReferenceTypeInLog_NoDiagnostic_CS()
        {
            string source = """
                using System;
                using Microsoft.Extensions.Logging;

                class C
                {
                    void M(ILogger logger, EventId eventId, Exception exception, Func<int, Exception, string> formatter, object obj)
                    {
                        logger.Log(LogLevel.Debug, eventId, obj.GetHashCode(), exception, formatter);
                    }
                }
                """;

            await VerifyCSharpDiagnosticAsync(source);
        }

        [TestMethod]
        public async Task GetHashCodeOnValueTypeInLog_ReportsDiagnostic_CS()
        {
            string source = """
                using System;
                using Microsoft.Extensions.Logging;

                class C
                {
                    void M(ILogger logger, EventId eventId, Exception exception, Func<int, Exception, string> formatter, int value)
                    {
                        logger.Log(LogLevel.Debug, eventId, [|value.GetHashCode()|], exception, formatter);
                    }
                }
                """;

            await VerifyCSharpDiagnosticAsync(source);
        }

        [TestMethod]
        public async Task StopwatchGetTimestampInLog_NoDiagnostic_CS()
        {
            string source = """
                using System;
                using System.Diagnostics;
                using Microsoft.Extensions.Logging;

                class C
                {
                    void M(ILogger logger, EventId eventId, Exception exception, Func<long, Exception, string> formatter)
                    {
                        logger.Log(LogLevel.Debug, eventId, Stopwatch.GetTimestamp(), exception, formatter);
                    }
                }
                """;

            await VerifyCSharpDiagnosticAsync(source);
        }

        // Tests for LogLevel configuration

        [TestMethod]
        public async Task InformationLevelWithDefaultConfig_ReportsDiagnostic_CS()
        {
            string source = """
                using System;
                using Microsoft.Extensions.Logging;

                class C
                {
                    void M(ILogger logger, EventId eventId, Exception exception, Func<string, Exception, string> formatter)
                    {
                        logger.Log(LogLevel.Information, eventId, [|exception.ToString()|], exception, formatter);
                    }
                }
                """;

            await VerifyCSharpDiagnosticAsync(source);
        }

        [TestMethod]
        public async Task WarningLevelWithDefaultConfig_NoDiagnostic_CS()
        {
            string source = """
                using System;
                using Microsoft.Extensions.Logging;

                class C
                {
                    void M(ILogger logger, EventId eventId, Exception exception, Func<string, Exception, string> formatter)
                    {
                        logger.Log(LogLevel.Warning, eventId, exception.ToString(), exception, formatter);
                    }
                }
                """;

            await VerifyCSharpDiagnosticAsync(source);
        }

        [TestMethod]
        public async Task WarningLevelWithConfiguredMaxWarning_ReportsDiagnostic_CS()
        {
            string source = """
                using System;
                using Microsoft.Extensions.Logging;

                class C
                {
                    void M(ILogger logger, EventId eventId, Exception exception, Func<string, Exception, string> formatter)
                    {
                        logger.Log(LogLevel.Warning, eventId, [|exception.ToString()|], exception, formatter);
                    }
                }
                """;

            var editorconfig = ("/.editorconfig", """
                is_global = true
                
                dotnet_code_quality.CA1873.max_log_level = warning
                """);

            await VerifyCSharpDiagnosticAsync(source, editorConfigText: editorconfig);
        }

        [TestMethod]
        public async Task ErrorLevelWithConfiguredMaxWarning_NoDiagnostic_CS()
        {
            string source = """
                using System;
                using Microsoft.Extensions.Logging;

                class C
                {
                    void M(ILogger logger, EventId eventId, Exception exception, Func<string, Exception, string> formatter)
                    {
                        logger.Log(LogLevel.Error, eventId, exception.ToString(), exception, formatter);
                    }
                }
                """;

            var editorconfig = ("/.editorconfig", """
                is_global = true
                
                dotnet_code_quality.CA1873.max_log_level = warning
                """);

            await VerifyCSharpDiagnosticAsync(source, editorConfigText: editorconfig);
        }

        [TestMethod]
        public async Task TraceLevelWithConfiguredMaxTrace_ReportsDiagnostic_CS()
        {
            string source = """
                using System;
                using Microsoft.Extensions.Logging;

                class C
                {
                    void M(ILogger logger, EventId eventId, Exception exception, Func<string, Exception, string> formatter)
                    {
                        logger.Log(LogLevel.Trace, eventId, [|exception.ToString()|], exception, formatter);
                    }
                }
                """;

            var editorconfig = ("/.editorconfig", """
                is_global = true
                
                dotnet_code_quality.CA1873.max_log_level = trace
                """);

            await VerifyCSharpDiagnosticAsync(source, editorConfigText: editorconfig);
        }

        [TestMethod]
        public async Task CriticalLevelWithConfiguredMaxCritical_ReportsDiagnostic_CS()
        {
            string source = """
                using System;
                using Microsoft.Extensions.Logging;

                class C
                {
                    void M(ILogger logger, EventId eventId, Exception exception, Func<string, Exception, string> formatter)
                    {
                        logger.Log(LogLevel.Critical, eventId, [|exception.ToString()|], exception, formatter);
                    }
                }
                """;

            var editorconfig = ("/.editorconfig", """
                is_global = true
                
                dotnet_code_quality.CA1873.max_log_level = critical
                """);

            await VerifyCSharpDiagnosticAsync(source, editorConfigText: editorconfig);
        }

        [TestMethod]
        public async Task LoggerMessageInformationLevelWithDefaultConfig_ReportsDiagnostic_CS()
        {
            string source = """
                using System;
                using Microsoft.Extensions.Logging;

                partial class C
                {
                    [LoggerMessage(EventId = 0, Level = LogLevel.Information, Message = "Message")]
                    static partial void LogMethod(ILogger logger, string arg);

                    void M(ILogger logger, Exception exception)
                    {
                        LogMethod(logger, [|exception.ToString()|]);
                    }
                }
                """;

            await VerifyCSharpDiagnosticAsync(source);
        }

        [TestMethod]
        public async Task LoggerMessageWarningLevelWithDefaultConfig_NoDiagnostic_CS()
        {
            string source = """
                using System;
                using Microsoft.Extensions.Logging;

                partial class C
                {
                    [LoggerMessage(EventId = 0, Level = LogLevel.Warning, Message = "Message")]
                    static partial void LogMethod(ILogger logger, string arg);

                    void M(ILogger logger, Exception exception)
                    {
                        LogMethod(logger, exception.ToString());
                    }
                }
                """;

            await VerifyCSharpDiagnosticAsync(source);
        }

        [TestMethod]
        public async Task LoggerMessageWarningLevelWithConfiguredMaxWarning_ReportsDiagnostic_CS()
        {
            string source = """
                using System;
                using Microsoft.Extensions.Logging;

                partial class C
                {
                    [LoggerMessage(EventId = 0, Level = LogLevel.Warning, Message = "Message")]
                    static partial void LogMethod(ILogger logger, string arg);

                    void M(ILogger logger, Exception exception)
                    {
                        LogMethod(logger, [|exception.ToString()|]);
                    }
                }
                """;

            var editorconfig = ("/.editorconfig", """
                is_global = true
                
                dotnet_code_quality.CA1873.max_log_level = warning
                """);

            await VerifyCSharpDiagnosticAsync(source, editorConfigText: editorconfig);
        }

        [TestMethod]
        public async Task LoggerMessageErrorLevelWithConfiguredMaxWarning_NoDiagnostic_CS()
        {
            string source = """
                using System;
                using Microsoft.Extensions.Logging;

                partial class C
                {
                    [LoggerMessage(EventId = 0, Level = LogLevel.Error, Message = "Message")]
                    static partial void LogMethod(ILogger logger, string arg);

                    void M(ILogger logger, Exception exception)
                    {
                        LogMethod(logger, exception.ToString());
                    }
                }
                """;

            var editorconfig = ("/.editorconfig", """
                is_global = true
                
                dotnet_code_quality.CA1873.max_log_level = warning
                """);

            await VerifyCSharpDiagnosticAsync(source, editorConfigText: editorconfig);
        }

        [TestMethod]
        public async Task LoggerMessageDynamicLevelWithDefaultConfig_ReportsDiagnostic_CS()
        {
            string source = """
                using System;
                using Microsoft.Extensions.Logging;

                partial class C
                {
                    [LoggerMessage(EventId = 0, Message = "Message")]
                    static partial void LogMethod(ILogger logger, LogLevel level, string arg);

                    void M(ILogger logger, Exception exception)
                    {
                        LogMethod(logger, LogLevel.Information, [|exception.ToString()|]);
                    }
                }
                """;

            await VerifyCSharpDiagnosticAsync(source);
        }

        [TestMethod]
        public async Task ExtensionMethodLogInformationWithDefaultConfig_ReportsDiagnostic_CS()
        {
            string source = """
                using System;
                using Microsoft.Extensions.Logging;

                class C
                {
                    void M(ILogger logger, Exception exception)
                    {
                        logger.LogInformation([|exception.ToString()|]);
                    }
                }
                """;

            await VerifyCSharpDiagnosticAsync(source);
        }

        [TestMethod]
        public async Task ExtensionMethodLogWarningWithDefaultConfig_NoDiagnostic_CS()
        {
            string source = """
                using System;
                using Microsoft.Extensions.Logging;

                class C
                {
                    void M(ILogger logger, Exception exception)
                    {
                        logger.LogWarning(exception.ToString());
                    }
                }
                """;

            await VerifyCSharpDiagnosticAsync(source);
        }

        [TestMethod]
        public async Task ExtensionMethodLogWarningWithConfiguredMaxWarning_ReportsDiagnostic_CS()
        {
            string source = """
                using System;
                using Microsoft.Extensions.Logging;

                class C
                {
                    void M(ILogger logger, Exception exception)
                    {
                        logger.LogWarning([|exception.ToString()|]);
                    }
                }
                """;

            var editorconfig = ("/.editorconfig", """
                is_global = true
                
                dotnet_code_quality.CA1873.max_log_level = warning
                """);

            await VerifyCSharpDiagnosticAsync(source, editorConfigText: editorconfig);
        }

        // Helpers

        private static async Task VerifyCSharpDiagnosticAsync([StringSyntax($"{LanguageNames.CSharp}-Test")] string source, CodeAnalysis.CSharp.LanguageVersion? languageVersion = null, (string, string)? editorConfigText = null)
        {
            var test = new VerifyCS.Test
            {
                TestCode = source,
                FixedCode = source,
                ReferenceAssemblies = Net60WithMELogging,
                LanguageVersion = languageVersion ?? CodeAnalysis.CSharp.LanguageVersion.CSharp10
            };

            if (editorConfigText.HasValue)
            {
                test.TestState.AnalyzerConfigFiles.Add((editorConfigText.Value.Item1, editorConfigText.Value.Item2));
            }

            await test.RunAsync(CancellationToken.None);
        }

        private static async Task VerifyBasicDiagnosticAsync(string source, CodeAnalysis.VisualBasic.LanguageVersion? languageVersion = null, (string, string)? editorConfigText = null)
        {
            var test = new VerifyVB.Test
            {
                TestCode = source,
                FixedCode = source,
                ReferenceAssemblies = Net60WithMELogging,
                LanguageVersion = languageVersion ?? CodeAnalysis.VisualBasic.LanguageVersion.VisualBasic16_9
            };

            if (editorConfigText.HasValue)
            {
                test.TestState.AnalyzerConfigFiles.Add((editorConfigText.Value.Item1, editorConfigText.Value.Item2));
            }

            await test.RunAsync(CancellationToken.None);
        }

        private static readonly ReferenceAssemblies Net60WithMELogging =
            ReferenceAssemblies.Net.Net60.AddPackages([new PackageIdentity("Microsoft.Extensions.Logging", "6.0.0")]);
    }
}
