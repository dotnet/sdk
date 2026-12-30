// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using Microsoft.Build.Framework;

namespace Microsoft.NET.Build.Tasks.ConflictResolution;

/// <summary>
/// Remember one collision-free sequence per build, never the project's task items.
/// An alias can remove a compile key but cannot introduce a new one. A reference
/// with Private=false has no runtime or platform conflict key.
/// </summary>
internal sealed class ReferenceConflictPlan
{
    private volatile string[]? _paths;

    public bool CanSkipReferences(ITaskItem[] references)
    {
        string[]? paths = _paths;
        if (paths != null && paths.Length == references.Length)
        {
            for (int i = 0; i < paths.Length; i++)
            {
                if (ItemUtilities.IsCopyLocalReference(references[i]) ||
                    !string.Equals(paths[i], ItemUtilities.GetSourcePath(references[i]), StringComparison.Ordinal))
                {
                    return false;
                }
            }

            return true;
        }

        // Prove uniqueness even with all aliases removed. An alias changing
        // on a later invocation cannot introduce a collision.
        var names = new HashSet<string>(StringComparer.Ordinal);
        var candidate = new string[references.Length];
        for (int i = 0; i < references.Length; i++)
        {
            ITaskItem reference = references[i];
            string? path = ItemUtilities.GetSourcePath(reference);
            if (path == null || ItemUtilities.IsCopyLocalReference(reference) ||
                ItemUtilities.GetFileNameForConflict(path) is not { Length: > 0 } name ||
                !names.Add(name))
            {
                return false;
            }

            candidate[i] = path;
        }

        _paths = candidate;
        return true;
    }
}
