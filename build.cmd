@echo off
rem Builds GTA6SaveEditor.exe for Windows into dist\ (one self-contained file). Needs the .NET 10 SDK.
rem For Linux and macOS builds use build.sh (it also runs in WSL or Git Bash).
setlocal
set DOTNET_CLI_TELEMETRY_OPTOUT=1
set DOTNET_NOLOGO=1
dotnet publish "%~dp0GTA6SaveEditor.csproj" -c Release -r win-x64 --self-contained -o "%~dp0dist\win-x64" -v q ^
  -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -p:EnableCompressionInSingleFile=true -p:DebugType=none
if errorlevel 1 exit /b 1
echo Built %~dp0dist\win-x64\GTA6SaveEditor.exe
