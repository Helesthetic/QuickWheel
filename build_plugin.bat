@echo off
setlocal
set "DOTNET_EXE=dotnet"
if exist "%USERPROFILE%\.dotnet\dotnet.exe" set "DOTNET_EXE=%USERPROFILE%\.dotnet\dotnet.exe"
"%DOTNET_EXE%" build "%~dp0QuickWheel.csproj" -c Release -o "%~dp0out"
if errorlevel 1 exit /b 1
echo.
echo Built successfully: %~dp0out\QuickWheel.dll
