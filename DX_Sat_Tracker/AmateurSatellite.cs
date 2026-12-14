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
using System.Drawing;
using SGPdotNET.CoordinateSystem;
using SGPdotNET.Observation;
using SGPdotNET.TLE;
using SGPdotNET.Util;
using System.Collections.Generic;


namespace DX_Sat_Tracker
{
    public class AmateurSatellite
    {
        public string Name { get; set; }
        public string Line1 { get; set; }
        public string Line2 { get; set; }
        public Tle Tle { get; private set; }
        public Satellite SgpSat { get; private set; }

        public double UplinkMHz { get; set; }
        public double DownlinkMHz { get; set; }
        public string Mode { get; set; } = "";
        public double SecondUplinkMHz { get; set; }
        public double SecondDownlinkMHz { get; set; }
        public double BeaconMHz { get; set; }
        public string BeaconMode { get; set; } = string.Empty;
        public bool Invert { get; set; } = false;

        /// <summary>Uplink passband width in MHz (e.g. 0.050 = 50 kHz).</summary>
        public double UplinkBandwidthMHz { get; set; } = 0;

        /// <summary>Downlink passband width in MHz.</summary>
        public double DownlinkBandwidthMHz { get; set; } = 0;

        // Optional for TP2 in case separate values are needed later:
        public double SecondUplinkBandwidthMHz { get; set; } = 0;
        public double SecondDownlinkBandwidthMHz { get; set; } = 0;
        public bool SecondInvert { get; set; } = false;


        public Color MarkerColor { get; set; } = Color.Lime;
        public string Notes { get; set; } = string.Empty;
        public int NoradId { get; set; }
    public double Lat { get; set; }
        public double Lon { get; set; }
        public double AltKm { get; set; }
        public double Az { get; set; }
        public double El { get; set; }
        public double RangeKm { get; set; }
        public bool Visible { get; set; }
        // Ground track: list of (lon, lat) – last + next orbit
        public List<(double lon, double lat)> GroundTrack { get; private set; }
            = new List<(double, double)>();

        public List<TransponderInfo> Transponders { get; set; } = new List<TransponderInfo>();

        // Next pass
        public DateTime? NextAos { get; private set; }
        public DateTime? NextLos { get; private set; }
        public double NextAosAz { get; private set; }
        public double NextLosAz { get; private set; }
        public double NextMaxEl { get; private set; }

        /// <summary>Range rate in km/s. Positive = satellite moving away.</summary>
        public double RangeRateKmS { get; set; }

        /// <summary>Last topocentric observation (for the Doppler calculation).</summary>
        public TopocentricObservation LastObservation { get; private set; }
        /// <summary>
        /// 
        /// 1 = primary transponder, 2 = secondary transponder
        /// </summary>
        public int ActiveTransponder { get; set; } = 1;

        /// <summary>
        /// Checks whether a second transponder / frequency pair is present
        /// </summary>
        public bool HasSecondTransponder => SecondUplinkMHz > 0 || SecondDownlinkMHz > 0;


        public AmateurSatellite(string name, string line1, string line2)
        {
            Name = name.Trim();
            Line1 = line1.Trim();
            Line2 = line2.Trim();
            Rebuild();
        }

        public void Rebuild()
        {
            try
            {
                // 3-line TLE: name + line 1 + line 2
                Tle = new Tle(Name, Line1, Line2);
                SgpSat = new Satellite(Tle);
            }
            catch
            {
                try
                {
                    // Fallback: build the satellite directly from the 3 strings
                    SgpSat = new Satellite(Name, Line1, Line2);
                    Tle = null;
                }
                catch
                {
                    Tle = null;
                    SgpSat = null;
                }
            }
        }

        public bool IsValid => SgpSat != null;

        public void UpdatePosition(double obsLat, double obsLon, DateTime utc)
        {
            if (!IsValid)
            {
                Visible = false;
                return;
            }

            try
            {
                // Position of the satellite
                var eci = SgpSat.Predict(utc);
                var geo = eci.ToGeodetic();
                Lat = geo.Latitude.Degrees;
                Lon = geo.Longitude.Degrees;
                AltKm = geo.Altitude;

                // Observation from your QTH
                var location = new GeodeticCoordinate(
                    Angle.FromDegrees(obsLat),
                    Angle.FromDegrees(obsLon),
                    0.05);   // height in km

                var groundStation = new GroundStation(location);
                var observation = groundStation.Observe(SgpSat, utc);

                Az = observation.Azimuth.Degrees;
                El = observation.Elevation.Degrees;
                RangeKm = observation.Range;
                LastObservation = observation;
                RangeRateKmS = observation.RangeRate;
                Visible = El > 0.0;
            }
            catch
            {
                Visible = false;
                LastObservation = null;
            }
        }

        /// <summary>
        /// Doppler shift in Hz for a given carrier frequency (SGP.NET).
        /// Positive = received frequency higher than nominal.
        /// </summary>
        public double GetDopplerShiftHz(double frequencyHz)
        {
            if (LastObservation == null || frequencyHz <= 0)
                return 0;
            return LastObservation.GetDopplerShift(frequencyHz);
        }

