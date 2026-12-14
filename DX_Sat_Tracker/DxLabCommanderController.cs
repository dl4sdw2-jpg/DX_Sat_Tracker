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
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Xml.Linq;

namespace DX_Sat_Tracker
{
    /// <summary>
    /// Controls a transceiver via DXLab Commander (TCP) and receives
    /// the current frequency through RadioInfo (UDP port 12060).
    /// Frequency resolution: 10 Hz. At most 1 command every 200 ms.
    /// </summary>
    public class DxLabCommanderController : ITxController
    {
        // ---------------------------------------------------------------
        // Configuration
        // ---------------------------------------------------------------
        public string Host { get; set; } = "127.0.0.1";
        public int Port { get; set; } = 52002;          // TCP Steuerung
        public int RadioInfoUdpPort { get; set; } = 12060; // UDP RadioInfo
        public int TimeoutMs { get; set; } = 2000;
        public int SettleMs { get; set; } = 250;
        public int CommandIntervalMs { get; set; } = 200;  // like PowerShell

        // ---------------------------------------------------------------
        // Current mode (from RadioInfo UDP)
        // ---------------------------------------------------------------
        public string CurrentMode { get; private set; } = "";
        public event Action ModeChanged; // optional UI event for the mode
        public event EventHandler<CommanderUdpListener.RadioInfoEventArgs> RadioInfoReceived;

        // ---------------------------------------------------------------
        // Current frequency (from RadioInfo UDP, in Hz)
        // ---------------------------------------------------------------
        public double CurrentHz { get; private set; }
        public double CurrentMHz => CurrentHz / 1_000_000.0;
        public long PacketCount { get; private set; }
        public long ParseCount { get; private set; }
        public string LastError { get; private set; } = "";
        public string LastPacket { get; private set; } = "";

        public event Action FrequencyChanged; // optional UI-Update

        // ---------------------------------------------------------------
        // Internals
        // ---------------------------------------------------------------
        private readonly object _lock = new object();
        private long _lastCommandTicks;
        private bool _disposed;
        private UdpClient _udp;
        private CancellationTokenSource _udpCts;
        private Task _udpTask;

        // ---------------------------------------------------------------
        // Start / stop UDP RadioInfo
        // ---------------------------------------------------------------
        public void StartRadioInfoListener()
        {
            if (_udpTask != null) return;

            _udpCts = new CancellationTokenSource();
            _udpTask = Task.Run(() => RadioInfoLoop(_udpCts.Token));
        }

        public void StopRadioInfoListener()
        {
            try { _udpCts?.Cancel(); } catch { }
            try { _udp?.Close(); } catch { }
            try { _udpTask?.Wait(1000); } catch { }
            _udp = null;
            _udpTask = null;
            _udpCts = null;
        }

        private void RadioInfoLoop(CancellationToken ct)
        {
            try
            {
                // More robust binding with ReuseAddress
                _udp = new UdpClient();
                _udp.Client.SetSocketOption(SocketOptionLevel.Socket, SocketOptionName.ReuseAddress, true);
                _udp.Client.ExclusiveAddressUse = false;
                _udp.Client.Bind(new IPEndPoint(IPAddress.Any, RadioInfoUdpPort));
                _udp.Client.ReceiveTimeout = 1000;

                LastError = $"UDP RadioInfo aktiv: Port {RadioInfoUdpPort}";
                System.Diagnostics.Debug.WriteLine(LastError);

                var remote = new IPEndPoint(IPAddress.Any, 0);

                while (!ct.IsCancellationRequested)
                {
                    try
                    {
                        byte[] data = _udp.Receive(ref remote);
                        if (data == null || data.Length == 0) continue;

                        string text = Encoding.UTF8.GetString(data);
                        PacketCount++;
                        LastPacket = text.Length > 500 ? text.Substring(0, 500) : text;

                        ParseRadioInfo(text);
                    }
                    catch (SocketException)
                    {
                        // timeout is normal
                    }
                    catch (ObjectDisposedException)
                    {
                        break;
                    }
                    catch (Exception ex)
                    {
                        LastError = "UDP: " + ex.Message;
                    }
                }
            }
            catch (Exception ex)
            {
                LastError = "UDP STARTFEHLER: " + ex.Message;
                System.Diagnostics.Debug.WriteLine(LastError);
            }
            finally
            {
                try { _udp?.Close(); } catch { }
            }
        }

