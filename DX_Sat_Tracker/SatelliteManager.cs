// ----------------------------------------------------------------------------
// DX Sat Tracker
// Copyright (C) 2026 Jürgen Häfele (DL4SDW)
//
// This program is free software: you can redistribute it and/or modify
// it under the terms of the GNU General Public License as published by
// the Free Software Foundation, either version 3 of the License, or
// (at your option) any later version.
//
// This program is distributed in the hope that it will be useful,
// but WITHOUT ANY WARRANTY; without even the implied warranty of
// MERCHANTABILITY or FITNESS FOR A PARTICULAR PURPOSE. See the
// GNU General Public License for more details.
//
// You should have received a copy of the GNU General Public License
// along with this program. If not, see <https://www.gnu.org/licenses/>.
// ----------------------------------------------------------------------------

using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Threading.Tasks;
using System.Globalization;
using System.Text.RegularExpressions;


namespace DX_Sat_Tracker
{
    public class SatelliteManager
    {
        public const string AmsatTleUrl = "https://www.amsat.org/tle/dailytle.txt";
        public const string LocalCacheFile = "amsat_dailytle.txt";
        public const string TleTimestampFile = "amsat_tle_timestamp.txt";

        public List<AmateurSatellite> Satellites { get; } = new List<AmateurSatellite>();
        public AmateurSatellite Selected { get; set; }
        public bool Invert { get; set; } = false;

        /// <summary>Uplink passband width in MHz (e.g. 0.050 = 50 kHz).</summary>
        public double UplinkBandwidthMHz { get; set; } = 0;

        /// <summary>Downlink passband width in MHz.</summary>
        public double DownlinkBandwidthMHz { get; set; } = 0;
        private readonly HttpClient http = new HttpClient();
        private readonly Dictionary<string, SatelliteInfo> knownSatellites =
    new Dictionary<string, SatelliteInfo>(StringComparer.OrdinalIgnoreCase);

        public SatelliteManager()
        {
            http.Timeout = TimeSpan.FromSeconds(25);
            http.DefaultRequestHeaders.UserAgent.ParseAdd("DX-Sat-Tracker/1.0");
        }

        /// <summary>
        /// true if the local TLE file is older than 24 hours (or missing).
        /// </summary>
        public bool TlesAreOlderThan24Hours()
        {
            string tsPath = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, TleTimestampFile);
            string cachePath = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, LocalCacheFile);

            if (!File.Exists(cachePath) || !File.Exists(tsPath))
                return true;

            if (DateTime.TryParse(File.ReadAllText(tsPath).Trim(), out DateTime last))
                return (DateTime.UtcNow - last).TotalHours >= 24.0;

            return true;
        }

        public DateTime? GetLastTleUpdateUtc()
        {
            string tsPath = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, TleTimestampFile);
            if (!File.Exists(tsPath)) return null;
            if (DateTime.TryParse(File.ReadAllText(tsPath).Trim(), out DateTime last))
                return last;
            return null;
        }

        /// <summary>
        /// Downloads TLEs from AMSAT when older than 24 h or forceDownload.
        /// Stores the cache and a timestamp.
        /// </summary>
        public async Task<(bool success, string message)> EnsureTlesUpToDateAsync(bool forceDownload = false)
        {
            bool needDownload = forceDownload || TlesAreOlderThan24Hours();

            if (!needDownload)
            {
                // load from cache only
                if (LoadFromCache())
                {
                    var last = GetLastTleUpdateUtc();
                    string age = last.HasValue
                        ? $"{(DateTime.UtcNow - last.Value).TotalHours:0.0} h alt"
                        : "unbekannt";
                    return (true, $"{Satellites.Count} Sats (Cache, {age})");
                }
                needDownload = true; // cache is broken → download anyway
            }

            string content = null;
            string source;

            try
            {
                content = await http.GetStringAsync(AmsatTleUrl);
                source = "AMSAT online";

                string baseDir = AppDomain.CurrentDomain.BaseDirectory;
                File.WriteAllText(Path.Combine(baseDir, LocalCacheFile), content);
                File.WriteAllText(Path.Combine(baseDir, TleTimestampFile),
                    DateTime.UtcNow.ToString("o"));
            }
            catch (Exception ex)
            {
                // fallback cache
                if (LoadFromCache())
                {
                    return (true, $"{Satellites.Count} Sats (Cache – AMSAT offline: {ex.Message})");
                }
                return (false, "AMSAT nicht erreichbar und kein Cache:\n" + ex.Message);
            }

            int count = ParseAmsatTle(content);
            return (true, $"{count} Satelliten geladen ({source})");
        }
        private static double ReadDouble(string value)
        {
            double.TryParse(value,
                NumberStyles.Float,
                CultureInfo.InvariantCulture,
                out double d);

            return d;
        }

        private static int ReadInt(string value)
        {
            int.TryParse(value, out int i);
            return i;
        }

        private static bool ReadBool(string value)
        {
            bool.TryParse(value, out bool b);
            return b;
        }