        /// <summary>Frequencies of the currently selected transponder / beacon.</summary>
        public void GetActiveFrequenciesMHz(out double uplinkMHz, out double downlinkMHz)
        {
            switch (ActiveTransponder)
            {
                case 2:
                    uplinkMHz = SecondUplinkMHz;
                    downlinkMHz = SecondDownlinkMHz;
                    break;
                case 3:
                    uplinkMHz = 0;
                    downlinkMHz = BeaconMHz > 0 ? BeaconMHz : DownlinkMHz;
                    break;
                default:
                    uplinkMHz = UplinkMHz;
                    downlinkMHz = DownlinkMHz;
                    break;
            }
        }
        /// <summary>
        /// Finds the next pass (AOS / LOS / max el) from now on.
        /// </summary>
        public void ComputeNextPass(double obsLat, double obsLon, DateTime utc, double minElDeg = 0.0)
        {
            NextAos = null;
            NextLos = null;
            NextAosAz = 0;
            NextLosAz = 0;
            NextMaxEl = 0;

            if (!IsValid) return;

            try
            {
                // make sure UTC is used
                if (utc.Kind != DateTimeKind.Utc)
                    utc = DateTime.SpecifyKind(utc, DateTimeKind.Utc);

                var location = new GeodeticCoordinate(
                    Angle.FromDegrees(obsLat),
                    Angle.FromDegrees(obsLon),
                    0.05);
                var gs = new GroundStation(location);

                bool currentlyVisible = false;
                try
                {
                    var nowObs = gs.Observe(SgpSat, utc);
                    currentlyVisible = nowObs.Elevation.Degrees >= minElDeg;
                    if (currentlyVisible)
                    {
                        NextAos = utc;
                        NextAosAz = nowObs.Azimuth.Degrees;
                        NextMaxEl = nowObs.Elevation.Degrees;
                    }
                }
                catch { return; }

                const int stepSec = 15;          // 15-s-Schritte
                const int maxHours = 36;         // Suche bis 36 h voraus
                int maxSteps = (maxHours * 3600) / stepSec;

                bool inPass = currentlyVisible;
                DateTime? aos = currentlyVisible ? utc : (DateTime?)null;
                double aosAz = currentlyVisible ? NextAosAz : 0;
                double maxEl = currentlyVisible ? NextMaxEl : -999;
                DateTime? los = null;
                double losAz = 0;

                for (int i = 1; i <= maxSteps; i++)
                {
                    DateTime t = utc.AddSeconds(i * stepSec);
                    double el, az;
                    try
                    {
                        var obs = gs.Observe(SgpSat, t);
                        el = obs.Elevation.Degrees;
                        az = obs.Azimuth.Degrees;
                    }
                    catch
                    {
                        continue;
                    }

                    if (!inPass && el >= minElDeg)
                    {
                        // AOS found
                        inPass = true;
                        aos = t;
                        aosAz = az;
                        maxEl = el;
                    }
                    else if (inPass)
                    {
                        if (el > maxEl)
                            maxEl = el;

                        if (el < minElDeg)
                        {
                            // LOS found
                            los = t;
                            losAz = az;
                            break;
                        }
                    }
                }

                if (aos.HasValue)
                {
                    NextAos = aos;
                    NextAosAz = aosAz;
                    NextMaxEl = maxEl;
                    NextLos = los;
                    NextLosAz = losAz;
                }
            }
            catch
            {
                // deliberately left empty → display stays "–"
            }
        }
        public double FootprintRadiusDeg()
        {
            if (AltKm <= 0) return 0;
            const double Re = 6378.137;
            double theta = Math.Acos(Math.Min(1.0, Re / (Re + AltKm)));
            return theta * 180.0 / Math.PI;
        }
        public void ComputeGroundTrack(DateTime utc, int samplesPerOrbit = 90)
        {
            GroundTrack.Clear();
            if (!IsValid) return;

            try
            {
                // Rough orbital period from mean motion (rev/day) – fallback 95 min
                double periodMin = 95.0;
                if (Tle != null)
                {
                    // Mean motion is often in the TLE; SGP.NET: approximation via two predicts
                    var p1 = SgpSat.Predict(utc);
                    var p2 = SgpSat.Predict(utc.AddMinutes(10));
                    // simpler: fixed LEO period, ~93 min for the ISS
                    periodMin = Name.Equals("ISS", StringComparison.OrdinalIgnoreCase) ? 93.0 :
                                Name.Equals("QO-100", StringComparison.OrdinalIgnoreCase) ? 24.0 * 60.0 : 98.0;
                }

                double halfOrbitMin = periodMin; // 1 orbit back + 1 ahead = 2 * period
                int totalSamples = samplesPerOrbit * 2;
                double stepMin = (2.0 * periodMin) / totalSamples;

                DateTime start = utc.AddMinutes(-periodMin);

                for (int i = 0; i <= totalSamples; i++)
                {
                    DateTime t = start.AddMinutes(i * stepMin);
                    var eci = SgpSat.Predict(t);
                    var geo = eci.ToGeodetic();
                    GroundTrack.Add((geo.Longitude.Degrees, geo.Latitude.Degrees));
                }
            }
            catch
            {
                GroundTrack.Clear();
            }
        }
    }
}
