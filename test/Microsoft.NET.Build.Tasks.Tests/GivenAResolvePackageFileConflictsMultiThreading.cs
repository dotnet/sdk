// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using FluentAssertions;
using Microsoft.Build.Framework;
using Microsoft.Build.Utilities;
using Microsoft.NET.Build.Tasks.ConflictResolution;

namespace Microsoft.NET.Build.Tasks.UnitTests;
[TestClass]
public class GivenAResolvePackageFileConflictsMultiThreading : IDisposable
{
    private readonly string _testRoot = Path.Combine(AppContext.BaseDirectory, "rpfc_test_" + Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        try { Directory.Delete(_testRoot, true); } catch { }
    }

    [TestMethod]
    public void SharedReferencesRespectHintPathsAndCopyLocalChanges()
    {
        var plan = new ReferenceConflictPlan();
        var first = new TaskItem("A.dll");
        var second = new TaskItem("B.dll");
        first.SetMetadata("Private", "false");
        second.SetMetadata("Private", "false");
        plan.CanSkipReferences([first, second]).Should().BeTrue();

        var next = new TaskItem(second);
        next.SetMetadata("HintPath", Path.Combine("other", "A.dll"));
        plan.CanSkipReferences([first, next]).Should().BeFalse();
        next.RemoveMetadata("HintPath");
        next.RemoveMetadata("Private");
        plan.CanSkipReferences([first, next]).Should().BeFalse();
        next.SetMetadata("Private", "false");
        plan.CanSkipReferences([first, next]).Should().BeTrue();
    }

    [TestMethod]
    public void SharedPlanDoesNotRetainProjectReferencesOrHideNewConflicts()
    {
        var engine = new MockBuildEngine();
        var project = CreateTask(engine);
        project.References = [Reference("A.dll"), Reference("B.dll")];
        project.Execute().Should().BeTrue();

        var next = CreateTask(engine);
        var a = Reference("A.dll");
        a.SetMetadata("Aliases", "local");
        next.References = [a, Reference("B.dll")];
        next.Execute().Should().BeTrue();
        next.ReferencesWithoutConflicts![0].Should().BeSameAs(a);
        next.ReferencesWithoutConflicts[0].GetMetadata("Aliases").Should().Be("local");

        var collision = CreateTask(engine);
        var first = Reference(Path.Combine(_testRoot, "one", "A.dll"));
        var second = Reference(Path.Combine(_testRoot, "two", "A.dll"));
        CreateFile(first.ItemSpec);
        CreateFile(second.ItemSpec);
        first.SetMetadata("AssemblyVersion", "1.0.0.0");
        second.SetMetadata("AssemblyVersion", "2.0.0.0");
        collision.References = [first, second];
        collision.Execute().Should().BeTrue();
        collision.ReferencesWithoutConflicts.Should().ContainSingle().Which.Should().BeSameAs(second);

        static TaskItem Reference(string path)
        {
            var item = new TaskItem(path);
            item.SetMetadata("Private", "false");
            return item;
        }
    }

    /// <summary>
    /// PlatformManifests with a relative ItemSpec must be resolved against the task's
    /// ProjectDirectory (via TaskEnvironment), not the process CWD. We verify this by
    /// pointing at a manifest that exists relative to the project directory but not the
    /// CWD: if path resolution were CWD-based, the task would log CouldNotLoadPlatformManifest.
    /// </summary>
    [TestMethod]
    public void PlatformManifest_ResolvesRelativePathAgainstProjectDir()
    {
        var projectDir = CreateTempDir();

        var manifestRelPath = Path.Combine("manifests_" + Guid.NewGuid().ToString("N"), "PlatformManifest.txt");
        var manifestPath = Path.Combine(projectDir, manifestRelPath);
        Directory.CreateDirectory(Path.GetDirectoryName(manifestPath)!);
        File.WriteAllText(manifestPath, "System.Runtime.dll|Platform.Package|9.0.0.0|9.0.0.0");

        var copyLocalRelPath = Path.Combine("packages", "System.Runtime.dll");
        CreateFile(Path.Combine(projectDir, copyLocalRelPath));
        var copyLocalItem = new MockTaskItem(copyLocalRelPath, new Dictionary<string, string>
        {
            { "NuGetPackageId", "Package.Low" },
            { "AssemblyVersion", "1.0.0.0" },
            { "FileVersion", "1.0.0.0" }
        });

        var engine = new MockBuildEngine();
        var task = CreateTask(engine);
        task.TaskEnvironment = TaskEnvironmentHelper.CreateForTest(projectDir);
        task.PlatformManifests = new ITaskItem[] { new MockTaskItem(manifestRelPath, new Dictionary<string, string>()) };
        task.ReferenceCopyLocalPaths = new ITaskItem[] { copyLocalItem };

        task.Execute().Should().BeTrue("relative PlatformManifests should resolve against ProjectDirectory");
        engine.Errors.Should().BeEmpty("manifest was found via ProjectDirectory-relative resolution");
        task.ReferenceCopyLocalPathsWithoutConflicts.Should().BeEmpty(
            "the platform manifest item from ProjectDirectory should win the runtime conflict");

        var conflict = task.Conflicts.Should().ContainSingle().Which;
        conflict.ItemSpec.Should().Be(copyLocalRelPath);
        conflict.GetMetadata("NuGetPackageId").Should().Be("Package.Low");
        conflict.GetMetadata(nameof(ConflictItemType)).Should().Be(ConflictItemType.CopyLocal.ToString());
    }

