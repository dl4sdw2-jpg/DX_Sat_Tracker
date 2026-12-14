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
using System.Linq;
using System.Text;
using System.Threading.Tasks;

namespace DX_Sat_Tracker
{
    public interface ITxController : IDisposable
    {
        // Properties – as in DxLabCommanderController
        double CurrentHz { get; }
        double CurrentMHz { get; }
        string CurrentMode { get; }
        string LastError { get; }

        // Events
        event Action FrequencyChanged;
        event Action ModeChanged;

        // Methods – signatures aligned with the existing class
        void StartRadioInfoListener();

        bool SetFrequencyHz(double hz);
        bool SetFrequencyMHz(double mhz);
        bool SetMode(string mode);
        bool StepUp10Hz();
        bool StepDown10Hz();
        string ToggleBand2m70cm();
    }
}
