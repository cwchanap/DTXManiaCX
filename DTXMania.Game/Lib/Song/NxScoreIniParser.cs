using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using System.Threading;
using DTXMania.Game.Lib.Stage.Performance;

namespace DTXMania.Game.Lib.Song
{
    /// <summary>
    /// Parses a DTXManiaNX &lt;chart&gt;.score.ini (Shift-JIS) into the drum-only
    /// <see cref="NxScoreData"/>. Returns null when the file is absent or
    /// has no drum data. Throws on I/O or decode failures so the caller can
    /// distinguish them from a legitimate absent-file skip.
    /// Only ASCII-valued fields are consumed, so a non-ASCII Title is
    /// never decoded/depended upon. Scores are re-derived on CX's scale (see
    /// <see cref="ScoreManager.CalculateScore"/>); NX's own Score values are not read.
    /// </summary>
    public static class NxScoreIniParser
    {
        private static int _encodingProviderRegistered;

        public static NxScoreData? Parse(string scoreIniPath)
        {
            if (string.IsNullOrEmpty(scoreIniPath) || !File.Exists(scoreIniPath))
                return null;

            // Let I/O and decode exceptions propagate so the caller can count them as errors
            // rather than silently treating them as "no data" (Skipped).
            var sections = ReadSections(scoreIniPath);

            var file = Section(sections, "File");
            var hiScore = Section(sections, "HiScore.Drums");
            var hiSkill = Section(sections, "HiSkill.Drums");
            var lastPlay = Section(sections, "LastPlay.Drums");

            // NX scores with its own combo-weighted formula, so its Score values are not
            // comparable with CX's. Every score is re-derived on CX's scale from the
            // record's judgement counts. NX keeps two cleared records (best by NX score,
            // best by skill); the best on CX's scale is whichever re-derives higher.
            var hiScoreCx = CxScore(hiScore);
            var hiSkillCx = CxScore(hiSkill);
            var hiSkillWins = hiSkillCx > hiScoreCx;
            var best = hiSkillWins ? hiSkill : hiScore;
            var data = new NxScoreData
            {
                BestScore = hiSkillWins ? hiSkillCx : hiScoreCx,
                BestPerfect = GetInt(best, "Perfect"),
                BestGreat = GetInt(best, "Great"),
                BestGood = GetInt(best, "Good"),
                BestPoor = GetInt(best, "Poor"),
                BestMiss = GetInt(best, "Miss"),
                BestMaxCombo = Math.Max(GetInt(hiScore, "MaxCombo"), GetInt(hiSkill, "MaxCombo")),
                TotalChips = GetInt(best, "TotalChips"),
                FullCombo = IsFullCombo(hiScore) || IsFullCombo(hiSkill),
                BestAchievementRate = GetDouble(hiSkill, "PlaySkill"),
                HighSkill = GetDouble(hiSkill, "Skill"),
                BestProgress = GetString(hiSkill, "Progress"),
                PlayCount = GetInt(file, "PlayCountDrums"),
                ClearCount = GetInt(file, "ClearCountDrums"),
                LastScore = CxScore(lastPlay),
                LastSkill = GetDouble(lastPlay, "Skill"),
                LastPlayedAt = ParseDateTime(GetString(lastPlay, "DateTime")),
                LastProgress = GetString(lastPlay, "Progress"),
                // Either cleared record may be the best, so a device used in either counts.
                UsedKeyboard = UsedIn(hiScore, hiSkill, "UseKeyboard"),
                UsedMidi = UsedIn(hiScore, hiSkill, "UseMIDIIN"),
                UsedJoypad = UsedIn(hiScore, hiSkill, "UseJoypad"),
                UsedMouse = UsedIn(hiScore, hiSkill, "UseMouse"),
                History = ParseHistory(file),
            };

            return data.HasDrumData ? data : null;
        }