        /// <summary>
        /// RadioInfo XML: freq in 10 Hz units → Hz.
        /// </summary>
        private void ParseRadioInfo(string xmlText)
        {
            try
            {
                var doc = XDocument.Parse(xmlText);
                if (doc.Root == null) return;

                // --- frequency ---
                double hz = 0;
                var freqNode = doc.Root.Element("Freq")
                               ?? doc.Descendants("Freq").FirstOrDefault();
                if (freqNode != null &&
                    double.TryParse(freqNode.Value.Replace(',', '.'),
                                    NumberStyles.Float,
                                    CultureInfo.InvariantCulture,
                                    out double freq10))
                {
                    hz = freq10 * 10.0;          // 10-Hz-Einheiten → Hz
                }

                // --- TX frequency (if present) ---
                double txHz = hz;
                var txNode = doc.Root.Element("TXFreq")
                             ?? doc.Descendants("TXFreq").FirstOrDefault();
                if (txNode != null &&
                    double.TryParse(txNode.Value.Replace(',', '.'),
                                    NumberStyles.Float,
                                    CultureInfo.InvariantCulture,
                                    out double txFreq10) && txFreq10 > 0)
                {
                    txHz = txFreq10 * 10.0;
                }

                // --- mode ---
                string mode = "";
                var modeNode = doc.Root.Element("Mode")
                               ?? doc.Descendants("Mode").FirstOrDefault();
                if (modeNode != null)
                    mode = (modeNode.Value ?? "").Trim().ToUpperInvariant();

                // -------------------------------------------------
                // Write the values into the public properties
                // -------------------------------------------------
                bool freqChanged = Math.Abs(CurrentHz - hz) > 0.5;
                bool modeChanged = !string.Equals(CurrentMode, mode, StringComparison.OrdinalIgnoreCase);

                if (hz > 0)
                    CurrentHz = hz;

                if (!string.IsNullOrEmpty(mode))
                    CurrentMode = mode;

                ParseCount++;
                LastError = "";          // clear the error when it worked

                // raise events
                if (freqChanged)
                    FrequencyChanged?.Invoke();

                if (modeChanged)
                    ModeChanged?.Invoke();

                // Additional event (in case Form1 still subscribes to it)
                RadioInfoReceived?.Invoke(this, new CommanderUdpListener.RadioInfoEventArgs
                {
                    RxHz = hz,
                    TxHz = txHz,
                    Mode = mode
                });
            }
            catch (Exception ex)
            {
                LastError = "RadioInfo XML Error: " + ex.Message;
            }
        }

        // ---------------------------------------------------------------
        // 200 ms lock
        // ---------------------------------------------------------------
        private bool CanSendCommand()
        {
            long now = DateTime.UtcNow.Ticks;
            if (_lastCommandTicks != 0)
            {
                double elapsedMs = (now - _lastCommandTicks) / (double)TimeSpan.TicksPerMillisecond;
                if (elapsedMs < CommandIntervalMs)
                    return false;
            }
            _lastCommandTicks = now;
            return true;
        }

        // ---------------------------------------------------------------
        // Set frequency (Hz) – like PowerShell Set-CurrentFrequency
        // ---------------------------------------------------------------
        public bool SetFrequencyHz(double hz)
        {
            if (hz < 100_000 || hz > 500_000_000)
                return false;
            if (!CanSendCommand())
                return false;

            // Commander expects kHz with the local decimal separator
            double kHz = Math.Round(hz / 1000.0, 3);

            // Important: use the local culture (comma in your case!)
            string freqStr = kHz.ToString("0.###", CultureInfo.CurrentCulture);

            string param = $"<xcvrfreq:{freqStr.Length}>{freqStr}";
            string cmd = $"<command:10>CmdSetFreq<parameters:{param.Length}>{param}";

            System.Diagnostics.Debug.WriteLine($"[SetFreq] sende: {cmd}");

            SendCommand(cmd, expectResponse: false);
            Thread.Sleep(SettleMs);
            return true;
        }
        public bool SetFrequencyMHz(double frequencyMHz)
        {
            if (frequencyMHz <= 0 || frequencyMHz > 3000)
                return false;
            return SetFrequencyHz(frequencyMHz * 1_000_000.0);
        }

