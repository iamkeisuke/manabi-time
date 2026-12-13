namespace ManabiTime;

// Command-line switches. The installer passes --from-setup, --after-update and --update-failed.
internal sealed record StartupOptions(bool LearnNow, bool AfterUpdate, bool UpdateFailed, bool FromSetup, bool SkipUpdate)
{
    public static StartupOptions Parse(IReadOnlyCollection<string> args)
    {
        bool Has(string name) => args.Contains(name, StringComparer.Ordinal);

        bool afterUpdate = Has("--after-update");
        bool updateFailed = Has("--update-failed");
        return new StartupOptions(
            LearnNow: Has("--learn-now"),
            AfterUpdate: afterUpdate,
            UpdateFailed: updateFailed,
            FromSetup: afterUpdate || updateFailed || Has("--from-setup"),
            SkipUpdate: Has("--skip-update"));
    }

    public bool IsUpdateResult => AfterUpdate || UpdateFailed;

    public bool ShouldCheckForUpdate => !FromSetup && !LearnNow && !SkipUpdate;
}
