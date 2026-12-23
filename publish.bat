@echo off
cd /d "%~dp0"
echo [1/3] Cleaning publish directory...
if exist "publish" rmdir /s /q "publish"
mkdir "publish"

echo [2/3] Publishing standalone GUI (SteamWorkshopUploader.exe)...
dotnet publish "src\SteamWorkshopUploader\SteamWorkshopUploader.csproj" -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -p:DebugType=none -p:DebugSymbols=false -o "publish"
if errorlevel 1 (
    echo [ERROR] GUI publish failed.
    pause
    exit /b 1
)

echo [3/3] Publishing standalone CLI and MCP Server (swu.exe)...
dotnet publish "src\SteamWorkshopUploader.Cli\SteamWorkshopUploader.Cli.csproj" -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -p:DebugType=none -p:DebugSymbols=false -o "publish"
if errorlevel 1 (
    echo [ERROR] CLI publish failed.
    pause
    exit /b 1
)

echo.
echo [OK] Standalone single-file executables are ready in:
echo      %~dp0publish\SteamWorkshopUploader.exe
echo      %~dp0publish\swu.exe
pause
