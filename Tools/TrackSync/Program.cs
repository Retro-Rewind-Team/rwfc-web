namespace TrackSync;

class Program
{
    static async Task<int> Main(string[] args)
    {
        if (args.Length == 0) { PrintUsage(); return 1; }

        var connStr = GetConnectionString(args);
        if (connStr is null)
        {
            Console.Error.WriteLine("Error: connection string required. Pass --connection or set CONNECTION_STRING env var.");
            return 1;
        }

        if (args[0] == "--restore")
        {
            if (args.Length < 2) { Console.Error.WriteLine("Error: --restore requires a backup file path."); return 1; }
            return await RunRestoreAsync(args[1], connStr);
        }

        return await RunSyncAsync(args[0], connStr);
    }

    static async Task<int> RunSyncAsync(string packFolder, string connStr)
    {
        List<PackTrack> pack;
        try { pack = PackReader.Read(packFolder); }
        catch (Exception ex) { Console.Error.WriteLine($"Error: {ex.Message}"); return 1; }

        var db = new DbClient(connStr);
        List<DbTrack> dbTracks;
        int nextCourseId;
        try { (dbTracks, nextCourseId) = await db.LoadAsync(); }
        catch (Exception ex) { Console.Error.WriteLine($"Error reading the database: {ex.Message}"); return 1; }

        DiffResult diff;
        try { diff = DiffEngine.Compute(pack, dbTracks, nextCourseId, AskIfRename); }
        catch (Exception ex) { Console.Error.WriteLine($"Diff error: {ex.Message}"); return 1; }

        if (diff.Updates.Count == 0 && diff.NewTracks.Count == 0)
        {
            Console.WriteLine($"Already up to date with this pack ({pack.Count} tracks).");
            return 0;
        }

        // Prompt for new track details before showing the diff
        var newTracks = new List<NewTrack>();
        foreach (var t in diff.NewTracks)
        {
            Console.WriteLine();
            Console.WriteLine($"New track: {t.Track.Name} ({t.Track.Category})");
            newTracks.Add(t with
            {
                Laps = PromptShort("  Laps", t.Laps),
                SupportsGlitch = PromptBool("  SupportsGlitch", t.SupportsGlitch)
            });
        }

        PrintDiff(diff);

        if (!Confirm("\nApply these changes?")) return 0;

        string backupPath;
        try
        {
            backupPath = BackupWriter.Write(
                new BackupData(DateTime.UtcNow, [.. diff.Updates.Select(u => u.Before)]), Directory.GetCurrentDirectory());
            Console.WriteLine($"\nBackup written: {backupPath}");
        }
        catch (Exception ex) { Console.Error.WriteLine($"Error writing backup: {ex.Message}"); return 1; }

        try
        {
            await db.SaveAsync([.. diff.Updates.Select(u => u.After)], newTracks);
            Console.WriteLine("Done. Changes applied successfully.");
            return 0;
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine("Error applying changes (transaction rolled back):");
            for (var e = ex; e is not null; e = e.InnerException)
                Console.Error.WriteLine($"  [{e.GetType().Name}] {e.Message}");
            Console.Error.WriteLine($"Backup preserved at: {backupPath}");
            return 1;
        }
    }

    static async Task<int> RunRestoreAsync(string backupPath, string connStr)
    {
        BackupData backup;
        try { backup = BackupWriter.Read(backupPath); }
        catch (Exception ex) { Console.Error.WriteLine($"Error reading backup: {ex.Message}"); return 1; }

        // Races saved since the sync are on the current CourseIds, so putting old ones back would orphan them.
        var db = new DbClient(connStr);
        List<DbTrack> tracks;
        try
        {
            var courseIds = (await db.LoadAsync()).Tracks.ToDictionary(t => t.Id, t => t.CourseId);
            tracks = [.. backup.Tracks.Where(t => courseIds.ContainsKey(t.Id)).Select(t => t with { CourseId = courseIds[t.Id] })];
        }
        catch (Exception ex) { Console.Error.WriteLine($"Error reading the database: {ex.Message}"); return 1; }

        Console.WriteLine($"\n=== Restore from backup ===");
        Console.WriteLine($"Original sync:           {backup.Timestamp:u}");
        Console.WriteLine($"Tracks to restore:       {tracks.Count}");
        Console.WriteLine();
        foreach (var t in tracks)
            Console.WriteLine($"  Restore: {t.Name,-40} ReportId={t.ReportId} SortOrder={t.SortOrder} IsHidden={t.IsHidden}");

        Console.WriteLine("\nCourseIds are left as they are now, so no races are lost.");
        Console.WriteLine("WARNING: tracks added by the original sync stay in the database. Hide them if needed; deleting a track also deletes its ghosts.");

        if (!Confirm("\nApply restore?")) return 0;

        try
        {
            await db.SaveAsync(tracks, []);
            Console.WriteLine("Restore applied successfully.");
            return 0;
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine($"Error during restore (transaction rolled back): {ex.Message}");
            return 1;
        }
    }

