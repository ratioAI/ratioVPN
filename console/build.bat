@echo off
chcp 65001 >nul
cd /d "%~dp0"

where dotnet >nul 2>nul || goto nosdk
dotnet --list-sdks | findstr /r "^1[0-9]\." >nul || goto nosdk

rem Optional eine Version wie 0.2.0 fuer ein Release; ohne gilt die aus Directory.Build.props.
set "VERSION_ARG="
if "%~1"=="" goto build
echo %~1| findstr /r "^[0-9][0-9]*\.[0-9][0-9]*\.[0-9][0-9]*$" >nul || goto badversion
set "VERSION_ARG=-p:Version=%~1"

:build
if exist publish rmdir /s /q publish

echo Baue Ratio Console ...
dotnet publish src\RatioConsole.App\RatioConsole.App.csproj -c Release -r win-x64 --self-contained true -p:SatelliteResourceLanguages=de %VERSION_ARG% -o publish
if errorlevel 1 goto failed

echo.
echo Baue den Waechter ...
dotnet publish src\RatioConsole.Watchdog\RatioConsole.Watchdog.csproj -c Release -r win-x64 --self-contained true -p:SatelliteResourceLanguages=de %VERSION_ARG% -o publish
if errorlevel 1 goto failed

copy /y setup\*.ps1 publish\ >nul
if errorlevel 1 goto failed

echo.
echo Fertig: publish\RatioConsole.exe und publish\RatioConsole.Watchdog.exe
echo Einrichten: publish\setup-console.ps1 als Administrator ausfuehren (siehe README.md).
explorer publish
pause
exit /b 0

:failed
echo.
echo Build fehlgeschlagen. Bitte die Fehlermeldung oben kopieren.
pause
exit /b 1

:badversion
echo Version bitte als Zahl wie 0.2.0 angeben, ohne v davor.
pause
exit /b 1

:nosdk
echo Das .NET SDK (Version 10 oder neuer) fehlt.
echo Download: https://dotnet.microsoft.com/download/dotnet/10.0
start https://dotnet.microsoft.com/download/dotnet/10.0
pause
exit /b 1
