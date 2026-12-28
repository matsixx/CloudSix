// CloudSix - clouds for Single Player Tarkov
// Copyright (C) 2026 matsix
//
// This program is free software: you can redistribute it and/or modify it under the terms of the GNU General Public
// License version 3 as published by the Free Software Foundation. It is distributed in the hope that it will be useful,
// but WITHOUT ANY WARRANTY; without even the implied warranty of MERCHANTABILITY or FITNESS FOR A PARTICULAR PURPOSE.
// See LICENSE.txt for the full license, or <https://www.gnu.org/licenses/>.

using System.Runtime.CompilerServices;

// The CloudSix-FikaSync.Core companion DLL reads/writes CloudSix's internal cloud state
// (CustomCloudController, CloudRenderer) directly. Expose internals to just that assembly so the
// classes can stay internal to everyone else.
[assembly: InternalsVisibleTo("CloudSix-FikaSync.Core")]
