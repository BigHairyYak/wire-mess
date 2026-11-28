# Legacy web version: builds dist\Wire Mess (web).exe with PyInstaller (Python server + Edge app window).
$ErrorActionPreference = 'Stop'
$here = $PSScriptRoot
$repo = Resolve-Path (Join-Path $here '..\..')
$py = Join-Path $here '.venv\Scripts\python.exe'
if (-not (Test-Path $py)) { python -m venv (Join-Path $here '.venv') }
& $py -m pip install --quiet --disable-pip-version-check pyinstaller pillow
& $py -m PyInstaller --noconfirm --clean --onefile --windowed --name 'Wire Mess (web)' `
    --icon (Join-Path $repo 'assets\wire-mess.ico') `
    --add-data "$(Join-Path $here 'src\page.html');." `
    --add-data "$(Join-Path $here 'src\usb-watch.ps1');." `
    --distpath (Join-Path $here 'dist') --workpath (Join-Path $here 'build') --specpath (Join-Path $here 'build') `
    (Join-Path $here 'src\app.py')
if ($LASTEXITCODE) { throw "PyInstaller failed ($LASTEXITCODE)" }
