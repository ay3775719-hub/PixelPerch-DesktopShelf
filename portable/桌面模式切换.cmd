@echo off
setlocal
pushd "%~dp0" || exit /b 1
if not exist "DesktopShelf\DesktopShelf.exe" goto missing
if not exist "PixelPerch-check\portable\PixelPerch\pixelperch.exe" goto missing
if not exist "PixelPerch-check\portable\PixelPerch\data\config.toml" goto missing
start "" "DesktopShelf\DesktopShelf.exe" --toggle
popd
exit /b 0
:missing
echo Missing portable files. Extract the entire release ZIP to a writable folder.
popd
pause
exit /b 1
