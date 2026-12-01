// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Security.AccessControl;
using System.Security.Principal;
using Microsoft.DotNet.Cli.Utils;

namespace Microsoft.DotNet.Cli.Commands.Test.Terminal;

internal static class FileUtilities
{
    internal static readonly StringComparison PathComparison = GetIsFileSystemCaseSensitive() ? StringComparison.Ordinal : StringComparison.OrdinalIgnoreCase;

    internal static readonly StringComparer PathComparer = GetIsFileSystemCaseSensitive() ? StringComparer.Ordinal : StringComparer.OrdinalIgnoreCase;

    /// <summary>
    /// Determines whether the file system is case sensitive.
    /// Copied from https://github.com/dotnet/runtime/blob/73ba11f3015216b39cb866d9fb7d3d25e93489f2/src/libraries/Common/src/System/IO/PathInternal.CaseSensitivity.cs#L41-L59 .
    /// </summary>
    public static bool GetIsFileSystemCaseSensitive()
    {
        ValidateTempDirectory(Path.GetTempPath());
        DirectoryInfo? directory = null;
        try
        {
            directory = CreatePrivateTempDirectoryCore("dotnet-test-case-");
            string fileName = "CASESENSITIVETEST" + Guid.NewGuid().ToString("N");
            string pathWithUpperCase = Path.Combine(directory.FullName, fileName);
            using (new FileStream(pathWithUpperCase, FileMode.CreateNew, FileAccess.ReadWrite, FileShare.None, 0x1000, FileOptions.DeleteOnClose))
            {
                string lowerCased = Path.Combine(directory.FullName, fileName.ToLowerInvariant());
                return !File.Exists(lowerCased);
            }
        }
        catch (Exception exc)
        {
            // In case something goes terribly wrong, we don't want to fail just because
            // of a casing test, so we assume case-insensitive-but-preserving.
            Logger.LogTrace($"Casing test failed: {exc}");
            return false;
        }
        finally
        {
            if (directory is not null)
            {
                DeleteTemporaryDirectory(directory);
            }
        }
    }

    internal static DirectoryInfo CreatePrivateTempDirectory(string prefix)
    {
        ValidateTempDirectory(Path.GetTempPath());
        return CreatePrivateTempDirectoryCore(prefix);
    }

    private static DirectoryInfo CreatePrivateTempDirectoryCore(string prefix)
    {
        DirectoryInfo directory = OperatingSystem.IsWindows()
            ? CreatePrivateWindowsTempDirectory(prefix)
            : Directory.CreateTempSubdirectory(prefix);

        try
        {
            if (!OperatingSystem.IsWindows())
            {
                const UnixFileMode ownerAccess = UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute;
                const UnixFileMode otherAccess = UnixFileMode.GroupRead | UnixFileMode.GroupWrite | UnixFileMode.GroupExecute |
                    UnixFileMode.OtherRead | UnixFileMode.OtherWrite | UnixFileMode.OtherExecute;
                UnixFileMode mode = directory.UnixFileMode;
                if ((mode & otherAccess) != 0)
                {
                    throw new IOException($"The temporary directory '{directory.FullName}' is accessible to other users.");
                }

                if ((mode & ownerAccess) != ownerAccess)
                {
                    directory.UnixFileMode = mode | ownerAccess;
                    mode = directory.UnixFileMode;
                    if ((mode & (ownerAccess | otherAccess)) != ownerAccess)
                    {
                        throw new IOException($"Could not set private permissions on temporary directory '{directory.FullName}'.");
                    }
                }
            }

            return directory;
        }
        catch
        {
            DeleteTemporaryDirectory(directory);
            throw;
        }
    }

    [System.Runtime.Versioning.SupportedOSPlatform("windows")]
    private static DirectoryInfo CreatePrivateWindowsTempDirectory(string prefix)
    {
        string tempPath = Path.GetTempPath();
        Directory.CreateDirectory(tempPath);
        using WindowsIdentity identity = WindowsIdentity.GetCurrent();
        SecurityIdentifier user = identity.User
            ?? throw new IOException("Could not determine the current user's security identifier.");
        var security = new DirectorySecurity();
        security.SetAccessRuleProtection(isProtected: true, preserveInheritance: false);
        security.AddAccessRule(new FileSystemAccessRule(
            user,
            FileSystemRights.FullControl,
            InheritanceFlags.ContainerInherit | InheritanceFlags.ObjectInherit,
            PropagationFlags.None,
            AccessControlType.Allow));
        byte[] descriptor = security.GetSecurityDescriptorBinaryForm();
        GCHandle handle = GCHandle.Alloc(descriptor, GCHandleType.Pinned);
        try
        {
            var attributes = new WindowsSecurityAttributes
            {
                Length = Marshal.SizeOf<WindowsSecurityAttributes>(),
                SecurityDescriptor = handle.AddrOfPinnedObject(),
            };
            for (int attempt = 0; attempt < 10; attempt++)
            {
                string path = Path.Combine(tempPath, prefix + Path.GetRandomFileName());
                if (CreateWindowsDirectory(path, in attributes))
                {
                    return new DirectoryInfo(path);
                }

                int error = Marshal.GetLastPInvokeError();
                if (error != 183) // ERROR_ALREADY_EXISTS
                {
                    throw new IOException($"Could not create temporary directory '{path}'.", new Win32Exception(error));
                }
            }

            throw new IOException("Could not create a unique temporary directory.");
        }
        finally
        {
            handle.Free();
        }
    }

