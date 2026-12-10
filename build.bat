@echo off
chcp 65001 >nul
cd /d "%~dp0"

where dotnet >nul 2>nul || goto nosdk
dotnet --list-sdks | findstr /r "^1[0-9]\." >nul || goto nosdk

echo Baue Ratio VPN ...
dotnet publish src\RatioVPN.App\RatioVPN.App.csproj -c Release -r win-x64 --self-contained false -p:PublishSingleFile=true -o publish-3.0
if errorlevel 1 (
  echo.
  echo Build fehlgeschlagen. Bitte die Fehlermeldung oben kopieren.
  pause
  exit /b 1
)

echo.
echo Fertig: publish-3.0\RatioVPN.exe  (WinDivert.dll und WinDivert64.sys muessen daneben liegen)
explorer publish-3.0
pause
exit /b 0

:nosdk
echo Das .NET SDK (Version 10 oder neuer) fehlt.
echo Download: https://dotnet.microsoft.com/download/dotnet/10.0
start https://dotnet.microsoft.com/download/dotnet/10.0
pause
exit /b 1
