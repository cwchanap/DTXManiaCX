using System.Collections.Generic;
using System.IO;
using DTXMania.Game.Lib.Config;

namespace DTXMania.Test.TestData
{
    /// <summary>
    /// Test-only migration helper for fixtures written against the removed
    /// legacy INI importer. Parses INI-shaped content with the same semantics
    /// the importer used (sections ignored, blank/';' lines skipped, split on
    /// the first '=', keys/values trimmed) and seeds those rows into the
    /// SQLite store instead. Conversion consumes the INI file so a simulated
    /// restart does not re-import stale values over rows the game has saved.
    /// </summary>
    internal static class IniRowSeed
    {
        internal static void ConvertIniToStore(string iniPath, string databasePath)
        {
            if (!File.Exists(iniPath))
                return;

            var rows = new Dictionary<string, string>(System.StringComparer.Ordinal);
            foreach (var line in File.ReadAllLines(iniPath, System.Text.Encoding.UTF8))
            {
                if (string.IsNullOrWhiteSpace(line) || line.StartsWith(';') ||
                    (line.StartsWith('[') && line.TrimEnd().EndsWith(']')))
                    continue;

                var parts = line.Split('=', 2);
                if (parts.Length != 2)
                    continue;

                rows[parts[0].Trim()] = parts[1].Trim();
            }

            File.Delete(iniPath);
            if (rows.Count > 0)
                new SqliteConfigStore(databasePath).Save(rows);
        }

        /// <summary>
        /// Writes INI-shaped fixture content straight into the sibling
        /// config.db as rows (merging over any existing rows), bypassing the
        /// INI file entirely. Ordering-independent replacement for the
        /// write-INI-then-load pattern: the rows exist before LoadConfig no
        /// matter when the manager was constructed.
        /// </summary>
        internal static void WriteAsStoreRows(string iniPath, string iniContent)
        {
            var databasePath = Path.Combine(
                Path.GetDirectoryName(iniPath)!, "config.db");
            var rows = new Dictionary<string, string>(System.StringComparer.Ordinal);
            if (File.Exists(databasePath))
            {
                foreach (var pair in new SqliteConfigStore(databasePath).Load())
                    rows[pair.Key] = pair.Value;
            }

            foreach (var line in iniContent.Split('\n'))
            {
                var trimmed = line.TrimEnd('\r');
                if (string.IsNullOrWhiteSpace(trimmed) || trimmed.StartsWith(';') ||
                    (trimmed.StartsWith('[') && trimmed.TrimEnd().EndsWith(']')))
                    continue;

                var parts = trimmed.Split('=', 2);
                if (parts.Length != 2)
                    continue;

                rows[parts[0].Trim()] = parts[1].Trim();
            }

            new SqliteConfigStore(databasePath).Save(rows);
        }
    }
}
