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
    public class CommanderRxAdapter : IRxController
    {
        private readonly ITxController _tx;

        public string Name => "Commander";
        public double CurrentHz => _tx?.CurrentHz ?? 0;
        public string CurrentMode => _tx?.CurrentMode ?? "";

        public event Action FrequencyChanged;
        public event Action ModeChanged;

        public CommanderRxAdapter(ITxController tx)
        {
            _tx = tx ?? throw new ArgumentNullException(nameof(tx));
            _tx.FrequencyChanged += () => FrequencyChanged?.Invoke();
            _tx.ModeChanged += () => ModeChanged?.Invoke();
        }

        public bool SetFrequencyHz(double hz) => _tx.SetFrequencyHz(hz);
        public bool SetMode(string mode) => _tx.SetMode(mode);
        public bool StepUp10Hz() => _tx.StepUp10Hz();
        public bool StepDown10Hz() => _tx.StepDown10Hz();

        public void Start() { }
        public void Stop() { }
        public void Dispose() { }
    }
}
