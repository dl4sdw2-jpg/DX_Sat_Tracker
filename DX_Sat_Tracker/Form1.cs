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

// DX Sat Tracker – standalone satellite tracking application
// UI and rotor control derived from DX Rotator Control
// World map with satellite footprints, pass list, rotor control (azimuth and optional elevation),
// CAT control through DXLab Commander or Hamlib rigctl and Doppler correction.
// The transponder database (satellite.ini) drives the frequency display and the VFO handling.
// Auto-track follows the selected satellite; it can be switched off in the satellite info box.
using System;
using System.Diagnostics;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.IO;
using System.IO.Ports;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Threading.Tasks;
using System.Windows.Forms;
using System.Xml.Linq;
using Timer = System.Windows.Forms.Timer;
using System.Globalization;

namespace DX_Sat_Tracker
{
    public partial class Form1 : Form
    {
        // --- Map ---
        private Bitmap imgDay, imgNight, imgBackground;
        private string dayPath = "day.jpg";
        private string nightPath = "night.jpg";
        private double lonOffset = 0;
        private Point mousePos = Point.Empty;

        // --- QTH / config ---
        private string myCall = "NOCALL";
        private string homeLocator = "JO31";
        private string uiLanguage = "de";
        private string comPortName = "COM12";
        private int comBaudRate = 1200;
        private string cmdQuery = "C\r";
        private string cmdMove = "M{0:D3}\r";
        private string cmdStop = "S\r";

        // --- Rotor ---
        private SerialPort rotorPort;
        private Timer rotorUpdateTimer;
        private double actualRotorHeading = 0;
        private double targetHeading = -1;
        private bool isRotating = false;
        private Rectangle gearBtnRect;
        private Dictionary<string, RotorPreset> rotorPresets = new Dictionary<string, RotorPreset>();

        // --- UDP ---
        private UdpClient udpClient;
        private IPEndPoint lastUdpSender;
        private IPEndPoint fixedUdpTarget;
        private bool udpEnabled = true;
        private int udpPort = 12040;
        private string udpTargetIp = "127.0.0.1";

        // --- Satellites ---
      
        private Timer satUpdateTimer;
        private Timer tleCheckTimer;
        private Rectangle satInfoRect;          // for right-click selection
        private bool satInfoExpanded = true;
        private Rectangle satInfoToggleRect;
        private bool utcPanelExpanded = true;
        private Rectangle utcPanelToggleRect;
        private AmateurSatellite hoveredSat;   // footprint under the mouse
        private bool autoTrack = false;        // rotor follows the selected satellite
        private Rectangle autoTrackClickRect;

        // --- UI context menu ---
        private ContextMenuStrip satSelectMenu;

        // Up to 10 satellites shown on the map
        private List<AmateurSatellite> displayedSats = new List<AmateurSatellite>();
        private const int MaxDisplayedSats = 10;
        private bool displayedSatsInitialized = false;
        // Sync button
        private Rectangle btnSyncRect;
       
        private bool syncVfos = false;              // coupling on/off
      
        private bool _syncUpdating = false;         // prevent recursion


        private bool _fdtFirstRun = true;


        // --- TX source (analogous to RX) ---
        private string txSource = "Commander";   // Commander / Rigctl
        private string txRigctlHost = "127.0.0.1";
        private int txRigctlPort = 4532;


        private bool txFreqOutOfPassband = false;   // for the red display

        private static readonly Dictionary<string, string[]> UiTranslations =
            new Dictionary<string, string[]>(StringComparer.Ordinal)
            {
                { "TLE jetzt aktualisieren", new[] { "Update TLE now", "Actualizar TLE ahora" } },
                { "None", new[] { "Off", "Desactivado" } },
                { "Rx Only", new[] { "RX only", "Solo RX" } },
                { "Tx Only", new[] { "TX only", "Solo TX" } },
                { "Rotor → {0} ({1}°)", new[] { "Rotator → {0} ({1}°)", "Rotor → {0} ({1}°)" } },
                { "Elevation → {0} ({1}°)", new[] { "Elevation → {0} ({1}°)", "Elevación → {0} ({1}°)" } },
                { "TX → DN {0:0.000} MHz", new[] { "TX → DL {0:0.000} MHz", "TX → DN {0:0.000} MHz" } },
                { "Auto-Track AUS", new[] { "Auto-Track OFF", "Auto-Track DESACTIVADO" } },
                { "Auto-Track EIN", new[] { "Auto-Track ON", "Auto-Track ACTIVADO" } },
                { "Schnellauswahl", new[] { "Quick selection", "Selección rápida" } },
                { "Auswahl löschen", new[] { "Clear selection", "Borrar selección" } },
                { "Linear Sats (bis 10)", new[] { "Linear satellites (up to 10)", "Satélites lineales (hasta 10)" } },
                { "FM Sats (bis 10)", new[] { "FM satellites (up to 10)", "Satélites FM (hasta 10)" } },
                { "APRS/Digi Sats (bis 10)", new[] { "APRS/Digital satellites (up to 10)", "Satélites APRS/digitales (hasta 10)" } },
                { "Auf der Karte (max. 10)", new[] { "On map (max. 10)", "En el mapa (máx. 10)" } },
                { "Maximal {0} Satelliten auf der Karte.", new[] { "A maximum of {0} satellites can be shown on the map.", "Se puede mostrar un máximo de {0} satélites en el mapa." } },
                { "Hinweis", new[] { "Notice", "Aviso" } },
                { "Im Info-Fenster anzeigen", new[] { "Show in info window", "Mostrar en la ventana de información" } },
                { "Nächste Überflüge", new[] { "Next passes", "Próximos pases" } },
                { "jetzt", new[] { "now", "ahora" } },
                { "wird berechnet …", new[] { "calculating …", "calculando …" } },
                { "☀ Sonne", new[] { "☀ Sun", "☀ Sol" } },
                { "🌑 Schatten", new[] { "🌑 Shadow", "🌑 Sombra" } },
                { "AUTO-TRACK ●", new[] { "AUTO-TRACK ON ●", "AUTOSEGUIMIENTO: SÍ ●" } },
                { "AUTO-TRACK AUS", new[] { "AUTO-TRACK OFF", "AUTOSEGUIMIENTO: NO" } },
                { "⚙ DX Sat Tracker – Konfiguration", new[] { "⚙ DX Sat Tracker – Settings", "⚙ DX Sat Tracker – Configuración" } },
                { "Sprache:", new[] { "Language:", "Idioma:" } },
                { "PASS", new[] { "PASSES", "PASES" } },
                { "Callsign:", new[] { "Call sign:", "Indicativo:" } },
                { "Locator:", new[] { "Locator:", "Localizador:" } },
                { "COM Port:", new[] { "COM port:", "Puerto COM:" } },
                { "UDP Port:", new[] { "UDP port:", "Puerto UDP:" } },
                { "UDP Target IP:", new[] { "UDP target IP:", "IP de destino UDP:" } },
                { "Elev COM:", new[] { "Elevation COM:", "COM de elevación:" } },
                { "Elev Baud:", new[] { "Elevation baud rate:", "Baudios de elevación:" } },
                { "Elev Query:", new[] { "Elevation query:", "Consulta de elevación:" } },
                { "Elev Move:", new[] { "Elevation move:", "Movimiento de elevación:" } },
                { "TX Rigctl Host:", new[] { "TX Rigctl host:", "Host Rigctl TX:" } },
                { "TX Rigctl Port:", new[] { "TX Rigctl port:", "Puerto Rigctl TX:" } },
                { "RX Rigctl Host:", new[] { "RX Rigctl host:", "Host Rigctl RX:" } },
                { "RX Rigctl Port:", new[] { "RX Rigctl port:", "Puerto Rigctl RX:" } },
                { "Benutzer & Standort", new[] { "User & location", "Usuario y ubicación" } },
                { "Rotor Typ:", new[] { "Rotator type:", "Tipo de rotor:" } },
                { "--- wählen ---", new[] { "--- select ---", "--- seleccionar ---" } },
                { "Baudrate:", new[] { "Baud rate:", "Velocidad en baudios:" } },
                { "Query Cmd:", new[] { "Query command:", "Comando de consulta:" } },
                { "Move Cmd:", new[] { "Move command:", "Comando de movimiento:" } },
                { "Stop Cmd:", new[] { "Stop command:", "Comando de parada:" } },
                { "Kartenbilder (BlueMarble / BlackMarble)", new[] { "Map images (BlueMarble / BlackMarble)", "Imágenes del mapa (BlueMarble / BlackMarble)" } },
                { "Tag-Bild:", new[] { "Day image:", "Imagen diurna:" } },
                { "Nacht-Bild:", new[] { "Night image:", "Imagen nocturna:" } },
                { "UDP aktiv", new[] { "UDP enabled", "UDP activado" } },
                { "Gleicher COM-Port wie Azimut", new[] { "Same COM port as azimuth", "Mismo puerto COM que azimut" } },
                { "Elevation (optional)", new[] { "Elevation (optional)", "Elevación (opcional)" } },
                { "TX-Sender", new[] { "TX transmitter", "Transmisor TX" } },
                { "TX-Quelle:", new[] { "TX source:", "Fuente TX:" } },
                { "RX-Empfänger", new[] { "RX receiver", "Receptor RX" } },
                { "RX über denselben Controller wie TX", new[] { "Use the same controller for RX as TX", "Usar el mismo controlador para RX que para TX" } },
                { "RX-Quelle:", new[] { "RX source:", "Fuente RX:" } },
                { "Speichern & Neustart", new[] { "Save & restart", "Guardar y reiniciar" } },
                { "Bilder|*.jpg;*.png;*.bmp", new[] { "Images|*.jpg;*.png;*.bmp", "Imágenes|*.jpg;*.png;*.bmp" } }
            };

        private string L(string germanText)
        {
            return Translate(germanText, uiLanguage);
        }

        private string Translate(string germanText, string language)
        {
            if (language == "de") return germanText;

            string[] translations;
            if (!UiTranslations.TryGetValue(germanText, out translations)) return germanText;
            return translations[language == "es" ? 1 : 0];
        }

        // AZ/EL display
        private SerialPort elevPort;
        private string cmdMoveElev = "E{0:D3}\r"; // example
        private double actualElevation = 0;

        private bool showElevPanel = false;
        private Rectangle upRect;
        private Rectangle downRect;

        private Rectangle freqClickRect;

        // --- Elevation (optional, second port or the same one) ---
        private string elevPortName = "";          // empty = no elevation rotor
        private int elevBaudRate = 1200;
        private string cmdQueryElev = "";          // e.g. "B\r" or empty
        private bool elevSamePort = false;         // true = commands go through rotorPort


        private SatelliteManager satManager = new SatelliteManager();
        // Temporary storage for the loaded satellite selection
        private string pendingSelectedSat = "";
        private int pendingTransponder = 1;
        private string[] pendingTrackedSats = new string[0];

        public Rectangle RowRect;

        private Rectangle btnTransponderRect;

        // RX
        private IRxController rxController = null;
        private string rxSource = "None";          // None / Commander / Rigctl (SDRuno prepared, not selectable)
        private bool rxUseSameAsTx = false;
        private string rxRigctlHost = "127.0.0.1";
        private int rxRigctlPort = 4532;


        // Kind of frequency shown in the sat info
        private enum SatFreqKind { Transponder, Beacon }
        private SatFreqKind currentSatFreqKind = SatFreqKind.Transponder;

        /// <summary>Index of the transponder shown in the sat info.</summary>
        private int selectedTransponderIndex = 0;

        private DateTime lastPassCalc = DateTime.MinValue;

        // Pass list (expandable on the right)
        private bool passListExpanded = false;
        private Rectangle passListToggleRect;   // click area "▶/◀"
        private Rectangle passListPanelRect;
        private List<PassEntry> upcomingPasses = new List<PassEntry>();
        private DateTime lastPassListCalc = DateTime.MinValue;
      
        // Sat tooltip
        private ToolTip satToolTip = new ToolTip();
        private Rectangle satNameHoverRect;
        private string lastHoveredSatName = "";

        // --- Radio / Doppler (expandable on the left) ---
        private bool radioPanelExpanded = false;
        private Rectangle radioToggleRect;
        private Rectangle radioPanelRect;

        private Rectangle txFreqRect;
        private Rectangle rxFreqRect;
        private Rectangle txModeRect;
        private Rectangle rxModeRect;

        private double manualTxMHz = 0;
        private double manualRxMHz = 0;
        private string txMode = "USB";
        private string rxMode = "USB";

        // --- Doppler modes ---
        private enum DopplerMode { Off, RxOnly, TxOnly, Fdt }
        private DopplerMode dopplerMode = DopplerMode.Off;

        // --- Test switch for offline tests ---
        private bool forceTestRadio = true; // Set to 'true' to test CAT/radio control even without an active pass!

        // --- UI buttons in the radio panel ---
        private Rectangle dopplerRxBtnRect;
        private Rectangle dopplerTxBtnRect;
        private Rectangle dopplerFdtBtnRect; // new for FDT

        private Rectangle dopplerBtnRect;
        private ContextMenuStrip dopplerMenu;


        private double dopplerTxHz = 0;
        private double dopplerRxHz = 0;
        private DateTime lastDopplerUpdate = DateTime.MinValue;

        /// <summary>Uncorrected RX carrier the user wants to track (beacon, passband offset, etc.).</summary>
        private double _dopplerRxReferenceHz = 0;
        /// <summary>Uncorrected TX carrier the user wants to track.</summary>
        private double _dopplerTxReferenceHz = 0;
        private AmateurSatellite _dopplerTrackedSat = null;

        private bool _updatingFromDoppler = false;

        /// <summary>
        /// Short time window after a Doppler SetFrequency so that the
        /// asynchronous FrequencyChanged event does not overwrite the reference.
        /// </summary>
        private DateTime _ignoreRxFromDopplerUntil = DateTime.MinValue;
        private DateTime _ignoreTxFromDopplerUntil = DateTime.MinValue;

        private double displayTxMHz = 0;
        private double displayRxMHz = 0;

        private DateTime _ignoreRadioInfoUntil = DateTime.MinValue;
        private DateTime _lastManualChange = DateTime.MinValue;

        private enum LastManualVfo { None, Rx, Tx }
       
        private ITxController radio;
     
        private Rectangle btnTxUpRect, btnTxDownRect, btnBandRect;
       
        private class PassEntry
        {
            public AmateurSatellite Sat;
            public DateTime Aos;
            public DateTime Los;
            public double AosAz;
            public double LosAz;
            public double MaxEl;
            public Rectangle RowRect;   // for click handling
        }

        public Form1()
        {
            LoadConfig();
            LoadRotorPresets();

            InitializeComponent();
            InitDopplerMenu();
            this.Text = $"DX Sat Tracker – {myCall}";
            this.DoubleBuffered = true;
            this.FormBorderStyle = FormBorderStyle.Sizable;
            this.ClientSize = new Size(1024, 512);
            this.MinimumSize = new Size(800, 500);
            this.MaximizeBox = true;

            InitTxController();
    
            InitRxController();

            var (latH, lonH) = LocatorToCoords(homeLocator);
            lonOffset = lonH;
            LoadImages();
            UpdateGlobalMap();

            // Rotor
            rotorPort = new SerialPort(comPortName, comBaudRate, Parity.None, 8, StopBits.One);
            try { rotorPort.Open(); }
            catch (Exception ex) { MessageBox.Show($"Rotor ({comPortName}): " + ex.Message); }

            // Elevation rotor
            if (elevSamePort)
            {
                elevPort = rotorPort;   // same port, different commands
            }
            else if (!string.IsNullOrWhiteSpace(elevPortName))
            {
                elevPort = new SerialPort(elevPortName, elevBaudRate, Parity.None, 8, StopBits.One);
                try { elevPort.Open(); }
                catch (Exception ex)
                {
                    MessageBox.Show($"Elev-Rotor ({elevPortName}): " + ex.Message);
                    elevPort = null;
                }
            }
      

            rotorUpdateTimer = new Timer { Interval = 2000 };
            rotorUpdateTimer.Tick += (s, e) => QueryRotorPosition();
            rotorUpdateTimer.Start();

            if (udpEnabled) StartUdpServer();

            // Satellite timer (1 s)
            satUpdateTimer = new Timer { Interval = 1000 };
            satUpdateTimer.Tick += (s, e) =>
            {
                UpdateAllSatellites();
                this.Invalidate();
            };
            satUpdateTimer.Start();

            // TLE check every 30 minutes (only downloads when older than 24 h)
            tleCheckTimer = new Timer { Interval = 30 * 60 * 1000 };
            tleCheckTimer.Tick += async (s, e) => await EnsureTlesAsync(false);
            tleCheckTimer.Start();

            // Events
            this.MouseMove += Form1_MouseMove;
            this.MouseClick += Form1_MouseClick;
            this.MouseDoubleClick += Form1_MouseDoubleClick;
            this.Shown += async (s, e) => await EnsureTlesAsync(false);

            // Clock / map update
            var clockTimer = new Timer { Interval = 1000 };
            clockTimer.Tick += (s, e) =>
            {
                this.Invalidate();
                if (DateTime.UtcNow.Second == 0) UpdateGlobalMap();
            };
            clockTimer.Start();
        }
        // =====================================================================
        //  Load / update TLEs (max. once per day)
        // =====================================================================

        // Event handler
        private void OnRadioInfoReceived(object sender, CommanderUdpListener.RadioInfoEventArgs e)
        {
            // 1. Switch to the UI main thread
            if (this.InvokeRequired)
            {
                this.BeginInvoke(new Action(() => OnRadioInfoReceived(sender, e)));
                return;
            }

            // 2. Check blocking (in case the user switched manually)
            if (DateTime.UtcNow < _ignoreRadioInfoUntil) return;

            // 3. Update frequencies and mode
            if (e.RxHz > 0) displayRxMHz = e.RxHz / 1e6;
            if (e.TxHz > 0) displayTxMHz = e.TxHz / 1e6;

            // Only update the mode when a valid value was received
            if (!string.IsNullOrEmpty(e.Mode))
            {
                rxMode = e.Mode;
                txMode = e.Mode;
            }

            Invalidate(); // repaint the form
        }
        private void InitDopplerMenu()
        {
            dopplerMenu = new ContextMenuStrip();

            dopplerMenu.Items.Add(L("None"), null, (s, e) => SetDopplerMode(DopplerMode.Off));
            dopplerMenu.Items.Add(L("Rx Only"), null, (s, e) => SetDopplerMode(DopplerMode.RxOnly));
            dopplerMenu.Items.Add(L("Tx Only"), null, (s, e) => SetDopplerMode(DopplerMode.TxOnly));
            dopplerMenu.Items.Add("FDT", null, (s, e) => SetDopplerMode(DopplerMode.Fdt));
        }

        private void SetDopplerMode(DopplerMode mode)
        {
            dopplerMode = mode;
            _dopplerRxReferenceHz = 0;
            _dopplerTxReferenceHz = 0;

            if (mode == DopplerMode.RxOnly)
                CaptureDopplerRxReference();
            else if (mode == DopplerMode.TxOnly)
                CaptureDopplerTxReference();
            else if (mode == DopplerMode.Fdt)
            {
                _fdtFirstRun = true;
                CaptureFdtReferences();
            }

            if (mode != DopplerMode.Off)
                ApplyDopplerAndSend(force: true);

            Invalidate();
        }

        private void CaptureDopplerRxReference()
        {
            if (rxController != null && rxController.CurrentHz > 0)
                _dopplerRxReferenceHz = rxController.CurrentHz;
            else if (displayRxMHz > 0.05)
                _dopplerRxReferenceHz = displayRxMHz * 1e6;
            else if (satManager.Selected != null)
            {
                satManager.Selected.GetActiveFrequenciesMHz(out _, out double dn);
                if (dn > 0) _dopplerRxReferenceHz = dn * 1e6;
            }
        }