        // ---------------------------------------------------------------
        // ±10 Hz (like Q / A in the PowerShell script)
        // ---------------------------------------------------------------
        public bool StepUp10Hz()
        {
            if (CurrentHz <= 0) return false;
            return SetFrequencyHz(CurrentHz + 10.0);
        }

        public bool StepDown10Hz()
        {
            if (CurrentHz <= 0) return false;
            return SetFrequencyHz(CurrentHz - 10.0);
        }

        // ---------------------------------------------------------------
        // 2 m ↔ 70 cm (±290 MHz)
        // ---------------------------------------------------------------
        /// <summary>
        /// Switches between 2 m and 70 cm (±290 MHz).
        /// Outside: &lt;300 MHz → 144 MHz, otherwise → 434 MHz.
        /// Returns: status text for the UI.
        /// </summary>
        public string ToggleBand2m70cm()
        {
            double hz = CurrentHz;
            if (hz <= 0)
                return "Keine aktuelle Frequenz aus RadioInfo!";

            double newHz;
            string msg;

            // Currently in the 2 m band (144 – 146 MHz or up to 148 MHz internationally)
            if (hz >= 144_000_000 && hz <= 148_000_000)
            {
                newHz = 435_000_000.0; // Standard 70cm (z.B. FM/Sat-Mitte)
                msg = "2m → 70cm (435.000 MHz)";
            }
            // Currently in the 70 cm band (430 – 440 MHz)
            else if (hz >= 430_000_000 && hz <= 440_000_000)
            {
                newHz = 145_000_000.0; // Standard 2m (FM/Sat-Mitte)
                msg = "70cm → 2m (145.000 MHz)";
            }
            // Outside both bands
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
        // Get frequency / mode (existing API)
        // ---------------------------------------------------------------
        public double? GetFrequencyMHz()
        {
            string raw = SendCommand("<command:10>CmdGetFreq<parameters:0>", expectResponse: true);
            if (string.IsNullOrWhiteSpace(raw)) return null;
            double? kHz = ParseFrequencyKHz(raw);
            return kHz.HasValue ? kHz.Value / 1000.0 : (double?)null;
        }

        public double? GetTxFrequencyMHz()
        {
            string raw = SendCommand("<command:12>CmdGetTXFreq<parameters:0>", expectResponse: true);
            if (string.IsNullOrWhiteSpace(raw))
                raw = SendCommand("<command:13>CmdSendTXFreq<parameters:0>", expectResponse: true);
            if (string.IsNullOrWhiteSpace(raw)) return null;
            double? kHz = ParseFrequencyKHz(raw);
            return kHz.HasValue ? kHz.Value / 1000.0 : (double?)null;
        }

        public bool SetMode(string mode)
        {
            if (string.IsNullOrWhiteSpace(mode)) return false;
            if (!CanSendCommand()) return false;

            mode = mode.Trim().ToUpperInvariant();

            // EXACTLY like the PowerShell log: <1:3>USB<2:0>
            string p1 = $"<1:{mode.Length}>{mode}";
            string p2 = "<2:0>";
            string parameters = p1 + p2;

            string cmd = $"<command:10>CmdSetMode<parameters:{parameters.Length}>{parameters}";

            SendCommand(cmd, expectResponse: false);
            Thread.Sleep(SettleMs);
            return true;
        }

        public bool SetFrequencyAndMode(double frequencyMHz, string mode)
        {
            if (frequencyMHz <= 0 || string.IsNullOrWhiteSpace(mode)) return false;
            if (!CanSendCommand()) return false;

            double kHz = Math.Round(frequencyMHz * 1000.0, 3);
            string freqStr = kHz.ToString("0.###", CultureInfo.CurrentCulture);
            mode = mode.Trim().ToUpperInvariant();

            string param = $"<xcvrfreq:{freqStr.Length}>{freqStr}" +
                           $"<xcvrmode:{mode.Length}>{mode}" +
                           $"<preservesplitanddual:1>Y";
            string cmd = $"<command:14>CmdSetFreqMode<parameters:{param.Length}>{param}";
            SendCommand(cmd, expectResponse: false);
            Thread.Sleep(SettleMs);
            return true;
        }
        /// <summary>
        /// Reads the current frequency from Commander via TCP and sets CurrentHz.
        /// Useful when UDP RadioInfo delivers nothing.
        /// </summary>
        public bool RefreshFrequencyFromCommander()
        {
            try
            {
                double? mhz = GetFrequencyMHz();
                if (mhz == null || mhz.Value <= 0)
                    return false;

                CurrentHz = mhz.Value * 1_000_000.0;
                FrequencyChanged?.Invoke();
                return true;
            }
            catch
            {
                return false;
            }
        }
        public bool SetTxFrequencyMHz(double frequencyMHz)
        {
            if (frequencyMHz <= 0 || frequencyMHz > 3000) return false;
            if (!CanSendCommand()) return false;

            double kHz = Math.Round(frequencyMHz * 1000.0, 3);
            string freqStr = kHz.ToString("0.###", CultureInfo.InvariantCulture);
            string param = $"<xcvrfreq:{freqStr.Length}>{freqStr}";
            string cmd = $"<command:12>CmdSetTXFreq<parameters:{param.Length}>{param}";
            SendCommand(cmd, expectResponse: false);
            Thread.Sleep(SettleMs);
            return true;
        }

        public bool IsAvailable()
        {
            try { return GetFrequencyMHz() != null; }
            catch { return false; }
        }

        public void SendRawCommand(string command)
        {
            if (!CanSendCommand()) return;
            SendCommand(command, expectResponse: false);
        }

        // ---------------------------------------------------------------
        // TCP
        // ---------------------------------------------------------------
        public string SendCommand(string command, bool expectResponse)
        {
            lock (_lock)
            {
                TcpClient client = null;
                NetworkStream stream = null;
                try
                {
                    client = new TcpClient();
                    client.ReceiveTimeout = TimeoutMs;
                    client.SendTimeout = TimeoutMs;
                    client.NoDelay = true;

                    var result = client.BeginConnect(Host, Port, null, null);
                    bool success = result.AsyncWaitHandle.WaitOne(TimeoutMs);
                    if (!success || !client.Connected)
                        throw new TimeoutException("Verbindung zu Commander fehlgeschlagen");

                    client.EndConnect(result);
                    stream = client.GetStream();

                    byte[] data = Encoding.ASCII.GetBytes(command + "\r\n");
                    stream.Write(data, 0, data.Length);
                    stream.Flush();

                    if (!expectResponse) return null;

                    Thread.Sleep(350);
                    if (stream.DataAvailable)
                    {
                        byte[] buffer = new byte[512];
                        int read = stream.Read(buffer, 0, buffer.Length);
                        return Encoding.ASCII.GetString(buffer, 0, read).Trim();
                    }
                    return null;
                }
                catch (Exception ex)
                {
                    LastError = "TCP: " + ex.Message;
                    return null;
                }
                finally
                {
                    stream?.Close();
                    client?.Close();
                    Thread.Sleep(120);
                }
            }
        }

        private static double? ParseFrequencyKHz(string raw)
        {
            int gt = raw.LastIndexOf('>');
            if (gt < 0 || gt >= raw.Length - 1) return null;

            string num = raw.Substring(gt + 1).Trim();
            var sb = new StringBuilder();
            foreach (char c in num)
            {
                if (char.IsDigit(c) || c == '.' || c == ',')
                    sb.Append(c);
            }
            num = sb.ToString();
            if (string.IsNullOrEmpty(num)) return null;

            bool hasComma = num.Contains(",");
            bool hasDot = num.Contains(".");
            if (hasComma && hasDot)
            {
                int lastComma = num.LastIndexOf(',');
                int lastDot = num.LastIndexOf('.');
                if (lastDot > lastComma)
                    num = num.Replace(",", "");
                else
                    num = num.Replace(".", "").Replace(",", ".");
            }
            else if (hasComma && !hasDot)
            {
                num = num.Replace(",", ".");
            }

            if (double.TryParse(num, NumberStyles.Float, CultureInfo.InvariantCulture, out double kHz))
                return kHz;
            return null;
        }

        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;
            StopRadioInfoListener();
        }
    }
}
