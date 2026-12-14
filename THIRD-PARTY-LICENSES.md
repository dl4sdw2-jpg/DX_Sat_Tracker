# Third-Party Licenses

DX Sat Tracker uses the following third-party software components, data sources and imagery.

## 1. SGP.NET

- **Version:** 1.5.0
- **Author:** parzivail
- **License:** MIT License
- **Purpose:** SGP4 orbit propagation, TLE parsing, coordinate and reference frame conversion and topocentric observation of satellites.
- **NuGet:** https://www.nuget.org/packages/SGP.NET/1.5.0
- **Source:** https://github.com/parzivail/SGP.NET

Copyright 2026 parzivail.

## 2. System.Text.Json

- **Version:** 9.0.0
- **Author:** Microsoft Corporation
- **License:** MIT License
- **Purpose:** JSON support used by SGP.NET (OMM file format). Required for the .NET Standard 2.0 build of SGP.NET.
- **NuGet:** https://www.nuget.org/packages/System.Text.Json/9.0.0
- **Source:** https://github.com/dotnet/runtime

Copyright (c) Microsoft Corporation.

## 3. Microsoft.Bcl.AsyncInterfaces

- **Version:** 9.0.0
- **Author:** Microsoft Corporation
- **License:** MIT License
- **Purpose:** Async interfaces such as `IAsyncDisposable` and `IAsyncEnumerable`; required by System.Text.Json on .NET Framework.
- **NuGet:** https://www.nuget.org/packages/Microsoft.Bcl.AsyncInterfaces/9.0.0
- **Source:** https://github.com/dotnet/runtime

Copyright (c) Microsoft Corporation.

## 4. System.IO.Pipelines

- **Version:** 9.0.0
- **Author:** Microsoft Corporation
- **License:** MIT License
- **Purpose:** Pipe implementation; required by System.Text.Json.
- **NuGet:** https://www.nuget.org/packages/System.IO.Pipelines/9.0.0
- **Source:** https://github.com/dotnet/runtime

Copyright (c) Microsoft Corporation.

## 5. System.Text.Encodings.Web

- **Version:** 9.0.0
- **Author:** Microsoft Corporation
- **License:** MIT License
- **Purpose:** Character escaping for JSON output; required by System.Text.Json.
- **NuGet:** https://www.nuget.org/packages/System.Text.Encodings.Web/9.0.0
- **Source:** https://github.com/dotnet/runtime

Copyright (c) Microsoft Corporation.

## 6. System.Buffers

- **Version:** 4.5.1
- **Author:** Microsoft Corporation
- **License:** MIT License
- **Purpose:** Pooled buffer types; required by System.Memory and System.Text.Json.
- **NuGet:** https://www.nuget.org/packages/System.Buffers/4.5.1
- **Source:** https://github.com/dotnet/runtime

Copyright (c) Microsoft Corporation.

## 7. System.Memory

- **Version:** 4.5.5
- **Author:** Microsoft Corporation
- **License:** MIT License
- **Purpose:** `Span<T>` and `Memory<T>` types; required by System.Text.Json and System.IO.Pipelines.
- **NuGet:** https://www.nuget.org/packages/System.Memory/4.5.5
- **Source:** https://github.com/dotnet/runtime

Copyright (c) Microsoft Corporation.

## 8. System.Numerics.Vectors

- **Version:** 4.5.0
- **Author:** Microsoft Corporation
- **License:** MIT License
- **Purpose:** Vector and matrix types; required by System.Memory.
- **NuGet:** https://www.nuget.org/packages/System.Numerics.Vectors/4.5.0
- **Source:** https://github.com/dotnet/runtime

Copyright (c) Microsoft Corporation.

## 9. System.Runtime.CompilerServices.Unsafe

- **Version:** 6.0.0
- **Author:** Microsoft Corporation
- **License:** MIT License
- **Purpose:** Low-level memory helpers; required by System.Memory, System.Text.Json and NuGet dependencies.
- **NuGet:** https://www.nuget.org/packages/System.Runtime.CompilerServices.Unsafe/6.0.0
- **Source:** https://github.com/dotnet/runtime

Copyright (c) Microsoft Corporation.

## 10. System.Threading.Tasks.Extensions

- **Version:** 4.5.4
- **Author:** Microsoft Corporation
- **License:** MIT License
- **Purpose:** `ValueTask` and related types; required by System.Text.Json and System.IO.Pipelines.
- **NuGet:** https://www.nuget.org/packages/System.Threading.Tasks.Extensions/4.5.4
- **Source:** https://github.com/dotnet/runtime

Copyright (c) Microsoft Corporation.

## 11. System.ValueTuple

- **Version:** 4.5.0
- **Author:** Microsoft Corporation
- **License:** MIT License
- **Purpose:** Tuple types; required by System.Text.Json.
- **NuGet:** https://www.nuget.org/packages/System.ValueTuple/4.5.0
- **Source:** https://github.com/dotnet/runtime

Copyright (c) Microsoft Corporation.

## 12. Microsoft .NET Framework

- **Version:** 4.8.1
- **Developer:** Microsoft Corporation
- **Purpose:** Application framework and runtime.
- **License:** Microsoft Software License Terms
- **Information:** https://dotnet.microsoft.com/en-us/download/dotnet-framework/net481

.NET Framework is not distributed as part of this repository.

## 13. AMSAT TLE data

- **Source:** AMSAT daily TLE file, `https://www.amsat.org/tle/dailytle.txt`
- **Content:** Keplerian elements of amateur radio satellites.
- **Purpose:** Orbit calculation, pass prediction, footprint and Doppler shift.
- **Status:** The data is downloaded at runtime from AMSAT and cached locally in the program directory. It is not part of this repository and is not covered by the GPL-3.0 license of DX Sat Tracker.

The elements are published by AMSAT for the amateur satellite community. Use of the data is subject to the terms of the provider. This project makes no ownership claim on the orbital data.

## 14. NASA Blue Marble and Black Marble imagery

- **Files:** `day.jpg` and `night.jpg`
- **Source:** NASA Visible Earth, Blue Marble collection (day) and NASA Earth Observatory, Black Marble (night)
- **Status:** Public domain
- **Purpose:** Background world map of the main window.
- **Image processing:** Both files were derived from the public domain NASA images. They were scaled to 1024 x 512 pixels in equirectangular projection. The map geometry is unchanged.

The NASA images are works of the U.S. federal government and are therefore in the public domain. They are not subject to copyright and may be used freely. NASA does not endorse this software. The images are not covered by the GPL-3.0 license of DX Sat Tracker; they remain public domain. Both images can be replaced in the configuration dialog.

---

## License Compliance

All third-party components retain their respective copyrights and license conditions.

The MIT licensed components are compatible with the GPL-3.0 license of DX Sat Tracker. When redistributing binaries containing these components, the applicable copyright notices, license conditions and disclaimers must be retained.

The DX Sat Tracker source code is distributed separately. No precompiled application binaries are provided.