        private void CaptureDopplerTxReference()
        {
            if (radio != null && radio.CurrentHz > 0)
                _dopplerTxReferenceHz = radio.CurrentHz;
            else if (displayTxMHz > 0.05)
                _dopplerTxReferenceHz = displayTxMHz * 1e6;
            else if (satManager.Selected != null)
            {
                satManager.Selected.GetActiveFrequenciesMHz(out double up, out _);
                if (up > 0) _dopplerTxReferenceHz = up * 1e6;
            }
        }

        private double GetDopplerRxReferenceHz(AmateurSatellite sat)
        {
            if (_dopplerRxReferenceHz > 0)
                return _dopplerRxReferenceHz;

            if (rxController != null && rxController.CurrentHz > 0)
                return rxController.CurrentHz;
            if (displayRxMHz > 0.05)
                return displayRxMHz * 1e6;

            sat.GetActiveFrequenciesMHz(out _, out double dn);
            return dn * 1e6;
        }

        private void CaptureFdtReferences()
        {
            var sat = satManager.Selected;
            if (sat == null || !sat.IsValid) return;

            // Desired position inside the downlink passband (uncorrected, state at FDT start)
            if (rxController != null && rxController.CurrentHz > 0)
                _dopplerRxReferenceHz = rxController.CurrentHz;
            else if (displayRxMHz > 0.05)
                _dopplerRxReferenceHz = displayRxMHz * 1e6;
            else
            {
                sat.GetActiveFrequenciesMHz(out _, out double dn);
                if (dn > 0) _dopplerRxReferenceHz = dn * 1e6;
            }

            // Corresponding position inside the uplink passband (coupled via the transponder mapping)
            UpdateFdtTxReferenceFromRx(sat);
        }

        /// <summary>
        /// Computes the nominal TX reference from the RX reference (keeping the passband position).
        /// </summary>
        private void UpdateFdtTxReferenceFromRx(AmateurSatellite sat)
        {
            if (sat == null || _dopplerRxReferenceHz <= 0) return;

            double rxNominalMHz = _dopplerRxReferenceHz / 1e6;
            if (TryCalcPairedTx(sat, rxNominalMHz, out double txNominalMHz) && txNominalMHz > 0)
                _dopplerTxReferenceHz = txNominalMHz * 1e6;
        }

        private double GetDopplerTxReferenceHz(AmateurSatellite sat)
        {
            if (_dopplerTxReferenceHz > 0)
                return _dopplerTxReferenceHz;

            // FDT: derive the TX reference from the coupled RX passband position
            if (dopplerMode == DopplerMode.Fdt && _dopplerRxReferenceHz > 0)
            {
                if (TryCalcPairedTx(sat, _dopplerRxReferenceHz / 1e6, out double txMHz) && txMHz > 0)
                    return txMHz * 1e6;
            }

            if (radio != null && radio.CurrentHz > 0)
                return radio.CurrentHz;
            if (displayTxMHz > 0.05)
                return displayTxMHz * 1e6;

            sat.GetActiveFrequenciesMHz(out double up, out _);
            return up * 1e6;
        }

        /// <summary>
        /// Manual VFO move while Doppler is active: keep the passband offset, not the transponder center.
        /// currentHz is the Doppler-corrected VFO frequency → nominal reference = current − Doppler.
        /// </summary>
        private void UpdateDopplerReferenceFromManualRx(AmateurSatellite sat)
        {
            if (sat == null || !sat.IsValid || rxController == null) return;
            double currentHz = rxController.CurrentHz;
            if (currentHz <= 0) return;

            // Expected target frequency from the current reference (if any)
            if (_dopplerRxReferenceHz > 0)
            {
                double expectedHz = _dopplerRxReferenceHz + sat.GetDopplerShiftHz(_dopplerRxReferenceHz);
                // Only reset the reference on a real retune (> ~25 Hz) – ignore polling noise
                if (Math.Abs(currentHz - expectedHz) < 25.0)
                    return;
            }

            // The VFO shows the Doppler-corrected frequency → compute the nominal carrier back
            _dopplerRxReferenceHz = currentHz - sat.GetDopplerShiftHz(currentHz);

            if (dopplerMode == DopplerMode.Fdt)
                UpdateFdtTxReferenceFromRx(sat);
        }

        private void UpdateDopplerReferenceFromManualTx(AmateurSatellite sat)
        {
            if (sat == null || !sat.IsValid || radio == null) return;
            double currentHz = radio.CurrentHz;
            if (currentHz <= 0) return;

            if (_dopplerTxReferenceHz > 0)
            {
                double expectedHz = _dopplerTxReferenceHz - sat.GetDopplerShiftHz(_dopplerTxReferenceHz);
                if (Math.Abs(currentHz - expectedHz) < 25.0)
                    return;
            }

            // TX: VFO = nominal − Doppler → nominal = VFO + Doppler
            _dopplerTxReferenceHz = currentHz + sat.GetDopplerShiftHz(currentHz);

            if (dopplerMode == DopplerMode.Fdt && TryCalcPairedRx(sat, _dopplerTxReferenceHz / 1e6, out double rxMHz) && rxMHz > 0)
                _dopplerRxReferenceHz = rxMHz * 1e6;
        }

        private void RestoreTrackedSatellites(IEnumerable<string> names)
        {
            if (names == null || satManager?.Satellites == null)
                return;

            displayedSats.Clear();

            foreach (string raw in names)
            {
                if (displayedSats.Count >= MaxDisplayedSats)
                    break;

                var sat = satManager.FindSatelliteByStoredName(raw);
                if (sat != null && !displayedSats.Contains(sat))
                    displayedSats.Add(sat);
            }
        }

        /// <summary>
        /// Remembers the current map selection so that TLE reloads and restarts do not overwrite it.
        /// </summary>
        private void PersistSatelliteSelection()
        {
            pendingTrackedSats = (displayedSats ?? new List<AmateurSatellite>())
                .Where(s => s != null && !string.IsNullOrWhiteSpace(s.Name))
                .Select(s => s.Name)
                .ToArray();

            pendingSelectedSat = satManager?.Selected?.Name ?? "";
            if (satManager?.Selected != null)
                pendingTransponder = satManager.Selected.ActiveTransponder;

            SaveConfigToIni();
        }

        private void RefreshPassList()
        {
            lastPassCalc = DateTime.MinValue;
            lastPassListCalc = DateTime.MinValue;
            upcomingPasses.Clear();
            UpdateUpcomingPasses();
        }

        private async Task EnsureTlesAsync(bool force)
        {
            // Remember the current selection before ParseAmsatTle creates new objects.
            if (displayedSats != null && displayedSats.Count > 0)
            {
                pendingTrackedSats = displayedSats
                    .Where(s => s != null && !string.IsNullOrWhiteSpace(s.Name))
                    .Select(s => s.Name)
                    .ToArray();
            }
            if (!string.IsNullOrWhiteSpace(satManager?.Selected?.Name))
                pendingSelectedSat = satManager.Selected.Name;

            string iniPath = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "satellite.ini");
            if (File.Exists(iniPath))
                satManager.LoadSatelliteDatabase(iniPath);

            var (ok, msg) = await satManager.EnsureTlesUpToDateAsync(force);

            if (File.Exists(iniPath))
            {
                satManager.LoadSatelliteDatabase(iniPath);
                var rs = satManager.Satellites?
                    .FirstOrDefault(s => s.Name.IndexOf("RS-44", StringComparison.OrdinalIgnoreCase) >= 0
                                      || s.Name.IndexOf("RS44", StringComparison.OrdinalIgnoreCase) >= 0);
                if (rs != null)
                    Debug.WriteLine($"[CHECK] {rs.Name} Invert={rs.Invert} UPbw={rs.UplinkBandwidthMHz} DNbw={rs.DownlinkBandwidthMHz}");
            }

            if (this.IsHandleCreated)
            {
                this.BeginInvoke(new Action(() =>
                {
                    this.Text = $"DX Sat Tracker – {myCall}  |  {msg}";
                    if (ok)
                    {
                        InitDisplayedSats();
                        RefreshPassList();
                    }
                    if (!ok)
                        MessageBox.Show(msg, "TLE-Update", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                    Invalidate();
                }));
            }
        }


