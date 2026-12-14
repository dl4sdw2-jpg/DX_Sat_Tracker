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

// ============================================================
// CommanderTcpClient.cs  – correct ADIF commands to port 52002
// ============================================================
using System;
using System.Globalization;
using System.Net.Sockets;
using System.Text;
using System.Threading;

namespace DX_Sat_Tracker
{
    public class CommanderTcpClient : IDisposable
    {
        private TcpClient _client;
        private NetworkStream _stream;
        private readonly object _lock = new object();
        private readonly string _host;
        private readonly int _port;

        public bool IsConnected => _client?.Connected == true;

        public CommanderTcpClient(string host = "127.0.0.1", int port = 52002)
        {
            _host = host;
            _port = port;
            Connect();
        }

        private void Connect()
        {
            try
            {
                _client?.Close();
                _client = new TcpClient();
                _client.Connect(_host, _port);
                _stream = _client.GetStream();
            }
            catch
            {
                _client = null;
                _stream = null;
            }
        }

        public void EnsureConnected()
        {
            if (!IsConnected) Connect();
        }

        /// <summary>Frequency in Hz (1 Hz resolution possible)</summary>
        public void SetFrequencyHz(double freqHz, string mode = null)
        {
            EnsureConnected();
            if (!IsConnected) return;

            string freqKHz = (freqHz / 1000.0).ToString("0.###", CultureInfo.InvariantCulture);

            string cmd;
            if (!string.IsNullOrEmpty(mode))
            {
                string p = $"<xcvrfreq:{freqKHz.Length}>{freqKHz}<xcvrmode:{mode.Length}>{mode}";
                cmd = $"<command:14>CmdSetFreqMode<parameters:{p.Length}>{p}";
            }
            else
            {
                string p = $"<xcvrfreq:{freqKHz.Length}>{freqKHz}";
                cmd = $"<command:10>CmdSetFreq<parameters:{p.Length}>{p}";
            }
            Send(cmd);
        }

        public void SetTxFrequencyHz(double freqHz)
        {
            EnsureConnected();
            if (!IsConnected) return;

            string freqKHz = (freqHz / 1000.0).ToString("0.###", CultureInfo.InvariantCulture);
            string p = $"<xcvrfreq:{freqKHz.Length}>{freqKHz}";
            string cmd = $"<command:12>CmdSetTXFreq<parameters:{p.Length}>{p}";
            Send(cmd);
        }


        public void SetMode(string mode)
        {
            EnsureConnected();
            if (!IsConnected) return;

            if (string.IsNullOrWhiteSpace(mode)) return;

            // mode always in upper case (e.g. "LSB", "USB", "CW")
            string cleanMode = mode.Trim().ToUpperInvariant();

            // Parameter 1: main mode (e.g. LSB)
            // Parameter 2: sub mode (empty)
            string p1 = $"<1:{cleanMode.Length}>{cleanMode}";
            string p2 = "<2:0>";
            string parameters = p1 + p2;
           
            string cmd = $"<command:10>CmdSetMode<parameters:{parameters.Length}>{parameters}";

            // debug
            System.Diagnostics.Debug.WriteLine($"Sende an Commander: {cmd}");
            // end debug
            Send(cmd);
        }

        public void SetSplit(bool on)
        {
            EnsureConnected();
            if (!IsConnected) return;

            string val = on ? "on" : "off";
            string p = $"<1:{val.Length}>{val}";
            string cmd = $"<command:8>CmdSplit<parameters:{p.Length}>{p}";
            Send(cmd);
        }

        private void Send(string cmd)
        {
            lock (_lock)
            {
                try
                {
                    byte[] data = Encoding.ASCII.GetBytes(cmd + "\r\n");
                    _stream.Write(data, 0, data.Length);
                    _stream.Flush();

                    System.Diagnostics.Debug.WriteLine($"[{DateTime.Now:HH:mm:ss.fff}] TCP: {cmd}");
                    System.Diagnostics.Debug.WriteLine(Environment.StackTrace);  // shows who triggered the call

                }
                catch
                {
                    // connection dead → reconnect next time
                    try { _client?.Close(); } catch { }
                    _client = null;
                }
            }
        }

        public void Dispose()
        {
            try { _stream?.Close(); } catch { }
            try { _client?.Close(); } catch { }
        }
    }
}