    [TestMethod]
    public void PlatformManifest_EmptyPathLogsAndSkips()
    {
        var projectDir = CreateTempDir();

        var engine = new MockBuildEngine();
        var task = CreateTask(engine);
        task.TaskEnvironment = TaskEnvironmentHelper.CreateForTest(projectDir);
        task.PlatformManifests = new ITaskItem[] { new MockTaskItem(string.Empty, new Dictionary<string, string>()) };

        task.Execute().Should().BeFalse("empty PlatformManifests should log and skip without throwing");
        var error = engine.Errors.Should().ContainSingle().Which;
        error.Message.Should().NotContain(projectDir, "the original empty path must not be absolutized");
    }

    /// <summary>
    /// TargetFrameworkDirectories with a relative ItemSpec must preserve the pre-migration
    /// behavior: the derived FrameworkList.xml path is invalid because it is not rooted.
    /// </summary>
    [TestMethod]
    public void TargetFrameworkDirectories_RelativePathLogsNotRootedOriginalPath()
    {
        var projectDir = CreateTempDir();

        var targetFrameworkRelPath = "refpack_" + Guid.NewGuid().ToString("N");
        var expectedFrameworkListPath = Path.Combine(targetFrameworkRelPath, "RedistList", "FrameworkList.xml");
        CreateFrameworkList(Path.Combine(projectDir, targetFrameworkRelPath), "System.Runtime", "9.0.0.0");

        var referenceRelPath = Path.Combine("packages", "System.Runtime.dll");
        CreateFile(Path.Combine(projectDir, referenceRelPath));

        var engine = new MockBuildEngine();
        var task = CreateTask(engine);
        task.TaskEnvironment = TaskEnvironmentHelper.CreateForTest(projectDir);
        task.TargetFrameworkDirectories = new ITaskItem[] { new MockTaskItem(targetFrameworkRelPath, new Dictionary<string, string>()) };
        task.References = new ITaskItem[]
        {
            new MockTaskItem(referenceRelPath, new Dictionary<string, string>
            {
                { "NuGetPackageId", "Package.Low" },
                { "AssemblyVersion", "1.0.0.0" },
                { "FileVersion", "1.0.0.0" }
            })
        };

        task.Execute().Should().BeFalse("relative TargetFrameworkDirectories should remain invalid");
        var error = engine.Errors.Should().ContainSingle().Which;
        error.Message.Should().Contain(expectedFrameworkListPath, "the original relative path must be preserved in the error");
        error.Message.Should().NotContain(projectDir, "the relative path must not be silently absolutized against ProjectDirectory");
        engine.RegisteredTaskObjects.Should().BeEmpty();
    }

    private string CreateTempDir()
    {
        var dir = Path.Combine(_testRoot, Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        return dir;
    }

    private static void CreateFrameworkList(string targetFrameworkDirectory, string assemblyName, string version)
    {
        var redistListDir = Path.Combine(targetFrameworkDirectory, "RedistList");
        Directory.CreateDirectory(redistListDir);
        File.WriteAllText(Path.Combine(redistListDir, "FrameworkList.xml"),
            $"<FileList><File AssemblyName=\"{assemblyName}\" Version=\"{version}\" /></FileList>");
    }

    private static void CreateFile(string path)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllBytes(path, Array.Empty<byte>());
    }

    private static ResolvePackageFileConflicts CreateTask(MockBuildEngine engine)
    {
        var task = new ResolvePackageFileConflicts();
        task.BuildEngine = engine;
        return task;
    }
}
