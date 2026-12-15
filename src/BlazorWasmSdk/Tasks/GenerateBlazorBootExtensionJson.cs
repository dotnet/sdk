// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

#nullable disable

using System.Runtime.Serialization;
using System.Runtime.Serialization.Json;
using Microsoft.Build.Framework;

namespace Microsoft.NET.Sdk.BlazorWebAssembly
{
    public class GenerateBlazorBootExtensionJson : Task
    {
        [Required]
        public string OutputPath { get; set; }

        public override bool Execute()
        {
            try
            {
                using var buffer = new MemoryStream();
                WriteJson(buffer);
                byte[] contents = buffer.ToArray();
                if (!File.Exists(OutputPath) || !contents.AsSpan().SequenceEqual(File.ReadAllBytes(OutputPath)))
                {
                    File.WriteAllBytes(OutputPath, contents);
                }
            }
            catch (Exception ex) when (ex is SerializationException or InvalidDataContractException or IOException or UnauthorizedAccessException)
            {
                Log.LogError(ex.ToString());
            }

            return !Log.HasLoggedErrors;
        }

        // Internal for tests
        public void WriteJson(Stream output)
        {
            var result = new BootExtensionJsonData();

            var serializer = new DataContractJsonSerializer(typeof(BootExtensionJsonData), new DataContractJsonSerializerSettings
            {
                UseSimpleDictionaryFormat = true
            });

            using var writer = JsonReaderWriterFactory.CreateJsonWriter(output, Encoding.UTF8, ownsStream: false, indent: true);
            serializer.WriteObject(writer, result);
        }
    }
}