    static void PrintDiff(DiffResult diff)
    {
        Console.WriteLine("\n=== Track Sync Diff ===");

        PrintSection("New tracks", diff.NewTracks.Select(t => $"{t.Track.Name,-42} {t.Track.FileName} (CourseId {t.CourseId})"));
        PrintSection("Hidden", diff.Updates.Where(u => !u.Before.IsHidden && u.After.IsHidden).Select(u => u.Before.Name));
        PrintSection("Re-activated", diff.Updates.Where(u => u.Before.IsHidden && !u.After.IsHidden).Select(u => u.After.Name));
        PrintSection("Get their own CourseId, leaving old races with the track they shared it with",
            diff.Updates.Where(u => u.Before.CourseId != u.After.CourseId)
                .Select(u => $"{u.After.Name,-42} {u.Before.CourseId,5} → {u.After.CourseId}"));
        PrintSection("Renamed", diff.Updates.Where(u => u.Before.Name != u.After.Name)
            .Select(u => $"{u.Before.Name,-42} → {u.After.Name}"));
        PrintSection("Category changes", diff.Updates.Where(u => u.Before.Category != u.After.Category)
            .Select(u => $"{u.After.Name,-42} {u.Before.Category} → {u.After.Category}"));
        PrintSection("Filename id changes", diff.Updates.Where(u => !u.After.IsHidden && u.Before.ReportId != u.After.ReportId)
            .Select(u => $"{u.After.Name,-42} {u.Before.ReportId?.ToString() ?? "none",10} → {u.After.ReportId}"));

        // One added track moves every track after it, so listing these would bury the rest.
        Console.WriteLine($"\nMoved to another position in the list: {diff.Updates.Count(u => u.Before.SortOrder != u.After.SortOrder)}");
    }

    static void PrintSection(string title, IEnumerable<string> lines)
    {
        var list = lines.ToList();
        Console.WriteLine($"\n{title} ({list.Count}):");
        foreach (var line in list)
            Console.WriteLine($"  {line}");
    }

    static bool AskIfRename(DbTrack gone, PackTrack track)
    {
        Console.WriteLine();
        Console.WriteLine($"{track.FileName} was \"{gone.Name}\" and is now \"{track.Name}\".");
        Console.WriteLine("  yes: the same track with a new name. It keeps its races and ghosts.");
        Console.WriteLine($"  no:  a different track that took over the file. It starts empty, and \"{gone.Name}\" is hidden.");
        while (true)
        {
            Console.Write("  Same track? (yes/no): ");
            switch (Console.ReadLine()?.Trim().ToLower())
            {
                case "yes" or "y": return true;
                case "no" or "n": return false;
                case null: throw new InvalidOperationException("no answer given.");
            }
        }
    }

    static short PromptShort(string label, short defaultVal)
    {
        Console.Write($"{label} [{defaultVal}]: ");
        var input = Console.ReadLine()?.Trim();
        return string.IsNullOrEmpty(input) ? defaultVal : short.TryParse(input, out var v) ? v : defaultVal;
    }

    static bool PromptBool(string label, bool defaultVal)
    {
        Console.Write($"{label} [{(defaultVal ? "true" : "false")}]: ");
        var input = Console.ReadLine()?.Trim().ToLower();
        return string.IsNullOrEmpty(input) ? defaultVal : input is "true" or "yes" or "y";
    }

    static bool Confirm(string question)
    {
        Console.Write($"{question} (yes/no): ");
        return Console.ReadLine()?.Trim().ToLower() == "yes";
    }

    static string? GetConnectionString(string[] args)
    {
        for (int i = 0; i < args.Length - 1; i++)
            if (args[i] == "--connection") return args[i + 1];
        return Environment.GetEnvironmentVariable("CONNECTION_STRING");
    }

    static void PrintUsage()
    {
        Console.WriteLine("Usage:");
        Console.WriteLine("  Sync:    dotnet run --project Tools/TrackSync -- <pack-folder> [--connection <conn-str>]");
        Console.WriteLine("  Restore: dotnet run --project Tools/TrackSync -- --restore <backup-path> [--connection <conn-str>]");
        Console.WriteLine();
        Console.WriteLine("<pack-folder> is the RetroRewind6 folder, or any folder with ConfigRT.pul and ConfigCT.pul.");
        Console.WriteLine("CONNECTION_STRING env var is used when --connection is not provided.");
    }
}