    internal static void ValidateTempDirectory(string path)
    {
        if (OperatingSystem.IsLinux())
        {
            string absolutePath = Path.IsPathFullyQualified(path) ? path : Path.Join(Environment.CurrentDirectory, path);
            uint userId = GetEffectiveUserId();
            string resolvedPath = ValidateLinuxDirectory(absolutePath, userId, 0);
            if (absolutePath.Split(Path.DirectorySeparatorChar).Contains(".."))
            {
                string normalizedPath = ValidateLinuxDirectory(Path.GetFullPath(absolutePath), userId, 0);
                if (!string.Equals(resolvedPath, normalizedPath, StringComparison.Ordinal))
                {
                    throw new IOException($"The temporary directory path '{path}' does not resolve consistently after normalization.");
                }
            }
        }
    }

    private static string ValidateLinuxDirectory(string path, uint userId, int linkDepth)
    {
        if (linkDepth > 40)
        {
            throw new IOException($"Too many symbolic links in temporary directory path '{path}'.");
        }

        string current = Path.DirectorySeparatorChar.ToString();
        ValidateLinuxEntry(current, userId, out _);

        foreach (string component in path.Split(Path.DirectorySeparatorChar, StringSplitOptions.RemoveEmptyEntries))
        {
            if (component == ".")
            {
                continue;
            }

            if (component == "..")
            {
                current = Path.GetDirectoryName(current) ?? current;
                continue;
            }

            string candidate = Path.Join(current, component);
            ValidateLinuxEntry(candidate, userId, out bool isSymbolicLink);
            if (isSymbolicLink)
            {
                string target = new DirectoryInfo(candidate).LinkTarget
                    ?? throw new IOException($"Could not resolve temporary directory link '{candidate}'.");
                current = ValidateLinuxDirectory(
                    Path.IsPathFullyQualified(target) ? target : Path.Join(current, target),
                    userId,
                    linkDepth + 1);
            }
            else
            {
                current = candidate;
            }
        }

        return current;
    }

    private static void ValidateLinuxEntry(string path, uint userId, out bool isSymbolicLink)
    {
        const int atCurrentDirectory = -100;
        const int noFollowSymbolicLink = 0x100;
        const uint requiredFields = 0x1 | 0x2 | 0x8;
        const ushort fileTypeMask = 0xF000;
        const ushort directoryType = 0x4000;
        const ushort symbolicLinkType = 0xA000;

        // The statx ABI is consistent across Linux architectures, including libc implementations without a statx export.
        nint syscallNumber = RuntimeInformation.ProcessArchitecture switch
        {
            Architecture.X64 => 332,
            Architecture.X86 or Architecture.Ppc64le => 383,
            Architecture.Arm or Architecture.Armv6 => 397,
            Architecture.Arm64 or Architecture.LoongArch64 or Architecture.RiscV64 => 291,
            Architecture.S390x => 379,
            _ => throw new PlatformNotSupportedException("Cannot validate temporary directory ownership on this Linux architecture."),
        };

        if (Statx(syscallNumber, atCurrentDirectory, path, noFollowSymbolicLink, requiredFields, out LinuxFileStatus status) != 0)
        {
            throw new IOException($"Could not validate the temporary directory path '{path}'.", new Win32Exception(Marshal.GetLastPInvokeError()));
        }

        if ((status.Mask & requiredFields) != requiredFields || (status.UserId != 0 && status.UserId != userId))
        {
            throw new IOException($"The temporary directory path '{path}' is not owned by the current user or root.");
        }

        ushort fileType = (ushort)(status.Mode & fileTypeMask);
        isSymbolicLink = fileType == symbolicLinkType;
        if (!isSymbolicLink)
        {
            UnixFileMode mode = (UnixFileMode)status.Mode;
            if (fileType != directoryType)
            {
                throw new IOException($"The temporary directory path '{path}' is not a directory.");
            }

            if ((mode & (UnixFileMode.GroupWrite | UnixFileMode.OtherWrite)) != 0
                && (mode & UnixFileMode.StickyBit) == 0)
            {
                throw new IOException($"The temporary directory path '{path}' is shared and non-sticky.");
            }
        }
    }

    private static void DeleteTemporaryDirectory(DirectoryInfo directory)
    {
        try
        {
            directory.Delete();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Logger.LogTrace($"Failed to delete temporary directory '{directory.FullName}': {ex}");
        }
    }

    [StructLayout(LayoutKind.Explicit, Size = 256)]
    private struct LinuxFileStatus
    {
        [FieldOffset(0)]
        public uint Mask;

        [FieldOffset(20)]
        public uint UserId;

        [FieldOffset(28)]
        public ushort Mode;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct WindowsSecurityAttributes
    {
        public int Length;
        public nint SecurityDescriptor;
        public int InheritHandle;
    }

    [DllImport("kernel32.dll", EntryPoint = "CreateDirectoryW", CharSet = CharSet.Unicode, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool CreateWindowsDirectory(string path, in WindowsSecurityAttributes attributes);

    [DllImport("libc", EntryPoint = "geteuid")]
    private static extern uint GetEffectiveUserId();

    [DllImport("libc", EntryPoint = "syscall", SetLastError = true)]
    private static extern nint Statx(
        nint number,
        int directoryFileDescriptor,
        [MarshalAs(UnmanagedType.LPUTF8Str)] string path,
        int flags,
        uint mask,
        out LinuxFileStatus status);
}