        protected override async void OnLoad(EventArgs e)
        {
            base.OnLoad(e);

            try
            {
                string iniPath = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "satellite.ini");
                satManager.LoadSatelliteDatabase(iniPath);

                var result = await satManager.EnsureTlesUpToDateAsync(false);

               
                InitDisplayedSats();          

                UpdateSatelliteListUI();
                Invalidate();
            }
            catch (Exception ex)
            {
                MessageBox.Show($"Fehler beim Laden der Daten:\n{ex.Message}",
                                "Fehler", MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
        }
        private void UpdateSatelliteListUI()
        {
          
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


        private void InitDisplayedSats()
        {
            if (displayedSats == null)
                displayedSats = new List<AmateurSatellite>();

            if (satManager.Satellites == null || satManager.Satellites.Count == 0)
                return;

            // After a TLE reload the objects are new: keep the names of the current (or saved) selection.
            string[] namesToRestore = displayedSats.Count > 0
                ? displayedSats.Select(s => s.Name).ToArray()
                : pendingTrackedSats;

            if ((namesToRestore == null || namesToRestore.Length == 0) &&
                pendingTrackedSats != null && pendingTrackedSats.Length > 0)
            {
                namesToRestore = pendingTrackedSats;
            }

            string selectedName = satManager.Selected?.Name;
            if (string.IsNullOrWhiteSpace(selectedName))
                selectedName = pendingSelectedSat;

            displayedSats.Clear();

            if (namesToRestore != null && namesToRestore.Length > 0)
                RestoreTrackedSatellites(namesToRestore);

            // Fallback only on the very first start without a saved selection.
            // After "Clear selection" the default list must not reappear here.
            if (displayedSats.Count == 0 && !displayedSatsInitialized)
            {
                string[] prefer = {
            "ISS", "AO-91", "SO-50", "FO-29", "RS-44",
            "AO-73", "PO-101", "AO-07", "NO-44", "LILACSAT-2"
        };

                foreach (var name in prefer)
                {
                    if (displayedSats.Count >= MaxDisplayedSats) break;
                    var s = satManager.FindSatelliteByStoredName(name);
                    if (s != null && !displayedSats.Contains(s))
                        displayedSats.Add(s);
                }
            }

            displayedSatsInitialized = true;

            if (!string.IsNullOrWhiteSpace(selectedName))
            {
                satManager.SelectSatelliteByName(selectedName);
                if (satManager.Selected != null)
                {
                    satManager.Selected.ActiveTransponder = pendingTransponder;

                    if (!displayedSats.Contains(satManager.Selected) &&
                        displayedSats.Count < MaxDisplayedSats)
                    {
                        displayedSats.Add(satManager.Selected);
                    }
                }
            }

            if (satManager.Selected == null || !displayedSats.Contains(satManager.Selected))
                satManager.Selected = displayedSats.FirstOrDefault();

            DateTime utc = DateTime.UtcNow;
            foreach (var sat in displayedSats)
                sat.ComputeGroundTrack(utc);

            RefreshPassList();
        }

        private void UpdateUpcomingPasses()
        {
            var (latH, lonH) = LocatorToCoords(homeLocator);
            DateTime utc = DateTime.UtcNow;
            if (utc.Kind != DateTimeKind.Utc)
                utc = DateTime.SpecifyKind(utc, DateTimeKind.Utc);

            var list = new List<PassEntry>();

            foreach (var sat in GetSatsToDraw())
            {
                if (!sat.IsValid) continue;

                // Compute the next pass (or use an already computed one)
                sat.ComputeNextPass(latH, lonH, utc, minElDeg: 0.0);
                if (!sat.NextAos.HasValue) continue;

                // Only "visible" passes: MaxEl > 0 (filter > 5°)
                if (sat.NextMaxEl < 1.0) continue;

                list.Add(new PassEntry
                {
                    Sat = sat,
                    Aos = sat.NextAos.Value,
                    Los = sat.NextLos ?? sat.NextAos.Value.AddMinutes(10),
                    AosAz = sat.NextAosAz,
                    LosAz = sat.NextLosAz,
                    MaxEl = sat.NextMaxEl
                });
            }

            upcomingPasses = list
                .OrderBy(p => p.Aos)
                .Take(15)
                .ToList();

            lastPassListCalc = utc;
        }

        private void UpdateAllSatellites()
        {

            // Debug: always show the panel
            showElevPanel = true;
            
            // Show the EL value of the satellite when no rotor is present
            if (elevPort == null && !elevSamePort && satManager.Selected != null)
                actualElevation = Math.Max(0, satManager.Selected.El);

            var sats = GetSatsToDraw();
            var (latH, lonH) = LocatorToCoords(homeLocator);
            DateTime utc = DateTime.UtcNow;
            if (utc.Kind != DateTimeKind.Utc)
                utc = DateTime.SpecifyKind(utc, DateTimeKind.Utc);

            // Always update the selected satellite (range rate for Doppler)
            var selected = satManager.Selected;
            if (selected != null && selected.IsValid)
                selected.UpdatePosition(latH, lonH, utc);

            foreach (var sat in sats)
            {
                if (sat == selected) continue;
                sat.UpdatePosition(latH, lonH, utc);
                if (sat.GroundTrack == null || sat.GroundTrack.Count == 0 || utc.Second % 10 == 0)
                    sat.ComputeGroundTrack(utc);
            }

            if (selected != null && sats.Contains(selected) &&
                (selected.GroundTrack == null || selected.GroundTrack.Count == 0 || utc.Second % 10 == 0))
            {
                selected.ComputeGroundTrack(utc);
            }

            UpdateAutoTrack();

            if (sats.Count == 0 && selected == null) return;

            UpdateDopplerDisplay();

            if (satManager.Selected != null)
            {
                ApplyDopplerAndSend();
            }
            var sel = satManager.Selected;
            if (sel != null && sel.IsValid)
            {
                // Immediately on the first run, afterwards every 20 s
                if (lastPassCalc == DateTime.MinValue ||
                    (utc - lastPassCalc).TotalSeconds >= 20 ||
                    !sel.NextAos.HasValue)
                {
                    sel.ComputeNextPass(latH, lonH, utc, minElDeg: 0.0);
                    lastPassCalc = utc;
                }
            }
            if ((utc - lastPassListCalc).TotalSeconds >= 30 || upcomingPasses.Count == 0)
                UpdateUpcomingPasses();
        }

        // =====================================================================
        //  Mouse
        // =====================================================================
        private void Form1_MouseMove(object sender, MouseEventArgs e)
        {
            mousePos = e.Location;
            hoveredSat = FindSatelliteAt(mousePos);
            bool overToggle = satInfoToggleRect.Contains(mousePos) || utcPanelToggleRect.Contains(mousePos)
                || gearBtnRect.Contains(mousePos);
            this.Cursor = (hoveredSat != null || overToggle) ? Cursors.Hand : Cursors.Default;
            this.Invalidate();
        }

        private void UpdateAutoTrack()
        {
            var sat = satManager.Selected;
            if (!autoTrack || sat == null || !sat.IsValid)
                return;

            double az = sat.Az % 360;
            if (az < 0) az += 360;

            double diffFromCurrent = Math.Abs(actualRotorHeading - az);
            if (diffFromCurrent > 180) diffFromCurrent = 360 - diffFromCurrent;

            double diffFromTarget = Math.Abs(targetHeading - az);
            if (diffFromTarget > 180) diffFromTarget = 360 - diffFromTarget;

            if (diffFromCurrent > 3.0 && (!isRotating || diffFromTarget > 3.0))
                StartRotor(az);

            bool hasElevHardware = elevSamePort
                || (elevPort != null && elevPort.IsOpen);
            if (hasElevHardware && Math.Abs(actualElevation - sat.El) > 2.0)
                StartElevator(sat.El);
        }
        protected override void OnMouseWheel(MouseEventArgs e)
        {
            base.OnMouseWheel(e);
            if (!radioPanelExpanded) return;

            // ----- RX -----
            if (rxFreqRect.Contains(e.Location) && rxController != null)
            {
                if (e.Delta > 0)
                    rxController.StepUp10Hz();
                else
                    rxController.StepDown10Hz();

                if (rxController.CurrentHz > 0)
                    displayRxMHz = rxController.CurrentHz / 1e6;

                if (syncVfos)
                    ApplySyncFromRxToTx();

                Invalidate();
                return;
            }

            // ----- TX -----
            if (txFreqRect.Contains(e.Location) && radio != null)
            {
                _ignoreRadioInfoUntil = DateTime.UtcNow.AddSeconds(2);

                if (e.Delta > 0)
                    radio.StepUp10Hz();
                else
                    radio.StepDown10Hz();

                if (radio.CurrentHz > 0)
                    displayTxMHz = radio.CurrentHz / 1e6;

                if (syncVfos)
                    ApplySyncFromTxToRx();

                Invalidate();
                return;
            }
        }

        private void Form1_MouseClick(object sender, MouseEventArgs e)
        {
            // Settings
            if (gearBtnRect.Contains(e.Location))
            {
                ShowSettingsDialog();
                return;
            }

            // Open/close sat info
            if (satInfoToggleRect.Contains(e.Location))
            {
                satInfoExpanded = !satInfoExpanded;
                SaveConfigToIni();
                Invalidate();
                return;
            }

            // UTC/rotor window full / clock only
            if (utcPanelToggleRect.Contains(e.Location))
            {
                utcPanelExpanded = !utcPanelExpanded;
                SaveConfigToIni();
                Invalidate();
                return;
            }

            // Open/close radio panel
            if (radioToggleRect.Contains(e.Location))
            {
                radioPanelExpanded = !radioPanelExpanded;
                Invalidate();
                return;
            }

            // Radio panel content
            if (radioPanelExpanded)
            {
                if (radio != null)
                {
                    if (btnTransponderRect.Contains(e.Location))
                    {
                        // Left click = uplink (TX), right click = downlink (RX)
                        bool setUplink = (e.Button == MouseButtons.Left);
                        ApplyTransponderFrequencies(setUplink);
                        return;
                    }

                    // the other buttons only on left click
                    if (e.Button == MouseButtons.Left)
                    {
                        if (btnTxUpRect.Contains(e.Location))
                        {
                            radio.StepUp10Hz();
                            if (syncVfos) ApplySyncFromTxToRx();
                            Invalidate();
                            return;
                        }

                        if (btnTxDownRect.Contains(e.Location))
                        {
                            radio.StepDown10Hz();
                            if (syncVfos) ApplySyncFromTxToRx();
                            Invalidate();
                            return;
                        }
                        if (btnBandRect.Contains(e.Location))
                        {
                            string msg = radio.ToggleBand2m70cm();
                            this.Text = $"DX Sat Tracker – {myCall}  |  {msg}";
                            Invalidate();
                            return;
                        }
                        if (dopplerBtnRect.Contains(e.Location))
                        {
                            dopplerMenu.Show(this, e.Location);
                            return;
                        }
                        if (btnSyncRect.Contains(e.Location) && e.Button == MouseButtons.Left)
                        {
                            syncVfos = !syncVfos;

                            if (syncVfos)
                            {
                                // Adjust TX to RX once when switching on
                                ApplySyncFromRxToTx();
                                this.Text = $"DX Sat Tracker – {myCall}  |  SYNC ON (TX↔RX gekoppelt)";
                            }
                            else
                            {
                                this.Text = $"DX Sat Tracker – {myCall}  |  SYNC OFF";
                            }

                            Invalidate();
                            return;
                        }
                    }
                }

                bool canDoppler = satManager.Selected != null;

                if (dopplerMenu != null && !dopplerBtnRect.IsEmpty && dopplerBtnRect.Contains(e.Location))
                {
                    dopplerMenu.Show(this, e.Location);
                    return;
                }


                if (txModeRect.Contains(e.Location))
                {
                    ShowModeMenu(txModeRect.Location, isTx: true);
                    return;
                }

                if (rxModeRect.Contains(e.Location))
                {
                    ShowModeMenu(rxModeRect.Location, isTx: false);
                    return;
                }
            }

            // Open/close pass list
            if (passListToggleRect.Contains(e.Location))
            {
                passListExpanded = !passListExpanded;
                if (passListExpanded)
                    UpdateUpcomingPasses();
                Invalidate();
                return;
            }

            // Pass row
            if (passListExpanded && passListPanelRect.Contains(e.Location) && e.Button == MouseButtons.Left)
            {
                foreach (var p in upcomingPasses)
                {
                    if (p.RowRect.Contains(e.Location))
                    {
                        satManager.Selected = p.Sat;
                        lastPassCalc = DateTime.MinValue;
                        if (displayedSats != null && !displayedSats.Contains(p.Sat)
                            && displayedSats.Count < MaxDisplayedSats)
                            displayedSats.Add(p.Sat);
                        PersistSatelliteSelection();
                        Invalidate();
                        return;
                    }
                }
            }

            // Right click on a pass opens the satellite context menu for it.
            if (e.Button == MouseButtons.Right && passListExpanded && passListPanelRect.Contains(e.Location))
            {
                foreach (var p in upcomingPasses)
                {
                    if (p.RowRect.Contains(e.Location))
                    {
                        ShowSatelliteContextMenu(p.Sat, e.Location);
                        return;
                    }
                }
            }

            // Elevation
            if (elevPort != null)
            {
                if (upRect.Contains(e.Location))
                {
                    StartElevator(actualElevation + 5);
                    return;
                }
                if (downRect.Contains(e.Location))
                {
                    StartElevator(actualElevation - 5);
                    return;
                }
            }

            // Satellite via marker/name
            if (e.Button == MouseButtons.Left && hoveredSat != null)
            {
                satManager.Selected = hoveredSat;
                Invalidate();
                return;
            }

            // Right click on sat info
            if (e.Button == MouseButtons.Right && satInfoRect.Contains(e.Location))
            {
                ShowSatelliteSelectMenu(e.Location);
                return;
            }

            // Right click on a satellite marker or name.
            if (e.Button == MouseButtons.Right && hoveredSat != null)
            {
                ShowSatelliteContextMenu(hoveredSat, e.Location);
                return;
            }

            // Right-click context menu
            if (e.Button == MouseButtons.Right)
            {
                var menu = new ContextMenuStrip();
                menu.Items.Add(
                    L("TLE jetzt aktualisieren"),
                    null,
                    async (s, ev) => await EnsureTlesAsync(true));

                menu.Show(this, e.Location);
            }
        }

        private void ShowSatelliteContextMenu(AmateurSatellite sat, Point location)
        {
            var menu = new ContextMenuStrip();
            menu.Items.Add(
                string.Format(L("Rotor → {0} ({1}°)"), sat.Name, sat.Az.ToString("0")),
                null,
                (s, ev) =>
                {
                    autoTrack = false;
                    SelectSatelliteForRotor(sat);
                    StartRotor(sat.Az);
                    Invalidate();
                });

            if (sat.Visible && elevPort != null)
            {
                menu.Items.Add(
                    string.Format(L("Elevation → {0} ({1}°)"), sat.Name, sat.El.ToString("0")),
                    null,
                    (s, ev) => StartElevator(sat.El));
            }

            if (sat.Visible && radio != null && sat.DownlinkMHz > 0)
            {
                menu.Items.Add(
                    string.Format(L("TX → DN {0:0.000} MHz"), sat.DownlinkMHz),
                    null,
                    (s, ev) =>
                    {
                        radio.SetFrequencyMHz(sat.DownlinkMHz);
                        Invalidate();
                    });
            }

            menu.Items.Add(
                autoTrack ? L("Auto-Track AUS") : L("Auto-Track EIN"),
                null,
                (s, ev) =>
                {
                    if (autoTrack)
                    {
                        autoTrack = false;
                        dopplerMode = DopplerMode.Off;
                        StopRotor();
                    }
                    else
                    {
                        SelectSatelliteForRotor(sat);
                        autoTrack = true;
                        UpdateAutoTrack();
                    }
                    Invalidate();
                });

            menu.Items.Add(
                L("TLE jetzt aktualisieren"),
                null,
                async (s, ev) => await EnsureTlesAsync(true));

            menu.Show(this, location);
        }

        private void SelectSatelliteForRotor(AmateurSatellite sat)
        {
            satManager.Selected = sat;
            lastPassCalc = DateTime.MinValue;
            if (displayedSats != null && !displayedSats.Contains(sat)
                && displayedSats.Count < MaxDisplayedSats)
                displayedSats.Add(sat);
            PersistSatelliteSelection();
        }
        // ================================================================
        // Doppler: actual VFO frequency <-> nominal transponder frequency
        // ================================================================

        private double ActualRxToNominalRx(double actualRxMHz)
        {
            return actualRxMHz - dopplerRxHz / 1e6;
        }

        private double NominalRxToActualRx(double nominalRxMHz)
        {
            return nominalRxMHz + dopplerRxHz / 1e6;
        }

        private double ActualTxToNominalTx(double actualTxMHz)
        {
            return actualTxMHz + dopplerTxHz / 1e6;
        }

        private double NominalTxToActualTx(double nominalTxMHz)
        {
            return nominalTxMHz - dopplerTxHz / 1e6;
        }

        private void ApplySyncFromRxToTx()
        {
            if (_syncUpdating || radio == null)
                return;

            if (!syncVfos)
                return;

            var sat = satManager.Selected;
            if (sat == null || !sat.IsValid)
                return;

            double actualRxMHz =
                (rxController != null && rxController.CurrentHz > 100000)
                ? rxController.CurrentHz / 1e6
                : displayRxMHz;

            if (actualRxMHz < 0.1)
                return;

            // --------------------------------------------------
            // Doppler = Off: use the frequencies directly
            // Doppler = On: remove Doppler first
            // --------------------------------------------------
            double nominalRxMHz;
            if (dopplerMode == DopplerMode.Off)
                nominalRxMHz = actualRxMHz;
            else
                nominalRxMHz = ActualRxToNominalRx(actualRxMHz);

            if (!TryCalcPairedTx(sat, nominalRxMHz, out double nominalTxMHz))
                return;

            manualRxMHz = nominalRxMHz;
            manualTxMHz = nominalTxMHz;

            double actualTxMHz;
            if (dopplerMode == DopplerMode.Off)
                actualTxMHz = nominalTxMHz;
            else
                actualTxMHz = NominalTxToActualTx(nominalTxMHz);

            Debug.WriteLine(
                $"[SYNC RX→TX] Doppler={dopplerMode} " +
                $"RX actual={actualRxMHz:F6} nominal={nominalRxMHz:F6} " +
                $"TX nominal={nominalTxMHz:F6} actual={actualTxMHz:F6}");

            _syncUpdating = true;
            try
            {
                _ignoreRadioInfoUntil = DateTime.UtcNow.AddSeconds(1.5);
                radio.SetFrequencyMHz(actualTxMHz);
                displayTxMHz = actualTxMHz;
            }
            finally
            {
                _syncUpdating = false;
            }
        }
        /// <summary>
        /// Computes and sets RX from the current TX frequency.
        /// With Doppler enabled the TX Doppler correction is removed first.
        /// </summary>
        private void ApplySyncFromTxToRx()
        {
            if (_syncUpdating || rxController == null)
                return;

            if (!syncVfos)
                return;

            var sat = satManager.Selected;
            if (sat == null || !sat.IsValid)
                return;

            double actualTxMHz = 0;
            if (radio != null && radio.CurrentHz > 100000)
                actualTxMHz = radio.CurrentHz / 1e6;
            else if (displayTxMHz > 0.05)
                actualTxMHz = displayTxMHz;

            if (actualTxMHz < 0.1)
                return;

            // --------------------------------------------------
            // Doppler = Off: use the frequencies directly
            // Doppler = On: remove Doppler first
            // --------------------------------------------------
            double nominalTxMHz;
            if (dopplerMode == DopplerMode.Off)
                nominalTxMHz = actualTxMHz;
            else
                nominalTxMHz = ActualTxToNominalTx(actualTxMHz);

            if (!TryCalcPairedRx(sat, nominalTxMHz, out double nominalRxMHz))
                return;

            manualTxMHz = nominalTxMHz;
            manualRxMHz = nominalRxMHz;

            double actualRxMHz;
            if (dopplerMode == DopplerMode.Off)
                actualRxMHz = nominalRxMHz;
            else
                actualRxMHz = NominalRxToActualRx(nominalRxMHz);

            Debug.WriteLine(
                $"[SYNC TX→RX] Doppler={dopplerMode} " +
                $"TX actual={actualTxMHz:F6} nominal={nominalTxMHz:F6} " +
                $"RX nominal={nominalRxMHz:F6} actual={actualRxMHz:F6}");

            _syncUpdating = true;
            try
            {
                _ignoreRadioInfoUntil = DateTime.UtcNow.AddSeconds(1.5);
                rxController.SetFrequencyHz(actualRxMHz * 1e6);
                displayRxMHz = actualRxMHz;
            }
            finally
            {
                _syncUpdating = false;
            }
        }

        private bool TryCalcPairedTx(AmateurSatellite sat, double rxMHz, out double txMHz)
        {
            txMHz = 0;
            GetTransponderPassband(sat, out double upLo, out double upHi,
                                   out double dnLo, out double dnHi, out bool inverting);
            if (upLo <= 0 || dnLo <= 0) return false;

            if (inverting)
                txMHz = (upLo + dnHi) - rxMHz;
            else
            {
                double dnW = Math.Max(dnHi - dnLo, 0.001);
                double fraction = (rxMHz - dnLo) / dnW;
                txMHz = upLo + fraction * (upHi - upLo);
            }

            txFreqOutOfPassband = (txMHz < upLo - 0.0005 || txMHz > upHi + 0.0005);
            return txMHz > 0.1;
        }

        private bool TryCalcPairedRx(AmateurSatellite sat, double txMHz, out double rxMHz)
        {
            rxMHz = 0;
            GetTransponderPassband(sat, out double upLo, out double upHi,
                                   out double dnLo, out double dnHi, out bool inverting);


            System.Diagnostics.Debug.WriteLine(
        $"[SYNC] Inv={inverting} UP {upLo:F6}-{upHi:F6} DN {dnLo:F6}-{dnHi:F6}");


            if (upLo <= 0 || dnLo <= 0) return false;

            if (inverting)
                rxMHz = (upLo + dnHi) - txMHz;
            else
            {
                double upW = Math.Max(upHi - upLo, 0.001);
                double fraction = (txMHz - upLo) / upW;
                rxMHz = dnLo + fraction * (dnHi - dnLo);
            }

            return rxMHz > 0.1;
        }
        private void SyncTxFromRx() => ApplySyncFromRxToTx();

        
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
                    // Beacon → no passband
                    return;
            }

            // Bandwidth: value from the INI or fallback ±25 kHz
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

            // Special case: inverting transponder (e.g. AO-7 mode B):
            // Some INIs store the "upper" DN frequency and the bandwidth runs downwards.
            // Adjust here if you maintain the INI differently.
        }
        /// <summary>
        /// TX Doppler in Hz. Positive = received frequency higher than nominal.
        /// </summary>
        private double GetTxDopplerHz(AmateurSatellite sat, double txMHz)
        {
            if (sat == null || txMHz <= 0) return 0;
            return sat.GetDopplerShiftHz(txMHz * 1e6);
        }
        private void ApplyDopplerAndSend(bool force = false)
        {
            if (dopplerMode == DopplerMode.Off) return;
            var sat = satManager.Selected;
            if (sat == null || !sat.IsValid) return;

            if (sat != _dopplerTrackedSat)
            {
                _dopplerTrackedSat = sat;
                _dopplerRxReferenceHz = 0;
                _dopplerTxReferenceHz = 0;
                _fdtFirstRun = dopplerMode == DopplerMode.Fdt;

                if (dopplerMode == DopplerMode.RxOnly)
                    CaptureDopplerRxReference();
                else if (dopplerMode == DopplerMode.TxOnly)
                    CaptureDopplerTxReference();
                else if (dopplerMode == DopplerMode.Fdt)
                    CaptureFdtReferences();
            }

            if (!sat.Visible && !forceTestRadio && !force) return;

            try
            {
                _updatingFromDoppler = true;

                switch (dopplerMode)
                {
                    case DopplerMode.RxOnly: ApplyRxOnlyDoppler(); break;
                    case DopplerMode.TxOnly: ApplyTxOnlyDoppler(); break;
                    case DopplerMode.Fdt: ApplyFullDopplerTracking(); break;
                }
            }
            finally
            {
                _updatingFromDoppler = false;
            }

            UpdateDopplerDisplay();
            lastDopplerUpdate = DateTime.UtcNow;
        }
        private void ApplyRxOnlyDoppler()
        {
            var sat = satManager.Selected;
            if (sat == null || !sat.IsValid) return;
            if (rxController == null) return;

            double refHz = GetDopplerRxReferenceHz(sat);
            if (refHz <= 0) return;

            double shift = sat.GetDopplerShiftHz(refHz);
            double targetRxHz = refHz + shift;

            // Briefly suppress the feedback from our own SetFrequency
            // (FrequencyChanged often arrives asynchronously after the finally block)
            _ignoreRxFromDopplerUntil = DateTime.UtcNow.AddMilliseconds(400);

            rxController.SetFrequencyHz(targetRxHz);
            displayRxMHz = targetRxHz / 1e6;
            dopplerRxHz = shift;
        }

        private void ApplyTxFromRxWithDoppler()
        {
            var sat = satManager.Selected;
            if (sat == null || !sat.IsValid) return;

            sat.GetActiveFrequenciesMHz(out double uplinkMHz, out double downlinkMHz);
            double uplinkHz = uplinkMHz * 1e6;
            double downlinkHz = downlinkMHz * 1e6;
            double offset = (rxController.CurrentHz - downlinkHz);

            double targetTxHz = sat.Invert
                ? uplinkHz - offset
                : uplinkHz + offset;

            targetTxHz += dopplerTxHz;

            if (radio != null)
            {
                radio.SetFrequencyHz(targetTxHz);
                displayTxMHz = targetTxHz / 1e6;
            }
        }
        private void ApplyTxOnlyDoppler()
        {
            var sat = satManager.Selected;
            if (sat == null || !sat.IsValid) return;
            if (radio == null) return;

            double refHz = GetDopplerTxReferenceHz(sat);
            if (refHz <= 0) return;

            double shift = sat.GetDopplerShiftHz(refHz);
            double targetTxHz = refHz - shift;

            _ignoreTxFromDopplerUntil = DateTime.UtcNow.AddMilliseconds(400);

            radio.SetFrequencyHz(targetTxHz);
            displayTxMHz = targetTxHz / 1e6;
            dopplerTxHz = shift;
        }

        private void ApplyFullDopplerTracking()
        {
            var sat = satManager.Selected;
            if (sat == null || !sat.IsValid) return;

            if (_dopplerRxReferenceHz <= 0 || _dopplerTxReferenceHz <= 0)
                CaptureFdtReferences();

            // RX: tune the receiver to the desired passband position + Doppler
            if (rxController != null)
            {
                double refRxHz = GetDopplerRxReferenceHz(sat);
                if (refRxHz > 0)
                {
                    double shift = sat.GetDopplerShiftHz(refRxHz);
                    double targetRxHz = refRxHz + shift;
                    _ignoreRxFromDopplerUntil = DateTime.UtcNow.AddMilliseconds(400);
                    rxController.SetFrequencyHz(targetRxHz);
                    displayRxMHz = targetRxHz / 1e6;
                    dopplerRxHz = shift;
                }
            }

            // TX: correct the transmit frequency so that the signal appears at the coupled UP position
            if (radio != null)
            {
                double refTxHz = GetDopplerTxReferenceHz(sat);
                if (refTxHz > 0)
                {
                    double shift = sat.GetDopplerShiftHz(refTxHz);
                    double targetTxHz = refTxHz - shift;
                    _ignoreTxFromDopplerUntil = DateTime.UtcNow.AddMilliseconds(400);
                    radio.SetFrequencyHz(targetTxHz);
                    displayTxMHz = targetTxHz / 1e6;
                    dopplerTxHz = shift;
                }
            }

            _fdtFirstRun = false;
        }


        // =====================================================================
        //  Radio helper methods (class level!)
        // =====================================================================


            // small helper function in Form1 (or public in the controller)
        private double? ParseFromRaw(string raw)
        {
            if (string.IsNullOrWhiteSpace(raw)) return null;
            // same logic as ParseFrequencyKHz
            int gt = raw.LastIndexOf('>');
            if (gt < 0 || gt >= raw.Length - 1) return null;
            string num = raw.Substring(gt + 1).Trim();

            var sb = new System.Text.StringBuilder();
            foreach (char c in num)
                if (char.IsDigit(c) || c == '.' || c == ',') sb.Append(c);
            num = sb.ToString();
            if (num.Length == 0) return null;

            bool hasComma = num.Contains(",");
            bool hasDot = num.Contains(".");
            if (hasComma && hasDot)
            {
                if (num.LastIndexOf('.') > num.LastIndexOf(','))
                    num = num.Replace(",", "");
                else
                    num = num.Replace(".", "").Replace(",", ".");
            }
            else if (hasComma && !hasDot)
                num = num.Replace(",", ".");

            double kHz;
            if (!double.TryParse(num, System.Globalization.NumberStyles.Float,
                    System.Globalization.CultureInfo.InvariantCulture, out kHz))
                return null;
            return kHz / 1000.0;
        }

        private void ShowModeMenu(Point screenLocal, bool isTx)
        {
            var modes = new[] { "USB", "LSB", "CW", "CW-R", "FM", "AM", "DATA-U", "DATA-L", "RTTY" };
            var menu = new ContextMenuStrip();

            foreach (var m in modes)
            {
                string captured = m;
                var item = new ToolStripMenuItem(captured)
                {
                    Checked = isTx ? (captured == txMode) : (captured == rxMode)
                };

                item.Click += (s, ev) =>
                {
                    _ignoreRadioInfoUntil = DateTime.UtcNow.AddSeconds(3);

                    if (isTx)
                    {
                        txMode = captured;
                        radio?.SetMode(captured);
                    }
                    else
                    {
                        rxMode = captured;
                        if (rxController != null)
                            rxController.SetMode(captured);
                        else if (rxUseSameAsTx)
                            radio?.SetMode(captured);
                    }

                    Invalidate();
                };

                menu.Items.Add(item);
            }

            menu.Show(this, screenLocal);
        }

        private void SyncFreqFromSatellite()
        {
            var sat = satManager.Selected;
            if (sat == null) return;

            double up = 0, dn = 0;
            string mode = sat.Mode ?? "USB";

            switch (sat.ActiveTransponder)
            {
                case 2:
                    up = sat.SecondUplinkMHz;
                    dn = sat.SecondDownlinkMHz;
                    break;
                case 3:
                    dn = sat.BeaconMHz;
                    if (!string.IsNullOrWhiteSpace(sat.BeaconMode))
                        mode = sat.BeaconMode;
                    break;
                default:
                    up = sat.UplinkMHz;
                    dn = sat.DownlinkMHz;
                    break;
            }

            if (up > 0) { manualTxMHz = up; displayTxMHz = up; }
            if (dn > 0) { manualRxMHz = dn; displayRxMHz = dn; }

            string m = (mode ?? "").ToUpperInvariant();
            if (m.Contains("FM")) { txMode = "FM"; rxMode = "FM"; }
            else if (m.Contains("LSB")) { txMode = "LSB"; rxMode = "USB"; }
            else if (m.Contains("CW")) { txMode = "CW"; rxMode = "CW"; }
            else { txMode = "USB"; rxMode = "USB"; }
        }

        private void Form1_MouseDoubleClick(object sender, MouseEventArgs e)
        {
            // NEW: double click on the TP button → beacon
            if (e.Button == MouseButtons.Left && btnTransponderRect.Contains(e.Location))
            {
                ApplyBeaconFrequency();
                return;
            }
        }

