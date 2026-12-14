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
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Xml.Linq;

namespace DX_Sat_Tracker
{
    /// <summary>
    /// Receives the N1MM-compatible RadioInfo UDP packets from DX Lab Commander.
    /// Default port: 12060
    /// </summary>
    public class CommanderUdpListener : IDisposable
    {
        private UdpClient _udpClient; // renamed for clarity
        private CancellationTokenSource _cts;
        private readonly int _port;
        private bool _isRunning;

        public event EventHandler<RadioInfoEventArgs> RadioInfoReceived;

        public class RadioInfoEventArgs : EventArgs
        {
            public double RxHz { get; set; }      // Empfangsfrequenz in Hz
            public double TxHz { get; set; }      // Sendefrequenz in Hz
            public string Mode { get; set; }
            public bool IsSplit { get; set; }
            public int RadioNr { get; set; }
            public string RawXml { get; set; }
        }

        public CommanderUdpListener(int port = 12060)
        {
            _port = port;
        }

        public void StartListening()
        {
            if (_isRunning) return;

            try
            {
                if (_udpClient != null)
                {
                    try { _udpClient.Close(); } catch { }
                    _udpClient = null;
                }

                _udpClient = new UdpClient();
                _udpClient.Client.SetSocketOption(SocketOptionLevel.Socket, SocketOptionName.ReuseAddress, true);
                _udpClient.Client.ExclusiveAddressUse = false;
                _udpClient.Client.Bind(new IPEndPoint(IPAddress.Any, _port));

                _cts = new CancellationTokenSource();
                _isRunning = true;

                Task.Run(() => ReceiveLoop(_cts.Token));
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine($"CommanderUdpListener Start-Fehler ({ex.GetType().Name}): {ex.Message}");
                _isRunning = false;
            }
        }

        private async Task ReceiveLoop(CancellationToken ct)
        {
            while (!ct.IsCancellationRequested)
            {
                try
                {
                    var result = await _udpClient.ReceiveAsync();
                    string xml = Encoding.UTF8.GetString(result.Buffer);

                    var info = ParseRadioInfo(xml);
                    if (info != null)
                    {
                        RadioInfoReceived?.Invoke(this, info);
                    }
                }
                catch (ObjectDisposedException)
                {
                    break; // normal on shutdown
                }
                catch (SocketException)
                {
                    // Port may be in use or a network problem occurred – wait briefly
                    await Task.Delay(500, ct);
                }
                catch (Exception ex)
                {
                    System.Diagnostics.Debug.WriteLine($"UDP Receive-Fehler: {ex.Message}");
                }
            }
        }

        private RadioInfoEventArgs ParseRadioInfo(string xml)
        {
            try
            {
                var doc = XDocument.Parse(xml);
                var root = doc.Root;
                if (root == null || !string.Equals(root.Name.LocalName, "RadioInfo", StringComparison.OrdinalIgnoreCase))
                    return null;

                // CHANGED: robust helper method without LINQ/FirstOrDefault
                string GetElementValue(string name)
                {
                    foreach (var el in root.Elements())
                    {
                        if (string.Equals(el.Name.LocalName, name, StringComparison.OrdinalIgnoreCase))
                            return el.Value;
                    }
                    return null;
                }

                double freq10Hz = ParseDouble(GetElementValue("Freq"));
                double txFreq10Hz = ParseDouble(GetElementValue("TXFreq"));
                string rawMode = GetElementValue("Mode");

                // If there is no mode in the XML, try the fallback
                if (string.IsNullOrWhiteSpace(rawMode))
                {
                    rawMode = GetElementValue("TXMode");
                }

                return new RadioInfoEventArgs
                {
                    RxHz = freq10Hz * 10.0,
                    TxHz = txFreq10Hz * 10.0,
                    Mode = !string.IsNullOrWhiteSpace(rawMode) ? rawMode.Trim().ToUpperInvariant() : "",
                    IsSplit = string.Equals(GetElementValue("IsSplit"), "True", StringComparison.OrdinalIgnoreCase),
                    RadioNr = int.TryParse(GetElementValue("RadioNr"), out int rn) ? rn : 1,
                    RawXml = xml
                };
            }
            catch
            {
                return null;
            }
        }

        private static double ParseDouble(string value)
        {
            if (string.IsNullOrWhiteSpace(value)) return 0;
            double.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out double d);
            return d;
        }

        public void Dispose()
        {
            _isRunning = false;
            _cts?.Cancel();

            try { _udpClient?.Close(); } catch { }
            _udpClient = null;
        }
    }
}
