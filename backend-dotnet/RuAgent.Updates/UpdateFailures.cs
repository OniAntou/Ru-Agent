namespace RuAgent.Updates;

/// <summary>Words for the update codes a user can act on.</summary>
public static class UpdateFailures
{
    /// <summary>Null for a code without wording; callers keep their own fallback.</summary>
    public static string? Describe(string? code) => code switch
    {
        "update_rate_limited" => "GitHub is limiting requests from this network. Try again later.",
        "update_check_failed" => "GitHub did not answer the release check. Try again later.",
        "update_metadata_invalid" or "update_metadata_too_large" or "update_digest_missing"
            or "update_asset_size_invalid" or "update_asset_origin_invalid" =>
            "The release information could not be verified. Nothing was installed.",
        "update_download_failed" or "update_download_size_mismatch" or "update_redirect_limit" =>
            "The download did not complete. Try again.",
        "update_digest_mismatch" => "The downloaded file does not match the release. Nothing was installed.",
        "update_busy" => "Finish or stop the running tasks, then try again.",
        "update_files_in_use" or "update_parent_still_running" =>
            "Ru's files were still in use. Close other Ru windows and try again.",
        "update_already_in_progress" => "Another update is already installing.",
        "update_helper_missing" or "update_helper_start_failed" or "update_helper_start_timeout" =>
            "The updater could not start. Try again.",
        "update_installation_invalid" or "update_installation_unknown" =>
            "This installation could not be verified. Reinstall from a release package.",
        _ when code?.StartsWith("update_installer_failed_", StringComparison.Ordinal) == true =>
            "Setup could not install the update. The update log has details.",
        _ => null,
    };
}
