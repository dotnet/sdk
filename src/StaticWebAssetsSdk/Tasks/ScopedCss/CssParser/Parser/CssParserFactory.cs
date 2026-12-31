// Copyright (c) Microsoft Corporation.
// Licensed under the MIT License. See License.txt in the project root for license information.

#nullable disable

namespace Microsoft.Css.Parser.Parser
{
    internal interface ICssParserFactory
    {
        ICssParser CreateParser();
    }

    internal class DefaultParserFactory : ICssParserFactory
    {
        public ICssParser CreateParser()
        {
            return new CssParser();
        }
    }
}
