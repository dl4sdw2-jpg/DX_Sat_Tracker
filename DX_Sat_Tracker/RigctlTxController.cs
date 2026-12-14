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
using System.Net.Sockets;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace DX_Sat_Tracker
{
    /// <summary>
    /// TX control via Hamlib rigctld (TCP).
    /// Implements ITxController compatible with DxLabCommanderController.
    /// </summary>
    public class RigctlTxController : ITxController
    {
        private readonly string _host;
        private readonly int _port;

        private TcpClient _client;
        private NetworkStream _stream;
        private readonly object _lock = new object();

        private CancellationTokenSource _cts;
        private Task _pollTask;
        private bool _disposed;

        public double CurrentHz { get; private set; }
        public double CurrentMHz => CurrentHz / 1_000_000.0;
        public string CurrentMode { get; private set; } = "USB";
        public string LastError { get; private set; } = "";

        public event Action FrequencyChanged;
        public event Action ModeChanged;

        public RigctlTxController(string host = "127.0.0.1", int port = 4532)
        {
            _host = string.IsNullOrWhiteSpace(host) ? "127.0.0.1" : host;
            _port = port > 0 ? port : 4532;
        }

        // ---------------------------------------------------------------
        // Connection / polling
        // ---------------------------------------------------------------
        public void StartRadioInfoListener()
        {
            if (_pollTask != null) return;

            try
            {
                EnsureConnected();
                _cts = new CancellationTokenSource();
                _pollTask = Task.Run(() => PollLoop(_cts.Token));
                LastError = $"Rigctl verbunden: {_host}:{_port}";
            }
            catch (Exception ex)
            {
                LastError = "Rigctl connect: " + ex.Message;
            }
        }

        private void EnsureConnected()
        {
            lock (_lock)
            {
                if (_client != null && _client.Connected && _stream != null)
                    return;

                try { _stream?.Close(); } catch { }
                try { _client?.Close(); } catch { }

                _client = new TcpClient();
                _client.ReceiveTimeout = 1000;
                _client.SendTimeout = 1000;
                _client.NoDelay = true;
                _client.Connect(_host, _port);
                _stream = _client.GetStream();
            }
        }

        private async Task PollLoop(CancellationToken ct)
        {
            while (!ct.IsCancellationRequested)
            {
                try
                {
                    double hz = QueryFrequency();
                    if (hz > 0 && Math.Abs(hz - CurrentHz) > 0.5)
                    {
                        CurrentHz = hz;
                        FrequencyChanged?.Invoke();
                    }

                    string mode = QueryMode();
                    if (!string.IsNullOrEmpty(mode) &&
                        !string.Equals(mode, CurrentMode, StringComparison.OrdinalIgnoreCase))
                    {
                        CurrentMode = mode;
                        ModeChanged?.Invoke();
                    }

                    LastError = "";
                }
                catch (Exception ex)
                {
                    LastError = "Poll: " + ex.Message;
                    try { EnsureConnected(); } catch { }
                }

                try
                {
                    await Task.Delay(300, ct).ConfigureAwait(false);
                }
                catch (TaskCanceledException)
                {
                    break;
                }
            }
        }

        // ---------------------------------------------------------------
        // Low-level rigctl
        // ---------------------------------------------------------------
        private string SendCommand(string cmd)
        {
            lock (_lock)
            {
                EnsureConnected();
                if (_stream == null)
                    throw new InvalidOperationException("Kein Stream");

                byte[] data = Encoding.ASCII.GetBytes(cmd + "\n");
                _stream.Write(data, 0, data.Length);
                _stream.Flush();

                // Read the reply (rigctld answers line by line)
                var sb = new StringBuilder();
                var buf = new byte[1];
                int safety = 0;
                while (safety++ < 512)
                {
                    int n = _stream.Read(buf, 0, 1);
                    if (n <= 0) break;
                    char c = (char)buf[0];
                    if (c == '\n') break;
                    if (c != '\r') sb.Append(c);
                }
                return sb.ToString().Trim();
            }
        }

        private double QueryFrequency()
        {
            string r = SendCommand("f");
            if (double.TryParse(r,
                    System.Globalization.NumberStyles.Float,
                    System.Globalization.CultureInfo.InvariantCulture,
                    out double hz) && hz > 0)
                return hz;
            return 0;
        }

        private string QueryMode()
        {
            // Typical reply: "USB\n2400" or "USB 2400"
            string r = SendCommand("m");
            if (string.IsNullOrWhiteSpace(r)) return CurrentMode;

            string mode = r.Split(new[] { '\n', ' ', '\t' },
                                  StringSplitOptions.RemoveEmptyEntries)[0]
                           .Trim()
                           .ToUpperInvariant();
            return NormalizeMode(mode);
        }

        // ---------------------------------------------------------------
        // ITxController – public API
        // ---------------------------------------------------------------
        public bool SetFrequencyHz(double hz)
        {
            if (hz < 100_000 || hz > 500_000_000)
                return false;

            try
            {
                long iHz = (long)Math.Round(hz);
                string r = SendCommand($"F {iHz}");
                // rigctld: "RPRT 0" = ok
                if (r.StartsWith("RPRT") && !r.Contains("0"))
                {
                    LastError = "SetFreq: " + r;
                    return false;
                }

                CurrentHz = iHz;
                FrequencyChanged?.Invoke();
                LastError = "";
                return true;
            }
            catch (Exception ex)
            {
                LastError = "SetFreq: " + ex.Message;
                return false;
            }
        }

        public bool SetFrequencyMHz(double mhz)
        {
            if (mhz <= 0 || mhz > 3000) return false;
            return SetFrequencyHz(mhz * 1_000_000.0);
        }

        public bool SetMode(string mode)
        {
            if (string.IsNullOrWhiteSpace(mode)) return false;

            try
            {
                string m = MapToRigctlMode(mode);
                string r = SendCommand($"M {m} 0");
                if (r.StartsWith("RPRT") && !r.Contains("0"))
                {
                    LastError = "SetMode: " + r;
                    return false;
                }

                CurrentMode = NormalizeMode(mode);
                ModeChanged?.Invoke();
                LastError = "";
                return true;
            }
            catch (Exception ex)
            {
                LastError = "SetMode: " + ex.Message;
                return false;
            }
        }

        public bool StepUp10Hz()
        {
            if (CurrentHz <= 0)
            {
                double q = QueryFrequency();
                if (q <= 0) return false;
                CurrentHz = q;
            }
            return SetFrequencyHz(CurrentHz + 10.0);
        }

        public bool StepDown10Hz()
        {
            if (CurrentHz <= 0)
            {
                double q = QueryFrequency();
                if (q <= 0) return false;
                CurrentHz = q;
            }
            return SetFrequencyHz(CurrentHz - 10.0);
        }

        public string ToggleBand2m70cm()
        {
            double hz = CurrentHz;
            if (hz <= 0)
            {
                hz = QueryFrequency();
                if (hz <= 0)
                    return "Keine aktuelle Frequenz von Rigctl!";
                CurrentHz = hz;
            }

            double newHz;
            string msg;

            if (hz >= 144_000_000 && hz <= 148_000_000)
            {
                newHz = 435_000_000.0;
                msg = "2m → 70cm (435.000 MHz)";
            }
            else if (hz >= 430_000_000 && hz <= 440_000_000)
            {
                newHz = 145_000_000.0;
                msg = "70cm → 2m (145.000 MHz)";
            }
            else if (hz < 300_000_000)
            {
                newHz = 145_000_000.0;
                msg = "Außerhalb 2m/70cm → 145 MHz";
            }
            else
            {
                newHz = 435_000_000.0;
                msg = "Außerhalb 2m/70cm → 435 MHz";
            }

            SetFrequencyHz(newHz);
            return msg;
        }

        // ---------------------------------------------------------------
        // Mode mapping
        // ---------------------------------------------------------------
        private static string MapToRigctlMode(string mode)
        {
            switch ((mode ?? "").Trim().ToUpperInvariant())
            {
                case "USB": return "USB";
                case "LSB": return "LSB";
                case "CW": return "CW";
                case "CW-R":
                case "CWR": return "CWR";
                case "FM": return "FM";
                case "AM": return "AM";
                case "DATA-U":
                case "PKT-U":
                case "DIGU":
                case "PKTUSB": return "PKTUSB";
                case "DATA-L":
                case "PKT-L":
                case "DIGL":
                case "PKTLSB": return "PKTLSB";
                case "RTTY": return "RTTY";
                case "RTTY-R":
                case "RTTYR": return "RTTYR";
                default: return "USB";
            }
        }

        private static string NormalizeMode(string mode)
        {
            switch ((mode ?? "").Trim().ToUpperInvariant())
            {
                case "PKTUSB":
                case "DIGU": return "DATA-U";
                case "PKTLSB":
                case "DIGL": return "DATA-L";
                case "CWR": return "CW-R";
                case "RTTYR": return "RTTY-R";
                default: return (mode ?? "USB").ToUpperInvariant();
            }
        }

        // ---------------------------------------------------------------
        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;

            try { _cts?.Cancel(); } catch { }
            try { _pollTask?.Wait(500); } catch { }
            try { _stream?.Close(); } catch { }
            try { _client?.Close(); } catch { }

            _stream = null;
            _client = null;
            _cts = null;
            _pollTask = null;
        }
    }
}
