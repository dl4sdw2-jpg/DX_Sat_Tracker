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
    public class RigctlController : IRxController, IDisposable
    {
        private readonly string _host;
        private readonly int _port;
        private readonly object _lock = new object();
        private TcpClient _client;
        private NetworkStream _stream;
        private bool _disposed;
        private CancellationTokenSource _pollCts;
        private Task _pollTask;

        public string Name => "Rigctl";
        public double CurrentHz { get; private set; }
        public string CurrentMode { get; private set; } = "";

        public event Action FrequencyChanged;
        public event Action ModeChanged;

        public RigctlController(string host = "127.0.0.1", int port = 4532)
        {
            _host = string.IsNullOrWhiteSpace(host) ? "127.0.0.1" : host;
            _port = port > 0 ? port : 4532;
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
                    // query the frequency
                    string freqReply = SendCommand("f");
                    if (double.TryParse(freqReply, NumberStyles.Float, CultureInfo.InvariantCulture, out double hz) && hz > 0)
                    {
                        if (Math.Abs(CurrentHz - hz) > 0.5)
                        {
                            CurrentHz = hz;
                            FrequencyChanged?.Invoke();
                        }
                    }

                    // query the mode
                    string modeReply = SendCommand("m");
                    if (!string.IsNullOrWhiteSpace(modeReply))
                    {
                        // The reply looks e.g. like this: "USB\n3000" or just "USB"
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
                    // connection lost → next attempt
                    CloseConnection();
                }

                Thread.Sleep(500); // Poll-Intervall
            }
        }

        public bool SetFrequencyHz(double hz)
        {
            if (hz < 100000 || hz > 500000000) return false;
            // rigctl expects whole Hz
            string cmd = $"F {(long)Math.Round(hz)}";
            string reply = SendCommand(cmd);
            return reply != null; // on success usually an empty reply or "RPRT 0"
        }

        public bool SetMode(string mode)
        {
            if (string.IsNullOrWhiteSpace(mode)) return false;
            mode = mode.Trim().ToUpperInvariant();

            string hamlibMode;

            // C# 7.3 compatible mapping
            switch (mode)
            {
                case "USB":
                case "U":
                    hamlibMode = "USB";
                    break;
                case "LSB":
                case "L":
                    hamlibMode = "LSB";
                    break;
                case "CW":
                    hamlibMode = "CW";
                    break;
                case "CW-R":
                case "CWR":
                    hamlibMode = "CWR";
                    break;
                case "FM":
                    hamlibMode = "FM";
                    break;
                case "AM":
                    hamlibMode = "AM";
                    break;
                case "RTTY":
                case "FSK":
                    hamlibMode = "RTTY";
                    break;
                case "DATA-U":
                case "DIGU":
                case "PKTUSB":
                    hamlibMode = "PKTUSB";
                    break;
                case "DATA-L":
                case "DIGL":
                case "PKTLSB":
                    hamlibMode = "PKTLSB";
                    break;
                default:
                    hamlibMode = mode;
                    break;
            }

            string cmd = $"M {hamlibMode} 0"; // 0 = leave the passband unchanged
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
        // TCP communication with rigctld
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

                    // Read the reply (until end of line or timeout)
                    var sb = new StringBuilder();
                    byte[] buffer = new byte[256];
                    _stream.ReadTimeout = 1500;

                    int read = _stream.Read(buffer, 0, buffer.Length);
                    if (read > 0)
                        sb.Append(Encoding.ASCII.GetString(buffer, 0, read).Trim());

                    string result = sb.ToString();

                    // error reply from rigctld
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
                throw new TimeoutException($"rigctld {_host}:{_port} nicht erreichbar");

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