        private AmateurSatellite FindSatelliteAt(Point mouse)
        {
            int w = ClientSize.Width;
            int h = ClientSize.Height;

            AmateurSatellite best = null;
            // smaller distance = closer to the click → preferred
            double bestDist = double.MaxValue;

            foreach (var sat in GetSatsToDraw())
            {
                if (!sat.IsValid) continue;

                Point p = LatLonToPixel(sat.Lat, sat.Lon, w, h);

                // 1) Marker hit box (a bit more generous than the drawn dot)
                var markerHit = new Rectangle(p.X - 10, p.Y - 10, 20, 20);
                if (markerHit.Contains(mouse))
                {
                    double d = Distance(mouse, p);
                    // Slightly prefer Selected in case two markers overlap
                    if (sat == satManager.Selected) d -= 1.0;
                    if (d < bestDist)
                    {
                        bestDist = d;
                        best = sat;
                    }
                    continue;
                }

                // 2) Name hit box (to the right of the marker)
                string label = sat.Name;
                if (sat.Visible) label += $" {sat.El:0}°";

                // approximate text width (Consolas ~6–7 px per character at size 8/9)
                int fontSize = (sat == satManager.Selected) ? 9 : 8;
                int textW = (int)(label.Length * fontSize * 0.65) + 4;
                int textH = fontSize + 6;
                var nameHit = new Rectangle(p.X + 6, p.Y - 10, textW, textH);

                if (nameHit.Contains(mouse))
                {
                    double d = Distance(mouse, p) + 5; // name slightly behind the marker
                    if (sat == satManager.Selected) d -= 1.0;
                    if (d < bestDist)
                    {
                        bestDist = d;
                        best = sat;
                    }
                }
            }

            return best;
        }

        private static double Distance(Point a, Point b)
        {
            int dx = a.X - b.X;
            int dy = a.Y - b.Y;
            return Math.Sqrt(dx * dx + dy * dy);
        }

        
        // =====================================================================
        //  Satellite selection menu (with quick selection at the top)
        // =====================================================================

        private void ShowSatelliteSelectMenu(Point location)
        {
            satSelectMenu = new ContextMenuStrip();

            // ===== 1. Quick selection (no checkmarks) =====
            var headerQuick = new ToolStripMenuItem(L("Schnellauswahl"))
            {
                Enabled = false,
                Font = new Font("Segoe UI", 8, FontStyle.Bold)
            };
            satSelectMenu.Items.Add(headerQuick);

            // 1. Clear selection
            var clearItem = new ToolStripMenuItem(L("Auswahl löschen"));
            clearItem.Click += (s, e) =>
            {
                displayedSats.Clear();
                satManager.Selected = null;
                PersistSatelliteSelection();
                RefreshPassList();
                Invalidate();
            };
            satSelectMenu.Items.Add(clearItem);

            // 2. Linear satellites (up to 10)
            var linearItem = new ToolStripMenuItem(L("Linear Sats (bis 10)"));
            linearItem.Click += (s, e) => ApplyCategorySelection(GetLinearSats());
            satSelectMenu.Items.Add(linearItem);

            // 3. FM satellites (up to 10)
            var fmItem = new ToolStripMenuItem(L("FM Sats (bis 10)"));
            fmItem.Click += (s, e) => ApplyCategorySelection(GetFmSats());
            satSelectMenu.Items.Add(fmItem);

            // 4. APRS / Digi satellites (up to 10)
            var digiItem = new ToolStripMenuItem(L("APRS/Digi Sats (bis 10)"));
            digiItem.Click += (s, e) => ApplyCategorySelection(GetDigiSats());
            satSelectMenu.Items.Add(digiItem);

            satSelectMenu.Items.Add(new ToolStripSeparator());

            // ===== 2. On the map (max. 10) – with checkmarks =====
            var header1 = new ToolStripMenuItem(L("Auf der Karte (max. 10)"))
            {
                Enabled = false,
                Font = new Font("Segoe UI", 8, FontStyle.Bold)
            };
            satSelectMenu.Items.Add(header1);

            foreach (var sat in satManager.Satellites.OrderBy(s => s.Name))
            {
                bool onMap = displayedSats != null && displayedSats.Contains(sat);
                bool isSel = sat == satManager.Selected;

                string text = sat.Name;
                if (isSel) text += "  ●";
                if (sat.Visible) text += $"  El {sat.El:0}°";

                var item = new ToolStripMenuItem(text)
                {
                    Checked = onMap,
                    CheckOnClick = false
                };

                var captured = sat;
                item.Click += (s, e) =>
                {
                    if (displayedSats == null)
                        displayedSats = new List<AmateurSatellite>();

                    if (displayedSats.Contains(captured))
                    {
                        displayedSats.Remove(captured);
                        if (satManager.Selected == captured)
                            satManager.Selected = displayedSats.FirstOrDefault();
                    }
                    else
                    {
                        if (displayedSats.Count >= MaxDisplayedSats)
                        {
                            MessageBox.Show(string.Format(L("Maximal {0} Satelliten auf der Karte."), MaxDisplayedSats),
                                L("Hinweis"), MessageBoxButtons.OK, MessageBoxIcon.Information);
                            return;
                        }
                        displayedSats.Add(captured);
                        captured.ComputeGroundTrack(DateTime.UtcNow);
                    }
                    PersistSatelliteSelection();
                    RefreshPassList();
                    Invalidate();
                };

                satSelectMenu.Items.Add(item);
            }

            satSelectMenu.Items.Add(new ToolStripSeparator());

            // ===== 3. Show in the info window =====
            var header2 = new ToolStripMenuItem(L("Im Info-Fenster anzeigen"))
            {
                Enabled = false,
                Font = new Font("Segoe UI", 8, FontStyle.Bold)
            };
            satSelectMenu.Items.Add(header2);

            var mapSats = (displayedSats != null && displayedSats.Count > 0)
                ? displayedSats
                : satManager.Satellites.Take(MaxDisplayedSats).ToList();

            foreach (var sat in mapSats.OrderBy(s => s.Name))
            {
                bool isSel = sat == satManager.Selected;
                var item = new ToolStripMenuItem(sat.Name)
                {
                    Checked = isSel,
                    CheckOnClick = false
                };

                var captured = sat;
                item.Click += (s, e) =>
                {
                    satManager.Selected = captured;
                    if (displayedSats != null && !displayedSats.Contains(captured)
                        && displayedSats.Count < MaxDisplayedSats)
                    {
                        displayedSats.Add(captured);
                    }
                    PersistSatelliteSelection();
                    RefreshPassList();
                    Invalidate();
                };
                satSelectMenu.Items.Add(item);
            }

            satSelectMenu.Show(this, location);
        }

        // =====================================================================
        //  Helpers for the quick selection
        // =====================================================================

        /// <summary>
        /// Sets the current map selection to the given list (max. 10).
        /// </summary>
        private void ApplyCategorySelection(IEnumerable<AmateurSatellite> sats)
        {
            if (displayedSats == null)
                displayedSats = new List<AmateurSatellite>();

            displayedSats.Clear();

            foreach (var sat in sats.Take(MaxDisplayedSats))
            {
                if (!displayedSats.Contains(sat))
                {
                    displayedSats.Add(sat);
                    sat.ComputeGroundTrack(DateTime.UtcNow);
                }
            }

            // Make the first satellite of the new selection active
            satManager.Selected = displayedSats.FirstOrDefault();
            PersistSatelliteSelection();
            RefreshPassList();
            Invalidate();
        }

        /// <summary>
        /// Linear transponder satellites (SSB/CW/linear).
        /// </summary>
        private IEnumerable<AmateurSatellite> GetLinearSats()
        {
            return satManager.Satellites
                .Where(s => IsLinearSat(s))
                .OrderBy(s => s.Name);
        }

        /// <summary>
        /// FM transponder / parrot satellites.
        /// </summary>
        private IEnumerable<AmateurSatellite> GetFmSats()
        {
            return satManager.Satellites
                .Where(s => IsFmSat(s))
                .OrderBy(s => s.Name);
        }

        /// <summary>
        /// APRS / digipeater / packet radio satellites.
        /// </summary>
        private IEnumerable<AmateurSatellite> GetDigiSats()
        {
            return satManager.Satellites
                .Where(s => IsDigiSat(s))
                .OrderBy(s => s.Name);
        }

        // ---- Classification helpers (based on mode / name) ----

        private bool IsLinearSat(AmateurSatellite s)
        {
            if (s == null) return false;

            string mode = (s.Mode ?? "").ToUpperInvariant();
            string name = (s.Name ?? "").ToUpperInvariant();

            // Typical linear designations
            if (mode.Contains("SSB") || mode.Contains("CW") || mode.Contains("LINEAR") ||
                mode.Contains("USB") || mode.Contains("LSB") || mode.Contains("INVERTING"))
                return true;

            // Known linear satellites (fallback)
            string[] knownLinear = {
        "AO-7", "AO-07", "FO-29", "RS-44", "AO-73", "JO-97",
        "TO-108", "CAS-4A", "CAS-4B", "XW-2", "QO-100", "MO-122"
    };
            return knownLinear.Any(k => name.Contains(k));
        }

        private bool IsFmSat(AmateurSatellite s)
        {
            if (s == null) return false;

            string mode = (s.Mode ?? "").ToUpperInvariant();
            string name = (s.Name ?? "").ToUpperInvariant();

            // FM / parrot
            if (mode.Contains("FM") && !mode.Contains("APRS") && !mode.Contains("PACKET") && !mode.Contains("AFSK"))
                return true;

            // Known FM satellites (without pure digis)
            string[] knownFm = {
        "SO-50", "AO-91", "AO-92", "ISS", "PO-101", "IO-86",
        "CAS-3H", "LILACSAT", "AO-123", "ASRTU"
    };
            // TEVEL deliberately omitted
            return knownFm.Any(k => name.Contains(k));
        }

        private bool IsDigiSat(AmateurSatellite s)
        {
            if (s == null) return false;

            string mode = (s.Mode ?? "").ToUpperInvariant();
            string name = (s.Name ?? "").ToUpperInvariant();

            if (mode.Contains("APRS") || mode.Contains("PACKET") || mode.Contains("DIGI") ||
                mode.Contains("AFSK") || mode.Contains("AX.25") || mode.Contains("GFSK"))
                return true;

            // Known digipeater / packet satellites
            string[] knownDigi = {
        "NO-44", "PCSAT", "ISS", "IO-86", "SONATE-2", "KNACKSAT",
        "CROCUBE", "LASARSAT", "GRBBETA", "MARINA", "FORESAIL"
    };
            return knownDigi.Any(k => name.Contains(k));
        }

        private void AddSatMenuItem(AmateurSatellite sat)
        {
            string mark = (sat == satManager.Selected) ? "● " : "   ";
            string elInfo = sat.Visible ? $"  El {sat.El:0}°" : "";
            var item = new ToolStripMenuItem(mark + sat.Name + elInfo);
            item.Click += (s, e) =>
            {
                satManager.Selected = sat;
                this.Invalidate();
            };
            if (sat == satManager.Selected)
                item.Font = new Font(item.Font, FontStyle.Bold);
            satSelectMenu.Items.Add(item);
        }

        // =====================================================================
        //  Drawing
        // =====================================================================
        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            int w = ClientSize.Width;
            int h = ClientSize.Height;

            // Map background
            if (imgBackground != null)
                g.DrawImageUnscaled(imgBackground, 0, 0);

            var (latH, lonH) = LocatorToCoords(homeLocator);

            // Rotor vector (approx. 1000 km)
            var rotorTarget = GetPointByDistAndHeading(latH, lonH, 1000, actualRotorHeading);
            using (var rotorPen = new Pen(Color.OrangeRed, 3))
            {
                rotorPen.CustomEndCap = new AdjustableArrowCap(4, 4);
                DrawGreatCircle(g, latH, lonH, rotorTarget.Item1, rotorTarget.Item2,
                    Color.OrangeRed, 3, true, w, h);
            }

            // Home marker (QTH)
            Point homePx = LatLonToPixel(latH, lonH, w, h);
            g.FillEllipse(Brushes.Red, homePx.X - 5, homePx.Y - 5, 10, 10);
            g.DrawEllipse(Pens.White, homePx.X - 5, homePx.Y - 5, 10, 10);

            // Satellites (footprint, track only for the selected one, names)
            DrawSatellites(g);

            DrawRadioPanel(g);
            DrawPassList(g);


            // Bottom right: Az/El panel, clock/rotor or minimized (UTC + gear only)
            DrawUtcRotorPanel(g);

            // Bottom left: satellite info (name, Az/El, Alt, freq, AOS/LOS)
            DrawSatelliteInfoBox(g);
        }

        private void StartElevator(double targetEl)
        {
            if (targetEl < 0) targetEl = 0;
            if (targetEl > 90) targetEl = 90;

            SerialPort port = elevSamePort ? rotorPort : elevPort;
            if (port == null || !port.IsOpen) return;

            try
            {
                string cmd = string.Format(cmdMoveElev, (int)Math.Round(targetEl));
                port.Write(cmd);
                actualElevation = targetEl;
                Invalidate();
            }
            catch { }
        }
        private void DrawSatellites(Graphics g)
        {
            int w = ClientSize.Width;
            int h = ClientSize.Height;

            var sats = GetSatsToDraw();
            if (sats.Count == 0) return;

            // 1) Ground track ONLY for the satellite selected in the info window
            var sel = satManager.Selected;
            if (sel != null && sel.IsValid && sel.GroundTrack != null && sel.GroundTrack.Count >= 2
                && sats.Contains(sel))
            {
                using (var pen = new Pen(Color.FromArgb(220, sel.MarkerColor), 2.0f))
                {
                    Point? last = null;
                    foreach (var (lon, lat) in sel.GroundTrack)
                    {
                        Point curr = LatLonToPixel(lat, lon, w, h);
                        if (last.HasValue && Math.Abs(curr.X - last.Value.X) < w / 2)
                            g.DrawLine(pen, last.Value, curr);
                        last = curr;
                    }
                }
            }

            // 2) Footprint + marker + name for all displayed satellites
            foreach (var sat in sats)
            {
                if (!sat.IsValid) continue;

                Point p = LatLonToPixel(sat.Lat, sat.Lon, w, h);
                bool isSelected = sat == satManager.Selected;

                // Footprint for all (slightly stronger for the selected one)
                double rDeg = sat.FootprintRadiusDeg();
                if (rDeg > 0.5)
                {
                    int rx = (int)(rDeg * w / 360.0);
                    int ry = (int)(rDeg * h / 180.0);
                    int fillA = isSelected ? 50 : 25;
                    int lineA = isSelected ? 160 : 90;
                    float lw = isSelected ? 2f : 1.2f;

                    using (var brush = new SolidBrush(Color.FromArgb(fillA, sat.MarkerColor)))
                    using (var pen = new Pen(Color.FromArgb(lineA, sat.MarkerColor), lw))
                    {
                        g.FillEllipse(brush, p.X - rx, p.Y - ry, rx * 2, ry * 2);
                        g.DrawEllipse(pen, p.X - rx, p.Y - ry, rx * 2, ry * 2);
                    }
                }

                // Marker
                int size = isSelected ? 9 : 6;
                g.FillRectangle(new SolidBrush(sat.MarkerColor),
                    p.X - size / 2, p.Y - size / 2, size, size);
                g.DrawRectangle(Pens.White, p.X - size / 2, p.Y - size / 2, size, size);

                // Name ALWAYS next to the satellite
                using (Font f = new Font("Consolas", isSelected ? 9 : 8, FontStyle.Bold))
                {
                    string label = sat.Name;
                    if (sat.Visible)
                        label += $" {sat.El:0}°";

                    // Colour as in the pass list
                    Brush nameBrush = isSelected ? Brushes.White : Brushes.LightYellow;
                    DateTime now = DateTime.UtcNow;

                    if (sat.Visible)
                    {
                        // Pass in progress → lime (like the remaining time in the list)
                        nameBrush = Brushes.Lime;
                    }
                    else if (sat.NextAos.HasValue)
                    {
                        TimeSpan until = sat.NextAos.Value - now;
                        if (until.TotalMinutes < 15 && until.TotalSeconds > 0)
                            nameBrush = Brushes.Red;          // AOS < 15 min
                        else if (until.TotalMinutes < 60 && until.TotalSeconds > 0)
                            nameBrush = Brushes.White;        // AOS < 60 min
                    }

                    // Shadow + text
                    g.DrawString(label, f, Brushes.Black, p.X + 8, p.Y - 7);
                    g.DrawString(label, f, nameBrush, p.X + 7, p.Y - 8);
                }
            }
        }
        /// <summary>
        /// true = satellite is in sunlight, false = in the cylindrical Earth shadow (umbra approximation).
        /// Sufficient for LEO/MEO; penumbra is neglected.
        /// </summary>
        private bool IsSatelliteInSunlight(double satLatDeg, double satLonDeg, double altKm, DateTime utc)
        {
            const double Re = 6371.0;       // mean Earth radius in km
            const double ReShadow = 6378.0; // slightly larger → slightly longer eclipse (atmosphere)

            // Subsolar point (same approximation as UpdateGlobalMap)
            double declDeg = 23.44 * Math.Sin(2 * Math.PI / 365.0 * (utc.DayOfYear - 81));
            double utcH = utc.Hour + utc.Minute / 60.0 + utc.Second / 3600.0;
            double sunLonDeg = 180.0 - (utcH * 15.0);
            if (sunLonDeg > 180) sunLonDeg -= 360;
            if (sunLonDeg < -180) sunLonDeg += 360;

            double sunLat = declDeg * Math.PI / 180.0;
            double sunLon = sunLonDeg * Math.PI / 180.0;

            // Unit vector Earth → Sun
            double sx = Math.Cos(sunLat) * Math.Cos(sunLon);
            double sy = Math.Cos(sunLat) * Math.Sin(sunLon);
            double sz = Math.Sin(sunLat);

            // Satellite position vector from the Earth centre
            double r = Re + Math.Max(0.0, altKm);
            double lat = satLatDeg * Math.PI / 180.0;
            double lon = satLonDeg * Math.PI / 180.0;
            double rx = r * Math.Cos(lat) * Math.Cos(lon);
            double ry = r * Math.Cos(lat) * Math.Sin(lon);
            double rz = r * Math.Sin(lat);

            // Projection onto the sun direction: >0 = sunlit side
            double along = rx * sx + ry * sy + rz * sz;
            if (along >= 0.0)
                return true;

            // Distance to the Sun–Earth axis
            double r2 = rx * rx + ry * ry + rz * rz;
            double perp2 = r2 - along * along;
            if (perp2 < 0) perp2 = 0;
            double perp = Math.Sqrt(perp2);

            // Outside the shadow cylinder → still lit (limb)
            return perp > ReShadow;
        }

