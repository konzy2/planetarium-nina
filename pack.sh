#!/usr/bin/env bash
# Compile le plugin et prépare le dépôt lu par N.I.N.A. :
#   <dossier>/plugins/manifests          fiche du plugin (liste JSON)
#   <dossier>/Planetarium-<version>.zip  la DLL
#
# Usage : ./pack.sh                                  → dist/nina
#         ./pack.sh ../planetarium/public/nina       → publié avec le site (commit et push dans ce dépôt)
#
# Avant chaque publication : augmenter AssemblyVersion et AssemblyFileVersion dans src/AssemblyInfo.cs,
# sinon N.I.N.A. ne propose pas la mise à jour. Demande le SDK .NET 8 et Python 3.
set -euo pipefail
cd "$(dirname "$0")"
dotnet build src -c Release
python3 - "${1:-dist/nina}" <<'PY'
import hashlib, json, pathlib, re, sys, zipfile
URL = 'https://planetarium.konzy.space/nina'
info = pathlib.Path('src/AssemblyInfo.cs').read_text(encoding='utf-8')
def attr(name): return re.search(rf'assembly: {name}\("([^"]*)"\)', info)[1]
def meta(key): return re.search(rf'AssemblyMetadata\("{key}", "([^"]*)"\)', info)[1]
def version(text): return dict(zip(('Major', 'Minor', 'Patch', 'Build'), text.split('.')))

out = pathlib.Path(sys.argv[1])
(out / 'plugins').mkdir(parents=True, exist_ok=True)
number = attr('AssemblyFileVersion')
name = f"Planetarium-{number.rsplit('.', 1)[0]}.zip"
manifest_file = out / 'plugins' / 'manifests'

# Une seule DLL : tout le reste est déjà fourni par N.I.N.A. Date fixe : même code, même zip.
entry = zipfile.ZipInfo('Planetarium.Nina.dll', (2027, 1, 1, 0, 0, 0))
entry.compress_type = zipfile.ZIP_DEFLATED
for old in out.glob('Planetarium-*.zip'):
    old.unlink()
with zipfile.ZipFile(out / name, 'w') as z:
    z.writestr(entry, pathlib.Path('src/bin/Release/net8.0-windows/Planetarium.Nina.dll').read_bytes())

manifest = {
    'Name': attr('AssemblyTitle'), 'Identifier': attr('Guid'), 'Version': version(number),
    'Author': attr('AssemblyCompany'), 'Homepage': meta('Homepage'), 'Repository': meta('Repository'),
    'License': meta('License'), 'LicenseURL': meta('Homepage'), 'ChangelogURL': meta('Homepage'),
    'Tags': meta('Tags').split(','), 'MinimumApplicationVersion': version(meta('MinimumApplicationVersion')),
    'Descriptions': {'ShortDescription': attr('AssemblyDescription'), 'LongDescription': meta('LongDescription'),
                     'FeaturedImageURL': '', 'ScreenshotURL': '', 'AltScreenshotURL': ''},
    'Installer': {'URL': f'{URL}/{name}', 'Type': 'ARCHIVE',
                  'Checksum': hashlib.sha256((out / name).read_bytes()).hexdigest(), 'ChecksumType': 'SHA256'},
}
manifest_file.write_text(json.dumps([manifest], ensure_ascii=False, indent=2) + '\n', encoding='utf-8')
print(out / name)
PY
