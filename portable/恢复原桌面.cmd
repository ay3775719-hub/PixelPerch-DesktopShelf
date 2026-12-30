@echo off
setlocal
pushd "%~dp0" || exit /b 1
if not exist "DesktopShelf\DesktopShelf.exe" goto missing
start "" "DesktopShelf\DesktopShelf.exe" --original
popd
exit /b 0
:missing
echo Missing portable files. Extract the entire release ZIP to a writable folder.
popd
pause
exit /b 1