private void GetTransponderPassband(
    AmateurSatellite sat,
    out double upLo, out double upHi,
    out double dnLo, out double dnHi,
    out bool inverting)
{
    upLo = upHi = dnLo = dnHi = 0;
    inverting = sat.Invert;

    double up = sat.UplinkMHz;
    double dn = sat.DownlinkMHz;
    double upBw = sat.UplinkBandwidthMHz;
    double dnBw = sat.DownlinkBandwidthMHz;

    switch (sat.ActiveTransponder)
    {
        case 2:
            up = sat.SecondUplinkMHz;
            dn = sat.SecondDownlinkMHz;
            if (sat.SecondUplinkBandwidthMHz > 0) upBw = sat.SecondUplinkBandwidthMHz;
            if (sat.SecondDownlinkBandwidthMHz > 0) dnBw = sat.SecondDownlinkBandwidthMHz;
            break;
        case 3:
            // beacon → no passband
            return;
    }

    // bandwidth: INI value or fallback ±25 kHz
    if (upBw <= 0) upBw = 0.050;
    if (dnBw <= 0) dnBw = 0.050;

    // UPLINK/DOWNLINK in the INI = lower edge of the passband (as with AO-7)
    // AO-7: UPLINK=145.850, UPLINKBANDWIDTH=0.050 → 145.850 … 145.900
    if (up > 0)
    {
        upLo = up;
        upHi = up + upBw;
    }
    if (dn > 0)
    {
        dnLo = dn;
        dnHi = dn + dnBw;
    }

    // Special case: inverting transponder (for example AO-7 mode B).
    // Some INIs store the "upper" DN frequency and the bandwidth runs downwards.
    // Adjust here if you maintain the INI differently.
}
        public void LoadSatelliteDatabase(string iniFilePath)
    {
        if (!File.Exists(iniFilePath))
        {
            System.Diagnostics.Debug.WriteLine($"[INI] Datei nicht gefunden: {iniFilePath}");
            return;
        }

        knownSatellites.Clear();

        string currentSection = "";
        SatelliteInfo currentInfo = null;

        foreach (var rawLine in File.ReadAllLines(iniFilePath))
        {
            string line = rawLine.Trim();

            // ignore blank lines and comments
            if (string.IsNullOrWhiteSpace(line) || line.StartsWith(";") || line.StartsWith("#"))
                continue;

            // detect the section: [RS-44]
            if (line.StartsWith("[") && line.EndsWith("]"))
            {
                currentSection = line.Substring(1, line.Length - 2).Trim();
                currentInfo = new SatelliteInfo();
                currentInfo.MarkerColor = Color.LimeGreen; // Standard-Fallback

                // add to the dictionary
                knownSatellites[currentSection] = currentInfo;
                continue;
            }

            // process the key/value pair
            if (currentInfo != null && line.Contains("="))
            {
                var parts = line.Split(new[] { '=' }, 2);
                string key = parts[0].Trim().ToLowerInvariant();
                string val = parts[1].Trim();

                switch (key)
                {
                        case "displayname":
                            currentInfo.DisplayName = val;
                            break;

                        case "norad":
                        case "noradid":
                            if (int.TryParse(val, out int norad))
                                currentInfo.NoradId = norad;
                            break;

                        case "uplink":
                    case "uplinkmhz":
                        currentInfo.UplinkMHz = ParseFrequency(val);
                        break;

                    case "downlink":
                    case "downlinkmhz":
                        currentInfo.DownlinkMHz = ParseFrequency(val);
                        break;

                    case "seconduplink":
                    case "seconduplinkmhz":
                        currentInfo.SecondUplinkMHz = ParseFrequency(val);
                        break;

                    case "seconddownlink":
                    case "seconddownlinkmhz":
                        currentInfo.SecondDownlinkMHz = ParseFrequency(val);
                        break;

                    case "beacon":
                    case "beaconmhz":
                        currentInfo.BeaconMHz = ParseFrequency(val);
                        break;

                        case "beaconmode":
                            currentInfo.BeaconMode = val.Trim('"', '\'');
                            System.Diagnostics.Debug.WriteLine($"[INI-PARSER] BeaconMode für '{currentInfo.DisplayName}' gelesen: '{currentInfo.BeaconMode}'");
                            break;

                        case "mode":
                        currentInfo.Mode = val;
                        break;

                    case "color":
                    case "markercolor":
                        currentInfo.MarkerColor = ParseColor(val);
                        break;

                        case "notes":
                        case "note":
                        case "comment":
                            currentInfo.Notes = val;
                            break;
                        case "invert":
                           currentInfo.Invert = val.Equals("True", StringComparison.OrdinalIgnoreCase)
                                      || val == "1"
                                      || val.Equals("yes", StringComparison.OrdinalIgnoreCase);
                            break;

                        case "uplinkbandwidth":
                            if (double.TryParse(val.Replace(',', '.'), NumberStyles.Float, CultureInfo.InvariantCulture, out double ubw))
                                currentInfo.UplinkBandwidthMHz = ubw;
                            break;

                        case "downlinkbandwidth":
                            if (double.TryParse(val.Replace(',', '.'), NumberStyles.Float, CultureInfo.InvariantCulture, out double dbw))
                                currentInfo.DownlinkBandwidthMHz = dbw;
                            break;
                    }
                        }
        }

        System.Diagnostics.Debug.WriteLine($"[INI] Erfolgreich {knownSatellites.Count} Satelliten eingelesen.");
    }

        // helper: extracts numbers from strings such as "145.965 MHz", "145,965" or "145.965"
        private double ParseFrequency(string input)
        {
            if (string.IsNullOrWhiteSpace(input))
                return 0.0;

            // 1. remove text such as "MHz", "kHz" case-insensitively
            string clean = Regex.Replace(input, "(MHz|kHz)", "", RegexOptions.IgnoreCase);

            // 2. replace the comma with a dot (for CultureInfo.InvariantCulture)
            clean = clean.Replace(',', '.').Trim();

            // 3. parse as double
            if (double.TryParse(clean, NumberStyles.Any, CultureInfo.InvariantCulture, out double result))
            {
                return result;
            }

            return 0.0;
        }

        // helper for colours (e.g. Color=Yellow or Color=255,255,0)
        private Color ParseColor(string input)
    {
        try
        {
            if (input.Contains(","))
            {
                var rgb = input.Split(',').Select(p => int.Parse(p.Trim())).ToArray();
                if (rgb.Length == 3) return Color.FromArgb(rgb[0], rgb[1], rgb[2]);
            }
            return Color.FromName(input);
        }
        catch
        {
            return Color.LimeGreen;
        }
    }
    public bool LoadFromCache()
        {
            string path = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, LocalCacheFile);
            if (!File.Exists(path)) return false;
            string content = File.ReadAllText(path);
            int n = ParseAmsatTle(content);
            return n > 0;
        }

        public int ParseAmsatTle(string content)
        {
            var lines = content
                .Split(new[] { "\r\n", "\n" }, StringSplitOptions.None)
                .Select(l => l.Trim())
                .Where(l => !string.IsNullOrEmpty(l))
                .ToList();

            var newList = new List<AmateurSatellite>();
            string oldName = Selected?.Name;

            for (int i = 0; i < lines.Count - 2; i++)
            {
                if (lines[i + 1].StartsWith("1 ") && lines[i + 2].StartsWith("2 "))
                {
                    string name = lines[i];
                    string l1 = lines[i + 1];
                    string l2 = lines[i + 2];

                    if (newList.Any(s => s.Name.Equals(name, StringComparison.OrdinalIgnoreCase)))
                    {
                        i += 2;
                        continue;
                    }

                    var sat = new AmateurSatellite(name, l1, l2);
                    if (sat.IsValid)
                    {
                        ApplyKnownFrequencies(sat);
                        newList.Add(sat);
                    }
                    i += 2;
                }
            }

            Satellites.Clear();
            Satellites.AddRange(newList.OrderBy(s => s.Name));

            // The objects are new: restore the selection by name only,
            // never silently take the first satellite of the list.
            Selected = FindSatelliteByStoredName(oldName);

            return Satellites.Count;
        }
        private void ApplyKnownFrequencies(AmateurSatellite sat)
        {
            if (sat == null || string.IsNullOrWhiteSpace(sat.Name))
                return;

            SatelliteInfo info = null;

            // 1ST CHANCE: match via NORAD ID (absolutely reliable!)
            if (sat.NoradId > 0)
            {
                info = knownSatellites.Values.FirstOrDefault(i => i.NoradId == sat.NoradId);
            }

            // 2ND CHANCE: name match (if the NORAD ID does not match)
            if (info == null)
            {
                // Helper for cleaning: removes special characters and leading zeros in numbers
                // Turns "AO-07", "AO-7", "AMSAT-OSCAR 7" into comparable strings!
                string Clean(string s)
                {
                    if (string.IsNullOrEmpty(s)) return "";
                    string uppercase = s.ToUpperInvariant();
                    // Replaces "AO-07" with "AO7", "AMSAT-OSCAR 7" -> "AMSATOSCAR7"
                    return Regex.Replace(uppercase, @"[^A-Z0-9]", "").Replace("AO0", "AO");
                }

                string satClean = Clean(sat.Name);

                var kvp = knownSatellites.FirstOrDefault(k =>
                {
                    string keyClean = Clean(k.Key);
                    string displayClean = Clean(k.Value.DisplayName);

                    // Check the section name [AO-7]
                    if (satClean.Contains(keyClean) || keyClean.Contains(satClean))
                        return TrueMatchWithNumberCheck(satClean, keyClean);

                    // Check the DisplayName (e.g. "AO-7 (AMSAT-OSCAR 7)")
                    if (!string.IsNullOrEmpty(displayClean) && (satClean.Contains(displayClean) || displayClean.Contains(satClean)))
                        return TrueMatchWithNumberCheck(satClean, displayClean);

                    return false;
                });

                info = kvp.Value;
            }

            // If nothing at all was found
            if (info == null)
            {
                sat.MarkerColor = Color.LimeGreen;
                return;
            }

            // Assign the data
            sat.UplinkMHz = info.UplinkMHz;
            sat.DownlinkMHz = info.DownlinkMHz;
            sat.SecondUplinkMHz = info.SecondUplinkMHz;
            sat.SecondDownlinkMHz = info.SecondDownlinkMHz;
            sat.BeaconMHz = info.BeaconMHz;
            sat.BeaconMode = info.BeaconMode;
            sat.Mode = info.Mode;
            sat.MarkerColor = info.MarkerColor;
            sat.Notes = info.Notes;

            sat.Invert = info.Invert;
            sat.UplinkBandwidthMHz = info.UplinkBandwidthMHz;
            sat.DownlinkBandwidthMHz = info.DownlinkBandwidthMHz;
            sat.BeaconMHz = info.BeaconMHz;
            sat.BeaconMode = info.BeaconMode;
            sat.Mode = info.Mode;
            

        }

        // Helper that prevents "AO7" from wrongly matching "AO73"
        private bool TrueMatchWithNumberCheck(string text1, string text2)
        {
            // Ensures that substrings with different numbers do not match (7 vs 73)
            int idx = text1.IndexOf(text2, StringComparison.OrdinalIgnoreCase);
            if (idx >= 0)
            {
                int endIdx = idx + text2.Length;
                if (endIdx < text1.Length && char.IsDigit(text1[endIdx]))
                    return false; // Zahl geht weiter -> Kein Match
                return true;
            }
            return false;
        }
        /// <summary>
        /// Selects the satellite by name as 'Selected'.
        /// </summary>
        public void SelectSatelliteByName(string name)
        {
            Selected = FindSatelliteByStoredName(name);
        }

        /// <summary>
        /// Finds a satellite by its stored name.
        /// Exact (case-insensitive) or prefix like "ISS" → "ISS (ZARYA)",
        /// but not "AO-7" → "AO-73".
        /// </summary>
        public AmateurSatellite FindSatelliteByStoredName(string name)
        {
            if (string.IsNullOrWhiteSpace(name) || Satellites == null)
                return null;

            string stored = name.Trim();

            var exact = Satellites.FirstOrDefault(s =>
                s.Name.Equals(stored, StringComparison.OrdinalIgnoreCase));
            if (exact != null)
                return exact;

            return Satellites.FirstOrDefault(s =>
            {
                if (!s.Name.StartsWith(stored, StringComparison.OrdinalIgnoreCase))
                    return false;
                if (s.Name.Length == stored.Length)
                    return true;
                char next = s.Name[stored.Length];
                return !char.IsLetterOrDigit(next);
            });
        }
        /// <summary>
        /// Restores the given satellite names as 'Tracked' / active (if used).
        /// </summary>
        public void RestoreTrackedSatellites(IEnumerable<string> names)
        {
            if (names == null || !names.Any()) return;
        }
    }
    public class SatelliteInfo
    {
        public string DisplayName { get; set; } = string.Empty;
        public int NoradId { get; set; }
        public string Mode { get; set; } = string.Empty;
        public Color MarkerColor { get; set; } = Color.LimeGreen;
        
        public double BeaconMHz { get; set; }
        public string BeaconMode { get; set; } = string.Empty;
        public double UplinkMHz { get; set; }
        public double DownlinkMHz { get; set; }
        public double SecondUplinkMHz { get; set; }
        public double SecondDownlinkMHz { get; set; }

        public bool Enabled { get; set; } = true;
        public int Priority { get; set; }
        public string Type { get; set; } = string.Empty;
        public bool Invert { get; set; }

        public double UplinkTone { get; set; }
        public double DownlinkTone { get; set; }
        public double UplinkBandwidth { get; set; }
        public double DownlinkBandwidth { get; set; }
        public double UplinkBandwidthMHz { get; set; }
        public double DownlinkBandwidthMHz { get; set; }
        public string Notes { get; set; } = string.Empty;
    }
}

