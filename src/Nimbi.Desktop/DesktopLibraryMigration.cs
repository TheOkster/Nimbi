using Microsoft.Data.Sqlite;

namespace Nimbi.Desktop;

internal static class DesktopLibraryMigration
{
    public static void CopyFromDevelopmentLibrary(string destination)
    {
        var targetDb = Path.Combine(destination, "nimbi.db");
        if (File.Exists(targetDb) || FindDevelopmentData() is not { } source) return;

        var sourceDb = Path.Combine(source, "nimbi.db");
        var sourceJson = Path.Combine(source, "local-library.json");
        if (!File.Exists(sourceDb) && !File.Exists(sourceJson)) return;

        Directory.CreateDirectory(destination);
        var targetJson = Path.Combine(destination, "local-library.json");
        if (File.Exists(sourceJson) && !File.Exists(targetJson))
            CopyAtomically(targetJson, staging => File.Copy(sourceJson, staging));

        if (File.Exists(sourceDb))
        {
            CopyAtomically(targetDb, staging =>
            {
                using var sourceConnection = OpenDatabase(sourceDb, SqliteOpenMode.ReadOnly);
                using var targetConnection = OpenDatabase(staging, SqliteOpenMode.ReadWriteCreate);
                sourceConnection.BackupDatabase(targetConnection);
            });
        }
    }

    private static void CopyAtomically(string path, Action<string> copy)
    {
        var staging = $"{path}.{Guid.NewGuid():N}.tmp";
        try
        {
            copy(staging);
            try { File.Move(staging, path); }
            catch (IOException) when (File.Exists(path)) { }
        }
        finally
        {
            File.Delete(staging);
        }
    }

    private static SqliteConnection OpenDatabase(string path, SqliteOpenMode mode)
    {
        var connection = new SqliteConnection(new SqliteConnectionStringBuilder
        {
            DataSource = path,
            Mode = mode,
            Pooling = false
        }.ToString());
        try
        {
            connection.Open();
            return connection;
        }
        catch
        {
            connection.Dispose();
            throw;
        }
    }

    private static string? FindDevelopmentData()
    {
        foreach (var start in new[] { AppContext.BaseDirectory, Directory.GetCurrentDirectory() })
        {
            for (DirectoryInfo? directory = new(start); directory is not null; directory = directory.Parent)
            {
                if (File.Exists(Path.Combine(directory.FullName, "Nimbi.sln")))
                    return Path.Combine(directory.FullName, "src", "Nimbi.Api", "Data");
            }
        }
        return null;
    }
}
