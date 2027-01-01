#!/usr/bin/env bash
# Compile le plugin et prépare le zip à installer : dist/Planetarium-NINA-<version>.zip
# Demande le SDK .NET 8 (Windows, Linux ou macOS) et Python 3.
set -euo pipefail
cd "$(dirname "$0")"
VERSION=$(sed -n 's/.*AssemblyFileVersion("\([0-9]*\.[0-9]*\.[0-9]*\).*/\1/p' src/AssemblyInfo.cs)
dotnet build src -c Release
mkdir -p dist
# Une seule DLL : tout le reste est déjà fourni par N.I.N.A.
python3 - "dist/Planetarium-NINA-$VERSION.zip" <<'PY'
import sys, zipfile
with zipfile.ZipFile(sys.argv[1], 'w', zipfile.ZIP_DEFLATED) as z:
    z.write('src/bin/Release/net8.0-windows/Planetarium.Nina.dll', 'Planetarium/Planetarium.Nina.dll')
print(sys.argv[1])
PY
