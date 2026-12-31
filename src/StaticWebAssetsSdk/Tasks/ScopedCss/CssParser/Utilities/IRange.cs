// Copyright (c) Microsoft Corporation.
// Licensed under the MIT License. See License.txt in the project root for license information.

#nullable disable

namespace Microsoft.Css.Parser.Utilities
{
    /// <summary>
    /// This interface must be implented for items to be in a SortedRangeList container
    /// </summary>
    internal interface IRange
    {
        int Start { get; }
        int Length { get; }
        int AfterEnd { get; } // this must always return Start + Length
    }
}
