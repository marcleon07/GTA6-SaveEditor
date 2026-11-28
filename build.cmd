@echo off
rem Builds GTA6SaveEditor.exe (targets .NET Framework 4.x, which ships with Windows 10/11).
setlocal
set CSC=%ProgramFiles%\Microsoft Visual Studio\2022\Community\MSBuild\Current\Bin\Roslyn\csc.exe
if not exist "%CSC%" set CSC=%WINDIR%\Microsoft.NET\Framework64\v4.0.30319\csc.exe
"%CSC%" /nologo /target:winexe /optimize+ /langversion:7.3 /out:"%~dp0GTA6SaveEditor.exe" ^
  /r:System.dll /r:System.Core.dll /r:System.Drawing.dll /r:System.Windows.Forms.dll /r:System.Numerics.dll ^
  "%~dp0src\Core.cs" "%~dp0src\MainForm.cs" "%~dp0src\FolderPicker.cs" "%~dp0src\Inventory.cs" "%~dp0src\Guns.cs"
