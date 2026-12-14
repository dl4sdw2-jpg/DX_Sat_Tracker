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
using System.Globalization;
using System.Net.Sockets;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace DX_Sat_Tracker
{
    public class SdrunoController : IRxController, IDisposable
    {
        private readonly string _host;
        private readonly int _port;
        private readonly object _lock = new object();
        private TcpClient _client;
        private NetworkStream _stream;
        private bool _disposed;
        private CancellationTokenSource _pollCts;
        private Task _pollTask;

        public string Name => "SDRuno";
        public double CurrentHz { get; private set; }
        public string CurrentMode { get; private set; } = "";

        public event Action FrequencyChanged;
        public event Action ModeChanged;

        /// <summary>
        /// Initialises the SDRuno controller. The default port for SDRuno CAT/TCP is 50000 or 4532 (if a rigctld bridge is used).
        /// </summary>
        public SdrunoController(string host = "127.0.0.1", int port = 50000)
        {
            _host = string.IsNullOrWhiteSpace(host) ? "127.0.0.1" : host;
            _port = port > 0 ? port : 50000;
        }

        public void Start()
        {
            if (_pollTask != null) return;

            _pollCts = new CancellationTokenSource();
            _pollTask = Task.Run(() => PollLoop(_pollCts.Token));
        }

        public void Stop()
        {
            try { _pollCts?.Cancel(); } catch { }
            try { _pollTask?.Wait(1000); } catch { }
            CloseConnection();
            _pollTask = null;
            _pollCts = null;
        }

        private void PollLoop(CancellationToken ct)
        {
            while (!ct.IsCancellationRequested)
            {
                try
                {
                    // query the frequency (rigctl/SDRuno TCP format 'f')
                    string freqReply = SendCommand("f");
                    if (double.TryParse(freqReply, NumberStyles.Float, CultureInfo.InvariantCulture, out double hz) && hz > 0)
                    {
                        if (Math.Abs(CurrentHz - hz) > 0.5)
                        {
                            CurrentHz = hz;
                            FrequencyChanged?.Invoke();
                        }
                    }

                    // query the mode ('m')
                    string modeReply = SendCommand("m");
                    if (!string.IsNullOrWhiteSpace(modeReply))
                    {
                        string mode = modeReply.Split(new[] { '\n', '\r', ' ' }, StringSplitOptions.RemoveEmptyEntries)[0].Trim().ToUpperInvariant();
                        if (!string.IsNullOrEmpty(mode) && mode != CurrentMode)
                        {
                            CurrentMode = mode;
                            ModeChanged?.Invoke();
                        }
                    }
                }
                catch
                {
                    CloseConnection();
                }

                Thread.Sleep(500);
            }
        }

        public bool SetFrequencyHz(double hz)
        {
            if (hz < 10000 || hz > 2000000000) return false; // SDRplay deckt 1 kHz - 2 GHz ab

            string cmd = $"F {(long)Math.Round(hz)}";
            string reply = SendCommand(cmd);
            return reply != null;
        }

        public bool SetMode(string mode)
        {
            if (string.IsNullOrWhiteSpace(mode)) return false;
            mode = mode.Trim().ToUpperInvariant();

            string unoMode;

            // Mapping of the standard modes onto SDRuno VRX modes
            switch (mode)
            {
                case "USB":
                case "U":
                    unoMode = "USB";
                    break;
                case "LSB":
                case "L":
                    unoMode = "LSB";
                    break;
                case "CW":
                    unoMode = "CW";
                    break;
                case "CW-R":
                case "CWR":
                    unoMode = "CWR";
                    break;
                case "FM":
                case "NFM":
                    unoMode = "FM";
                    break;
                case "WFM":
                    unoMode = "WFM";
                    break;
                case "AM":
                    unoMode = "AM";
                    break;
                case "SAM":
                    unoMode = "SAM";
                    break;
                case "DSB":
                    unoMode = "DSB";
                    break;
                case "DATA-U":
                case "DIGU":
                case "PKTUSB":
                    unoMode = "DIGITAL";
                    break;
                default:
                    unoMode = mode;
                    break;
            }

            string cmd = $"M {unoMode} 0";
            string reply = SendCommand(cmd);
            return reply != null;
        }

        public bool StepUp10Hz()
        {
            if (CurrentHz <= 0) return false;
            return SetFrequencyHz(CurrentHz + 10);
        }

        public bool StepDown10Hz()
        {
            if (CurrentHz <= 0) return false;
            return SetFrequencyHz(CurrentHz - 10);
        }

        // ---------------------------------------------------------------
        // TCP / CAT communication with SDRuno
        // ---------------------------------------------------------------
        private string SendCommand(string command)
        {
            lock (_lock)
            {
                try
                {
                    EnsureConnected();

                    byte[] data = Encoding.ASCII.GetBytes(command + "\n");
                    _stream.Write(data, 0, data.Length);
                    _stream.Flush();

                    var sb = new StringBuilder();
                    byte[] buffer = new byte[256];
                    _stream.ReadTimeout = 1500;

                    int read = _stream.Read(buffer, 0, buffer.Length);
                    if (read > 0)
                        sb.Append(Encoding.ASCII.GetString(buffer, 0, read).Trim());

                    string result = sb.ToString();

                    if (result.StartsWith("RPRT ") && !result.StartsWith("RPRT 0"))
                        return null;

                    return result;
                }
                catch
                {
                    CloseConnection();
                    return null;
                }
            }
        }

        private void EnsureConnected()
        {
            if (_client != null && _client.Connected && _stream != null)
                return;

            CloseConnection();

            _client = new TcpClient();
            var result = _client.BeginConnect(_host, _port, null, null);
            bool success = result.AsyncWaitHandle.WaitOne(1500);
            if (!success || !_client.Connected)
                throw new TimeoutException($"SDRuno VRX {_host}:{_port} nicht erreichbar");

            _client.EndConnect(result);
            _stream = _client.GetStream();
            _client.NoDelay = true;
        }

        private void CloseConnection()
        {
            try { _stream?.Close(); } catch { }
            try { _client?.Close(); } catch { }
            _stream = null;
            _client = null;
        }

        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;
            Stop();
        }
    }
}