        private void DrawPassList(Graphics g)
        {
            int h = ClientSize.Height;
            int toggleW = 18;
            int panelW = passListExpanded ? 280 : 0;
            int top = 40;
            int bottomMargin = GetBottomPanelReserve();   // space for the info boxes at the bottom
            int panelH = h - top - bottomMargin;
            if (panelH < 100) panelH = 100;

            int panelX = ClientSize.Width - panelW - toggleW - 8;
            int toggleX = ClientSize.Width - toggleW - 8;

            // --- Toggle bar on the right edge ---
            passListToggleRect = new Rectangle(toggleX, top, toggleW, 60);
            using (var bg = new SolidBrush(Color.FromArgb(180, 0, 0, 0)))
                g.FillRectangle(bg, passListToggleRect);
            g.DrawRectangle(Pens.Gray, passListToggleRect);

            using (var f = new Font("Segoe UI", 10, FontStyle.Bold))
            {
                string arrow = passListExpanded ? "▶" : "◀";
                g.DrawString(arrow, f, Brushes.Yellow, toggleX + 2, top + 8);

                // vertical "PASS"
                g.TranslateTransform(toggleX + 4, top + 55);
                g.RotateTransform(-90);
                g.DrawString(L("PASS"), new Font("Arial", 7, FontStyle.Bold), Brushes.LightGray, 0, 0);
                g.ResetTransform();
            }

            if (!passListExpanded)
                return;

            // --- expandable panel ---
            passListPanelRect = new Rectangle(panelX, top, panelW, panelH);
            using (var bg = new SolidBrush(Color.FromArgb(200, 0, 0, 20)))
                g.FillRectangle(bg, passListPanelRect);
            g.DrawRectangle(new Pen(Color.FromArgb(120, 255, 255, 255)), passListPanelRect);

            using (var titleF = new Font("Arial", 8, FontStyle.Bold))
                g.DrawString(L("Nächste Überflüge"), titleF, Brushes.Yellow, panelX + 8, top + 6);

            int rowH = 28;
            int y0 = top + 28;
            int maxRows = Math.Min(15, (panelH - 32) / rowH);

            DateTime now = DateTime.UtcNow;

            using (var nameF = new Font("Consolas", 9, FontStyle.Bold))
            using (var smallF = new Font("Consolas", 8))
            using (var timeF = new Font("Consolas", 8, FontStyle.Bold))
            {
                for (int i = 0; i < upcomingPasses.Count && i < maxRows; i++)
                {
                    var p = upcomingPasses[i];
                    int ry = y0 + i * rowH;
                    var row = new Rectangle(panelX + 2, ry, panelW - 4, rowH - 2);
                    p.RowRect = row;

                    bool isSel = p.Sat == satManager.Selected;
                    bool hover = row.Contains(mousePos);

                    if (isSel || hover)
                    {
                        using (var hb = new SolidBrush(Color.FromArgb(isSel ? 100 : 60, 0, 120, 200)))
                            g.FillRectangle(hb, row);
                    }

                    // Name + MaxEl / times
                    string line1 = p.Sat.Name;
                    string line2 = $"{p.Aos:HH:mm}→{p.Los:HH:mm}  Az{p.AosAz:000}°  ↑{p.MaxEl:0}°";

                    g.DrawString(line1, nameF, isSel ? Brushes.Lime : Brushes.White, panelX + 6, ry + 1);
                    g.DrawString(line2, smallF, Brushes.LightGray, panelX + 6, ry + 14);

                    // --- remaining time, right-aligned ---
                    string timeStr = null;
                    Brush timeBrush = Brushes.White;

                    bool inPass = p.Sat.Visible || (now >= p.Aos && now <= p.Los);

                    if (inPass)
                    {
                        // During the pass: time left until LOS (lime)
                        TimeSpan left = p.Los - now;
                        if (left.TotalSeconds < 0) left = TimeSpan.Zero;
                        timeStr = $"{(int)left.TotalMinutes:00}:{left.Seconds:00} Min.";
                        timeBrush = Brushes.Lime;
                    }
                    else
                    {
                        // Before the pass: time until AOS
                        TimeSpan until = p.Aos - now;
                        if (until.TotalMinutes < 60 && until.TotalSeconds > 0)
                        {
                            timeStr = $"{(int)until.TotalMinutes:00}:{until.Seconds:00} Min.";
                            timeBrush = (until.TotalMinutes < 15) ? Brushes.Red : Brushes.White;
                        }
                    }

                    if (timeStr != null)
                    {
                        SizeF sz = g.MeasureString(timeStr, timeF);
                        float tx = panelX + panelW - 8 - sz.Width;
                        float ty = ry + (rowH - sz.Height) / 2f;
                        g.DrawString(timeStr, timeF, timeBrush, tx, ty);
                    }
                }
            }
        }
        private void DrawRadioPanel(Graphics g)
        {
            int h = ClientSize.Height;
            int toggleW = 18;
            int panelW = radioPanelExpanded ? 300 : 0;
            int top = 40;
            int bottomMargin = GetBottomPanelReserve() + 20;
            int panelH = 200;
            if (panelH > h - top - bottomMargin)
                panelH = Math.Max(120, h - top - bottomMargin);

            // left: toggle, panel next to it
            int toggleX = 8;
            int panelX = toggleX + toggleW;

            // --- Toggle bar ---
            radioToggleRect = new Rectangle(toggleX, top, toggleW, 60);
            using (var bg = new SolidBrush(Color.FromArgb(180, 0, 0, 0)))
                g.FillRectangle(bg, radioToggleRect);
            g.DrawRectangle(Pens.Gray, radioToggleRect);

            using (var f = new Font("Segoe UI", 10, FontStyle.Bold))
            {
                string arrow = radioPanelExpanded ? "◀" : "▶";
                g.DrawString(arrow, f, Brushes.Yellow, toggleX + 2, top + 8);
                g.TranslateTransform(toggleX + 4, top + 55);
                g.RotateTransform(-90);
                g.DrawString("RADIO", new Font("Arial", 7, FontStyle.Bold), Brushes.LightGray, 0, 0);
                g.ResetTransform();
            }

            if (!radioPanelExpanded)
            {
                radioPanelRect = Rectangle.Empty;
                btnTxUpRect = btnTxDownRect = btnBandRect = Rectangle.Empty;
                dopplerRxBtnRect = dopplerTxBtnRect = Rectangle.Empty;
                txModeRect = rxModeRect = Rectangle.Empty;
                btnTransponderRect = Rectangle.Empty;
                return;
            }

            // --- Panel ---
            radioPanelRect = new Rectangle(panelX, top, panelW, panelH);
            using (var bg = new SolidBrush(Color.FromArgb(200, 0, 0, 20)))
                g.FillRectangle(bg, radioPanelRect);
            g.DrawRectangle(new Pen(Color.FromArgb(120, 255, 255, 255)), radioPanelRect);

            Font labelF = new Font("Arial", 7, FontStyle.Bold);
            Font digF = new Font("Consolas", 13, FontStyle.Bold);
            Font smallF = new Font("Consolas", 8);
            Font btnF = new Font("Arial", 7, FontStyle.Bold);

            int x = panelX + 8;
            int y = top + 6;

            g.DrawString("RADIO  (DXLab Commander)", labelF, Brushes.Yellow, x, y);
            y += 18;
            // ----- TX VFO -----
            g.DrawString("TX VFO", labelF, Brushes.Orange, x, y);
            y += 14;

            string txText = (radio != null && radio.CurrentHz > 0)
                ? $"{radio.CurrentMHz:000.000000}"
                : "---.------";

            g.DrawString(txText + " MHz", digF, Brushes.Orange, x, y);

            // >>> IMPORTANT: set the hit rectangle <<<
            SizeF txSize = g.MeasureString(txText + " MHz", digF);
            txFreqRect = new Rectangle(x, y, (int)txSize.Width + 10, (int)txSize.Height + 4);
            y += 22;

            // TX mode button
            txModeRect = new Rectangle(x, y, 70, 18);
            DrawSmallButton(g, txModeRect, "TX " + txMode, btnF, Brushes.Orange);
            y += 24;
       
            // ----- RX VFO -----
            string rxLabel = rxController?.Name ?? "kein RX";
            if (rxUseSameAsTx) rxLabel = "Commander (wie TX)";

            g.DrawString($"RX VFO  ({rxLabel})", labelF, Brushes.LightSkyBlue, x, y);
            y += 14;

            string rxText = "---.------";
            if (rxController != null && rxController.CurrentHz > 100000)
                rxText = $"{rxController.CurrentHz / 1e6:000.000000}";
            else if (displayRxMHz > 0.05)
                rxText = $"{displayRxMHz:000.000000}";

            g.DrawString(rxText + " MHz", digF, Brushes.LightSkyBlue, x, y);

            SizeF rxSize = g.MeasureString(rxText + " MHz", digF);
            rxFreqRect = new Rectangle(x, y, (int)rxSize.Width + 8, (int)rxSize.Height + 4);

            y += 22;
          
            // RX mode button
            rxModeRect = new Rectangle(x, y, 70, 18);
            DrawSmallButton(g, rxModeRect, "RX " + rxMode, btnF, Brushes.LightSkyBlue);
            y += 26;


            // TP button
            btnTransponderRect = new Rectangle(x, y, 55, 20);
            DrawSmallButton(g, btnTransponderRect, "TP->VFO", btnF, Brushes.Gold);


            // Sync button right next to the TP button
            int newy = btnTransponderRect.Right + 8;
            btnSyncRect = new Rectangle(btnTransponderRect.Right + 8, y, 90, 20);
            Brush syncBrush = syncVfos ? Brushes.Lime : Brushes.Yellow;
            string syncLabel = syncVfos ? "SYNC ON" : "SYNC TX↔RX";
            DrawSmallButton(g, btnSyncRect, syncLabel, btnF, syncBrush);

            // Doppler button right next to it in the panel
            dopplerBtnRect = new Rectangle(btnSyncRect.Right + 8, btnSyncRect.Top, btnSyncRect.Width, btnSyncRect.Height);

            // Background + border like the sync button
            using (var bg = new SolidBrush(Color.FromArgb(200, 0, 0, 20)))
                g.FillRectangle(bg, dopplerBtnRect);
            g.DrawRectangle(new Pen(Color.FromArgb(120, 255, 255, 255)), dopplerBtnRect);

            // Text colour depends on the mode
            Brush dopplerBrush = Brushes.White;
            switch (dopplerMode)
            {
                case DopplerMode.RxOnly:
                case DopplerMode.TxOnly:
                    dopplerBrush = Brushes.LightSkyBlue; // blue
                    break;
                case DopplerMode.Fdt:
                    dopplerBrush = Brushes.LimeGreen;    // green
                    break;
                case DopplerMode.Off:
                    dopplerBrush = Brushes.White;        // white
                    break;
            }

            string dopplerText = $"Doppler: {dopplerMode}";
            var sf = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center };
            g.DrawString(dopplerText, btnF, dopplerBrush, dopplerBtnRect, sf);

            y += 26;

        
            // ----- ±10 Hz / band -----
            int bw = 72;
            int bh = 20;
            int gap = 9;
            btnTxDownRect = new Rectangle(x, y, bw, bh);
            btnTxUpRect = new Rectangle(x + bw + gap, y, bw, bh);
            btnBandRect = new Rectangle(x + 2 * (bw + gap), y, 90, bh);

            DrawSmallButton(g, btnTxDownRect, "▼ −10 Hz", btnF, Brushes.White);
            DrawSmallButton(g, btnTxUpRect, "▲ +10 Hz", btnF, Brushes.White);
            DrawSmallButton(g, btnBandRect, "2m ↔ 70cm", btnF, Brushes.LightSkyBlue);
            y += 28;

            // >>> disable the old Doppler buttons <<<
            dopplerRxBtnRect = Rectangle.Empty;
            dopplerTxBtnRect = Rectangle.Empty;
            dopplerFdtBtnRect = Rectangle.Empty;


            // Show Doppler values
            if (satManager.Selected != null)
            {
                string txD = dopplerTxHz >= 0 ? $"+{dopplerTxHz:0}" : $"{dopplerTxHz:0}";
                string rxD = dopplerRxHz >= 0 ? $"+{dopplerRxHz:0}" : $"{dopplerRxHz:0}";

                g.DrawString($"Doppler TX: {txD} Hz", smallF, Brushes.Orange, x, y);
                y += 14;
                g.DrawString($"Doppler RX: {rxD} Hz", smallF, Brushes.LightSkyBlue, x, y);
                y += 18;
            }
            else
            {
                g.DrawString("Doppler TX: —", smallF, Brushes.Gray, x, y);
                y += 14;
                g.DrawString("Doppler RX: —", smallF, Brushes.Gray, x, y);
                y += 18;
            }


