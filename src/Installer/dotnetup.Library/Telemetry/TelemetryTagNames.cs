// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

namespace Microsoft.DotNet.Tools.Bootstrapper.Telemetry;

/// <summary>
/// Constants for telemetry tag names used across dotnetup.
/// Centralizes tag names to prevent typos and enable rename-safe refactoring.
/// </summary>
internal static class TelemetryTagNames
{
    // Command-level tags
    public const string CommandName = "command.name";
    public const string ExitCode = "exit.code";
    public const string SessionId = "session.id";
    public const string Caller = "caller";

    // Error tags
    public const string ErrorType = "error.type";
    public const string ErrorCategory = "error.category";
    public const string ErrorCode = "error.code";
    public const string ErrorMessage = "error.message";
    public const string ErrorDetails = "error.details";
    public const string ErrorHttpStatus = "error.http_status";
    public const string ErrorHResult = "error.hresult";
    public const string ErrorStackTrace = "error.stack_trace";
    public const string ErrorExceptionChain = "error.exception_chain";
    public const string InstallerExitCode = "installer.exit_code";
    public const string InstallerSuccessExitCodes = "installer.success_exit_codes";

    // Install tags
    public const string InstallComponent = "install.component";
    public const string InstallRequestedVersion = "install.requested_version";
    public const string InstallPathExplicit = "install.path_explicit";
    public const string InstallPathType = "install.path_type";
    public const string InstallPathSource = "install.path_source";
    public const string InstallHasGlobalJson = "install.has_global_json";
    public const string InstallExistingInstallType = "install.existing_install_type";
    public const string InstallSetDefault = "install.set_default";
    public const string InstallResolvedVersion = "install.resolved_version";
    public const string InstallResult = "install.result";

    /// <summary>
    /// Set only when an install needed an automatic repair: <c>succeeded:N,failed:M</c> counts installs that
    /// succeeded because of a repair and installs whose repair did not fix them.
    /// </summary>
    public const string InstallRepair = "install.repair";
    public const string InstallMutexLockFailed = "install.mutex_lock_failed";
    public const string InstallMutexLockPhase = "install.mutex_lock_phase";
    public const string InstallMigratingFromAdmin = "install.migrating_from_admin";
    public const string InstallAdminVersionCopied = "install.admin_version_copied";
    public const string InstallMechanism = "install.mechanism";

    // Access mode tags
    public const string AccessMode = "dotnetup.access_mode";

    /// <summary>The access mode selected in the init form, which can differ from the saved mode in <see cref="AccessMode"/>.</summary>
    public const string InitSelectedAccessMode = "init.selected_access_mode";

    // Environment / config tags
    public const string ConfigCorrupted = "config.corrupted";
    public const string ConfigCorruptedError = "config.corrupted_error";
    public const string SystemInstallEnumerationFailed = "system_install.enumeration_failed";
    public const string SystemInstallEnumerationError = "system_install.enumeration_error";
    public const string SystemInstallEnumerationPath = "system_install.enumeration_path";

    /// <summary>
    /// Set when an SDK's optional <c>.version</c> file could not be read during install discovery; the value is the
    /// exception type. Discovery continues with the folder version for that install.
    /// </summary>
    public const string LayoutVersionFileReadError = "system_install.version_file_read_error";

    // Dotnet request tags
    public const string DotnetRequestSource = "dotnet.request_source";
    public const string DotnetRequested = "dotnet.requested";
    public const string DotnetRequestedVersion = "dotnet.requested_version";
}