        private static Dictionary<string, Dictionary<string, string>> ReadSections(string path)
        {
            var result = new Dictionary<string, Dictionary<string, string>>(StringComparer.OrdinalIgnoreCase);
            Dictionary<string, string>? current = null;

            if (Interlocked.CompareExchange(ref _encodingProviderRegistered, 1, 0) == 0)
            {
                Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
            }
            // Shift-JIS: every consumed field is ASCII, so even a decode hiccup on Title is harmless.
            var encoding = Encoding.GetEncoding("Shift_JIS");
            foreach (var raw in File.ReadAllLines(path, encoding))
            {
                var line = raw.Trim();
                if (line.Length == 0) continue;
                if (line[0] == '[' && line[^1] == ']')
                {
                    var name = line.Substring(1, line.Length - 2).Trim();
                    if (!result.TryGetValue(name, out current))
                    {
                        current = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                        result[name] = current;
                    }
                    continue;
                }
                int eq = line.IndexOf('=');
                if (eq <= 0 || current == null) continue;
                var key = line.Substring(0, eq).Trim();
                var value = line.Substring(eq + 1).Trim();
                current[key] = value; // last value wins
            }
            return result;
        }

        private static bool UsedIn(Dictionary<string, string> a, Dictionary<string, string> b, string key)
            => GetInt(a, key) != 0 || GetInt(b, key) != 0;

        /// <summary>The score CX would have given the record's judgement counts.</summary>
        private static int CxScore(Dictionary<string, string> record)
            => ScoreManager.CalculateScore(
                GetInt(record, "TotalChips"),
                GetInt(record, "Perfect"),
                GetInt(record, "Great"),
                GetInt(record, "Good"));

        /// <summary>
        /// The record's combo covered its whole chart. Comparing MaxCombo with the sum of the
        /// judgement counts is wrong: a partial play with no misses would pass.
        /// </summary>
        private static bool IsFullCombo(Dictionary<string, string> record)
        {
            var maxCombo = GetInt(record, "MaxCombo");
            return maxCombo > 0 && maxCombo == GetInt(record, "TotalChips");
        }

        private static Dictionary<string, string> Section(
            Dictionary<string, Dictionary<string, string>> sections, string name)
            => sections.TryGetValue(name, out var s) ? s : new Dictionary<string, string>();

        private static int GetInt(Dictionary<string, string> s, string key, int fallback = 0)
            => s.TryGetValue(key, out var v) && int.TryParse(v, NumberStyles.Integer, CultureInfo.InvariantCulture, out var n) ? n : fallback;

        private static double GetDouble(Dictionary<string, string> s, string key)
            => s.TryGetValue(key, out var v) && double.TryParse(v, NumberStyles.Float, CultureInfo.InvariantCulture, out var d) ? d : 0.0;

        private static string GetString(Dictionary<string, string> s, string key)
            => s.TryGetValue(key, out var v) ? v : "";

        private static DateTime? ParseDateTime(string value)
        {
            if (string.IsNullOrWhiteSpace(value)) return null;

            // NX writes timestamps via DateTime.Now.ToString() (no format specifier), so the
            // output depends on the Windows user locale.  Try known NX locales FIRST because
            // the file was written by NX under one of these locales.  This avoids current-culture
            // preemption: if CX runs under an MM/dd culture (e.g. en-US) but the NX file was
            // written under a dd/MM locale (e.g. en-GB), an ambiguous date like "05/06/2026"
            // must resolve as dd/MM (June 5), not MM/dd (May 6).  CurrentCulture is tried after
            // known NX locales to cover unusual locales not in the list.  InvariantCulture is
            // the last resort.  A null return means "no parsable date".
            foreach (var culture in _knownNxCultures)
            {
                if (DateTime.TryParse(value, culture, DateTimeStyles.None, out var dt))
                    return dt;
            }

            // CurrentCulture covers locales not in the known list (e.g. pt-BR, pl-PL) where
            // the user imported their own NX files written under that same locale.
            if (DateTime.TryParse(value, CultureInfo.CurrentCulture, DateTimeStyles.None, out var dt2))
                return dt2;

            if (DateTime.TryParse(value, CultureInfo.InvariantCulture, DateTimeStyles.None, out var dt3))
                return dt3;

            return null;
        }

