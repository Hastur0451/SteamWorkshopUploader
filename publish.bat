@echo off
cd /d "%~dp0"
dotnet publish SteamWorkshopUploader.csproj -c Release -r win-x64 --self-contained false -p:DebugType=none -p:DebugSymbols=false -o publish
if errorlevel 1 (
    echo.
    echo [ERROR] Publish failed.
    pause
    exit /b 1
)
echo.
echo [OK] Published to: %~dp0publish\
pause
