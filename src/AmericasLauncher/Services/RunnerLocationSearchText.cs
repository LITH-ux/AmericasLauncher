// SPDX-License-Identifier: GPL-2.0-only
namespace AmericasLauncher.Services;

internal static class RunnerLocationSearchText
{
    internal static (string? Heading, string Status) For(string runner, int matches, bool searching)
    {
        string Format(string template) => string.Format(Localizer.T(template), runner);
        var heading = matches > 0 ? Format("Folders found for {0}") : null;
        var status = searching ? Format("Searching for {0} folders on this PC…")
            : matches == 0 ? Format("No {0} folders were found. Enter a path above or select Browse.")
            : Format("Select a folder for {0}, or enter a path above.");
        return (heading, status);
    }
}