        // Pre-resolved cultures for common DTXManiaNX Windows locales.  Cached as static
        // fields to avoid repeated allocation on every parse call.
        private static readonly CultureInfo[] _knownNxCultures =
        {
            CultureInfo.GetCultureInfo("de-DE"),  // German:   dd.MM.yyyy HH:mm:ss
            CultureInfo.GetCultureInfo("en-GB"),  // British:  dd/MM/yyyy HH:mm:ss
            CultureInfo.GetCultureInfo("ja-JP"),  // Japanese: yyyy/MM/dd HH:mm:ss
            CultureInfo.GetCultureInfo("fr-FR"),  // French:   dd/MM/yyyy HH:mm:ss
            CultureInfo.GetCultureInfo("it-IT"),  // Italian:  dd/MM/yyyy HH:mm:ss
            CultureInfo.GetCultureInfo("es-ES"),  // Spanish:  dd/MM/yyyy HH:mm:ss
            CultureInfo.GetCultureInfo("ko-KR"),  // Korean:   yyyy-MM-dd HH:mm:ss
            CultureInfo.GetCultureInfo("zh-CN"),  // Chinese:  yyyy/M/d H:mm:ss
        };

        private static IReadOnlyList<NxHistoryLine> ParseHistory(Dictionary<string, string> file)
        {
            var list = new List<NxHistoryLine>();
            // NX score.ini always has exactly 5 history slots (History0..History4).
            // This is a fixed DTXManiaNX file-format constraint, not our display cap —
            // see GameConstants.PlayHistory.MaxRecentPlays for the display/top-N limit.
            for (int i = 0; i < 5; i++)
            {
                var text = GetString(file, $"History{i}");
                if (string.IsNullOrWhiteSpace(text)) continue;
                // Preserve the imported NX row text verbatim (design goal #3 of the
                // play-history badge spec). NX legitimately writes "Failed" alongside a
                // grade/skill for runs where the life gauge hit zero, so the status must
                // not be rewritten on import.
                list.Add(new NxHistoryLine
                {
                    Text = text,
                    Date = ParseHistoryDate(text)
                });
            }
            return list;
        }

        // Format: "{playIndex}.{yy}/{m}/{d} {status} ({rank}: {skill})"
        // e.g. "79.26/5/15 Cleared (S: 94.37)" -> 2026-05-15
        // Unparseable dates return DateTime.MinValue, which sorts below every real
        // date and is therefore effectively excluded from the top-5 recent display.
        // The Kind is explicitly set to Utc so CX (DateTime.UtcNow) and NX history
        // dates share the same DateTimeKind, even though .NET compares raw ticks
        // regardless of Kind. This documents intent and avoids DateTimeKind-mismatch
        // surprises if any consumer ever uses ToUniversalTime()/ToBinary() on the value.
        // Note: NX history dates are date-only (midnight) so we intentionally do NOT
        // apply the Local->UTC conversion that LastPlayedAt uses — shifting a date-only
        // value across timezone offsets would move it to a different calendar day.
        private static DateTime ParseHistoryDate(string text)
        {
            try
            {
                int dot = text.IndexOf('.');
                if (dot < 0) return DateTime.SpecifyKind(DateTime.MinValue, DateTimeKind.Utc);
                var afterDot = text.Substring(dot + 1);
                int space = afterDot.IndexOf(' ');
                var dateToken = (space < 0 ? afterDot : afterDot.Substring(0, space)).Trim();
                var parts = dateToken.Split('/');
                if (parts.Length != 3) return DateTime.SpecifyKind(DateTime.MinValue, DateTimeKind.Utc);
                int yy = int.Parse(parts[0], CultureInfo.InvariantCulture);
                int m = int.Parse(parts[1], CultureInfo.InvariantCulture);
                int d = int.Parse(parts[2], CultureInfo.InvariantCulture);
                // Assumes 21st century; NX score.ini uses 2-digit years and the NX
                // lineage is a 2000s-era product, so this is valid for 2000-2099.
                return DateTime.SpecifyKind(new DateTime(2000 + yy, m, d), DateTimeKind.Utc);
            }
            catch (Exception)
            {
                // Log the offending text so a malformed import is visible during
                // debugging instead of silently collapsing to DateTime.MinValue.
                // The row text is preserved verbatim by the caller, so the display
                // is unaffected — this only surfaces the parse failure for diagnosis.
                return DateTime.SpecifyKind(DateTime.MinValue, DateTimeKind.Utc);
            }
        }
    }
}
