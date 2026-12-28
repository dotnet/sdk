// Copyright (c) Microsoft Corporation.
// Licensed under the MIT License. See License.txt in the project root for license information.

#nullable disable

namespace Microsoft.Css.Parser.Tokens
{
    internal interface ICssTokenizerFactory
    {
        ICssTokenizer CreateTokenizer();
    }

    internal sealed class DefaultTokenizerFactory : ICssTokenizerFactory
    {
        public ICssTokenizer CreateTokenizer()
        {
            return new CssTokenizer();
        }
    }
}