            // Status
            if (radio != null && !string.IsNullOrEmpty(radio.LastError))
            {
                string err = radio.LastError;
                if (err.Length > 42) err = err.Substring(0, 42) + "…";
                g.DrawString(err, smallF, Brushes.Gray, x, top + panelH - 16);
            }
        }

        private void DrawSmallButton(Graphics g, Rectangle r, string text, Font f, Brush textBrush)
        {
            bool hover = r.Contains(mousePos);
            using (var b = new SolidBrush(Color.FromArgb(hover ? 120 : 70, 40, 40, 80)))
                g.FillRectangle(b, r);
            g.DrawRectangle(Pens.Gray, r);
            SizeF sz = g.MeasureString(text, f);
            g.DrawString(text, f, textBrush,
                r.X + (r.Width - sz.Width) / 2f,
                r.Y + (r.Height - sz.Height) / 2f);
        }

        private void DrawButton(Graphics g, Rectangle r, string text, Brush textBrush)
        {
            bool hover = r.Contains(mousePos);
            using (var b = new SolidBrush(Color.FromArgb(hover ? 120 : 70, 40, 40, 80)))
                g.FillRectangle(b, r);
            g.DrawRectangle(Pens.Gray, r);
            using (var f = new Font("Arial", 7, FontStyle.Bold))
            {
                var sz = g.MeasureString(text, f);
                g.DrawString(text, f, textBrush,
                    r.X + (r.Width - sz.Width) / 2,
                    r.Y + (r.Height - sz.Height) / 2);
            }
        }
        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);

            var sel = satManager.Selected;

            // Check whether there is a valid satellite selection and the mouse is over the name
            if (sel != null && satNameHoverRect.Contains(e.Location) && !string.IsNullOrWhiteSpace(sel.Notes))
            {
                // Only update when the mouse has just moved onto the name
                if (lastHoveredSatName != sel.Name)
                {
                    lastHoveredSatName = sel.Name;
                    satToolTip.Show(sel.Notes, this, e.Location.X + 10, e.Location.Y + 10, 5000); // show for 5 s
                }
            }
            else
            {
                if (!string.IsNullOrEmpty(lastHoveredSatName))
                {
                    lastHoveredSatName = "";
                    satToolTip.Hide(this);
                }
            }
        }


        private int GetBottomPanelReserve()
        {
            int satH = satInfoExpanded ? 155 : 40;
            int utcH = utcPanelExpanded ? (showElevPanel ? 140 : 110) : 48;
            return Math.Max(satH, utcH) + 28;
        }

        private void DrawBoxToggle(Graphics g, Rectangle r, bool expanded)
        {
            bool hover = r.Contains(mousePos);
            using (var f = new Font("Segoe UI", 9, FontStyle.Bold))
            {
                string glyph = expanded ? "▼" : "▲";
                SizeF sz = g.MeasureString(glyph, f);
                g.DrawString(glyph, f, hover ? Brushes.White : Brushes.Yellow,
                    r.X + (r.Width - sz.Width) / 2f,
                    r.Y + (r.Height - sz.Height) / 2f);
            }
        }

        private void DrawUtcRotorPanel(Graphics g)
        {
            if (!utcPanelExpanded)
            {
                upRect = Rectangle.Empty;
                downRect = Rectangle.Empty;
                DrawUtcPanelMinimized(g);
                return;
            }

            if (showElevPanel)
                DrawAzElPanel(g);
            else
                DrawDigitalClockAndRotor(g);
        }

        private void DrawUtcPanelMinimized(Graphics g)
        {
            int w = ClientSize.Width;
            int h = ClientSize.Height;
            int boxW = 165;
            int boxH = 48;
            int margin = 20;
            int rectX = w - boxW - margin;
            int rectY = h - boxH - margin;

            using (var bg = new SolidBrush(Color.FromArgb(170, 0, 0, 0)))
                g.FillRectangle(bg, rectX, rectY, boxW, boxH);
            g.DrawRectangle(new Pen(Color.FromArgb(100, 255, 255, 255), 1), rectX, rectY, boxW, boxH);

            using (Font labelFont = new Font("Arial", 7, FontStyle.Bold))
            using (Font digitFont = new Font("Consolas", 16, FontStyle.Bold))
            using (Font iconFont = new Font("Segoe UI Symbol", 12))
            {
                string timeStr = DateTime.UtcNow.ToString("HH:mm:ss");
                g.DrawString("UTC", labelFont, Brushes.Yellow, rectX + 8, rectY + 4);
                g.DrawString(timeStr, digitFont, Brushes.LimeGreen, rectX + 8, rectY + 18);

                utcPanelToggleRect = new Rectangle(rectX + boxW - 44, rectY + 4, 18, 18);
                gearBtnRect = new Rectangle(rectX + boxW - 24, rectY + 4, 18, 18);
                DrawBoxToggle(g, utcPanelToggleRect, false);
                g.DrawString("\u2699", iconFont,
                    gearBtnRect.Contains(mousePos) ? Brushes.White : Brushes.Gray,
                    gearBtnRect.X, gearBtnRect.Y - 1);
            }
        }

        private void DrawSatelliteInfoBox(Graphics g)
        {
            autoTrackClickRect = Rectangle.Empty;
            int boxW = 320;
            int boxH = satInfoExpanded ? 155 : 40;
            int margin = 20;
            int footerY = ClientSize.Height - boxH - margin;
            satInfoRect = new Rectangle(15, footerY, boxW, boxH);

            using (var bg = new SolidBrush(Color.FromArgb(170, 0, 0, 0)))
                g.FillRectangle(bg, satInfoRect);
            g.DrawRectangle(new Pen(Color.FromArgb(100, 255, 255, 255), 1), satInfoRect);

            satInfoToggleRect = new Rectangle(satInfoRect.Right - 24, footerY + 4, 18, 20);
            DrawBoxToggle(g, satInfoToggleRect, satInfoExpanded);

            Font labelFont = new Font("Arial", 8, FontStyle.Bold);
            Font dataFont = new Font("Consolas", 11, FontStyle.Bold);
            Font smallFont = new Font("Consolas", 9);

            var sat = satManager.Selected;
            if (!satInfoExpanded)
            {
                freqClickRect = Rectangle.Empty;

                g.DrawString("SATELLITE", labelFont, Brushes.Yellow, 25, footerY + 4);
                if (sat == null || !sat.IsValid)
                {
                    satNameHoverRect = Rectangle.Empty;
                    g.DrawString("Rechtsklick = Auswahl", smallFont, Brushes.Gray, 25, footerY + 20);
                }
                else
                {
                    satNameHoverRect = new Rectangle(20, footerY + 18, 220, 18);
                    g.DrawString(sat.Name, dataFont, Brushes.Lime, 25, footerY + 16);
                }
                return;
            }

            if (sat == null || !sat.IsValid)
            {
                freqClickRect = Rectangle.Empty;
                satNameHoverRect = Rectangle.Empty;
                g.DrawString("SATELLITE", labelFont, Brushes.Yellow, 25, footerY + 8);
                g.DrawString("Rechtsklick hier = Auswahl", smallFont, Brushes.Gray, 25, footerY + 30);
                return;
            }

            // Header & name
            g.DrawString("SATELLITE", labelFont, Brushes.Black, 26, footerY + 9);
            g.DrawString("SATELLITE", labelFont, Brushes.Yellow, 25, footerY + 8);
            g.DrawString(sat.Name, dataFont, Brushes.Lime, 25, footerY + 22);

            // Click/hover zone for the satellite name (approx. 180 px wide, 20 px high)
            satNameHoverRect = new Rectangle(20, footerY + 20, 180, 20);

            // Right-aligned at the height of the name: remaining time / countdown
            DateTime now = DateTime.UtcNow;
            string timeStr = null;
            Brush timeBrush = Brushes.White;

            if (sat.Visible)
            {
                if (sat.NextLos.HasValue)
                {
                    TimeSpan left = sat.NextLos.Value - now;
                    if (left.TotalSeconds < 0) left = TimeSpan.Zero;
                    timeStr = $"{(int)left.TotalMinutes:00}:{left.Seconds:00} Min.";
                    timeBrush = Brushes.Lime;
                }
            }
            else if (sat.NextAos.HasValue)
            {
                TimeSpan until = sat.NextAos.Value - now;
                if (until.TotalMinutes < 60 && until.TotalSeconds > 0)
                {
                    timeStr = $"{(int)until.TotalMinutes:00}:{until.Seconds:00} Min.";
                    timeBrush = (until.TotalMinutes < 15) ? Brushes.Red : Brushes.White;
                }
            }

            if (timeStr != null)
            {
                using (var timeF = new Font("Consolas", 11, FontStyle.Bold))
                {
                    SizeF sz = g.MeasureString(timeStr, timeF);
                    float tx = satInfoRect.Right - 10 - sz.Width;
                    float ty = footerY + 22;
                    g.DrawString(timeStr, timeF, timeBrush, tx, ty);
                }
            }

            // Current Az / El
            string azEl = $"Az {sat.Az:000.0}°   El {sat.El:00.0}°";
            g.DrawString(azEl, dataFont, sat.Visible ? Brushes.Orange : Brushes.Gray, 25, footerY + 44);


            // Altitude + distance + sun status
            bool inSun = IsSatelliteInSunlight(sat.Lat, sat.Lon, sat.AltKm, DateTime.UtcNow);
            string sunTxt = inSun ? L("☀ Sonne") : L("🌑 Schatten");
            Brush sunBrush = inSun ? Brushes.Gold : Brushes.LightSteelBlue;

            g.DrawString($"Alt {sat.AltKm:0} km    Range {sat.RangeKm:0} km",
                         smallFont, Brushes.Cyan, 25, footerY + 66);

            // right-aligned inside the box
            SizeF szSun = g.MeasureString(sunTxt, smallFont);
            g.DrawString(sunTxt, smallFont, sunBrush,
                         satInfoRect.Right - 10 - szSun.Width, footerY + 66);


            // =========================================================================
            // FREQUENCY AND BEACON LINE (colour highlighted)
            // =========================================================================
            freqClickRect = new Rectangle(15, footerY + 80, boxW, 22);

            string freq = "";
            // Default colour for TP1 (bright yellow/gold to stand out from the white text)
            Brush freqBrush = Brushes.Yellow;

            // Prepare the mode string
            string modeStr = !string.IsNullOrWhiteSpace(sat.Mode) ? $"  {sat.Mode}" : "";

            switch (sat.ActiveTransponder)
            {
                case 2: // second transponder -> bright magenta/pink
                    if (sat.SecondUplinkMHz > 0)
                        freq = $"UP2 {sat.SecondUplinkMHz:0.000}  DN2 {sat.SecondDownlinkMHz:0.000}";
                    else if (sat.SecondDownlinkMHz > 0)
                        freq = $"DN2 {sat.SecondDownlinkMHz:0.000}";
                    else
                        freq = "TP2 --.---";

                    freq += modeStr;
                    freqBrush = Brushes.DeepPink; // colour difference to TP1
                    break;

                case 3: // beacon / BCN -> light blue / cyan
                    if (sat.BeaconMHz > 0)
                        freq = $"BCN {sat.BeaconMHz:0.000} MHz";
                    else
                        freq = "BCN --.---";

                    if (!string.IsNullOrWhiteSpace(sat.BeaconMode))
                        freq += $"  {sat.BeaconMode}";
                    else
                        freq += modeStr;

                    freqBrush = Brushes.OrangeRed; // clear beacon tone
                    break;

                default: // transponder 1 (default) -> bright yellow
                    if (sat.UplinkMHz > 0)
                        freq = $"UP {sat.UplinkMHz:0.000}  DN {sat.DownlinkMHz:0.000}";
                    else if (sat.DownlinkMHz > 0)
                        freq = $"DN {sat.DownlinkMHz:0.000}";
                    else
                        freq = "TP1 --.---";

                    freq += modeStr;
                    freqBrush = Brushes.Coral;
                    break;
            }

            // Draw the line
            g.DrawString(freq, smallFont, freqBrush, 25, footerY + 84);
           

            // =========================================================================
            // NEXT PASS: AOS / LOS (height slightly compressed to leave room at the bottom)
            // =========================================================================
            if (sat.NextAos.HasValue)
            {
                string aosStr = sat.Visible
                    ? $"AOS: {L("jetzt")}   Az {sat.NextAosAz:000}°  MaxEl {sat.NextMaxEl:0}°"
                    : $"AOS: {sat.NextAos.Value:HH:mm} UTC  Az {sat.NextAosAz:000}°  MaxEl {sat.NextMaxEl:0}°";

                string losStr = sat.NextLos.HasValue
                    ? $"LOS: {sat.NextLos.Value:HH:mm} UTC  Az {sat.NextLosAz:000}°"
                    : "LOS: –";

                g.DrawString(aosStr, smallFont, Brushes.Yellow, 25, footerY + 104);
                g.DrawString(losStr, smallFont, Brushes.Yellow, 25, footerY + 120);
            }
            else
            {
                g.DrawString($"AOS: {L("wird berechnet …")}", smallFont, Brushes.Gray, 25, footerY + 104);
                g.DrawString("LOS: –", smallFont, Brushes.Gray, 25, footerY + 120);
            }

            // =========================================================================
            // FOOTER STATUS LINE (AUTO-TRACK INDICATOR & CLICK ZONE)
            // =========================================================================

            using (Font statusFont = new Font("Arial", 8, FontStyle.Bold))
            {
                if (autoTrack)
                {
                    int statusWidth = (int)Math.Ceiling(g.MeasureString(L("AUTO-TRACK ●"), statusFont).Width) + 20;
                    autoTrackClickRect = new Rectangle(15, footerY + 132, statusWidth, 20);
                    // Bright green for active auto-tracking
                    g.DrawString(L("AUTO-TRACK ●"), statusFont, Brushes.Lime, 25, footerY + 136);
                }
                else
                {
                    // Auto-track is enabled via the context menu of a satellite or pass.
                    g.DrawString(L("AUTO-TRACK AUS"), statusFont, Brushes.Gray, 25, footerY + 136);
                }
            }
        }
        
        protected override void OnMouseDown(MouseEventArgs e)
        {
            base.OnMouseDown(e);

            if (e.Button == MouseButtons.Left)
            {
                if (autoTrack && autoTrackClickRect.Contains(e.Location))
                {
                    autoTrack = false;
                    StopRotor();
                    Invalidate();
                    return;
                }

                var sel = satManager.Selected;

                // 2. Click on the frequency line (switch transponder/beacon)
                if (sel != null && freqClickRect.Contains(e.Location))
                {
                    bool hasSecond = sel.HasSecondTransponder;
                    bool hasBeacon = sel.BeaconMHz > 0;

                    int current = sel.ActiveTransponder;
                    if (current < 1 || current > 3) current = 1;

                    if (current == 1)
                    {
                        if (hasSecond) sel.ActiveTransponder = 2;
                        else if (hasBeacon) sel.ActiveTransponder = 3;
                        else sel.ActiveTransponder = 1;
                    }
                    else if (current == 2)
                    {
                        if (hasBeacon) sel.ActiveTransponder = 3;
                        else sel.ActiveTransponder = 1;
                    }
                    else // current == 3
                    {
                        sel.ActiveTransponder = 1;
                    }

                    Invalidate();
                }
            }
        }

        private void DrawDigitalClockAndRotor(Graphics g)
        {
            int w = ClientSize.Width;
            int h = ClientSize.Height;
            int boxW = 165;
            int boxH = 110;
            int margin = 20;
            int rectX = w - boxW - margin;
            int rectY = h - boxH - margin;

            using (var bg = new SolidBrush(Color.FromArgb(170, 0, 0, 0)))
                g.FillRectangle(bg, rectX, rectY, boxW, boxH);
            g.DrawRectangle(new Pen(Color.FromArgb(100, 255, 255, 255), 1), rectX, rectY, boxW, boxH);

            Font digitFont = new Font("Consolas", 22, FontStyle.Bold);
            Font labelFont = new Font("Arial", 8, FontStyle.Bold);

            string timeStr = DateTime.UtcNow.ToString("HH:mm:ss");

            g.DrawString("UTC TIME", labelFont, Brushes.Black, rectX + 11, rectY + 9);
            g.DrawString("UTC TIME", labelFont, Brushes.Yellow, rectX + 10, rectY + 8);
            g.DrawString(timeStr, digitFont, Brushes.LimeGreen, rectX + 8, rectY + 20);

            g.DrawLine(new Pen(Color.FromArgb(80, 255, 255, 255)),
                rectX + 8, rectY + 58, rectX + boxW - 8, rectY + 58);

            g.DrawString("ROTOR BEARING", labelFont, Brushes.Black, rectX + 11, rectY + 63);
            g.DrawString("ROTOR BEARING", labelFont, Brushes.Yellow, rectX + 10, rectY + 62);
            g.DrawString($"{actualRotorHeading:000}°", digitFont, Brushes.OrangeRed, rectX + 8, rectY + 75);

            using (Font iconFont = new Font("Segoe UI Symbol", 12))
            {
                utcPanelToggleRect = new Rectangle(rectX + boxW - 48, rectY + 4, 18, 18);
                gearBtnRect = new Rectangle(rectX + boxW - 26, rectY + 4, 20, 20);
                DrawBoxToggle(g, utcPanelToggleRect, true);
                g.DrawString("\u2699", iconFont,
                    gearBtnRect.Contains(mousePos) ? Brushes.White : Brushes.Gray,
                    gearBtnRect.X, gearBtnRect.Y - 1);
            }
        }

        // =====================================================================
        //  Map
        // =====================================================================
        private void LoadImages()
        {
            try
            {
                using (Bitmap d = new Bitmap(dayPath))
                using (Bitmap n = new Bitmap(nightPath))
                {
                    imgDay = new Bitmap(d, 1024, 512);
                    imgNight = new Bitmap(n, 1024, 512);
                }
            }
            catch
            {
                imgDay = new Bitmap(1024, 512);
                imgNight = new Bitmap(1024, 512);
                using (Graphics g = Graphics.FromImage(imgDay)) g.Clear(Color.RoyalBlue);
                using (Graphics g = Graphics.FromImage(imgNight)) g.Clear(Color.DarkBlue);
            }
        }

        private void UpdateGlobalMap()
        {
            int w = ClientSize.Width;
            int h = ClientSize.Height;
            if (w <= 0 || h <= 0 || imgDay == null || imgNight == null) return;

            if (imgBackground != null) imgBackground.Dispose();
            imgBackground = new Bitmap(w, h);

            DateTime now = DateTime.UtcNow;
            double decl = 23.44 * Math.Sin(2 * Math.PI / 365.0 * (now.DayOfYear - 81)) * Math.PI / 180.0;
            double utcH = now.Hour + now.Minute / 60.0 + now.Second / 3600.0;
            double sunLon = 180 - (utcH * 15.0);
            if (sunLon > 180) sunLon -= 360;
            if (sunLon < -180) sunLon += 360;
            double sunLonRad = sunLon * Math.PI / 180.0;

            for (int y = 0; y < h; y++)
            {
                for (int x = 0; x < w; x++)
                {
                    var (lat, lon) = PixelToLatLon(x, y, w, h);
                    double latR = lat * Math.PI / 180.0;
                    double lonR = lon * Math.PI / 180.0;
                    double cosZ = Math.Sin(latR) * Math.Sin(decl) +
                                  Math.Cos(latR) * Math.Cos(decl) * Math.Cos(lonR - sunLonRad);

                    Point srcPx = LatLonToPixel_Raw(lat, lon, imgDay.Width, imgDay.Height);
                    Color c = (cosZ > 0)
                        ? imgDay.GetPixel(srcPx.X, srcPx.Y)
                        : imgNight.GetPixel(srcPx.X, srcPx.Y);

                    double zenith = Math.Acos(Math.Max(-1, Math.Min(1, cosZ))) * 180 / Math.PI;
                    if (Math.Abs(zenith - 90) < 6)
                        c = BlendWithYellow(c, (1 - Math.Abs(zenith - 90) / 6.0) * 0.3);

                    imgBackground.SetPixel(x, y, c);
                }
            }
        }

        private Color BlendWithYellow(Color b, double i)
        {
            return Color.FromArgb(
                (int)(b.R + i * (255 - b.R)),
                (int)(b.G + i * (255 - b.G)),
                (int)(b.B * (1 - i)));
        }

        protected override void OnResizeEnd(EventArgs e)
        {
            base.OnResizeEnd(e);
            UpdateGlobalMap();
            Invalidate();
        }

        protected override void OnSizeChanged(EventArgs e)
        {
            base.OnSizeChanged(e);
            if (WindowState == FormWindowState.Maximized)
            {
                UpdateGlobalMap();
                Invalidate();
            }
        }

        // =====================================================================
        //  Coordinate helpers
        // =====================================================================
        private (double lat, double lon) LocatorToCoords(string loc)
        {
            if (string.IsNullOrEmpty(loc) || loc.Length < 4)
                return (51.0, 7.0);
            loc = loc.ToUpper().PadRight(6, 'A');
            double ln = (loc[0] - 'A') * 20 - 180 + (loc[2] - '0') * 2 + (loc[4] - 'A') / 12.0 + 1.0 / 24.0;
            double lt = (loc[1] - 'A') * 10 - 90 + (loc[3] - '0') + (loc[5] - 'A') / 24.0 + 1.0 / 48.0;
            return (lt, ln);
        }

        private (double lat, double lon) PixelToLatLon(int x, int y, int w, int h)
        {
            double lon = ((double)x / w * 360 - 180 + lonOffset + 540) % 360 - 180;
            double lat = 90 - (double)y / h * 180;
            return (lat, lon);
        }

        private Point LatLonToPixel(double lat, double lon, int w, int h)
        {
            int x = (int)(((lon - lonOffset + 540) % 360 - 180 + 180) * w / 360.0);
            int y = (int)((90 - lat) * h / 180.0);
            return new Point(x, y);
        }

        private Point LatLonToPixel_Raw(double lat, double lon, int w, int h)
        {
            int x = (int)((lon + 180) * (w / 360.0));
            int y = (int)((90 - lat) * (h / 180.0));
            x = Math.Max(0, Math.Min(w - 1, x));
            y = Math.Max(0, Math.Min(h - 1, y));
            return new Point(x, y);
        }
        private void UpdateDopplerDisplay()
        {
            dopplerTxHz = 0;
            dopplerRxHz = 0;

            var sat = satManager.Selected;
            if (sat == null || !sat.IsValid) return;

            double txRefHz = GetDopplerTxReferenceHz(sat);
            double rxRefHz = GetDopplerRxReferenceHz(sat);

            if (txRefHz > 0)
                dopplerTxHz = sat.GetDopplerShiftHz(txRefHz);

            if (rxRefHz > 0)
                dopplerRxHz = sat.GetDopplerShiftHz(rxRefHz);
        }

        private double CalculateDistance(double lt1, double ln1, double lt2, double ln2)
        {
            double r1 = lt1 * Math.PI / 180, r2 = lt2 * Math.PI / 180;
            double dLt = r2 - r1, dLn = (ln2 - ln1) * Math.PI / 180;
            double a = Math.Sin(dLt / 2) * Math.Sin(dLt / 2) +
                       Math.Cos(r1) * Math.Cos(r2) * Math.Sin(dLn / 2) * Math.Sin(dLn / 2);
            return 6371 * 2 * Math.Atan2(Math.Sqrt(a), Math.Sqrt(1 - a));
        }

        private void DrawGreatCircle(Graphics g, double lat1, double lon1, double lat2, double lon2,
            Color c, float thickness, bool sp, int w, int h)
        {
            double d = CalculateDistance(lat1, lon1, lat2, lon2) / 6371.0;
            if (d < 0.01) return;
            Point? last = null;
            using (Pen p = new Pen(c, thickness))
            {
                for (int i = 0; i <= 100; i++)
                {
                    double f = (double)i / 100;
                    if (!sp) f = -f * (2 * Math.PI - d) / d;
                    var res = GetIntermediate(lat1, lon1, lat2, lon2, f);
                    Point curr = LatLonToPixel(res.Item1, res.Item2, w, h);
                    if (last.HasValue && Math.Abs(curr.X - last.Value.X) < w / 2)
                        g.DrawLine(p, last.Value, curr);
                    last = curr;
                }
            }
        }

        private (double, double) GetIntermediate(double lat1, double lon1, double lat2, double lon2, double f)
        {
            double φ1 = lat1 * Math.PI / 180, λ1 = lon1 * Math.PI / 180;
            double φ2 = lat2 * Math.PI / 180, λ2 = lon2 * Math.PI / 180;
            double d = 2 * Math.Asin(Math.Sqrt(
                Math.Pow(Math.Sin((φ2 - φ1) / 2), 2) +
                Math.Cos(φ1) * Math.Cos(φ2) * Math.Pow(Math.Sin((λ2 - λ1) / 2), 2)));
            if (d < 1e-10) return (lat1, lon1);
            double A = Math.Sin((1 - f) * d) / Math.Sin(d);
            double B = Math.Sin(f * d) / Math.Sin(d);
            double x = A * Math.Cos(φ1) * Math.Cos(λ1) + B * Math.Cos(φ2) * Math.Cos(λ2);
            double y = A * Math.Cos(φ1) * Math.Sin(λ1) + B * Math.Cos(φ2) * Math.Sin(λ2);
            double z = A * Math.Sin(φ1) + B * Math.Sin(φ2);
            return (Math.Atan2(z, Math.Sqrt(x * x + y * y)) * 180 / Math.PI,
                    Math.Atan2(y, x) * 180 / Math.PI);
        }

        private (double lat, double lon) GetPointByDistAndHeading(double lat, double lon, double distKm, double bearing)
        {
            double R = 6371.0;
            double ad = distKm / R;
            double la1 = lat * Math.PI / 180.0;
            double lo1 = lon * Math.PI / 180.0;
            double br = bearing * Math.PI / 180.0;
            double la2 = Math.Asin(Math.Sin(la1) * Math.Cos(ad) + Math.Cos(la1) * Math.Sin(ad) * Math.Cos(br));
            double lo2 = lo1 + Math.Atan2(Math.Sin(br) * Math.Sin(ad) * Math.Cos(la1),
                                          Math.Cos(ad) - Math.Sin(la1) * Math.Sin(la2));
            return (la2 * 180.0 / Math.PI, lo2 * 180.0 / Math.PI);
        }

        // =====================================================================
        //  Rotor
        // =====================================================================
        private void StartRotor(double angle)
        {
            if (rotorPort == null || !rotorPort.IsOpen) return;
            targetHeading = angle % 360;
            if (targetHeading < 0) targetHeading += 360;
            isRotating = true;
            rotorUpdateTimer.Interval = 1000;
            string cmd = string.Format(cmdMove, (int)targetHeading);
            try { rotorPort.Write(cmd); } catch { }
        }

        private void StopRotor()
        {
            isRotating = false;
            targetHeading = actualRotorHeading;
            if (rotorUpdateTimer != null)
                rotorUpdateTimer.Interval = 2000;

            if (rotorPort == null || !rotorPort.IsOpen) return;
            try { rotorPort.Write(cmdStop); } catch { }
        }

        private void QueryRotorPosition()
        {
            if (rotorPort == null || !rotorPort.IsOpen) return;
            try
            {
                rotorPort.DiscardInBuffer();
                rotorPort.Write(cmdQuery);
                System.Threading.Thread.Sleep(200);
                string response = rotorPort.ReadExisting();
                if (!string.IsNullOrEmpty(response) && response.Contains("+"))
                {
                    int plus = response.IndexOf('+');
                    if (response.Length >= plus + 5)
                    {
                        string valStr = response.Substring(plus + 1, 4);
                        if (double.TryParse(valStr, out double val))
                        {
                            if (val > 360) val /= 10.0;
                            actualRotorHeading = val;
                            SendRotorStatus();
                            if (isRotating)
                            {
                                double diff = Math.Abs(actualRotorHeading - targetHeading);
                                if (diff > 180) diff = 360 - diff;
                                if (diff <= 2.0)
                                {
                                    isRotating = false;
                                    rotorUpdateTimer.Interval = 2000;
                                }
                            }
                        }
                    }
                }
            }
            catch { }
        }

        // =====================================================================
        //  UDP
        // =====================================================================
        private void StartUdpServer()
        {
            try
            {
                udpClient = new UdpClient(udpPort);
                udpClient.EnableBroadcast = true;
                fixedUdpTarget = new IPEndPoint(IPAddress.Parse(udpTargetIp), udpPort);
                lastUdpSender = new IPEndPoint(IPAddress.Any, 0);
                Task.Run(() => ReceiveUdpData());
            }
            catch (Exception ex)
            {
                MessageBox.Show("UDP Init: " + ex.Message);
            }
        }

        private void ReceiveUdpData()
        {
            while (true)
            {
                try
                {
                    IPEndPoint ep = new IPEndPoint(IPAddress.Any, 0);
                    byte[] data = udpClient.Receive(ref ep);
                    lastUdpSender = ep;
                    string msg = Encoding.UTF8.GetString(data);
                    HandleUdpMessage(msg);
                }
                catch { }
            }
        }

        private void HandleUdpMessage(string msg)
        {
            try
            {
                if (msg.StartsWith("<"))
                {
                    XDocument xml = XDocument.Parse(msg);
                    var goazi = xml.Descendants("goazi").FirstOrDefault();
                    if (goazi != null &&
                        double.TryParse(goazi.Value.Replace(",", "."),
                            System.Globalization.NumberStyles.Any,
                            System.Globalization.CultureInfo.InvariantCulture, out double az))
                    {
                        SafeStartRotor((int)Math.Round(az));
                        SendRotorStatus();
                        return;
                    }
                    var azimuth = xml.Descendants("azimuth").FirstOrDefault();
                    if (azimuth != null && int.TryParse(azimuth.Value, out int az2))
                    {
                        if (targetHeading < 0 || Math.Abs(targetHeading - az2) > 1)
                            SafeStartRotor(az2);
                        SendRotorStatus();
                        return;
                    }
                    if (xml.Descendants("getazi").Any())
                        SendRotorStatus();
                }
                else if (msg.StartsWith("AZ=") && int.TryParse(msg.Substring(3).Trim(), out int az3))
                {
                    SafeStartRotor(az3);
                    SendRotorStatus();
                }
                else if (msg.Contains("GET") || msg.Contains("STATUS"))
                {
                    SendRotorStatus();
                }
            }
            catch { }
        }

        private void SafeStartRotor(int az)
        {
            az = Math.Max(0, Math.Min(360, az));
            if (InvokeRequired)
                BeginInvoke(new Action(() => StartRotor(az)));
            else
                StartRotor(az);
        }

        private void SendRotorStatus()
        {
            try
            {
                if (udpClient == null) return;
                string msg = $"7 @ {(int)Math.Round(actualRotorHeading)}";
                byte[] data = Encoding.ASCII.GetBytes(msg);
                var target = new IPEndPoint(IPAddress.Parse(udpTargetIp), 13010);
                udpClient.Send(data, data.Length, target);
            }
            catch { }
        }

        protected override void OnFormClosing(FormClosingEventArgs e)
        {
            // Save on exit
            SaveConfigToIni();

            base.OnFormClosing(e);
        }
        // Form1_Load removed: OnLoad + EnsureTlesAsync restore the selection.
        // A second asynchronous TLE load overwrote the user selection later on.

        // =====================================================================
        //  Config
        // =====================================================================
        private void LoadConfig()
        {
            string path = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "config.ini");
            if (!File.Exists(path)) return;

            foreach (string line in File.ReadAllLines(path))
            {
                if (!line.Contains("=")) continue;
                string[] p = line.Split(new[] { '=' }, 2);
                string key = p[0].Trim();
                string val = p[1].Trim();

                switch (key)
                {
                    case "Language":
                        uiLanguage = val.Equals("en", StringComparison.OrdinalIgnoreCase) ||
                                     val.Equals("es", StringComparison.OrdinalIgnoreCase)
                            ? val.ToLowerInvariant()
                            : "de";
                        break;
                    case "Callsign": myCall = val; break;
                    case "Locator": homeLocator = val; break;
                    case "DayImage": dayPath = val; break;
                    case "NightImage": nightPath = val; break;
                    case "Port": comPortName = val; break;
                    case "BaudRate": int.TryParse(val, out comBaudRate); break;
                    case "QueryCommand": cmdQuery = val.Replace("\\r", "\r"); break;
                    case "MoveCommand": cmdMove = val.Replace("\\r", "\r"); break;
                    case "StopCommand": cmdStop = val.Replace("\\r", "\r"); break;
                    case "UDPEnabled": udpEnabled = val == "1"; break;
                    case "UDPPort": int.TryParse(val, out udpPort); break;
                    case "UDPTargetIP": udpTargetIp = val; break;
                    case "ElevPort": elevPortName = val; break;
                    case "ElevBaud": int.TryParse(val, out elevBaudRate); break;
                    case "ElevQuery": cmdQueryElev = val.Replace("\\r", "\r"); break;
                    case "ElevMove": cmdMoveElev = val.Replace("\\r", "\r"); break;
                    case "ElevSamePort": elevSamePort = val == "1"; break;

                    // --- Satellites & auto-track ---
                    case "SelectedSat": pendingSelectedSat = val; break;
                    case "ActiveTransponder": int.TryParse(val, out pendingTransponder); break;
                    case "SatInfoExpanded": satInfoExpanded = val != "0"; break;
                    case "UtcPanelExpanded": utcPanelExpanded = val != "0"; break;
                    case "TrackedSats":
                        pendingTrackedSats = val.Split(new[] { ',' }, StringSplitOptions.RemoveEmptyEntries);
                        break;

                    // --- TX ---
                    case "TxSource":
                        txSource = val;
                        break;
                    case "TxRigctlHost":
                        txRigctlHost = val;
                        break;
                    case "TxRigctlPort":
                        int.TryParse(val, out txRigctlPort);
                        break;

                    // --- RX ---
                    case "RxSource":
                    case "Source":
                        rxSource = val;
                        break;
                    case "RxUseSameAsTx":
                    case "UseSameAsTx":
                        rxUseSameAsTx = (val == "1" || val.Equals("true", StringComparison.OrdinalIgnoreCase));
                        break;
                    case "RxRigctlHost":
                        rxRigctlHost = val;
                        break;
                    case "RxRigctlPort":
                        int.TryParse(val, out rxRigctlPort);
                        break;
                    // Old generic keys are only used for RX when no TX key is present
                    // (so that an old config.ini keeps working)
                    case "RigctlHost":
                        // Fallback: also fill TX from it if TX is not set yet
                        if (string.IsNullOrEmpty(txRigctlHost) || txRigctlHost == "127.0.0.1")
                            txRigctlHost = val;
                        rxRigctlHost = val;
                        break;
                    case "RigctlPort":
                        if (txRigctlPort == 4532)
                            int.TryParse(val, out txRigctlPort);
                        int.TryParse(val, out rxRigctlPort);
                        break;
                }
            }
        }


        private void SaveConfigToIni()
        {
            try
            {
                string path = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "config.ini");

                string selectedSatName = satManager?.Selected?.Name ?? "";
                int activeTransponder = satManager?.Selected?.ActiveTransponder ?? 1;

                string trackedSatsStr = "";
                if (displayedSats != null && displayedSats.Count > 0)
                {
                    var names = displayedSats.Select(s => s.Name);
                    trackedSatsStr = string.Join(",", names);
                }

                string content =
                    $"[User]\nCallsign={myCall}\nLocator={homeLocator}\nLanguage={uiLanguage}\n\n" +
                    $"[Paths]\nDayImage={dayPath}\nNightImage={nightPath}\n\n" +
                    $"[Rotor]\nPort={comPortName}\nBaudRate={comBaudRate}\n" +
                    $"QueryCommand={cmdQuery.Replace("\r", "\\r")}\n" +
                    $"MoveCommand={cmdMove.Replace("\r", "\\r")}\n" +
                    $"StopCommand={cmdStop.Replace("\r", "\\r")}\n\n" +
                    $"[UDP]\nUDPEnabled={(udpEnabled ? 1 : 0)}\nUDPPort={udpPort}\nUDPTargetIP={udpTargetIp}\n\n" +
                    $"[Elevation]\n" +
                    $"ElevPort={elevPortName}\n" +
                    $"ElevBaud={elevBaudRate}\n" +
                    $"ElevQuery={cmdQueryElev.Replace("\r", "\\r")}\n" +
                    $"ElevMove={cmdMoveElev.Replace("\r", "\\r")}\n" +
                    $"ElevSamePort={(elevSamePort ? 1 : 0)}\n\n" +

                    $"[Satellites]\n" +
                    $"SelectedSat={selectedSatName}\n" +
                    $"ActiveTransponder={activeTransponder}\n" +
                    $"SatInfoExpanded={(satInfoExpanded ? 1 : 0)}\n" +
                    $"UtcPanelExpanded={(utcPanelExpanded ? 1 : 0)}\n" +
                    $"TrackedSats={trackedSatsStr}\n\n" +

                    $"[TX]\n" +
                    $"TxSource={txSource}\n" +
                    $"TxRigctlHost={txRigctlHost}\n" +
                    $"TxRigctlPort={txRigctlPort}\n\n" +

                    $"[RX]\n" +
                    $"Source={rxSource}\n" +
                    $"UseSameAsTx={(rxUseSameAsTx ? 1 : 0)}\n" +
                    $"RxRigctlHost={rxRigctlHost}\n" +
                    $"RxRigctlPort={rxRigctlPort}\n";

                File.WriteAllText(path, content);
            }
            catch (Exception ex)
            {
                MessageBox.Show("INI speichern: " + ex.Message);
            }
        }


        private void LoadRotorPresets()
        {
            rotorPresets.Clear();
            string path = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "rotator.ini");
            if (!File.Exists(path)) return;
            string section = "";
            foreach (string raw in File.ReadAllLines(path))
            {
                string line = raw.Trim();
                if (string.IsNullOrEmpty(line) || line.StartsWith(";")) continue;
                if (line.StartsWith("[") && line.EndsWith("]"))
                {
                    section = line.Substring(1, line.Length - 2);
                    rotorPresets[section] = new RotorPreset();
                    continue;
                }
                if (string.IsNullOrEmpty(section)) continue;
                string[] parts = line.Split(new[] { '=' }, 2);
                if (parts.Length != 2) continue;
                var preset = rotorPresets[section];
                switch (parts[0].Trim().ToLower())
                {
                    case "baud": int.TryParse(parts[1], out int b); preset.Baud = b; break;
                    case "move": preset.MoveCommand = parts[1].Trim(); break;
                    case "query": preset.QueryCommand = parts[1].Trim(); break;
                }
            }
        }

        private void DrawAzElPanel(Graphics g)
        {
            int w = ClientSize.Width;
            int h = ClientSize.Height;
            int boxW = 220;   // narrow
            int boxH = 140;   // compact but tall enough for the scale
            int margin = 20;
            int rectX = w - boxW - margin;
            int rectY = h - boxH - margin;

            using (var bg = new SolidBrush(Color.FromArgb(170, 0, 0, 0)))
                g.FillRectangle(bg, rectX, rectY, boxW, boxH);
            g.DrawRectangle(new Pen(Color.FromArgb(100, 255, 255, 255), 1), rectX, rectY, boxW, boxH);

            // Fonts
            Font labelFont = new Font("Arial", 6, FontStyle.Bold);
            Font digitFont = new Font("Consolas", 18, FontStyle.Bold);
            Font scaleFont = new Font("Consolas", 7);

            // UTC – label directly above the value
            string utc = DateTime.UtcNow.ToString("HH:mm:ss");
            g.DrawString("UTC", labelFont, Brushes.Yellow, rectX + 8, rectY + 5);
            g.DrawString(utc, digitFont, Brushes.LimeGreen, rectX + 8, rectY + 15);

            // Azimuth – label directly above the value
            g.DrawString("AZ", labelFont, Brushes.Yellow, rectX + 8, rectY + 50);
            g.DrawString($"{actualRotorHeading:000}°", digitFont, Brushes.OrangeRed, rectX + 8, rectY + 60);

        
            // Elevation – label with source
            bool hasElevHardware = elevSamePort
                || (elevPort != null && elevPort.IsOpen)
                || !string.IsNullOrWhiteSpace(elevPortName);

            string elLabel;
            if (hasElevHardware)
            {
                if (elevSamePort)
                    elLabel = $"EL ({comPortName})";      // same port as azimuth
                else
                    elLabel = $"EL ({elevPortName})";     // e.g. EL (COM7)
            }
            else
            {
                elLabel = "EL (manuell)";
            }

            g.DrawString(elLabel, labelFont, Brushes.Yellow, rectX + 8, rectY + 95);
            g.DrawString($"{actualElevation:00}°", digitFont, Brushes.DeepSkyBlue, rectX + 8, rectY + 105);

            // Vertical bar display with guide lines
            int barX = rectX + boxW - 35;
            int barY = rectY + 20;
            int barHeight = 110;
            int barWidth = 14;

            g.FillRectangle(Brushes.Black, barX, barY, barWidth, barHeight);
            g.DrawRectangle(Pens.White, barX, barY, barWidth, barHeight);

            // Fill according to the elevation
            double ratio = actualElevation / 90.0;
            int fillHeight = (int)(barHeight * ratio);
            g.FillRectangle(Brushes.DeepSkyBlue, barX, barY + (barHeight - fillHeight), barWidth, fillHeight);

            // Guide lines every 15°
            for (int deg = 15; deg < 90; deg += 15)
            {
                int y = barY + barHeight - (int)(barHeight * (deg / 90.0));
                g.DrawLine(Pens.Gray, barX - 5, y, barX + barWidth + 5, y);
                g.DrawString($"{deg}°", scaleFont, Brushes.White, barX - 28, y - 5);
            }

            // Scale labels top/bottom
            g.DrawString("90°", scaleFont, Brushes.White, barX - 28, barY - 2);
            g.DrawString("0°", scaleFont, Brushes.White, barX - 20, barY + barHeight - 10);

            // Optional: UP/DOWN buttons only when an elevation rotor is present
            if (elevPort != null)
            {
                upRect = new Rectangle(rectX + boxW - 60, rectY + 100, 45, 18);
                downRect = new Rectangle(rectX + boxW - 60, rectY + 125, 45, 18);

                using (var brush = new SolidBrush(Color.FromArgb(80, 0, 120, 255)))
                {
                    g.FillRectangle(brush, upRect);
                    g.FillRectangle(brush, downRect);
                }

                g.DrawRectangle(Pens.White, upRect);
                g.DrawRectangle(Pens.White, downRect);

                g.DrawString("▲", new Font("Consolas", 8), Brushes.White, upRect.X + 15, upRect.Y + 2);
                g.DrawString("▼", new Font("Consolas", 8), Brushes.White, downRect.X + 15, downRect.Y + 2);
            }
            // Toggle (full/minimized) + gear → settings
            using (Font iconFont = new Font("Segoe UI Symbol", 12))
            {
                utcPanelToggleRect = new Rectangle(rectX + boxW - 44, rectY + 4, 18, 18);
                gearBtnRect = new Rectangle(rectX + boxW - 24, rectY + 4, 18, 18);
                DrawBoxToggle(g, utcPanelToggleRect, true);
                g.DrawString("\u2699", iconFont,
                    gearBtnRect.Contains(mousePos) ? Brushes.White : Brushes.Gray,
                    gearBtnRect.X, gearBtnRect.Y - 1);
            }
        }

        private void Form1_FormClosing(object sender, FormClosingEventArgs e)
        {
            if (rxController != null)
            {
                rxController.FrequencyChanged -= OnRxFrequencyChanged;
                rxController.ModeChanged -= OnRxModeChanged;

                rxController.Stop();
                rxController.Dispose();
                rxController = null;
            }
        }

        /// <summary>
        /// Creates the TX controller depending on txSource (Commander / Rigctl)
        /// and wires up FrequencyChanged + ModeChanged.
        /// </summary>
        private void InitTxController()
        {
            // --- release the old controller cleanly ---
            if (radio != null)
            {
                try
                {
                    radio.FrequencyChanged -= OnTxFrequencyChanged;
                }
                catch { }

                // ModeChanged used to be an anonymous lambda – so it goes through a helper handler
                try
                {
                    radio.ModeChanged -= OnTxModeChanged;
                }
                catch { }

                try
                {
                    // if IDisposable
                    if (radio is IDisposable d)
                        d.Dispose();
                }
                catch { }

                radio = null;
            }

            string source = (txSource ?? "Commander").Trim().ToUpperInvariant();

            switch (source)
            {
                case "RIGCTL":
                    radio = new RigctlTxController(txRigctlHost, txRigctlPort);
                    break;

                case "COMMANDER":
                default:
                    radio = new DxLabCommanderController();
                    break;
            }

            if (radio == null)
                return;

            // --- wire up events ---
            radio.FrequencyChanged += OnTxFrequencyChanged;
            radio.ModeChanged += OnTxModeChanged;

            // start polling / listener
            try
            {
                radio.StartRadioInfoListener();
            }
            catch (Exception ex)
            {
                // LastError if available
                try { /* radio.LastError is already set */ } catch { }
                System.Diagnostics.Debug.WriteLine($"InitTxController Start: {ex.Message}");
            }

            Invalidate();
        }


        /// <summary>
        /// Call this method after the INI values have been read.
        /// </summary>
        private void InitRxController()
        {
            if (rxController != null)
            {
                rxController.FrequencyChanged -= OnRxFrequencyChanged;
                rxController.ModeChanged -= OnRxModeChanged;
                try { rxController.Stop(); } catch { }
                try { rxController.Dispose(); } catch { }
                rxController = null;
            }

            string source = rxSource;
            if (rxUseSameAsTx)
                source = "Commander";

            switch ((source ?? "None").Trim().ToUpperInvariant())
            {
                case "COMMANDER":
                    if (radio != null)
                       
                        rxController = new CommanderRxAdapter(radio);
                    break;

                case "RIGCTL":
                    rxController = new RigctlController(rxRigctlHost, rxRigctlPort);
                    break;

                case "SDR":
                case "SDRUNO":
                case "SDRPLAY":
                    // SdrunoController is prepared but not yet offered in the RX source selection.
                    rxController = null;
                    break;

                default:
                    rxController = null;
                    break;
            }

            if (rxController != null)
            {
                rxController.FrequencyChanged += OnRxFrequencyChanged;
                rxController.ModeChanged += OnRxModeChanged;
                rxController.Start();
            }

            Invalidate();
        }

        // ---------------------------------------------------------------
        // Event handlers for frequency and mode changes from the receiver
        // ---------------------------------------------------------------

        private void OnRxFrequencyChanged()
        {
            if (!IsHandleCreated) return;

            BeginInvoke(new Action(() =>
            {
                if (rxController == null) return;

                displayRxMHz = rxController.CurrentHz / 1e6;

                // Doppler set the frequency itself → do not touch the reference
                if (_updatingFromDoppler || DateTime.UtcNow < _ignoreRxFromDopplerUntil)
                {
                    Invalidate();
                    return;
                }

                // Avoid sync recursion
                if (_syncUpdating)
                {
                    Invalidate();
                    return;
                }

                // Manual tuning (form OR at the receiver/SDR):
                // compute the nominal reference back from the current VFO frequency
                if (dopplerMode == DopplerMode.RxOnly || dopplerMode == DopplerMode.Fdt)
                {
                    UpdateDopplerReferenceFromManualRx(satManager.Selected);
                    Debug.WriteLine(
                        $"[DOPPLER RX] Neue Referenz: {_dopplerRxReferenceHz / 1e6:F6} MHz " +
                        $"(VFO={rxController.CurrentHz / 1e6:F6})");
                }

                // SYNC: follow with TX on a manual RX tune (via the transponder mapping)
                if (syncVfos && radio != null && dopplerMode != DopplerMode.RxOnly)
                {
                    ApplySyncFromRxToTx();
                }

                Invalidate();
            }));
        }

        private void OnTxFrequencyChanged()
        {
            if (!IsHandleCreated) return;

            BeginInvoke(new Action(() =>
            {
                if (radio == null) return;

                displayTxMHz = radio.CurrentHz / 1e6;

                if (_updatingFromDoppler || DateTime.UtcNow < _ignoreTxFromDopplerUntil)
                {
                    Invalidate();
                    return;
                }

                if (_syncUpdating)
                {
                    Invalidate();
                    return;
                }

                if (dopplerMode == DopplerMode.TxOnly || dopplerMode == DopplerMode.Fdt)
                {
                    UpdateDopplerReferenceFromManualTx(satManager.Selected);
                    Debug.WriteLine(
                        $"[DOPPLER TX] Neue Referenz: {_dopplerTxReferenceHz / 1e6:F6} MHz " +
                        $"(VFO={radio.CurrentHz / 1e6:F6})");
                }

                if (syncVfos && rxController != null && dopplerMode != DopplerMode.TxOnly)
                {
                    ApplySyncFromTxToRx();
                }

                Invalidate();
            }));
        }


        private void OnRxModeChanged()
        {
            if (!IsHandleCreated) return;

            BeginInvoke(new Action(() =>
            {
                rxMode = rxController.CurrentMode;
                Invalidate();
            }));
        }
        private void OnTxModeChanged()
        {
            if (!IsHandleCreated) return;

            BeginInvoke(new Action(() =>
            {
                if (DateTime.UtcNow < _ignoreRadioInfoUntil) return;

                if (radio != null && !string.IsNullOrEmpty(radio.CurrentMode))
                    txMode = radio.CurrentMode;

                // do NOT set rxMode here
                Invalidate();
            }));
        }

        private void ShowSettingsDialog()
        {
            Form f = new Form
            {
                Width = 480,
                Height = 750,
                Text = Translate("⚙ DX Sat Tracker – Konfiguration", uiLanguage),
                StartPosition = FormStartPosition.CenterParent,
                FormBorderStyle = FormBorderStyle.FixedDialog,
                MaximizeBox = false,
                MinimizeBox = false,
                BackColor = Color.WhiteSmoke,
                AutoScroll = true,
                

            };

            string tCall = myCall, tLoc = homeLocator, tPort = comPortName;
            string tDay = dayPath, tNight = nightPath;
            int tBaud = comBaudRate;
            string tQ = cmdQuery, tM = cmdMove, tS = cmdStop;
            bool tUdp = udpEnabled;
            int tUdpPort = udpPort;
            string tUdpIp = udpTargetIp;
            int y = 20;

            // Switch the language live inside the settings dialog: the dialog texts
            // are applied immediately; the rest of the UI only on save/restart.
            // save/restart.
            string dialogLanguage = uiLanguage;
            string TL(string germanText) => Translate(germanText, dialogLanguage);
            var translatable = new List<KeyValuePair<Control, string>>();
            var comboItemKeys = new List<Tuple<ComboBox, int, string>>();

            void Reg(Control control, string germanText)
            {
                translatable.Add(new KeyValuePair<Control, string>(control, germanText));
            }

            void ApplyDialogLanguage()
            {
                f.Text = TL("⚙ DX Sat Tracker – Konfiguration");
                foreach (var entry in translatable)
                    entry.Key.Text = TL(entry.Value);
                foreach (var item in comboItemKeys)
                    item.Item1.Items[item.Item2] = TL(item.Item3);
                f.Invalidate(true);
            }

            var lblLanguage = new Label { Text = TL("Sprache:"), Left = 25, Top = y + 4, Width = 110 };
            f.Controls.Add(lblLanguage);
            Reg(lblLanguage, "Sprache:");

            var languageCombo = new ComboBox
            {
                Left = 140,
                Top = y,
                Width = 200,
                DropDownStyle = ComboBoxStyle.DropDownList
            };
            languageCombo.Items.AddRange(new[] { "Deutsch", "English", "Español" });
            languageCombo.SelectedIndex = uiLanguage == "en" ? 1 : uiLanguage == "es" ? 2 : 0;
            string tLanguage = uiLanguage;
            languageCombo.SelectedIndexChanged += (s, e) =>
            {
                tLanguage = languageCombo.SelectedIndex == 1 ? "en" :
                    languageCombo.SelectedIndex == 2 ? "es" : "de";
                dialogLanguage = tLanguage;
                ApplyDialogLanguage();
            };
            f.Controls.Add(languageCombo);
            y += 28;

            void Header(string germanTitle)
            {
                var header = new Label
                {
                    Text = TL(germanTitle),
                    Left = 15,
                    Top = y,
                    Width = 400,
                    Height = 18,
                    Font = new Font("Arial", 9, FontStyle.Bold),
                    ForeColor = Color.Navy
                };
                f.Controls.Add(header);
                Reg(header, germanTitle);
                y += 22;
            }

            Label AddLabel(string germanText, int width = 110)
            {
                var lbl = new Label { Text = TL(germanText), Left = 25, Top = y + 4, Width = width };
                f.Controls.Add(lbl);
                Reg(lbl, germanText);
                return lbl;
            }

            TextBox Add(string germanLabel, string val, Action<string> set, bool file = false)
            {
                AddLabel(germanLabel);
                var tb = new TextBox { Text = val, Left = 140, Top = y, Width = file ? 250 : 290 };
                tb.TextChanged += (s, e) => set(tb.Text);
                f.Controls.Add(tb);
                if (file)
                {
                    var btn = new Button { Text = "...", Left = 395, Top = y - 1, Width = 40, Height = 24 };
                    btn.Click += (s, e) =>
                    {
                        using (var ofd = new OpenFileDialog { Filter = TL("Bilder|*.jpg;*.png;*.bmp") })
                            if (ofd.ShowDialog() == DialogResult.OK) tb.Text = ofd.FileName;
                    };
                    f.Controls.Add(btn);
                }
                y += 28;
                return tb;
            }

            Header("Benutzer & Standort");
            Add("Callsign:", tCall, v => tCall = v);
            Add("Locator:", tLoc, v => tLoc = v);

            Header("Rotor");
            AddLabel("Rotor Typ:");
            var cb = new ComboBox
            {
                Left = 140,
                Top = y,
                Width = 290,
                DropDownStyle = ComboBoxStyle.DropDownList
            };
            cb.Items.Add(TL("--- wählen ---"));
            comboItemKeys.Add(new Tuple<ComboBox, int, string>(cb, 0, "--- wählen ---"));
            foreach (var k in rotorPresets.Keys) cb.Items.Add(k);
            cb.SelectedIndex = 0;
            f.Controls.Add(cb);
            y += 28;

            var tbBaud = Add("COM Port:", tPort, v => tPort = v);
            var tbB = Add("Baudrate:", tBaud.ToString(), v => int.TryParse(v, out tBaud));
            var tbQ = Add("Query Cmd:", tQ.Replace("\r", "\\r"), v => tQ = v.Replace("\\r", "\r"));
            var tbM = Add("Move Cmd:", tM.Replace("\r", "\\r"), v => tM = v.Replace("\\r", "\r"));
            Add("Stop Cmd:", tS.Replace("\r", "\\r"), v => tS = v.Replace("\\r", "\r"));

            cb.SelectedIndexChanged += (s, e) =>
            {
                if (cb.SelectedIndex <= 0) return;
                var p = rotorPresets[cb.SelectedItem.ToString()];
                tBaud = p.Baud; tQ = p.QueryCommand.Replace("\\r", "\r"); tM = p.MoveCommand.Replace("\\r", "\r");
                tbB.Text = tBaud.ToString();
                tbQ.Text = p.QueryCommand;
                tbM.Text = p.MoveCommand;
            };

            Header("Kartenbilder (BlueMarble / BlackMarble)");
            Add("Tag-Bild:", tDay, v => tDay = v, true);
            Add("Nacht-Bild:", tNight, v => tNight = v, true);

            Header("UDP");
            var chk = new CheckBox { Text = TL("UDP aktiv"), Left = 140, Top = y, Checked = tUdp };
            chk.CheckedChanged += (s, e) => tUdp = chk.Checked;
            f.Controls.Add(chk);
            Reg(chk, "UDP aktiv");
            y += 28;
            Add("UDP Port:", tUdpPort.ToString(), v => int.TryParse(v, out tUdpPort));
            Add("UDP Target IP:", tUdpIp, v => tUdpIp = v);

            string tElevPort = elevPortName;
            int tElevBaud = elevBaudRate;
            string tElevQ = cmdQueryElev;
            string tElevM = cmdMoveElev;
            bool tElevSame = elevSamePort;

            Header("Elevation (optional)");
            var chkSame = new CheckBox
            {
                Text = TL("Gleicher COM-Port wie Azimut"),
                Left = 140,
                Top = y,
                Width = 280,
                Checked = tElevSame
            };
            chkSame.CheckedChanged += (s, e) => tElevSame = chkSame.Checked;
            f.Controls.Add(chkSame);
            Reg(chkSame, "Gleicher COM-Port wie Azimut");
            y += 28;

            Add("Elev COM:", tElevPort, v => tElevPort = v);
            Add("Elev Baud:", tElevBaud.ToString(), v => int.TryParse(v, out tElevBaud));
            Add("Elev Query:", tElevQ.Replace("\r", "\\r"), v => tElevQ = v.Replace("\\r", "\r"));
            Add("Elev Move:", tElevM.Replace("\r", "\\r"), v => tElevM = v.Replace("\\r", "\r"));
            // ========== TX ==========
            Header("TX-Sender");

            AddLabel("TX-Quelle:");
            var cbTx = new ComboBox
            {
                Left = 140,
                Top = y,
                Width = 200,
                DropDownStyle = ComboBoxStyle.DropDownList
            };
            cbTx.Items.AddRange(new[] { "Commander", "Rigctl" });
            // Only set SelectedItem when the value is in the list
            if (cbTx.Items.Contains(txSource))
                cbTx.SelectedItem = txSource;
            else
                cbTx.SelectedIndex = 0;
            cbTx.SelectedIndexChanged += (s, e) =>
            {
                if (cbTx.SelectedItem != null)
                    txSource = cbTx.SelectedItem.ToString();
            };
            f.Controls.Add(cbTx);
            y += 28;

            // local copies for host/port (only applied on save)
            string tTxHost = txRigctlHost;
            int tTxPort = txRigctlPort;
            string tRxHost = rxRigctlHost;
            int tRxPort = rxRigctlPort;

            Add("TX Rigctl Host:", tTxHost, v => tTxHost = v);
            Add("TX Rigctl Port:", tTxPort.ToString(), v => int.TryParse(v, out tTxPort));

            // ========== RX ==========
            Header("RX-Empfänger");

            var chkRxSame = new CheckBox
            {
                Text = TL("RX über denselben Controller wie TX"),
                Left = 140,
                Top = y,
                Width = 300,
                Checked = rxUseSameAsTx
            };
            chkRxSame.CheckedChanged += (s, e) => rxUseSameAsTx = chkRxSame.Checked;
            f.Controls.Add(chkRxSame);
            Reg(chkRxSame, "RX über denselben Controller wie TX");
            y += 28;

            AddLabel("RX-Quelle:");
            var cbRx = new ComboBox
            {
                Left = 140,
                Top = y,
                Width = 200,
                DropDownStyle = ComboBoxStyle.DropDownList
            };
            cbRx.Items.AddRange(new[] { "None", "Commander", "Rigctl" });
            if (cbRx.Items.Contains(rxSource))
                cbRx.SelectedItem = rxSource;
            else
                cbRx.SelectedIndex = 0;
            cbRx.SelectedIndexChanged += (s, e) =>
            {
                if (cbRx.SelectedItem != null)
                    rxSource = cbRx.SelectedItem.ToString();
            };
            f.Controls.Add(cbRx);
            y += 28;

            Add("RX Rigctl Host:", tRxHost, v => tRxHost = v);
            Add("RX Rigctl Port:", tRxPort.ToString(), v => int.TryParse(v, out tRxPort));

            var btnSave = new Button
            {
                Text = TL("Speichern & Neustart"),
                Left = 140,
                Top = y + 15,
                Width = 180,
                Height = 35,
                BackColor = Color.LightGreen,
                FlatStyle = FlatStyle.Flat
            };
            Reg(btnSave, "Speichern & Neustart");
            btnSave.Click += (s, e) =>
            {
                myCall = tCall; homeLocator = tLoc; comPortName = tPort;
                dayPath = tDay; nightPath = tNight; comBaudRate = tBaud;
                cmdQuery = tQ; cmdMove = tM; cmdStop = tS; udpEnabled = tUdp;
                udpPort = tUdpPort; udpTargetIp = tUdpIp;

                elevPortName = tElevPort;
                elevBaudRate = tElevBaud;
                cmdQueryElev = tElevQ;
                cmdMoveElev = tElevM;
                elevSamePort = tElevSame;
                uiLanguage = tLanguage;

                // Apply the TX / RX rigctl values
                txRigctlHost = tTxHost;
                txRigctlPort = tTxPort;
                rxRigctlHost = tRxHost;
                rxRigctlPort = tRxPort;
                // txSource / rxSource / rxUseSameAsTx are already set live in the combo/checkbox handlers

                SaveConfigToIni();
                Application.Restart();
            };
            f.Controls.Add(btnSave);
            f.ShowDialog();
        }

        private void ApplyTransponderFrequencies(bool setUplink = true)
        {
            if (radio == null) return;

            var sat = satManager.Selected;
            if (sat == null || !sat.IsValid)
            {
                this.Text = $"DX Sat Tracker – {myCall}  |  Kein Satellit";
                return;
            }

            double uplink = 0;
            double downlink = 0;
            bool isBeacon = false;
            string label = "";

            switch (sat.ActiveTransponder)
            {
                case 2: // second transponder
                    uplink = sat.SecondUplinkMHz;
                    downlink = sat.SecondDownlinkMHz;
                    label = "TP2";
                    break;

                case 3: // beacon
                    uplink = 0;
                    downlink = sat.BeaconMHz;
                    isBeacon = true;
                    label = "BCN";
                    break;

                default: // TP1
                    uplink = sat.UplinkMHz;
                    downlink = sat.DownlinkMHz;
                    label = "TP1";
                    break;
            }

            // ----- Beacon -----
            if (isBeacon)
            {
                if (downlink > 0)
                {
                    // Beacon on TX
                    radio.SetFrequencyMHz(downlink);

                    // Beacon also on RX (if a controller is present)
                    if (rxController != null)
                        rxController.SetFrequencyHz(downlink * 1_000_000.0);

                    this.Text = $"DX Sat Tracker – {myCall}  |  {label} {downlink:0.000} MHz";
                }
                else
                {
                    this.Text = $"DX Sat Tracker – {myCall}  |  {label} ohne Frequenz";
                }

                Invalidate();
                return;
            }

            // ----- Normal transponder -----
            if (setUplink)
            {
                // Left click → TX = uplink, RX = downlink
                if (uplink > 0)
                {
                    radio.SetFrequencyMHz(uplink);
                }

                if (rxController != null && downlink > 0)
                {
                    rxController.SetFrequencyHz(downlink * 1_000_000.0);
                }

                if (uplink > 0 || downlink > 0)
                {
                    this.Text = $"DX Sat Tracker – {myCall}  |  " +
                                $"TX←{label} UP {(uplink > 0 ? uplink.ToString("0.000") : "—")}  " +
                                $"RX←DN {(downlink > 0 ? downlink.ToString("0.000") : "—")}";
                }
                else
                {
                    this.Text = $"DX Sat Tracker – {myCall}  |  {label}: keine Frequenzen";
                }
            }
            else
            {
                // Right click → TX = downlink, RX = downlink
                if (downlink > 0)
                {
                    radio.SetFrequencyMHz(downlink);

                    if (rxController != null)
                        rxController.SetFrequencyHz(downlink * 1_000_000.0);

                    this.Text = $"DX Sat Tracker – {myCall}  |  TX/RX ← {label} DN {downlink:0.000} MHz";
                }
                else
                {
                    this.Text = $"DX Sat Tracker – {myCall}  |  {label}: kein Downlink";
                }
            }

            Invalidate();
        }

        private void ApplyBeaconFrequency()
        {
            if (radio == null) return;

            var sat = satManager.Selected;
            if (sat == null || !sat.IsValid || sat.BeaconMHz <= 0)
            {
                this.Text = $"DX Sat Tracker – {myCall}  |  Keine Bake";
                return;
            }

            // Beacon on TX
            radio.SetFrequencyMHz(sat.BeaconMHz);

            // Beacon also on RX
            if (rxController != null)
                rxController.SetFrequencyHz(sat.BeaconMHz * 1_000_000.0);

            this.Text = $"DX Sat Tracker – {myCall}  |  BCN {sat.BeaconMHz:0.000} MHz";
            Invalidate();
        }

   
        private double GetDopplerCorrectedTxHz(AmateurSatellite sat)
        {
            if (sat == null || !sat.IsValid) return 0;

            double refHz = GetDopplerTxReferenceHz(sat);
            if (refHz <= 0) return 0;

            return refHz - sat.GetDopplerShiftHz(refHz);
        }

        private double GetDopplerCorrectedRxHz(AmateurSatellite sat)
        {
            if (sat == null || !sat.IsValid) return 0;

            double refHz = GetDopplerRxReferenceHz(sat);
            if (refHz <= 0) return 0;

            return refHz + sat.GetDopplerShiftHz(refHz);
        }

        /// <summary>
        /// Returns uplink (TX) and downlink (RX) of the transponder currently
        /// referenced in the sat info, or of the beacon.
        /// </summary>
        private bool TryGetSelectedSatFrequencies(out double uplinkMHz, out double downlinkMHz, out bool isBeacon)
        {
            uplinkMHz = 0;
            downlinkMHz = 0;
            isBeacon = false;

            var sat = satManager.Selected;
            if (sat == null || !sat.IsValid)
                return false;

            // Multiple transponders present?
            if (sat.Transponders != null && sat.Transponders.Count > 0)
            {
                int idx = selectedTransponderIndex;
                if (idx < 0 || idx >= sat.Transponders.Count)
                    idx = 0;

                var tp = sat.Transponders[idx];
                uplinkMHz = tp.UplinkMHz;
                downlinkMHz = tp.DownlinkMHz;
                isBeacon = tp.IsBeacon;
                currentSatFreqKind = isBeacon ? SatFreqKind.Beacon : SatFreqKind.Transponder;
                return downlinkMHz > 0 || uplinkMHz > 0;
            }

            // Fallback: individual fields on the satellite
            uplinkMHz = sat.UplinkMHz;
            downlinkMHz = sat.DownlinkMHz;
            // Detect a beacon (no uplink, downlink only – or mode contains "Beacon"/"Bake")
            isBeacon = uplinkMHz <= 0 && downlinkMHz > 0
                       || (!string.IsNullOrEmpty(sat.Mode) &&
                           (sat.Mode.IndexOf("beacon", StringComparison.OrdinalIgnoreCase) >= 0
                            || sat.Mode.IndexOf("bake", StringComparison.OrdinalIgnoreCase) >= 0));
            currentSatFreqKind = isBeacon ? SatFreqKind.Beacon : SatFreqKind.Transponder;
            return downlinkMHz > 0 || uplinkMHz > 0;
        }

        private List<AmateurSatellite> GetSatsToDraw()
        {
            if (displayedSats != null && displayedSats.Count > 0)
                return displayedSats;

            // No silent fallback list: otherwise arbitrary satellites reappear after a TLE reload
            // or after "Clear selection".
            if (satManager.Selected != null)
                return new List<AmateurSatellite> { satManager.Selected };

            return displayedSats ?? new List<AmateurSatellite>();
        }
        protected override void OnFormClosed(FormClosedEventArgs e)
        {
            satUpdateTimer?.Stop();
            tleCheckTimer?.Stop();
            rotorUpdateTimer?.Stop();
            try { rotorPort?.Close(); } catch { }
            // Only close the elevation port if it is a separate port
            if (!elevSamePort)
            {
                try { elevPort?.Close(); } catch { }
            }
            try { udpClient?.Close(); } catch { }
            try { radio?.Dispose(); } catch { }
            {}

            base.OnFormClosed(e);
        }
    }

   
    public class RotorPreset
    {
        public int Baud { get; set; }
        public string MoveCommand { get; set; }
        public string QueryCommand { get; set; }
    }
    public class TransponderInfo
    {
        public string Name { get; set; }      // e.g. "V/U", "Bake"
        public double UplinkMHz { get; set; }
        public double DownlinkMHz { get; set; }
        public bool IsBeacon { get; set; }
        public string Mode { get; set; }
    }
}
